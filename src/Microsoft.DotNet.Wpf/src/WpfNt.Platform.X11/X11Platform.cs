// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.X11.X11Platform))]

namespace WpfNt.Platform.X11;

/// <summary>
/// The native X11 platform (docs/PLAN.md, section 7.2): Xlib windows (ICCCM and EWMH), a poll loop on the X
/// connection, frames put with MIT-SHM (else <c>XPutImage</c>), input through XInput 2 (smooth scrolling) or core
/// events, XKB keys and XIM text input, RandR monitors, XSETTINGS, the CLIPBOARD and PRIMARY selections, and XDND
/// drops into and drags out of WPF NT windows. libX11 and its extension libraries are loaded at run time.
/// </summary>
/// <remarks>
/// Every dispatcher thread gets its own X connection and loop, and windows belong to the thread that creates them,
/// as on Win32. The first thread's connection also watches the desktop (monitors, work area, settings).
/// </remarks>
public sealed unsafe class X11Platform : IPlatform, IWindowingPlatform, IPlatformScreenCapture
{
    /// <inheritdoc/>
    public bool TryCaptureScreen(PixelRect area, out byte[]? pixels) => X11ScreenCapture.TryCapture(area, out pixels);

    [ThreadStatic]
    private static X11Connection? s_connection;

    private readonly Lock _lock = new();
    private readonly IntPtr _display;
    private readonly X11Atoms _atoms;
    private readonly X11SystemSettings _settings = new();
    private readonly X11Screens _screens;
    private X11Connection? _desktopConnection;
    private X11Selections? _selections;
    private double _scale = 1.0;

    /// <summary>Initializes a new instance of the <see cref="X11Platform"/> class: connects to the X server.</summary>
    /// <exception cref="PlatformNotSupportedException">No X server can be reached (no <c>DISPLAY</c>, no libX11).</exception>
    public X11Platform()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
        {
            throw new PlatformNotSupportedException("WPF NT: the X11 platform runs on Linux and FreeBSD.");
        }

        try
        {
            Xlib.XInitThreads();
            X11Connection.InstallErrorHandler();
            _display = Xlib.XOpenDisplay(null);
        }
        catch (DllNotFoundException e)
        {
            throw new PlatformNotSupportedException("WPF NT: libX11 is not installed.", e);
        }

        if (_display == IntPtr.Zero)
        {
            throw new PlatformNotSupportedException("WPF NT: cannot open the X display '" + Environment.GetEnvironmentVariable("DISPLAY") + "'.");
        }

        _atoms = new X11Atoms(_display);
        Root = Xlib.XRootWindow(_display, Xlib.XDefaultScreen(_display));
        _screens = new X11Screens(ReadScreens);
        LoadSettings(watch: false);
    }

    /// <summary>Gets whether X11 tracing is on (<c>WPFNT_X11_TRACE</c>).</summary>
    internal static bool Trace { get; } = Environment.GetEnvironmentVariable("WPFNT_X11_TRACE") is { Length: > 0 } and not "0";

    /// <summary>Writes a trace line when <see cref="Trace"/> is on.</summary>
    internal static void Log(string message)
    {
        if (Trace)
        {
            Console.Error.WriteLine("WPF NT (X11): " + message);
        }
    }

    /// <inheritdoc/>
    public string Name => "X11";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <summary>Gets the CLIPBOARD selection (served by a thread with its own connection).</summary>
    public IPlatformClipboard? Clipboard => Selections;

    /// <summary>Gets the PRIMARY selection: text selected in a text box, pasted with the middle button.</summary>
    public IPlatformPrimarySelection? PrimarySelection => Selections?.Primary;

    /// <summary>
    /// Rings the X server's bell (<c>XBell</c> at the base volume), whatever the sound: X11 has one bell, which desktops
    /// play as their alert sound or flash as a visual bell.
    /// </summary>
    public bool PlaySystemSound(PlatformSystemSound sound)
    {
        lock (_lock)
        {
            Xlib.XBell(_display, 0);
            Xlib.XFlush(_display);
        }

        return true;
    }

    internal X11Selections? Selections
    {
        get
        {
            lock (_lock)
            {
                return _selections ??= X11Selections.Start();
            }
        }
    }

    internal IntPtr Root { get; }

    /// <summary>Gets the user-interface scale (device pixels per logical unit).</summary>
    internal double Scale => _scale;

    internal X11SystemSettings Settings => _settings;

    /// <summary>Gets the window of the XSETTINGS manager, or zero.</summary>
    internal IntPtr XSettingsOwner { get; private set; }

    private IntPtr _watchedSettingsOwner;

    /// <summary>
    /// Gets whether windows show per-pixel alpha: a compositing manager owns <c>_NET_WM_CM_S</c><i>n</i> and the screen
    /// has a 32-bit TrueColor visual. <c>WPFNT_X11_ARGB=0</c> turns it off.
    /// </summary>
    public bool SupportsTransparency
    {
        get
        {
            if (Environment.GetEnvironmentVariable("WPFNT_X11_ARGB") is "0")
            {
                return false;
            }

            lock (_lock)
            {
                int screen = Xlib.XDefaultScreen(_display);
                XVisualInfo info;
                return Xlib.XGetSelectionOwner(_display, _atoms["_NET_WM_CM_S" + screen]) != IntPtr.Zero
                    && Xlib.XMatchVisualInfo(_display, screen, 32, Xlib.TrueColor, &info) != 0;
            }
        }
    }

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        X11Connection? connection = s_connection;
        if (connection is null)
        {
            bool first;
            lock (_lock)
            {
                first = _desktopConnection is null;
                connection = X11Connection.Create(this, first ? _display : IntPtr.Zero)
                    ?? throw new InvalidOperationException("WPF NT (X11): cannot open the X display for a new dispatcher thread.");
                if (first)
                {
                    _desktopConnection = connection;
                }
            }

            s_connection = connection;
            if (first)
            {
                LoadSettings(watch: true);
            }
        }

        return new X11DispatcherLoop(connection, client);
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        X11Connection connection = s_connection
            ?? throw new InvalidOperationException("WPF NT (X11): windows are created on dispatcher threads.");

        // X11 has no accessibility of its own: WPF NT's AT-SPI2 bridge, when the application ships WpfNt.Accessibility.
        PlatformAccessibility.EnsureDesktopBridge();
        return new X11Window(connection, options, client);
    }

    internal void OnLoopDisposed(X11Connection connection)
    {
        if (s_connection == connection && connection != _desktopConnection)
        {
            s_connection = null;
            connection.Dispose();
        }
    }

    /// <summary>Monitors or the work area changed: re-read the screens.</summary>
    internal void InvalidateScreens() => _screens.Invalidate();

    /// <summary>The XSETTINGS manager or the resource database changed (the desktop connection's thread).</summary>
    internal void ReloadSettings(X11Connection connection)
    {
        double oldScale = _scale;
        LoadSettings(watch: true);
        if (_scale != oldScale)
        {
            _screens.Invalidate();
            foreach (X11Window window in new List<X11Window>(connection.Windows))
            {
                window.OnScaleChanged();
            }
        }
    }

    private void LoadSettings(bool watch)
    {
        IntPtr owner;
        Dictionary<string, object> values = new(StringComparer.Ordinal);
        double resourceDpi;
        lock (_lock)
        {
            int screen = Xlib.XDefaultScreen(_display);
            owner = Xlib.XGetSelectionOwner(_display, _atoms["_XSETTINGS_S" + screen]);
            if (owner != IntPtr.Zero)
            {
                // The manager's window is watched once the desktop connection's loop runs (the first load, from the
                // constructor, does not watch: comparing with XSettingsOwner there left the manager unwatched, so
                // a changed Xft/DPI or theme never reached WPF).
                if (watch && owner != _watchedSettingsOwner)
                {
                    Xlib.XSelectInput(_display, owner, Xlib.PropertyChangeMask | Xlib.StructureNotifyMask);
                    _watchedSettingsOwner = owner;
                }

                if (ReadBytes(owner, _atoms["_XSETTINGS_SETTINGS"]) is { } data)
                {
                    values = X11SystemSettings.ParseXSettings(data);
                }
            }

            byte[]? resources = ReadBytes(Root, _atoms["RESOURCE_MANAGER"]);
            resourceDpi = X11SystemSettings.ParseResourceDpi(resources is null ? null : System.Text.Encoding.UTF8.GetString(resources));
        }

        XSettingsOwner = owner;
        _settings.Update(values, resourceDpi);
        _scale = Environment.GetEnvironmentVariable("WPFNT_X11_SCALE") is { } forced && double.TryParse(forced, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) && s > 0
            ? s
            : _settings.Scale;
        X11Cursors.Configure(
            _settings.Values.TryGetValue("Gtk/CursorThemeName", out object? theme) ? theme as string : null,
            _settings.Values.TryGetValue("Gtk/CursorThemeSize", out object? size) && size is int pixels ? pixels : 0,
            _scale);
    }

    private byte[]? ReadBytes(IntPtr window, IntPtr property)
    {
        if (Xlib.XGetWindowProperty(_display, window, property, 0, 1 << 22, 0, Xlib.AnyPropertyType, out IntPtr type, out int format, out ulong items, out _, out byte* data) != 0)
        {
            return null;
        }

        try
        {
            return data == null || type == IntPtr.Zero || format != 8 ? null : new ReadOnlySpan<byte>(data, (int)items).ToArray();
        }
        finally
        {
            if (data != null)
            {
                Xlib.XFree(data);
            }
        }
    }

    private IReadOnlyList<Screen> ReadScreens()
    {
        var monitors = new List<(PixelRect Bounds, bool Primary)>();
        PixelRect? workArea = null;
        List<PixelRect>? monitorWorkAreas = null;
        lock (_lock)
        {
            try
            {
                XRRMonitorInfo* infos = XRandR.XRRGetMonitors(_display, Root, 1, out int count);
                if (infos != null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        monitors.Add((new PixelRect(infos[i].X, infos[i].Y, infos[i].Width, infos[i].Height), infos[i].Primary != 0));
                    }

                    XRandR.XRRFreeMonitors(infos);
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                // RandR 1.5 is missing: the whole screen is one monitor.
            }

            // Xinerama heads RandR does not describe (Xephyr and Xnest with several screens, Xinerama layouts: their
            // RandR reports the first screen only), as GTK falls back to Xinerama.
            try
            {
                if (XXinerama.XineramaIsActive(_display) != 0)
                {
                    XineramaScreenInfo* heads = XXinerama.XineramaQueryScreens(_display, out int count);
                    if (heads != null)
                    {
                        var rects = new List<PixelRect>(count);
                        for (int i = 0; i < count; i++)
                        {
                            rects.Add(new PixelRect(heads[i].XOrg, heads[i].YOrg, heads[i].Width, heads[i].Height));
                        }

                        Xlib.XFree(heads);
                        if (X11Screens.PreferHeads(monitors, rects))
                        {
                            monitors.Clear();
                            for (int i = 0; i < rects.Count; i++)
                            {
                                monitors.Add((rects[i], i == 0));
                            }
                        }
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                // No libXinerama.
            }

            if (monitors.Count == 0)
            {
                int screen = Xlib.XDefaultScreen(_display);
                monitors.Add((new PixelRect(0, 0, Xlib.XDisplayWidth(_display, screen), Xlib.XDisplayHeight(_display, screen)), true));
            }

            long desktop = 0;
            if (ReadLongs(Root, _atoms["_NET_CURRENT_DESKTOP"]) is { Length: > 0 } current)
            {
                desktop = current[0];
            }

            if (ReadLongs(Root, _atoms["_NET_WORKAREA"]) is { } areas && areas.Length >= (desktop * 4) + 4)
            {
                int o = (int)desktop * 4;
                workArea = new PixelRect((int)areas[o], (int)areas[o + 1], (int)areas[o + 2], (int)areas[o + 3]);
            }

            // Mutter and KWin publish a work area per monitor too.
            if (ReadLongs(Root, _atoms["_GTK_WORKAREAS_D" + desktop.ToString(System.Globalization.CultureInfo.InvariantCulture)]) is { Length: >= 4 } perMonitor)
            {
                monitorWorkAreas = new List<PixelRect>();
                for (int o = 0; o + 3 < perMonitor.Length; o += 4)
                {
                    monitorWorkAreas.Add(new PixelRect((int)perMonitor[o], (int)perMonitor[o + 1], (int)perMonitor[o + 2], (int)perMonitor[o + 3]));
                }
            }
        }

        return X11Screens.Build(monitors, workArea, monitorWorkAreas, _scale);
    }

    private long[]? ReadLongs(IntPtr window, IntPtr property)
    {
        if (Xlib.XGetWindowProperty(_display, window, property, 0, 4096, 0, Xlib.AnyPropertyType, out IntPtr type, out int format, out ulong items, out _, out byte* data) != 0)
        {
            return null;
        }

        try
        {
            if (data == null || type == IntPtr.Zero || format != 32)
            {
                return null;
            }

            return new ReadOnlySpan<long>(data, (int)items).ToArray();
        }
        finally
        {
            if (data != null)
            {
                Xlib.XFree(data);
            }
        }
    }
}
