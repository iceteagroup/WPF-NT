// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// A Wayland surface hosting WPF content. Top-level windows are xdg-shell toplevels (title, app id, parent, minimum
/// and maximum sizes, maximized, fullscreen and minimized states, interactive moves and resizes from the system's
/// decorations or from WPF's <c>WindowChrome</c> hit test, close), decorated by the compositor where it offers
/// xdg-decoration and by <see cref="WaylandDecorations"/> elsewhere. Popups, menus and tooltips are xdg popups placed
/// relative to their owner with a positioner, menus with a grab. Frames go into <c>wl_shm</c> buffers: the renderer
/// presents into a free buffer from its own thread, and the window's thread attaches it with its damage when the
/// previous frame's callback came (frame pacing). HiDPI: the compositor's preferred fractional scale with a viewport,
/// else the integer preferred buffer scale.
/// </summary>
/// <remarks>
/// Wayland tells clients neither where their windows are nor lets them place them: a toplevel's position is the one
/// WPF asked for (so that popups, placed relative to it, land where WPF computed them), and a popup's is its owner's
/// plus the offset the compositor configured.
/// </remarks>
internal sealed unsafe class WaylandWindow : IPlatformWindow, IPlatformGpuSurface
{
    private const int MaxBuffers = 6;
    private const int FrameCallbackTimeout = 100;

    private static int s_nextHandle = 0x100;

    private readonly WaylandConnection _connection;
    private readonly IPlatformWindowClient _client;
    private readonly bool _isPopup;
    private readonly bool _decorated;
    private readonly bool _resizable;
    private readonly bool _transparent;
    private readonly bool _modal;
    private readonly bool _topmost;
    private readonly (double Width, double Height)? _minSize;
    private readonly (double Width, double Height)? _maxSize;
    private readonly Lock _frameLock = new();
    private readonly List<WaylandBuffer> _buffers = new();
    private readonly FrameDamage _damage = new();
    private readonly List<WaylandWindow> _children = new();
    private readonly HashSet<WaylandOutput> _outputs = new();
    private WaylandWindow? _owner;
    private PlatformWindowRole _role;
    private string _title;

    // The content's size in logical units (surface coordinates) and in device pixels.
    private int _logicalWidth;
    private int _logicalHeight;
    private PixelSize _size;
    private double _scale;
    private int _integerScale = 1;
    private int _fractionalScale120;

    // The position WPF asked for (toplevels) or the one configured (popups), in logical units of the screen.
    private double _logicalX;
    private double _logicalY;

    private WlObject? _surface;
    private WlObject? _viewport;
    private WlObject? _fractional;
    private WlObject? _xdgSurface;
    private WlObject? _toplevel;
    private WlObject? _popup;
    private WlObject? _decoration;
    private WlObject? _frameCallback;
    private WaylandDecorations? _decorations;
    private bool _serverDecorations;
    private bool _configured;
    private bool _visible;
    private bool _closed;
    private bool _enabled = true;
    private bool _activated;
    private bool _keyboardFocus;
    private bool _active;
    private bool _grabbing;
    private bool _maximized;
    private bool _fullscreen;
    private bool _resizing;
    private bool _tiled;
    private bool _minimizedRequested;
    private PlatformWindowState _state;
    private PlatformWindowState? _pendingState;
    private (int Width, int Height)? _pendingConfigureSize;
    private uint _pendingStates;
    private bool _pointerInside;
    private PlatformCursor _cursor = PlatformCursor.Arrow;
    private PlatformCursorImage? _cursorImage;
    private PlatformWindowChrome? _chrome;
    private long _frameRequestedAt = -1;
    private bool _hasAttachedBuffer;

    // The frame the renderer presented and the window's thread has not committed yet (frame lock).
    private WaylandBuffer? _pending;

    // Shows the frames that the GPU holds: there are no buffers then (Present(Bitmap)). It commits the surface on the
    // renderer's thread, so the commits of the window's thread hold this lock from their first request on. Nothing that
    // may wait for a frame runs under it.
    private readonly Lock _commitLock = new();
    private WindowPresenter? _presenter;

    // The window's thread draws changed decorations after a frame of the GPU, which commits without them (frame lock).
    private bool _decorationsDue;
    private int _repositionToken;

    internal WaylandWindow(WaylandConnection connection, PlatformWindowOptions options, IPlatformWindowClient client)
    {
        _connection = connection;
        _client = client;
        _title = options.Title ?? string.Empty;
        _isPopup = options.Kind == PlatformWindowKind.Popup;
        _owner = options.Owner as WaylandWindow;
        _decorated = options.Decorated && !_isPopup;
        _resizable = options.Resizable && !_isPopup;
        _transparent = options.Transparent && connection.Platform.SupportsTransparency;
        _modal = options.Modal && !_isPopup;
        _topmost = options.Topmost;
        _minSize = options.MinSize;
        _maxSize = options.MaxSize;
        _role = options.Role;
        CanMinimize = options.Minimizable;
        Handle = Interlocked.Increment(ref s_nextHandle);

        _surface = connection.Compositor!.Create(Op.CompositorCreateSurface, "wl_surface", [WlArgument.NewId], OnSurfaceEvent)
            ?? throw new InvalidOperationException("WPF NT (Wayland): wl_compositor.create_surface failed.");
        if (connection.Viewporter is { } viewporter)
        {
            _viewport = viewporter.Create(Op.ViewporterGetViewport, "wp_viewport", [WlArgument.NewId, WlArgument.Object(_surface)]);
        }

        if (connection.FractionalScaleManager is { } fractional && _viewport is not null)
        {
            _fractional = fractional.Create(Op.FractionalScaleManagerGetFractionalScale, "wp_fractional_scale_v1", [WlArgument.NewId, WlArgument.Object(_surface)], OnFractionalScaleEvent);
        }

        // Until the compositor tells the surface's scale: the owner's, else the first output's.
        if (_owner is not null)
        {
            _scale = _owner._scale;
            _integerScale = _owner._integerScale;
        }
        else if (connection.Outputs.Count > 0)
        {
            WaylandOutput output = connection.Outputs[0];
            _integerScale = output.IntegerScale;
            _scale = _fractional is not null ? output.Scale : output.IntegerScale;
        }
        else
        {
            _scale = 1;
        }

        _scale = ForcedScale() ?? _scale;

        // Without a viewport the buffer scale is an integer, and buffers must be multiples of it.
        if (_viewport is null)
        {
            _scale = Math.Max(1, Math.Round(_scale));
        }

        _logicalWidth = Math.Max(1, (int)Math.Round(options.Width));
        _logicalHeight = Math.Max(1, (int)Math.Round(options.Height));
        if (options.Position is { } position)
        {
            (_logicalX, _logicalY) = position;
        }

        _size = DeviceSize();
        connection.Register(this, _surface.Handle);
        if (_owner is not null && _isPopup)
        {
            _owner._children.Add(this);
        }
    }

    internal IPlatformWindowClient Client => _client;

    internal WaylandConnection Connection => _connection;

    internal bool IsPopup => _isPopup;

    internal bool IsClosed => _closed;

    internal bool IsActive => _active;

    internal bool IsConfigured => _configured;

    /// <summary>Gets the toplevel window a popup belongs to (the window itself for a toplevel).</summary>
    internal WaylandWindow Root
    {
        get
        {
            WaylandWindow window = this;
            while (window._isPopup && window._owner is { } owner)
            {
                window = owner;
            }

            return window;
        }
    }

    /// <summary>Gets the buffer committed last (what the compositor was given; tests read it back).</summary>
    internal WaylandBuffer? LastCommitted { get; private set; }

    /// <summary>Gets whether the window is a popup that grabbed the pointer and keyboard (a menu).</summary>
    internal bool IsGrabbing => _grabbing;

    /// <summary>Gets whether the surface has its xdg role objects (it is shown, or waiting for its first configure).</summary>
    internal bool HasRole => _xdgSurface is not null;

    /// <summary>Gets the content surface.</summary>
    internal WlObject? SurfaceObject => _surface;

    internal WlObject? XdgSurface => _xdgSurface;

    internal WlObject? Toplevel => _toplevel;

    /// <summary>Gets whether the compositor draws the window's decorations.</summary>
    internal bool HasServerDecorations => _serverDecorations;

    /// <summary>Gets the client-side decorations, or null.</summary>
    internal WaylandDecorations? Decorations => _decorations;

    /// <summary>Gets the content's size in logical units.</summary>
    internal (int Width, int Height) LogicalSize => (_logicalWidth, _logicalHeight);

    /// <summary>Gets the integer buffer scale used without a viewport.</summary>
    internal int BufferScale => _viewport is null ? Math.Max(1, (int)Math.Round(_scale)) : 1;

    /// <summary>Gets the window's state as the compositor configured it.</summary>
    internal PlatformWindowState State => _state;

    internal bool IsMaximized => _maximized || _fullscreen;

    internal bool IsFullscreen => _fullscreen;

    internal bool IsResizable => _resizable;

    internal bool CanMinimize { get; }

    internal bool IsDrawnActive => _activated || _keyboardFocus;

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (_toplevel is not null)
            {
                SendTitle();
                _decorations?.Invalidate();
                _connection.Flush();
            }
        }
    }

    public PixelSize ClientSize => _size;

    public double Scale => _scale;

    public PixelPoint ScreenPosition => new((int)Math.Round(_logicalX * _scale), (int)Math.Round(_logicalY * _scale));

    public IPlatformSurface Surface => this;

    public IntPtr Handle { get; }

    /// <summary>Gets whether the window has a frame it may commit now.</summary>
    internal bool CanCommitFrame
    {
        get
        {
            lock (_frameLock)
            {
                return (_pending is not null && _configured && !_closed && FrameCallbackDone()) || _decorationsDue;
            }
        }
    }

    /// <summary>Gets the milliseconds until a frame waiting for its callback is committed anyway, or -1.</summary>
    internal int FrameWaitTimeout
    {
        get
        {
            lock (_frameLock)
            {
                if (_pending is null || !_configured || _frameRequestedAt < 0)
                {
                    return -1;
                }

                return (int)Math.Clamp(_frameRequestedAt + FrameCallbackTimeout - Environment.TickCount64, 0, FrameCallbackTimeout);
            }
        }
    }

    private bool FrameCallbackDone() => _frameRequestedAt < 0 || Environment.TickCount64 - _frameRequestedAt >= FrameCallbackTimeout;

    // The device pixels of the logical size.
    private PixelSize DeviceSize() => new(Math.Max(1, (int)Math.Round(_logicalWidth * _scale)), Math.Max(1, (int)Math.Round(_logicalHeight * _scale)));

    // ---------------------------------------------------------------------------------------------------------------
    // Showing and hiding
    // ---------------------------------------------------------------------------------------------------------------

    public void Show(bool activate = true)
    {
        if (_closed)
        {
            return;
        }

        if (_visible)
        {
            // Window.Activate on a shown window: Wayland clients cannot take the focus, they ask for it (xdg-activation).
            if (activate && !_isPopup && !_active)
            {
                RequestActivation(_connection.ActiveWindow);
            }

            return;
        }

        if (_isPopup)
        {
            if (!ShowPopup())
            {
                return;
            }
        }
        else
        {
            ShowToplevel();
        }

        _visible = true;

        // The initial commit without a buffer: the compositor answers with the first configure.
        Commit();
        _connection.Flush();
    }

    private void ShowToplevel()
    {
        WlObject wmBase = _connection.WmBase!;
        _xdgSurface = wmBase.Create(Op.WmBaseGetXdgSurface, "xdg_surface", [WlArgument.NewId, WlArgument.Object(_surface)], OnXdgSurfaceEvent);
        _toplevel = _xdgSurface!.Create(Op.XdgSurfaceGetToplevel, "xdg_toplevel", [WlArgument.NewId], OnToplevelEvent);
        SendTitle();
        string appId = AppId();
        fixed (byte* id = System.Text.Encoding.UTF8.GetBytes(appId + "\0"))
        {
            _toplevel!.Send(Op.ToplevelSetAppId, [WlArgument.Ptr((IntPtr)id)]);
        }

        if (_owner?.Root._toplevel is { } parent)
        {
            _toplevel.Send(Op.ToplevelSetParent, [WlArgument.Object(parent)]);
        }

        // The first window of an application a launcher started with an activation token gets the focus with it.
        if (_connection.Activation is { } activation && WaylandConnection.TakeStartupToken() is { } startup)
        {
            SendActivate(activation, startup);
        }

        _serverDecorations = false;
        if (_connection.DecorationManager is { } manager)
        {
            _decoration = manager.Create(Op.DecorationManagerGetToplevelDecoration, "zxdg_toplevel_decoration_v1", [WlArgument.NewId, WlArgument.Object(_toplevel)], OnDecorationEvent);

            // Server side (2) for decorated windows; client side (1) for WindowStyle.None and custom chrome, which draw
            // their own (or none).
            _decoration?.Send(Op.ToplevelDecorationSetMode, [WlArgument.Uint(_decorated && _chrome is null ? 2u : 1u)]);
        }

        SendSizeLimits();
        SendIcon();
        if (_pendingState is { } state)
        {
            _pendingState = null;
            ApplyState(state);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Activation (xdg-activation-v1)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// An active window that goes away gives the focus back to its owner (a dialog closing, an owned tool window
    /// hidden), as Windows does: compositors that do not do it themselves (Weston) leave no window focused otherwise.
    /// The token is asked for while this window still has the focus, so the compositor accepts it.
    /// </summary>
    private void ActivateOwnerOnClose()
    {
        if (_active && !_isPopup && _owner?.Root is { _visible: true, _closed: false } owner && owner != this)
        {
            owner.RequestActivation(this);
        }
    }

    /// <summary>
    /// Asks the compositor to activate this window: a token for the window that has the focus now (<paramref name="from"/>)
    /// and the last input event, then <c>activate</c> with it when it comes. Compositors decide: they may focus the
    /// window, or only mark it as wanting attention. Without xdg-activation nothing happens.
    /// </summary>
    internal void RequestActivation(WaylandWindow? from)
    {
        if (_closed || _toplevel is null || _connection.Activation is not { } activation)
        {
            return;
        }

        WlObject? token = null;
        token = activation.Create(Op.ActivationGetActivationToken, "xdg_activation_token_v1", [WlArgument.NewId], (opcode, args) =>
        {
            if (opcode == 0)
            {
                string? text = args[0].String;
                token?.Destroy(Op.ActivationTokenDestroy);
                token = null;
                if (text is not null && !_closed && _surface is not null)
                {
                    SendActivate(activation, text);
                }
            }
        });
        if (token is null)
        {
            return;
        }

        if (_connection.Seat is { Proxy: { } seat } input && input.LastSerial != 0)
        {
            token.Send(Op.ActivationTokenSetSerial, [WlArgument.Uint(input.LastSerial), WlArgument.Object(seat)]);
        }

        if (from is { _closed: false, _surface: { } focused })
        {
            token.Send(Op.ActivationTokenSetSurface, [WlArgument.Object(focused)]);
        }

        fixed (byte* id = System.Text.Encoding.UTF8.GetBytes(AppId() + "\0"))
        {
            token.Send(Op.ActivationTokenSetAppId, [WlArgument.Ptr((IntPtr)id)]);
        }

        token.Send(Op.ActivationTokenCommit);
        _connection.Flush();
    }

    private void SendActivate(WlObject activation, string token)
    {
        fixed (byte* text = System.Text.Encoding.UTF8.GetBytes(token + "\0"))
        {
            activation.Send(Op.ActivationActivate, [WlArgument.Ptr((IntPtr)text), WlArgument.Object(_surface)]);
        }

        _connection.Flush();
    }

    private static string AppId()
    {
        string name = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "wpfnt");
        return name.Length == 0 ? "wpfnt" : name;
    }

    private void SendTitle()
    {
        if (_toplevel is null)
        {
            return;
        }

        // Titles longer than a Wayland message can hold would end the connection: compositors show a few hundred.
        string title = _title.Length > 1024 ? _title[..1024] : _title;
        fixed (byte* text = System.Text.Encoding.UTF8.GetBytes(title + "\0"))
        {
            _toplevel.Send(Op.ToplevelSetTitle, [WlArgument.Ptr((IntPtr)text)]);
        }
    }

    // The compositor's size limits are for the window geometry, decorations included.
    private void SendSizeLimits()
    {
        if (_toplevel is null)
        {
            return;
        }

        int extraHeight = _decorations?.TitleHeight ?? 0;
        (int minW, int minH) = (0, 0);
        (int maxW, int maxH) = (0, 0);
        if (!_resizable)
        {
            (minW, minH) = (maxW, maxH) = (_logicalWidth, _logicalHeight + extraHeight);
        }
        else
        {
            if (_minSize is { } min)
            {
                (minW, minH) = ((int)Math.Ceiling(min.Width), (int)Math.Ceiling(min.Height) + extraHeight);
            }

            if (_maxSize is { } max && !double.IsInfinity(max.Width) && !double.IsInfinity(max.Height) && max.Width < 32767 && max.Height < 32767)
            {
                (maxW, maxH) = ((int)Math.Floor(max.Width), (int)Math.Floor(max.Height) + extraHeight);
            }
        }

        _toplevel.Send(Op.ToplevelSetMinSize, [WlArgument.Int(minW), WlArgument.Int(minH)]);
        _toplevel.Send(Op.ToplevelSetMaxSize, [WlArgument.Int(maxW), WlArgument.Int(maxH)]);
    }

    private bool ShowPopup()
    {
        WaylandWindow? parent = _owner;
        if (parent?._xdgSurface is null || parent._closed)
        {
            WaylandPlatform.Log($"popup 0x{Handle:x} has no shown owner: not shown");
            return false;
        }

        _xdgSurface = _connection.WmBase!.Create(Op.WmBaseGetXdgSurface, "xdg_surface", [WlArgument.NewId, WlArgument.Object(_surface)], OnXdgSurfaceEvent);
        using (PositionerScope positioner = CreatePositioner(parent))
        {
            _popup = _xdgSurface!.Create(Op.XdgSurfaceGetPopup, "xdg_popup", [WlArgument.NewId, WlArgument.Object(parent._xdgSurface), WlArgument.Object(positioner.Inner)], OnPopupEvent);
        }

        _xdgSurface.Send(Op.XdgSurfaceSetWindowGeometry, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(_logicalWidth), WlArgument.Int(_logicalHeight)]);

        // Menus grab the pointer and keyboard (a click elsewhere dismisses them): the parent must be a toplevel or a
        // grabbing popup, and the grab needs the serial of the press that opened the menu.
        _grabbing = false;
        bool menu = _role is PlatformWindowRole.Menu or PlatformWindowRole.DropDownMenu or PlatformWindowRole.ComboBox;
        if (menu && (!parent._isPopup || parent._grabbing) && _connection.Seat is { Proxy: { } seat, LastPressSerial: > 0 } wlSeat && Environment.GetEnvironmentVariable("WPFNT_WAYLAND_GRAB") is not "0")
        {
            _popup?.Send(Op.PopupGrab, [WlArgument.Object(seat), WlArgument.Uint(wlSeat.LastPressSerial)]);
            _grabbing = true;
        }

        return _popup is not null;
    }

    // A positioner placing the popup at its position relative to the parent's window geometry.
    private PositionerScope CreatePositioner(WaylandWindow parent)
    {
        WlObject positioner = _connection.WmBase!.Create(Op.WmBaseCreatePositioner, "xdg_positioner", [WlArgument.NewId])!;
        (int x, int y) = PopupOffset(parent);
        positioner.Send(Op.PositionerSetSize, [WlArgument.Int(Math.Max(1, _logicalWidth)), WlArgument.Int(Math.Max(1, _logicalHeight))]);
        positioner.Send(Op.PositionerSetAnchorRect, [WlArgument.Int(x), WlArgument.Int(y), WlArgument.Int(1), WlArgument.Int(1)]);
        positioner.Send(Op.PositionerSetAnchor, [WlArgument.Uint(5)]); // top_left
        positioner.Send(Op.PositionerSetGravity, [WlArgument.Uint(8)]); // bottom_right
        positioner.Send(Op.PositionerSetConstraintAdjustment, [WlArgument.Uint(1 | 2)]); // slide_x | slide_y
        return new PositionerScope(positioner);
    }

    /// <summary>
    /// The popup's offset from its parent's window geometry, in logical units: its screen position minus the parent's,
    /// below the parent's client-side title bar.
    /// </summary>
    internal (int X, int Y) PopupOffset(WaylandWindow parent)
    {
        int geometryTop = parent._decorations?.TitleHeight ?? 0;
        return ((int)Math.Round(_logicalX - parent._logicalX), (int)Math.Round(_logicalY - parent._logicalY) + geometryTop);
    }

    public void Hide()
    {
        if (_closed || !_visible)
        {
            return;
        }

        _visible = false;
        ActivateOwnerOnClose();
        Unmap();
        _client.OnVisibilityChanged(false);
        _connection.Flush();
    }

    // Takes the surface's role objects away: it is unmapped, and shown again with new ones.
    private void Unmap()
    {
        // Popups on top first: a popup must be destroyed before the one it is placed on.
        foreach (WaylandWindow child in _children.ToArray())
        {
            if (child._visible)
            {
                child.Hide();
            }
        }

        if (_connection.Seat is { } seat && seat.Captured == this)
        {
            seat.Captured = null;
        }

        _connection.OnWindowUnmapped(this);
        _decorations?.Dispose();
        _decorations = null;
        _decoration?.Destroy(Op.ToplevelDecorationDestroy);
        _decoration = null;
        _toplevel?.Destroy(Op.ToplevelDestroy);
        _toplevel = null;
        _popup?.Destroy(Op.PopupDestroy);
        _popup = null;
        _xdgSurface?.Destroy(Op.XdgSurfaceDestroy);
        _xdgSurface = null;
        _frameCallback?.Destroy(null);
        _frameCallback = null;
        _configured = false;
        _grabbing = false;
        lock (_frameLock)
        {
            _frameRequestedAt = -1;
            _hasAttachedBuffer = false;
        }

        lock (_commitLock)
        {
            StopGpu();
            if (_surface is not null)
            {
                _surface.Send(Op.SurfaceAttach, [WlArgument.Ptr(IntPtr.Zero), WlArgument.Int(0), WlArgument.Int(0)]);
                _surface.Send(Op.SurfaceCommit);
            }
        }

        if (_activated || _keyboardFocus)
        {
            _activated = _keyboardFocus = false;
            UpdateActive();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Size, position, state
    // ---------------------------------------------------------------------------------------------------------------

    public void Resize(double width, double height)
    {
        if (_closed)
        {
            return;
        }

        int w = Math.Max(1, (int)Math.Round(width)), h = Math.Max(1, (int)Math.Round(height));
        if (w == _logicalWidth && h == _logicalHeight)
        {
            return;
        }

        // A maximized or fullscreen window has the compositor's size.
        if (_toplevel is not null && (_maximized || _fullscreen))
        {
            return;
        }

        _logicalWidth = w;
        _logicalHeight = h;
        ApplySize();
        if (!_resizable)
        {
            SendSizeLimits();
        }

        if (_popup is not null)
        {
            Reposition();
        }

        _connection.Flush();
    }

    public void Move(double x, double y)
    {
        if (_closed || (x == _logicalX && y == _logicalY))
        {
            return;
        }

        _logicalX = x;
        _logicalY = y;
        if (_popup is not null)
        {
            Reposition();
            _connection.Flush();
        }

        // As Win32 (WM_MOVE during SetWindowPos), the position asked for is reported at once.
        _client.OnMoved(ScreenPosition);
    }

    // A shown popup moved or changed size: xdg_popup.reposition (version 3), else it is shown again.
    private void Reposition()
    {
        if (_popup is null || _owner is null)
        {
            return;
        }

        _xdgSurface?.Send(Op.XdgSurfaceSetWindowGeometry, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(_logicalWidth), WlArgument.Int(_logicalHeight)]);
        if (_popup.Version >= 3)
        {
            using PositionerScope positioner = CreatePositioner(_owner);
            _popup.Send(Op.PopupReposition, [WlArgument.Object(positioner.Inner), WlArgument.Uint((uint)++_repositionToken)]);
        }
        else
        {
            Unmap();
            _visible = false;
            if (ShowPopup())
            {
                _visible = true;
                Commit();
            }
        }
    }

    // The logical size changed: the device size follows and WPF is told.
    private void ApplySize()
    {
        PixelSize size = DeviceSize();
        _decorations?.Invalidate();
        if (size != _size)
        {
            _size = size;
            _client.OnResized(_size, _scale);
        }

        UpdateGeometry();
    }

    private void UpdateGeometry()
    {
        if (_xdgSurface is null)
        {
            return;
        }

        int top = _decorations?.TitleHeight ?? 0;
        _xdgSurface.Send(Op.XdgSurfaceSetWindowGeometry, [WlArgument.Int(0), WlArgument.Int(-top), WlArgument.Int(_logicalWidth), WlArgument.Int(_logicalHeight + top)]);
    }

    public bool SetState(PlatformWindowState state)
    {
        if (_isPopup || _closed)
        {
            return false;
        }

        if (_toplevel is null)
        {
            _pendingState = state;
            return true;
        }

        ApplyState(state);
        _connection.Flush();
        return true;
    }

    private void ApplyState(PlatformWindowState state)
    {
        if (_toplevel is null)
        {
            return;
        }

        switch (state)
        {
            case PlatformWindowState.Maximized:
                _minimizedRequested = false;
                _toplevel.Send(_decorated ? Op.ToplevelSetMaximized : Op.ToplevelSetFullscreen, _decorated ? default : [WlArgument.Ptr(IntPtr.Zero)]);
                break;
            case PlatformWindowState.Minimized:
                // The compositor does not tell when a minimized window comes back: the next activation does.
                _minimizedRequested = true;
                _toplevel.Send(Op.ToplevelSetMinimized);
                if (_state != PlatformWindowState.Minimized)
                {
                    _state = PlatformWindowState.Minimized;
                    _client.OnStateChanged(_state);
                }

                break;
            default:
                _minimizedRequested = false;
                if (_fullscreen)
                {
                    _toplevel.Send(Op.ToplevelUnsetFullscreen);
                }

                if (_maximized || !_decorated)
                {
                    _toplevel.Send(Op.ToplevelUnsetMaximized);
                }

                break;
        }
    }

    /// <summary>
    /// <c>Window.DragMove</c>: the compositor moves the window with the pointer (<c>xdg_toplevel.move</c> with the
    /// serial of the press), as for a press on its title bar.
    /// </summary>
    public bool BeginMove()
    {
        if (_isPopup || _closed || _toplevel is null || _connection.Seat is not { Proxy: { } seat } wlSeat || !wlSeat.IsButtonDown(PointerButton.Left))
        {
            return false;
        }

        _toplevel.Send(Op.ToplevelMove, [WlArgument.Object(seat), WlArgument.Uint(wlSeat.LastPressSerial)]);
        _connection.Flush();
        return true;
    }

    /// <summary>The compositor moves the window (a press on the title bar or the caption of custom chrome).</summary>
    internal void StartMove(uint serial)
    {
        if (_toplevel is not null && _connection.Seat?.Proxy is { } seat)
        {
            _toplevel.Send(Op.ToplevelMove, [WlArgument.Object(seat), WlArgument.Uint(serial)]);
            _connection.Flush();
        }
    }

    /// <summary>The compositor resizes the window by an edge (<c>xdg_toplevel.resize_edge</c>).</summary>
    internal void StartResize(uint serial, uint edge)
    {
        if (_toplevel is not null && _resizable && _connection.Seat?.Proxy is { } seat)
        {
            _toplevel.Send(Op.ToplevelResize, [WlArgument.Object(seat), WlArgument.Uint(serial), WlArgument.Uint(edge)]);
            _connection.Flush();
        }
    }

    /// <summary>The compositor's window menu at a point of the window geometry (a right click on the title bar).</summary>
    internal void ShowWindowMenu(uint serial, int x, int y)
    {
        if (_toplevel is not null && _connection.Seat?.Proxy is { } seat)
        {
            _toplevel.Send(Op.ToplevelShowWindowMenu, [WlArgument.Object(seat), WlArgument.Uint(serial), WlArgument.Int(x), WlArgument.Int(y)]);
            _connection.Flush();
        }
    }

    /// <summary>Maximizes or restores the window (a double click on the title bar, its maximize button).</summary>
    internal void ToggleMaximized() => SetState(_maximized || _fullscreen ? PlatformWindowState.Normal : PlatformWindowState.Maximized);

    /// <summary>Minimizes the window (its minimize button).</summary>
    internal void Minimize() => SetState(PlatformWindowState.Minimized);

    /// <summary>The user asked to close the window (the compositor, or the close button of the decorations).</summary>
    internal void RequestClose()
    {
        if (!_closed && _enabled && _client.OnCloseRequested())
        {
            Dispose();
        }
    }

    /// <summary>The xdg resize edge of a hit test (pure logic), or null for none.</summary>
    internal static uint? ResizeEdge(PlatformHitTest hit) => hit switch
    {
        PlatformHitTest.Top => 1,
        PlatformHitTest.Bottom => 2,
        PlatformHitTest.Left => 4,
        PlatformHitTest.TopLeft => 5,
        PlatformHitTest.BottomLeft => 6,
        PlatformHitTest.Right => 8,
        PlatformHitTest.TopRight => 9,
        PlatformHitTest.BottomRight => 10,
        _ => null,
    };

    /// <summary>
    /// A left press on custom chrome (<c>WindowChrome</c>): its caption moves the window, its resize border resizes it,
    /// a double click on the caption maximizes or restores it. Returns whether the press was the chrome's.
    /// </summary>
    internal bool ChromePress(int clicks, double x, double y, uint serial)
    {
        if (_chrome is null || _toplevel is null || !_enabled)
        {
            return false;
        }

        PlatformHitTest hit = _client.HitTest(x, y);
        if (hit == PlatformHitTest.Caption)
        {
            if (clicks == 2)
            {
                ToggleMaximized();
            }
            else
            {
                StartMove(serial);
            }

            return true;
        }

        if (ResizeEdge(hit) is { } edge)
        {
            StartResize(serial, edge);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Custom chrome (<c>WindowChrome</c>): the client area covers the whole window, the compositor draws no decorations
    /// (nor does the backend), and presses on the caption and resize border WPF reports start the compositor's move or
    /// resize.
    /// </summary>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        if (_isPopup || _closed)
        {
            return false;
        }

        _chrome = chrome;
        _decoration?.Send(Op.ToplevelDecorationSetMode, [WlArgument.Uint(_decorated && chrome is null ? 2u : 1u)]);
        UpdateDecorations();
        _connection.Flush();
        return true;
    }

    public bool SetOwner(IPlatformWindow? owner)
    {
        if (_isPopup || _closed || ReferenceEquals(owner, this) || (owner is not null && owner is not WaylandWindow))
        {
            return false;
        }

        _owner = owner as WaylandWindow;
        _toplevel?.Send(Op.ToplevelSetParent, [WlArgument.Object(_owner?.Root._toplevel)]);
        _connection.Flush();
        return true;
    }

    public PlatformFrameExtents? FrameExtents =>
        _decorations is { } decorations ? new PlatformFrameExtents(0, (int)Math.Round(decorations.TitleHeight * _scale), 0, 0) : null;

    // ---------------------------------------------------------------------------------------------------------------
    // Input
    // ---------------------------------------------------------------------------------------------------------------

    public void SetCapture(bool capture)
    {
        if (_connection.Seat is not { } seat)
        {
            return;
        }

        if (capture && !_closed)
        {
            seat.Captured = this;
        }
        else if (seat.Captured == this)
        {
            seat.Captured = null;
        }
    }

    public void SetCursor(PlatformCursor cursor)
    {
        if (_closed || (cursor == _cursor && _cursorImage is null))
        {
            return;
        }

        _cursor = cursor;
        _cursorImage = null;
        _connection.Seat?.OnCursorChanged(this);
        _connection.Flush();
    }

    /// <summary>A cursor file (<c>new Cursor(stream)</c>, <c>.cur</c> or <c>.ani</c>): drawn by the seat's cursors.</summary>
    public void SetCursor(PlatformCursorImage cursor)
    {
        if (_closed || ReferenceEquals(cursor, _cursorImage))
        {
            return;
        }

        _cursorImage = cursor;
        _connection.Seat?.OnCursorChanged(this);
        _connection.Flush();
    }

    /// <summary>The cursor to show over a surface of the window (its content, or its decorations).</summary>
    internal PlatformCursor CursorFor(IntPtr surface) =>
        _decorations is { } decorations && decorations.IsSurface(surface) ? decorations.Cursor : _cursor;

    /// <summary>The cursor file to show over a surface of the window (its content only), or null for a shape.</summary>
    internal PlatformCursorImage? CursorImageFor(IntPtr surface) =>
        _decorations is { } decorations && decorations.IsSurface(surface) ? null : _cursorImage;

    public void SetTextInputArea(PixelRect area, int cursorOffset) =>
        _connection.Seat?.TextInput?.SetArea(this, new PixelRect(area.X + cursorOffset, area.Y, Math.Max(1, area.Width - cursorOffset), area.Height));

    public void EndComposition() => _connection.Seat?.TextInput?.Reset(this);

    public void SetEnabled(bool enabled) => _enabled = enabled;

    public void SetRole(PlatformWindowRole role) => _role = role;

    internal bool IsDecorationSurface(IntPtr surface) => _decorations?.IsSurface(surface) ?? false;

    /// <summary>A position on a surface of the window (logical units) in device pixels of the client area.</summary>
    internal (double X, double Y) ToDevice(IntPtr surface, double x, double y)
    {
        if (_decorations is { } decorations && decorations.IsSurface(surface))
        {
            (x, y) = decorations.ToContent(x, y);
        }

        return (x * _scale, y * _scale);
    }

    internal void OnPointerLeaveSurface(IntPtr surface, bool captured)
    {
        if (_decorations is { } decorations && decorations.IsSurface(surface))
        {
            decorations.OnLeave();
            return;
        }

        if (_pointerInside && !captured && !_closed)
        {
            _pointerInside = false;
            _client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, _connection.Seat?.Modifiers ?? KeyModifiers.None, Environment.TickCount));
        }
    }

    internal void OnDecorationPointer(PointerEventKind kind, double x, double y, PointerButton button, uint serial, uint time)
    {
        if (_enabled)
        {
            _decorations?.OnPointer(kind, x, y, button, serial, time);
        }
    }

    /// <summary>Delivers a pointer event (device pixels of the client area) to WPF, after an enter when it was outside.</summary>
    internal void DeliverPointer(PointerEventKind kind, double x, double y, PointerButton button, int clicks, double dx, double dy, KeyModifiers modifiers)
    {
        if (_closed || !_enabled)
        {
            return;
        }

        int time = Environment.TickCount;
        if (!_pointerInside)
        {
            _pointerInside = true;
            _client.OnPointer(new PointerEvent(PointerEventKind.Enter, x, y, PointerButton.None, 0, 0, 0, modifiers, time));
        }

        _client.OnPointer(new PointerEvent(kind, x, y, button, clicks, dx, dy, modifiers, time));
    }

    internal void DeliverKey(in KeyEvent e)
    {
        if (!_closed && _enabled)
        {
            _client.OnKey(e);
        }
    }

    internal void DeliverText(string text)
    {
        if (!_closed && _enabled)
        {
            _client.OnTextInput(text);
        }
    }

    internal void DeliverPen(in PenEvent e)
    {
        if (!_closed && _enabled)
        {
            _client.OnPen(e);
        }
    }

    internal void DeliverTouch(in TouchEvent e)
    {
        if (!_closed && _enabled)
        {
            _client.OnTouch(e);
        }
    }

    /// <summary>The keyboard focus came into the window (or one of its popups) or left it.</summary>
    internal void OnKeyboardFocus(bool focused)
    {
        _keyboardFocus = focused;
        UpdateActive();
    }

    private void UpdateActive()
    {
        bool active = !_closed && !_isPopup && (_activated || _keyboardFocus);
        if (active != _active)
        {
            _active = active;
            _decorations?.Invalidate();
            _client.OnActivated(active);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Protocol events
    // ---------------------------------------------------------------------------------------------------------------

    private void OnSurfaceEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // enter(output)
                if (_connection.FindOutput(args[0].P) is { } entered)
                {
                    _outputs.Add(entered);
                    UpdateIntegerScale(preferred: 0);
                }

                break;
            case 1: // leave(output)
                if (_connection.FindOutput(args[0].P) is { } left)
                {
                    _outputs.Remove(left);
                    UpdateIntegerScale(preferred: 0);
                }

                break;
            case 2: // preferred_buffer_scale(factor), wl_surface version 6
                UpdateIntegerScale(preferred: args[0].I);
                break;
        }
    }

    private int _preferredBufferScale;

    private void UpdateIntegerScale(int preferred)
    {
        if (preferred > 0)
        {
            _preferredBufferScale = preferred;
        }

        int scale = _preferredBufferScale;
        if (scale <= 0)
        {
            foreach (WaylandOutput output in _outputs)
            {
                scale = Math.Max(scale, output.IntegerScale);
            }
        }

        _integerScale = Math.Max(1, scale);
        if (_fractionalScale120 == 0)
        {
            SetScale(_integerScale);
        }
    }

    private void OnFractionalScaleEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 0 && args[0].U > 0)
        {
            // preferred_scale(scale * 120)
            _fractionalScale120 = (int)args[0].U;
            SetScale(_fractionalScale120 / 120.0);
        }
    }

    // WPFNT_WAYLAND_SCALE: a scale instead of the compositor's.
    private static double? ForcedScale() =>
        Environment.GetEnvironmentVariable("WPFNT_WAYLAND_SCALE") is { } forced && double.TryParse(forced, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) && s > 0 ? s : null;

    private void SetScale(double scale)
    {
        scale = ForcedScale() ?? scale;
        if (_viewport is null)
        {
            scale = Math.Max(1, Math.Round(scale));
        }

        if (scale <= 0 || scale == _scale)
        {
            return;
        }

        WaylandPlatform.Log($"0x{Handle:x} scale {scale}");
        _scale = scale;
        _size = DeviceSize();
        _decorations?.Invalidate();
        _client.OnResized(_size, _scale);
        _connection.Seat?.OnCursorChanged(this);
    }

    private void OnXdgSurfaceEvent(uint opcode, WlArgument* args)
    {
        if (opcode != 0 || _closed)
        {
            return;
        }

        // configure(serial): the toplevel's or popup's configure events before it are applied now.
        _xdgSurface!.Send(Op.XdgSurfaceAckConfigure, [WlArgument.Uint(args[0].U)]);
        bool first = !_configured;
        if (_toplevel is not null)
        {
            ApplyToplevelConfigure(first);
        }

        _configured = true;
        if (first)
        {
            WaylandPlatform.Log($"0x{Handle:x} configured {_logicalWidth}x{_logicalHeight} scale {_scale} decorations {(_serverDecorations ? "server" : _decorations is null ? "none" : "client")}");
            _client.OnVisibilityChanged(true);
            _client.OnExposed();
        }

        // The acknowledged state applies with the next commit: the pending frame, else the current buffer again.
        bool hasFrame;
        lock (_frameLock)
        {
            hasFrame = _pending is not null;
        }

        if (!hasFrame && _hasAttachedBuffer)
        {
            _decorations?.Commit();
            Commit();
        }
    }

    private void Commit()
    {
        lock (_commitLock)
        {
            _surface!.Send(Op.SurfaceCommit);
        }
    }

    private void ApplyToplevelConfigure(bool first)
    {
        bool maximized = (_pendingStates & (1 << 1)) != 0;
        bool fullscreen = (_pendingStates & (1 << 2)) != 0;
        _resizing = (_pendingStates & (1 << 3)) != 0;
        bool activated = (_pendingStates & (1 << 4)) != 0;
        _tiled = (_pendingStates & ((1 << 5) | (1 << 6) | (1 << 7) | (1 << 8))) != 0;
        bool stateChanged = maximized != _maximized || fullscreen != _fullscreen;
        _maximized = maximized;
        _fullscreen = fullscreen;
        if (first || stateChanged)
        {
            UpdateDecorations();
        }

        if (_pendingConfigureSize is { } size && size.Width > 0 && size.Height > 0)
        {
            int top = _decorations?.TitleHeight ?? 0;
            (int width, int height) = (size.Width, Math.Max(1, size.Height - top));
            if (!_maximized && !_fullscreen && !_tiled)
            {
                (width, height) = Constrain(width, height);
            }

            if (width != _logicalWidth || height != _logicalHeight)
            {
                _logicalWidth = width;
                _logicalHeight = height;
            }
        }

        _pendingConfigureSize = null;
        ApplySize();
        _decorations?.Update();

        PlatformWindowState state = _maximized || _fullscreen ? PlatformWindowState.Maximized
            : _minimizedRequested && !activated ? PlatformWindowState.Minimized
            : PlatformWindowState.Normal;
        if (activated)
        {
            _minimizedRequested = false;
        }

        if (state != _state)
        {
            _state = state;
            _client.OnStateChanged(state);
        }

        if (activated != _activated)
        {
            _activated = activated;
            UpdateActive();
        }
    }

    private (int Width, int Height) Constrain(int width, int height)
    {
        if (!_resizable)
        {
            return (_logicalWidth, _logicalHeight);
        }

        if (_minSize is { } min)
        {
            width = Math.Max(width, (int)Math.Ceiling(min.Width));
            height = Math.Max(height, (int)Math.Ceiling(min.Height));
        }

        if (_maxSize is { } max)
        {
            width = (int)Math.Min(width, Math.Max(1, max.Width));
            height = (int)Math.Min(height, Math.Max(1, max.Height));
        }

        return (Math.Max(1, width), Math.Max(1, height));
    }

    // Client-side decorations for decorated windows without the compositor's (and without custom chrome or full screen).
    private void UpdateDecorations()
    {
        bool wanted = _toplevel is not null && _decorated && !_serverDecorations && _chrome is null && !_fullscreen
            && _connection.Subcompositor is not null && Environment.GetEnvironmentVariable("WPFNT_WAYLAND_CSD") is not "0";
        if (wanted && _decorations is null)
        {
            _decorations = new WaylandDecorations(this);
            SendSizeLimits();
        }
        else if (!wanted && _decorations is not null)
        {
            _decorations.Dispose();
            _decorations = null;
            SendSizeLimits();
        }

        UpdateGeometry();
    }

    private void OnToplevelEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // configure(width, height, states)
            {
                _pendingConfigureSize = (args[0].I, args[1].I);
                _pendingStates = 0;
                var states = (WlArray*)args[2].P;
                if (states is not null)
                {
                    var values = (uint*)states->Data;
                    for (nuint i = 0; i < states->Size / 4; i++)
                    {
                        if (values[i] < 32)
                        {
                            _pendingStates |= 1u << (int)values[i];
                        }
                    }
                }

                break;
            }

            case 1: // close
                RequestClose();
                break;
        }
    }

    private void OnDecorationEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 0)
        {
            // configure(mode): 1 client side, 2 server side.
            _serverDecorations = args[0].U == 2;
            if (_configured)
            {
                UpdateDecorations();
                ApplySize();
            }
        }
    }

    private void OnPopupEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // configure(x, y, width, height): relative to the parent's window geometry
                if (_owner is { } parent)
                {
                    int top = parent._decorations?.TitleHeight ?? 0;
                    double x = parent._logicalX + args[0].I, y = parent._logicalY + args[1].I - top;
                    if (Math.Abs(x - _logicalX) >= 1 || Math.Abs(y - _logicalY) >= 1)
                    {
                        _logicalX = x;
                        _logicalY = y;
                        _client.OnMoved(ScreenPosition);
                    }
                }

                break;

            case 1: // popup_done: the compositor dismissed the popup (a click elsewhere)
                Dismissed();
                break;
        }
    }

    // The compositor dismissed a grabbing popup: as a press outside it under a pointer grab on X11, WPF sees a click
    // outside (menus and combo boxes close), and the surface is unmapped.
    private void Dismissed()
    {
        if (_closed || !_visible)
        {
            return;
        }

        WaylandWindow target = _connection.Seat?.Captured ?? this;
        Hide();
        if (!target._closed)
        {
            var outside = (-32000.0, -32000.0);
            target.DeliverPointer(PointerEventKind.ButtonDown, outside.Item1, outside.Item2, PointerButton.Left, 1, 0, 0, KeyModifiers.None);
            target.DeliverPointer(PointerEventKind.ButtonUp, outside.Item1, outside.Item2, PointerButton.Left, 1, 0, 0, KeyModifiers.None);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Frames
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Called by the renderer (any thread): copies the frame into a free buffer and has the window's thread commit it.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Called by the renderer (any thread): copies what changed into the frame waiting to be committed, or the whole
    /// frame into a free buffer, and has the window's thread commit it with the dirty rectangles as damage.
    /// </summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        lock (_commitLock)
        {
            StopGpu();
        }

        lock (_frameLock)
        {
            if (_closed || _connection.Shm is not { } shm)
            {
                return;
            }

            WaylandBuffer? buffer = _pending is { } pending && pending.Width == width && pending.Height == height ? pending : null;
            if (buffer is null)
            {
                // A buffer the compositor does not hold holds an older frame: the whole frame is copied.
                dirty = ReadOnlySpan<PixelRect>.Empty;
                if (_pending is not null)
                {
                    _pending = null;
                }

                foreach (WaylandBuffer candidate in _buffers)
                {
                    if (!candidate.Busy && candidate.Width == width && candidate.Height == height)
                    {
                        buffer = candidate;
                        break;
                    }
                }

                if (buffer is null)
                {
                    DropStaleBuffers(width, height);
                    buffer = WaylandBuffer.Create(shm, width, height, _transparent ? WaylandBuffer.FormatArgb8888 : WaylandBuffer.FormatXrgb8888);
                    if (buffer is null)
                    {
                        return;
                    }

                    buffer.Released = OnBufferReleased;
                    _buffers.Add(buffer);
                }

                _damage.AddAll();
            }

            FrameDamage.Copy(pixels, stride, buffer.Pixels, buffer.Stride, width, height, dirty);
            _damage.Add(dirty, width, height);
            _pending = buffer;
        }

        if (Thread.CurrentThread == _connection.Thread)
        {
            CommitPendingFrame();
            _connection.Flush();
        }
        else
        {
            _connection.Wake();
        }
    }

    /// <inheritdoc/>
    public PresentResult Present(Bitmap frame)
    {
        lock (_commitLock)
        {
            if (_closed || _surface is null || !_configured)
            {
                return PresentResult.InMemory;
            }

            if (_viewport is null && (frame.Width % BufferScale != 0 || frame.Height % BufferScale != 0))
            {
                // Drawn before the scale changed, as in CommitPendingFrame.
                return PresentResult.NotVisible;
            }

            _presenter ??= WindowPresenter.ForWaylandSurface(_connection.Display, _surface.Handle, opaque: !_transparent);

            // The presenter commits the surface, with this state.
            ApplyBufferSize(frame.Width, frame.Height);
            PresentResult result = _presenter.TryPresent(frame);
            if (result is PresentResult.Shown or PresentResult.NotVisible)
            {
                lock (_frameLock)
                {
                    _hasAttachedBuffer |= result == PresentResult.Shown;
                    _pending = null;
                    _damage.Clear();
                    DropStaleBuffers(0, 0);
                    _decorationsDue = _decorations is { IsDirty: true };
                }

                _connection.Flush();
                if (_decorationsDue)
                {
                    _connection.Wake();
                }
            }

            return result;
        }
    }

    // Under the commit lock. The buffers start again.
    private void StopGpu()
    {
        _presenter?.Dispose();
        _presenter = null;
    }

    // Buffers of another size are not used again: those the compositor does not hold go now, the others when released.
    private void DropStaleBuffers(int width, int height)
    {
        for (int i = _buffers.Count - 1; i >= 0; i--)
        {
            WaylandBuffer b = _buffers[i];
            if (!b.Busy && (b.Width != width || b.Height != height || _buffers.Count >= MaxBuffers))
            {
                _buffers.RemoveAt(i);
                b.Dispose();
            }
        }
    }

    private void OnBufferReleased(WaylandBuffer buffer)
    {
        lock (_frameLock)
        {
            buffer.Busy = false;
            if (_closed || !_buffers.Contains(buffer))
            {
                buffer.Dispose();
            }
        }
    }

    /// <summary>Commits the frame the renderer presented (the window's thread), when the previous frame's callback came.</summary>
    internal void CommitPendingFrame()
    {
        bool decorations;
        lock (_frameLock)
        {
            (decorations, _decorationsDue) = (_decorationsDue, false);
        }

        if (decorations)
        {
            CommitDecorations();
        }

        lock (_commitLock)
        {
            CommitPending();
        }
    }

    private void CommitPending()
    {
        if (_closed || !_configured || _surface is null)
        {
            return;
        }

        WaylandBuffer buffer;
        PixelRect[] damage;
        bool all;
        lock (_frameLock)
        {
            if (_pending is null || !FrameCallbackDone())
            {
                return;
            }

            // A frame rendered before the integer buffer scale changed: its size is not a multiple of the new scale,
            // which the compositor would take as a protocol error. The next frame has the right size.
            if (_viewport is null && (_pending.Width % BufferScale != 0 || _pending.Height % BufferScale != 0))
            {
                _pending = null;
                return;
            }

            buffer = _pending;
            _pending = null;
            buffer.Busy = true;
            LastCommitted = buffer;
            all = _damage.IsAll;
            damage = [.. _damage.Rects];
            _damage.Clear();
            _frameRequestedAt = Environment.TickCount64;
            _hasAttachedBuffer = true;
        }

        _surface.Send(Op.SurfaceAttach, [WlArgument.Object(buffer.Proxy), WlArgument.Int(0), WlArgument.Int(0)]);
        if (all)
        {
            _surface.Send(Op.SurfaceDamageBuffer, [WlArgument.Int(0), WlArgument.Int(0), WlArgument.Int(buffer.Width), WlArgument.Int(buffer.Height)]);
        }
        else
        {
            foreach (PixelRect r in damage)
            {
                _surface.Send(Op.SurfaceDamageBuffer, [WlArgument.Int(r.X), WlArgument.Int(r.Y), WlArgument.Int(r.Width), WlArgument.Int(r.Height)]);
            }
        }

        ApplyBufferSize(buffer.Width, buffer.Height);
        _frameCallback?.Destroy(null);
        _frameCallback = _surface.Create(Op.SurfaceFrame, "wl_callback", [WlArgument.NewId], OnFrameDone);
        _decorations?.Commit();
        _surface.Send(Op.SurfaceCommit);
    }

    // The buffer's pixels cover the surface's logical size: a viewport scales them (fractional scales), else the
    // integer buffer scale does.
    private void ApplyBufferSize(int width, int height)
    {
        if (_viewport is not null)
        {
            int w = Math.Max(1, (int)Math.Round(width / _scale)), h = Math.Max(1, (int)Math.Round(height / _scale));
            if (width == _size.Width && height == _size.Height)
            {
                (w, h) = (_logicalWidth, _logicalHeight);
            }

            _viewport.Send(Op.ViewportSetDestination, [WlArgument.Int(w), WlArgument.Int(h)]);
        }
        else
        {
            _surface!.Send(Op.SurfaceSetBufferScale, [WlArgument.Int(BufferScale)]);
        }
    }

    /// <summary>Draws and commits changed decorations now (a hover, a press), with the content's state as it is.</summary>
    internal void CommitDecorations()
    {
        if (_decorations is null || _closed || !_configured || _surface is null)
        {
            return;
        }

        _decorations.Commit();
        if (_hasAttachedBuffer)
        {
            Commit();
        }

        _connection.Flush();
    }

    private void OnFrameDone(uint opcode, WlArgument* args)
    {
        _frameCallback?.Destroy(null);
        _frameCallback = null;
        lock (_frameLock)
        {
            _frameRequestedAt = -1;
        }
    }

    /// <summary>
    /// <c>DragDrop.DoDragDrop</c>: the compositor's drag (<c>wl_data_device.start_drag</c>) with the content in the shared
    /// types; null when the compositor has no data device or did not start one (WPF NT then drags inside the application).
    /// </summary>
    public PlatformDragEffects? DoDragDrop(PlatformClipboardContent content, PlatformDragEffects allowedEffects, IPlatformDragSource source) =>
        _closed || _isPopup ? null : _connection.Selections?.StartDrag(this, content, allowedEffects, source);

    // ---------------------------------------------------------------------------------------------------------------
    // Icon (xdg-toplevel-icon-v1) and opacity (alpha-modifier-v1)
    // ---------------------------------------------------------------------------------------------------------------

    private readonly List<WaylandBuffer> _iconBuffers = new();
    private WlObject? _alphaSurface;
    private double _opacity = 1;

    /// <summary>Gets the icon's buffers (for tests): one square buffer per size.</summary>
    internal IReadOnlyList<WaylandBuffer> IconBuffers => _iconBuffers;

    /// <summary>Gets the window's opacity (1 unless <see cref="SetOpacity"/> applied another).</summary>
    internal double Opacity => _opacity;

    /// <summary>
    /// <c>Window.Icon</c>: an <c>xdg_toplevel_icon_v1</c> with a square <c>wl_shm</c> buffer per size (the image's
    /// own, and each size the compositor named with <c>icon_size</c>), set on the toplevel now and whenever it is
    /// shown again. Without xdg-toplevel-icon (staging: KWin, recent Mutter and wlroots) compositors show the desktop
    /// file's icon of the app id, and this does nothing.
    /// </summary>
    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (_closed || _isPopup || _connection.ToplevelIconManager is null || _connection.Shm is not { } shm || width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return;
        }

        WaylandBuffer[] old = [.. _iconBuffers];
        _iconBuffers.Clear();
        (byte[] square, int size) = BgraImage.Square(BgraImage.Premultiply(pixels[..(width * height * 4)]), width, height);
        foreach (int target in IconSizes(size, _connection.IconSizes))
        {
            if (WaylandBuffer.Create(shm, target, target, WaylandBuffer.FormatArgb8888) is { } buffer)
            {
                BgraImage.Scale(square, size, size, target, target).CopyTo(buffer.Pixels);
                _iconBuffers.Add(buffer);
            }
        }

        // The new icon replaces the old one before the old buffers go.
        SendIcon();
        foreach (WaylandBuffer buffer in old)
        {
            buffer.Dispose();
        }

        _connection.Flush();
    }

    /// <summary>
    /// The sizes of a toplevel's icon buffers (pure logic): those the compositor prefers, else the image's own (at
    /// most 256 pixels; the image is scaled to each).
    /// </summary>
    internal static int[] IconSizes(int imageSize, IReadOnlyList<int> preferred)
    {
        var sizes = new List<int>();
        foreach (int size in preferred)
        {
            if (size > 0 && size <= 1024 && !sizes.Contains(size))
            {
                sizes.Add(size);
            }
        }

        if (sizes.Count == 0)
        {
            sizes.Add(Math.Clamp(imageSize, 1, 256));
        }

        return [.. sizes];
    }

    // The icon on the shown toplevel: a new icon object (immutable once set) with the buffers, destroyed after set_icon
    // (the toplevel keeps the icon).
    private void SendIcon()
    {
        if (_toplevel is null || _iconBuffers.Count == 0 || _connection.ToplevelIconManager is not { } manager)
        {
            return;
        }

        WlObject? icon = manager.Create(Op.ToplevelIconManagerCreateIcon, "xdg_toplevel_icon_v1", [WlArgument.NewId]);
        if (icon is null)
        {
            return;
        }

        foreach (WaylandBuffer buffer in _iconBuffers)
        {
            icon.Send(Op.ToplevelIconAddBuffer, [WlArgument.Object(buffer.Proxy), WlArgument.Int(1)]);
        }

        manager.Send(Op.ToplevelIconManagerSetIcon, [WlArgument.Object(_toplevel), WlArgument.Object(icon)]);
        icon.Destroy(Op.ToplevelIconDestroy);
    }

    /// <summary>The alpha-modifier multiplier of an opacity: 0 to <see cref="uint.MaxValue"/> (pure logic).</summary>
    internal static uint AlphaMultiplier(double opacity) => (uint)Math.Round(Math.Clamp(double.IsNaN(opacity) ? 1 : opacity, 0, 1) * uint.MaxValue);

    /// <summary>
    /// <c>Window.Opacity</c> of the whole window: a <c>wp_alpha_modifier_surface_v1</c> multiplier on the content and
    /// the backend's decorations, applied with their next commit (now when a frame is shown). False without
    /// alpha-modifier (staging: wlroots 0.18, KWin 6, Mutter 47 have it; Weston 13 and wlroots 0.17 do not): WPF then
    /// draws the tree with the opacity itself.
    /// </summary>
    public bool SetOpacity(double opacity)
    {
        if (_closed || _surface is null || _connection.AlphaModifier is not { } modifier)
        {
            return false;
        }

        _opacity = Math.Clamp(double.IsNaN(opacity) ? 1 : opacity, 0, 1);
        _alphaSurface ??= modifier.Create(Op.AlphaModifierGetSurface, "wp_alpha_modifier_surface_v1", [WlArgument.NewId, WlArgument.Object(_surface)]);
        if (_alphaSurface is null)
        {
            return false;
        }

        _alphaSurface.Send(Op.AlphaModifierSurfaceSetMultiplier, [WlArgument.Uint(AlphaMultiplier(_opacity))]);
        _decorations?.SetOpacity(_opacity);
        if (_configured && _hasAttachedBuffer)
        {
            Commit();
        }

        _connection.Flush();
        return true;
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        if (_visible)
        {
            _visible = false;
            ActivateOwnerOnClose();
            Unmap();
        }

        foreach (WaylandWindow child in _children.ToArray())
        {
            child.Dispose();
        }

        _owner?._children.Remove(this);
        _closed = true;
        _connection.Seat?.Forget(this);
        _connection.OnWindowUnmapped(this);
        _connection.Unregister(this);
        _fractional?.Destroy(Op.FractionalScaleDestroy);
        _fractional = null;
        _alphaSurface?.Destroy(Op.AlphaModifierSurfaceDestroy);
        _alphaSurface = null;
        foreach (WaylandBuffer icon in _iconBuffers)
        {
            icon.Dispose();
        }

        _iconBuffers.Clear();
        lock (_commitLock)
        {
            StopGpu();
            _viewport?.Destroy(Op.ViewportDestroy);
            _viewport = null;
            _surface?.Destroy(Op.SurfaceDestroy);
            _surface = null;
        }

        lock (_frameLock)
        {
            _pending = null;
            foreach (WaylandBuffer buffer in _buffers)
            {
                if (!buffer.Busy)
                {
                    buffer.Dispose();
                }
            }

            _buffers.Clear();
        }

        _connection.Flush();
        if (_active)
        {
            _active = false;
        }

        _client.OnClosed();
    }

    /// <summary>A positioner destroyed after the request that used it.</summary>
    private readonly struct PositionerScope(WlObject positioner) : IDisposable
    {
        internal WlObject Inner => positioner;

        public void Dispose() => positioner.Destroy(Op.PositionerDestroy);
    }
}
