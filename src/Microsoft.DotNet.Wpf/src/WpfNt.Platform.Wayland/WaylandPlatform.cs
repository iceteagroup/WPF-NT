// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.Wayland.WaylandPlatform))]

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The native Wayland platform (docs/PLAN.md, section 7): xdg-shell toplevels and popups, server-side decorations
/// where the compositor offers xdg-decoration and WPF NT's own title bar elsewhere (GNOME), frames in <c>wl_shm</c>
/// buffers paced by frame callbacks, HiDPI with fractional-scale and viewporter (else integer buffer scales), wl_seat
/// pointer, keyboard (xkbcommon), touch and tablet (pen) input, cursor-shape or cursor themes and cursor files,
/// text-input-v3 compositions, the clipboard (<c>wl_data_device</c>), the primary selection, drops and drags with an
/// icon; window icons, whole-window opacity and idle inhibition where the compositor has those protocols.
/// libwayland-client, libwayland-cursor and libxkbcommon are loaded at run time.
/// </summary>
/// <remarks>
/// Every dispatcher thread gets its own connection and loop, and windows belong to the thread that creates them, as
/// on Win32 and with the X11 backend. The first thread's connection also watches the outputs and owns the clipboard.
/// </remarks>
public sealed class WaylandPlatform : IPlatform, IWindowingPlatform
{
    [ThreadStatic]
    private static WaylandConnection? s_connection;

    private readonly Lock _lock = new();
    private readonly WaylandConnection _desktop;
    private readonly WaylandScreens _screens;
    private readonly WaylandSystemSettings _settings = new();
    private bool _desktopAdopted;

    /// <summary>Initializes a new instance of the <see cref="WaylandPlatform"/> class: connects to the compositor.</summary>
    /// <exception cref="PlatformNotSupportedException">
    /// No compositor can be reached (no <c>WAYLAND_DISPLAY</c>, no libwayland-client), or it lacks <c>wl_compositor</c>,
    /// <c>wl_shm</c> or <c>xdg_wm_base</c>: WPF NT then selects the next platform (SDL, X11).
    /// </exception>
    public WaylandPlatform()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
        {
            throw new PlatformNotSupportedException("WPF NT: the Wayland platform runs on Linux and FreeBSD.");
        }

        _screens = new WaylandScreens(ReadScreens);
        try
        {
            _desktop = WaylandConnection.Connect(this, watchesDesktop: true);
        }
        catch (DllNotFoundException e)
        {
            throw new PlatformNotSupportedException("WPF NT: libwayland-client is not installed.", e);
        }
        catch (EntryPointNotFoundException e)
        {
            throw new PlatformNotSupportedException("WPF NT: libwayland-client is older than 1.20.", e);
        }

        _settings.Start();
        Log($"connected: {_desktop.Globals.Count} globals, seat {_desktop.Seat is not null}, decorations {(_desktop.DecorationManager is null ? "client-side" : "server-side")}, fractional scale {_desktop.FractionalScaleManager is not null}");
    }

    /// <summary>Gets whether Wayland tracing is on (<c>WPFNT_WAYLAND_TRACE</c>).</summary>
    internal static bool Trace { get; } = Environment.GetEnvironmentVariable("WPFNT_WAYLAND_TRACE") is { Length: > 0 } and not "0";

    /// <summary>Writes a trace line when <see cref="Trace"/> is on.</summary>
    internal static void Log(string message)
    {
        if (Trace)
        {
            Console.Error.WriteLine("WPF NT (Wayland): " + message);
        }
    }

    /// <inheritdoc/>
    public string Name => "Wayland";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <summary>Gets the clipboard (<c>wl_data_device</c> of the first dispatcher thread's seat), or null without a seat.</summary>
    public IPlatformClipboard? Clipboard => _desktop.Selections;

    /// <summary>Gets the primary selection (<c>zwp_primary_selection_v1</c>), or null when the compositor has none.</summary>
    public IPlatformPrimarySelection? PrimarySelection => _desktop.Selections?.Primary;

    /// <summary>Gets whether windows show the alpha of their frames: Wayland compositors always composite (ARGB buffers).</summary>
    public bool SupportsTransparency => Environment.GetEnvironmentVariable("WPFNT_WAYLAND_ARGB") is not "0";

    internal WaylandSystemSettings Settings => _settings;

    /// <summary>Gets the connection that watches the desktop (tests).</summary>
    internal WaylandConnection DesktopConnection => _desktop;

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        WaylandConnection? connection = s_connection;
        if (connection is null)
        {
            lock (_lock)
            {
                if (!_desktopAdopted)
                {
                    _desktopAdopted = true;
                    _desktop.Adopt();
                    connection = _desktop;
                }
                else
                {
                    connection = WaylandConnection.Connect(this, watchesDesktop: false);
                    _connections.Add(connection);
                }
            }

            s_connection = connection;
        }

        return new WaylandDispatcherLoop(connection, client);
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        WaylandConnection connection = s_connection
            ?? throw new InvalidOperationException("WPF NT (Wayland): windows are created on dispatcher threads.");

        // Wayland has no accessibility of its own: WPF NT's AT-SPI2 bridge, when the application ships WpfNt.Accessibility.
        PlatformAccessibility.EnsureDesktopBridge();
        return new WaylandWindow(connection, options, client);
    }

    internal void OnLoopDisposed(WaylandConnection connection)
    {
        if (s_connection == connection && connection != _desktop)
        {
            s_connection = null;
            lock (_lock)
            {
                _connections.Remove(connection);
            }

            connection.Dispose();
        }
    }

    private readonly List<WaylandConnection> _connections = new();
    private volatile bool _keepDisplayAwake;

    /// <summary>Gets whether the display is kept awake (<see cref="SetKeepDisplayAwake"/>).</summary>
    internal bool KeepsDisplayAwake => _keepDisplayAwake;

    /// <summary>
    /// Keeps the display awake while video plays: each dispatcher thread's connection puts an idle inhibitor
    /// (<c>zwp_idle_inhibitor_v1</c>) on one of its shown windows, which the compositor honors while that window is
    /// visible. Without idle-inhibit (Weston's headless backend) nothing happens. Any thread.
    /// </summary>
    public void SetKeepDisplayAwake(bool awake)
    {
        _keepDisplayAwake = awake;
        WaylandConnection[] connections;
        lock (_lock)
        {
            connections = [_desktop, .. _connections];
        }

        foreach (WaylandConnection connection in connections)
        {
            connection.Wake();
        }
    }

    /// <summary>Outputs changed: re-read the screens.</summary>
    internal void InvalidateScreens() => _screens?.Invalidate();

    private IReadOnlyList<Screen> ReadScreens()
    {
        var outputs = new List<(PixelRect, double)>();
        if (_desktop is null)
        {
            return WaylandScreens.Build([]);
        }

        foreach (WaylandOutput output in _desktop.Outputs)
        {
            if (output.ModeSize.Width > 0)
            {
                outputs.Add((output.LogicalBounds, output.Scale));
            }
        }

        return WaylandScreens.Build(outputs);
    }
}
