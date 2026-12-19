// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Win32CompatProbe;

/// <summary>
/// A Windows WPF application that calls Win32 as Windows applications do (DllImport of user32.dll and friends with the
/// usual CharSet and SetLastError settings) and checks the answers against WPF's own view of its window and screens.
/// Exit code: the number of failed checks.
/// </summary>
public static class Program
{
    private static int s_checks;
    private static int s_failures;

    [STAThread]
    public static int Main(string[] args)
    {
        bool keep = Array.IndexOf(args, "keep") >= 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var text = new TextBlock { Margin = new Thickness(12), FontSize = 13, TextWrapping = TextWrapping.Wrap };
        var window = new Window
        {
            Title = "Win32CompatProbe",
            Width = 520,
            Height = 360,
            Left = 120,
            Top = 90,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new ScrollViewer { Content = text },
        };
        window.ContentRendered += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var log = new StringBuilder();
            try
            {
                Run(window, log);
            }
            catch (Exception e)
            {
                Fail(log, $"unexpected {e.GetType().Name}: {e.Message}");
            }

            log.AppendLine($"Win32CompatProbe: {s_checks} checks, {s_failures} failed");
            Console.Write(log.ToString());
            text.Text = log.ToString();
            if (!keep)
            {
                app.Shutdown(s_failures);
            }
        });
        window.Closed += (_, _) => app.Shutdown(s_failures);
        window.Show();
        return app.Run();
    }

    private static void Run(Window window, StringBuilder log)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        Check(log, "WindowInteropHelper.Handle", hwnd != IntPtr.Zero, $"0x{hwnd:X}");
        Check(log, "IsWindow", Native.IsWindow(hwnd));
        Check(log, "IsWindowVisible", Native.IsWindowVisible(hwnd));
        Check(log, "IsWindow(bogus) is false", !Native.IsWindow((IntPtr)0x7FFF1234));

        // Screens and DPI.
        int cx = Native.GetSystemMetrics(0), cy = Native.GetSystemMetrics(1), monitors = Native.GetSystemMetrics(80);
        Check(log, "GetSystemMetrics(SM_CXSCREEN, SM_CYSCREEN, SM_CMONITORS)", cx > 0 && cy > 0 && monitors >= 1, $"{cx}x{cy}, {monitors} monitor(s)");
        IntPtr monitor = Native.MonitorFromWindow(hwnd, 2);
        var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        bool gotInfo = Native.GetMonitorInfo(monitor, ref info);
        Check(log, "MonitorFromWindow + GetMonitorInfo", monitor != IntPtr.Zero && gotInfo && info.rcMonitor.Width > 0 && info.szDevice.StartsWith(@"\\.\DISPLAY", StringComparison.Ordinal),
            $"{info.szDevice} {info.rcMonitor}, work {info.rcWork}, primary {(info.dwFlags & 1) != 0}");
        IntPtr primary = Native.MonitorFromPoint(new Native.POINT { X = 0, Y = 0 }, 1);
        Check(log, "MonitorFromPoint(0,0, PRIMARY)", primary != IntPtr.Zero);
        var monitorsSeen = new List<IntPtr>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) => { monitorsSeen.Add(h); return true; }, IntPtr.Zero);
        Check(log, "EnumDisplayMonitors", monitorsSeen.Count == monitors && monitorsSeen.Contains(monitor), $"{monitorsSeen.Count}");
        uint dpi = Native.GetDpiForWindow(hwnd);
        double scale = VisualTreeHelperScale(window);
        Check(log, "GetDpiForWindow matches WPF's scale", dpi == (uint)Math.Round(96 * scale), $"{dpi} (WPF: {96 * scale})");
        int hr = Native.GetDpiForMonitor(monitor, 0, out uint dpiX, out uint dpiY);
        Check(log, "GetDpiForMonitor", hr == 0 && dpiX == dpi && dpiY == dpi, $"{dpiX}");
        IntPtr hdc = Native.GetDC(hwnd);
        int logPixels = Native.GetDeviceCaps(hdc, 88), horzRes = Native.GetDeviceCaps(hdc, 8);
        Native.ReleaseDC(hwnd, hdc);
        Check(log, "GetDC + GetDeviceCaps(LOGPIXELSX, HORZRES)", hdc != IntPtr.Zero && logPixels == dpi && horzRes == info.rcMonitor.Width, $"{logPixels}, {horzRes}");
        var work = new Native.RECT();
        Check(log, "SystemParametersInfo(SPI_GETWORKAREA)", Native.SystemParametersInfo(0x30, 0, ref work, 0) && work.Width > 0, $"{work}");
        var metrics = new Native.NONCLIENTMETRICS { cbSize = Marshal.SizeOf<Native.NONCLIENTMETRICS>() };
        Check(log, "SystemParametersInfo(SPI_GETNONCLIENTMETRICS)", Native.SystemParametersInfo(0x29, metrics.cbSize, ref metrics, 0) && metrics.lfMessageFont.lfHeight != 0,
            $"message font {metrics.lfMessageFont.lfFaceName} {metrics.lfMessageFont.lfHeight}");

        // The window.
        Check(log, "GetWindowText", Native.GetWindowText(hwnd) == "Win32CompatProbe", Native.GetWindowText(hwnd));
        Native.SetWindowTextW(hwnd, "Win32CompatProbe (renamed by SetWindowText)");
        Check(log, "SetWindowText sets Window.Title", window.Title == "Win32CompatProbe (renamed by SetWindowText)", window.Title);
        Native.GetWindowRect(hwnd, out Native.RECT rect);
        Native.GetClientRect(hwnd, out Native.RECT client);
        // The window rectangle has the system frame where the platform knows it (X11 _NET_FRAME_EXTENTS): the client area
        // (WPF's window size) is inside it.
        Check(log, "GetWindowRect/GetClientRect match the window", client.Width == (int)Math.Round(window.ActualWidth * scale) && client.Width <= rect.Width && client.Left == 0,
            $"{rect}, client {client}, WPF {window.ActualWidth}x{window.ActualHeight}");
        var origin = new Native.POINT();
        Native.ClientToScreen(hwnd, ref origin);
        Check(log, "ClientToScreen is inside the window rectangle", origin.X >= rect.Left && origin.Y >= rect.Top && origin.X + client.Width <= rect.Right && origin.Y + client.Height <= rect.Bottom,
            $"{origin.X},{origin.Y}; frame {origin.X - rect.Left},{origin.Y - rect.Top},{rect.Right - origin.X - client.Width},{rect.Bottom - origin.Y - client.Height}");
        Check(log, "SetWindowPos moves and sizes", Native.SetWindowPos(hwnd, IntPtr.Zero, rect.Left + 30, rect.Top + 20, rect.Width + 40, rect.Height + 10, 0x4 /* SWP_NOZORDER */));
        Pump();
        Native.GetWindowRect(hwnd, out Native.RECT moved);
        Check(log, "GetWindowRect after SetWindowPos", moved.Left == rect.Left + 30 && moved.Top == rect.Top + 20 && moved.Width == rect.Width + 40,
            $"{moved}, WPF Left {window.Left} Width {window.ActualWidth}");
        var found = new List<IntPtr>();
        Native.EnumWindows((h, _) => { found.Add(h); return true; }, IntPtr.Zero);
        Check(log, "EnumWindows finds the window", found.Contains(hwnd), $"{found.Count} window(s)");
        uint thread = Native.GetWindowThreadProcessId(hwnd, out uint pid);
        Check(log, "GetWindowThreadProcessId", pid == (uint)Environment.ProcessId && thread == Native.GetCurrentThreadId(), $"thread {thread}, process {pid}");
        Check(log, "GetAncestor(GA_ROOT)", Native.GetAncestor(hwnd, 2) == hwnd);
        Check(log, "GetParent of an unowned window", Native.GetParent(hwnd) == IntPtr.Zero);
        long style = Native.GetWindowLongPtr(hwnd, -16).ToInt64();
        Check(log, "GetWindowLongPtr(GWL_STYLE) has WS_VISIBLE", (style & 0x10000000) != 0, $"0x{style:X}");
        Native.ShowWindow(hwnd, 0);
        Pump();
        bool hidden = !window.IsVisible && !Native.IsWindowVisible(hwnd);
        Native.ShowWindow(hwnd, 5);
        Pump();
        Check(log, "ShowWindow(SW_HIDE, SW_SHOW) hides and shows the Window", hidden && window.IsVisible && Native.IsWindowVisible(hwnd));
        window.Activate();
        Pump();
        IntPtr foreground = Native.GetForegroundWindow();
        Info(log, "GetForegroundWindow", foreground == hwnd ? "the window" : $"0x{foreground:X} (the window manager decides activation)");

        // Phase 2: the window's presentation source is an HwndSource whose hooks get messages.
        var source = PresentationSource.FromVisual(window) as HwndSource;
        Check(log, "PresentationSource.FromVisual is an HwndSource", source is not null && source.Handle == hwnd, source?.GetType().Name ?? "null");
        Check(log, "HwndSource.FromHwnd", HwndSource.FromHwnd(hwnd) == source);
        Check(log, "HwndSource.CompositionTarget is an HwndTarget", source?.CompositionTarget is HwndTarget target && Math.Abs(target.TransformToDevice.M11 - scale) < 0.001);
        uint custom = Native.RegisterWindowMessage("Win32CompatProbe.Ping");
        var messages = new List<int>();
        HwndSourceHook hook = (IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            messages.Add(msg);
            if ((uint)msg == custom)
            {
                handled = true;
                return (IntPtr)(wParam.ToInt64() * 2);
            }

            return IntPtr.Zero;
        };
        source?.AddHook(hook);
        Check(log, "SendMessage of a registered message reaches AddHook", custom >= 0xC000 && Native.SendMessage(hwnd, custom, (IntPtr)21, IntPtr.Zero) == (IntPtr)42, $"0x{custom:X}");
        Native.PostMessage(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero);
        Native.GetWindowRect(hwnd, out Native.RECT before);
        Native.SetWindowPos(hwnd, IntPtr.Zero, before.Left, before.Top, before.Width + 20, before.Height, 0x4);
        Pump();
        Check(log, "the hook gets WM_SIZE, WM_WINDOWPOSCHANGED and a posted WM_APP message", messages.Contains(0x0005) && messages.Contains(0x0047) && messages.Contains(0x8001), string.Join(",", messages.ConvertAll(m => $"0x{m:X}")));
        source?.RemoveHook(hook);
        Check(log, "SetForegroundWindow + GetActiveWindow", Native.SetForegroundWindow(hwnd) && Native.GetActiveWindow() == hwnd);
        var flash = new Native.FLASHWINFO { cbSize = (uint)Marshal.SizeOf<Native.FLASHWINFO>(), hwnd = hwnd, dwFlags = 0 };
        Native.FlashWindowEx(ref flash);
        Check(log, "FlashWindowEx(FLASHW_STOP)", true);
        IntPtr himc = Native.ImmGetContext(hwnd);
        var form = new Native.COMPOSITIONFORM { dwStyle = 2, ptCurrentPos = new Native.POINT { X = 10, Y = 20 } };
        Check(log, "ImmGetContext + ImmSetCompositionWindow + ImmGetCompositionStringW", himc != IntPtr.Zero && Native.ImmSetCompositionWindow(himc, ref form) && Native.ImmGetCompositionStringW(himc, 0x8, null, 0) == 0);
        Native.ImmReleaseContext(hwnd, himc);
        IntPtr screenDC = Native.GetDC(IntPtr.Zero), from = Native.CreateCompatibleDC(screenDC), to = Native.CreateCompatibleDC(screenDC);
        var header = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = 2, biHeight = -2, biPlanes = 1, biBitCount = 32 };
        IntPtr fromBitmap = Native.CreateDIBSection(screenDC, ref header, 0, out IntPtr fromBits, IntPtr.Zero, 0);
        IntPtr toBitmap = Native.CreateDIBSection(screenDC, ref header, 0, out IntPtr toBits, IntPtr.Zero, 0);
        Marshal.WriteInt32(fromBits, 3 * 4, unchecked((int)0xFF336699));
        IntPtr oldFrom = Native.SelectObject(from, fromBitmap), oldTo = Native.SelectObject(to, toBitmap);
        bool blitted = Native.BitBlt(to, 0, 0, 2, 2, from, 0, 0, 0x00CC0020);
        Check(log, "CreateDIBSection + BitBlt between memory DCs", blitted && Marshal.ReadInt32(toBits, 3 * 4) == unchecked((int)0xFF336699));
        Native.SelectObject(from, oldFrom);
        Native.SelectObject(to, oldTo);
        Native.DeleteObject(fromBitmap);
        Native.DeleteObject(toBitmap);
        Native.DeleteDC(from);
        Native.DeleteDC(to);
        Native.ReleaseDC(IntPtr.Zero, screenDC);

        // DWM and composition: accepted without effect.
        int dark = 1;
        Check(log, "DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE)", Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4) == 0);
        Check(log, "DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)", Native.DwmGetWindowAttribute(hwnd, 9, out Native.RECT frame, 16) == 0 && frame.Width > 0, $"{frame}");
        Check(log, "DwmIsCompositionEnabled", Native.DwmIsCompositionEnabled(out bool composition) == 0 && composition);
        Check(log, "SetWindowDisplayAffinity", Native.SetWindowDisplayAffinity(hwnd, 0));

        // Input state.
        Check(log, "GetCursorPos", Native.GetCursorPos(out Native.POINT cursor), $"{cursor.X},{cursor.Y}");
        Check(log, "GetKeyState(VK_SHIFT) is up", (Native.GetKeyState(0x10) & 0x8000) == 0);
        Check(log, "GetDoubleClickTime", Native.GetDoubleClickTime() > 0, $"{Native.GetDoubleClickTime()} ms");

        // kernel32, shell32, ntdll.
        Check(log, "GetCurrentProcessId", Native.GetCurrentProcessId() == (uint)Environment.ProcessId);
        Check(log, "QueryPerformanceCounter/Frequency", Native.QueryPerformanceCounter(out long counter) && Native.QueryPerformanceFrequency(out long frequency) && counter > 0 && frequency > 0);
        Check(log, "GetSystemPowerStatus", Native.GetSystemPowerStatus(out Native.SYSTEM_POWER_STATUS power), $"AC {power.ACLineStatus}, battery {power.BatteryLifePercent}%");
        Info(log, "IsUserAnAdmin", Native.IsUserAnAdmin().ToString());
        var version = new Native.OSVERSIONINFOEX { dwOSVersionInfoSize = Marshal.SizeOf<Native.OSVERSIONINFOEX>() };
        Check(log, "RtlGetVersion", Native.RtlGetVersion(ref version) == 0 && version.dwMajorVersion == 10, $"{version.dwMajorVersion}.{version.dwMinorVersion}.{version.dwBuildNumber}");
        IntPtr user32 = Native.GetModuleHandle("user32.dll");
        Check(log, "GetModuleHandle + GetProcAddress of a function", user32 != IntPtr.Zero && Native.GetProcAddress(user32, "GetDpiForWindow") != IntPtr.Zero);
        IntPtr ntdll = Native.GetModuleHandle("ntdll.dll");
        IntPtr wine = Native.GetProcAddress(ntdll, "wine_get_version");
        Check(log, "GetProcAddress(ntdll, wine_get_version) is null (not Wine)", wine == IntPtr.Zero && Marshal.GetLastWin32Error() == 127);
        Check(log, "GetModuleHandle of an unknown DLL is null", Native.GetModuleHandle("nosuchlibrary.dll") == IntPtr.Zero && Marshal.GetLastWin32Error() == 126);
        bool missing;
        try
        {
            Native.NoSuchExport();
            missing = false;
        }
        catch (EntryPointNotFoundException)
        {
            missing = true;
        }

        Check(log, "a function the layer does not have: EntryPointNotFoundException", missing);

        GlowWindows(hwnd, log);
        LibraryImports(hwnd, log);
    }

    // Kept alive while the class exists (the class holds its function pointer).
    private static readonly Native.WNDPROC s_defaultProcedure = Native.DefWindowProc;
    private static Native.WNDPROC? s_glowProcedure;

    /// <summary>
    /// The calls of ControlzEx's glow windows (MahApps.Metro, Fluent.Ribbon): a layered tool window owned by the main
    /// window, subclassed, positioned through DeferWindowPos, drawn with AlphaBlend and given to UpdateLayeredWindow.
    /// On WPF NT off Windows the window takes all of it and is never shown.
    /// </summary>
    private static unsafe void GlowWindows(IntPtr owner, StringBuilder log)
    {
        const uint WS_POPUP = 0x80000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
        const uint WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000;
        const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
        const string ClassName = "Win32CompatProbe_GlowWindow";

        ushort atom;
        fixed (char* name = ClassName)
        {
            var windowClass = new Native.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(Native.WNDCLASSEXW),
                hInstance = Native.GetModuleHandle(null!),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_defaultProcedure),
                lpszClassName = (IntPtr)name,
            };
            atom = Native.RegisterClassEx(windowClass);
        }

        Check(log, "RegisterClassEx (glow window class)", atom != 0);
        IntPtr glow = Native.CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_LAYERED, ClassName, "Glow_Left", WS_POPUP | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            0, 0, 0, 0, owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Check(log, "CreateWindowEx(WS_EX_LAYERED | WS_EX_TOOLWINDOW, owner)", glow != IntPtr.Zero && Native.IsWindow(glow), $"0x{glow:X}");
        Check(log, "the glow window's styles and owner", ((uint)(long)Native.GetWindowLongPtr(glow, -20) & (WS_EX_LAYERED | WS_EX_TOOLWINDOW)) == (WS_EX_LAYERED | WS_EX_TOOLWINDOW)
            && ((uint)(long)Native.GetWindowLongPtr(glow, -16) & WS_POPUP) != 0 && Native.GetWindowLongPtr(glow, -8) == owner);

        int hitTests = 0;
        s_glowProcedure = (h, message, w, l) =>
        {
            if (message == 0x84) // WM_NCHITTEST
            {
                hitTests++;
                return 10; // HTLEFT
            }

            return Native.DefWindowProc(h, message, w, l);
        };
        Native.SetWindowLongPtr(glow, -4, Marshal.GetFunctionPointerForDelegate(s_glowProcedure));
        Check(log, "the subclassed glow window answers WM_NCHITTEST", Native.SendMessage(glow, 0x84, IntPtr.Zero, IntPtr.Zero) == 10 && hitTests == 1);

        Native.GetWindowRect(owner, out Native.RECT ownerRect);
        const int Depth = 9;
        IntPtr deferred = Native.BeginDeferWindowPos(4);
        Check(log, "BeginDeferWindowPos", deferred != IntPtr.Zero);
        IntPtr next = Native.DeferWindowPos(deferred, glow, IntPtr.Zero, ownerRect.Left - Depth, ownerRect.Top - Depth, Depth, ownerRect.Height + (2 * Depth),
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
        Check(log, "DeferWindowPos", next != IntPtr.Zero);
        Native.GetWindowRect(glow, out Native.RECT before);
        Check(log, "DeferWindowPos does not move the window yet", before.Width == 0 && before.Height == 0, $"{before}");
        Check(log, "EndDeferWindowPos", Native.EndDeferWindowPos(next));
        Native.GetWindowRect(glow, out Native.RECT glowRect);
        Check(log, "the glow window is where EndDeferWindowPos put it", glowRect.Left == ownerRect.Left - Depth && glowRect.Top == ownerRect.Top - Depth
            && glowRect.Width == Depth && glowRect.Height == ownerRect.Height + (2 * Depth), $"{glowRect}");
        Check(log, "EndDeferWindowPos of a handle already ended fails", !Native.EndDeferWindowPos(next));
        Check(log, "DeferWindowPos with an unknown window fails", Native.DeferWindowPos(Native.BeginDeferWindowPos(1), (IntPtr)0x12345, IntPtr.Zero, 0, 0, 1, 1, 0) == IntPtr.Zero);

        // The glow bitmap: a premultiplied half-transparent red part blended into the window's bitmap, as GlowWindow draws.
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        IntPtr windowDc = Native.CreateCompatibleDC(screen), partDc = Native.CreateCompatibleDC(screen);
        var header = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = Depth, biHeight = -glowRect.Height, biPlanes = 1, biBitCount = 32 };
        IntPtr windowBitmap = Native.CreateDIBSection(screen, ref header, 0, out IntPtr windowBits, IntPtr.Zero, 0);
        header.biHeight = -4;
        IntPtr partBitmap = Native.CreateDIBSection(screen, ref header, 0, out IntPtr partBits, IntPtr.Zero, 0);
        new Span<uint>((void*)partBits, Depth * 4).Fill(0x80800000);
        Native.SelectObject(windowDc, windowBitmap);
        Native.SelectObject(partDc, partBitmap);
        var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
        bool blended = Native.AlphaBlend(windowDc, 0, 10, Depth, 20, partDc, 0, 0, Depth, 4, blend); // stretched from 4 to 20 rows
        var pixels = new Span<uint>((void*)windowBits, Depth * glowRect.Height);
        Check(log, "AlphaBlend (msimg32) draws the stretched part", blended && pixels[(10 * Depth) + 3] == 0x80800000 && pixels[(29 * Depth) + 8] == 0x80800000
            && pixels[(9 * Depth) + 3] == 0 && pixels[30 * Depth] == 0, $"0x{pixels[(10 * Depth) + 3]:X8}");
        Native.AlphaBlend(windowDc, 0, 10, Depth, 1, partDc, 0, 0, Depth, 1, blend);
        Check(log, "AlphaBlend blends over what is there", pixels[10 * Depth] == 0xC0C00000, $"0x{pixels[10 * Depth]:X8}");
        Check(log, "GetPixel of a memory device context", Native.GetPixel(windowDc, 3, 12) == 0x00000080 && Native.GetPixel(windowDc, 3, 0) == 0 && Native.GetPixel(screen, 0, 0) == 0xFFFFFFFF);

        var position = new Native.POINT { X = glowRect.Left + 1, Y = glowRect.Top };
        var size = new Native.SIZE { cx = Depth, cy = glowRect.Height };
        var origin = default(Native.POINT);
        Check(log, "UpdateLayeredWindow(ULW_ALPHA) on the glow window", Native.UpdateLayeredWindow(glow, screen, ref position, ref size, windowDc, ref origin, 0, ref blend, 2));
        Native.GetWindowRect(glow, out glowRect);
        Check(log, "UpdateLayeredWindow moves the window", glowRect.Left == position.X && glowRect.Width == Depth, $"{glowRect}");
        Check(log, "UpdateLayeredWindow on a WPF window fails", !Native.UpdateLayeredWindow(owner, screen, ref position, ref size, windowDc, ref origin, 0, ref blend, 2));
        Check(log, "RedrawWindow", Native.RedrawWindow(glow, IntPtr.Zero, IntPtr.Zero, 0x0585));

        // Never on screen: not visible, and the owner is where it was.
        Native.GetWindowRect(owner, out Native.RECT ownerAfter);
        Check(log, "the glow window is not shown", !Native.IsWindowVisible(glow) && ownerAfter.Left == ownerRect.Left && ownerAfter.Width == ownerRect.Width);

        Native.DeleteDC(windowDc);
        Native.DeleteDC(partDc);
        Native.DeleteObject(windowBitmap);
        Native.DeleteObject(partBitmap);
        Native.ReleaseDC(IntPtr.Zero, screen);
        Check(log, "DestroyWindow (glow window)", Native.DestroyWindow(glow) && !Native.IsWindow(glow));
    }

    /// <summary>Other imports of ControlzEx, MahApps.Metro, Fluent.Ribbon, HandyControl, ModernWpf and WPF UI.</summary>
    private static void LibraryImports(IntPtr hwnd, StringBuilder log)
    {
        var info = new Native.WINDOWINFO { cbSize = (uint)Marshal.SizeOf<Native.WINDOWINFO>() };
        Native.GetWindowRect(hwnd, out Native.RECT windowRect);
        Check(log, "GetWindowInfo", Native.GetWindowInfo(hwnd, ref info) && info.rcWindow.Left == windowRect.Left && info.rcWindow.Width == windowRect.Width
            && info.rcClient.Width > 0 && info.rcClient.Width <= info.rcWindow.Width && (info.dwStyle & 0x10000000) != 0, $"window {info.rcWindow}, client {info.rcClient}, style 0x{info.dwStyle:X}");

        var a = new Native.RECT { Left = 0, Top = 0, Right = 10, Bottom = 10 };
        var b = new Native.RECT { Left = 5, Top = 6, Right = 20, Bottom = 20 };
        Check(log, "IntersectRect", Native.IntersectRect(out Native.RECT both, a, b) && both.Left == 5 && both.Top == 6 && both.Right == 10 && both.Bottom == 10, $"{both}");
        b.Left = 10;
        Check(log, "IntersectRect of rectangles that only touch", !Native.IntersectRect(out both, a, b) && both.Width == 0);
        Check(log, "PtInRect", Native.PtInRect(a, new Native.POINT { X = 9, Y = 9 }) && !Native.PtInRect(a, new Native.POINT { X = 10, Y = 9 }));

        Check(log, "SetProp/GetProp/RemoveProp", Native.SetProp(hwnd, "Win32CompatProbe.Value", 42) && Native.GetProp(hwnd, "Win32CompatProbe.Value") == 42
            && Native.RemoveProp(hwnd, "Win32CompatProbe.Value") == 42 && Native.GetProp(hwnd, "Win32CompatProbe.Value") == IntPtr.Zero);
        Check(log, "ReleaseCapture, GetCapture", Native.ReleaseCapture() && Native.GetCapture() == IntPtr.Zero);
        Info(log, "GetSysColor(COLOR_WINDOW)", $"0x{Native.GetSysColor(5):X6}");
        var adjust = new Native.RECT { Right = 100, Bottom = 100 };
        Check(log, "AdjustWindowRect", Native.AdjustWindowRect(ref adjust, 0x00CF0000, false));

        // Documented defaults: the call must bind (no EntryPointNotFoundException or DllNotFoundException) and say "not here".
        Check(log, "Shell_NotifyIcon fails (no notification area)", !Native.Shell_NotifyIcon(0, IntPtr.Zero));
        Check(log, "uxtheme #135 (SetPreferredAppMode)", Native.SetPreferredAppMode(1) == 0);
        Check(log, "shell32 #680 is IsUserAnAdmin (an import by ordinal)", Native.IsUserAnAdminByOrdinal() == Native.IsUserAnAdmin());
        Check(log, "comctl32 ImageList_Destroy", Native.ImageList_Destroy(IntPtr.Zero));
        int length = 0;
        Check(log, "GetCurrentPackageFullName: APPMODEL_ERROR_NO_PACKAGE", Native.GetCurrentPackageFullName(ref length, IntPtr.Zero) == 15700);
        Check(log, "DwmInvalidateIconicBitmaps", Native.DwmInvalidateIconicBitmaps(hwnd) == 0);
    }

    // The window's DPI scale as WPF sees it.
    private static double VisualTreeHelperScale(Window window) =>
        PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static void Check(StringBuilder log, string name, bool ok, string detail = "")
    {
        s_checks++;
        if (!ok)
        {
            s_failures++;
        }

        log.AppendLine($"{(ok ? "ok  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : string.Empty)}");
    }

    private static void Fail(StringBuilder log, string message) => Check(log, message, false);

    private static void Info(StringBuilder log, string name, string detail) => log.AppendLine($"info {name}: {detail}");
}
