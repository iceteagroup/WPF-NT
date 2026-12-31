#!/usr/bin/env python3
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Drives HelloWindow (Probe.xaml), the drag-and-drop probe, the Northwind Dashboard and MediaProbe on the native macOS
# backend (WPFNT_PLATFORM=MacOS) with real input posted to the window server (scripts/macos/macprobe.swift: CGEvent),
# the way x11-probe.py does on X11: clicks, a tooltip, typing, the clipboard both ways (pbcopy and pbpaste are the
# other application), a check box, the combo box popup, the wheel, a double click, the menu with a submenu, a modal
# dialog with its disabled owner, minimize and restore, the accessibility tree VoiceOver reads (AXUIElement) and a press
# through it, the close button; a data object dragged between two processes and a file dragged into Finder; Northwind
# zoomed (maximized), navigated through its accessibility tree and closed; Command+Q; WindowChrome (Native.xaml: the
# caption drags the window, a double click zooms or minimizes as the system setting says, buttons in the caption, the
# edge resizes, the traffic lights kept or hidden); Window.DragMove (DragMove.xaml); MediaProbe playing an MP4 through
# AVFoundation; --part opacity (not in all): Window.Opacity as the NSWindow's alphaValue (kCGWindowAlpha), the screen's
# blend over a red window, Motion's window-open and window-close sampled frame by frame, a popup's half-transparent
# content. Screenshots (screencapture) go to --out.
#
# Usage: macos-probe.py --helper <macprobe> --hello <dir> [--northwind <dir>] [--media <dir>] --out <dir> [--part ...]
import argparse, os, re, shutil, subprocess, sys, tempfile, time

parser = argparse.ArgumentParser()
parser.add_argument("--helper", required=True)
parser.add_argument("--hello", required=True)
parser.add_argument("--northwind")
parser.add_argument("--media")
parser.add_argument("--platform", default="MacOS")
parser.add_argument("--out", required=True)
parser.add_argument("--part", default="all")
args = parser.parse_args()
os.makedirs(args.out, exist_ok=True)

results = []
failures = 0


def check(name, ok, detail=""):
    global failures
    line = ("PASS " if ok else "FAIL ") + name + ((" " + detail) if detail else "")
    print(line, flush=True)
    results.append(line)
    if not ok:
        failures += 1


def helper(*arguments, timeout=60):
    try:
        r = subprocess.run([args.helper, *map(str, arguments)], capture_output=True, text=True, timeout=timeout)
        return r.stdout
    except subprocess.TimeoutExpired:
        return ""


# Positions printed by the applications are device pixels; the window server's are points.
scale = 1.0


def pt(x, y):
    return (x / scale, y / scale)


def move(x, y, pause=0.08):
    helper("move", *pt(x, y))
    time.sleep(pause)


def click(x, y, right=False, count=1, pause=0.2):
    helper("click", *pt(x, y), "right" if right else "left", count)
    time.sleep(pause)


def key(code, modifiers=""):
    helper("key", code, modifiers)
    time.sleep(0.05)


def type_text(text):
    helper("type", text)
    time.sleep(0.1)


KEY_A, KEY_C, KEY_V, KEY_Q, KEY_ESCAPE, KEY_END = 0x00, 0x08, 0x09, 0x0C, 0x35, 0x77


def shot(name):
    subprocess.run(["screencapture", "-x", os.path.join(args.out, name)], check=False, timeout=30)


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


def start(app_dir, dll, extra_env, stdout, stderr, arguments=()):
    env = dict(os.environ)
    env.update(extra_env)
    return subprocess.Popen(["dotnet", os.path.join(app_dir, dll), *arguments], env=env,
                            stdout=open(stdout, "w"), stderr=open(stderr, "w"))


def stop(p, seconds=10):
    if p.poll() is None:
        p.terminate()
        try:
            p.wait(seconds)
        except subprocess.TimeoutExpired:
            p.kill()


def pbpaste():
    return subprocess.run(["pbpaste"], capture_output=True, timeout=10).stdout.decode("utf-8", "replace")


def pbcopy(text):
    subprocess.run(["pbcopy"], input=text.encode(), timeout=10)


def positions(path):
    return {m[0]: (int(m[1]), int(m[2])) for m in re.findall(r"AT (\w+) (-?\d+) (-?\d+)", output(path))}


env = {"HELLO_XAML": "Probe.xaml", "HELLO_TRACE": "1", "WPFNT_PLATFORM": args.platform, "WPFNT_MACOS_TRACE": "1"}
print("accessibility: " + helper("trusted").strip(), flush=True)

# --- HelloWindow (Probe.xaml) ---------------------------------------------------------------------------------------
if args.part in ("all", "hello"):
    out = os.path.join(args.out, "hello-stdout.txt")
    err = os.path.join(args.out, "hello-stderr.txt")
    hello = start(args.hello, "HelloWindow.dll", env, out, err)
    started = wait_for(out, r"^AT Banner", 120)
    check("hello: window shown and laid out", started, "" if started else output(err)[-2000:])
    time.sleep(1.5)
    shot("01-hello-start.png")
    at = positions(out)
    m = re.search(r"SCALE ([\d.]+) PLATFORM (\w+)", output(out))
    if m:
        scale = float(m.group(1))
    check("hello: on the %s platform" % args.platform, m is not None and m.group(2) == args.platform, "(%s)" % (m.group(0) if m else "-"))
    print("windows: " + helper("windows", hello.pid).strip(), flush=True)
    window = helper("axwindow", hello.pid).strip()
    check("window: title and frame through accessibility", 'title="WPF NT platform probe"' in window, "(%s)" % window)

    if started and "CountButton" in at:
        b = at["CountButton"]
        click(*b)
        time.sleep(0.4)
        click(*b)
        deadline = time.time() + 3
        while count(out, r"^Click$") < 2 and time.time() < deadline:
            time.sleep(0.1)
        check("mouse: two clicks on the button", count(out, r"^Click$") >= 2, "(%d clicks)" % count(out, r"^Click$"))

        # Tooltip: a borderless panel above the window once the pointer rests on the button.
        move(*at["Banner"])
        time.sleep(0.3)
        move(b[0] + 3, b[1] + 2)
        move(b[0] + 5, b[1] + 3)
        time.sleep(1.8)
        shot("02-hello-tooltip.png")
        windows = helper("windows", hello.pid).strip().splitlines()
        check("popup: tooltip panel above the window", any(w.split()[0] not in ("0",) for w in windows if w.strip()), "(%s)" % "; ".join(windows))

        # Typing (real key codes of the US layout).
        i = at["Input"]
        click(*i)
        key(KEY_A, "cmd")
        type_text("Hello macOS!")
        check("keyboard: typed text", wait_for(out, r"TEXT Hello macOS!", 5), "(last: %s)" % (re.findall(r"TEXT .*", output(out)) or ["-"])[-1])
        shot("03-hello-typed.png")

        # Clipboard both ways: Command+C and Command+V are WPF's Control+C and Control+V.
        key(KEY_A, "cmd")
        key(KEY_C, "cmd")
        time.sleep(0.4)
        copied = pbpaste()
        check("clipboard: WPF copy reaches pbpaste", copied == "Hello macOS!", "(pasteboard: %r)" % copied)
        pbcopy("pasted from pbcopy")
        time.sleep(0.3)
        click(*i)
        key(KEY_A, "cmd")
        key(KEY_V, "cmd")
        check("clipboard: pbcopy text pastes into WPF", wait_for(out, r"TEXT pasted from pbcopy", 5))
        types = helper("pbtypes").split()
        print("pasteboard types after pbcopy: %s" % types, flush=True)

        # Check box.
        click(*at["Check"])
        check("mouse: check box", wait_for(out, r"CHECK True", 3))

        # Combo box popup (a non-activating panel).
        cb = at["Combo"]
        click(*cb)
        time.sleep(0.8)
        shot("04-hello-combo-open.png")
        item = int(20 * scale)
        click(cb[0], cb[1] + int(12 * scale) + item + item // 2)
        check("popup: combo box item chosen", wait_for(out, r"COMBO 1", 3))
        shot("05-hello-combo-chosen.png")

        # Wheel (a line of a wheel mouse) and double click on the list.
        lst = at["List"]
        helper("scroll", *pt(*lst), -1, 0)
        check("mouse: wheel", wait_for(out, r"WHEEL -120", 3), "(%s)" % (re.findall(r"WHEEL .*", output(out)) or ["-"])[-1])
        helper("pixelscroll", *pt(*lst), -6)
        time.sleep(0.3)
        check("mouse: precise (pixel) scrolling", count(out, r"WHEEL -") >= 2, "(%d wheel events)" % count(out, r"WHEEL -"))
        click(*lst, count=2)
        check("mouse: double click", wait_for(out, r"DOUBLECLICK", 3))

        # Menu with a submenu.
        f = at["FileMenu"]
        click(*f)
        time.sleep(0.7)
        move(f[0] + int(30 * scale), f[1] + int(48 * scale))
        time.sleep(0.9)
        shot("06-hello-menu.png")
        key(KEY_ESCAPE)
        key(KEY_ESCAPE)
        time.sleep(0.3)

        # Modal dialog: a child window of its owner; the owner gets no input meanwhile.
        d = at["DialogButton"]
        click(*d)
        dialog = wait_for(out, r"DIALOG OPEN AT OK", 10)
        time.sleep(0.5)
        check("dialog: opened", dialog)
        time.sleep(0.8)
        shot("07-hello-dialog.png")
        print("dialog window: " + helper("axwindow", hello.pid).strip(), flush=True)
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

        # Accessibility: the tree VoiceOver reads, and a press through it.
        tree = helper("ax", hello.pid)
        with open(os.path.join(args.out, "hello-ax-tree.txt"), "w") as fh:
            fh.write(tree)
        check("accessibility: button, check box, text field and slider in the tree",
              re.search(r'AXButton.*label="Click me"', tree) is not None and re.search(r'AXCheckBox.*label="Check me".*value="1"', tree) is not None
              and "AXTextField" in tree and "AXSlider" in tree, "(%d lines)" % len(tree.splitlines()))
        before = count(out, r"^Click$")
        pressed = helper("axpress", hello.pid, "Click me").strip()
        deadline = time.time() + 3
        while count(out, r"^Click$") == before and time.time() < deadline:
            time.sleep(0.1)
        check("accessibility: AXPress invokes the button", count(out, r"^Click$") > before, "(%s)" % pressed)

        # Text through accessibility, as VoiceOver reads it: a range's string, line, place and formatting, the
        # character at a place, and a selection set from outside. The text box holds the text pasted above.
        reading = helper("axtext", hello.pid, "AXTextField", 7, 4, "select")
        with open(os.path.join(args.out, "hello-ax-text.txt"), "w") as fh:
            fh.write(reading)
        value = re.search(r'AXTextField.*value="([^"]*)"', tree)
        value = value.group(1) if value else ""
        check("accessibility: the string, line and count of a text field",
              len(value) > 11 and 'string="%s"' % value[7:11] in reading and "count=%d " % len(value) in reading and "line=0 linerange=0,%d" % len(value) in reading,
              "(%s; %s)" % (value, reading.replace("\n", " ")))
        check("accessibility: a selection set through it", 'selected=7,4 selectedtext="%s"' % value[7:11] in reading)
        m = re.search(r"bounds=(-?\d+),(-?\d+),(\d+)x(\d+) frame=(-?\d+),(-?\d+),(\d+)x(\d+)", reading)
        x, y, w, h, fx, fy, fw, fh = (int(v) for v in m.groups()) if m else (0,) * 8
        check("accessibility: the range is inside the field and found by its position",
              w > 5 and h > 5 and x > fx + 10 and x + w < fx + fw and y >= fy - 1 and y + h <= fy + fh + 1 and "position=7,1" in reading)
        check("accessibility: formatting", "AXFont" in reading and "AXForegroundColor" in reading)
        label = helper("axtext", hello.pid, "AXStaticText", 0, 3)
        check("accessibility: a label's text", re.search(r'string="[^"]{3}"', label) is not None and re.search(r"bounds=-?\d+,-?\d+,[1-9]", label) is not None,
              "(%s)" % label.replace("\n", " "))

        # Minimize and restore (the window's own buttons, through accessibility).
        helper("axbutton", hello.pid, "minimize")
        check("window: minimized", wait_for(out, r"STATE Minimized", 5))
        time.sleep(0.5)
        helper("axunminimize", hello.pid)
        check("window: restored", wait_for(out, r"STATE Normal", 5))
        time.sleep(0.8)

        # The close button: WPF's Closing, then the process ends.
        helper("activate", hello.pid)
        time.sleep(0.3)
        helper("axbutton", hello.pid, "close")
        check("window: close button closes the window", wait_for(out, r"^Closed", 10))

    try:
        hello.wait(15)
        check("hello: process exits cleanly", hello.returncode == 0, "(exit code %s)" % hello.returncode)
    except subprocess.TimeoutExpired:
        check("hello: process exits", False)
        hello.kill()

# --- Drag and drop between two processes and into Finder (DragDrop.xaml) --------------------------------------------
if args.part in ("all", "dnd"):
    rich_env = {"HELLO_XAML": "DragDrop.xaml", "HELLO_TRACE": "1", "WPFNT_PLATFORM": args.platform, "WPFNT_MACOS_TRACE": "1"}
    sout, serr = os.path.join(args.out, "dnd-source-stdout.txt"), os.path.join(args.out, "dnd-source-stderr.txt")
    tout, terr = os.path.join(args.out, "dnd-target-stdout.txt"), os.path.join(args.out, "dnd-target-stderr.txt")
    source_env = dict(rich_env)
    source_env["HELLO_POSITION"] = "40,60"
    source_app = start(args.hello, "HelloWindow.dll", source_env, sout, serr)
    target_env = dict(rich_env)
    target_env["HELLO_POSITION"] = "600,420"
    target_app = start(args.hello, "HelloWindow.dll", target_env, tout, terr)
    if wait_for(sout, r"^AT DragSource", 90) and wait_for(tout, r"^AT DropTarget", 90):
        time.sleep(1.5)
        m = re.search(r"SCALE ([\d.]+)", output(sout))
        if m:
            scale = float(m.group(1))
        s = [tuple(map(int, x)) for x in re.findall(r"AT DragSource (-?\d+) (-?\d+)", output(sout))][-1]
        t = [tuple(map(int, x)) for x in re.findall(r"AT DropTarget (-?\d+) (-?\d+)", output(tout))][-1]
        helper("activate", source_app.pid)
        time.sleep(0.5)
        shot("09-dnd-start.png")
        helper("drag", *pt(*s), *pt(*t), 40, 800)
        dropped = wait_for(tout, r"^DROP ", 8)
        line = (re.findall(r"DROP .*", output(tout)) or ["-"])[-1]
        check("dnd: text, HTML, file, image and a custom format dragged between processes",
              dropped and re.search(r"custom=[0-9A-F]+ ", line) is not None and "html=True" in line and "image=48x32" in line
              and re.search(r"files=\S", line) is not None and re.search(r"text=\S", line) is not None, "(%s)" % line)
        check("dnd: the source sees the target's copy", wait_for(sout, r"DRAG RESULT Copy", 5), "(%s)" % (re.findall(r"DRAG RESULT .*", output(sout)) or ["-"])[-1])
        time.sleep(0.5)
        shot("10-dnd-dropped.png")

        # A file dragged into a Finder window copies it.
        folder = tempfile.mkdtemp(prefix="wpfnt-finder-")
        subprocess.run(["open", folder], check=False)
        time.sleep(3)
        # The Finder window goes to the free top right corner of the screen, away from the source window.
        subprocess.run(["osascript", "-e", 'tell application "Finder" to set bounds of front window to {600, 40, 1010, 290}'],
                       check=False, timeout=30)
        time.sleep(1)
        finder = subprocess.run(["pgrep", "-x", "Finder"], capture_output=True, text=True).stdout.split()
        target_window = None
        for w in helper("windows", finder[0] if finder else 0).splitlines():
            parts = w.split(maxsplit=5)
            if len(parts) >= 5 and parts[0] == "0" and int(parts[3]) > 200 and int(parts[4]) > 150:
                target_window = tuple(int(v) for v in parts[1:5])
                break
        print("finder window: %s" % (target_window,), flush=True)
        source_banner = [tuple(map(int, x)) for x in re.findall(r"AT Banner (-?\d+) (-?\d+)", output(sout))][-1]
        if target_window:
            # A click brings the source window to the front (activating another application from here does not).
            click(*source_banner)
            time.sleep(0.5)
            fx, fy = target_window[0] + target_window[2] // 2, target_window[1] + target_window[3] // 2 + 20
            sx, sy = pt(*s)
            helper("drag", sx, sy, fx, fy, 40, 1200)
            deadline = time.time() + 8
            while not os.path.exists(os.path.join(folder, "wpfnt-dragged.txt")) and time.time() < deadline:
                time.sleep(0.2)
            shot("11-dnd-finder.png")
            copied_file = os.path.join(folder, "wpfnt-dragged.txt")
            check("dnd: a file dragged into Finder is copied", os.path.exists(copied_file), "(%s: %s)" % (folder, os.listdir(folder)))
            check("dnd: the source sees Finder's operation", count(sout, r"DRAG RESULT (Copy|Move)") >= 2, "(%s)" % (re.findall(r"DRAG RESULT .*", output(sout)) or ["-"])[-1])
        else:
            check("dnd: Finder window found", False)

        # Command+Q: the application menu's Quit asks WPF to close its windows.
        target_banner = [tuple(map(int, x)) for x in re.findall(r"AT Banner (-?\d+) (-?\d+)", output(tout))][-1]
        # Finder was the active application (the drag into it): the target is activated, then its window clicked.
        helper("activate", target_app.pid)
        time.sleep(0.5)
        click(*target_banner)
        time.sleep(0.6)
        frontmost = helper("frontmost").strip()
        print("before Command+Q: frontmost process %s (target %d)" % (frontmost, target_app.pid), flush=True)
        key(KEY_Q, "cmd")
        try:
            target_app.wait(15)
            check("app menu: Command+Q quits through WPF's Closing", target_app.returncode == 0, "(exit %s)" % target_app.returncode)
        except subprocess.TimeoutExpired:
            trace = [line for line in output(terr).splitlines() if re.search(r"key down|menu key equivalent|quit requested|close", line)]
            check("app menu: Command+Q quits", False, "(frontmost %s, target %d; windows %s; trace: %s)"
                  % (frontmost, target_app.pid, helper("windows", target_app.pid).strip().replace("\n", " | "), " | ".join(trace[-12:])))
    else:
        check("dnd: drag-and-drop windows shown", False, output(serr)[-1500:])
    stop(source_app)
    stop(target_app)

# --- WindowChrome (Native.xaml) and Window.DragMove (DragMove.xaml) --------------------------------------------------
def window_frame(pid):
    # The process's focused window from accessibility: x, y, width, height in points.
    m = re.search(r"frame=(-?\d+),(-?\d+),(\d+)x(\d+)", helper("axwindow", pid))
    return tuple(int(v) for v in m.groups()) if m else (0, 0, 0, 0)


def caption_double_click(x, y):
    helper("click", x, y, "left", 2)
    time.sleep(1.5)


if args.part in ("all", "chrome"):
    # Custom chrome without the system's caption buttons (UseAeroCaptionButtons="False"): a full-size content view
    # under a transparent title bar, the caption WPF hit-tests moves the window with the pointer (the backend's loop), a double
    # click zooms (the system's setting), the custom maximize button zooms, AppKit resizes from the edge.
    cout, cerr = os.path.join(args.out, "chrome-stdout.txt"), os.path.join(args.out, "chrome-stderr.txt")
    chrome = start(args.hello, "HelloWindow.dll", {**env, "HELLO_XAML": "Native.xaml"}, cout, cerr)
    started = wait_for(cout, r"^AT MaxButton", 120)
    check("chrome: window shown", started, "" if started else output(cerr)[-1500:])
    time.sleep(1.5)
    if started:
        m = re.search(r"SCALE ([\d.]+)", output(cout))
        if m:
            scale = float(m.group(1))
        trace = (re.findall(r"chrome: custom .*", output(cerr)) or ["-"])[-1]
        check("chrome: full-size content view, transparent title bar, buttons hidden",
              re.search(r"transparent-titlebar=True buttons-hidden=True", trace) is not None, "(%s)" % trace)
        helper("activate", chrome.pid)
        time.sleep(0.5)
        x, y, w, h = window_frame(chrome.pid)
        check("chrome: WPF's 640x460 is the whole window", (w, h) == (640, 460), "(%d,%d %dx%d)" % (x, y, w, h))
        shot("17-chrome.png")

        # Dragging the caption (the title text, not a button) moves the window.
        helper("drag", x + 250, y + 18, x + 330, y + 78, 30, 400)
        time.sleep(0.8)
        mx, my, mw, mh = window_frame(chrome.pid)
        check("chrome: dragging the caption moves the window", mx - x >= 60 and my - y >= 40, "(%d,%d -> %d,%d; %s; %s)"
              % (x, y, mx, my, (re.findall(r"chrome press.*", output(cerr)) or ["-"])[-1], re.findall(r"move(?:d to| from) .*", output(cerr))[-2:]))
        check("chrome: WPF told of the move", wait_for(cout, r"^MOVED", 3))
        shot("18-chrome-moved.png")

        # A double click on the caption zooms (the runner's "Double-click a window's title bar to" is Zoom), again
        # restores.
        print("AppleActionOnDoubleClick: %s" % subprocess.run(["defaults", "read", "-g", "AppleActionOnDoubleClick"], capture_output=True, text=True).stdout.strip(), flush=True)
        caption_double_click(mx + 250, my + 18)
        zx, zy, zw, zh = window_frame(chrome.pid)
        check("chrome: a double click on the caption zooms", wait_for(cout, r"^STATE Maximized", 5) and zw > mw, "(%dx%d -> %dx%d; %s)"
              % (mw, mh, zw, zh, (re.findall(r"chrome press.*", output(cerr)) or ["-"])[-1]))
        shot("19-chrome-zoomed.png")
        normal = count(cout, r"^STATE Normal")
        caption_double_click(zx + 250, zy + 18)
        deadline = time.time() + 5
        while count(cout, r"^STATE Normal") == normal and time.time() < deadline:
            time.sleep(0.1)
        nx, ny, nw, nh = window_frame(chrome.pid)
        check("chrome: and again restores", count(cout, r"^STATE Normal") > normal and nw < zw, "(%dx%d)" % (nw, nh))

        # The custom maximize button (IsHitTestVisibleInChrome) gets the click: SystemCommands.MaximizeWindow zooms.
        time.sleep(0.5)
        click(*[v * scale for v in (nx + nw - 69, ny + 18)])
        time.sleep(1.5)
        states = re.findall(r"MAXBUTTON CLICK|STATE \w+", output(cout))
        check("chrome: the custom maximize button zooms", "MAXBUTTON CLICK" in states and states[-1] == "STATE Maximized", "(%s)" % states[-3:])
        shot("20-chrome-maximize-button.png")
        bx, by, bw, bh = window_frame(chrome.pid)
        click(*[v * scale for v in (bx + bw - 69, by + 18)])
        check("chrome: and the restore button restores", wait_for(cout, r"STATE Normal(?![\s\S]*STATE Maximized)", 5))
        time.sleep(1)

        # AppKit resizes from the window's right edge; WPF lays out at the new size.
        nx, ny, nw, nh = window_frame(chrome.pid)
        helper("drag", nx + nw + 2, ny + 200, nx + nw + 82, ny + 200, 30, 400)
        time.sleep(0.8)
        rx, ry, rw, rh = window_frame(chrome.pid)
        check("chrome: dragging the right edge resizes the window", rw - nw >= 60, "(%d -> %d)" % (nw, rw))
        check("chrome: WPF laid out at the new size", wait_for(cout, r"^SIZE (%d|%d|%d) " % (rw - 1, rw, rw + 1), 3), "(%s)" % (re.findall(r"^SIZE .*", output(cout), re.M) or ["-"])[-1])

        # The system setting "Minimize": a double click on the caption minimizes.
        subprocess.run(["defaults", "write", "-g", "AppleActionOnDoubleClick", "Minimize"], check=False)
        time.sleep(1)
        caption_double_click(rx + 250, ry + 18)
        check("chrome: with \"Minimize\" set, a double click minimizes", wait_for(cout, r"STATE Minimized", 5),
              "(%s)" % (re.findall(r"chrome press.*", output(cerr)) or ["-"])[-1])
        subprocess.run(["defaults", "delete", "-g", "AppleActionOnDoubleClick"], check=False)
        helper("axunminimize", chrome.pid)
        wait_for(cout, r"STATE Minimized[\s\S]*STATE Normal", 5)
        time.sleep(1)

        # The custom close button.
        helper("activate", chrome.pid)
        time.sleep(0.5)
        cx, cy, cw, ch = window_frame(chrome.pid)
        click(*[v * scale for v in (cx + cw - 23, cy + 18)])
        check("chrome: the custom close button closes the window", wait_for(cout, r"^Closed", 10))
    stop(chrome)

    # The same chrome keeping the system's caption buttons: close, minimize and zoom centered in the 36-point caption.
    bout, berr = os.path.join(args.out, "chrome-buttons-stdout.txt"), os.path.join(args.out, "chrome-buttons-stderr.txt")
    buttons = start(args.hello, "HelloWindow.dll", {**env, "HELLO_XAML": "Native.xaml", "HELLO_SYSTEM_CAPTION_BUTTONS": "1"}, bout, berr)
    if wait_for(bout, r"^AT MaxButton", 120):
        time.sleep(1.5)
        trace = (re.findall(r"chrome: custom .*", output(berr)) or ["-"])[-1]
        check("chrome: the traffic lights stay with UseAeroCaptionButtons", "buttons-hidden=False" in trace, "(%s)" % trace)
        helper("activate", buttons.pid)
        time.sleep(0.5)
        shot("21-chrome-traffic-lights.png")
        helper("axbutton", buttons.pid, "zoom")
        check("chrome: the zoom button zooms", wait_for(bout, r"^STATE Maximized", 5))
        time.sleep(1)
        helper("axbutton", buttons.pid, "zoom")
        check("chrome: and restores", wait_for(bout, r"STATE Maximized[\s\S]*STATE Normal", 5))
        time.sleep(0.5)
        helper("axbutton", buttons.pid, "close")
        check("chrome: the close button closes", wait_for(bout, r"^Closed", 10))
    else:
        check("chrome: window with the system's buttons shown", False, output(berr)[-1500:])
    stop(buttons)

if args.part in ("all", "dragmove"):
    # Window.DragMove from the caption of a borderless window (OrderDialog's caption): the backend's move loop; DragMove
    # returns once the button is released, as on Win32.
    dout, derr = os.path.join(args.out, "dragmove-stdout.txt"), os.path.join(args.out, "dragmove-stderr.txt")
    dm = start(args.hello, "HelloWindow.dll", {**env, "HELLO_XAML": "DragMove.xaml"}, dout, derr)
    started = wait_for(dout, r"^AT MoveCaption", 120)
    check("dragmove: window shown", started, "" if started else output(derr)[-1500:])
    time.sleep(1.5)
    if started:
        m = re.search(r"SCALE ([\d.]+)", output(dout))
        if m:
            scale = float(m.group(1))
        helper("activate", dm.pid)
        time.sleep(0.5)
        x, y, w, h = window_frame(dm.pid)
        shot("22-dragmove.png")
        helper("drag", x + 150, y + 20, x + 260, y + 90, 30, 400)
        time.sleep(0.8)
        mx, my, mw, mh = window_frame(dm.pid)
        check("dragmove: dragging the caption moves the window", mx - x >= 80 and my - y >= 50,
              "(%d,%d -> %d,%d; %s; %s)" % (x, y, mx, my, re.findall(r"DRAGMOVE.*", output(dout))[-2:], re.findall(r"move(?:d to| from) .*", output(derr))[-2:]))
        check("dragmove: WPF told of the move (Left, Top)", wait_for(dout, r"^MOVED", 3), "(%s)" % (re.findall(r"^MOVED.*", output(dout), re.M) or ["-"])[-1])
        check("dragmove: DragMove returned", wait_for(dout, r"^DRAGMOVE RETURNED", 3), "(%s)" % re.findall(r"DRAGMOVE RETURNED.*|CAPTION UP.*", output(dout))[-2:])
        shot("23-dragmove-moved.png")
        # The window takes clicks again: a second drag moves it back.
        helper("drag", mx + 150, my + 20, mx + 70, my + 10, 30, 400)
        time.sleep(0.8)
        bx, by, bw, bh = window_frame(dm.pid)
        check("dragmove: a second drag moves it again", mx - bx >= 50, "(%d,%d -> %d,%d)" % (mx, my, bx, by))
    stop(dm)

# --- NorthwindDashboard ---------------------------------------------------------------------------------------------
if args.northwind and args.part in ("all", "northwind"):
    nout = os.path.join(args.out, "northwind-stdout.txt")
    nerr = os.path.join(args.out, "northwind-stderr.txt")
    northwind = start(args.northwind, "NorthwindDashboard.dll", {"WPFNT_PLATFORM": args.platform}, nout, nerr, ["--size", "1000x640"])
    window = ""
    deadline = time.time() + 120
    while time.time() < deadline and "Northwind" not in window and northwind.poll() is None:
        time.sleep(1)
        window = helper("axwindow", northwind.pid).strip()
    time.sleep(6)
    check("northwind: running", northwind.poll() is None and "Northwind" in window, "(%s; exit %s)" % (window, northwind.poll()))
    shot("12-northwind.png")
    if northwind.poll() is None:
        helper("activate", northwind.pid)
        time.sleep(0.5)
        before = helper("axwindow", northwind.pid).strip()
        helper("axbutton", northwind.pid, "zoom")
        time.sleep(4)
        after = helper("axwindow", northwind.pid).strip()
        size = lambda w: tuple(int(v) for v in re.search(r"frame=-?\d+,-?\d+,(\d+)x(\d+)", w).groups()) if re.search(r"frame=-?\d+,-?\d+,(\d+)x(\d+)", w) else (0, 0)
        check("northwind: zoomed (maximized)", size(after)[0] > size(before)[0] and northwind.poll() is None, "(%s -> %s)" % (before, after))
        shot("13-northwind-maximized.png")
        tree = helper("ax", northwind.pid)
        with open(os.path.join(args.out, "northwind-ax-tree.txt"), "w") as fh:
            fh.write(tree)
        pressed = helper("axpress", northwind.pid, "Sales").strip()
        deadline = time.time() + 8
        title = ""
        while time.time() < deadline:
            title = helper("axwindow", northwind.pid).strip()
            if "Sales" in title:
                break
            time.sleep(0.3)
        check("northwind: Sales view through accessibility", "Sales" in title, "(%s; %s)" % (pressed, title))
        time.sleep(2)
        shot("14-northwind-sales.png")
        helper("axbutton", northwind.pid, "zoom")
        time.sleep(3)
        shot("15-northwind-restored.png")
        helper("axbutton", northwind.pid, "close")
        try:
            northwind.wait(20)
            check("northwind: closes cleanly", northwind.returncode == 0, "(exit code %s)" % northwind.returncode)
        except subprocess.TimeoutExpired:
            check("northwind: closes", False)
            northwind.kill()

# --- MediaProbe (AVFoundation) --------------------------------------------------------------------------------------
if args.media and args.part in ("all", "media"):
    mout = os.path.join(args.out, "media-stdout.txt")
    merr = os.path.join(args.out, "media-stderr.txt")
    media = start(args.media, "MediaProbe.dll", {"WPFNT_PLATFORM": args.platform}, mout, merr, ["--out", args.out, "--hold", "4"])
    shown = wait_for(mout, r"SNAPSHOT=|RESULT=", 90)
    time.sleep(1.5)
    shot("16-media.png")
    try:
        media.wait(90)
    except subprocess.TimeoutExpired:
        media.kill()
    text = output(mout)
    check("media: MediaElement plays an MP4 through AVFoundation", "RESULT=PASS" in text, "(%s)" % " ".join(l for l in text.splitlines() if "=" in l)[-600:])

# --- Whole-window opacity (HelloWindow's OpacityProbe) -----------------------------------------------------------------
# A red backdrop window, a blue window with its title bar at Opacity 0.5, 0.25, 1 and 0.5 over it: the NSWindow's
# alphaValue (the window server's kCGWindowAlpha) and the screen's blend, the title bar fading too; Motion's
# window-open and window-close stretched to 3 seconds, sampled frame by frame (the window closes after the exit); a
# popup with half-transparent content (per-pixel alpha). Every read is a process (screencapture for a pixel), slower
# than the application's phases: the application holds each phase (WAIT name) until the probe appends the phase's name
# to the sync file (HELLO_OPACITY_SYNC), so the probe never measures a later phase than it believes.
def pixel(x, y):
    # Device pixels in, sRGB out.
    v = helper("pixel", *(int(round(c)) for c in pt(x, y))).split()
    return tuple(int(c) for c in v) if len(v) == 3 else (-1, -1, -1)


def near(color, expected, tolerance=40):
    # sRGB from the display's color space: a wider tolerance than on Windows and X11.
    return all(abs(a - b) <= tolerance for a, b in zip(color, expected))


# Pure blue comes back from the display's color space with some green (about (4, 51, 255) on the runners).
BLUE_TOLERANCE = 64


def blend(alpha):
    return (round(255 * (1 - alpha)), 0, round(255 * alpha))


def window_alphas(pid):
    # [(alpha, x, y, width, height)] in points.
    found = []
    for line in helper("alphas", pid).splitlines():
        parts = line.split()
        if len(parts) >= 5:
            found.append((float(parts[0]), int(parts[1]), int(parts[2]), int(parts[3]), int(parts[4])))
    return found


def probe_window(pid):
    # The 420-point-wide window (the backdrop is 640 wide, the popup 300).
    for w in window_alphas(pid):
        if abs(w[3] - 420) <= 2:
            return w
    return None


if args.part in ("opacity",):
    oout = os.path.join(args.out, "opacity-stdout.txt")
    oerr = os.path.join(args.out, "opacity-stderr.txt")
    osync = os.path.abspath(os.path.join(args.out, "opacity-sync.txt"))
    with open(osync, "w"):
        pass

    def go(name):
        # The application goes on to the next phase.
        with open(osync, "a") as f:
            f.write(name + "\n")

    app = start(args.hello, "HelloWindow.dll", {"HELLO_OPACITY": "1", "HELLO_OPACITY_SYNC": osync, "WPFNT_PLATFORM": args.platform}, oout, oerr)
    ready = wait_for(oout, r"^AT ProbeCenter", 90)
    err = output(oerr)
    check("opacity: probe windows shown", ready, err if len(err) <= 1500 else err[:1100] + " ... " + err[-400:])
    if ready:
        m = re.search(r"SCALE ([\d.]+)", output(oout))
        if m:
            scale = float(m.group(1))
        at = positions(oout)
        center, back = at["ProbeCenter"], at["Backdrop"]
        time.sleep(0.8)
        frame = probe_window(app.pid)
        print("opacity windows: %s" % window_alphas(app.pid), flush=True)
        # The title bar between the title (centered) and the right edge, in device pixels.
        caption = ((frame[1] + frame[3] * 0.88) * scale, (frame[2] + 12) * scale) if frame else None
        check("opacity: backdrop red", near(pixel(*back), (255, 0, 0)), str(pixel(*back)))

        def phase(name, alpha, label):
            w = probe_window(app.pid)
            check("opacity: %s: kCGWindowAlpha %.2f" % (label, alpha), w is not None and abs(w[0] - alpha) < 0.01, "(window %s)" % (w,))
            seen = pixel(*center)
            check("opacity: %s: screen %s" % (label, blend(alpha)), near(seen, blend(alpha), BLUE_TOLERANCE if alpha >= 1 else 40), "(pixel %s)" % (seen,))
            if caption:
                cap = pixel(*caption)
                if alpha >= 1:
                    check("opacity: %s: title bar opaque" % label, abs(cap[0] - cap[1]) <= 24 and abs(cap[1] - cap[2]) <= 24, "(title bar pixel %s)" % (cap,))
                else:
                    check("opacity: %s: title bar blended with the backdrop" % label, cap[0] - cap[1] > 40, "(title bar pixel %s)" % (cap,))
            shot("opacity-%s.png" % name)

        # Each phase: wait until the application holds it, let the window server compose a frame, measure, go on.
        phase("half", 0.5, "0.5")
        go("half")
        check("opacity: quarter phase", wait_for(oout, r"^WAIT quarter", 10))
        time.sleep(0.5)
        phase("quarter", 0.25, "0.25")
        go("quarter")
        check("opacity: opaque phase", wait_for(oout, r"^WAIT opaque", 10))
        time.sleep(0.5)
        phase("opaque", 1, "1 (opaque again)")
        go("opaque")
        check("opacity: translucent again", wait_for(oout, r"^WAIT translucent-again", 10))
        time.sleep(0.5)
        phase("half-again", 0.5, "0.5 again")
        go("translucent-again")
        wait_for(oout, r"^WAIT probe-closed", 10)
        seen = pixel(*center)
        check("opacity: closed: backdrop shows again", probe_window(app.pid) is None and near(seen, (255, 0, 0)), str(seen))

        def sample(end, shot_name):
            samples, taken = [], False
            deadline = time.time() + 15
            while time.time() < deadline and not re.search(end, output(oout), re.M):
                w = probe_window(app.pid)
                value = w[0] if w else None
                samples.append((value, pixel(*center)))
                if value is not None and 0.3 < value < 0.8 and not taken:
                    shot(shot_name)
                    taken = True
            return samples

        # Motion's window-open: alphaValue rises to 1. The window opens as soon as the application reads 'probe-closed':
        # sampling starts right away.
        go("probe-closed")
        check("opacity: window-open started", wait_for(oout, r"^PHASE opening", 10))
        samples = sample(r"^PHASE opened", "opacity-window-open.png")
        values = [v for v, _ in samples if v is not None]
        middle = [v for v in values if 0.02 < v < 0.98]
        check("opacity: window-open: several intermediate alphas", len(set(round(v, 3) for v in middle)) >= 3,
              "(%d samples: %s)" % (len(samples), ", ".join("%.2f" % v for v in values[:14])))
        check("opacity: window-open: rising", len(values) >= 2 and all(b >= a - 1e-6 for a, b in zip(values, values[1:])))
        reds = [s[0] for v, s in samples if v is not None and 0.1 < v < 0.9]
        check("opacity: window-open: the screen fades from red to blue", len(reds) >= 2 and max(reds) - min(reds) > 40, "(red channel %s)" % reds[:12])
        time.sleep(0.6)
        w = probe_window(app.pid)
        seen = pixel(*center)
        check("opacity: window-open: opaque at the end", w is not None and w[0] > 0.999 and near(seen, (0, 0, 255), BLUE_TOLERANCE),
              "(%s, %s; %s)" % (w, seen, (re.findall(r"^OPENED .*", output(oout), re.M) or [""])[-1]))
        shot("opacity-window-opened.png")
        wait_for(oout, r"^WAIT opened", 10)
        go("opened")

        # window-close: alphaValue falls; the window closes after the exit.
        check("opacity: window-close started", wait_for(oout, r"^PHASE closing", 10))
        samples = sample(r"^PHASE motion-closed", "opacity-window-close.png")
        values = [v for v, _ in samples if v is not None]
        middle = [v for v in values if 0.02 < v < 0.98]
        check("opacity: window-close: several intermediate alphas", len(set(round(v, 3) for v in middle)) >= 3,
              "(%d samples: %s)" % (len(samples), ", ".join("%.2f" % v for v in values[:14])))
        check("opacity: window-close: falling", len(values) >= 2 and all(b <= a + 1e-6 for a, b in zip(values, values[1:])))
        check("opacity: window-close: the window closes after the exit", wait_for(oout, r"^PHASE motion-closed", 10))
        time.sleep(0.6)
        seen = pixel(*center)
        check("opacity: window-close: window gone, backdrop shows", probe_window(app.pid) is None and near(seen, (255, 0, 0)), str(seen))
        wait_for(oout, r"^WAIT motion-closed", 10)
        go("motion-closed")

        # A popup with half-transparent content (a non-opaque NSWindow with per-pixel alpha).
        if wait_for(oout, r"^AT PopupCenter", 10):
            time.sleep(0.5)
            pc = positions(oout)["PopupCenter"]
            seen = pixel(*pc)
            shot("opacity-popup.png")
            check("opacity: popup content at opacity 0.5 blended", near(seen, blend(0.5)), str(seen))
            go("popup")
        else:
            check("opacity: popup shown", False)
        check("opacity: application exits after the phases", wait_for(oout, r"^PHASE done", 15))
    stop(app)

with open(os.path.join(args.out, "results.txt"), "w") as f:
    f.write("\n".join(results) + "\n")
if os.environ.get("GITHUB_STEP_SUMMARY"):
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as f:
        f.write("### macOS probe (%s)\n" % args.platform + "\n".join("- " + r for r in results) + "\n")
print("%d failed check(s)" % failures)
sys.exit(1 if failures else 0)
