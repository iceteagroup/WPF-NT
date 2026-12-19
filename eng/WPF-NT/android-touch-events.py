# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""Writes raw Linux input events (multi-touch protocol B) for gestures that `adb shell input` cannot make: a pinch
with two fingers, a double tap, and a tap through the real input path (which an accessibility service such as
TalkBack filters). One file per frame (frame-NNN.bin) in the output folder; android-input-test.sh pushes them and
writes them to the emulator's touch screen device one frame at a time (a short pause between frames).

usage: android-touch-events.py OUT pinch CX CY R0 R1 STEPS SCREEN_W SCREEN_H MAX_X MAX_Y
       android-touch-events.py OUT doubletap|tap X Y SCREEN_W SCREEN_H MAX_X MAX_Y
Positions in screen pixels; MAX_X/MAX_Y are the device's ABS_MT_POSITION_X/Y maxima (getevent -pl).
"""
import math
import os
import struct
import sys

EV_SYN, EV_KEY, EV_ABS = 0, 1, 3
SYN_REPORT = 0
BTN_TOUCH = 0x14A
ABS_MT_SLOT, ABS_MT_POSITION_X, ABS_MT_POSITION_Y, ABS_MT_TRACKING_ID, ABS_MT_PRESSURE = 0x2F, 0x35, 0x36, 0x39, 0x3A


def record(kind, code, value):
    # struct input_event on 64-bit Linux: struct timeval (two longs, zero: the kernel stamps it), u16, u16, s32.
    return struct.pack('<qqHHi', 0, 0, kind, code, value)


def main():
    out, gesture = sys.argv[1], sys.argv[2]
    args = [float(a) for a in sys.argv[3:]]
    os.makedirs(out, exist_ok=True)
    frames = []

    if gesture == 'pinch':
        cx, cy, r0, r1, steps, w, h, mx, my = args
    else:
        x, y, w, h, mx, my = args

    def dev(px, py):
        return int(round(px * mx / max(1, w - 1))), int(round(py * my / max(1, h - 1)))

    if gesture == 'pinch':
        # Two fingers on a horizontal line through the center, moving apart (r0 -> r1) and turning by 30 degrees.
        steps = int(steps)
        for i in range(steps + 1):
            t = i / steps
            r = r0 + (r1 - r0) * t
            a = math.radians(30 * t)
            frame = b''
            for slot, sign in ((0, -1), (1, 1)):
                px, py = dev(cx + sign * r * math.cos(a), cy + sign * r * math.sin(a))
                frame += record(EV_ABS, ABS_MT_SLOT, slot)
                if i == 0:
                    frame += record(EV_ABS, ABS_MT_TRACKING_ID, 100 + slot)
                    frame += record(EV_ABS, ABS_MT_PRESSURE, 60)
                frame += record(EV_ABS, ABS_MT_POSITION_X, px) + record(EV_ABS, ABS_MT_POSITION_Y, py)
            if i == 0:
                frame += record(EV_KEY, BTN_TOUCH, 1)
            frames.append(frame + record(EV_SYN, SYN_REPORT, 0))
        frames.append(record(EV_ABS, ABS_MT_SLOT, 0) + record(EV_ABS, ABS_MT_TRACKING_ID, -1) +
                      record(EV_ABS, ABS_MT_SLOT, 1) + record(EV_ABS, ABS_MT_TRACKING_ID, -1) +
                      record(EV_KEY, BTN_TOUCH, 0) + record(EV_SYN, SYN_REPORT, 0))
    elif gesture in ('doubletap', 'tap'):
        px, py = dev(x, y)
        for tap in range(2 if gesture == 'doubletap' else 1):
            frames.append(record(EV_ABS, ABS_MT_SLOT, 0) + record(EV_ABS, ABS_MT_TRACKING_ID, 200 + tap) +
                          record(EV_ABS, ABS_MT_PRESSURE, 60) +
                          record(EV_ABS, ABS_MT_POSITION_X, px) + record(EV_ABS, ABS_MT_POSITION_Y, py) +
                          record(EV_KEY, BTN_TOUCH, 1) + record(EV_SYN, SYN_REPORT, 0))
            frames.append(record(EV_ABS, ABS_MT_TRACKING_ID, -1) + record(EV_KEY, BTN_TOUCH, 0) +
                          record(EV_SYN, SYN_REPORT, 0))
    else:
        sys.exit('unknown gesture ' + gesture)

    for i, frame in enumerate(frames):
        with open(os.path.join(out, 'frame-%03d.bin' % i), 'wb') as f:
            f.write(frame)


if __name__ == '__main__':
    main()
