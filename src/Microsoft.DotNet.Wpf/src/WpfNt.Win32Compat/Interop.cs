// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using WpfNt.Platform;
using WpfNt.Platform.Interop;

namespace WpfNt.Win32Compat;

/// <summary>Win32 structures and helpers the implementations share.</summary>
internal static unsafe class Interop
{
    internal const int ERROR_SUCCESS = 0;
    internal const int ERROR_INVALID_WINDOW_HANDLE = 1400;
    internal const int ERROR_INVALID_PARAMETER = 87;
    internal const int ERROR_MOD_NOT_FOUND = 126;
    internal const int ERROR_PROC_NOT_FOUND = 127;
    internal const int S_OK = 0;
    internal const int E_INVALIDARG = unchecked((int)0x80070057);
    internal const int E_HANDLE = unchecked((int)0x80070006);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public RECT(PixelRect r)
        {
            Left = r.X;
            Top = r.Y;
            Right = r.Right;
            Bottom = r.Bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    /// <summary>A <c>POINT</c> passed by value: one 64-bit register, x in the low half.</summary>
    internal static (int X, int Y) Unpack(long point) => ((int)(point & 0xFFFFFFFF), (int)(point >> 32));

    internal static IReadOnlyList<Screen> Screens => PlatformServices.Current.Screens.All;

    internal static Win32Window? Window(IntPtr hwnd) => Win32Handles.FromHwnd(hwnd);

    /// <summary>Sets the thread's last error (<c>errno</c>, which the runtime reads for <c>SetLastError = true</c> imports).</summary>
    internal static void SetLastError(int error) => Marshal.SetLastSystemError(error);

    /// <summary>The screen of a window (the one its bounds overlap most), or the primary screen.</summary>
    internal static Screen ScreenOf(Win32Window? window)
    {
        IReadOnlyList<Screen> screens = Screens;
        if (window is not null)
        {
            PixelRect b = window.Bounds;
            int index = Win32Handles.ScreenIndexFromMonitor(Win32Handles.MonitorFromRect(screens, b.X, b.Y, b.Right, b.Bottom), screens);
            if (index >= 0)
            {
                return screens[index];
            }
        }

        return screens[Win32Handles.PrimaryIndex(screens)];
    }

    internal static int Dpi(double scale) => (int)Math.Round(96 * (scale <= 0 ? 1.0 : scale));

    /// <summary>Copies a string into a UTF-16 buffer of <paramref name="capacity"/> characters (NUL included); returns the characters copied.</summary>
    internal static int CopyUtf16(string text, char* buffer, int capacity)
    {
        if (buffer is null || capacity <= 0)
        {
            return 0;
        }

        int n = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, n).CopyTo(new Span<char>(buffer, n));
        buffer[n] = '\0';
        return n;
    }

    /// <summary>Copies a string into a UTF-8 buffer of <paramref name="capacity"/> bytes (NUL included); returns the bytes copied.</summary>
    internal static int CopyUtf8(string text, byte* buffer, int capacity)
    {
        if (buffer is null || capacity <= 0)
        {
            return 0;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int n = Math.Min(bytes.Length, capacity - 1);
        bytes.AsSpan(0, n).CopyTo(new Span<byte>(buffer, n));
        buffer[n] = 0;
        return n;
    }

    internal static string? Utf16(char* s) => s is null ? null : new string(s);

    internal static string? Utf8(byte* s) => s is null ? null : Marshal.PtrToStringUTF8((IntPtr)s);

    /// <summary>
    /// A string passed to an undecorated function (CharSet.Auto/Ansi: UTF-8; CharSet.Unicode: UTF-16; the runtime binds
    /// both to the same export on Linux and macOS): UTF-16 when the first character is ASCII followed by a zero byte.
    /// </summary>
    internal static string? AutoString(byte* s) => s is null ? null : s[0] != 0 && s[1] == 0 ? new string((char*)s) : Utf8(s);

    /// <summary>
    /// What an implementation returns when it threw (an exception must not cross into native code): logs it, sets
    /// <c>ERROR_INVALID_PARAMETER</c> and returns 0.
    /// </summary>
    internal static int Failed(Exception e, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        Trace.Write($"{name} failed: {e.GetType().Name}: {e.Message}");
        SetLastError(ERROR_INVALID_PARAMETER);
        return 0;
    }
}
