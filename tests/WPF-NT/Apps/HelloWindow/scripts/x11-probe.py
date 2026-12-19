#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drives HelloWindow (Probe.xaml) and the Northwind Dashboard on an X server with real input (XTest), the way
# scripts/windows-probe.ps1 does on Windows: clicks, a tooltip, typing, the clipboard and the primary selection both
# ways (xclip is the other application), a check box, the combo box popup, the wheel, a double click, the menu with a
# submenu, a modal dialog with its disabled owner, dragging text out of one window into another process's window,
# closing through the window manager, and Northwind maximized, navigated and restored. Screenshots go to --out.
#
# Usage: x11-probe.py --hello <dir> [--northwind <dir>] [--platform X11|Sdl] [--drop-platform X11|Sdl] --out <dir>
# DISPLAY must name a running server (Xvfb) with a window manager (openbox) for the window-manager checks.
#
# --part desktop: what a desktop session's window manager does with the window (decorations, activation, popups that
# do not take it and sit where they belong, a dialog centered on its owner, minimize, maximize to the monitor's work
# area, moves; --position/--move-to put the window on a given monitor, --expect-scale checks HiDPI). --part ime: a
# real input method (IBus or Fcitx through XMODIFIERS, with a Pinyin engine active) composes "nihao" in place and
# commits it with space (--ime-expect: the committed text). --part opacity: Window.Opacity as _NET_WM_WINDOW_OPACITY
# (0.5, 0.25, removed at 1), the blend on the screen under a compositing window manager, Motion's window-open and
# window-close sampled frame by frame, and a popup with half-transparent content (--platform Sdl: SDL_SetWindowOpacity,
# which sets the same property). Run under Xfce, KWin, Mutter and openbox with
# eng/WPF-NT/x11-desktops.sh.
import argparse, ctypes, os, re, subprocess, sys, time

parser = argparse.ArgumentParser()
parser.add_argument("--hello", required=True)
parser.add_argument("--northwind")
parser.add_argument("--platform", default="X11")
parser.add_argument("--drop-platform", default=None)
parser.add_argument("--out", required=True)
parser.add_argument("--part", default="all")
parser.add_argument("--tag", default="", help="prefix of the check names and screenshots (desktop part)")
parser.add_argument("--position", default=None, help="x,y: where the desktop part's window goes (logical units)")
parser.add_argument("--move-to", default=None, help="x,y: where the window manager moves it (device pixels; another monitor)")
parser.add_argument("--expect-scale", default=None, help="the scale WPF must report (desktop part)")
parser.add_argument("--no-wm-monitor", action="store_true",
                    help="the window manager does not see the RandR monitors (Xvfb): maximize covers the screen")
parser.add_argument("--dpi-change-conf", default=None, help="xsettingsd's configuration file (dpichange part)")
parser.add_argument("--ime-expect", default="你好", help="the text the input method commits for nihao + space (ime part)")
parser.add_argument("--ime-preedit", default="inplace", choices=["inplace", "window"],
                    help="inplace: on-the-spot (IBus; WPF shows the preedit); window: over-the-spot (Fcitx 5's XIM default; the input method's window at the caret)")
args = parser.parse_args()
os.makedirs(args.out, exist_ok=True)

x11 = ctypes.CDLL("libX11.so.6")
xtst = ctypes.CDLL("libXtst.so.6")
x11.XOpenDisplay.restype = ctypes.c_void_p
x11.XStringToKeysym.restype = ctypes.c_ulong
x11.XKeysymToKeycode.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
x11.XFlush.argtypes = [ctypes.c_void_p]
x11.XDisplayWidth.argtypes = [ctypes.c_void_p, ctypes.c_int]
x11.XDisplayHeight.argtypes = [ctypes.c_void_p, ctypes.c_int]
xtst.XTestFakeMotionEvent.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_ulong]
xtst.XTestFakeButtonEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
xtst.XTestFakeKeyEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
display = x11.XOpenDisplay(None)
if not display:
    sys.exit("x11-probe: cannot open the display")

results = []
failures = 0


def check(name, ok, detail=""):
    global failures
    line = ("PASS " if ok else "FAIL ") + name + ((" " + detail) if detail else "")
    print(line, flush=True)
    results.append(line)
    if not ok:
        failures += 1


def flush(pause=0.05):
    x11.XFlush(display)
    time.sleep(pause)


_xinerama_heads = None
_pointer = [None]


def xinerama_heads():
    global _xinerama_heads
    if _xinerama_heads is None:
        x = subprocess.run(["xdpyinfo", "-ext", "XINERAMA"], capture_output=True, text=True).stdout
        found = [tuple(int(v) for v in m) for m in re.findall(r"head #\d+: (\d+)x(\d+) @ (-?\d+),(-?\d+)", x)]
        _xinerama_heads = found if len(found) > 1 else []
    return _xinerama_heads


def head_of(x, y):
    for i, (w, h, hx, hy) in enumerate(xinerama_heads()):
        if hx <= x < hx + w and hy <= y < hy + h:
            return i
    return 0


def move(x, y, pause=0.05):
    # Servers with several X screens under Xinerama (Xephyr): XTest motion does not cross to another screen; the
    # pointer is warped there first.
    if xinerama_heads() and (_pointer[0] is None or head_of(*_pointer[0]) != head_of(x, y)):
        subprocess.run(["xdotool", "mousemove", str(int(x)), str(int(y))], capture_output=True)
    xtst.XTestFakeMotionEvent(display, -1, int(x), int(y), 0)
    _pointer[0] = (int(x), int(y))
    flush(pause)


def button(number, down):
    xtst.XTestFakeButtonEvent(display, number, 1 if down else 0, 0)
    flush(0.05)


def click(x, y, number=1, pause=0.15):
    move(x, y, 0.1)
    button(number, True)
    time.sleep(0.05)
    button(number, False)
    time.sleep(pause)


def keycode(name):
    return x11.XKeysymToKeycode(display, x11.XStringToKeysym(name.encode()))


def key(name, *modifiers):
    for m in modifiers:
        xtst.XTestFakeKeyEvent(display, keycode(m), 1, 0)
    code = keycode(name)
    xtst.XTestFakeKeyEvent(display, code, 1, 0)
    xtst.XTestFakeKeyEvent(display, code, 0, 0)
    for m in reversed(modifiers):
        xtst.XTestFakeKeyEvent(display, keycode(m), 0, 0)
    flush(0.04)


NAMES = {" ": "space", ".": "period", ",": "comma", "!": "exclam", "-": "minus", "1": "1"}


def type_text(text):
    for ch in text:
        name = NAMES.get(ch, ch)
        shifted = ch.isupper() or ch in "!@#$%^&*()_+{}|:\"<>?~"
        key(name, *(["Shift_L"] if shifted else []))


def shot(name):
    subprocess.run(["import", "-window", "root", os.path.join(args.out, name)], check=False)


def output(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return ""


def wait_for(path, pattern, seconds=10):
    deadline = time.time() + seconds
    while time.time() < deadline:
        if re.search(pattern, output(path), re.M):
            return True
        time.sleep(0.1)
    return False


def count(path, pattern):
    return len(re.findall(pattern, output(path), re.M))


def clip(selection, text=None):
    if text is None:
        r = subprocess.run(["xclip", "-o", "-selection", selection], capture_output=True, timeout=10)
        return r.stdout.decode("utf-8", "replace")
    # xclip serves (in the foreground) until it is killed: a clipboard manager (mutter, KDE's Klipper) reads the
    # selection too, so one request (-loops 1) is not enough.
    p = subprocess.Popen(["xclip", "-quiet", "-i", "-selection", selection], stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    p.stdin.write(text.encode())
    p.stdin.close()
    return p


def start(app_dir, dll, extra_env, stdout, stderr, arguments=()):
    env = dict(os.environ)
    env.update(extra_env)
    return subprocess.Popen(["dotnet", os.path.join(app_dir, dll), *arguments], env=env,
                            stdout=open(stdout, "w"), stderr=open(stderr, "w"))


def xprop(window_id, prop):
    r = subprocess.run(["xprop", "-id", window_id, prop], capture_output=True, text=True)
    return r.stdout.strip()


def find_window(name, seconds=20):
    deadline = time.time() + seconds
    while time.time() < deadline:
        r = subprocess.run(["xdotool", "search", "--name", name], capture_output=True, text=True)
        ids = [line for line in r.stdout.split() if line]
        if ids:
            return ids[-1]
        time.sleep(0.3)
    return None


def client_origin(window_id):
    r = subprocess.run(["xwininfo", "-id", window_id], capture_output=True, text=True)
    x = re.search(r"Absolute upper-left X:\s+(-?\d+)", r.stdout)
    y = re.search(r"Absolute upper-left Y:\s+(-?\d+)", r.stdout)
    return (int(x.group(1)), int(y.group(1))) if x and y else (0, 0)


def close_window(window_id):
    # WM_DELETE_WINDOW through the window manager's close (_NET_CLOSE_WINDOW: every EWMH window manager; Alt+F4 is a
    # global shortcut some do not handle without their desktop's daemons, KWin's kglobalaccel).
    subprocess.run(["wmctrl", "-i", "-c", window_id], capture_output=True)


platform = args.platform
env = {"HELLO_XAML": "Probe.xaml", "HELLO_TRACE": "1", "WPFNT_PLATFORM": platform}

# --- HelloWindow (Probe.xaml) ---------------------------------------------------------------------------------------
if args.part in ("all", "hello"):
    out = os.path.join(args.out, "hello-stdout.txt")
    err = os.path.join(args.out, "hello-stderr.txt")
    hello = start(args.hello, "HelloWindow.dll", env, out, err)
    started = wait_for(out, r"^AT Banner", 90)
    check("hello: window shown and laid out", started)
    time.sleep(1.5)
    shot("01-hello-start.png")
    at = {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(out))}
    scale = float(re.search(r"SCALE ([\d.]+)", output(out)).group(1)) if re.search(r"SCALE ([\d.]+)", output(out)) else 1.0
    check("hello: on the %s platform" % platform, re.search(r"PLATFORM " + ("SDL" if platform.lower() == "sdl" else platform), output(out)) is not None)
    hello_id = find_window("WPF NT platform probe")
    if hello_id and platform.upper() == "X11":
        check("x11: _NET_WM_NAME, WM_CLASS and _NET_WM_PID", "WPF NT platform probe" in xprop(hello_id, "_NET_WM_NAME")
              and "hellowindow" in xprop(hello_id, "WM_CLASS").lower() and str(hello.pid) in xprop(hello_id, "_NET_WM_PID"),
              xprop(hello_id, "WM_CLASS"))
        check("x11: WM_DELETE_WINDOW and _NET_WM_PING", "WM_DELETE_WINDOW" in xprop(hello_id, "WM_PROTOCOLS") and "_NET_WM_PING" in xprop(hello_id, "WM_PROTOCOLS"))
        check("x11: XdndAware", "XdndAware(ATOM)" in xprop(hello_id, "XdndAware"))

    if started and "CountButton" in at:
        b = at["CountButton"]
        click(*b)
        time.sleep(0.4)
        click(*b)
        deadline = time.time() + 3
        while count(out, r"^Click$") < 2 and time.time() < deadline:
            time.sleep(0.1)
        check("mouse: two clicks on the button", count(out, r"^Click$") >= 2, "(%d clicks)" % count(out, r"^Click$"))

        # Tooltip: WPF shows none after a click until the pointer leaves the button.
        move(*at["Banner"])
        time.sleep(0.3)
        move(b[0] + 3, b[1] + 2)
        move(b[0] + 5, b[1] + 3)
        time.sleep(1.8)
        shot("02-hello-tooltip.png")
        tooltip = subprocess.run(["xdotool", "search", "--onlyvisible", "--class", "hellowindow"], capture_output=True, text=True).stdout.split()
        if platform.upper() == "X11":
            types = " ".join(xprop(w, "_NET_WM_WINDOW_TYPE") for w in tooltip)
            check("x11: tooltip is a _NET_WM_WINDOW_TYPE_TOOLTIP window", "TOOLTIP" in types, "(%d windows)" % len(tooltip))

        # Typing.
        i = at["Input"]
        click(*i)
        key("a", "Control_L")
        type_text("Hello X11!")
        check("keyboard: typed text", wait_for(out, r"TEXT Hello X11!", 5))
        shot("03-hello-typed.png")

        # Clipboard both ways.
        key("a", "Control_L")
        key("c", "Control_L")
        time.sleep(0.3)
        copied = clip("clipboard")
        check("clipboard: WPF copy reaches xclip", copied == "Hello X11!", "(clipboard: %r)" % copied)

        # Primary selection: the selected text is offered (Ctrl+A selected it).
        primary = clip("primary")
        check("primary: selected text reaches xclip", primary == "Hello X11!", "(primary: %r)" % primary)

        server = clip("clipboard", "pasted from xclip")
        time.sleep(0.3)
        click(*i)
        key("a", "Control_L")
        key("v", "Control_L")
        check("clipboard: xclip text pastes into WPF", wait_for(out, r"TEXT pasted from xclip", 5))
        server.kill()

        # Middle button pastes the primary selection of another application.
        key("End")
        server = clip("primary", " +primary")
        time.sleep(0.3)
        rect_right = i[0] + int(150 * scale)
        click(rect_right, i[1], number=2)
        check("primary: middle click pastes xclip's selection", wait_for(out, r"TEXT pasted from xclip \+primary", 5), "(last: %s)" % (re.findall(r"TEXT .*", output(out)) or ["-"])[-1])
        server.kill()

        # Check box.
        click(*at["Check"])
        check("mouse: check box", wait_for(out, r"CHECK True", 3))

        # Combo box popup.
        cb = at["Combo"]
        click(*cb)
        time.sleep(0.8)
        shot("04-hello-combo-open.png")
        item = int(20 * scale)
        click(cb[0], cb[1] + int(12 * scale) + item + item // 2)
        check("popup: combo box item chosen", wait_for(out, r"COMBO 1", 3))
        shot("05-hello-combo-chosen.png")

        # Wheel and double click on the list.
        lst = at["List"]
        move(*lst)
        button(5, True)
        button(5, False)
        check("mouse: wheel", wait_for(out, r"WHEEL -120", 3))
        move(*lst)
        button(1, True); button(1, False); time.sleep(0.05); button(1, True); button(1, False)
        check("mouse: double click", wait_for(out, r"DOUBLECLICK", 3))

        # Menu with a submenu.
        f = at["FileMenu"]
        click(*f)
        time.sleep(0.7)
        move(f[0] + int(30 * scale), f[1] + int(48 * scale))
        time.sleep(0.9)
        shot("06-hello-menu.png")
        key("Escape")
        key("Escape")
        time.sleep(0.3)

        # Modal dialog.
        d = at["DialogButton"]
        click(*d)
        dialog = wait_for(out, r"DIALOG OPEN AT OK", 10)
        time.sleep(0.5)
        check("dialog: opened", dialog)
        time.sleep(0.8)
        shot("07-hello-dialog.png")
        dialog_id = find_window("Probe dialog", 3)
        if dialog_id and platform.upper() == "X11":
            check("x11: dialog is transient for its owner, modal, a dialog",
                  "window id" in xprop(dialog_id, "WM_TRANSIENT_FOR") and "MODAL" in xprop(dialog_id, "_NET_WM_STATE")
                  and "DIALOG" in xprop(dialog_id, "_NET_WM_WINDOW_TYPE"),
                  "(%s; %s)" % (xprop(dialog_id, "_NET_WM_STATE"), xprop(dialog_id, "_NET_WM_WINDOW_TYPE")))
        before = count(out, r"^Click$")
        click(*b)
        time.sleep(0.4)
        check("dialog: owner disabled", count(out, r"^Click$") == before)
        m = re.search(r"DIALOG OPEN AT OK (-?\d+) (-?\d+)", output(out))
        if m:
            click(int(m.group(1)), int(m.group(2)))
        check("dialog: closed with its result", wait_for(out, r"DIALOG RESULT True", 5))
        time.sleep(0.5)
        shot("08-hello-after-dialog.png")

        # Drag and drop: text dragged out of this window into another process's window (XDND).
        drop_platform = args.drop_platform or platform
        dout = os.path.join(args.out, "drop-stdout.txt")
        derr = os.path.join(args.out, "drop-stderr.txt")
        drop_env = dict(env)
        drop_env.update({"WPFNT_PLATFORM": drop_platform, "HELLO_POSITION": "700,120"})
        target = start(args.hello, "HelloWindow.dll", drop_env, dout, derr)
        if wait_for(dout, r"^AT Input", 60):
            time.sleep(1)
            t = [tuple(map(int, m)) for m in re.findall(r"AT Input (-?\d+) (-?\d+)", output(dout))][-1]
            click(*i)
            key("a", "Control_L")
            time.sleep(0.2)
            # Press on the selection and drag in steps (WPF starts the drag after the drag distance).
            start_x, start_y = i[0] - int(200 * scale), i[1]
            move(start_x, start_y, 0.1)
            button(1, True)
            for step in range(1, 25):
                move(start_x + (t[0] - start_x) * step / 24, start_y + (t[1] - start_y) * step / 24, 0.05)
            time.sleep(0.5)
            shot("09-drag-over-target.png")
            button(1, False)
            dropped = wait_for(dout, r"TEXT .*pasted from xclip", 5)
            check("dnd: text dragged out into %s window" % drop_platform, dropped, "(target: %s)" % (re.findall(r"TEXT .*", output(dout)) or ["-"])[-1])
            time.sleep(0.5)
            shot("10-drag-dropped.png")
        else:
            check("dnd: drop target window shown", False)
        target_id = find_window("WPF NT platform probe", 2)
        target.terminate()
        try:
            target.wait(10)
        except subprocess.TimeoutExpired:
            target.kill()

        # Close through the window manager (WM_DELETE_WINDOW).
        if hello_id:
            close_window(hello_id)
        check("wm: close request closes the window", wait_for(out, r"^Closed", 10))

    try:
        hello.wait(15)
        check("hello: process exits cleanly", hello.returncode == 0, "(exit code %s)" % hello.returncode)
    except subprocess.TimeoutExpired:
        check("hello: process exits", False)
        hello.kill()

# --- Drag and drop of every shared format between two processes (DragDrop.xaml) -------------------------------------
if args.part in ("all", "hello", "dnd"):
    rich_env = {"HELLO_XAML": "DragDrop.xaml", "WPFNT_PLATFORM": platform}
    sout, serr = os.path.join(args.out, "dnd-source-stdout.txt"), os.path.join(args.out, "dnd-source-stderr.txt")
    tout, terr = os.path.join(args.out, "dnd-target-stdout.txt"), os.path.join(args.out, "dnd-target-stderr.txt")
    source_app = start(args.hello, "HelloWindow.dll", rich_env, sout, serr)
    target_env = dict(rich_env)
    target_env.update({"WPFNT_PLATFORM": args.drop_platform or platform, "HELLO_POSITION": "520,300"})
    target_app = start(args.hello, "HelloWindow.dll", target_env, tout, terr)
    if wait_for(sout, r"^AT DragSource", 60) and wait_for(tout, r"^AT DropTarget", 60):
        time.sleep(1)
        s = [tuple(map(int, m)) for m in re.findall(r"AT DragSource (-?\d+) (-?\d+)", output(sout))][-1]
        t = [tuple(map(int, m)) for m in re.findall(r"AT DropTarget (-?\d+) (-?\d+)", output(tout))][-1]
        move(*s, 0.2)
        button(1, True)
        for step in range(1, 25):
            move(s[0] + (t[0] - s[0]) * step / 24, s[1] + (t[1] - s[1]) * step / 24, 0.05)
        time.sleep(0.5)
        button(1, False)
        dropped = wait_for(tout, r"^DROP ", 5)
        line = (re.findall(r"DROP .*", output(tout)) or ["-"])[-1]
        check("dnd: text, HTML, file, image and a custom format dragged between processes",
              dropped and re.search(r"custom=[0-9A-F]+ ", line) is not None and "html=True" in line and "image=48x32" in line
              and re.search(r"files=\S", line) is not None and re.search(r"text=\S", line) is not None, "(%s)" % line)
        time.sleep(0.5)
        shot("10b-rich-drop.png")
    else:
        check("dnd: drag-and-drop windows shown", False)
    for p in (source_app, target_app):
        p.terminate()
        try:
            p.wait(10)
        except subprocess.TimeoutExpired:
            p.kill()

# --- NorthwindDashboard ---------------------------------------------------------------------------------------------
if args.northwind and args.part in ("all", "northwind"):
    nout = os.path.join(args.out, "northwind-stdout.txt")
    nerr = os.path.join(args.out, "northwind-stderr.txt")
    northwind = start(args.northwind, "NorthwindDashboard.dll", {"WPFNT_PLATFORM": platform}, nout, nerr, ["--size", "1000x640"])
    window_id = find_window("Northwind", 60)
    time.sleep(8)
    check("northwind: running", northwind.poll() is None and window_id is not None, "(exit %s)" % northwind.poll())
    shot("11-northwind.png")
    if northwind.poll() is None and window_id:
        # Maximized through the window manager (_NET_WM_STATE), then the Sales view from the sidebar.
        try:
            subprocess.run(["xdotool", "windowactivate", "--sync", window_id], capture_output=True, timeout=10)
        except subprocess.TimeoutExpired:
            pass
        subprocess.run(["wmctrl", "-i", "-r", window_id, "-b", "add,maximized_vert,maximized_horz"], capture_output=True)
        time.sleep(4)
        state = xprop(window_id, "_NET_WM_STATE")
        check("northwind: maximized", "MAXIMIZED_VERT" in state and northwind.poll() is None, "(%s)" % state)
        shot("12-northwind-maximized.png")
        ox, oy = client_origin(window_id)
        ns = float(args.expect_scale or 1)
        click(ox + int(30 * ns), oy + int(177 * ns))
        deadline = time.time() + 8
        title = ""
        while time.time() < deadline:
            title = xprop(window_id, "_NET_WM_NAME") if platform.upper() == "X11" else xprop(window_id, "WM_NAME")
            if "Sales" in title:
                break
            time.sleep(0.2)
        check("northwind: Sales view from the sidebar", "Sales" in title, "(title %s)" % title)
        time.sleep(2)
        shot("13-northwind-sales.png")
        subprocess.run(["wmctrl", "-i", "-r", window_id, "-b", "remove,maximized_vert,maximized_horz"], capture_output=True)
        time.sleep(3)
        shot("14-northwind-restored.png")
        close_window(window_id)
        try:
            northwind.wait(15)
            check("northwind: closes cleanly", northwind.returncode == 0, "(exit code %s)" % northwind.returncode)
        except subprocess.TimeoutExpired:
            check("northwind: closes", False)
            northwind.kill()

# --- WindowChrome (Native.xaml): no decorations, the caption moves, the border resizes, maximize ---------------------
def geometry(window_id):
    r = subprocess.run(["xwininfo", "-id", window_id], capture_output=True, text=True)
    values = [re.search(pattern + r":\s+(-?\d+)", r.stdout) for pattern in ("Absolute upper-left X", "Absolute upper-left Y", "Width", "Height")]
    return tuple(int(v.group(1)) for v in values) if all(values) else (0, 0, 0, 0)


def drag(x0, y0, x1, y1, steps=12):
    move(x0, y0, 0.2)
    button(1, True)
    time.sleep(0.2)
    for i in range(1, steps + 1):
        move(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, 0.04)
    time.sleep(0.2)
    button(1, False)
    time.sleep(0.8)


def double_click(x, y):
    move(x, y, 0.1)
    for _ in range(2):
        button(1, True)
        button(1, False)
    time.sleep(1.5)


if args.part in ("all", "chrome"):
    cout = os.path.join(args.out, "chrome-stdout.txt")
    cerr = os.path.join(args.out, "chrome-stderr.txt")
    chrome = start(args.hello, "HelloWindow.dll", {**env, "HELLO_XAML": "Native.xaml"}, cout, cerr)
    started = wait_for(cout, r"^AT MaxButton", 90)
    check("chrome: window shown", started)
    chrome_id = find_window("WPF NT native probe")
    time.sleep(1.5)
    if started and chrome_id:
        at = {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(cout))}
        if platform.upper() == "X11":
            check("chrome: no decorations (_MOTIF_WM_HINTS)", re.search(r"= 0x3, 0x\w+, 0x0,", xprop(chrome_id, "_MOTIF_WM_HINTS")) is not None,
                  xprop(chrome_id, "_MOTIF_WM_HINTS"))
        x, y, w, h = geometry(chrome_id)
        shot("21-chrome.png")
        drag(x + 200, y + 18, x + 260, y + 58)
        mx, my, mw, mh = geometry(chrome_id)
        check("chrome: dragging the title bar moves the window", mx - x >= 50 and my - y >= 30, "(%d,%d -> %d,%d)" % (x, y, mx, my))
        check("chrome: WPF told of the move", wait_for(cout, r"^MOVED", 3))
        shot("22-chrome-moved.png")
        drag(mx + mw - 2, my + 200, mx + mw + 78, my + 200)
        rx, ry, rw, rh = geometry(chrome_id)
        check("chrome: dragging the right border resizes the window", rw - mw >= 60, "(%d -> %d)" % (mw, rw))
        lw = round(rw / float(args.expect_scale or 1))
        check("chrome: WPF laid out at the new size", wait_for(cout, r"^SIZE (%d|%d|%d) " % (lw - 1, lw, lw + 1), 3), "(width %d, %d logical)" % (rw, lw))
        shot("23-chrome-resized.png")
        double_click(rx + 200, ry + 18)
        check("chrome: a double click on the caption maximizes", wait_for(cout, r"^STATE Maximized", 5), xprop(chrome_id, "_NET_WM_STATE"))
        shot("24-chrome-maximized.png")
        gx, gy, gw, gh = geometry(chrome_id)
        double_click(gx + 200, gy + 18)
        check("chrome: and again restores", wait_for(cout, r"^STATE Normal", 5) and geometry(chrome_id)[2] < gw, str(geometry(chrome_id)))
        # The custom maximize button (its click reaches WPF: SystemCommands.MaximizeWindow).
        time.sleep(0.5)
        nx, ny, nw, nh = geometry(chrome_id)
        cs = float(args.expect_scale or 1)
        click(nx + nw - int(69 * cs), ny + int(18 * cs))
        time.sleep(1.5)
        states = re.findall(r"MAXBUTTON CLICK|STATE \w+", output(cout))
        check("chrome: the custom maximize button maximizes", "MAXBUTTON CLICK" in states and states[-1] == "STATE Maximized", "(%s)" % states[-3:])
        shot("25-chrome-maximize-button.png")
        close_window(chrome_id)
    try:
        chrome.wait(15)
    except subprocess.TimeoutExpired:
        chrome.kill()

if args.part in ("all", "dragmove"):
    # Window.DragMove from the caption of a borderless window (OrderDialog's caption): the window manager moves it
    # (_NET_WM_MOVERESIZE), on SDL WPF NT moves it with the pointer.
    dout = os.path.join(args.out, "dragmove-stdout.txt")
    derr = os.path.join(args.out, "dragmove-stderr.txt")
    dm = start(args.hello, "HelloWindow.dll", {**env, "HELLO_XAML": "DragMove.xaml"}, dout, derr)
    started = wait_for(dout, r"^AT MoveCaption", 90)
    check("dragmove: window shown", started)
    dm_id = find_window("WPF NT DragMove probe")
    time.sleep(1.5)
    if started and dm_id:
        x, y, w, h = geometry(dm_id)
        shot("31-dragmove.png")
        drag(x + 150, y + 20, x + 260, y + 90)
        time.sleep(0.5)
        mx, my, mw, mh = geometry(dm_id)
        check("dragmove: dragging the caption moves the window", mx - x >= 80 and my - y >= 50, "(%d,%d -> %d,%d; %s)" % (x, y, mx, my, re.findall(r"DRAGMOVE.*", output(dout))[-2:]))
        check("dragmove: WPF told of the move (Left, Top)", wait_for(dout, r"^MOVED", 3), "(%s)" % (re.findall(r"^MOVED.*", output(dout), re.M) or ["-"])[-1])
        check("dragmove: the button is released after the move (as Win32's DragMove)", wait_for(dout, r"^CAPTION UP|left=Released", 3), "(%s)" % re.findall(r"DRAGMOVE RETURNED.*|CAPTION UP.*", output(dout))[-2:])
        shot("32-dragmove-moved.png")
        # The window takes clicks again: a second drag moves it back.
        drag(mx + 150, my + 20, mx + 70, my + 10)
        time.sleep(0.5)
        bx, by, bw, bh = geometry(dm_id)
        check("dragmove: a second drag moves it again", mx - bx >= 50, "(%d,%d -> %d,%d)" % (mx, my, bx, by))
        close_window(dm_id)
    try:
        dm.wait(15)
    except subprocess.TimeoutExpired:
        dm.kill()

# --- Desktop: the window manager's decorations, states, activation, placement of dialogs and popups -------------------
def active_window():
    m = re.search(r"window id # (0x[0-9a-f]+)", subprocess.run(["xprop", "-root", "_NET_ACTIVE_WINDOW"], capture_output=True, text=True).stdout)
    return int(m.group(1), 16) if m else 0


def longs(window_id, prop, root=False):
    r = subprocess.run(["xprop", "-root", prop] if root else ["xprop", "-id", window_id, prop], capture_output=True, text=True).stdout
    return [int(v) for v in re.findall(r"-?\d+", r.split("=", 1)[1])] if "=" in r else []


def monitors():
    # xrandr --listmonitors: " 0: +*name 1280/338x800/211+0+0  name"
    r = subprocess.run(["xrandr", "--listmonitors"], capture_output=True, text=True).stdout
    found = [tuple(int(v) for v in m) for m in re.findall(r"(\d+)/\d+x(\d+)/\d+\+(-?\d+)\+(-?\d+)", r)]  # w, h, x, y
    # Xinerama heads RandR does not describe (Xephyr with several screens).
    x = subprocess.run(["xdpyinfo", "-ext", "XINERAMA"], capture_output=True, text=True).stdout
    heads = [tuple(int(v) for v in m) for m in re.findall(r"head #\d+: (\d+)x(\d+) @ (-?\d+),(-?\d+)", x)]
    return heads if len(heads) > len(found) else found


def monitor_of(x, y):
    for w, h, mx, my in monitors():
        if mx <= x < mx + w and my <= y < my + h:
            return (mx, my, w, h)
    return None


def app_popups(pid):
    # Override-redirect windows of the process that are mapped (popups, menus, tooltips).
    found = []
    tree = subprocess.run(["xwininfo", "-root", "-children"], capture_output=True, text=True).stdout
    for wid in re.findall(r"^\s+(0x[0-9a-f]+)", tree, re.M):
        info = subprocess.run(["xwininfo", "-id", wid], capture_output=True, text=True).stdout
        if "Override Redirect State: yes" in info and "Map State: IsViewable" in info and str(pid) in xprop(wid, "_NET_WM_PID"):
            found.append((wid, geometry(wid)))
    return found


def wait_until(predicate, seconds=5):
    deadline = time.time() + seconds
    while time.time() < deadline:
        if predicate():
            return True
        time.sleep(0.1)
    return predicate()


def last(path, pattern):
    found = re.findall(pattern, output(path), re.M)
    return found[-1] if found else None


if args.part in ("desktop",):
    tag = args.tag
    dout = os.path.join(args.out, "desktop-stdout.txt")
    derr = os.path.join(args.out, "desktop-stderr.txt")
    denv = dict(env)
    if args.position:
        denv["HELLO_POSITION"] = args.position
    app = start(args.hello, "HelloWindow.dll", denv, dout, derr)
    started = wait_for(dout, r"^SCALE", 90)
    check(tag + "desktop: window shown", started)
    wid = find_window("WPF NT platform probe")
    time.sleep(1)
    if started and wid:
        at = {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(dout))}
        scale = float(re.search(r"SCALE ([\d.]+)", output(dout)).group(1))
        check(tag + "desktop: scale %s" % args.expect_scale, args.expect_scale is None or abs(scale - float(args.expect_scale)) < 0.01, "(scale %s)" % scale)
        x, y, w, h = geometry(wid)
        check(tag + "desktop: client size is 560x520 logical", abs(w - 560 * scale) <= 2 and abs(h - 520 * scale) <= 2, "(%dx%d at %s)" % (w, h, scale))
        if args.position:
            px, py = (float(v) * scale for v in args.position.split(","))
            check(tag + "desktop: placed where asked", abs(x - px) <= 2 and abs(y - py) <= 2, "(%d,%d; asked %d,%d)" % (x, y, px, py))
        frame = longs(wid, "_NET_FRAME_EXTENTS")
        check(tag + "desktop: decorated by the window manager (_NET_FRAME_EXTENTS)", len(frame) == 4 and frame[2] > 0, str(frame))
        shot(tag + "d01-start.png")
        check(tag + "desktop: active (_NET_ACTIVE_WINDOW) and told WPF", wait_until(lambda: active_window() == int(wid), 5) and wait_for(dout, r"^Activated", 3),
              "(active 0x%x, window %s)" % (active_window(), hex(int(wid))))

        # Combo box popup: below the combo box, the window keeps the focus.
        cb = at["Combo"]
        click(*cb)
        popups = []
        wait_until(lambda: len(app_popups(app.pid)) > 0, 3)
        popups = app_popups(app.pid)
        time.sleep(0.5)
        shot(tag + "d02-combo.png")
        if popups:
            px, py, pw, ph = popups[0][1]
            left = cb[0] - 60 * scale
            below = cb[1] + 11 * scale
            mon = monitor_of(*cb)
            inside = mon is None or (px >= mon[0] and py >= mon[1] and px + pw <= mon[0] + mon[2] and py + ph <= mon[1] + mon[3])
            check(tag + "popup: combo box list under the combo box, on its monitor", abs(px - left) <= 4 * scale and (abs(py - below) <= 6 * scale or abs(py + ph - (cb[1] - 11 * scale)) <= 6 * scale) and inside,
                  "(popup %d,%d %dx%d; combo center %d,%d; monitor %s)" % (px, py, pw, ph, cb[0], cb[1], mon))
        else:
            check(tag + "popup: combo box list shown", False)
        check(tag + "popup: does not take the activation", active_window() == int(wid), "(active 0x%x)" % active_window())
        key("Escape")
        time.sleep(0.4)

        # Menu: under its header.
        f = at["FileMenu"]
        click(*f)
        wait_until(lambda: len(app_popups(app.pid)) > 0, 3)
        popups = app_popups(app.pid)
        time.sleep(0.4)
        shot(tag + "d03-menu.png")
        if popups:
            px, py, pw, ph = popups[0][1]
            check(tag + "popup: menu under its header", abs(px - (f[0] - 20 * scale)) <= 20 * scale and 0 <= py - f[1] <= 20 * scale, "(menu %d,%d; header %d,%d)" % (px, py, f[0], f[1]))
        else:
            check(tag + "popup: menu shown", False)
        check(tag + "popup: menu does not take the activation", active_window() == int(wid))
        key("Escape")
        key("Escape")
        time.sleep(0.4)

        # Tooltip near the pointer.
        b = at["CountButton"]
        move(*at["Banner"])
        time.sleep(0.3)
        move(b[0] + 3, b[1] + 2)
        move(b[0] + 5, b[1] + 3)
        wait_until(lambda: len(app_popups(app.pid)) > 0, 3)
        popups = app_popups(app.pid)
        shot(tag + "d04-tooltip.png")
        if popups:
            px, py, pw, ph = popups[0][1]
            check(tag + "popup: tooltip below the pointer", abs(px - (b[0] + 5)) <= 30 * scale and 0 <= py - (b[1] + 3) <= 40 * scale, "(tooltip %d,%d; pointer %d,%d)" % (px, py, b[0] + 5, b[1] + 3))
        else:
            check(tag + "popup: tooltip shown", False)
        move(*at["Banner"])
        time.sleep(0.3)

        # Modal dialog: centered on its owner, active; the owner active again after it.
        before_dialog = output(dout).count("DIALOG OPEN")
        click(*at["DialogButton"])
        wait_until(lambda: output(dout).count("DIALOG OPEN") > before_dialog, 10)
        did = find_window("Probe dialog", 5)
        time.sleep(1)
        shot(tag + "d05-dialog.png")
        if did:
            ox, oy, ow, oh = geometry(wid)
            dx, dy, dw, dh = geometry(did)
            dframe = longs(did, "_NET_FRAME_EXTENTS") or [0, 0, 0, 0]
            oframe = longs(wid, "_NET_FRAME_EXTENTS") or [0, 0, 0, 0]
            # WPF centers the window (frame included) on the owner's window (frame included).
            ocx, ocy = ox - oframe[0] + (ow + oframe[0] + oframe[1]) / 2, oy - oframe[2] + (oh + oframe[2] + oframe[3]) / 2
            dcx, dcy = dx - dframe[0] + (dw + dframe[0] + dframe[1]) / 2, dy - dframe[2] + (dh + dframe[2] + dframe[3]) / 2
            check(tag + "dialog: centered on its owner", abs(ocx - dcx) <= 8 * scale and abs(ocy - dcy) <= 8 * scale,
                  "(owner center %d,%d; dialog center %d,%d)" % (ocx, ocy, dcx, dcy))
            check(tag + "dialog: active", wait_until(lambda: active_window() == int(did), 3), "(active 0x%x, dialog %s)" % (active_window(), hex(int(did))))
            key("Return")
            check(tag + "dialog: Enter closes it with its result", wait_for(dout, r"DIALOG RESULT True", 5))
            check(tag + "dialog: the owner is active again", wait_until(lambda: active_window() == int(wid), 3), "(active 0x%x)" % active_window())
        else:
            check(tag + "dialog: shown", False)

        # Typing after the dialog (keyboard focus back in the owner).
        click(*at["Input"])
        key("a", "Control_L")
        type_text("after dialog")
        check(tag + "keyboard: typing after the dialog", wait_for(dout, r"TEXT after dialog", 5))

        # Minimize through the window manager, restore by activating.
        subprocess.run(["xdotool", "windowminimize", wid], capture_output=True)
        check(tag + "wm: minimized (WindowState and _NET_WM_STATE_HIDDEN)", wait_for(dout, r"^STATE Minimized", 5) and "HIDDEN" in xprop(wid, "_NET_WM_STATE"), xprop(wid, "_NET_WM_STATE"))
        shot(tag + "d06-minimized.png")
        subprocess.run(["wmctrl", "-i", "-a", wid], capture_output=True)
        check(tag + "wm: restored by activation", wait_until(lambda: last(dout, r"^STATE \w+") == "STATE Normal", 5) and "HIDDEN" not in xprop(wid, "_NET_WM_STATE"), xprop(wid, "_NET_WM_STATE"))
        time.sleep(0.5)

        # Maximize through the window manager: the client area fills the monitor's work area.
        normal = geometry(wid)
        subprocess.run(["wmctrl", "-i", "-r", wid, "-b", "add,maximized_vert,maximized_horz"], capture_output=True)
        maximized = wait_until(lambda: last(dout, r"^STATE \w+") == "STATE Maximized", 5)
        time.sleep(1.5)
        mx, my, mw, mh = geometry(wid)
        frame = longs(wid, "_NET_FRAME_EXTENTS") or [0, 0, 0, 0]
        mon = monitor_of(normal[0] + normal[2] // 2, normal[1] + normal[3] // 2) or (0, 0, 0, 0)
        if args.no_wm_monitor:
            mon = (0, 0, x11.XDisplayWidth(display, 0), x11.XDisplayHeight(display, 0))
        work = longs("", "_NET_WORKAREA", root=True)[:4]
        if work:
            wl, wt = max(mon[0], work[0]), max(mon[1], work[1])
            wr, wb = min(mon[0] + mon[2], work[0] + work[2]), min(mon[1] + mon[3], work[1] + work[3])
        else:
            wl, wt, wr, wb = mon[0], mon[1], mon[0] + mon[2], mon[1] + mon[3]
        outer = (mx - frame[0], my - frame[2], mx + mw + frame[1], my + mh + frame[3])
        check(tag + "wm: maximized fills the monitor's work area", maximized and abs(outer[0] - wl) <= 2 and abs(outer[2] - wr) <= 2 and abs(outer[3] - wb) <= 2 and abs(outer[1] - wt) <= 2,
              "(outer %s; work area %s)" % (outer, (wl, wt, wr, wb)))
        check(tag + "wm: WPF laid out at the maximized size", wait_for(dout, r"^STATE Maximized", 1), last(dout, r"^STATE \w+") or "")
        shot(tag + "d07-maximized.png")
        subprocess.run(["wmctrl", "-i", "-r", wid, "-b", "remove,maximized_vert,maximized_horz"], capture_output=True)
        restored = wait_until(lambda: last(dout, r"^STATE \w+") == "STATE Normal", 5)
        time.sleep(1)
        rg = geometry(wid)
        check(tag + "wm: restored to its size", restored and abs(rg[2] - normal[2]) <= 2 and abs(rg[3] - normal[3]) <= 2, "(%s -> %s)" % (normal, rg))

        # Moved by the window manager: WPF follows, popups open at the new place.
        target = args.move_to.split(",") if args.move_to else (str(normal[0] + int(80 * scale)), str(normal[1] + int(40 * scale)))
        subprocess.run(["xdotool", "windowmove", wid, target[0], target[1]], capture_output=True)
        time.sleep(1.5)
        ng = geometry(wid)
        check(tag + "wm: moved, WPF told (LocationChanged)", (ng[0], ng[1]) != (rg[0], rg[1]) and wait_for(dout, r"^MOVED", 3), "(%s -> %s)" % (rg[:2], ng[:2]))
        dxm, dym = ng[0] - rg[0], ng[1] - rg[1]
        cb2 = (cb[0] + dxm, cb[1] + dym)
        click(*cb2)
        wait_until(lambda: len(app_popups(app.pid)) > 0, 3)
        popups = app_popups(app.pid)
        shot(tag + "d08-moved-combo.png")
        if popups:
            px, py, pw, ph = popups[0][1]
            check(tag + "popup: at the combo box after the move", abs(px - (cb2[0] - 60 * scale)) <= 4 * scale, "(popup %d,%d; combo %d,%d)" % (px, py, cb2[0], cb2[1]))
        else:
            check(tag + "popup: shown after the move", False)
        key("Escape")
        time.sleep(0.3)
        if args.move_to:
            # Maximized on the monitor it was moved to.
            subprocess.run(["wmctrl", "-i", "-r", wid, "-b", "add,maximized_vert,maximized_horz"], capture_output=True)
            wait_until(lambda: last(dout, r"^STATE \w+") == "STATE Maximized", 5)
            time.sleep(1.5)
            mx, my, mw, mh = geometry(wid)
            mon2 = monitor_of(ng[0] + ng[2] // 2, ng[1] + ng[3] // 2)
            check(tag + "wm: maximized on the monitor it was moved to", mon2 is not None and mx >= mon2[0] and mx + mw <= mon2[0] + mon2[2] and mw >= mon2[2] - 20,
                  "(client %s; monitor %s)" % ((mx, my, mw, mh), mon2))
            shot(tag + "d09-maximized-second.png")
            subprocess.run(["wmctrl", "-i", "-r", wid, "-b", "remove,maximized_vert,maximized_horz"], capture_output=True)
            time.sleep(1)
        close_window(wid)
        check(tag + "wm: close request closes the window", wait_for(dout, r"^Closed", 10))
    try:
        app.wait(15)
    except subprocess.TimeoutExpired:
        app.kill()

# --- The scale changed while the application runs (XSETTINGS Xft/DPI through xsettingsd) ------------------------------
if args.part in ("dpichange",):
    tag = args.tag
    cout = os.path.join(args.out, "dpichange-stdout.txt")
    app = start(args.hello, "HelloWindow.dll", env, cout, os.path.join(args.out, "dpichange-stderr.txt"))
    started = wait_for(cout, r"^SCALE", 90)
    check(tag + "dpi: window shown at scale %s" % args.expect_scale, started and re.search(r"SCALE %s\b" % re.escape(str(args.expect_scale or 1)), output(cout)) is not None)
    if started and args.dpi_change_conf:
        time.sleep(1)
        with open(args.dpi_change_conf, "w") as f:
            f.write("Xft/DPI 147456\n")
        subprocess.run(["pkill", "-HUP", "xsettingsd"])
        check(tag + "dpi: Xft/DPI 144 reaches WPF (DpiChanged)", wait_for(cout, r"^DPICHANGED [\d.]+ 1\.5", 5), last(cout, r"^DPICHANGED .*") or "")
        time.sleep(1.5)
        shot(tag + "p01-after-change.png")
        with open(args.dpi_change_conf, "w") as f:
            f.write("Xft/DPI 196608\n")
        subprocess.run(["pkill", "-HUP", "xsettingsd"])
        check(tag + "dpi: and back to 192", wait_for(cout, r"^DPICHANGED 1\.5 2", 5), last(cout, r"^DPICHANGED .*") or "")
    app.terminate()
    try:
        app.wait(10)
    except subprocess.TimeoutExpired:
        app.kill()

# --- A real input method: XMODIFIERS names IBus or Fcitx, with a Pinyin engine active ---------------------------------
if args.part in ("ime",):
    tag = args.tag
    iout = os.path.join(args.out, "ime-stdout.txt")
    ierr = os.path.join(args.out, "ime-stderr.txt")
    app = start(args.hello, "HelloWindow.dll", env, iout, ierr)
    started = wait_for(iout, r"^SCALE", 90)
    check(tag + "ime: window shown (XMODIFIERS=%s)" % os.environ.get("XMODIFIERS", ""), started)
    if started:
        at = {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(iout))}
        time.sleep(1)
        click(*at["Input"])
        key("a", "Control_L")
        key("BackSpace")
        time.sleep(0.5)
        for ch in "nihao":
            key(ch)
            time.sleep(0.15)
        time.sleep(1)
        shot(tag + "i01-preedit.png")
        updates = re.findall(r"IME (?:START|UPDATE) '(.*)'", output(iout))
        if args.ime_preedit == "inplace":
            check(tag + "ime: composition shown in place (preedit)", any("n" in u or "你" in u for u in updates if u), "(updates %s)" % updates[-3:])
        else:
            check(tag + "ime: preedit in the input method's window, not in the text box", last(iout, r"^TEXT .*") in (None, "TEXT "), last(iout, r"^TEXT .*") or "")
        key("space")
        committed = wait_for(iout, r"^TEXT " + re.escape(args.ime_expect) + "$", 5)
        time.sleep(0.5)
        shot(tag + "i02-committed.png")
        check(tag + "ime: space commits %s" % args.ime_expect, committed, last(iout, r"^TEXT .*") or "")
        if args.ime_preedit == "inplace":
            # A composition ended by the commit: the next key starts a new one (WPF's TextInputStart).
            before = output(iout).count("IME START")
            key("n")
            check(tag + "ime: the next key starts a new composition", wait_until(lambda: output(iout).count("IME START") > before, 3))
            key("Escape")
    app.terminate()
    try:
        app.wait(10)
    except subprocess.TimeoutExpired:
        app.kill()

# --- Opacity: Window.Opacity as _NET_WM_WINDOW_OPACITY, blended by a compositing window manager ------------------------
# HelloWindow's OpacityProbe (HELLO_OPACITY): a red backdrop window, a blue window at opacity 0.5, 0.25, 1 and 0.5 over
# it, Motion's window-open and window-close (3 seconds each) and a popup with half-transparent content. The property is
# read on the client window; the screen pixels show the blend when a compositing manager owns _NET_WM_CM_S0 (KWin,
# Mutter, xfwm4 with its compositor, picom), and the unblended window otherwise.
x11.XDefaultRootWindow.restype = ctypes.c_ulong
x11.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
x11.XGetImage.restype = ctypes.c_void_p
x11.XGetImage.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_int, ctypes.c_int, ctypes.c_uint, ctypes.c_uint, ctypes.c_ulong, ctypes.c_int]
x11.XGetPixel.restype = ctypes.c_ulong
x11.XGetPixel.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_int]
x11.XDestroyImage.argtypes = [ctypes.c_void_p]
x11.XInternAtom.restype = ctypes.c_ulong
x11.XInternAtom.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int]
x11.XGetSelectionOwner.restype = ctypes.c_ulong
x11.XGetSelectionOwner.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
OPAQUE = 0xFFFFFFFF


def pixel(x, y):
    """The screen's color at (x, y) as shown (the root window's image includes a compositor's overlay)."""
    image = x11.XGetImage(display, x11.XDefaultRootWindow(display), int(x), int(y), 1, 1, 0xFFFFFFFF, 2)  # ZPixmap
    if not image:
        return (-1, -1, -1)
    p = x11.XGetPixel(image, 0, 0)
    x11.XDestroyImage(image)
    return ((p >> 16) & 255, (p >> 8) & 255, p & 255)


def near(color, expected, tolerance=24):
    return all(abs(a - b) <= tolerance for a, b in zip(color, expected))


def blend(alpha):
    # Blue at alpha over red.
    return (round(255 * (1 - alpha)), 0, round(255 * alpha))


def opacity_of(window_id):
    # None when the property is absent (an opaque window).
    values = longs(window_id, "_NET_WM_WINDOW_OPACITY") if window_id else []
    return values[0] / OPAQUE if values else None


def compositing():
    return x11.XGetSelectionOwner(display, x11.XInternAtom(display, b"_NET_WM_CM_S0", 0)) != 0


def crop_shot(name, box):
    x, y, w, h = box
    subprocess.run(["import", "-window", "root", "-crop", "%dx%d+%d+%d" % (w, h, x, y), "+repage", os.path.join(args.out, name)], check=False)


def sample_motion(name, path, end, shot_name, box):
    # The window is looked up for each sample: SDL recreates its X window once the window has a surface.
    samples, shot_taken = [], False
    deadline = time.time() + 15
    while time.time() < deadline and not re.search(end, output(path), re.M):
        value = opacity_of(find_window(name, 1))
        samples.append((value, pixel(*box[4])))
        if value is not None and 0.3 < value < 0.8 and not shot_taken:
            crop_shot(shot_name, box[:4])
            shot_taken = True
        time.sleep(0.12)
    return samples


if args.part in ("opacity",):
    tag = args.tag
    oout = os.path.join(args.out, tag + "opacity-stdout.txt")
    oerr = os.path.join(args.out, tag + "opacity-stderr.txt")
    app = start(args.hello, "HelloWindow.dll", {"HELLO_OPACITY": "1", "WPFNT_PLATFORM": platform}, oout, oerr)
    composited = compositing()
    print("compositing manager: %s" % ("yes" if composited else "no"), flush=True)
    ready = wait_for(oout, r"^AT ProbeCenter", 90)
    # On failure: the start of the error output (an unhandled exception's message comes first), then its end.
    err = output(oerr)
    check(tag + "opacity: probe windows shown on %s" % platform, ready, err if len(err) <= 1500 else err[:1100] + " ... " + err[-400:])
    if ready:
        at = {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(oout))}
        center, corner, back = at["ProbeCenter"], at["ProbeCorner"], at["Backdrop"]
        # The screenshot box: the probe window and the backdrop around it (and the point the motion samples read).
        box = (max(0, corner[0] - 200), max(0, corner[1] - 160), 720, 520, center)
        time.sleep(0.8)

        def phase(name, alpha, label):
            value = opacity_of(find_window("WPF NT opacity probe", 5))
            if alpha is None:
                check(tag + "opacity: %s: _NET_WM_WINDOW_OPACITY removed" % label, value is None, "(value %s)" % value)
            else:
                check(tag + "opacity: %s: _NET_WM_WINDOW_OPACITY %.2f" % (label, alpha), value is not None and abs(value - alpha) < 1e-6, "(value %s)" % value)
            seen = pixel(*center)
            expected = blend(1 if alpha is None else alpha) if composited else blend(1)
            check(tag + "opacity: %s: screen %s (%s)" % (label, expected, "blended by the compositor" if composited else "no compositor: unblended"),
                  near(seen, expected), "(pixel %s, backdrop %s)" % (seen, pixel(*back)))
            crop_shot("%sopacity-%s.png" % (tag, name), box[:4])

        check(tag + "opacity: backdrop red", near(pixel(*back), (255, 0, 0)), str(pixel(*back)))
        phase("half", 0.5, "0.5")
        check(tag + "opacity: quarter phase", wait_for(oout, r"^PHASE quarter", 10))
        time.sleep(0.8)
        phase("quarter", 0.25, "0.25")
        check(tag + "opacity: opaque phase", wait_for(oout, r"^PHASE opaque", 10))
        time.sleep(0.8)
        phase("opaque", None, "1 (opaque again)")
        check(tag + "opacity: translucent again", wait_for(oout, r"^PHASE translucent-again", 10))
        time.sleep(0.8)
        phase("half-again", 0.5, "0.5 again")
        wait_for(oout, r"^PHASE probe-closed", 10)
        time.sleep(0.8)
        check(tag + "opacity: closed: backdrop shows again", near(pixel(*center), (255, 0, 0)), str(pixel(*center)))

        # Motion's window-open: the property rises over the animation and is removed at its end.
        check(tag + "opacity: window-open started", wait_for(oout, r"^PHASE opening", 10))
        motion = "WPF NT opacity motion"
        samples = sample_motion(motion, oout, r"^PHASE opened", tag + "opacity-window-open.png", box)
        values = [v for v, _ in samples if v is not None]
        middle = [v for v in values if 0.02 < v < 0.98]
        check(tag + "opacity: window-open: several intermediate opacities", len(set(round(v, 3) for v in middle)) >= 3,
              "(%d samples: %s)" % (len(samples), ", ".join("%.2f" % v for v in values[:14])))
        check(tag + "opacity: window-open: rising", all(b >= a - 1e-9 for a, b in zip(values, values[1:])))
        if composited:
            reds = [s[0] for v, s in samples if v is not None and 0.1 < v < 0.9]
            check(tag + "opacity: window-open: the screen fades from red to blue", len(reds) >= 2 and max(reds) - min(reds) > 40,
                  "(red channel %s)" % reds[:12])
        time.sleep(0.6)
        check(tag + "opacity: window-open: opaque at the end (property removed)", opacity_of(find_window(motion, 5)) is None and near(pixel(*center), (0, 0, 255)),
              "(%s, %s; %s)" % (opacity_of(find_window(motion, 1)), pixel(*center), last(oout, r"^OPENED .*")))

        # window-close: the property falls; the window closes after the animation.
        check(tag + "opacity: window-close started", wait_for(oout, r"^PHASE closing", 10))
        samples = sample_motion(motion, oout, r"^PHASE motion-closed", tag + "opacity-window-close.png", box)
        values = [v for v, _ in samples if v is not None]
        middle = [v for v in values if 0.02 < v < 0.98]
        check(tag + "opacity: window-close: several intermediate opacities", len(set(round(v, 3) for v in middle)) >= 3,
              "(%d samples: %s)" % (len(samples), ", ".join("%.2f" % v for v in values[:14])))
        check(tag + "opacity: window-close: falling", all(b <= a + 1e-9 for a, b in zip(values, values[1:])))
        if composited:
            reds = [s[0] for v, s in samples if v is not None and 0.1 < v < 0.9]
            check(tag + "opacity: window-close: the screen fades from blue to red", len(reds) >= 2 and max(reds) - min(reds) > 40,
                  "(red channel %s)" % reds[:12])
        check(tag + "opacity: window-close: the window closes after the exit", wait_for(oout, r"^PHASE motion-closed", 10))
        time.sleep(0.6)
        gone = subprocess.run(["xdotool", "search", "--onlyvisible", "--name", "WPF NT opacity motion"], capture_output=True, text=True).stdout.strip() == ""
        check(tag + "opacity: window-close: window gone, backdrop shows", gone and near(pixel(*center), (255, 0, 0)), str(pixel(*center)))

        # A popup with half-transparent content (per-pixel alpha: an ARGB visual, blended by a compositor).
        if wait_for(oout, r"^AT PopupCenter", 10):
            time.sleep(0.5)
            pc = tuple(int(v) for v in re.search(r"AT PopupCenter (-?\d+) (-?\d+)", output(oout)).groups())
            seen = pixel(*pc)
            crop_shot(tag + "opacity-popup.png", box[:4])
            if composited:
                check(tag + "opacity: popup content at opacity 0.5 blended", near(seen, blend(0.5)), str(seen))
            else:
                check(tag + "opacity: popup shown (no compositor: no blend)", seen != (-1, -1, -1), str(seen))
        else:
            check(tag + "opacity: popup shown", False)
        check(tag + "opacity: application exits after the phases", wait_for(oout, r"^PHASE done", 15))
    try:
        app.wait(10)
    except subprocess.TimeoutExpired:
        app.kill()

with open(os.path.join(args.out, "results.txt"), "w") as f:
    f.write("\n".join(results) + "\n")
if os.environ.get("GITHUB_STEP_SUMMARY"):
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as f:
        f.write("### X11 probe (%s)\n" % platform + "\n".join("- " + r for r in results) + "\n")
print("%d failed check(s)" % failures)
sys.exit(1 if failures else 0)
