// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// An X window hosting WPF content. Top-level windows follow ICCCM and EWMH: title (<c>WM_NAME</c>,
/// <c>_NET_WM_NAME</c>), class, process id, <c>WM_DELETE_WINDOW</c> and <c>_NET_WM_PING</c>, transient for their owner,
/// window type (normal, dialog, utility), states (modal, above, maximized, fullscreen, minimized), size hints,
/// <c>_MOTIF_WM_HINTS</c> for windows without decorations, and <c>_NET_WM_ICON</c>. Popups, menus and tooltips are
/// override-redirect windows that never take the keyboard focus. Frames are put with MIT-SHM (else
/// <c>XPutImage</c>) on the window's thread; the renderer presents from its own thread into a shared buffer.
/// </summary>
internal sealed unsafe class X11Window : IPlatformWindow, IPlatformGpuSurface
{
    // _MOTIF_WM_HINTS.
    private const long MwmHintsFunctions = 1;
    private const long MwmHintsDecorations = 2;
    private const long MwmFuncMove = 4;
    private const long MwmFuncMinimize = 8;
    private const long MwmFuncResize = 2;
    private const long MwmFuncMaximize = 16;
    private const long MwmFuncClose = 32;
    private const long MwmDecorBorder = 2;
    private const long MwmDecorTitle = 8;
    private const long MwmDecorMenu = 16;
    private const long MwmDecorResizeH = 4;
    private const long MwmDecorMinimize = 32;
    private const long MwmDecorMaximize = 64;

    private readonly X11Connection _connection;
    private readonly IPlatformWindowClient _client;
    private readonly bool _isPopup;
    private X11Window? _owner;
    private readonly bool _decorated;
    private readonly bool _resizable;
    private readonly bool _minimizable;
    private readonly bool _topmost;
    private readonly bool _modal;
    private readonly (double Width, double Height)? _minSize;
    private readonly (double Width, double Height)? _maxSize;
    private readonly Lock _frameLock = new();
    private readonly X11ClickCounter _clicks = new();
    private readonly HashSet<uint> _pressedKeys = new();
    private readonly List<PixelSize> _requestedSizes = new();
    private readonly IntPtr _display;
    private readonly IntPtr _visual;
    private readonly int _depth;
    private readonly IntPtr _colormap;
    private PlatformWindowRole _role;
    private string _title;
    private PixelSize _size;
    private PixelPoint _position;
    private double _scale;
    private bool _mapped;
    private bool _visible;
    private bool _active;
    private bool _enabled = true;
    private bool _pointerInside;
    private bool _captured;
    private bool _activateOnMap;
    private bool _closed;
    private PlatformWindowState _state;
    private PlatformWindowState? _pendingState;
    private PlatformWindowChrome? _chrome;
    private PlatformCursor _cursor = PlatformCursor.Arrow;
    private X11InputContext? _inputContext;
    private IntPtr _gc;
    private double _lastX = double.NaN;
    private double _lastY = double.NaN;

    // The frame: written by the renderer (any thread) under the frame lock, put on the window's thread.
    private FrameBuffer? _frame;

    // Shows the frames that the GPU holds: there is no frame in memory then (Present(Bitmap)). The renderer's thread uses
    // it, the window's thread ends it, under the lock.
    private readonly Lock _gpuLock = new();
    private WindowPresenter? _presenter;
    private readonly List<FrameBuffer> _retired = new();
    private bool _framePending;

    /// <summary>What changed in the frame since it was last put (partial presentation).</summary>
    private readonly FrameDamage _damage = new();

    internal X11Window(X11Connection connection, PlatformWindowOptions options, IPlatformWindowClient client)
    {
        _connection = connection;
        _display = connection.Display;
        _client = client;
        _title = options.Title ?? string.Empty;
        _isPopup = options.Kind == PlatformWindowKind.Popup;
        _owner = options.Owner as X11Window;
        _decorated = options.Decorated;
        _resizable = options.Resizable && !_isPopup;
        _minimizable = options.Minimizable;
        _topmost = options.Topmost;
        _modal = options.Modal && !_isPopup;
        _minSize = options.MinSize;
        _maxSize = options.MaxSize;
        _role = options.Role;
        _scale = connection.Platform.Scale;

        int width = Math.Max(1, (int)Math.Round(options.Width * _scale));
        int height = Math.Max(1, (int)Math.Round(options.Height * _scale));
        int x = 0, y = 0;
        if (options.Position is { } position)
        {
            x = (int)Math.Round(position.X * _scale);
            y = (int)Math.Round(position.Y * _scale);
        }

        // A transparent window (with a compositing manager) gets a 32-bit ARGB visual: WPF's premultiplied BGRA
        // frames are that visual's pixels. Other windows use the screen's default visual (the alpha byte is ignored).
        _visual = connection.Visual;
        _depth = connection.Depth;
        IntPtr colormap = connection.Colormap;
        XVisualInfo argb;
        if (options.Transparent && connection.Platform.SupportsTransparency && Xlib.XMatchVisualInfo(_display, connection.ScreenNumber, 32, Xlib.TrueColor, &argb) != 0)
        {
            _visual = argb.Visual;
            _depth = 32;
            _colormap = Xlib.XCreateColormap(_display, connection.Root, _visual, 0);
            colormap = _colormap;
        }

        var attributes = new XSetWindowAttributes
        {
            BackgroundPixel = _depth == 32 ? 0UL : 0xFFFFFFUL,
            BorderPixel = 0,
            BitGravity = Xlib.NorthWestGravity,
            EventMask = EventMask(),
            OverrideRedirect = _isPopup ? 1 : 0,
            SaveUnder = _isPopup ? 1 : 0,
            Colormap = colormap,
        };
        ulong mask = Xlib.CWBackPixel | Xlib.CWBorderPixel | Xlib.CWBitGravity | Xlib.CWEventMask | Xlib.CWOverrideRedirect | Xlib.CWSaveUnder | Xlib.CWColormap;
        XWindow = Xlib.XCreateWindow(_display, connection.Root, x, y, (uint)width, (uint)height, 0, _depth, Xlib.InputOutput, _visual, mask, &attributes);
        if (XWindow == IntPtr.Zero)
        {
            throw new InvalidOperationException("WPF NT (X11): XCreateWindow failed.");
        }

        _size = new PixelSize(width, height);
        _position = new PixelPoint(x, y);
        connection.Register(this);
        SelectXInput();
        SetProperties(options.Position is not null);
        _inputContext = connection.InputMethod?.CreateContext(this);
        _gc = Xlib.XCreateGC(_display, XWindow, 0, null);
    }

    internal IntPtr XWindow { get; }

    internal IPlatformWindowClient Client => _client;

    internal X11Connection Connection => _connection;

    internal bool IsPopup => _isPopup;

    internal bool IsActive => _active;

    internal bool IsEnabled => _enabled;

    internal bool IsMapped => _mapped;

    /// <summary>Gets or sets the window's XDND drop target state (created at the first drag over it).</summary>
    internal X11DropTarget? DropTarget { get; set; }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (!_closed)
            {
                SetTitle();
            }
        }
    }

    public PixelSize ClientSize => _size;

    public double Scale => _scale;

    public PixelPoint ScreenPosition => _position;

    public IPlatformSurface Surface => this;

    public IntPtr Handle => XWindow;

    internal bool HasPendingFrame
    {
        get
        {
            lock (_frameLock)
            {
                return _framePending;
            }
        }
    }

    private static long EventMask()
    {
        long mask = Xlib.KeyPressMask | Xlib.KeyReleaseMask | Xlib.ExposureMask | Xlib.StructureNotifyMask | Xlib.FocusChangeMask
            | Xlib.PropertyChangeMask | Xlib.VisibilityChangeMask;

        // Core pointer events are still delivered while a core grab is active (SetCapture), with XInput 2 too.
        return mask | Xlib.ButtonPressMask | Xlib.ButtonReleaseMask | Xlib.PointerMotionMask | Xlib.EnterWindowMask | Xlib.LeaveWindowMask | Xlib.OwnerGrabButtonMask;
    }

    // XInput 2 pointer events (smooth scrolling, sub-pixel positions); XI2 events take precedence over core ones.
    private void SelectXInput()
    {
        if (_connection.XiOpcode < 0)
        {
            return;
        }

        byte* bits = stackalloc byte[4];
        new Span<byte>(bits, 4).Clear();
        X11Connection.SetMaskBit(bits, XInput2.XI_ButtonPress);
        X11Connection.SetMaskBit(bits, XInput2.XI_ButtonRelease);
        X11Connection.SetMaskBit(bits, XInput2.XI_Motion);
        X11Connection.SetMaskBit(bits, XInput2.XI_Enter);
        X11Connection.SetMaskBit(bits, XInput2.XI_Leave);
        var eventMask = new XIEventMask { DeviceId = XInput2.XIAllMasterDevices, MaskLength = 4, Mask = bits };
        XInput2.XISelectEvents(_display, XWindow, &eventMask, 1);
    }

    private void SetProperties(bool positioned)
    {
        SetTitle();
        X11Atoms atoms = _connection.Atoms;

        // WM_CLASS: the application's name (the entry assembly's, not "dotnet"), as instance and class.
        string name = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "wpfnt");
        byte[] instance = Encoding.UTF8.GetBytes(name.ToLowerInvariant() + "\0");
        byte[] className = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* i = instance, c = className)
        {
            var hint = new XClassHint { ResName = i, ResClass = c };
            Xlib.XSetClassHint(_display, XWindow, &hint);
        }

        _connection.SetProperty(XWindow, "_NET_WM_PID", Xlib.XA_CARDINAL, [Environment.ProcessId]);
        byte* host = stackalloc byte[256];
        if (LibC.gethostname(host, 255) == 0)
        {
            host[255] = 0;
            _connection.SetProperty(XWindow, "WM_CLIENT_MACHINE", Xlib.XA_STRING, Marshal.PtrToStringUTF8((IntPtr)host) ?? string.Empty);
        }

        if (_owner is not null)
        {
            Xlib.XSetTransientForHint(_display, XWindow, _owner.XWindow);
        }

        SetWindowType();
        if (_isPopup)
        {
            return;
        }

        IntPtr* protocols = stackalloc IntPtr[2];
        protocols[0] = atoms["WM_DELETE_WINDOW"];
        protocols[1] = atoms["_NET_WM_PING"];
        Xlib.XSetWMProtocols(_display, XWindow, protocols, 2);

        var hints = new XWMHints { Flags = Xlib.InputHint | Xlib.StateHint, Input = 1, InitialState = Xlib.NormalState };
        Xlib.XSetWMHints(_display, XWindow, &hints);
        SetSizeHints(positioned);

        if (MotifHints(_decorated, _resizable, _minimizable, chrome: false) is { } motif)
        {
            _connection.SetProperty(XWindow, "_MOTIF_WM_HINTS", atoms["_MOTIF_WM_HINTS"], motif);
        }

        // XDND version 5: files and text can be dropped on the window.
        _connection.SetProperty(XWindow, "XdndAware", Xlib.XA_ATOM, [5]);
    }

    private void SetTitle()
    {
        _connection.SetProperty(XWindow, "_NET_WM_NAME", _connection.Atoms["UTF8_STRING"], _title);
        byte[] latin = Encoding.Latin1.GetBytes(_title);
        fixed (byte* data = latin)
        {
            Xlib.XChangeProperty(_display, XWindow, Xlib.XA_WM_NAME, Xlib.XA_STRING, 8, Xlib.PropModeReplace, data, latin.Length);
        }
    }

    private void SetWindowType()
    {
        string type = _role switch
        {
            PlatformWindowRole.Dialog => "_NET_WM_WINDOW_TYPE_DIALOG",
            PlatformWindowRole.Utility => "_NET_WM_WINDOW_TYPE_UTILITY",
            PlatformWindowRole.Menu => "_NET_WM_WINDOW_TYPE_POPUP_MENU",
            PlatformWindowRole.DropDownMenu => "_NET_WM_WINDOW_TYPE_DROPDOWN_MENU",
            PlatformWindowRole.ToolTip => "_NET_WM_WINDOW_TYPE_TOOLTIP",
            PlatformWindowRole.ComboBox => "_NET_WM_WINDOW_TYPE_COMBO",
            _ when _isPopup => "_NET_WM_WINDOW_TYPE_POPUP_MENU",
            _ when _owner is not null || _modal => "_NET_WM_WINDOW_TYPE_DIALOG",
            _ => "_NET_WM_WINDOW_TYPE_NORMAL",
        };
        _connection.SetProperty(XWindow, "_NET_WM_WINDOW_TYPE", Xlib.XA_ATOM, [(long)_connection.Atoms[type]]);
    }

    /// <summary>Gets the EWMH window type atom name of the window (for tests).</summary>
    internal string? WindowTypeName => _connection.GetWindowProperty(XWindow, _connection.Atoms["_NET_WM_WINDOW_TYPE"], Xlib.XA_ATOM) is { Length: > 0 } type ? _connection.Atoms.Name((IntPtr)type[0]) : null;

    private void SetSizeHints(bool positioned)
    {
        var hints = new XSizeHints { Flags = Xlib.PWinGravity, WinGravity = Xlib.StaticGravity };
        if (positioned)
        {
            hints.Flags |= Xlib.USPosition | Xlib.PPosition;
            hints.X = _position.X;
            hints.Y = _position.Y;
        }

        if (!_resizable)
        {
            hints.Flags |= Xlib.PMinSize | Xlib.PMaxSize;
            hints.MinWidth = hints.MaxWidth = _size.Width;
            hints.MinHeight = hints.MaxHeight = _size.Height;
        }
        else
        {
            if (_minSize is { } min)
            {
                hints.Flags |= Xlib.PMinSize;
                hints.MinWidth = Math.Max(1, (int)Math.Round(min.Width * _scale));
                hints.MinHeight = Math.Max(1, (int)Math.Round(min.Height * _scale));
            }

            if (_maxSize is { } max && !double.IsInfinity(max.Width) && !double.IsInfinity(max.Height))
            {
                hints.Flags |= Xlib.PMaxSize;
                hints.MaxWidth = (int)Math.Min(32767, Math.Round(max.Width * _scale));
                hints.MaxHeight = (int)Math.Min(32767, Math.Round(max.Height * _scale));
            }
        }

        Xlib.XSetWMNormalHints(_display, XWindow, &hints);
    }

    // _NET_WM_STATE before the window is mapped (the window manager reads it then).
    private void SetInitialState()
    {
        var states = new List<long>();
        X11Atoms atoms = _connection.Atoms;
        if (_topmost)
        {
            states.Add((long)atoms["_NET_WM_STATE_ABOVE"]);
        }

        if (_modal)
        {
            states.Add((long)atoms["_NET_WM_STATE_MODAL"]);
        }

        if (_pendingState == PlatformWindowState.Maximized)
        {
            if (_decorated)
            {
                states.Add((long)atoms["_NET_WM_STATE_MAXIMIZED_VERT"]);
                states.Add((long)atoms["_NET_WM_STATE_MAXIMIZED_HORZ"]);
            }
            else
            {
                states.Add((long)atoms["_NET_WM_STATE_FULLSCREEN"]);
            }
        }

        _connection.SetProperty(XWindow, "_NET_WM_STATE", Xlib.XA_ATOM, states.ToArray());
        var hints = new XWMHints
        {
            Flags = Xlib.InputHint | Xlib.StateHint,
            Input = 1,
            InitialState = _pendingState == PlatformWindowState.Minimized ? Xlib.IconicState : Xlib.NormalState,
        };
        Xlib.XSetWMHints(_display, XWindow, &hints);
    }

    public void Show(bool activate = true)
    {
        if (_closed)
        {
            return;
        }

        if (_isPopup)
        {
            Xlib.XMapRaised(_display, XWindow);
            _visible = true;
            Xlib.XFlush(_display);
            return;
        }

        if (!_visible)
        {
            SetInitialState();
            _pendingState = null;

            // Focus stealing prevention: 0 asks the window manager not to focus a window shown without activation.
            _connection.SetProperty(XWindow, "_NET_WM_USER_TIME", Xlib.XA_CARDINAL, [activate ? (long)_connection.LastUserTime : 0]);
        }

        if (activate)
        {
            if (_mapped)
            {
                Activate();
            }
            else
            {
                _activateOnMap = true;
            }
        }

        Xlib.XMapWindow(_display, XWindow);
        _visible = true;
        Xlib.XFlush(_display);
    }

    // Asks the window manager to activate the window, or focuses it when none runs.
    private void Activate()
    {
        if (_connection.WmSupports("_NET_ACTIVE_WINDOW"))
        {
            _connection.SendToWindowManager(XWindow, "_NET_ACTIVE_WINDOW", 1, (long)_connection.LastUserTime, 0);
        }
        else
        {
            Xlib.XRaiseWindow(_display, XWindow);
            Xlib.XSetInputFocus(_display, XWindow, Xlib.RevertToParent, IntPtr.Zero);
        }
    }

    public void Hide()
    {
        if (_closed || !_visible)
        {
            return;
        }

        _visible = false;
        if (_isPopup)
        {
            Xlib.XUnmapWindow(_display, XWindow);
        }
        else
        {
            Xlib.XWithdrawWindow(_display, XWindow, _connection.ScreenNumber);
        }

        Xlib.XFlush(_display);
    }

    public void Resize(double width, double height)
    {
        if (_closed)
        {
            return;
        }

        var size = new PixelSize(Math.Max(1, (int)Math.Round(width * _scale)), Math.Max(1, (int)Math.Round(height * _scale)));
        if (size == _size)
        {
            return;
        }

        // As Win32 (WM_SIZE during SetWindowPos), the new size is reported at once; the window's ConfigureNotify for
        // it is then expected and not reported again (nor older ones still on their way).
        _requestedSizes.Add(size);
        if (_requestedSizes.Count > 16)
        {
            _requestedSizes.RemoveAt(0);
        }

        _size = size;
        if (!_resizable)
        {
            SetSizeHints(positioned: false);
        }

        Xlib.XResizeWindow(_display, XWindow, (uint)size.Width, (uint)size.Height);
        Xlib.XFlush(_display);
        _client.OnResized(_size, _scale);
    }

    public void Move(double x, double y)
    {
        if (_closed)
        {
            return;
        }

        var position = new PixelPoint((int)Math.Round(x * _scale), (int)Math.Round(y * _scale));
        if (position == _position && _mapped)
        {
            return;
        }

        _position = position;
        if (!_isPopup && !_visible)
        {
            // Placed before it is shown (WindowStartupLocation): the window manager is told it is the user's choice,
            // so it keeps the position instead of placing the window itself.
            SetSizeHints(positioned: true);
        }

        Xlib.XMoveWindow(_display, XWindow, position.X, position.Y);
        Xlib.XFlush(_display);
        _client.OnMoved(_position);
    }

    public void SetCapture(bool capture)
    {
        if (_closed)
        {
            return;
        }

        if (capture)
        {
            // As Win32's SetCapture: every pointer event goes to this window, in its coordinates.
            uint mask = (uint)(Xlib.ButtonPressMask | Xlib.ButtonReleaseMask | Xlib.PointerMotionMask | Xlib.EnterWindowMask | Xlib.LeaveWindowMask);
            _captured = Xlib.XGrabPointer(_display, XWindow, 0, mask, Xlib.GrabModeAsync, Xlib.GrabModeAsync, IntPtr.Zero, X11Cursors.Get(_display, _connection.Root, _cursor), IntPtr.Zero) == Xlib.GrabSuccess;
        }
        else if (_captured)
        {
            _captured = false;
            Xlib.XUngrabPointer(_display, IntPtr.Zero);
        }

        Xlib.XFlush(_display);
    }

    public void SetCursor(PlatformCursor cursor)
    {
        if (_closed || cursor == _cursor)
        {
            return;
        }

        _cursor = cursor;
        IntPtr handle = X11Cursors.Get(_display, _connection.Root, cursor);
        Xlib.XDefineCursor(_display, XWindow, handle);
        if (_captured)
        {
            uint mask = (uint)(Xlib.ButtonPressMask | Xlib.ButtonReleaseMask | Xlib.PointerMotionMask | Xlib.EnterWindowMask | Xlib.LeaveWindowMask);
            Xlib.XChangeActivePointerGrab(_display, mask, handle, IntPtr.Zero);
        }

        Xlib.XFlush(_display);
    }

    /// <summary>Shows the window's cursor again (after a drag showed its own).</summary>
    internal void RestoreCursor()
    {
        if (!_closed)
        {
            Xlib.XDefineCursor(_display, XWindow, X11Cursors.Get(_display, _connection.Root, _cursor));
        }
    }

    public void SetTextInputArea(PixelRect area, int cursorOffset) =>
        _inputContext?.SetSpot(area.X + cursorOffset, area.Y + area.Height);

    public void EndComposition() => _inputContext?.Reset();

    public void SetEnabled(bool enabled) => _enabled = enabled;

    public void SetRole(PlatformWindowRole role)
    {
        if (_closed || role == _role)
        {
            return;
        }

        _role = role;
        SetWindowType();
    }

    /// <summary>
    /// Whole-window opacity: <c>_NET_WM_WINDOW_OPACITY</c> (0 to 0xFFFFFFFF), which compositing window managers apply to
    /// the frame and the client; removed at full opacity. Without a compositor nothing changes.
    /// </summary>
    public bool SetOpacity(double opacity)
    {
        if (_closed)
        {
            return false;
        }

        if (opacity >= 1)
        {
            Xlib.XDeleteProperty(_display, XWindow, _connection.Atoms["_NET_WM_WINDOW_OPACITY"]);
        }
        else
        {
            _connection.SetProperty(XWindow, "_NET_WM_WINDOW_OPACITY", Xlib.XA_CARDINAL, [OpacityProperty(opacity)]);
        }

        return true;
    }

    private PlatformFrameExtents? _frameExtents;

    /// <inheritdoc/>
    public PlatformFrameExtents? FrameExtents => _frameExtents;

    // The window manager's frame (_NET_FRAME_EXTENTS: left, right, top, bottom), read when it changes (on the UI thread).
    private void UpdateFrameExtents()
    {
        if (_closed || _isPopup)
        {
            return;
        }

        _frameExtents = FrameExtentsFrom(_connection.GetWindowProperty(XWindow, _connection.Atoms["_NET_FRAME_EXTENTS"], Xlib.XA_CARDINAL, 4));
    }

    /// <summary>The frame of a <c>_NET_FRAME_EXTENTS</c> value (left, right, top, bottom), or null (pure logic).</summary>
    internal static PlatformFrameExtents? FrameExtentsFrom(long[]? extents) =>
        extents is { Length: >= 4 } e ? new PlatformFrameExtents((int)e[0], (int)e[2], (int)e[1], (int)e[3]) : null;

    /// <inheritdoc/>
    public bool RequestAttention(bool attention)
    {
        if (_closed || _isPopup || !_connection.WmSupports("_NET_WM_STATE"))
        {
            return false;
        }

        // _NET_WM_STATE_DEMANDS_ATTENTION: the window manager marks the window (taskbar, pager) until it is activated.
        _connection.SendToWindowManager(XWindow, "_NET_WM_STATE", attention ? 1 : 0, (long)_connection.Atoms["_NET_WM_STATE_DEMANDS_ATTENTION"], 0, 1);
        Xlib.XFlush(_display);
        return true;
    }

    /// <summary>The <c>_NET_WM_WINDOW_OPACITY</c> value of an opacity (pure logic).</summary>
    internal static long OpacityProperty(double opacity) => (long)Math.Round(Math.Clamp(opacity, 0, 1) * 0xFFFFFFFFu);

    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (_closed || width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return;
        }

        _connection.SetProperty(XWindow, "_NET_WM_ICON", Xlib.XA_CARDINAL, IconProperty(pixels, width, height));
    }

    /// <summary>The <c>_NET_WM_ICON</c> value of BGRA pixels: width, height, then one ARGB value per pixel (pure logic).</summary>
    internal static long[] IconProperty(ReadOnlySpan<byte> pixels, int width, int height)
    {
        var values = new long[2 + (width * height)];
        values[0] = width;
        values[1] = height;
        for (int i = 0; i < width * height; i++)
        {
            int o = i * 4;
            values[2 + i] = (uint)(pixels[o] | (pixels[o + 1] << 8) | (pixels[o + 2] << 16) | (pixels[o + 3] << 24));
        }

        return values;
    }

    /// <summary>
    /// The <c>_MOTIF_WM_HINTS</c> of a top-level window (flags, functions, decorations, input mode, status), or null when
    /// the window manager's defaults apply (decorated, resizable, minimizable). Without resizing there is no maximize
    /// either; <c>ResizeMode.NoResize</c> has no minimize (as Win32 without <c>WS_MINIMIZEBOX</c>); custom chrome has no
    /// decorations (pure logic).
    /// </summary>
    internal static long[]? MotifHints(bool decorated, bool resizable, bool minimizable, bool chrome)
    {
        if (decorated && resizable && minimizable && !chrome)
        {
            return null;
        }

        long functions = MwmFuncMove | MwmFuncClose | (minimizable ? MwmFuncMinimize : 0) | (resizable ? MwmFuncResize | MwmFuncMaximize : 0);
        long decorations = decorated && !chrome
            ? MwmDecorBorder | MwmDecorTitle | MwmDecorMenu | (minimizable ? MwmDecorMinimize : 0) | (resizable ? MwmDecorResizeH | MwmDecorMaximize : 0)
            : 0;
        return [MwmHintsFunctions | MwmHintsDecorations, functions, decorations, 0, 0];
    }

    /// <summary>
    /// <c>Window.Owner</c> set after the window was created: <c>WM_TRANSIENT_FOR</c> names the new owner (the window
    /// manager keeps the window above it), or is removed.
    /// </summary>
    public bool SetOwner(IPlatformWindow? owner)
    {
        if (_isPopup || _closed || ReferenceEquals(owner, this) || (owner is not null && owner is not X11Window))
        {
            return false;
        }

        _owner = owner as X11Window;
        if (_owner is not null)
        {
            Xlib.XSetTransientForHint(_display, XWindow, _owner.XWindow);
        }
        else
        {
            Xlib.XDeleteProperty(_display, XWindow, _connection.Atoms["WM_TRANSIENT_FOR"]);
        }

        Xlib.XFlush(_display);
        return true;
    }

    /// <summary>
    /// Custom chrome (<c>WindowChrome</c>): the window loses its decorations (<c>_MOTIF_WM_HINTS</c>) and a press on the
    /// caption or the resize border WPF reports starts the window manager's move or resize (<c>_NET_WM_MOVERESIZE</c>);
    /// a double click on the caption maximizes or restores the window.
    /// </summary>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        if (_isPopup || _closed)
        {
            return false;
        }

        _chrome = chrome;
        X11Atoms atoms = _connection.Atoms;
        if (MotifHints(_decorated, _resizable, _minimizable, chrome is not null) is { } motif)
        {
            _connection.SetProperty(XWindow, "_MOTIF_WM_HINTS", atoms["_MOTIF_WM_HINTS"], motif);
        }
        else
        {
            Xlib.XDeleteProperty(_display, XWindow, atoms["_MOTIF_WM_HINTS"]);
        }

        Xlib.XFlush(_display);
        return true;
    }

    // A left press on custom chrome's caption or resize border: the window manager moves or resizes the window.
    private bool ChromePress(int clicks, double x, double y)
    {
        if (_chrome is null)
        {
            return false;
        }

        PlatformHitTest hit = _client.HitTest(x, y);
        if (hit == PlatformHitTest.Caption && clicks == 2)
        {
            SetState(_state == PlatformWindowState.Maximized ? PlatformWindowState.Normal : PlatformWindowState.Maximized);
            return true;
        }

        if (X11Input.MoveResizeDirection(hit) is not { } direction || !_connection.WmSupports("_NET_WM_MOVERESIZE"))
        {
            return false;
        }

        // The press's implicit grab ends so the window manager can grab the pointer.
        Xlib.XUngrabPointer(_display, IntPtr.Zero);
        const long SourceApplication = 1;
        _connection.SendToWindowManager(XWindow, "_NET_WM_MOVERESIZE", _position.X + (long)Math.Round(x), _position.Y + (long)Math.Round(y), direction, 1, SourceApplication);
        Xlib.XFlush(_display);
        return true;
    }

    /// <summary>
    /// <c>Window.DragMove</c>: the window manager moves the window with the pointer (<c>_NET_WM_MOVERESIZE</c>,
    /// <c>_NET_WM_MOVERESIZE_MOVE</c> at the pointer, the button that is down), as for a press on its title bar.
    /// </summary>
    public bool BeginMove()
    {
        if (_isPopup || _closed || !_connection.WmSupports("_NET_WM_MOVERESIZE"))
        {
            return false;
        }

        Xlib.XQueryPointer(_display, _connection.Root, out _, out _, out int rootX, out int rootY, out _, out _, out uint mask);
        const uint Button1Mask = 1 << 8;
        if ((mask & Button1Mask) == 0)
        {
            return false;
        }

        // The press's implicit grab (and a capture) ends so the window manager can grab the pointer.
        Xlib.XUngrabPointer(_display, IntPtr.Zero);
        const long SourceApplication = 1;
        _connection.SendToWindowManager(XWindow, "_NET_WM_MOVERESIZE", rootX, rootY, 8, 1, SourceApplication);
        Xlib.XFlush(_display);
        return true;
    }

    public bool SetState(PlatformWindowState state)
    {
        if (_isPopup || _closed || !_connection.WmSupports("_NET_WM_STATE"))
        {
            return false;
        }

        if (!_visible)
        {
            _pendingState = state;
            return true;
        }

        if (state == _state)
        {
            return true;
        }

        X11Atoms atoms = _connection.Atoms;
        const long Remove = 0, Add = 1;
        switch (state)
        {
            case PlatformWindowState.Maximized:
                if (_state == PlatformWindowState.Minimized)
                {
                    Xlib.XMapWindow(_display, XWindow);
                }

                if (_decorated)
                {
                    _connection.SendToWindowManager(XWindow, "_NET_WM_STATE", Add, (long)atoms["_NET_WM_STATE_MAXIMIZED_VERT"], (long)atoms["_NET_WM_STATE_MAXIMIZED_HORZ"], 1);
                }
                else
                {
                    _connection.SendToWindowManager(XWindow, "_NET_WM_STATE", Add, (long)atoms["_NET_WM_STATE_FULLSCREEN"], 0, 1);
                }

                break;

            case PlatformWindowState.Minimized:
                Xlib.XIconifyWindow(_display, XWindow, _connection.ScreenNumber);
                break;

            default:
                if (_state == PlatformWindowState.Minimized)
                {
                    Xlib.XMapWindow(_display, XWindow);
                    Activate();
                }

                _connection.SendToWindowManager(XWindow, "_NET_WM_STATE", Remove, (long)atoms["_NET_WM_STATE_MAXIMIZED_VERT"], (long)atoms["_NET_WM_STATE_MAXIMIZED_HORZ"], 1);
                _connection.SendToWindowManager(XWindow, "_NET_WM_STATE", Remove, (long)atoms["_NET_WM_STATE_FULLSCREEN"], 0, 1);
                break;
        }

        Xlib.XFlush(_display);
        return true;
    }

    public PlatformDragEffects? DoDragDrop(PlatformClipboardContent content, PlatformDragEffects allowedEffects, IPlatformDragSource source) =>
        _closed ? null : X11DragSource.Run(this, content, allowedEffects, source);

    /// <summary>Called by the renderer (any thread): copies the frame and has the window's thread put it.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Called by the renderer (any thread): copies what changed in the frame and has the window's thread put it
    /// (partial presentation: only the dirty rectangles are copied and put).
    /// </summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        lock (_frameLock)
        {
            if (_closed)
            {
                return;
            }

            if (_frame is null || _frame.Width != width || _frame.Height != height)
            {
                if (_frame is not null)
                {
                    _retired.Add(_frame);
                }

                _frame = FrameBuffer.Create(width, height, _connection.HasShm);
                dirty = ReadOnlySpan<PixelRect>.Empty;
            }

            FrameDamage.Copy(pixels, stride, new Span<byte>(_frame.Data, width * height * 4), width * 4, width, height, dirty);
            _damage.Add(dirty, width, height);
            _framePending = true;
        }

        if (Thread.CurrentThread == _connection.Thread)
        {
            PresentPendingFrame();
        }
        else
        {
            _connection.Wake();
        }
    }

    /// <inheritdoc/>
    public PresentResult Present(Bitmap frame)
    {
        lock (_gpuLock)
        {
            if (_closed || !_mapped)
            {
                return PresentResult.InMemory;
            }

            if (frame.Width != _size.Width || frame.Height != _size.Height)
            {
                // Drawn before the window changed size: the next frame has the right one.
                return PresentResult.NotVisible;
            }

            _presenter ??= WindowPresenter.ForX11Window(_display, XWindow, opaque: _depth != 32);
            PresentResult result = _presenter.TryPresent(frame);
            if (result is PresentResult.Shown or PresentResult.NotVisible)
            {
                lock (_frameLock)
                {
                    // It is older than the picture of the GPU: an expose asks for a new one.
                    if (_frame is not null)
                    {
                        _retired.Add(_frame);
                        _frame = null;
                    }

                    _framePending = false;
                    _damage.Clear();
                }
            }

            return result;
        }
    }

    private void StopGpu()
    {
        lock (_gpuLock)
        {
            _presenter?.Dispose();
            _presenter = null;
        }
    }

    /// <summary>Puts the latest frame (the window's thread).</summary>
    internal void PresentPendingFrame()
    {
        lock (_frameLock)
        {
            if (!_framePending || _closed)
            {
                return;
            }

            _framePending = false;
            if (_damage.IsAll)
            {
                PutFrame(0, 0, int.MaxValue, int.MaxValue);
            }
            else
            {
                foreach (PixelRect r in _damage.Rects)
                {
                    PutFrame(r.X, r.Y, r.Width, r.Height);
                }
            }

            _damage.Clear();
        }
    }

    // Puts (part of) the frame (frame lock held). With MIT-SHM the server reads the shared buffer: XSync waits until it
    // has, so the renderer can write the next frame into it.
    private void PutFrame(int x, int y, int width, int height)
    {
        foreach (FrameBuffer retired in _retired)
        {
            retired.Release(_display);
        }

        _retired.Clear();
        if (_frame is null || !_mapped)
        {
            return;
        }

        if (!_frame.EnsureImage(_display, _visual, _depth))
        {
            // MIT-SHM failed for this buffer (the server refused the segment): plain XPutImage from now on.
            _connection.DisableShm();
            FrameBuffer plain = FrameBuffer.Create(_frame.Width, _frame.Height, shm: false);
            new ReadOnlySpan<byte>(_frame.Data, _frame.Width * _frame.Height * 4).CopyTo(new Span<byte>(plain.Data, plain.Width * plain.Height * 4));
            _frame.Release(_display);
            _frame = plain;
            if (!_frame.EnsureImage(_display, _visual, _depth))
            {
                return;
            }
        }

        x = Math.Max(0, x);
        y = Math.Max(0, y);
        int w = Math.Min(Math.Min(width, _frame.Width - x), _size.Width - x);
        int h = Math.Min(Math.Min(height, _frame.Height - y), _size.Height - y);
        if (w <= 0 || h <= 0)
        {
            return;
        }

        if (_frame.IsShm)
        {
            XShm.XShmPutImage(_display, XWindow, _gc, _frame.Image, x, y, x, y, (uint)w, (uint)h, 0);
            Xlib.XSync(_display, 0);
        }
        else
        {
            Xlib.XPutImage(_display, XWindow, _gc, _frame.Image, x, y, x, y, (uint)w, (uint)h);
            Xlib.XFlush(_display);
        }
    }

    /// <summary>The user-interface scale changed (XSETTINGS): the window keeps its pixel size and reports the scale.</summary>
    internal void OnScaleChanged()
    {
        double scale = _connection.Platform.Scale;
        if (scale != _scale)
        {
            _scale = scale;
            _client.OnResized(_size, _scale);
        }
    }

    /// <summary>Handles a core event for the window.</summary>
    internal void HandleEvent(XEvent* e)
    {
        if (_closed)
        {
            return;
        }

        switch (e->Type)
        {
            case Xlib.Expose:
                if (X11Platform.Trace)
                {
                    Console.Error.WriteLine($"WPF NT (X11): expose 0x{XWindow:x} {e->Expose.X},{e->Expose.Y} {e->Expose.Width}x{e->Expose.Height} count {e->Expose.Count} mapped {_mapped} frame {_frame?.Width}x{_frame?.Height}");
                }

                if (e->Expose.Count == 0)
                {
                    bool hasFrame;
                    lock (_frameLock)
                    {
                        hasFrame = _frame is not null;
                        if (hasFrame)
                        {
                            PutFrame(0, 0, int.MaxValue, int.MaxValue);
                        }
                    }

                    if (!hasFrame)
                    {
                        _client.OnExposed();
                    }
                }

                break;

            case Xlib.ConfigureNotify:
                OnConfigure(&e->Configure);
                break;

            case Xlib.MapNotify:
                _mapped = true;
                UpdateFrameExtents();
                UpdatePosition();
                if (_activateOnMap)
                {
                    _activateOnMap = false;
                    Activate();
                }

                lock (_frameLock)
                {
                    PutFrame(0, 0, int.MaxValue, int.MaxValue);
                }

                _client.OnVisibilityChanged(true);
                _client.OnExposed();
                break;

            case Xlib.UnmapNotify:
                _mapped = false;
                _client.OnVisibilityChanged(false);
                break;

            case Xlib.ReparentNotify:
                // The window manager's frame may not be placed yet: the position is read once the window is mapped.
                break;

            case Xlib.FocusIn:
                if (e->Focus.Mode is Xlib.NotifyGrab or Xlib.NotifyUngrab && e->Focus.Detail == Xlib.NotifyPointer)
                {
                    break;
                }

                if (e->Focus.Detail != Xlib.NotifyPointer && !_active)
                {
                    _active = true;
                    _inputContext?.SetFocus(true);
                    _client.OnActivated(true);
                }

                break;

            case Xlib.FocusOut:
                if (e->Focus.Mode == Xlib.NotifyGrab || e->Focus.Detail is Xlib.NotifyPointer or Xlib.NotifyInferior)
                {
                    break;
                }

                if (_active)
                {
                    _active = false;
                    _inputContext?.SetFocus(false);
                    _pressedKeys.Clear();
                    _client.OnActivated(false);
                }

                break;

            case Xlib.PropertyNotify:
                if (e->Property.Atom == _connection.Atoms["_NET_WM_STATE"] || e->Property.Atom == _connection.Atoms["WM_STATE"])
                {
                    UpdateState();
                }
                else if (e->Property.Atom == _connection.Atoms["_NET_FRAME_EXTENTS"])
                {
                    UpdateFrameExtents();
                }

                break;

            case Xlib.ClientMessage:
                OnClientMessage(&e->ClientMessage);
                break;

            case Xlib.DestroyNotify:
                if (e->Any.Window == XWindow)
                {
                    Closed();
                }

                break;

            case Xlib.KeyPress:
            case Xlib.KeyRelease:
                if (_enabled)
                {
                    OnKey(&e->Key);
                }

                break;

            case Xlib.MotionNotify:
                if (_enabled)
                {
                    Pointer(PointerEventKind.Move, e->Motion.X, e->Motion.Y, PointerButton.None, 0, 0, 0, e->Motion.State);
                }

                break;

            case Xlib.ButtonPress:
            case Xlib.ButtonRelease:
                if (_enabled)
                {
                    OnButton(e->Type == Xlib.ButtonPress, e->Button.Button, e->Button.X, e->Button.Y, e->Button.State, (long)e->Button.Time, emulated: false, deviceId: -1);
                }

                break;

            case Xlib.EnterNotify:
                OnCrossing(enter: true, e->Crossing.Mode, e->Crossing.X, e->Crossing.Y, e->Crossing.State);
                break;

            case Xlib.LeaveNotify:
                OnCrossing(enter: false, e->Crossing.Mode, e->Crossing.X, e->Crossing.Y, e->Crossing.State);
                break;
        }
    }

    /// <summary>Handles an XInput 2 pointer event.</summary>
    internal void HandleXiDevice(XIDeviceEvent* e, int type)
    {
        if (_closed || !_enabled)
        {
            return;
        }

        uint state = (uint)e->ModsEffective;
        switch (type)
        {
            case XInput2.XI_Motion:
            {
                bool moved = e->EventX != _lastX || e->EventY != _lastY;
                if (moved)
                {
                    Pointer(PointerEventKind.Move, e->EventX, e->EventY, PointerButton.None, 0, 0, 0, state);
                }

                if (_connection.ScrollDelta(e, out double dx, out double dy))
                {
                    Pointer(PointerEventKind.Wheel, e->EventX, e->EventY, PointerButton.None, 0, dx, dy, state);
                }

                break;
            }

            case XInput2.XI_ButtonPress:
            case XInput2.XI_ButtonRelease:
                OnButton(type == XInput2.XI_ButtonPress, (uint)e->Detail, e->EventX, e->EventY, state, (long)e->Time, (e->Flags & XInput2.XIPointerEmulated) != 0, e->SourceId);
                break;
        }
    }

    /// <summary>Handles an XInput 2 enter or leave.</summary>
    internal void HandleXiCrossing(XIEnterEvent* e, bool enter)
    {
        if (!_closed)
        {
            OnCrossing(enter, e->Mode, e->EventX, e->EventY, (uint)e->ModsEffective);
        }
    }

    private void OnCrossing(bool enter, int mode, double x, double y, uint state)
    {
        if (!_enabled)
        {
            return;
        }

        if (enter)
        {
            Pointer(PointerEventKind.Move, x, y, PointerButton.None, 0, 0, 0, state);
        }
        else if (_pointerInside && mode != Xlib.NotifyGrab)
        {
            _pointerInside = false;
            _lastX = _lastY = double.NaN;
            _client.OnPointer(new PointerEvent(PointerEventKind.Leave, x, y, PointerButton.None, 0, 0, 0, X11Input.Modifiers(state), Environment.TickCount));
        }
    }

    private void OnButton(bool down, uint button, double x, double y, uint state, long time, bool emulated, int deviceId)
    {
        if (X11Input.WheelStep(button, out double dx, out double dy))
        {
            // Wheel buttons emulated from a smooth-scrolling device's valuators come as motion already.
            if (down && !(emulated && deviceId >= 0 && _connection.HasSmoothScrolling(deviceId)))
            {
                Pointer(PointerEventKind.Wheel, x, y, PointerButton.None, 0, dx, dy, state);
            }

            return;
        }

        PointerButton pointerButton = X11Input.Button(button);
        if (pointerButton == PointerButton.None)
        {
            return;
        }

        int clicks = 1;
        if (down)
        {
            X11SystemSettings settings = _connection.Platform.Settings;
            clicks = _clicks.Press(pointerButton, x, y, time, settings.DoubleClickTime, settings.DoubleClickDistance);
            if (pointerButton == PointerButton.Left && ChromePress(clicks, x, y))
            {
                return;
            }
        }

        Pointer(down ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp, x, y, pointerButton, clicks, 0, 0, state);
    }

    private void Pointer(PointerEventKind kind, double x, double y, PointerButton button, int clicks, double dx, double dy, uint state)
    {
        KeyModifiers modifiers = X11Input.Modifiers(state);
        int time = Environment.TickCount;
        if (!_pointerInside && kind != PointerEventKind.Leave)
        {
            _pointerInside = true;
            _client.OnPointer(new PointerEvent(PointerEventKind.Enter, x, y, PointerButton.None, 0, 0, 0, modifiers, time));
        }

        if (kind == PointerEventKind.Move)
        {
            _lastX = x;
            _lastY = y;
        }

        _client.OnPointer(new PointerEvent(kind, x, y, button, clicks, dx, dy, modifiers, time));
    }

    private void OnKey(XKeyEvent* e)
    {
        bool down = e->Type == Xlib.KeyPress;
        KeyModifiers modifiers = X11Input.Modifiers(e->State);
        string? text = null;
        long effective = 0;
        if (down)
        {
            if (_inputContext is null || !_inputContext.Lookup(e, out text, out effective))
            {
                byte* buffer = stackalloc byte[32];
                Xlib.XLookupString(e, buffer, 32, out IntPtr sym, null);
                effective = (long)sym;
                text = X11Input.KeysymText(effective, modifiers);
            }
        }
        else
        {
            byte* buffer = stackalloc byte[32];
            Xlib.XLookupString(e, buffer, 32, out IntPtr sym, null);
            effective = (long)sym;
        }

        // Text an input method committed comes in a key press without a key.
        if (e->Keycode == 0)
        {
            if (text is { Length: > 0 } committed && !(_inputContext?.CommitComposition(committed) ?? false) && X11Input.FilterText(committed, KeyModifiers.None) is { } plain)
            {
                _client.OnTextInput(plain);
            }

            return;
        }

        int group = (int)((e->State >> 13) & 3);
        long baseKeysym = (long)Xlib.XkbKeycodeToKeysym(_display, (byte)e->Keycode, group, 0);
        int vk = X11Input.ToVirtualKey(baseKeysym, effective, (int)e->Keycode);
        bool repeat = down && !_pressedKeys.Add(e->Keycode);
        if (!down)
        {
            _pressedKeys.Remove(e->Keycode);
        }

        if (vk != 0)
        {
            _client.OnKey(new KeyEvent(down, vk, X11Input.ScanCode((int)e->Keycode), repeat, X11Input.ModifiersAfter(modifiers, vk, down), Environment.TickCount));
        }

        if (down && X11Input.FilterText(text, modifiers) is { } typed)
        {
            if (_inputContext?.CommitComposition(typed) != true)
            {
                _client.OnTextInput(typed);
            }
        }
    }

    private void OnClientMessage(XClientMessageEvent* e)
    {
        X11Atoms atoms = _connection.Atoms;
        if (e->MessageType == atoms["WM_PROTOCOLS"])
        {
            IntPtr protocol = (IntPtr)e->Data[0];
            if (protocol == atoms["WM_DELETE_WINDOW"])
            {
                if (_enabled && _client.OnCloseRequested())
                {
                    Dispose();
                }
            }
            else if (protocol == atoms["_NET_WM_PING"])
            {
                XEvent reply = default;
                reply.ClientMessage = *e;
                reply.ClientMessage.Window = _connection.Root;
                Xlib.XSendEvent(_display, _connection.Root, 0, Xlib.SubstructureNotifyMask | Xlib.SubstructureRedirectMask, &reply);
            }

            return;
        }

        X11DropTarget.HandleClientMessage(this, e);
    }

    private void OnConfigure(XConfigureEvent* e)
    {
        var size = new PixelSize(Math.Max(1, e->Width), Math.Max(1, e->Height));
        int requested = _requestedSizes.IndexOf(size);
        if (requested >= 0)
        {
            // A size this window asked for (already reported); older requests are past.
            bool latest = requested == _requestedSizes.Count - 1;
            _requestedSizes.RemoveRange(0, requested + 1);
            if (!latest)
            {
                size = _size;
            }
        }

        if (size != _size)
        {
            _requestedSizes.Clear();
            _size = size;
            _client.OnResized(_size, _scale);
            lock (_frameLock)
            {
                PutFrame(0, 0, int.MaxValue, int.MaxValue);
            }
        }

        if (_isPopup)
        {
            return;
        }

        // A real ConfigureNotify of a window not yet mapped can come while the window manager has not placed its frame
        // (a transient position WPF would report as the window's): until the map, the requested position stands.
        if (e->SendEvent == 0 && !_mapped)
        {
            return;
        }

        PixelPoint position = e->SendEvent != 0 ? new PixelPoint(e->X, e->Y) : TranslatedPosition();
        if (position != _position)
        {
            X11Platform.Log($"0x{XWindow:x} moved to {position} (configure, synthetic {e->SendEvent != 0})");
            _position = position;
            _client.OnMoved(position);
        }
    }

    private void UpdatePosition()
    {
        if (_isPopup || _closed)
        {
            return;
        }

        PixelPoint position = TranslatedPosition();
        if (position != _position)
        {
            X11Platform.Log($"0x{XWindow:x} moved to {position} (mapped)");
            _position = position;
            _client.OnMoved(position);
        }
    }

    private PixelPoint TranslatedPosition()
    {
        Xlib.XTranslateCoordinates(_display, XWindow, _connection.Root, 0, 0, out int x, out int y, out _);
        return new PixelPoint(x, y);
    }

    // The window manager changed the window's state (maximized, minimized, restored).
    private void UpdateState()
    {
        X11Atoms atoms = _connection.Atoms;
        PlatformWindowState state = PlatformWindowState.Normal;
        if (_connection.GetWindowProperty(XWindow, atoms["WM_STATE"], atoms["WM_STATE"]) is { Length: > 0 } wmState && wmState[0] == Xlib.IconicState)
        {
            state = PlatformWindowState.Minimized;
        }
        else if (_connection.GetWindowProperty(XWindow, atoms["_NET_WM_STATE"], Xlib.XA_ATOM) is { } states)
        {
            state = StateFrom(states, atoms["_NET_WM_STATE_HIDDEN"], atoms["_NET_WM_STATE_MAXIMIZED_VERT"], atoms["_NET_WM_STATE_MAXIMIZED_HORZ"], atoms["_NET_WM_STATE_FULLSCREEN"]);
        }

        if (state != _state)
        {
            _state = state;
            _client.OnStateChanged(state);
        }
    }

    /// <summary>The window state of an <c>_NET_WM_STATE</c> list (pure logic).</summary>
    internal static PlatformWindowState StateFrom(IReadOnlyList<long> states, IntPtr hidden, IntPtr maximizedVert, IntPtr maximizedHorz, IntPtr fullscreen)
    {
        bool vertical = false, horizontal = false;
        foreach (long value in states)
        {
            var atom = (IntPtr)value;
            if (atom == hidden)
            {
                return PlatformWindowState.Minimized;
            }

            if (atom == fullscreen)
            {
                return PlatformWindowState.Maximized;
            }

            vertical |= atom == maximizedVert;
            horizontal |= atom == maximizedHorz;
        }

        return vertical && horizontal ? PlatformWindowState.Maximized : PlatformWindowState.Normal;
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        IntPtr window = XWindow;
        if (_captured)
        {
            Xlib.XUngrabPointer(_display, IntPtr.Zero);
            _captured = false;
        }

        _inputContext?.Dispose();
        _inputContext = null;
        lock (_gpuLock)
        {
            // Nothing is shown from the GPU any more: its surface goes before the window.
            _mapped = false;
            _presenter?.Dispose();
            _presenter = null;
        }

        Xlib.XDestroyWindow(_display, window);
        Xlib.XFlush(_display);
        Closed();
    }

    private void Closed()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        StopGpu();
        _connection.Unregister(this);
        lock (_frameLock)
        {
            _frame?.Release(_display);
            _frame = null;
            foreach (FrameBuffer retired in _retired)
            {
                retired.Release(_display);
            }

            _retired.Clear();
        }

        if (_gc != IntPtr.Zero)
        {
            Xlib.XFreeGC(_display, _gc);
            _gc = IntPtr.Zero;
        }

        if (_colormap != IntPtr.Zero)
        {
            Xlib.XFreeColormap(_display, _colormap);
        }

        if (_active)
        {
            _active = false;
        }

        _client.OnClosed();
    }

    /// <summary>A frame buffer: a System V shared memory segment (MIT-SHM) or native memory, and its XImage.</summary>
    private sealed class FrameBuffer
    {
        // Xlib keeps a pointer to the segment info in the image (XShmCreateImage): it lives in native memory.
        private readonly XShmSegmentInfo* _shm;
        private bool _attached;

        private FrameBuffer(int width, int height, byte* data, bool shm, int shmId)
        {
            Width = width;
            Height = height;
            Data = data;
            IsShm = shm;
            if (shm)
            {
                _shm = (XShmSegmentInfo*)NativeMemory.AllocZeroed((nuint)sizeof(XShmSegmentInfo));
                _shm->ShmId = shmId;
                _shm->ShmAddr = data;
            }
        }

        internal int Width { get; }

        internal int Height { get; }

        internal byte* Data { get; }

        internal bool IsShm { get; }

        internal IntPtr Image { get; private set; }

        internal static FrameBuffer Create(int width, int height, bool shm)
        {
            nuint size = (nuint)width * (nuint)height * 4;
            if (shm)
            {
                int id = LibC.shmget(LibC.IPC_PRIVATE, size, LibC.IPC_CREAT | 0x180);
                if (id >= 0)
                {
                    void* address = LibC.shmat(id, null, 0);
                    if (address != (void*)-1)
                    {
                        return new FrameBuffer(width, height, (byte*)address, true, id);
                    }

                    LibC.shmctl(id, LibC.IPC_RMID, null);
                }
            }

            return new FrameBuffer(width, height, (byte*)NativeMemory.Alloc(size), false, -1);
        }

        /// <summary>Creates the XImage (and attaches the segment) on the window's thread; false when MIT-SHM failed.</summary>
        internal bool EnsureImage(IntPtr display, IntPtr visual, int depth)
        {
            if (Image != IntPtr.Zero)
            {
                return true;
            }

            if (IsShm)
            {
                XShmSegmentInfo* info = _shm;
                {
                    Image = XShm.XShmCreateImage(display, visual, (uint)depth, Xlib.ZPixmap, Data, info, (uint)Width, (uint)Height);
                    if (Image == IntPtr.Zero)
                    {
                        return false;
                    }

                    X11Connection.TakeLastError();
                    XShm.XShmAttach(display, info);
                    Xlib.XSync(display, 0);

                    // The segment is removed once both sides have it attached.
                    LibC.shmctl(_shm->ShmId, LibC.IPC_RMID, null);
                    if (X11Connection.TakeLastError() != 0)
                    {
                        ((XImage*)Image)->Data = null;
                        Xlib.XFree((void*)Image);
                        Image = IntPtr.Zero;
                        return false;
                    }

                    _attached = true;
                }

                return true;
            }

            Image = Xlib.XCreateImage(display, visual, (uint)depth, Xlib.ZPixmap, 0, Data, (uint)Width, (uint)Height, 32, Width * 4);
            return Image != IntPtr.Zero;
        }

        internal void Release(IntPtr display)
        {
            if (Image != IntPtr.Zero)
            {
                // The data is ours: XDestroyImage would free it.
                ((XImage*)Image)->Data = null;
                Xlib.XFree((void*)Image);
                Image = IntPtr.Zero;
            }

            if (IsShm)
            {
                if (_attached)
                {
                    XShm.XShmDetach(display, _shm);

                    Xlib.XSync(display, 0);
                    _attached = false;
                }
                else
                {
                    LibC.shmctl(_shm->ShmId, LibC.IPC_RMID, null);
                }

                LibC.shmdt(Data);
                NativeMemory.Free(_shm);
            }
            else
            {
                NativeMemory.Free(Data);
            }
        }
    }
}
