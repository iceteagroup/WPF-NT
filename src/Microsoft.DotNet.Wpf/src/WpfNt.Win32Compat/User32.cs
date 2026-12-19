// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Input;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// user32's real functions (docs/COMPATIBILITY.md): monitors and DPI from the platform's screens, metrics and
/// parameters from <see cref="Win32SystemMetrics"/> (the values WPF NT's own WPF sees), input state from
/// <see cref="InputState"/>, and the window functions on WPF NT's windows through <see cref="Win32Handles"/>.
/// </summary>
internal static unsafe class User32
{
    // ---- Metrics, parameters ------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "GetSystemMetrics")]
    private static int GetSystemMetrics(int index)
    {
        try
        {
            return SystemMetric(index);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static int SystemMetric(int index) => index switch
    {
        80 => Screens.Count, // SM_CMONITORS
        92 => 4, // SM_CXPADDEDBORDER
        _ => Win32SystemMetrics.GetSystemMetric(index),
    };

    // The metrics GetSystemMetricsForDpi scales (sizes of frames, captions, icons, scroll bars, menus).
    private static readonly HashSet<int> s_dpiScaled = new()
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, 21, 28, 29, 30, 31, 32, 33, 34, 35, 45, 46, 49, 50, 51, 52, 53,
        54, 55, 71, 72, 83, 84, 92,
    };

    [UnmanagedCallersOnly(EntryPoint = "GetSystemMetricsForDpi")]
    private static int GetSystemMetricsForDpi(int index, uint dpi)
    {
        try
        {
            return SystemMetricForDpi(index, dpi);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static int SystemMetricForDpi(int index, uint dpi)
    {
        int value = SystemMetric(index);
        return s_dpiScaled.Contains(index) && dpi > 0 ? (int)Math.Round(value * dpi / 96.0) : value;
    }

    [UnmanagedCallersOnly(EntryPoint = "SystemParametersInfoW")]
    private static int SystemParametersInfoW(uint action, uint param, void* pv, uint winIni)
    {
        try
        {
            return SystemParametersInfo(action, param, pv, unicode: true, dpi: 0);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SystemParametersInfoA")]
    private static int SystemParametersInfoA(uint action, uint param, void* pv, uint winIni)
    {
        try
        {
            return SystemParametersInfo(action, param, pv, unicode: false, dpi: 0);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SystemParametersInfoAuto")]
    private static int SystemParametersInfoAuto(uint action, uint param, void* pv, uint winIni)
    {
        try
        {
            // The structures with strings tell their form by size: NONCLIENTMETRICSW is 500/504 bytes, LOGFONTW 92.
            bool unicode = action switch
            {
                SPI_GETNONCLIENTMETRICS => pv is not null && *(uint*)pv >= 500,
                SPI_GETICONTITLELOGFONT => param == 92,
                _ => true,
            };
            return SystemParametersInfo(action, param, pv, unicode, dpi: 0);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SystemParametersInfoForDpi")]
    private static int SystemParametersInfoForDpi(uint action, uint param, void* pv, uint winIni, uint dpi)
    {
        try
        {
            return SystemParametersInfo(action, param, pv, unicode: true, dpi: (int)dpi);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private const uint SPI_GETWORKAREA = 0x30;
    private const uint SPI_GETNONCLIENTMETRICS = 0x29;
    private const uint SPI_GETICONTITLELOGFONT = 0x1F;
    private const uint SPI_GETHIGHCONTRAST = 0x42;

    /// <summary><c>SystemParametersInfo</c> for <c>SPI_GET*</c>: TRUE and the value, or FALSE for actions WPF NT does not know.</summary>
    internal static int SystemParametersInfo(uint action, uint param, void* pv, bool unicode, int dpi)
    {
        if (pv is null)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return 0;
        }

        ISystemSettings settings = PlatformServices.Current.SystemSettings;
        switch (action)
        {
            case SPI_GETWORKAREA:
                *(RECT*)pv = new RECT(Win32SystemMetrics.WorkArea);
                return 1;
            case SPI_GETNONCLIENTMETRICS:
                WriteNonClientMetrics((byte*)pv, unicode, dpi, settings);
                return 1;
            case SPI_GETICONTITLELOGFONT:
                WriteLogFont((byte*)pv, settings.IconFont, unicode, dpi);
                return 1;
            case SPI_GETHIGHCONTRAST:
                // HIGHCONTRAST { UINT cbSize; DWORD dwFlags; LPTSTR lpszDefaultScheme; }
                ((uint*)pv)[1] = settings.HighContrast ? 1u : 0u;
                *(IntPtr*)((byte*)pv + 8) = IntPtr.Zero;
                return 1;
        }

        if (Win32SystemMetrics.GetIntParameter((int)action, settings) is int value)
        {
            *(int*)pv = value;
            return 1;
        }

        if (Win32SystemMetrics.GetBoolParameter((int)action, settings) is bool flag)
        {
            *(int*)pv = flag ? 1 : 0;
            return 1;
        }

        SetLastError(ERROR_INVALID_PARAMETER);
        return 0;
    }

    private static int LogFontSize(bool unicode) => unicode ? 92 : 60;

    /// <summary>Writes a <c>LOGFONTW</c> (92 bytes) or <c>LOGFONTA</c> (60 bytes).</summary>
    private static void WriteLogFont(byte* p, FontSetting font, bool unicode, int dpi)
    {
        new Span<byte>(p, LogFontSize(unicode)).Clear();
        int height = Win32SystemMetrics.LogFontHeight(font);
        if (dpi > 0)
        {
            height = -(int)Math.Round(font.SizeInPoints * dpi / 72, MidpointRounding.AwayFromZero);
        }

        ((int*)p)[0] = height;
        ((int*)p)[4] = font.Weight;
        p[20] = font.Italic ? (byte)1 : (byte)0;
        p[23] = 1; // DEFAULT_CHARSET
        p[26] = 5; // CLEARTYPE_QUALITY
        if (unicode)
        {
            CopyUtf16(font.Family ?? string.Empty, (char*)(p + 28), 32);
        }
        else
        {
            CopyUtf8(font.Family ?? string.Empty, p + 28, 32);
        }
    }

    /// <summary>Writes <c>NONCLIENTMETRICSW</c> (504 bytes) or <c>NONCLIENTMETRICSA</c> (344 bytes, both with <c>iPaddedBorderWidth</c>).</summary>
    private static void WriteNonClientMetrics(byte* p, bool unicode, int dpi, ISystemSettings settings)
    {
        int lf = LogFontSize(unicode);
        int size = 24 + lf + 8 + lf + 8 + (3 * lf) + 4;
        uint cbSize = *(uint*)p;
        bool padded = cbSize == 0 || cbSize >= size;
        new Span<byte>(p + 4, (padded ? size : size - 4) - 4).Clear();
        var s = Win32SystemMetrics.NonClientSizes;
        double k = dpi > 0 ? dpi / 96.0 : 1.0;
        int Scale(int v) => (int)Math.Round(v * k);
        int* i = (int*)(p + 4);
        i[0] = Scale(s.BorderWidth);
        i[1] = Scale(s.ScrollWidth);
        i[2] = Scale(s.ScrollHeight);
        i[3] = Scale(s.CaptionWidth);
        i[4] = Scale(s.CaptionHeight);
        byte* q = p + 24;
        WriteLogFont(q, settings.CaptionFont, unicode, dpi);
        q += lf;
        ((int*)q)[0] = Scale(s.SmCaptionWidth);
        ((int*)q)[1] = Scale(s.SmCaptionHeight);
        q += 8;
        WriteLogFont(q, settings.CaptionFont, unicode, dpi);
        q += lf;
        ((int*)q)[0] = Scale(s.MenuWidth);
        ((int*)q)[1] = Scale(s.MenuHeight);
        q += 8;
        WriteLogFont(q, settings.MenuFont, unicode, dpi);
        q += lf;
        WriteLogFont(q, settings.StatusFont, unicode, dpi);
        q += lf;
        WriteLogFont(q, settings.MessageFont, unicode, dpi);
        q += lf;
        if (padded)
        {
            *(int*)q = 0; // iPaddedBorderWidth
        }
    }

    // ---- Monitors and DPI ---------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "MonitorFromPoint")]
    private static IntPtr MonitorFromPoint(long point, uint flags)
    {
        try
        {
            (int x, int y) = Unpack(point);
            return Win32Handles.MonitorFromRect(Screens, x, y, x, y, (int)flags);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "MonitorFromRect")]
    private static IntPtr MonitorFromRect(RECT* rect, uint flags)
    {
        try
        {
            return rect is null ? IntPtr.Zero : Win32Handles.MonitorFromRect(Screens, rect->Left, rect->Top, rect->Right, rect->Bottom, (int)flags);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "MonitorFromWindow")]
    private static IntPtr MonitorFromWindow(IntPtr hwnd, uint flags)
    {
        try
        {
            return MonitorOfWindow(hwnd, flags);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr MonitorOfWindow(IntPtr hwnd, uint flags)
    {
        IReadOnlyList<Screen> screens = Screens;
        if (Window(hwnd) is { } window)
        {
            PixelRect b = window.Bounds;
            return Win32Handles.MonitorFromRect(screens, b.X, b.Y, b.Right, b.Bottom, (int)flags);
        }

        // MONITOR_DEFAULTTONULL: none; otherwise the primary screen.
        return flags == 0 ? IntPtr.Zero : Win32Handles.MonitorFromScreenIndex(Win32Handles.PrimaryIndex(screens));
    }

    [UnmanagedCallersOnly(EntryPoint = "GetMonitorInfoW")]
    private static int GetMonitorInfoW(IntPtr monitor, byte* info)
    {
        try
        {
            return MonitorInfo(monitor, info, unicode: true);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetMonitorInfoA")]
    private static int GetMonitorInfoA(IntPtr monitor, byte* info)
    {
        try
        {
            return MonitorInfo(monitor, info, unicode: false);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetMonitorInfoAuto")]
    private static int GetMonitorInfoAuto(IntPtr monitor, byte* info)
    {
        try
        {
            return MonitorInfo(monitor, info, unicode: info is not null && *(uint*)info >= 104);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>Fills <c>MONITORINFO</c> (40 bytes) or <c>MONITORINFOEX</c> (with the device name <c>\\.\DISPLAYn</c>).</summary>
    internal static int MonitorInfo(IntPtr monitor, byte* info, bool unicode)
    {
        IReadOnlyList<Screen> screens = Screens;
        int index = Win32Handles.ScreenIndexFromMonitor(monitor, screens);
        if (index < 0 || info is null)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return 0;
        }

        Screen screen = screens[index];
        uint cbSize = *(uint*)info;
        *(RECT*)(info + 4) = new RECT(screen.Bounds);
        *(RECT*)(info + 20) = new RECT(screen.WorkArea);
        *(uint*)(info + 36) = screen.IsPrimary ? 1u : 0u; // MONITORINFOF_PRIMARY
        string device = $@"\\.\DISPLAY{index + 1}";
        if (unicode && cbSize >= 104)
        {
            CopyUtf16(device, (char*)(info + 40), 32);
        }
        else if (!unicode && cbSize >= 72)
        {
            CopyUtf8(device, info + 40, 32);
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "EnumDisplayMonitors")]
    private static int EnumDisplayMonitors(IntPtr hdc, RECT* clip, IntPtr callback, IntPtr data)
    {
        try
        {
            if (callback == IntPtr.Zero)
            {
                return 0;
            }

            var proc = (delegate* unmanaged<IntPtr, IntPtr, RECT*, IntPtr, int>)callback;
            IReadOnlyList<Screen> screens = Screens;
            for (int i = 0; i < screens.Count; i++)
            {
                RECT r = new(screens[i].Bounds);
                if (clip is not null)
                {
                    r.Left = Math.Max(r.Left, clip->Left);
                    r.Top = Math.Max(r.Top, clip->Top);
                    r.Right = Math.Min(r.Right, clip->Right);
                    r.Bottom = Math.Min(r.Bottom, clip->Bottom);
                    if (r.Left >= r.Right || r.Top >= r.Bottom)
                    {
                        continue;
                    }
                }

                if (proc(Win32Handles.MonitorFromScreenIndex(i), hdc, &r, data) == 0)
                {
                    break;
                }
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetDpiForWindow")]
    private static uint GetDpiForWindow(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { } window ? (uint)Dpi(window.Scale) : 0;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetDpiForSystem")]
    private static uint GetDpiForSystem()
    {
        try
        {
            return (uint)Win32SystemMetrics.SystemDpi;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "IsProcessDPIAware")]
    private static int IsProcessDPIAware() => 1;

    // ---- Input --------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "GetCursorPos")]
    private static int GetCursorPos(POINT* point)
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

    [UnmanagedCallersOnly(EntryPoint = "GetKeyState")]
    private static short GetKeyState(int virtualKey) => InputState.GetKeyState(virtualKey);

    [UnmanagedCallersOnly(EntryPoint = "GetAsyncKeyState")]
    private static short GetAsyncKeyState(int virtualKey) => InputState.IsDown(virtualKey) ? unchecked((short)0x8000) : (short)0;

    [UnmanagedCallersOnly(EntryPoint = "GetKeyboardState")]
    private static int GetKeyboardState(byte* keys)
    {
        if (keys is null)
        {
            return 0;
        }

        for (int vk = 0; vk < 256; vk++)
        {
            short state = InputState.GetKeyState(vk);
            keys[vk] = (byte)(((state & 0x8000) != 0 ? 0x80 : 0) | (state & 1));
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetKeyboardLayout")]
    private static IntPtr GetKeyboardLayout(uint threadId)
    {
        try
        {
            return Win32Handles.KeyboardLayoutOf(System.Globalization.CultureInfo.CurrentCulture);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetDoubleClickTime")]
    private static uint GetDoubleClickTime()
    {
        try
        {
            return (uint)PlatformServices.Current.SystemSettings.DoubleClickTime;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetCaretBlinkTime")]
    private static uint GetCaretBlinkTime()
    {
        try
        {
            return (uint)PlatformServices.Current.SystemSettings.CaretBlinkTime;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetMessagePos")]
    private static uint GetMessagePos()
    {
        (int x, int y) = InputState.CursorPosition;
        return ((uint)(ushort)(short)y << 16) | (ushort)(short)x;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetMessageTime")]
    private static int GetMessageTime() => Environment.TickCount;

    // ---- Windows ------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "IsWindow")]
    private static int IsWindow(IntPtr hwnd) => hwnd == Win32Handles.DesktopWindow || Window(hwnd) is not null ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "IsWindowVisible")]
    private static int IsWindowVisible(IntPtr hwnd)
    {
        try
        {
            return hwnd == Win32Handles.DesktopWindow || Window(hwnd) is { IsVisible: true } ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "IsWindowEnabled")]
    private static int IsWindowEnabled(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { IsEnabled: true } ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "IsIconic")]
    private static int IsIconic(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { State: 1 } ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "IsZoomed")]
    private static int IsZoomed(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { State: 2 } ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowRect")]
    private static int GetWindowRect(IntPtr hwnd, RECT* rect)
    {
        try
        {
            if (rect is null)
            {
                return 0;
            }

            if (hwnd == Win32Handles.DesktopWindow)
            {
                *rect = new RECT(Win32SystemMetrics.VirtualScreen(Screens));
                return 1;
            }

            if (Window(hwnd) is not { } window)
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            *rect = new RECT(window.FrameBounds);
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetClientRect")]
    private static int GetClientRect(IntPtr hwnd, RECT* rect)
    {
        try
        {
            if (rect is null)
            {
                return 0;
            }

            PixelRect bounds;
            if (hwnd == Win32Handles.DesktopWindow)
            {
                bounds = Win32SystemMetrics.VirtualScreen(Screens);
            }
            else if (Window(hwnd) is { } window)
            {
                bounds = window.Bounds;
            }
            else
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            *rect = new RECT { Right = bounds.Width, Bottom = bounds.Height };
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private static (int X, int Y) Origin(IntPtr hwnd)
    {
        if (Window(hwnd) is { } window)
        {
            PixelRect b = window.Bounds;
            return (b.X, b.Y);
        }

        return (0, 0);
    }

    [UnmanagedCallersOnly(EntryPoint = "ClientToScreen")]
    private static int ClientToScreen(IntPtr hwnd, POINT* point)
    {
        try
        {
            if (point is null || Window(hwnd) is null)
            {
                return 0;
            }

            (int x, int y) = Origin(hwnd);
            point->X += x;
            point->Y += y;
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "ScreenToClient")]
    private static int ScreenToClient(IntPtr hwnd, POINT* point)
    {
        try
        {
            if (point is null || Window(hwnd) is null)
            {
                return 0;
            }

            (int x, int y) = Origin(hwnd);
            point->X -= x;
            point->Y -= y;
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "MapWindowPoints")]
    private static int MapWindowPoints(IntPtr from, IntPtr to, POINT* points, uint count)
    {
        try
        {
            (int fx, int fy) = Origin(from);
            (int tx, int ty) = Origin(to);
            int dx = fx - tx, dy = fy - ty;
            for (uint i = 0; points is not null && i < count; i++)
            {
                points[i].X += dx;
                points[i].Y += dy;
            }

            return (int)(((uint)(ushort)(short)dy << 16) | (ushort)(short)dx);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>The registered windows, topmost first (popups above top-level windows, as WPF NT stacks them).</summary>
    internal static List<Win32Window> TopFirst()
    {
        Win32Window[] all = Win32Handles.Windows;
        var result = new List<Win32Window>(all.Length);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = all.Length - 1; i >= 0; i--)
            {
                if (all[i].IsPopup == (pass == 0))
                {
                    result.Add(all[i]);
                }
            }
        }

        return result;
    }

    [UnmanagedCallersOnly(EntryPoint = "WindowFromPoint")]
    private static IntPtr WindowFromPoint(long point)
    {
        try
        {
            (int x, int y) = Unpack(point);
            foreach (Win32Window window in TopFirst())
            {
                PixelRect b = window.FrameBounds;
                if (window.IsVisible && x >= b.X && y >= b.Y && x < b.Right && y < b.Bottom)
                {
                    return window.Handle;
                }
            }

            return IntPtr.Zero;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetParent")]
    private static IntPtr GetParent(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd)?.Owner ?? IntPtr.Zero;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetAncestor")]
    private static IntPtr GetAncestor(IntPtr hwnd, uint flags)
    {
        try
        {
            return Ancestor(hwnd, flags);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr Ancestor(IntPtr hwnd, uint flags)
    {
        if (Window(hwnd) is not { } window)
        {
            return IntPtr.Zero;
        }

        switch (flags)
        {
            case 1: // GA_PARENT
                return Win32Handles.DesktopWindow;
            case 3: // GA_ROOTOWNER
                IntPtr current = window.Handle;
                for (int depth = 0; depth < 64 && Window(current)?.Owner is { } owner && owner != IntPtr.Zero; depth++)
                {
                    current = owner;
                }

                return current;
            default: // GA_ROOT
                return window.Handle;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindow")]
    private static IntPtr GetWindow(IntPtr hwnd, uint command)
    {
        try
        {
            return RelatedWindow(hwnd, command);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr RelatedWindow(IntPtr hwnd, uint command)
    {
        List<Win32Window> order = TopFirst();
        int index = order.FindIndex(w => w.Handle == hwnd);
        if (index < 0)
        {
            return IntPtr.Zero;
        }

        return command switch
        {
            0 => order[0].Handle, // GW_HWNDFIRST
            1 => order[^1].Handle, // GW_HWNDLAST
            2 => index + 1 < order.Count ? order[index + 1].Handle : IntPtr.Zero, // GW_HWNDNEXT (below)
            3 => index > 0 ? order[index - 1].Handle : IntPtr.Zero, // GW_HWNDPREV (above)
            4 => order[index].Owner, // GW_OWNER
            _ => IntPtr.Zero, // GW_CHILD, GW_ENABLEDPOPUP: no child windows
        };
    }

    [UnmanagedCallersOnly(EntryPoint = "GetTopWindow")]
    private static IntPtr GetTopWindow(IntPtr hwnd)
    {
        try
        {
            if (hwnd != IntPtr.Zero && hwnd != Win32Handles.DesktopWindow)
            {
                return IntPtr.Zero;
            }

            List<Win32Window> order = TopFirst();
            return order.Count > 0 ? order[0].Handle : IntPtr.Zero;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetDesktopWindow")]
    private static IntPtr GetDesktopWindow() => Win32Handles.DesktopWindow;

    [UnmanagedCallersOnly(EntryPoint = "GetWindowTextW")]
    private static int GetWindowTextW(IntPtr hwnd, char* buffer, int capacity)
    {
        try
        {
            return Window(hwnd) is { } window ? CopyUtf16(window.Title, buffer, capacity) : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowTextA")]
    private static int GetWindowTextA(IntPtr hwnd, byte* buffer, int capacity)
    {
        try
        {
            return Window(hwnd) is { } window ? CopyUtf8(window.Title, buffer, capacity) : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowTextLengthW")]
    private static int GetWindowTextLengthW(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd)?.Title.Length ?? 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowTextLengthA")]
    private static int GetWindowTextLengthA(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { } window ? System.Text.Encoding.UTF8.GetByteCount(window.Title) : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetWindowTextW")]
    private static int SetWindowTextW(IntPtr hwnd, char* text)
    {
        try
        {
            return SetTitle(hwnd, Utf16(text));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetWindowTextA")]
    private static int SetWindowTextA(IntPtr hwnd, byte* text)
    {
        try
        {
            return SetTitle(hwnd, Utf8(text));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetWindowTextAuto")]
    private static int SetWindowTextAuto(IntPtr hwnd, byte* text)
    {
        try
        {
            return SetTitle(hwnd, AutoString(text));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private static int SetTitle(IntPtr hwnd, string? title)
    {
        if (Window(hwnd) is not { } window)
        {
            SetLastError(ERROR_INVALID_WINDOW_HANDLE);
            return 0;
        }

        window.Title = title ?? string.Empty;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowW")]
    private static IntPtr FindWindowW(char* className, char* title)
    {
        try
        {
            return FindWindow(Utf16(className), Utf16(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowA")]
    private static IntPtr FindWindowA(byte* className, byte* title)
    {
        try
        {
            return FindWindow(Utf8(className), Utf8(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "FindWindowAuto")]
    private static IntPtr FindWindowAuto(byte* className, byte* title)
    {
        try
        {
            return FindWindow(AutoString(className), AutoString(title));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>FindWindow</c>: a window of this process by title. A class name is never matched (WPF NT windows have no
    /// Win32 classes; a class lookup is usually a search for another process's window, which is not visible here).
    /// </summary>
    internal static IntPtr FindWindow(string? className, string? title)
    {
        if (className is not null)
        {
            return IntPtr.Zero;
        }

        foreach (Win32Window window in TopFirst())
        {
            if (!window.IsPopup && (title is null || window.Title == title))
            {
                return window.Handle;
            }
        }

        return IntPtr.Zero;
    }

    private const uint SWP_NOSIZE = 0x1;
    private const uint SWP_NOMOVE = 0x2;
    private const uint SWP_FRAMECHANGED = 0x20;
    private const uint SWP_SHOWWINDOW = 0x40;
    private const uint SWP_HIDEWINDOW = 0x80;

    [UnmanagedCallersOnly(EntryPoint = "SetWindowPos")]
    private static int SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags)
    {
        try
        {
            return SetPosition(hwnd, x, y, width, height, flags);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static int SetPosition(IntPtr hwnd, int x, int y, int width, int height, uint flags)
    {
        if (Window(hwnd) is not { } window)
        {
            SetLastError(ERROR_INVALID_WINDOW_HANDLE);
            return 0;
        }

        bool move = (flags & SWP_NOMOVE) == 0, size = (flags & SWP_NOSIZE) == 0;
        if (move || size)
        {
            // The position and size are the window rectangle's (GetWindowRect): the client area is inside the frame.
            PixelRect client = window.Bounds, frame = window.FrameBounds;
            int left = client.X - frame.X, top = client.Y - frame.Y;
            int horizontal = frame.Width - client.Width, vertical = frame.Height - client.Height;
            window.SetBounds(
                move ? x + left : null,
                move ? y + top : null,
                size ? Math.Max(1, width - horizontal) : null,
                size ? Math.Max(1, height - vertical) : null);
        }

        if ((flags & SWP_FRAMECHANGED) != 0)
        {
            window.FrameChanged();
        }

        if ((flags & SWP_SHOWWINDOW) != 0)
        {
            window.Show(Win32ShowCommand.ShowNA);
        }
        else if ((flags & SWP_HIDEWINDOW) != 0)
        {
            window.Show(Win32ShowCommand.Hide);
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "MoveWindow")]
    private static int MoveWindow(IntPtr hwnd, int x, int y, int width, int height, int repaint)
    {
        try
        {
            return SetPosition(hwnd, x, y, width, height, 0);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "ShowWindow")]
    private static int ShowWindow(IntPtr hwnd, int command)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                return 0;
            }

            Win32ShowCommand show = command is >= 0 and <= 11 ? (Win32ShowCommand)Math.Min(command, 10) : Win32ShowCommand.Show;
            return window.Show(show) ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "BringWindowToTop")]
    private static int BringWindowToTop(IntPtr hwnd)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                return 0;
            }

            window.Activate();
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetForegroundWindow")]
    private static int SetForegroundWindow(IntPtr hwnd)
    {
        try
        {
            return Window(hwnd) is { } window && window.Activate() ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetActiveWindow")]
    private static IntPtr SetActiveWindow(IntPtr hwnd)
    {
        try
        {
            IntPtr previous = Win32Handles.ForegroundWindow;
            return Window(hwnd) is { } window && window.Activate() ? previous : IntPtr.Zero;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetForegroundWindow")]
    private static IntPtr GetForegroundWindow() => Win32Handles.ForegroundWindow;

    [UnmanagedCallersOnly(EntryPoint = "EnumWindows")]
    private static int EnumWindows(IntPtr callback, IntPtr data)
    {
        try
        {
            return Enumerate(callback, data, threadId: null);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "EnumDesktopWindows")]
    private static int EnumDesktopWindows(IntPtr desktop, IntPtr callback, IntPtr data)
    {
        try
        {
            return Enumerate(callback, data, threadId: null);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "EnumThreadWindows")]
    private static int EnumThreadWindows(uint threadId, IntPtr callback, IntPtr data)
    {
        try
        {
            return Enumerate(callback, data, (int)threadId);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private static int Enumerate(IntPtr callback, IntPtr data, int? threadId)
    {
        if (callback == IntPtr.Zero)
        {
            return 0;
        }

        var proc = (delegate* unmanaged<IntPtr, IntPtr, int>)callback;
        foreach (Win32Window window in TopFirst())
        {
            if ((threadId is null || window.ThreadId == threadId) && proc(window.Handle, data) == 0)
            {
                break;
            }
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowThreadProcessId")]
    private static uint GetWindowThreadProcessId(IntPtr hwnd, uint* processId)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                return 0;
            }

            if (processId is not null)
            {
                *processId = (uint)Environment.ProcessId;
            }

            return (uint)window.ThreadId;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    private const int GWL_WNDPROC = -4;
    private const int GWL_HINSTANCE = -6;
    private const int GWL_HWNDPARENT = -8;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int GWL_ID = -12;

    [UnmanagedCallersOnly(EntryPoint = "GetWindowLong")]
    private static IntPtr GetWindowLong(IntPtr hwnd, int index)
    {
        try
        {
            return WindowLong(hwnd, index);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr WindowLong(IntPtr hwnd, int index)
    {
        if (Window(hwnd) is not { } window)
        {
            SetLastError(ERROR_INVALID_WINDOW_HANDLE);
            return IntPtr.Zero;
        }

        if (WindowClasses.TryGetWindowProcedure(window, index, out IntPtr procedure))
        {
            return procedure;
        }

        lock (window.WindowLongs)
        {
            if (window.WindowLongs.TryGetValue(index, out IntPtr stored))
            {
                return stored;
            }
        }

        switch (index)
        {
            case GWL_STYLE:
                long style = window.IsPopup ? 0x80000000L : 0x00CF0000L | 0x06000000L; // WS_POPUP; WS_OVERLAPPEDWINDOW | WS_CLIPSIBLINGS | WS_CLIPCHILDREN
                style |= window.IsVisible ? 0x10000000L : 0; // WS_VISIBLE
                style |= window.IsEnabled ? 0 : 0x08000000L; // WS_DISABLED
                style |= window.State switch { 1 => 0x20000000L, 2 => 0x01000000L, _ => 0 }; // WS_MINIMIZE, WS_MAXIMIZE
                return (IntPtr)(int)(uint)style;
            case GWL_EXSTYLE:
                long exStyle = window.IsPopup ? 0x08000080L : 0x00000100L; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW; WS_EX_WINDOWEDGE
                exStyle |= window.IsTopmost ? 0x8L : 0; // WS_EX_TOPMOST
                return (IntPtr)exStyle;
            case GWL_HWNDPARENT:
                return window.Owner;
            case GWL_HINSTANCE:
                return Kernel32.MainModule;
            default:
                return IntPtr.Zero; // GWL_WNDPROC, GWL_ID, GWL_USERDATA and the extra bytes: nothing set
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "SetWindowLong")]
    private static IntPtr SetWindowLong(IntPtr hwnd, int index, IntPtr value)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return IntPtr.Zero;
            }

            IntPtr previous = WindowLong(hwnd, index);
            if (WindowClasses.TrySetWindowProcedure(window, index, value))
            {
                SetLastError(ERROR_SUCCESS);
                return previous;
            }

            if (index != GWL_WNDPROC)
            {
                lock (window.WindowLongs)
                {
                    window.WindowLongs[index] = value;
                }
            }

            SetLastError(ERROR_SUCCESS);
            return previous;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetWindowPlacement")]
    private static int GetWindowPlacement(IntPtr hwnd, byte* placement)
    {
        try
        {
            if (placement is null || Window(hwnd) is not { } window)
            {
                return 0;
            }

            // WINDOWPLACEMENT { UINT length, flags, showCmd; POINT ptMinPosition, ptMaxPosition; RECT rcNormalPosition; }
            new Span<byte>(placement + 4, 40).Clear();
            ((uint*)placement)[2] = window.State switch { 1 => 2u, 2 => 3u, _ => 1u };
            ((int*)placement)[3] = ((int*)placement)[4] = -1;
            ((int*)placement)[5] = ((int*)placement)[6] = -1;
            *(RECT*)(placement + 28) = new RECT(window.FrameBounds);
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private const uint WM_CLOSE = 0x10;
    private const uint WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;
    private const uint WM_SYSCOMMAND = 0x112;

    [UnmanagedCallersOnly(EntryPoint = "SendMessage")]
    private static IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            return Deliver(hwnd, message, wParam, lParam);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "PostMessage")]
    private static int PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Window(hwnd) is not { } window)
        {
            SetLastError(ERROR_INVALID_WINDOW_HANDLE);
            return 0;
        }

        // On the window's thread later, as Win32 queues it.
        window.Post(() =>
        {
            try
            {
                Deliver(hwnd, message, wParam, lParam);
            }
            catch (Exception e)
            {
                Trace.Write($"PostMessage {message:X}: {e.Message}");
            }
        });
        return 1;
    }

    /// <summary>
    /// A message sent or posted to a WPF NT window: its <c>HwndSource</c>'s hooks first (an application's own
    /// messages, registered or <c>WM_USER</c>/<c>WM_APP</c>, reach its hooks as on Windows); unhandled, WM_CLOSE and
    /// WM_SYSCOMMAND (SC_CLOSE, SC_MINIMIZE, SC_MAXIMIZE, SC_RESTORE) do what DefWindowProc does; others return 0.
    /// </summary>
    private static IntPtr Deliver(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Window(hwnd) is not { } window)
        {
            return IntPtr.Zero;
        }

        if (window.SendMessage((int)message, wParam, lParam, out IntPtr result))
        {
            return result;
        }

        switch (message)
        {
            case WM_CLOSE:
                window.Close();
                break;
            case WM_NCLBUTTONDOWN when (int)wParam == HTCAPTION:
                // As DefWindowProc: a press on the caption starts the system's move. Applications send it themselves:
                // from their own title bar's drag (MahApps.Metro), or to drag a window they just created with the
                // button still down (AvalonDock's floating windows).
                window.BeginMove();
                break;
            case WM_SYSCOMMAND:
                switch ((int)wParam & 0xFFF0)
                {
                    case 0xF060: // SC_CLOSE
                        window.Close();
                        break;
                    case 0xF020: // SC_MINIMIZE
                        window.Show(Win32ShowCommand.Minimize);
                        break;
                    case 0xF030: // SC_MAXIMIZE
                        window.Show(Win32ShowCommand.ShowMaximized);
                        break;
                    case 0xF120: // SC_RESTORE
                        window.Show(Win32ShowCommand.Restore);
                        break;
                }

                break;
        }

        return IntPtr.Zero;
    }

    [UnmanagedCallersOnly(EntryPoint = "DestroyWindow")]
    private static int DestroyWindow(IntPtr hwnd)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            window.Close();
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetDC")]
    private static IntPtr GetDC(IntPtr hwnd) => Win32Handles.CreateDeviceContext(hwnd == Win32Handles.DesktopWindow ? IntPtr.Zero : hwnd);

    [UnmanagedCallersOnly(EntryPoint = "ReleaseDC")]
    private static int ReleaseDC(IntPtr hwnd, IntPtr hdc) => Win32Handles.ReleaseDeviceContext(hdc) ? 1 : 0;

    [UnmanagedCallersOnly(EntryPoint = "GetWindowDisplayAffinity")]
    private static int GetWindowDisplayAffinity(IntPtr hwnd, uint* affinity)
    {
        if (affinity is null || Window(hwnd) is null)
        {
            return 0;
        }

        *affinity = 0; // WDA_NONE
        return 1;
    }

    // ---- WinEvents -------------------------------------------------------------------------------------------------

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;

    private sealed record WinEventHook(IntPtr Handle, uint Min, uint Max, IntPtr Callback, SynchronizationContext? Context, uint ThreadId);

    private static readonly Dictionary<IntPtr, WinEventHook> s_winEventHooks = new();
    private static long s_nextHook;
    private static bool s_foregroundListening;

    /// <summary>
    /// <c>SetWinEventHook</c>: EVENT_SYSTEM_FOREGROUND is reported when a window of the process becomes the foreground
    /// window (out of context: on the thread that set the hook, through its synchronization context, as Win32 calls
    /// it from that thread's message loop); other events are not reported. Returns the hook's handle.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "SetWinEventHook")]
    private static IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, IntPtr callback, uint processId, uint threadId, uint flags)
    {
        try
        {
            var hook = new WinEventHook((IntPtr)(0x0E700000 + Interlocked.Increment(ref s_nextHook)), eventMin, eventMax, callback, SynchronizationContext.Current, (uint)Win32Thread.CurrentThreadId);
            lock (s_winEventHooks)
            {
                s_winEventHooks[hook.Handle] = hook;
                if (!s_foregroundListening)
                {
                    s_foregroundListening = true;
                    Win32Handles.ForegroundChanged += OnForegroundChanged;
                }
            }

            return hook.Handle;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "UnhookWinEvent")]
    private static int UnhookWinEvent(IntPtr hook)
    {
        lock (s_winEventHooks)
        {
            return s_winEventHooks.Remove(hook) ? 1 : 0;
        }
    }

    private static void OnForegroundChanged(IntPtr hwnd)
    {
        WinEventHook[] hooks;
        lock (s_winEventHooks)
        {
            hooks = new WinEventHook[s_winEventHooks.Count];
            s_winEventHooks.Values.CopyTo(hooks, 0);
        }

        uint time = (uint)Environment.TickCount;
        uint thread = (uint)Win32Thread.CurrentThreadId;
        foreach (WinEventHook hook in hooks)
        {
            if (hook.Callback == IntPtr.Zero || EVENT_SYSTEM_FOREGROUND < hook.Min || EVENT_SYSTEM_FOREGROUND > hook.Max)
            {
                continue;
            }

            void Call()
            {
                try
                {
                    // WINEVENTPROC(HWINEVENTHOOK, DWORD event, HWND, LONG idObject (OBJID_WINDOW), LONG idChild (CHILDID_SELF), DWORD thread, DWORD time)
                    ((delegate* unmanaged<IntPtr, uint, IntPtr, int, int, uint, uint, void>)hook.Callback)(hook.Handle, EVENT_SYSTEM_FOREGROUND, hwnd, 0, 0, thread, time);
                }
                catch (Exception e)
                {
                    Trace.Write($"WinEvent callback: {e.Message}");
                }
            }

            if (hook.Context is { } context && hook.ThreadId != thread)
            {
                context.Post(_ => Call(), null);
            }
            else
            {
                Call();
            }
        }
    }

    // ---- Attention, messages ----------------------------------------------------------------------------------------

    /// <summary>
    /// <c>FlashWindowEx(FLASHWINFO*)</c>: the platform's attention request (X11 <c>_NET_WM_STATE_DEMANDS_ATTENTION</c>,
    /// macOS <c>requestUserAttention</c>), FLASHW_STOP ends it; returns whether the window was active.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "FlashWindowEx")]
    private static int FlashWindowEx(uint* info)
    {
        try
        {
            // FLASHWINFO { UINT cbSize; HWND hwnd; DWORD dwFlags; UINT uCount; DWORD dwTimeout; }
            if (info is null || Window(*(IntPtr*)(info + 2)) is not { } window)
            {
                return 0;
            }

            uint flags = *(uint*)((byte*)info + 16);
            bool wasActive = Win32Handles.ForegroundWindow == window.Handle;
            window.RequestAttention(flags != 0 && !wasActive);
            return wasActive ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>FlashWindow(HWND, BOOL invert)</c>: as FlashWindowEx (invert: ask for attention; else stop).</summary>
    [UnmanagedCallersOnly(EntryPoint = "FlashWindow")]
    private static int FlashWindow(IntPtr hwnd, int invert)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                return 0;
            }

            bool wasActive = Win32Handles.ForegroundWindow == window.Handle;
            window.RequestAttention(invert != 0 && !wasActive);
            return wasActive ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>MessageBeep(UINT type)</c> (and <c>System.Media.SystemSounds</c>, which calls it): the platform's system sound
    /// for the type (<see cref="PlatformSounds.MessageBeep"/>); succeeds whether or not the platform has sounds.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "MessageBeep")]
    private static int MessageBeep(uint type)
    {
        PlatformSounds.MessageBeep(type);
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "RegisterWindowMessageW")]
    private static uint RegisterWindowMessageW(char* name) => Win32Handles.RegisterWindowMessage(Utf16(name));

    // ---- String resources ---------------------------------------------------------------------------------------

    // The strings of user32's string table that applications load for their own caption buttons (MahApps.Metro and
    // ControlzEx: LoadString(LoadLibrary("user32.dll"), 900...905)), as English Windows has them.
    private static readonly Dictionary<uint, string> s_user32Strings = new()
    {
        [900] = "Minimize",
        [901] = "Maximize",
        [902] = "Restore Up",
        [903] = "Restore Down",
        [904] = "Help",
        [905] = "Close",
    };

    private static readonly Dictionary<uint, IntPtr> s_user32StringResources = new();

    /// <summary>A string resource of a module: user32's caption button texts; none for other modules.</summary>
    internal static string? StringResource(IntPtr module, uint id) =>
        string.Equals(Kernel32.LibraryOf(module), "user32", StringComparison.Ordinal) && s_user32Strings.TryGetValue(id, out string? text) ? text : null;

    [UnmanagedCallersOnly(EntryPoint = "LoadStringW")]
    private static int LoadStringW(IntPtr module, uint id, char* buffer, int capacity)
    {
        try
        {
            string? text = StringResource(module, id);
            if (text is null)
            {
                SetLastError(1814); // ERROR_RESOURCE_NAME_NOT_FOUND
                if (buffer is not null && capacity > 0)
                {
                    buffer[0] = '\0';
                }

                return 0;
            }

            if (capacity == 0)
            {
                // A read-only pointer to the resource itself (not NUL-terminated), as Windows returns.
                if (buffer is not null)
                {
                    lock (s_user32StringResources)
                    {
                        if (!s_user32StringResources.TryGetValue(id, out IntPtr resource))
                        {
                            s_user32StringResources[id] = resource = Marshal.StringToHGlobalUni(text);
                        }

                        *(IntPtr*)buffer = resource;
                    }
                }

                return text.Length;
            }

            return CopyUtf16(text, buffer, capacity);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadStringA")]
    private static int LoadStringA(IntPtr module, uint id, byte* buffer, int capacity)
    {
        try
        {
            string? text = StringResource(module, id);
            if (text is null)
            {
                SetLastError(1814); // ERROR_RESOURCE_NAME_NOT_FOUND
                if (buffer is not null && capacity > 0)
                {
                    buffer[0] = 0;
                }

                return 0;
            }

            return CopyUtf8(text, buffer, capacity);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "RegisterWindowMessageA")]
    private static uint RegisterWindowMessageA(byte* name) => Win32Handles.RegisterWindowMessage(Utf8(name));

    [UnmanagedCallersOnly(EntryPoint = "RegisterWindowMessageAuto")]
    private static uint RegisterWindowMessageAuto(byte* name) => Win32Handles.RegisterWindowMessage(AutoString(name));

    /// <summary>The pseudo handle of the process's window station (<c>WinSta0</c>, interactive).</summary>
    internal static readonly IntPtr WindowStation = (IntPtr)0x5A0;

    [UnmanagedCallersOnly(EntryPoint = "GetProcessWindowStation")]
    private static IntPtr GetProcessWindowStation() => WindowStation;

    [UnmanagedCallersOnly(EntryPoint = "GetUserObjectInformationW")]
    private static int GetUserObjectInformationW(IntPtr handle, int index, byte* info, uint length, uint* needed)
    {
        try
        {
            return UserObjectInformation(index, info, length, needed, unicode: true);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetUserObjectInformationA")]
    private static int GetUserObjectInformationA(IntPtr handle, int index, byte* info, uint length, uint* needed)
    {
        try
        {
            return UserObjectInformation(index, info, length, needed, unicode: false);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    private static int UserObjectInformation(int index, byte* info, uint length, uint* needed, bool unicode)
    {
        const string name = "WinSta0";
        uint size = index switch
        {
            1 => 12u, // UOI_FLAGS: USEROBJECTFLAGS
            2 or 3 => unicode ? (uint)((name.Length + 1) * 2) : (uint)(name.Length + 1), // UOI_NAME, UOI_TYPE
            _ => 0u,
        };
        if (needed is not null)
        {
            *needed = size;
        }

        if (size == 0 || info is null || length < size)
        {
            SetLastError(size == 0 ? ERROR_INVALID_PARAMETER : 122); // ERROR_INSUFFICIENT_BUFFER
            return 0;
        }

        if (index == 1)
        {
            ((int*)info)[0] = 0; // fInherit
            ((int*)info)[1] = 0; // fReserved
            ((uint*)info)[2] = 1; // WSF_VISIBLE: an interactive window station
            return 1;
        }

        string text = index == 2 ? name : "WindowStation";
        if (unicode)
        {
            CopyUtf16(text, (char*)info, (int)(length / 2));
        }
        else
        {
            CopyUtf8(text, info, (int)length);
        }

        return 1;
    }
}
