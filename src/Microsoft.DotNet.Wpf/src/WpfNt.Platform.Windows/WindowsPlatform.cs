// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows.Native;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.Windows.WindowsPlatform))]

namespace WpfNt.Platform.Windows;

/// <summary>
/// The native Windows platform (docs/PLAN.md, section 7.2): Win32 windows and message loops, per-monitor DPI, input
/// (mouse, keyboard, IMM32 compositions, pen), monitors, system settings, the clipboard and OLE drops. Every
/// dispatcher thread gets its own Win32 loop, and windows belong to the thread that creates them, as on Win32.
/// </summary>
/// <remarks>
/// Not upstream's Win32 path (<c>HwndSource</c>/<c>HwndTarget</c>, which needs Microsoft's native composition engine):
/// WPF NT renders with its managed renderer and presents frames to these windows through the platform layer, like on
/// the other platforms.
/// </remarks>
public sealed class WindowsPlatform : IPlatform, IWindowingPlatform
{
    [ThreadStatic]
    private static bool s_dpiAware;

    private readonly Lock _lock = new();
    private WindowsDispatcherLoop? _broadcastLoop;
    private WindowsClipboard? _clipboard;
    private WindowsGeolocation? _geolocation;
    private int _applicationActive = -1;
    private int _iconState; // 0 not loaded, 1 loaded, 2 none
    private IntPtr _largeIcon;
    private IntPtr _smallIcon;

    /// <summary>Initializes a new instance of the <see cref="WindowsPlatform"/> class.</summary>
    /// <exception cref="PlatformNotSupportedException">Not on Windows.</exception>
    public WindowsPlatform()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WPF NT: the Windows platform runs on Windows only.");
        }

        // Per-monitor DPI awareness (v2), usually set already by PresentationCore's module initializer. When the process
        // was made system aware first (an application manifest), every thread that creates windows is made per-monitor
        // aware itself; Windows then draws their captions with the system DPI's metrics (mixed mode).
        Win32.SetProcessDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    }

    /// <inheritdoc/>
    public string Name => "Windows";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => WindowsSettings;

    /// <inheritdoc/>
    public IScreens Screens => WindowsScreens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <summary>Gets true: layered windows show their frames' alpha (<c>UpdateLayeredWindow</c>).</summary>
    public bool SupportsTransparency => true;

    /// <summary>Gets the system clipboard once a dispatcher loop exists (its window owns what WPF NT places).</summary>
    public IPlatformClipboard? Clipboard => _clipboard;

    /// <inheritdoc/>
    public IPlatformGeolocation? Geolocation => WindowsGeolocation.IsAvailable ? _geolocation ??= new WindowsGeolocation() : null;

    /// <summary>Gets the system's message box and file dialogs (user32, the shell's common item dialogs).</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs { get; } = new WindowsDialogs();

    /// <summary>Plays a system sound with user32's <c>MessageBeep</c> (the sound scheme's sound for the type).</summary>
    public bool PlaySystemSound(PlatformSystemSound sound) => Win32.MessageBeep((uint)sound);

    internal WindowsSystemSettings WindowsSettings { get; } = new();

    internal WindowsScreens WindowsScreens { get; } = new();

    internal WindowsDropTargets DropTargets { get; } = new();

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        EnsureThreadDpiAwareness();
        bool first;
        lock (_lock)
        {
            first = _broadcastLoop is null;
        }

        var loop = new WindowsDispatcherLoop(this, client, receivesBroadcasts: first);
        if (first)
        {
            lock (_lock)
            {
                _broadcastLoop = loop;
                _clipboard = new WindowsClipboard(loop.Hwnd);
            }
        }

        return loop;
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);

        // UI Automation of the windows' WPF content (WM_GETOBJECT, PlatformAccessibility.Win32GetObject), when the
        // application ships WpfNt.Accessibility.
        PlatformAccessibility.EnsureDesktopBridge();
        return new WindowsWindow(this, options, client);
    }

    /// <summary>Makes the calling thread per-monitor DPI aware (v2), once.</summary>
    internal static void EnsureThreadDpiAwareness()
    {
        if (!s_dpiAware)
        {
            s_dpiAware = true;
            Win32.SetThreadDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
    }

    /// <summary>A broadcast reached the notification window; returns whether it was consumed.</summary>
    internal bool OnBroadcast(uint message, IntPtr wParam)
    {
        switch (message)
        {
            case Win32.WM_SETTINGCHANGE:
                if ((uint)(long)wParam == Win32.SPI_SETWORKAREA)
                {
                    WindowsScreens.Invalidate();
                }

                WindowsSettings.RaiseChanged();
                return false;

            case Win32.WM_SYSCOLORCHANGE:
            case Win32.WM_THEMECHANGED:
            case Win32.WM_DWMCOLORIZATIONCOLORCHANGED:
                WindowsSettings.RaiseChanged();
                return false;

            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DPICHANGED:
                WindowsScreens.Invalidate();
                return false;

            case Win32.WM_CLIPBOARDUPDATE:
                _clipboard?.OnClipboardUpdate();
                return true;

            default:
                return false;
        }
    }

    /// <summary><c>WM_ACTIVATEAPP</c>: raises the application's activation once per change.</summary>
    internal void SetApplicationActive(bool active)
    {
        int value = active ? 1 : 0;
        if (Interlocked.Exchange(ref _applicationActive, value) != value)
        {
            PlatformServices.RaiseApplicationActivationChanged(active);
        }
    }

    /// <summary>Gets the application's icon (the first icon of the executable), if it has one.</summary>
    internal unsafe bool ApplicationIcon(out IntPtr large, out IntPtr small)
    {
        if (_iconState == 0)
        {
            IntPtr l = IntPtr.Zero, s = IntPtr.Zero;
            string? path = Environment.ProcessPath;
            if (path is not null && Win32.ExtractIconEx(path, 0, &l, &s, 1) > 0 && l != IntPtr.Zero)
            {
                _largeIcon = l;
                _smallIcon = s == IntPtr.Zero ? l : s;
                _iconState = 1;
            }
            else
            {
                _iconState = 2;
            }
        }

        large = _largeIcon;
        small = _smallIcon;
        return _iconState == 1;
    }
}
