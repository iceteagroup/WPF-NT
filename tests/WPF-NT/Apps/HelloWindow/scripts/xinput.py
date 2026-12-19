#!/usr/bin/env python3
# Drives real X11 input (XTest) and takes screenshots, for scripted runs of WPF NT apps under Xvfb.
# Usage: xinput.py <command>...  where command is one of
#   origin X Y | move X Y | click X Y | down | up | type TEXT | key KEYSYM | sleep MS | shot FILE
# Coordinates are screen pixels, relative to the last "origin" (0,0 by default). "origin FILE" reads the
# "ORIGIN x y" line an app printed to FILE (waiting for it).
import ctypes, subprocess, sys, time

x11 = ctypes.CDLL("libX11.so.6")
xtst = ctypes.CDLL("libXtst.so.6")
x11.XOpenDisplay.restype = ctypes.c_void_p
x11.XStringToKeysym.restype = ctypes.c_ulong
x11.XKeysymToKeycode.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
x11.XFlush.argtypes = [ctypes.c_void_p]
xtst.XTestFakeMotionEvent.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_ulong]
xtst.XTestFakeButtonEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
xtst.XTestFakeKeyEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
d = x11.XOpenDisplay(None)
if not d:
    sys.exit("cannot open display")

def flush(pause=0.05):
    x11.XFlush(d)
    time.sleep(pause)

def key(sym):
    shift = len(sym) == 1 and (sym.isupper() or sym in '~!@#$%^&*()_+{}|:"<>?')
    names = {' ': 'space', '.': 'period', ',': 'comma', '!': 'exclam', '-': 'minus'}
    code = x11.XKeysymToKeycode(d, x11.XStringToKeysym(names.get(sym, sym).encode()))
    sc = x11.XKeysymToKeycode(d, x11.XStringToKeysym(b"Shift_L"))
    if shift: xtst.XTestFakeKeyEvent(d, sc, 1, 0)
    xtst.XTestFakeKeyEvent(d, code, 1, 0); xtst.XTestFakeKeyEvent(d, code, 0, 0)
    if shift: xtst.XTestFakeKeyEvent(d, sc, 0, 0)
    flush(0.03)

args = sys.argv[1:]
i = 0
ox = oy = 0
while i < len(args):
    c = args[i]; i += 1
    if c == "origin":
        if args[i].lstrip('-').isdigit():
            ox, oy = int(args[i]), int(args[i + 1]); i += 2
        else:
            for _ in range(100):
                found = [l.split() for l in open(args[i]) if l.startswith("ORIGIN")]
                if found:
                    ox, oy = int(found[-1][1]), int(found[-1][2]); break
                time.sleep(0.1)
            i += 1
    elif c == "move":
        xtst.XTestFakeMotionEvent(d, -1, ox + int(args[i]), oy + int(args[i + 1]), 0); i += 2; flush()
    elif c == "click":
        xtst.XTestFakeMotionEvent(d, -1, ox + int(args[i]), oy + int(args[i + 1]), 0); i += 2; flush(0.1)
        xtst.XTestFakeButtonEvent(d, 1, 1, 0); flush(0.08); xtst.XTestFakeButtonEvent(d, 1, 0, 0); flush(0.15)
    elif c == "down":
        xtst.XTestFakeButtonEvent(d, 1, 1, 0); flush()
    elif c == "up":
        xtst.XTestFakeButtonEvent(d, 1, 0, 0); flush()
    elif c == "type":
        for ch in args[i]: key(ch)
        i += 1
    elif c == "key":
        key(args[i]); i += 1
    elif c == "sleep":
        time.sleep(int(args[i]) / 1000); i += 1
    elif c == "shot":
        subprocess.run(["import", "-window", "root", args[i]], check=True); i += 1
