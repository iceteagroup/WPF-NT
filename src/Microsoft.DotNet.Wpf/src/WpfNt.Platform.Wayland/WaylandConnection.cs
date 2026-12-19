// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using WpfNt.Platform.Wayland.Native;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// A connection to the compositor (<c>wl_display</c>) and the globals it offers: one per dispatcher thread, as the
/// X11 backend has one X connection per thread, so each thread reads and dispatches its own events. The thread's
/// loop waits in <c>poll</c> on the display's socket and an eventfd (posted work, timers, frames presented from the
/// render thread) with <c>wl_display_prepare_read</c>/<c>wl_display_read_events</c>, and dispatches what was read.
/// </summary>
internal sealed unsafe class WaylandConnection : IDisposable
{
    private readonly Dictionary<IntPtr, WaylandWindow> _surfaces = new();
    private readonly List<WaylandWindow> _windows = new();
    private readonly List<WaylandOutput> _outputs = new();
    private readonly Dictionary<uint, (string Interface, uint Version)> _globals = new();
    private readonly List<int> _iconSizes = new();
    private readonly List<int> _pendingIconSizes = new();
    private readonly int _wakeFd;
    private bool _applicationActive;
    private bool _failed;

    private WaylandConnection(WaylandPlatform platform, IntPtr display, bool watchesDesktop)
    {
        Platform = platform;
        Display = display;
        Fd = Wl.wl_display_get_fd(display);
        WatchesDesktop = watchesDesktop;
        Thread = Thread.CurrentThread;
        _wakeFd = LibC.eventfd(0, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK);

        // The display is a proxy too: wl_display_get_registry is wl_display.get_registry.
        DisplayObject = WlObject.Borrow(display, "wl_display");
        Registry = DisplayObject.Create(Op.DisplayGetRegistry, "wl_registry", [WlArgument.NewId], OnRegistryEvent, version: 1)!;
        Wl.wl_display_roundtrip(display);
        WlObject.ThrowPending();
        if (Compositor is null || Shm is null || WmBase is null)
        {
            string missing = Compositor is null ? "wl_compositor" : Shm is null ? "wl_shm" : "xdg_wm_base";
            Dispose();
            throw new PlatformNotSupportedException($"WPF NT: the Wayland compositor has no {missing}.");
        }

        if (Seat is not null && DataDeviceManager is not null)
        {
            Selections = new WaylandSelections(this, Seat);
        }

        if (Seat?.Proxy is not null && TabletManager is not null)
        {
            Seat.AttachTablets(TabletManager);
        }

        // Seat capabilities, outputs, the keymap.
        Wl.wl_display_roundtrip(display);
        Wl.wl_display_roundtrip(display);
        WlObject.ThrowPending();
    }

    internal WaylandPlatform Platform { get; }

    internal IntPtr Display { get; private set; }

    internal int Fd { get; }

    internal Thread Thread { get; private set; }

    /// <summary>Gets whether the connection to the compositor failed.</summary>
    internal bool IsFailed => _failed;

    /// <summary>Gets whether this connection watches the desktop (outputs, the clipboard): the first one.</summary>
    internal bool WatchesDesktop { get; }

    internal WlObject DisplayObject { get; }

    internal WlObject Registry { get; }

    internal WlObject? Compositor { get; private set; }

    internal WlObject? Subcompositor { get; private set; }

    internal WlObject? Shm { get; private set; }

    internal WlObject? WmBase { get; private set; }

    internal WlObject? DecorationManager { get; private set; }

    internal WlObject? Viewporter { get; private set; }

    internal WlObject? FractionalScaleManager { get; private set; }

    internal WlObject? CursorShapeManager { get; private set; }

    /// <summary>xdg-activation-v1: how a window asks for the focus (Window.Activate, an owner after its dialog closed).</summary>
    internal WlObject? Activation { get; private set; }

    internal WlObject? TextInputManager { get; private set; }

    internal WlObject? DataDeviceManager { get; private set; }

    internal WlObject? PrimarySelectionManager { get; private set; }

    internal WlObject? XdgOutputManager { get; private set; }

    /// <summary>tablet-v2: pen tablets (tools' proximity, tip, pressure, tilt, buttons) for WPF's stylus input.</summary>
    internal WlObject? TabletManager { get; private set; }

    /// <summary>idle-inhibit-v1: keeps the display awake while a surface is visible (video playback).</summary>
    internal WlObject? IdleInhibitManager { get; private set; }

    /// <summary>xdg-toplevel-icon-v1: a toplevel's icon from pixels (<c>Window.Icon</c>).</summary>
    internal WlObject? ToplevelIconManager { get; private set; }

    /// <summary>Gets the icon sizes the compositor prefers (xdg-toplevel-icon's <c>icon_size</c>), empty when it named none.</summary>
    internal IReadOnlyList<int> IconSizes => _iconSizes;

    /// <summary>alpha-modifier-v1: the opacity of a whole surface (<c>Window.Opacity</c>).</summary>
    internal WlObject? AlphaModifier { get; private set; }

    /// <summary>Gets the seat (the first one the compositor announced), or null.</summary>
    internal WaylandSeat? Seat { get; private set; }

    /// <summary>Gets the selections (clipboard, primary selection, drops) of the seat, or null.</summary>
    internal WaylandSelections? Selections { get; private set; }

    internal IReadOnlyList<WaylandOutput> Outputs => _outputs;

    internal IReadOnlyList<WaylandWindow> Windows => _windows;

    /// <summary>Gets the names and versions of the globals the compositor offers (for tests and traces).</summary>
    internal IReadOnlyDictionary<uint, (string Interface, uint Version)> Globals => _globals;

    /// <summary>Gets whether the compositor offers a global.</summary>
    internal bool HasGlobal(string name)
    {
        foreach ((string Interface, uint Version) global in _globals.Values)
        {
            if (global.Interface == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Connects to the compositor (<c>WAYLAND_DISPLAY</c>) for the calling thread.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">No compositor answers, or it lacks a required global.</exception>
    internal static WaylandConnection Connect(WaylandPlatform platform, bool watchesDesktop)
    {
        IntPtr display = Wl.wl_display_connect(SocketPath());
        if (display == IntPtr.Zero)
        {
            throw new PlatformNotSupportedException("WPF NT: cannot connect to the Wayland compositor '" + Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") + "'.");
        }

        return new WaylandConnection(platform, display, watchesDesktop);
    }

    /// <summary>
    /// The compositor's socket as .NET sees the environment (<c>WAYLAND_DISPLAY</c>, relative to <c>XDG_RUNTIME_DIR</c>
    /// unless absolute), which can differ from the C library's after <c>Environment.SetEnvironmentVariable</c>; null
    /// leaves it to libwayland-client (<c>WAYLAND_SOCKET</c>, else <c>wayland-0</c>).
    /// </summary>
    internal static string? SocketPath()
    {
        string? name = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        if (string.IsNullOrEmpty(name) || name.StartsWith('/') || Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is not { Length: > 0 } runtime)
        {
            return string.IsNullOrEmpty(name) ? null : name;
        }

        return System.IO.Path.Combine(runtime, name);
    }

    /// <summary>A seat without devices (tests on compositors without input, such as Weston's headless backend).</summary>
    internal WaylandSeat UseTestSeat() => Seat ??= new WaylandSeat(this);

    /// <summary>Makes the calling thread the one that dispatches the connection (the first dispatcher thread).</summary>
    internal void Adopt() => Thread = Thread.CurrentThread;

    private void OnRegistryEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 1)
        {
            // global_remove(name)
            uint removed = args[0].U;
            _globals.Remove(removed);
            for (int i = _outputs.Count - 1; i >= 0; i--)
            {
                if (_outputs[i].GlobalName == removed)
                {
                    _outputs[i].Dispose();
                    _outputs.RemoveAt(i);
                    Platform.InvalidateScreens();
                }
            }

            return;
        }

        uint name = args[0].U;
        string? interfaceName = args[1].String;
        uint version = args[2].U;
        if (interfaceName is null)
        {
            return;
        }

        _globals[name] = (interfaceName, version);
        WaylandPlatform.Log($"global {name} {interfaceName} v{version}");
        switch (interfaceName)
        {
            case "wl_compositor":
                Compositor = Bind(name, interfaceName, version, 6);
                break;
            case "wl_subcompositor":
                Subcompositor = Bind(name, interfaceName, version, 1);
                break;
            case "wl_shm":
                Shm = Bind(name, interfaceName, version, 1);
                break;
            case "xdg_wm_base":
                WmBase = Bind(name, interfaceName, version, 6, OnWmBaseEvent);
                break;
            case "zxdg_decoration_manager_v1" when Environment.GetEnvironmentVariable("WPFNT_WAYLAND_SSD") is not "0":
                DecorationManager = Bind(name, interfaceName, version, 1);
                break;
            case "wp_viewporter":
                Viewporter = Bind(name, interfaceName, version, 1);
                break;
            case "wp_fractional_scale_manager_v1" when Environment.GetEnvironmentVariable("WPFNT_WAYLAND_FRACTIONAL") is not "0":
                FractionalScaleManager = Bind(name, interfaceName, version, 1);
                break;
            case "wp_cursor_shape_manager_v1":
                CursorShapeManager = Bind(name, interfaceName, version, 1);
                break;
            case "xdg_activation_v1" when Environment.GetEnvironmentVariable("WPFNT_WAYLAND_ACTIVATION") is not "0":
                Activation = Bind(name, interfaceName, version, 1);
                break;
            case "zwp_text_input_manager_v3":
                TextInputManager = Bind(name, interfaceName, version, 1);
                break;
            case "wl_data_device_manager":
                DataDeviceManager = Bind(name, interfaceName, version, 3);
                break;
            case "zwp_primary_selection_device_manager_v1":
                PrimarySelectionManager = Bind(name, interfaceName, version, 1);
                break;
            case "zwp_tablet_manager_v2" when Environment.GetEnvironmentVariable("WPFNT_WAYLAND_TABLET") is not "0":
                TabletManager = Bind(name, interfaceName, version, 1);
                break;
            case "zwp_idle_inhibit_manager_v1":
                IdleInhibitManager = Bind(name, interfaceName, version, 1);
                break;
            case "xdg_toplevel_icon_manager_v1":
                ToplevelIconManager = Bind(name, interfaceName, version, 1, OnToplevelIconManagerEvent);
                break;
            case "wp_alpha_modifier_v1":
                AlphaModifier = Bind(name, interfaceName, version, 1);
                break;
            case "zxdg_output_manager_v1":
                XdgOutputManager = Bind(name, interfaceName, version, 3);
                foreach (WaylandOutput output in _outputs)
                {
                    output.AttachXdgOutput(XdgOutputManager!);
                }

                break;
            case "wl_output":
                var output1 = new WaylandOutput(this, name);
                output1.Proxy = Bind(name, interfaceName, version, 4, output1.OnEvent);
                if (XdgOutputManager is not null)
                {
                    output1.AttachXdgOutput(XdgOutputManager);
                }

                _outputs.Add(output1);
                break;
            case "wl_seat" when Seat is null:
                Seat = new WaylandSeat(this);
                Seat.Proxy = Bind(name, interfaceName, version, 8, Seat.OnSeatEvent);
                break;
        }
    }

    /// <summary>Binds a global the backend does not use itself, by its interface (tests: a virtual pointer), or null.</summary>
    internal WlObject? BindGlobal(string interfaceName, uint wanted)
    {
        foreach (KeyValuePair<uint, (string Interface, uint Version)> global in _globals)
        {
            if (global.Value.Interface == interfaceName)
            {
                return Bind(global.Key, interfaceName, global.Value.Version, wanted);
            }
        }

        return null;
    }

    private WlObject? Bind(uint name, string interfaceName, uint offered, uint wanted, WlEventHandler? events = null)
    {
        uint version = Math.Min(offered, wanted);
        fixed (byte* text = System.Text.Encoding.UTF8.GetBytes(interfaceName + "\0"))
        {
            return Registry.Create(Op.RegistryBind, interfaceName, [WlArgument.Uint(name), WlArgument.Ptr((IntPtr)text), WlArgument.Uint(version), WlArgument.NewId], events, version);
        }
    }

    private void OnToplevelIconManagerEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 0)
        {
            // icon_size(size): one of the sizes the compositor would like; done ends the list.
            _pendingIconSizes.Add(args[0].I);
        }
        else if (opcode == 1)
        {
            _iconSizes.Clear();
            _iconSizes.AddRange(_pendingIconSizes);
            _pendingIconSizes.Clear();
        }
    }

    private void OnWmBaseEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 0)
        {
            // ping(serial): the compositor checks that the client is responsive.
            WmBase!.Send(Op.WmBasePong, [WlArgument.Uint(args[0].U)]);
        }
    }

    /// <summary>The output a <c>wl_output</c> proxy belongs to, or null.</summary>
    internal WaylandOutput? FindOutput(IntPtr proxy)
    {
        foreach (WaylandOutput output in _outputs)
        {
            if (output.Proxy?.Handle == proxy)
            {
                return output;
            }
        }

        return null;
    }

    internal void Register(WaylandWindow window, IntPtr surface)
    {
        _surfaces[surface] = window;
        if (!_windows.Contains(window))
        {
            _windows.Add(window);
        }
    }

    internal void RegisterSurface(WaylandWindow window, IntPtr surface) => _surfaces[surface] = window;

    internal void UnregisterSurface(IntPtr surface) => _surfaces.Remove(surface);

    internal void Unregister(WaylandWindow window)
    {
        _windows.Remove(window);
        var stale = new List<IntPtr>();
        foreach (KeyValuePair<IntPtr, WaylandWindow> pair in _surfaces)
        {
            if (pair.Value == window)
            {
                stale.Add(pair.Key);
            }
        }

        foreach (IntPtr surface in stale)
        {
            _surfaces.Remove(surface);
        }
    }

    /// <summary>The window a surface (its content, or its decorations) belongs to, or null.</summary>
    internal WaylandWindow? FindWindow(IntPtr surface) => surface != IntPtr.Zero && _surfaces.TryGetValue(surface, out WaylandWindow? window) ? window : null;

    /// <summary>Wakes the thread's loop (any thread).</summary>
    internal void Wake()
    {
        ulong one = 1;
        LibC.write(_wakeFd, &one, 8);
    }

    /// <summary>Sends what was asked to the compositor (on a full socket, the rest when the loop waits).</summary>
    internal void Flush()
    {
        if (Display != IntPtr.Zero && !_failed)
        {
            Wl.wl_display_flush(Display);
        }
    }

    /// <summary>
    /// Gets whether events are queued or waiting on the socket (read without blocking), or a window has a frame it
    /// can commit now.
    /// </summary>
    internal bool HasEvents()
    {
        if (Display == IntPtr.Zero || _failed)
        {
            return false;
        }

        if (Wl.wl_display_prepare_read(Display) != 0)
        {
            return true;
        }

        PollFd fd = new() { Fd = Fd, Events = LibC.POLLIN };
        if (LibC.poll(&fd, 1, 0) > 0 && (fd.Revents & LibC.POLLIN) != 0)
        {
            if (Wl.wl_display_read_events(Display) < 0)
            {
                Fail();
                return false;
            }

            if (Wl.wl_display_prepare_read(Display) != 0)
            {
                return true;
            }
        }

        Wl.wl_display_cancel_read(Display);
        return HasPendingFrames();
    }

    /// <summary>Waits for events from the compositor or a wake-up (at most until a waiting frame is due).</summary>
    internal void Wait(int millisecondsTimeout)
    {
        if (Display == IntPtr.Zero || _failed)
        {
            Thread.Sleep(Math.Clamp(millisecondsTimeout < 0 ? 100 : millisecondsTimeout, 0, 100));
            return;
        }

        if (Wl.wl_display_prepare_read(Display) != 0)
        {
            return;
        }

        // A full socket: wait until it can take the rest as well.
        short events = LibC.POLLIN;
        if (Wl.wl_display_flush(Display) < 0 && System.Runtime.InteropServices.Marshal.GetLastPInvokeError() == LibC.EAGAIN)
        {
            events |= LibC.POLLOUT;
        }

        int due = FrameWaitTimeout();
        if (due >= 0 && (millisecondsTimeout < 0 || due < millisecondsTimeout))
        {
            millisecondsTimeout = due;
        }

        PollFd* fds = stackalloc PollFd[2];
        fds[0] = new PollFd { Fd = Fd, Events = events };
        fds[1] = new PollFd { Fd = _wakeFd, Events = LibC.POLLIN };
        LibC.poll(fds, 2, millisecondsTimeout);
        if ((fds[0].Revents & LibC.POLLIN) != 0)
        {
            if (Wl.wl_display_read_events(Display) < 0)
            {
                Fail();
            }
        }
        else
        {
            Wl.wl_display_cancel_read(Display);
        }

        if ((fds[0].Revents & (LibC.POLLERR | LibC.POLLHUP)) != 0)
        {
            Fail();
        }

        if ((fds[1].Revents & LibC.POLLIN) != 0)
        {
            ulong value;
            LibC.read(_wakeFd, &value, 8);
        }
    }

    /// <summary>Dispatches the queued events, then commits the frames that are due.</summary>
    internal void DispatchEvents()
    {
        if (Display == IntPtr.Zero || _failed)
        {
            return;
        }

        if (Wl.wl_display_dispatch_pending(Display) < 0)
        {
            Fail();
        }

        try
        {
            WlObject.ThrowPending();
        }
        finally
        {
            foreach (WaylandWindow window in _windows.ToArray())
            {
                window.CommitPendingFrame();
            }

            UpdateApplicationActivation();
            UpdateIdleInhibitor();
            Flush();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Idle inhibition (idle-inhibit-v1)
    // ---------------------------------------------------------------------------------------------------------------

    private WlObject? _idleInhibitor;
    private WaylandWindow? _inhibitingWindow;

    /// <summary>Gets the window whose surface has the connection's idle inhibitor, or null (for tests).</summary>
    internal WaylandWindow? InhibitingWindow => _inhibitingWindow;

    // The window that should hold the inhibitor: while the platform keeps the display awake, the first shown
    // toplevel (compositors inhibit while the surface is visible), else none.
    private WaylandWindow? IdleInhibitorTarget()
    {
        if (!Platform.KeepsDisplayAwake || IdleInhibitManager is null)
        {
            return null;
        }

        foreach (WaylandWindow window in _windows)
        {
            if (!window.IsPopup && !window.IsClosed && window.IsConfigured && window.SurfaceObject is not null)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>Gets whether the idle inhibitor is not where it should be (the loop then dispatches).</summary>
    internal bool IdleInhibitorStale => !_failed && IdleInhibitorTarget() != _inhibitingWindow;

    /// <summary>
    /// Puts the idle inhibitor on the window that should hold it, or removes it (the connection's thread): video
    /// playing keeps the display awake while one of the connection's windows is shown. Without idle-inhibit nothing.
    /// </summary>
    internal void UpdateIdleInhibitor()
    {
        WaylandWindow? target = IdleInhibitorTarget();
        if (target == _inhibitingWindow)
        {
            return;
        }

        _idleInhibitor?.Destroy(Op.IdleInhibitorDestroy);
        _idleInhibitor = null;
        _inhibitingWindow = null;
        if (target?.SurfaceObject is { } surface && IdleInhibitManager is { } manager)
        {
            _idleInhibitor = manager.Create(Op.IdleInhibitManagerCreateInhibitor, "zwp_idle_inhibitor_v1", [WlArgument.NewId, WlArgument.Object(surface)]);
            _inhibitingWindow = _idleInhibitor is null ? null : target;
            WaylandPlatform.Log($"idle inhibitor {(_inhibitingWindow is null ? "failed" : $"on 0x{target.Handle:x}")}");
        }

        Flush();
    }

    /// <summary>A window is unmapped or closed: its idle inhibitor goes before its surface does.</summary>
    internal void OnWindowUnmapped(WaylandWindow window)
    {
        if (_inhibitingWindow == window)
        {
            _idleInhibitor?.Destroy(Op.IdleInhibitorDestroy);
            _idleInhibitor = null;
            _inhibitingWindow = null;
        }
    }

    /// <summary>The window that has the focus (activated by the compositor, or with the keyboard), or null.</summary>
    internal WaylandWindow? ActiveWindow
    {
        get
        {
            foreach (WaylandWindow window in _windows)
            {
                if (window.IsActive)
                {
                    return window;
                }
            }

            return null;
        }
    }

    private static string? s_startupToken = TakeStartupTokenVariable();

    // The launcher's activation token (XDG_ACTIVATION_TOKEN): for the first window only, and not passed on to the
    // processes this one starts.
    private static string? TakeStartupTokenVariable()
    {
        string? token = Environment.GetEnvironmentVariable("XDG_ACTIVATION_TOKEN");
        if (!string.IsNullOrEmpty(token))
        {
            Environment.SetEnvironmentVariable("XDG_ACTIVATION_TOKEN", null);
            return token;
        }

        return null;
    }

    /// <summary>The launcher's activation token, once.</summary>
    internal static string? TakeStartupToken() => System.Threading.Interlocked.Exchange(ref s_startupToken, null);

    /// <summary>Reads and dispatches events until the compositor answered everything asked so far.</summary>
    internal void Roundtrip()
    {
        if (Display != IntPtr.Zero && !_failed)
        {
            if (Wl.wl_display_roundtrip(Display) < 0)
            {
                Fail();
            }

            WlObject.ThrowPending();
        }
    }

    // A window has a frame to commit: its last frame callback came, or did not come in time (a hidden surface).
    private bool HasPendingFrames()
    {
        foreach (WaylandWindow window in _windows)
        {
            if (window.CanCommitFrame)
            {
                return true;
            }
        }

        return false;
    }

    // How long until a frame waiting for its callback is committed anyway (-1: none waits).
    private int FrameWaitTimeout()
    {
        int timeout = -1;
        foreach (WaylandWindow window in _windows)
        {
            int due = window.FrameWaitTimeout;
            if (due >= 0 && (timeout < 0 || due < timeout))
            {
                timeout = due;
            }
        }

        return timeout;
    }

    private void Fail()
    {
        if (_failed)
        {
            return;
        }

        _failed = true;
        int error = Display == IntPtr.Zero ? 0 : Wl.wl_display_get_error(Display);
        WaylandPlatform.Log($"the connection to the compositor failed (error {error})");
        Console.Error.WriteLine($"WPF NT (Wayland): the connection to the compositor was lost (error {error}).");
    }

    // Application activation (WM_ACTIVATEAPP): whether any window of the connection is active, decided after an event
    // batch so activation moving between the application's windows does not deactivate it.
    private void UpdateApplicationActivation()
    {
        bool active = false;
        foreach (WaylandWindow window in _windows)
        {
            active |= window.IsActive;
        }

        if (active != _applicationActive)
        {
            _applicationActive = active;
            PlatformServices.RaiseApplicationActivationChanged(active);
        }
    }

    public void Dispose()
    {
        if (Display == IntPtr.Zero)
        {
            return;
        }

        foreach (WaylandWindow window in _windows.ToArray())
        {
            window.Dispose();
        }

        _idleInhibitor?.Destroy(Op.IdleInhibitorDestroy);
        _idleInhibitor = null;
        Selections?.Dispose();
        Seat?.Dispose();
        foreach (WaylandOutput output in _outputs)
        {
            output.Dispose();
        }

        _outputs.Clear();
        Flush();
        Wl.wl_display_disconnect(Display);
        Display = IntPtr.Zero;
        LibC.close(_wakeFd);
    }
}
