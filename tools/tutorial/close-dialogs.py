#!/usr/bin/env python3
"""Closes the system dialogs open on the Windows desktop (class #32770), and those that closing them opens."""
import ctypes
import time

user32 = ctypes.windll.user32
user32.FindWindowW.restype = ctypes.c_void_p
WM_CLOSE = 0x10
for _ in range(8):
    dialog = user32.FindWindowW("#32770", None)
    if dialog:
        user32.PostMessageW(ctypes.c_void_p(dialog), WM_CLOSE, 0, 0)
    time.sleep(0.7)
