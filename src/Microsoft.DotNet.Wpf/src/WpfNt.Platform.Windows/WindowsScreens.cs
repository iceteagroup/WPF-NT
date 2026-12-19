// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The monitors (<c>EnumDisplayMonitors</c>, <c>GetMonitorInfo</c>) with their effective DPI (<c>GetDpiForMonitor</c>),
/// in physical pixels of the virtual desktop (the thread is per-monitor DPI aware). The list is cached and refreshed
/// on <c>WM_DISPLAYCHANGE</c>, <c>WM_DPICHANGED</c> and work-area changes.
/// </summary>
internal sealed unsafe class WindowsScreens : IScreens
{
    [ThreadStatic]
    private static List<IntPtr>? s_monitors;

    private readonly System.Threading.Lock _lock = new();
    private Screen[]? _screens;

    /// <inheritdoc/>
    public IReadOnlyList<Screen> All
    {
        get
        {
            lock (_lock)
            {
                return _screens ??= Enumerate();
            }
        }
    }

    /// <inheritdoc/>
    public event EventHandler? Changed;

    /// <summary>The monitors changed: the list is read again on next use.</summary>
    internal void Invalidate()
    {
        lock (_lock)
        {
            _screens = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gets the scale of the screen a logical position falls on (the primary screen's when there is none).</summary>
    internal double ScaleAt((double X, double Y)? position) => ScaleAt(All, position);

    /// <summary>
    /// Gets the scale of the screen on which a logical position (device pixels divided by that screen's scale) lies;
    /// the primary screen's when the position is null or on no screen.
    /// </summary>
    internal static double ScaleAt(IReadOnlyList<Screen> screens, (double X, double Y)? position)
    {
        if (screens.Count == 0)
        {
            return 1.0;
        }

        if (position is { } p)
        {
            foreach (Screen screen in screens)
            {
                double x = p.X * screen.Scale;
                double y = p.Y * screen.Scale;
                PixelRect b = screen.Bounds;
                if (x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height)
                {
                    return screen.Scale;
                }
            }
        }

        foreach (Screen screen in screens)
        {
            if (screen.IsPrimary)
            {
                return screen.Scale;
            }
        }

        return screens[0].Scale;
    }

    /// <summary>A screen from a monitor's rectangles and effective DPI.</summary>
    internal static Screen ToScreen(Win32.RECT bounds, Win32.RECT work, uint dpi, bool primary) => new(
        new PixelRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
        new PixelRect(work.Left, work.Top, work.Width, work.Height),
        dpi == 0 ? 1.0 : dpi / 96.0,
        primary);

    private static Screen[] Enumerate()
    {
        IntPtr previous = Win32.SetThreadDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            var monitors = s_monitors = new List<IntPtr>();
            Win32.EnumDisplayMonitors(IntPtr.Zero, null, &OnMonitor, IntPtr.Zero);
            s_monitors = null;
            var screens = new List<Screen>(monitors.Count);
            foreach (IntPtr monitor in monitors)
            {
                var info = new Win32.MONITORINFO { CbSize = (uint)sizeof(Win32.MONITORINFO) };
                if (!Win32.GetMonitorInfo(monitor, &info))
                {
                    continue;
                }

                uint dpi = Win32.GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 ? dpiX : 96;
                screens.Add(ToScreen(info.RcMonitor, info.RcWork, dpi, (info.DwFlags & Win32.MONITORINFOF_PRIMARY) != 0));
            }

            if (screens.Count == 0)
            {
                screens.Add(new Screen(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1.0, IsPrimary: true));
            }

            // The primary screen first.
            screens.Sort((a, b) => b.IsPrimary.CompareTo(a.IsPrimary));
            return [.. screens];
        }
        finally
        {
            if (previous != IntPtr.Zero)
            {
                Win32.SetThreadDpiAwarenessContext(previous);
            }
        }
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(IntPtr monitor, IntPtr hdc, Win32.RECT* rect, IntPtr data)
    {
        s_monitors?.Add(monitor);
        return 1;
    }
}
