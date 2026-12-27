#!/usr/bin/env python3
"""Plays a list of steps in the tutorial's application (tutorial/FirstApp) and films the screen, on every platform.

  record.py <linux|windows|macos|android|ios> <out-dir> "<steps>"

The application must be on the screen. Steps are separated by ";":
  tap:x,y      press there, in the units of the window's client area (its 96-dpi pixels; on a phone, its points or dp)
  type:text    type into the control with the focus
  key:enter    press a key (enter)
  wait:s       wait that many seconds
  shot:name    save the screen as <platform>-<name>.png
Writes <platform>.mp4 (<platform>.mov on macOS), the pictures, and <platform>.log with the second of the film each step
began at.
"""
import json
import os
import re
import subprocess
import sys
import time
import urllib.request

TITLE = "Coffee order"
MAC_TITLE = 28  # the height of a title bar


def run(*args, **options):
    return subprocess.run(args, check=True, capture_output=True, **options).stdout


class Desktop:
    """A desktop driven with a real pointer; subclasses give the pointer, the keyboard, the window and the film."""

    def __init__(self, out):
        self.out = out
        x, y, width, height = self.window()  # the client area
        self.origin = (x, y)
        self.at = (x + width + 60, y + height - 40)
        self.move(*self.at)

    def tap(self, x, y):
        target = (self.origin[0] + x, self.origin[1] + y)
        start = self.at
        for i in range(1, 21):
            part = i / 20 * i / 20 * (3 - 2 * i / 20)
            self.move(start[0] + (target[0] - start[0]) * part, start[1] + (target[1] - start[1]) * part)
            time.sleep(0.02)
        self.at = target
        time.sleep(0.2)
        self.click()


class Linux(Desktop):
    film_name = "linux.mp4"

    def window(self):
        window = run("xdotool", "search", "--name", TITLE, text=True).split()[-1]
        # xwininfo: with some window managers xdotool counts the title bar twice.
        info = run("xwininfo", "-id", window, text=True)
        return tuple(int(re.search(rf"{key}:\s+(-?\d+)", info)[1])
                     for key in ("Absolute upper-left X", "Absolute upper-left Y", "Width", "Height"))

    def move(self, x, y):
        run("xdotool", "mousemove", str(round(x)), str(round(y)))

    def click(self):
        run("xdotool", "click", "1")

    def type(self, text):
        run("xdotool", "type", "--delay", "140", text)

    def key(self, name):
        run("xdotool", "key", {"enter": "Return"}[name])

    def shot(self, path):
        run("import", "-window", "root", path)

    def start(self, path):
        size = run("xdotool", "getdisplaygeometry", text=True).split()
        self.film = subprocess.Popen(["ffmpeg", "-loglevel", "error", "-y", "-f", "x11grab", "-framerate", "30", "-video_size", "x".join(size), "-i", os.environ["DISPLAY"], "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p", path], stdin=subprocess.PIPE)
        time.sleep(1)

    def stop(self):
        self.film.communicate(b"q", timeout=60)


class Windows(Desktop):
    film_name = "windows.mp4"

    def __init__(self, out):
        import ctypes
        self.user32 = ctypes.windll.user32
        self.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
        super().__init__(out)

    def window(self):
        import ctypes
        import ctypes.wintypes as wintypes
        self.user32.FindWindowW.restype = wintypes.HWND
        window = self.user32.FindWindowW(None, TITLE)
        if not window:
            raise SystemExit("no window " + TITLE)
        self.user32.SetForegroundWindow(wintypes.HWND(window))
        frame = wintypes.RECT()
        self.user32.GetWindowRect(wintypes.HWND(window), ctypes.byref(frame))
        screen = [self.user32.GetSystemMetrics(i) for i in (0, 1)]
        self.user32.SetWindowPos(wintypes.HWND(window), None, (screen[0] - frame.right + frame.left) // 2,
                                 (screen[1] - 48 - frame.bottom + frame.top) // 2, 0, 0, 0x5)  # centered, same size
        r = wintypes.RECT()
        self.user32.GetClientRect(wintypes.HWND(window), ctypes.byref(r))
        corner = wintypes.POINT(0, 0)
        self.user32.ClientToScreen(wintypes.HWND(window), ctypes.byref(corner))
        return corner.x, corner.y, r.right, r.bottom

    def move(self, x, y):
        self.user32.SetCursorPos(round(x), round(y))

    def click(self):
        self.user32.mouse_event(2, 0, 0, 0, 0)
        time.sleep(0.06)
        self.user32.mouse_event(4, 0, 0, 0, 0)

    def type(self, text):
        for c in text:
            code = self.user32.VkKeyScanW(ord(c))
            shift = code & 0x100
            if shift:
                self.user32.keybd_event(0x10, 0, 0, 0)
            self.press(code & 0xFF)
            if shift:
                self.user32.keybd_event(0x10, 0, 2, 0)
            time.sleep(0.12)

    def press(self, code):
        self.user32.keybd_event(code, 0, 0, 0)
        self.user32.keybd_event(code, 0, 2, 0)

    def key(self, name):
        self.press({"enter": 0x0D}[name])

    def shot(self, path):
        run("ffmpeg", "-loglevel", "error", "-y", "-f", "gdigrab", "-i", "desktop", "-frames:v", "1", "-update", "1", path)

    def start(self, path):
        self.film = subprocess.Popen(["ffmpeg", "-loglevel", "error", "-y", "-f", "gdigrab", "-framerate", "30", "-i", "desktop", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p", path], stdin=subprocess.PIPE)
        time.sleep(2)

    def stop(self):
        self.film.communicate(b"q", timeout=60)


class MacOS(Desktop):
    film_name = "macos.mov"

    def window(self):
        import Quartz
        for w in Quartz.CGWindowListCopyWindowInfo(Quartz.kCGWindowListOptionOnScreenOnly, Quartz.kCGNullWindowID):
            b = w["kCGWindowBounds"]
            print("window:", w.get("kCGWindowOwnerName"), w.get("kCGWindowName"), dict(b), flush=True)
            if w.get("kCGWindowOwnerName") in ("FirstApp", "dotnet") and 380 <= b["Width"] < 440:
                return b["X"], b["Y"] + MAC_TITLE, b["Width"], b["Height"] - MAC_TITLE
        raise SystemExit("no window of the application")

    def post(self, kind):
        import Quartz
        Quartz.CGEventPost(Quartz.kCGHIDEventTap, Quartz.CGEventCreateMouseEvent(None, kind, self.at, 0))

    def move(self, x, y):
        self.at = (x, y)
        self.post(5)

    def click(self):
        self.post(1)
        time.sleep(0.06)
        self.post(2)

    def type(self, text):
        import Quartz
        for c in text:
            for down in (True, False):
                event = Quartz.CGEventCreateKeyboardEvent(None, 0, down)
                Quartz.CGEventKeyboardSetUnicodeString(event, len(c), c)
                Quartz.CGEventPost(Quartz.kCGHIDEventTap, event)
            time.sleep(0.12)

    def key(self, name):
        import Quartz
        for down in (True, False):
            Quartz.CGEventPost(Quartz.kCGHIDEventTap, Quartz.CGEventCreateKeyboardEvent(None, {"enter": 36}[name], down))

    def shot(self, path):
        run("screencapture", "-x", "-C", path)

    def start(self, path):
        # -C films the pointer; the film ends at the first character of the standard input.
        self.film = subprocess.Popen(["screencapture", "-x", "-C", "-v", path], stdin=subprocess.PIPE)
        time.sleep(3)

    def stop(self):
        self.film.communicate(b"q\n", timeout=90)


class Android:
    film_name = "android.mp4"

    def __init__(self, out):
        self.scale = int(run("adb", "shell", "wm", "density", text=True).split()[-1]) / 160
        run("adb", "shell", "settings", "put", "system", "show_touches", "1")

    def tap(self, x, y):
        run("adb", "shell", "input", "tap", str(round(x * self.scale)), str(round(y * self.scale)))

    def type(self, text):
        for c in text:
            run("adb", "shell", "input", "text", c)

    def key(self, name):
        run("adb", "shell", "input", "keyevent", {"enter": "66"}[name])

    def shot(self, path):
        with open(path, "wb") as f:
            f.write(run("adb", "exec-out", "screencap", "-p"))

    def start(self, path):
        self.path = path
        self.film = subprocess.Popen(["adb", "shell", "screenrecord", "--bit-rate", "8000000", "/sdcard/film.mp4"])
        time.sleep(1)

    def stop(self):
        subprocess.run(["adb", "shell", "pkill", "-INT", "screenrecord"])
        self.film.wait(30)
        time.sleep(1)
        run("adb", "pull", "/sdcard/film.mp4", self.path)


class IOS:
    """The iOS simulator, through an Appium server on port 4723 (XCUITest); UDID and BUNDLE name the device and the app."""

    film_name = "ios.mp4"

    def __init__(self, out):
        self.udid = os.environ["UDID"]
        capabilities = {"platformName": "iOS", "appium:automationName": "XCUITest", "appium:udid": self.udid, "appium:bundleId": os.environ["BUNDLE"], "appium:noReset": True, "appium:wdaLaunchTimeout": 600000, "appium:newCommandTimeout": 600, "appium:waitForQuiescence": False}
        self.session = self.call("/session", {"capabilities": {"alwaysMatch": capabilities, "firstMatch": [{}]}})["sessionId"]

    def call(self, path, body):
        request = urllib.request.Request("http://127.0.0.1:4723" + path, json.dumps(body).encode(), {"Content-Type": "application/json"})
        with urllib.request.urlopen(request, timeout=900) as answer:
            return json.load(answer)["value"]

    def script(self, name, **arguments):
        self.call(f"/session/{self.session}/execute/sync", {"script": "mobile: " + name, "args": [arguments]})

    def tap(self, x, y):
        self.script("tap", x=x, y=y)

    def type(self, text):
        for c in text:
            self.script("keys", keys=[c])

    def key(self, name):
        self.script("keys", keys=[{"enter": "\n"}[name]])

    def shot(self, path):
        run("xcrun", "simctl", "io", self.udid, "screenshot", path)

    def start(self, path):
        self.film = subprocess.Popen(["xcrun", "simctl", "io", self.udid, "recordVideo", "--codec", "h264", "--force", path])
        time.sleep(3)

    def stop(self):
        import signal
        self.film.send_signal(signal.SIGINT)
        self.film.wait(60)


def main():
    platform, out, steps = sys.argv[1:4]
    os.makedirs(out, exist_ok=True)
    device = {"linux": Linux, "windows": Windows, "macos": MacOS, "android": Android, "ios": IOS}[platform](out)
    device.start(os.path.join(out, device.film_name))
    began = time.time()
    with open(os.path.join(out, platform + ".log"), "w") as log:
        for step in filter(None, (s.strip() for s in steps.split(";"))):
            print(f"{time.time() - began:.2f} {step}", file=log, flush=True)
            name, _, value = step.partition(":")
            if name == "tap":
                device.tap(*map(float, value.split(",")))
            elif name == "type":
                device.type(value)
            elif name == "key":
                device.key(value)
            elif name == "wait":
                time.sleep(float(value))
            elif name == "shot":
                device.shot(os.path.join(out, f"{platform}-{value}.png"))
            else:
                raise SystemExit("unknown step " + step)
    device.stop()


main()
