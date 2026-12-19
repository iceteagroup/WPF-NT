// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using WpfNt.Platform;
using WpfNt.Platform.Input;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// More of user32's window functions, found by sweeping the P/Invoke imports of the common WPF control libraries
/// (ControlzEx, MahApps.Metro, Fluent.Ribbon, HandyControl, MaterialDesignThemes, ModernWpf, WPF UI; docs/COMPATIBILITY.md,
/// "Libraries swept"): window information and placement, window properties, rectangles, system colors.
/// </summary>
internal static unsafe class WindowExtras
{
    // ---- GetWindowInfo, SetWindowPlacement ------------------------------------------------------------------------

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const uint WS_ACTIVECAPTION = 0x0001;

    /// <summary>
    /// <c>GetWindowInfo</c>: WINDOWINFO { cbSize; rcWindow; rcClient (screen coordinates); dwStyle; dwExStyle;
    /// dwWindowStatus; cxWindowBorders; cyWindowBorders; atomWindowType; wCreatorVersion } (60 bytes) from what
    /// <c>GetWindowRect</c>, <c>GetClientRect</c> and <c>GetWindowLong</c> answer.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "GetWindowInfo")]
    private static int GetWindowInfo(IntPtr hwnd, byte* info)
    {
        try
        {
            if (info is null || Window(hwnd) is not { } window)
            {
                SetLastError(info is null ? ERROR_INVALID_PARAMETER : ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            PixelRect client = window.Bounds, frame = window.FrameBounds;
            new Span<byte>(info + 4, 56).Clear();
            *(RECT*)(info + 4) = new RECT(frame);
            *(RECT*)(info + 20) = new RECT(client);
            *(uint*)(info + 36) = (uint)(long)User32.WindowLong(hwnd, GWL_STYLE);
            *(uint*)(info + 40) = (uint)(long)User32.WindowLong(hwnd, GWL_EXSTYLE);
            *(uint*)(info + 44) = Win32Handles.ForegroundWindow == hwnd ? WS_ACTIVECAPTION : 0;
            *(uint*)(info + 48) = (uint)Math.Max(0, client.X - frame.X);
            *(uint*)(info + 52) = (uint)Math.Max(0, frame.Bottom - client.Bottom);
            *(ushort*)(info + 58) = 0x0A00; // wCreatorVersion: Windows 10
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>SetWindowPlacement</c>: the normal position (<c>rcNormalPosition</c>, a window rectangle) while the window is
    /// neither minimized nor maximized, then the show command (<c>SW_*</c>). The minimized and maximized positions are
    /// the window manager's.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "SetWindowPlacement")]
    private static int SetWindowPlacement(IntPtr hwnd, byte* placement)
    {
        try
        {
            if (placement is null || Window(hwnd) is not { } window)
            {
                SetLastError(placement is null ? ERROR_INVALID_PARAMETER : ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            // WINDOWPLACEMENT { UINT length, flags, showCmd; POINT ptMinPosition, ptMaxPosition; RECT rcNormalPosition; }
            int command = (int)((uint*)placement)[2];
            RECT normal = *(RECT*)(placement + 28);
            bool restores = command is 1 or 4 or 5 or 8 or 9 or 10; // SW_SHOWNORMAL, SHOWNOACTIVATE, SHOW, SHOWNA, RESTORE, SHOWDEFAULT
            if (normal.Right > normal.Left && normal.Bottom > normal.Top && (window.State == 0 || restores))
            {
                if (window.State != 0)
                {
                    window.Show(Win32ShowCommand.Restore);
                }

                User32.SetPosition(hwnd, normal.Left, normal.Top, normal.Right - normal.Left, normal.Bottom - normal.Top, 0);
            }

            if (command is >= 0 and <= 11)
            {
                window.Show((Win32ShowCommand)Math.Min(command, 10));
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // ---- EnableWindow, capture, pointer -------------------------------------------------------------------------

    /// <summary>
    /// <c>EnableWindow</c>: enables or disables a WPF NT window's input through the platform
    /// (<c>IPlatformWindow.SetEnabled</c>, what a modal dialog does to the other windows). Returns nonzero when the
    /// window was disabled before.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "EnableWindow")]
    private static int EnableWindow(IntPtr hwnd, int enable)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            bool wasDisabled = !window.IsEnabled;
            window.PlatformWindow?.SetEnabled(enable != 0);
            return wasDisabled ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>ReleaseCapture</c>: the window that has the pointer capture gives it up (WPF releases its mouse capture, as
    /// after <c>WM_CAPTURECHANGED</c>). Libraries call it before they send <c>WM_NCLBUTTONDOWN</c> to move a window
    /// from their own title bar. Succeeds also when nothing is captured.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "ReleaseCapture")]
    private static int ReleaseCapture()
    {
        try
        {
            IntPtr capture = InputState.CaptureWindow;
            if (capture != IntPtr.Zero)
            {
                Window(capture)?.ReleaseCapture();
            }

            return 1;
        }
        catch (Exception e)
        {
            Failed(e);
            return 1;
        }
    }

    /// <summary><c>GetCapture</c>: the WPF NT window that has captured the pointer, or zero.</summary>
    [UnmanagedCallersOnly(EntryPoint = "GetCapture")]
    private static IntPtr GetCapture() => InputState.CaptureWindow;

    /// <summary><c>GetPhysicalCursorPos</c>: as <c>GetCursorPos</c> (WPF NT's coordinates are device pixels).</summary>
    [UnmanagedCallersOnly(EntryPoint = "GetPhysicalCursorPos")]
    private static int GetPhysicalCursorPos(POINT* point)
    {
        if (point is null)
        {
            return 0;
        }

        (int x, int y) = InputState.CursorPosition;
        point->X = x;
        point->Y = y;
        return 1;
    }

    /// <summary>
    /// <c>ChildWindowFromPointEx</c>: there are no child windows, so a point (client coordinates) inside the window is
    /// in the window itself; outside it, zero.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "ChildWindowFromPointEx")]
    private static IntPtr ChildWindowFromPointEx(IntPtr parent, long point, uint flags)
    {
        try
        {
            if (Window(parent) is not { } window)
            {
                return IntPtr.Zero;
            }

            (int x, int y) = Unpack(point);
            PixelRect client = window.Bounds;
            return x >= 0 && y >= 0 && x < client.Width && y < client.Height ? parent : IntPtr.Zero;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // ---- FindWindowEx ----------------------------------------------------------------------------------------

    /// <summary>
    /// <c>FindWindowEx</c>: among the top-level windows (parent zero or the desktop window) as <c>FindWindow</c>, after
    /// <paramref name="childAfter"/> in the order <c>EnumWindows</c> gives; a window has no child windows.
    /// </summary>
    private static IntPtr FindEx(IntPtr parent, IntPtr childAfter, string? className, string? title)
    {
        if ((parent != IntPtr.Zero && parent != Win32Handles.DesktopWindow) || className is not null)
        {
            return IntPtr.Zero;
        }

        bool after = childAfter == IntPtr.Zero;
        foreach (Win32Window window in User32.TopFirst())
        {
            if (!after)
            {
                after = window.Handle == childAfter;
                continue;
            }

            if (!window.IsPopup && (title is null || window.Title == title))
            {
                return window.Handle;
            }
        }

        return IntPtr.Zero;
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowExW")]
    private static IntPtr FindWindowExW(IntPtr parent, IntPtr childAfter, char* className, char* title)
    {
        try
        {
            return FindEx(parent, childAfter, (ulong)className < 0x10000 && className is not null ? "#atom" : Utf16(className), Utf16(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowExA")]
    private static IntPtr FindWindowExA(IntPtr parent, IntPtr childAfter, byte* className, byte* title)
    {
        try
        {
            return FindEx(parent, childAfter, (ulong)className < 0x10000 && className is not null ? "#atom" : Utf8(className), Utf8(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowExAuto")]
    private static IntPtr FindWindowExAuto(IntPtr parent, IntPtr childAfter, byte* className, byte* title)
    {
        try
        {
            return FindEx(parent, childAfter, (ulong)className < 0x10000 && className is not null ? "#atom" : AutoString(className), AutoString(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // ---- Window properties ---------------------------------------------------------------------------------------

    private static string? PropertyName(byte* name, bool? unicode) =>
        name is null ? null
        : (ulong)name < 0x10000 ? "#" + ((ulong)name).ToString(System.Globalization.CultureInfo.InvariantCulture) // an atom
        : unicode switch { true => Utf16((char*)name), false => Utf8(name), _ => AutoString(name) };

    private static int SetProperty(IntPtr hwnd, string? name, IntPtr value)
    {
        if (name is null || Window(hwnd) is not { } window)
        {
            SetLastError(name is null ? ERROR_INVALID_PARAMETER : ERROR_INVALID_WINDOW_HANDLE);
            return 0;
        }

        lock (window.Properties)
        {
            window.Properties[name] = value;
        }

        return 1;
    }

    private static IntPtr GetProperty(IntPtr hwnd, string? name, bool remove)
    {
        if (name is null || Window(hwnd) is not { } window)
        {
            return IntPtr.Zero;
        }

        lock (window.Properties)
        {
            if (!window.Properties.TryGetValue(name, out IntPtr value))
            {
                return IntPtr.Zero;
            }

            if (remove)
            {
                window.Properties.Remove(name);
            }

            return value;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetPropW")]
    private static int SetPropW(IntPtr hwnd, byte* name, IntPtr value) => SetProperty(hwnd, PropertyName(name, true), value);

    [UnmanagedCallersOnly(EntryPoint = "SetPropA")]
    private static int SetPropA(IntPtr hwnd, byte* name, IntPtr value) => SetProperty(hwnd, PropertyName(name, false), value);

    [UnmanagedCallersOnly(EntryPoint = "SetPropAuto")]
    private static int SetPropAuto(IntPtr hwnd, byte* name, IntPtr value) => SetProperty(hwnd, PropertyName(name, null), value);

    [UnmanagedCallersOnly(EntryPoint = "GetPropW")]
    private static IntPtr GetPropW(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, true), remove: false);

    [UnmanagedCallersOnly(EntryPoint = "GetPropA")]
    private static IntPtr GetPropA(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, false), remove: false);

    [UnmanagedCallersOnly(EntryPoint = "GetPropAuto")]
    private static IntPtr GetPropAuto(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, null), remove: false);

    [UnmanagedCallersOnly(EntryPoint = "RemovePropW")]
    private static IntPtr RemovePropW(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, true), remove: true);

    [UnmanagedCallersOnly(EntryPoint = "RemovePropA")]
    private static IntPtr RemovePropA(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, false), remove: true);

    [UnmanagedCallersOnly(EntryPoint = "RemovePropAuto")]
    private static IntPtr RemovePropAuto(IntPtr hwnd, byte* name) => GetProperty(hwnd, PropertyName(name, null), remove: true);

    // ---- System colors -------------------------------------------------------------------------------------------

    /// <summary><c>GetSysColor</c>: the platform's system color (<c>ISystemSettings.GetSystemColor</c>) as a <c>COLORREF</c>; 0 for an unknown index.</summary>
    [UnmanagedCallersOnly(EntryPoint = "GetSysColor")]
    private static uint GetSysColor(int index)
    {
        try
        {
            if (index is < 0 or > 30)
            {
                return 0;
            }

            Rgb color = PlatformServices.Current.SystemSettings.GetSystemColor(index);
            return ((uint)color.B << 16) | ((uint)color.G << 8) | color.R;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    // ---- Rectangles ----------------------------------------------------------------------------------------------

    private static bool Empty(RECT* r) => r->Right <= r->Left || r->Bottom <= r->Top;

    [UnmanagedCallersOnly(EntryPoint = "IntersectRect")]
    private static int IntersectRect(RECT* result, RECT* a, RECT* b)
    {
        if (result is null || a is null || b is null)
        {
            return 0;
        }

        var r = new RECT { Left = Math.Max(a->Left, b->Left), Top = Math.Max(a->Top, b->Top), Right = Math.Min(a->Right, b->Right), Bottom = Math.Min(a->Bottom, b->Bottom) };
        if (Empty(a) || Empty(b) || Empty(&r))
        {
            *result = default;
            return 0;
        }

        *result = r;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "UnionRect")]
    private static int UnionRect(RECT* result, RECT* a, RECT* b)
    {
        if (result is null || a is null || b is null)
        {
            return 0;
        }

        RECT r;
        if (Empty(a))
        {
            r = Empty(b) ? default : *b;
        }
        else if (Empty(b))
        {
            r = *a;
        }
        else
        {
            r = new RECT { Left = Math.Min(a->Left, b->Left), Top = Math.Min(a->Top, b->Top), Right = Math.Max(a->Right, b->Right), Bottom = Math.Max(a->Bottom, b->Bottom) };
        }

        *result = r;
        return Empty(&r) ? 0 : 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "OffsetRect")]
    private static int OffsetRect(RECT* r, int dx, int dy)
    {
        if (r is null)
        {
            return 0;
        }

        r->Left += dx;
        r->Right += dx;
        r->Top += dy;
        r->Bottom += dy;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "InflateRect")]
    private static int InflateRect(RECT* r, int dx, int dy)
    {
        if (r is null)
        {
            return 0;
        }

        r->Left -= dx;
        r->Right += dx;
        r->Top -= dy;
        r->Bottom += dy;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "PtInRect")]
    private static int PtInRect(RECT* r, long point)
    {
        if (r is null)
        {
            return 0;
        }

        (int x, int y) = Unpack(point);
        return x >= r->Left && x < r->Right && y >= r->Top && y < r->Bottom ? 1 : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "IsRectEmpty")]
    private static int IsRectEmpty(RECT* r) => r is null || Empty(r) ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "EqualRect")]
    private static int EqualRect(RECT* a, RECT* b) =>
        a is not null && b is not null && a->Left == b->Left && a->Top == b->Top && a->Right == b->Right && a->Bottom == b->Bottom ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "SetRect")]
    private static int SetRect(RECT* r, int left, int top, int right, int bottom)
    {
        if (r is null)
        {
            return 0;
        }

        *r = new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "SetRectEmpty")]
    private static int SetRectEmpty(RECT* r)
    {
        if (r is null)
        {
            return 0;
        }

        *r = default;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "CopyRect")]
    private static int CopyRect(RECT* to, RECT* from)
    {
        if (to is null || from is null)
        {
            return 0;
        }

        *to = *from;
        return 1;
    }
}
