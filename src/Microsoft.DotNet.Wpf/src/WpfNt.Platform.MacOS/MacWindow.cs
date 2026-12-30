// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// An AppKit window hosting WPF content. Top-level windows are <c>NSWindow</c>s (titled, closable, miniaturizable,
/// resizable as WPF asks; borderless for <c>WindowStyle.None</c>), owned windows and dialogs are child windows of their
/// owner (they stay above it and follow it), tool windows are utility panels; popups, menus and tooltips are
/// borderless non-activating <c>NSPanel</c>s at the pop-up menu level that never become key. The content view is a
/// layer-hosting view: each frame of the renderer (premultiplied BGRA) becomes a <c>CGImage</c> set as its layer's
/// contents, at the window's backing scale (Retina: 2 device pixels per point).
/// </summary>
/// <remarks>
/// WPF's logical units are points (1/96 inch on Windows; the user interface's points on macOS) and the scale is the
/// backing scale factor. Screen coordinates are device pixels from the top left of the primary screen (Cocoa's are
/// points from its bottom left).
/// </remarks>
internal sealed unsafe class MacWindow : IPlatformWindow, IPlatformGpuSurface
{
    private static readonly Dictionary<nint, MacWindow> s_objects = new();
    private static readonly List<MacWindow> s_windows = new();
    private static int s_nextHandle;

    private readonly MacPlatform _platform;
    private readonly IPlatformWindowClient _client;
    private readonly bool _isPopup;
    private readonly bool _decorated;
    private readonly bool _transparent;
    private readonly bool _topmost;
    private readonly bool _resizable;
    private readonly bool _minimizable;
    private readonly bool _utility;
    private readonly MacWindow? _owner;
    private readonly int _handle;
    private readonly Lock _frameLock = new();
    private PlatformWindowRole _role;
    private nint _window;
    private nint _view;
    private nint _layer;

    // Shows the frames that the GPU holds, over the layer's contents (Present(Bitmap)). The renderer's thread uses the
    // presenter, the main thread makes the layer and ends both, under the lock.
    private readonly Lock _gpuLock = new();
    private nint _metalLayer;
    private WindowPresenter? _presenter;
    private volatile bool _onGpu;
    private volatile bool _presentWhenVisible;
    private volatile bool _wantsMetalLayer;
    private nint _delegate;
    private nint _lastMouseEvent;
    private string _title;
    private double _scale;
    private PixelSize _size;
    private PixelPoint _position;
    private PixelRect _textInputArea;
    private PlatformWindowState _state;
    private PlatformWindowState? _pendingState;
    private PlatformCursor _cursor = PlatformCursor.Arrow;
    private bool _visible;
    private bool _active;
    private bool _enabled = true;
    private bool _closed;
    private bool _pointerInside;
    private bool _controlClick;
    private bool _occluded;
    private bool _fullScreen;
    private double _lastX = double.NaN;
    private double _lastY = double.NaN;
    private FileDropContentCache _dragContent;
    private MacWindowStyle _style;
    private PlatformWindowChrome? _chrome;
    private double _titlebarHeight;
    private NSPoint[]? _buttonOrigins;
    private NSRect _titlebarFrame;
    private bool _buttonsMoved;

    // The frame: written by the renderer (any thread) under the frame lock, shown on the main thread.
    private void* _frame;
    private int _frameWidth;
    private int _frameHeight;

    internal MacWindow(MacPlatform platform, PlatformWindowOptions options, IPlatformWindowClient client)
    {
        MacClasses.Ensure();
        _platform = platform;
        _client = client;
        _title = options.Title ?? string.Empty;
        _isPopup = options.Kind == PlatformWindowKind.Popup;
        _decorated = options.Decorated && !_isPopup;
        _transparent = options.Transparent;
        _topmost = options.Topmost;
        _resizable = options.Resizable;
        _minimizable = options.Minimizable;
        _role = options.Role;
        _utility = !_isPopup && _role == PlatformWindowRole.Utility;
        _owner = options.Owner as MacWindow;
        _handle = Interlocked.Increment(ref s_nextHandle);
        TextInput = new MacTextInput(this);

        nint pool = ObjC.PoolPush();
        try
        {
            Create(options);
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    internal MacPlatform Platform => _platform;

    internal IPlatformWindowClient Client => _client;

    internal MacTextInput TextInput { get; }

    internal bool IsPopup => _isPopup;

    internal bool IsClosed => _closed;

    internal bool IsTransparent => _transparent;

    internal bool CanBecomeKey => !_isPopup;

    internal nint NSWindow => _window;

    internal nint NSView => _view;

    /// <summary>Gets the last mouse-down or mouse-dragged event of the view (a drag starts from it), retained.</summary>
    internal nint LastMouseEvent => _lastMouseEvent;

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (_window != 0)
            {
                nint pool = ObjC.PoolPush();
                ObjC.Send(_window, "setTitle:", ObjC.NSString(_title));
                ObjC.PoolPop(pool);
            }
        }
    }

    public PixelSize ClientSize => _size;

    public double Scale => _scale;

    public PixelPoint ScreenPosition => _position;

    public IPlatformSurface Surface => this;

    public IntPtr Handle => _handle;

    /// <summary>Gets the window's content view (<c>NSView</c>), for native child views such as WebView2's WKWebView.</summary>
    internal nint ContentView => _view;

    /// <summary>Gets the windows of the process (main thread).</summary>
    internal static MacWindow[] All() => [.. s_windows];

    /// <summary>Gets the window of an NSWindow, its delegate or its content view (main thread).</summary>
    internal static MacWindow? FromObject(nint obj) => s_objects.TryGetValue(obj, out MacWindow? window) ? window : null;

    private void Create(PlatformWindowOptions options)
    {
        double primaryHeight = _platform.MacScreens.PrimaryHeight;
        double width = Math.Max(1, options.Width);
        double height = Math.Max(1, options.Height);
        NSRect content = options.Position is { } position
            ? MacInput.FromTopLeft(position.X, position.Y, width, height, primaryHeight)
            : new NSRect(0, 0, width, height);

        bool utility = _utility;
        _style = MacWindowChrome.Style(_isPopup, _decorated, _transparent, options.Resizable, utility, chrome: false, systemButtons: true);
        nint cls = ObjC.Class(_isPopup || utility ? MacClasses.PanelClass : MacClasses.WindowClass);
        _window = ObjC.Send(ObjC.Send(cls, "alloc"), "initWithContentRect:styleMask:backing:defer:", content, _style.Mask, AppKit.NSBackingStoreBuffered, false);
        if (_window == 0)
        {
            throw new InvalidOperationException("WPF NT (macOS): the window could not be created.");
        }

        s_objects[_window] = this;
        s_windows.Add(this);
        ObjC.SendFlag(_window, "setReleasedWhenClosed:", false);
        _delegate = ObjC.New(MacClasses.WindowDelegateClass);
        s_objects[_delegate] = this;
        ObjC.Send(_window, "setDelegate:", _delegate);
        ObjC.Send(_window, "setTitle:", ObjC.NSString(_title));
        ObjC.SendFlag(_window, "setAcceptsMouseMovedEvents:", true);

        if (_isPopup)
        {
            ObjC.Send(_window, "setLevel:", PopupLevel(_role));
            ObjC.SendFlag(_window, "setHidesOnDeactivate:", false);
            ObjC.SendFlag(_window, "setHasShadow:", false);
            ObjC.Send(_window, "setCollectionBehavior:", (nint)AppKit.NSWindowCollectionBehaviorFullScreenAuxiliary);
        }
        else
        {
            if (_topmost)
            {
                ObjC.Send(_window, "setLevel:", AppKit.NSFloatingWindowLevel);
            }

            if (utility)
            {
                ObjC.SendFlag(_window, "setHidesOnDeactivate:", false);
            }

            ObjC.Send(_window, "setCollectionBehavior:", (nint)(_owner is null ? AppKit.NSWindowCollectionBehaviorFullScreenPrimary : AppKit.NSWindowCollectionBehaviorFullScreenAuxiliary));
            if (options.MinSize is { } min)
            {
                ObjC.Send(_window, "setContentMinSize:", new NSSize(Math.Max(1, min.Width), Math.Max(1, min.Height)));
            }

            if (options.MaxSize is { } max && !double.IsInfinity(max.Width) && !double.IsInfinity(max.Height))
            {
                ObjC.Send(_window, "setContentMaxSize:", new NSSize(Math.Min(100000, max.Width), Math.Min(100000, max.Height)));
            }
        }

        if (_transparent || _isPopup)
        {
            ObjC.SendFlag(_window, "setOpaque:", false);
            ObjC.Send(_window, "setBackgroundColor:", ObjC.Send(ObjC.Class("NSColor"), "clearColor"));
        }

        // The content view hosts a layer whose contents are the frames.
        _view = ObjC.Send(ObjC.Send(MacClasses.View, "alloc"), "initWithFrame:", new NSRect(0, 0, width, height));
        s_objects[_view] = this;
        _layer = ObjC.Retain(ObjC.Send(ObjC.Class("CALayer"), "layer"));
        ObjC.Send(_layer, "setContentsGravity:", ObjC.NSString("topLeft"));
        ObjC.SendFlag(_layer, "setGeometryFlipped:", false);
        ObjC.SendFlag(_layer, "setOpaque:", !_transparent && !_isPopup);
        if (!_transparent && !_isPopup)
        {
            nint white = ObjC.CGColorCreateSRGB(1, 1, 1, 1);
            ObjC.Send(_layer, "setBackgroundColor:", white);
            ObjC.CGColorRelease(white);
        }

        ObjC.Send(_view, "setLayer:", _layer);
        ObjC.SendFlag(_view, "setWantsLayer:", true);
        ObjC.Send(_window, "setContentView:", _view);

        nuint tracking = AppKit.NSTrackingMouseEnteredAndExited | AppKit.NSTrackingMouseMoved | AppKit.NSTrackingActiveAlways | AppKit.NSTrackingInVisibleRect | AppKit.NSTrackingEnabledDuringMouseDrag;
        nint area = ObjC.Send(ObjC.Send(ObjC.Class("NSTrackingArea"), "alloc"), "initWithRect:options:owner:userInfo:", default(NSRect), (nint)tracking, _view, 0);
        ObjC.Send(_view, "addTrackingArea:", area);
        ObjC.Release(area);

        if (!_isPopup)
        {
            ObjC.Send(_view, "registerForDraggedTypes:", MacPasteboard.DraggedTypes());
        }

        ObjC.Send(_window, "makeFirstResponder:", _view);
        if (options.Position is null && !_isPopup)
        {
            ObjC.Send(_window, "center");
        }

        UpdateMetrics();
        MacPlatform.Log($"window {_handle} created: popup={_isPopup} decorated={_decorated} size={_size} scale={_scale} at {_position}");
    }

    private static nint PopupLevel(PlatformWindowRole role) => AppKit.NSPopUpMenuWindowLevel + (role == PlatformWindowRole.ToolTip ? 1 : 0);

    // --- IPlatformWindow ---------------------------------------------------------------------------------------------

    public void Show(bool activate = true)
    {
        if (_closed)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            if (_isPopup)
            {
                ObjC.Send(_window, "orderFront:", 0);
            }
            else
            {
                if (_owner is { _closed: false } owner && !_visible)
                {
                    ObjC.Send(owner._window, "addChildWindow:ordered:", _window, AppKit.NSWindowAbove);
                }

                if (activate)
                {
                    ObjC.SendFlag(_platform.Application, "activateIgnoringOtherApps:", true);
                    ObjC.Send(_window, "makeKeyAndOrderFront:", 0);
                }
                else
                {
                    ObjC.Send(_window, "orderFront:", 0);
                }
            }

            _visible = true;
            ShowFrame();
            if (_pendingState is { } state)
            {
                _pendingState = null;
                SetState(state);
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    public void Hide()
    {
        if (_closed)
        {
            return;
        }

        _visible = false;
        if (_owner is { _closed: false } owner && !_isPopup)
        {
            ObjC.Send(owner._window, "removeChildWindow:", _window);
        }

        ObjC.Send(_window, "orderOut:", 0);
    }

    public void Resize(double width, double height)
    {
        if (_closed)
        {
            return;
        }

        // The top left stays where it is (Cocoa keeps the bottom left).
        NSRect frame = ObjC.SendRect(_window, "frame");
        NSRect content = ObjC.SendRect(_window, "contentRectForFrameRect:", frame);
        double top = content.Y + content.Height;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (Math.Abs(content.Width - width) < 0.01 && Math.Abs(content.Height - height) < 0.01)
        {
            return;
        }

        NSRect target = ObjC.SendRect(_window, "frameRectForContentRect:", new NSRect(content.X, top - height, width, height));
        ObjC.Send(_window, "setFrame:display:", target, true);
        if (UpdateMetrics(out bool resized, out _) && resized)
        {
            _client.OnResized(_size, _scale);
        }
    }

    public void Move(double x, double y)
    {
        if (_closed)
        {
            return;
        }

        NSRect frame = ObjC.SendRect(_window, "frame");
        NSRect content = ObjC.SendRect(_window, "contentRectForFrameRect:", frame);
        NSRect target = MacInput.FromTopLeft(x, y, content.Width, content.Height, _platform.MacScreens.PrimaryHeight);
        NSRect targetFrame = ObjC.SendRect(_window, "frameRectForContentRect:", target);
        if (Math.Abs(targetFrame.X - frame.X) < 0.01 && Math.Abs(targetFrame.Y - frame.Y) < 0.01)
        {
            return;
        }

        ObjC.Send(_window, "setFrameOrigin:", targetFrame.Origin);
        if (UpdateMetrics(out _, out bool moved) && moved)
        {
            _client.OnMoved(_position);
        }
    }

    /// <summary>
    /// AppKit sends the drags and the release of a press to the view that got the press (the system's implicit
    /// capture); WPF NT routes the input of other windows to the window with the capture itself.
    /// </summary>
    public void SetCapture(bool capture)
    {
    }

    public void SetCursor(PlatformCursor cursor)
    {
        _cursor = cursor;
        if (_pointerInside && !_closed)
        {
            MacCursors.Set(cursor);
        }
    }

    public void SetTextInputArea(PixelRect area, int cursorOffset)
    {
        _textInputArea = new PixelRect(area.X + cursorOffset, area.Y, Math.Max(1, area.Width - cursorOffset), Math.Max(1, area.Height));
    }

    public void SetEnabled(bool enabled) => _enabled = enabled;

    /// <summary>
    /// <c>Window.DragMove</c>: the window follows the pointer from the left mouse-down (or drag) event being handled until
    /// the button is released (<see cref="TrackMove"/>), and returns then, as Win32's move loop; WPF gets the release
    /// afterwards.
    /// </summary>
    public bool BeginMove()
    {
        nint e = _lastMouseEvent;
        if (_isPopup || _closed || e == 0)
        {
            return false;
        }

        nuint type = (nuint)ObjC.Send(e, "type");
        if (type is not (AppKit.NSEventTypeLeftMouseDown or AppKit.NSEventTypeLeftMouseDragged))
        {
            return false;
        }

        TrackMove(e);
        return true;
    }

    /// <summary>
    /// Moves the window with the pointer until the left button is released (Escape puts it back): a tracking loop of
    /// its own on AppKit's queue (left drags, the release and keys, in <c>NSEventTrackingRunLoopMode</c>), each drag
    /// moving the frame by as much as the pointer moved since <paramref name="press"/>
    /// (<see cref="MacWindowChrome.DragOrigin"/>). AppKit's <c>performWindowDragWithEvent:</c> hands the drag to the
    /// window server asynchronously instead, and in run 44643712108 the window ended up short of the pointer on one axis
    /// (a caption drag of 80,60 moved it 80,0; a DragMove of 110,70 moved it 50,70); the loop puts the window where the
    /// pointer is, synchronously, and <c>Window.DragMove</c> returns once the move is over, as on Win32.
    /// </summary>
    private void TrackMove(nint press)
    {
        nint nsEvent = ObjC.Class("NSEvent");
        if (((nuint)ObjC.Send(nsEvent, "pressedMouseButtons") & 1) == 0)
        {
            return;
        }

        // Where the press was on the screen: its place in the window, which has not moved yet.
        NSRect start = ObjC.SendRect(_window, "frame");
        NSPoint inWindow = ObjC.SendPoint(press, "locationInWindow");
        var startPointer = new NSPoint(start.X + inWindow.X, start.Y + inWindow.Y);
        MacPlatform.Log(FormattableString.Invariant($"window {_handle} move from {start.X:0},{start.Y:0} (pointer {startPointer.X:0},{startPointer.Y:0})"));
        const ulong Mask = (1UL << (int)AppKit.NSEventTypeLeftMouseDragged) | (1UL << (int)AppKit.NSEventTypeLeftMouseUp) | (1UL << (int)AppKit.NSEventTypeKeyDown);
        while (!_closed)
        {
            nint pool = ObjC.PoolPush();
            try
            {
                // A short wait, so a release the queue never gets (the application deactivated) ends the move too.
                nint e = _platform.NextEvent(Mask, ObjC.EventTrackingRunLoopMode, MacPlatform.DateFromNow(0.1), dequeue: true);
                if (e == 0)
                {
                    if (((nuint)ObjC.Send(nsEvent, "pressedMouseButtons") & 1) == 0)
                    {
                        break;
                    }

                    continue;
                }

                nuint type = (nuint)ObjC.Send(e, "type");
                if (type == AppKit.NSEventTypeKeyDown)
                {
                    // Escape: back where it was (as Win32's move loop); other keys wait for the release.
                    if ((ushort)ObjC.Send(e, "keyCode") == 53)
                    {
                        MoveFrameOrigin(start.Origin);
                        break;
                    }

                    continue;
                }

                NSPoint pointer = ObjC.SendPoint(nsEvent, "mouseLocation");
                MoveFrameOrigin(MacWindowChrome.DragOrigin(start.Origin, startPointer, pointer, start.Height, VisibleTop(pointer)));
                if (type == AppKit.NSEventTypeLeftMouseUp)
                {
                    break;
                }
            }
            finally
            {
                ObjC.PoolPop(pool);
            }
        }

        if (!_closed)
        {
            NSRect end = ObjC.SendRect(_window, "frame");
            MacPlatform.Log(FormattableString.Invariant($"window {_handle} moved to {end.X:0},{end.Y:0}"));
        }
    }

    // The top of the work area (below the menu bar) of the screen under a point (Cocoa coordinates); NaN off screen.
    private static double VisibleTop(NSPoint point)
    {
        foreach (nint screen in ObjC.ArrayItems(ObjC.Send(ObjC.Class("NSScreen"), "screens")))
        {
            NSRect frame = ObjC.SendRect(screen, "frame");
            if (point.X >= frame.X && point.X <= frame.X + frame.Width && point.Y >= frame.Y && point.Y <= frame.Y + frame.Height)
            {
                NSRect visible = ObjC.SendRect(screen, "visibleFrame");
                return visible.Y + visible.Height;
            }
        }

        return double.NaN;
    }

    private void MoveFrameOrigin(NSPoint origin)
    {
        NSRect frame = ObjC.SendRect(_window, "frame");
        if (Math.Abs(origin.X - frame.X) < 0.01 && Math.Abs(origin.Y - frame.Y) < 0.01)
        {
            return;
        }

        ObjC.Send(_window, "setFrameOrigin:", origin);
        if (UpdateMetrics(out _, out bool moved) && moved)
        {
            _client.OnMoved(_position);
        }
    }

    /// <summary>
    /// Custom chrome (<c>WindowChrome</c>, see <see cref="MacWindowChrome"/>): the window gets a full-size content view
    /// under a transparent title bar without its title, so WPF draws the whole window; the close, minimize and zoom
    /// buttons stay (centered in a taller caption) unless the chrome hides them. The client area keeps its size and
    /// position, as the WPF window's <c>Width</c> and <c>Height</c> are then the whole window. Null gives the title bar
    /// back. Rounded corners and the shadow stay AppKit's.
    /// </summary>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        if (_isPopup || _closed)
        {
            return false;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            RestoreWindowButtons();
            _chrome = chrome;
            MacWindowStyle style = MacWindowChrome.Style(false, _decorated, _transparent, _resizable, _utility, chrome is not null, chrome?.UseSystemCaptionButtons ?? true);
            if (style.Mask != _style.Mask || style.TransparentTitlebar != _style.TransparentTitlebar)
            {
                NSRect content = ObjC.SendRect(_window, "contentRectForFrameRect:", ObjC.SendRect(_window, "frame"));
                nuint fullScreen = (nuint)ObjC.Send(_window, "styleMask") & AppKit.NSWindowStyleMaskFullScreen;
                ObjC.Send(_window, "setStyleMask:", (nint)(style.Mask | fullScreen));
                ObjC.SendFlag(_window, "setTitlebarAppearsTransparent:", style.TransparentTitlebar);
                ObjC.Send(_window, "setTitleVisibility:", style.TransparentTitlebar ? 1 : 0); // NSWindowTitleHidden
                if (!_fullScreen)
                {
                    ObjC.Send(_window, "setFrame:display:", ObjC.SendRect(_window, "frameRectForContentRect:", content), true);
                }

                // A window that had no title bar gets the content view as first responder again.
                ObjC.Send(_window, "makeFirstResponder:", _view);
            }

            _style = style;
            foreach (nint button in WindowButtons())
            {
                ObjC.SendFlag(button, "setHidden:", style.HideButtons);
            }

            _buttonOrigins = null;
            LayoutWindowButtons();
            if (UpdateMetrics(out bool resized, out bool moved))
            {
                if (resized)
                {
                    _client.OnResized(_size, _scale);
                }

                if (moved)
                {
                    _client.OnMoved(_position);
                }
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        MacPlatform.Log(FormattableString.Invariant($"window {_handle} chrome: {(chrome is null ? "none" : "custom")} style=0x{_style.Mask:X} transparent-titlebar={_style.TransparentTitlebar} buttons-hidden={_style.HideButtons} caption={chrome?.CaptionHeight ?? 0} size={_size}"));
        return true;
    }

    /// <summary>
    /// A left press on a window with custom chrome: on what WPF reports as the caption AppKit drags the window, and a
    /// double click zooms, minimizes or does nothing as the system's setting says; elsewhere WPF gets the press.
    /// </summary>
    private bool ChromePress(nint e, double x, double y, int clicks)
    {
        if (_chrome is null || _isPopup)
        {
            return false;
        }

        PlatformHitTest hit = _client.HitTest(x, y);
        MacCaptionDoubleClick doubleClick = clicks >= 2 ? MacSystemSettings.CaptionDoubleClickAction() : MacCaptionDoubleClick.Zoom;
        MacChromePress press = MacWindowChrome.Press(hit, clicks, doubleClick, _resizable, _minimizable);
        MacPlatform.Log(FormattableString.Invariant($"window {_handle} chrome press at {x:0},{y:0} clicks={clicks}: {hit} -> {press}"));
        switch (press)
        {
            case MacChromePress.Drag:
                TrackMove(e);
                return true;
            case MacChromePress.Zoom:
                SetState(_state == PlatformWindowState.Maximized ? PlatformWindowState.Normal : PlatformWindowState.Maximized);
                return true;
            case MacChromePress.Minimize:
                SetState(PlatformWindowState.Minimized);
                return true;
            case MacChromePress.Ignore:
                return true;
            default:
                return false;
        }
    }

    // The close, minimize and zoom buttons (none for a borderless window).
    private List<nint> WindowButtons()
    {
        var buttons = new List<nint>(3);
        for (int kind = 0; kind < 3; kind++)
        {
            // NSWindowCloseButton, NSWindowMiniaturizeButton, NSWindowZoomButton.
            nint button = ObjC.Send(_window, "standardWindowButton:", (nint)kind);
            if (button != 0)
            {
                buttons.Add(button);
            }
        }

        return buttons;
    }

    /// <summary>
    /// Centers the close, minimize and zoom buttons in a caption taller than AppKit's title bar (the title bar's
    /// container view grows to the caption's height); AppKit lays them out again on resizes and full screen, so this
    /// runs after those.
    /// </summary>
    private void LayoutWindowButtons()
    {
        if (_chrome is not { } chrome || !_style.TransparentTitlebar || _style.HideButtons || _fullScreen || _closed)
        {
            return;
        }

        List<nint> buttons = WindowButtons();
        nint titlebar = buttons.Count == 3 ? ObjC.Send(buttons[0], "superview") : 0;
        nint container = titlebar == 0 ? 0 : ObjC.Send(titlebar, "superview");
        if (container == 0)
        {
            return;
        }

        if (_buttonOrigins is null)
        {
            ObjC.Send(_window, "layoutIfNeeded");
            _titlebarFrame = ObjC.SendRect(container, "frame");
            _titlebarHeight = _titlebarFrame.Height;
            if (_titlebarHeight <= 0)
            {
                return;
            }

            _buttonOrigins = [.. buttons.ConvertAll(b => ObjC.SendRect(b, "frame").Origin)];
        }

        double buttonHeight = ObjC.SendRect(buttons[0], "frame").Height;
        if (MacWindowChrome.ButtonLayout(_titlebarHeight, chrome.CaptionHeight, buttonHeight) is not { } layout)
        {
            RestoreWindowButtons();
            return;
        }

        NSRect window = ObjC.SendRect(_window, "frame");
        ObjC.Send(container, "setFrame:", new NSRect(_titlebarFrame.X, window.Height - layout.ContainerHeight, window.Width, layout.ContainerHeight));
        for (int i = 0; i < buttons.Count; i++)
        {
            ObjC.Send(buttons[i], "setFrameOrigin:", new NSPoint(_buttonOrigins[i].X + layout.XShift, layout.ButtonY));
        }

        _buttonsMoved = true;
    }

    // Puts the buttons and the title bar back where AppKit had them.
    private void RestoreWindowButtons()
    {
        if (!_buttonsMoved || _buttonOrigins is null || _closed)
        {
            return;
        }

        _buttonsMoved = false;
        List<nint> buttons = WindowButtons();
        nint titlebar = buttons.Count == 3 ? ObjC.Send(buttons[0], "superview") : 0;
        nint container = titlebar == 0 ? 0 : ObjC.Send(titlebar, "superview");
        if (container == 0)
        {
            return;
        }

        NSRect window = ObjC.SendRect(_window, "frame");
        ObjC.Send(container, "setFrame:", new NSRect(_titlebarFrame.X, window.Height - _titlebarHeight, window.Width, _titlebarHeight));
        for (int i = 0; i < buttons.Count && i < _buttonOrigins.Length; i++)
        {
            ObjC.Send(buttons[i], "setFrameOrigin:", _buttonOrigins[i]);
        }
    }

    public bool SetState(PlatformWindowState state)
    {
        if (_isPopup || _closed)
        {
            return false;
        }

        if (!_visible)
        {
            _pendingState = state;
            return true;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            bool miniaturized = ObjC.SendBool(_window, "isMiniaturized");
            switch (state)
            {
                case PlatformWindowState.Minimized:
                    if (!miniaturized)
                    {
                        ObjC.Send(_window, "miniaturize:", 0);
                    }

                    break;
                case PlatformWindowState.Maximized:
                    if (miniaturized)
                    {
                        ObjC.Send(_window, "deminiaturize:", 0);
                    }

                    if (_style.Titled)
                    {
                        if (!ObjC.SendBool(_window, "isZoomed"))
                        {
                            ObjC.Send(_window, "zoom:", 0);
                        }
                    }
                    else if (!_fullScreen)
                    {
                        // WindowStyle.None maximized covers the whole screen, as on Windows: full screen.
                        ObjC.Send(_window, "toggleFullScreen:", 0);
                    }

                    break;
                default:
                    if (miniaturized)
                    {
                        ObjC.Send(_window, "deminiaturize:", 0);
                    }
                    else if (_fullScreen)
                    {
                        ObjC.Send(_window, "toggleFullScreen:", 0);
                    }
                    else if (ObjC.SendBool(_window, "isZoomed"))
                    {
                        ObjC.Send(_window, "zoom:", 0);
                    }

                    break;
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        UpdateState();
        return true;
    }

    public void SetRole(PlatformWindowRole role)
    {
        _role = role;
        if (_isPopup && !_closed)
        {
            ObjC.Send(_window, "setLevel:", PopupLevel(role));
        }
    }

    /// <summary>Whole-window opacity: the NSWindow's <c>alphaValue</c> (frame, title bar and shadow included).</summary>
    public bool SetOpacity(double opacity)
    {
        if (_window == 0)
        {
            return false;
        }

        ObjC.SendDouble(_window, "setAlphaValue:", Math.Clamp(opacity, 0, 1));
        return true;
    }

    /// <summary>The frame of the NSWindow around its content view (title bar, borders), in device pixels.</summary>
    public PlatformFrameExtents? FrameExtents
    {
        get
        {
            if (_window == 0 || _closed)
            {
                return null;
            }

            NSRect frame = ObjC.SendRect(_window, "frame");
            NSRect content = ObjC.SendRect(_window, "contentRectForFrameRect:", frame);
            double s = _scale <= 0 ? 1.0 : _scale;
            return new PlatformFrameExtents(
                (int)Math.Round((content.X - frame.X) * s),
                (int)Math.Round((frame.Y + frame.Height - (content.Y + content.Height)) * s),
                (int)Math.Round((frame.X + frame.Width - (content.X + content.Width)) * s),
                (int)Math.Round((content.Y - frame.Y) * s));
        }
    }

    /// <summary>
    /// <c>FlashWindowEx</c>: <c>-[NSApplication requestUserAttention:]</c> (informational: the Dock icon bounces once)
    /// while the application is not active; stopping cancels the request.
    /// </summary>
    public bool RequestAttention(bool attention)
    {
        nint application = _platform.Application;
        if (application == 0)
        {
            return false;
        }

        if (attention)
        {
            const nint NSInformationalRequest = 10;
            _attentionRequest = ObjC.Send(application, "requestUserAttention:", NSInformationalRequest);
        }
        else if (_attentionRequest != 0)
        {
            ObjC.Send(application, "cancelUserAttentionRequest:", _attentionRequest);
            _attentionRequest = 0;
        }

        return true;
    }

    private nint _attentionRequest;

    /// <summary>The Dock icon: <c>Window.Icon</c> of a top-level window becomes the application's icon.</summary>
    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (_isPopup || width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            nint image = MacImages.CreateImage(pixels, width, height, width * 4, premultiplied: false);
            if (image == 0)
            {
                return;
            }

            nint nsImage = ObjC.Send(ObjC.Send(ObjC.Class("NSImage"), "alloc"), "initWithCGImage:size:", image, 0, 0);
            ObjC.CGImageRelease(image);
            ObjC.Send(_platform.Application, "setApplicationIconImage:", nsImage);
            ObjC.Release(nsImage);
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    public PlatformDragEffects? DoDragDrop(PlatformClipboardContent content, PlatformDragEffects allowedEffects, IPlatformDragSource source) =>
        _closed ? null : MacDragSource.Run(this, content, allowedEffects, source);

    public void EndComposition() => TextInput.Discard();

    /// <summary>Called by the renderer (any thread): copies the frame, shown on the main thread.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int row = width * 4;
        void* copy = NativeMemory.Alloc((nuint)(row * height));
        var target = new Span<byte>(copy, row * height);
        if (stride == row)
        {
            pixels[..(row * height)].CopyTo(target);
        }
        else
        {
            for (int y = 0; y < height; y++)
            {
                pixels.Slice(y * stride, row).CopyTo(target.Slice(y * row, row));
            }
        }

        lock (_frameLock)
        {
            if (_closed)
            {
                NativeMemory.Free(copy);
                return;
            }

            if (_frame != null)
            {
                NativeMemory.Free(_frame);
            }

            _frame = copy;
            _frameWidth = width;
            _frameHeight = height;
        }

        if (MacPlatform.IsMainThread)
        {
            ShowFrame();
        }
        else
        {
            _platform.FramePending(this);
        }
    }

    /// <inheritdoc/>
    public PresentResult Present(Bitmap frame)
    {
        // The contents of the layer stay under the picture of the GPU, and would show through transparent pixels.
        if (_transparent || _isPopup)
        {
            return PresentResult.InMemory;
        }

        lock (_gpuLock)
        {
            if (_closed)
            {
                return PresentResult.InMemory;
            }

            if (_metalLayer == 0)
            {
                if (!MacPlatform.IsMainThread)
                {
                    // The main thread makes the layer, when it shows this frame from memory.
                    _wantsMetalLayer = true;
                    return PresentResult.InMemory;
                }

                CreateMetalLayer();
                if (_metalLayer == 0)
                {
                    return PresentResult.InMemory;
                }
            }

            nint pool = ObjC.PoolPush();
            try
            {
                _presenter ??= WindowPresenter.ForMetalLayer(_metalLayer, opaque: true);
                nint transaction = ObjC.Class("CATransaction");
                ObjC.Send(transaction, "begin");
                ObjC.SendFlag(transaction, "setDisableActions:", true);
                ObjC.Send(_metalLayer, "setFrame:", new NSRect(0, 0, frame.Width / _scale, frame.Height / _scale));
                ObjC.SendDouble(_metalLayer, "setContentsScale:", _scale);
                PresentResult result = _presenter.TryPresent(frame);
                if (result == PresentResult.Shown && !_onGpu)
                {
                    // After the presenter, which sets the pixel format.
                    ObjC.Send(_metalLayer, "setColorspace:", ObjC.SrgbColorSpace);
                    ObjC.SendFlag(_metalLayer, "setHidden:", false);
                    _onGpu = true;
                }

                ObjC.Send(transaction, "commit");
                _presentWhenVisible = result == PresentResult.NotVisible;
                return result;
            }
            finally
            {
                ObjC.PoolPop(pool);
            }
        }
    }

    // On the main thread, under the lock.
    private void CreateMetalLayer()
    {
        _wantsMetalLayer = false;
        nint metalLayer = ObjC.Class("CAMetalLayer");
        if (metalLayer == 0 || _metalLayer != 0 || _layer == 0)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        _metalLayer = ObjC.Retain(ObjC.Send(metalLayer, "layer"));
        ObjC.Send(_metalLayer, "setContentsGravity:", ObjC.NSString("topLeft"));
        ObjC.SendFlag(_metalLayer, "setGeometryFlipped:", false);
        ObjC.SendFlag(_metalLayer, "setHidden:", true);

        // Below the layers of child views. In the window already now: the presenter finds out there whether it is visible.
        ObjC.Send(_layer, "insertSublayer:atIndex:", _metalLayer, 0);
        ObjC.PoolPop(pool);
    }

    /// <summary>Shows the latest frame as the layer's contents (main thread).</summary>
    internal void ShowFrame()
    {
        if (_wantsMetalLayer)
        {
            lock (_gpuLock)
            {
                if (!_closed)
                {
                    CreateMetalLayer();
                }
            }

            // A new frame for it.
            _client.OnExposed();
        }

        void* frame;
        int width, height;
        lock (_frameLock)
        {
            if (_closed || _frame == null)
            {
                return;
            }

            frame = _frame;
            width = _frameWidth;
            height = _frameHeight;
            _frame = null;
        }

        nint image = MacImages.CreateImageTakingMemory(frame, width, height, premultiplied: _transparent || _isPopup);
        if (image == 0)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            nint transaction = ObjC.Class("CATransaction");
            ObjC.Send(transaction, "begin");
            ObjC.SendFlag(transaction, "setDisableActions:", true);
            ObjC.SendDouble(_layer, "setContentsScale:", _scale);
            ObjC.Send(_layer, "setContents:", image);
            if (_onGpu)
            {
                ObjC.SendFlag(_metalLayer, "setHidden:", true);
                _onGpu = false;
            }

            ObjC.Send(transaction, "commit");
        }
        finally
        {
            ObjC.CGImageRelease(image);
            ObjC.PoolPop(pool);
        }
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            lock (_gpuLock)
            {
                _closed = true;
                _presenter?.Dispose();
                _presenter = null;
                if (_metalLayer != 0)
                {
                    ObjC.Send(_metalLayer, "removeFromSuperlayer");
                    ObjC.Release(_metalLayer);
                    _metalLayer = 0;
                }
            }

            if (_owner is { _closed: false } owner && !_isPopup)
            {
                ObjC.Send(owner._window, "removeChildWindow:", _window);
            }

            foreach (nint child in ObjC.ArrayItems(ObjC.Send(_window, "childWindows")))
            {
                ObjC.Send(_window, "removeChildWindow:", child);
            }

            ObjC.Send(_window, "setDelegate:", 0);
            ObjC.Send(_window, "orderOut:", 0);
            ObjC.Send(_window, "close");
            TextInput.Discard();
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        s_objects.Remove(_window);
        s_objects.Remove(_view);
        s_objects.Remove(_delegate);
        s_windows.Remove(this);
        lock (_frameLock)
        {
            if (_frame != null)
            {
                NativeMemory.Free(_frame);
                _frame = null;
            }
        }

        // Released when the loop's turn ends: AppKit may still be in a call on the window (its close button).
        ObjC.Release(_lastMouseEvent);
        ObjC.Autorelease(_layer);
        ObjC.Autorelease(_view);
        ObjC.Autorelease(_delegate);
        ObjC.Autorelease(_window);
        _lastMouseEvent = _layer = _view = _delegate = 0;
        MacPlatform.Log($"window {_handle} closed");
        _client.OnClosed();

        // AppKit gives the key status to another window of the application, or none: activate the owner.
        if (_owner is { _closed: false, _visible: true } o && !_isPopup)
        {
            ObjC.Send(o._window, "makeKeyAndOrderFront:", 0);
        }
    }

    /// <summary>The user (or Quit) asks the window to close: WPF decides (<c>Closing</c>).</summary>
    internal void RequestClose()
    {
        if (!_closed && _client.OnCloseRequested())
        {
            Dispose();
        }
    }

    // --- Window notifications ----------------------------------------------------------------------------------------

    internal void OnWindowNotification(string name)
    {
        if (_closed)
        {
            return;
        }

        switch (name)
        {
            case "windowWillClose:":
                Dispose();
                break;
            case "windowDidResize:":
            case "windowDidChangeBackingProperties:":
            case "windowDidChangeScreen:":
            case "windowDidEndLiveResize:":
            case "windowDidMove:":
            {
                if (UpdateMetrics(out bool resized, out bool moved))
                {
                    if (resized)
                    {
                        _client.OnResized(_size, _scale);
                    }

                    if (moved)
                    {
                        _client.OnMoved(_position);
                    }
                }

                UpdateState();
                LayoutWindowButtons();
                break;
            }

            case "windowDidBecomeKey:":
                if (!_active)
                {
                    _active = true;
                    _client.OnActivated(true);
                }

                break;
            case "windowDidResignKey:":
                if (_active)
                {
                    _active = false;
                    _client.OnActivated(false);
                }

                break;
            case "windowDidMiniaturize:":
            case "windowDidDeminiaturize:":
                UpdateState();
                if (name == "windowDidDeminiaturize:")
                {
                    _client.OnExposed();
                }

                break;
            case "windowDidEnterFullScreen:":
                _fullScreen = true;
                UpdateState();
                break;
            case "windowDidExitFullScreen:":
                _fullScreen = false;
                UpdateState();
                LayoutWindowButtons();
                break;
            case "windowDidChangeOcclusionState:":
            {
                // NSWindowOcclusionStateVisible = 1 << 1.
                bool visible = ((nuint)ObjC.Send(_window, "occlusionState") & 2) != 0;
                if (visible == _occluded)
                {
                    _occluded = !visible;
                    _client.OnVisibilityChanged(visible);
                }

                if (visible && _presentWhenVisible)
                {
                    _client.OnExposed();
                }

                break;
            }
        }
    }

    private void UpdateState()
    {
        if (_isPopup || _closed || !_visible)
        {
            return;
        }

        PlatformWindowState state = ObjC.SendBool(_window, "isMiniaturized") ? PlatformWindowState.Minimized
            : _fullScreen || (_style.Titled && ObjC.SendBool(_window, "isZoomed")) ? PlatformWindowState.Maximized
            : PlatformWindowState.Normal;
        if (state != _state)
        {
            _state = state;
            _client.OnStateChanged(state);
        }
    }

    private bool UpdateMetrics() => UpdateMetrics(out _, out _);

    // Reads the scale, the client size and position; returns whether one changed.
    private bool UpdateMetrics(out bool resized, out bool moved)
    {
        double scale = ObjC.SendDouble(_window, "backingScaleFactor");
        if (scale <= 0)
        {
            scale = 1;
        }

        NSRect content = ObjC.SendRect(_window, "contentRectForFrameRect:", ObjC.SendRect(_window, "frame"));
        var size = new PixelSize(Math.Max(1, (int)Math.Round(content.Width * scale)), Math.Max(1, (int)Math.Round(content.Height * scale)));
        PixelRect pixels = MacInput.ToPixels(content, _platform.MacScreens.PrimaryHeight, scale);
        var position = new PixelPoint(pixels.X, pixels.Y);
        resized = size != _size || scale != _scale;
        moved = position != _position;
        _size = size;
        _scale = scale;
        _position = position;
        if (resized && _layer != 0)
        {
            nint transaction = ObjC.Class("CATransaction");
            ObjC.Send(transaction, "begin");
            ObjC.SendFlag(transaction, "setDisableActions:", true);
            ObjC.SendDouble(_layer, "setContentsScale:", scale);
            ObjC.Send(transaction, "commit");
        }

        return resized || moved;
    }

    // --- View events -------------------------------------------------------------------------------------------------

    internal void OnViewEvent(string name, nint e)
    {
        if (_closed)
        {
            return;
        }

        switch (name)
        {
            case "mouseDown:":
            case "rightMouseDown:":
            case "otherMouseDown:":
                KeepMouseEvent(e);
                OnButton(e, down: true);
                break;
            case "mouseUp:":
            case "rightMouseUp:":
            case "otherMouseUp:":
                OnButton(e, down: false);
                break;
            case "mouseDragged:":
            case "rightMouseDragged:":
            case "otherMouseDragged:":
                KeepMouseEvent(e);
                OnMove(e);
                break;
            case "mouseMoved:":
                OnMove(e);
                break;
            case "mouseEntered:":
                _pointerInside = true;
                MacCursors.Set(_cursor);
                (double ex, double ey) = Location(e);
                _client.OnPointer(new PointerEvent(PointerEventKind.Enter, ex, ey, PointerButton.None, 0, 0, 0, Modifiers(e), Time(e)));
                break;
            case "mouseExited:":
                _pointerInside = false;
                _lastX = _lastY = double.NaN;
                MacCursors.Set(PlatformCursor.Arrow);
                (double lx, double ly) = Location(e);
                _client.OnPointer(new PointerEvent(PointerEventKind.Leave, lx, ly, PointerButton.None, 0, 0, 0, Modifiers(e), Time(e)));
                break;
            case "cursorUpdate:":
                MacCursors.Set(_cursor);
                break;
            case "scrollWheel:":
                OnScroll(e);
                break;
            case "magnifyWithEvent:":
                OnMagnify(e);
                break;
            case "keyDown:":
                OnKeyDown(e);
                break;
            case "keyUp:":
                if (!TextInput.HasMarkedText)
                {
                    _client.OnKey(KeyEvent(e, down: false));
                }

                break;
            case "flagsChanged:":
                OnFlagsChanged(e);
                break;
        }
    }

    private void KeepMouseEvent(nint e)
    {
        nint previous = _lastMouseEvent;
        _lastMouseEvent = ObjC.Retain(e);
        ObjC.Release(previous);
    }

    private void OnButton(nint e, bool down)
    {
        PointerButton button = MacInput.Button((long)ObjC.Send(e, "buttonNumber"));
        nuint flags = (nuint)ObjC.Send(e, "modifierFlags");

        // Control-click is the secondary click on the Mac.
        if (button == PointerButton.Left)
        {
            if (down)
            {
                _controlClick = (flags & AppKit.NSEventModifierFlagControl) != 0 && (flags & AppKit.NSEventModifierFlagCommand) == 0;
            }

            if (_controlClick)
            {
                button = PointerButton.Right;
                flags &= ~AppKit.NSEventModifierFlagControl;
            }
        }

        if (down && !_enabled)
        {
            // A window disabled by a modal dialog: the dialog comes to the front, as on Windows.
            ObjC.NSBeep();
            foreach (nint child in ObjC.ArrayItems(ObjC.Send(_window, "childWindows")))
            {
                if (FromObject(child) is { _isPopup: false, _closed: false } dialog)
                {
                    ObjC.Send(dialog._window, "makeKeyAndOrderFront:", 0);
                }
            }
        }

        (double x, double y) = Location(e);
        int clicks = down ? Math.Max(1, (int)ObjC.Send(e, "clickCount")) : 1;
        if (down && button == PointerButton.Left && _enabled && ChromePress(e, x, y, clicks))
        {
            return;
        }

        _client.OnPointer(new PointerEvent(down ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp, x, y, button, clicks, 0, 0, MacInput.Modifiers(flags), Time(e)));
    }

    private void OnMove(nint e)
    {
        (double x, double y) = Location(e);
        if (x == _lastX && y == _lastY)
        {
            return;
        }

        _lastX = x;
        _lastY = y;
        if (_pointerInside)
        {
            MacCursors.Set(_cursor);
        }

        _client.OnPointer(new PointerEvent(PointerEventKind.Move, x, y, PointerButton.None, 0, 0, 0, Modifiers(e), Time(e)));
    }

    private void OnScroll(nint e)
    {
        bool precise = ObjC.SendBool(e, "hasPreciseScrollingDeltas");
        (double dx, double dy) = MacInput.WheelNotches(ObjC.SendDouble(e, "scrollingDeltaX"), ObjC.SendDouble(e, "scrollingDeltaY"), precise);
        if (dx == 0 && dy == 0)
        {
            return;
        }

        (double x, double y) = Location(e);
        _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x, y, PointerButton.None, 0, dx, dy, Modifiers(e), Time(e)));
    }

    // Trackpad pinch: Control+wheel (WPF applications zoom with it), one notch per 10% of magnification.
    private void OnMagnify(nint e)
    {
        double magnification = ObjC.SendDouble(e, "magnification");
        if (magnification == 0)
        {
            return;
        }

        (double x, double y) = Location(e);
        _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x, y, PointerButton.None, 0, 0, magnification * 10, Modifiers(e) | KeyModifiers.Control, Time(e)));
    }

    private void OnKeyDown(nint e)
    {
        nuint flags = (nuint)ObjC.Send(e, "modifierFlags");
        bool composing = TextInput.HasMarkedText;
        MacPlatform.Log(FormattableString.Invariant($"window {_handle} key down {(ushort)ObjC.Send(e, "keyCode")} flags 0x{flags:X}"));

        // While the input method composes, keys are its own (Windows sends VK_PROCESSKEY).
        if (!composing)
        {
            _client.OnKey(KeyEvent(e, down: true));
        }

        if ((composing || MacInput.EntersText(flags)) && !_closed)
        {
            TextInput.BeginKey();
            ObjC.Send(_view, "interpretKeyEvents:", ObjC.NSArray([e]));
            TextInput.EndKey();
        }
    }

    private void OnFlagsChanged(nint e)
    {
        int keyCode = (ushort)ObjC.Send(e, "keyCode");
        nuint flags = (nuint)ObjC.Send(e, "modifierFlags");
        if (MacInput.ModifierKey(keyCode, flags) is { } key)
        {
            _client.OnKey(new KeyEvent(key.Down, key.VirtualKey, MacInput.ScanCode(keyCode), false, MacInput.Modifiers(flags), Time(e)));
        }
    }

    private static KeyEvent KeyEvent(nint e, bool down)
    {
        int keyCode = (ushort)ObjC.Send(e, "keyCode");
        string? characters = ObjC.ToManagedString(ObjC.Send(e, "charactersIgnoringModifiers"));
        int vk = MacInput.ToVirtualKey(keyCode, characters);
        bool repeat = down && ObjC.SendBool(e, "isARepeat");
        return new KeyEvent(down, vk, MacInput.ScanCode(keyCode), repeat, Modifiers(e), Time(e));
    }

    private static KeyModifiers Modifiers(nint e) => MacInput.Modifiers((nuint)ObjC.Send(e, "modifierFlags"));

    private static int Time(nint e) => (int)(long)(ObjC.SendDouble(e, "timestamp") * 1000);

    /// <summary>An event's position in the client area (device pixels from the top left).</summary>
    private (double X, double Y) Location(nint e)
    {
        NSPoint inWindow = ObjC.SendPoint(e, "locationInWindow");

        // Events of another window (a drag that left the window): through the screen.
        nint eventWindow = ObjC.Send(e, "window");
        if (eventWindow != 0 && eventWindow != _window)
        {
            NSRect screen = ObjC.SendRect(eventWindow, "convertRectToScreen:", new NSRect(inWindow.X, inWindow.Y, 0, 0));
            inWindow = ObjC.SendRect(_window, "convertRectFromScreen:", screen).Origin;
        }

        NSPoint local = ObjC.SendPoint(_view, "convertPoint:fromView:", inWindow, 0);
        NSRect bounds = ObjC.SendRect(_view, "bounds");
        return (local.X * _scale, (bounds.Height - local.Y) * _scale);
    }

    /// <summary>A point of a dragging info (window coordinates) in the client area (device pixels from the top left).</summary>
    internal (double X, double Y) WindowPointToClient(NSPoint inWindow)
    {
        NSPoint local = ObjC.SendPoint(_view, "convertPoint:fromView:", inWindow, 0);
        NSRect bounds = ObjC.SendRect(_view, "bounds");
        return (local.X * _scale, (bounds.Height - local.Y) * _scale);
    }

    /// <summary>The text input area on the screen (Cocoa coordinates), where input methods place their candidates.</summary>
    internal NSRect TextInputScreenRect()
    {
        if (_closed)
        {
            return default;
        }

        NSRect bounds = ObjC.SendRect(_view, "bounds");
        PixelRect area = _textInputArea;
        var inView = new NSRect(area.X / _scale, bounds.Height - ((area.Y + area.Height) / _scale), Math.Max(1, area.Width / _scale), Math.Max(1, area.Height / _scale));
        NSRect inWindow = ObjC.SendRect(_view, "convertRect:toView:", inView, 0);
        return ObjC.SendRect(_window, "convertRectToScreen:", inWindow);
    }

    // --- Drops (NSDraggingDestination) -------------------------------------------------------------------------------

    internal nuint OnDragging(FileDropEventKind kind, nint info)
    {
        if (_closed)
        {
            return AppKit.NSDragOperationNone;
        }

        nint pasteboard = ObjC.Send(info, "draggingPasteboard");
        long sequence = (long)ObjC.Send(info, "draggingSequenceNumber");
        if (kind == FileDropEventKind.Enter || _dragContent.Sequence != sequence || _dragContent.Content is null)
        {
            _dragContent = new FileDropContentCache(sequence, MacPasteboard.Read(pasteboard));
        }

        PlatformClipboardContent content = _dragContent.Content!;
        nuint mask = (nuint)ObjC.Send(info, "draggingSourceOperationMask");
        (double x, double y) = WindowPointToClient(ObjC.SendPoint(info, "draggingLocation"));
        KeyModifiers modifiers = MacInput.Modifiers((nuint)ObjC.Send(ObjC.Class("NSEvent"), "modifierFlags"));
        IReadOnlyList<string> files = content.Files ?? Array.Empty<string>();
        var e = new FileDropEvent(kind, x, y, files, modifiers, content.Text, MacInput.Effects(mask), content.IsEmpty ? null : content);
        PlatformDragEffects effect = _client.OnDragDrop(e);
        if (kind is FileDropEventKind.Leave or FileDropEventKind.Drop)
        {
            _dragContent = default;
        }

        MacPlatform.Log($"drag {kind} at {x:0},{y:0} mask={mask} files={files.Count} text={content.Text?.Length ?? -1}: {effect}");
        return kind == FileDropEventKind.Leave ? AppKit.NSDragOperationNone : MacInput.Operation(effect, mask);
    }

    private struct FileDropContentCache
    {
        public FileDropContentCache(long sequence, PlatformClipboardContent content)
        {
            Sequence = sequence;
            Content = content;
        }

        public long Sequence { get; }

        public PlatformClipboardContent? Content { get; }
    }
}
