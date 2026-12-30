// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// Creates native windows (docs/PLAN.md, section 7.1). Replaces the Win32 calls of <c>HwndSource</c>,
/// <c>HwndWrapper</c>, <c>Window</c> and <c>Popup</c>.
/// </summary>
public interface IWindowingPlatform
{
    /// <summary>Creates a hidden window; <see cref="IPlatformWindow.Show"/> shows it.</summary>
    /// <remarks>Called on a dispatcher thread; the window's events are raised on that thread.</remarks>
    IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client);

    /// <summary>
    /// Gets whether windows created with <see cref="PlatformWindowOptions.Transparent"/> show their frames' alpha now
    /// (X11: a compositing manager runs). The default is false: frames are opaque.
    /// </summary>
    bool SupportsTransparency => false;

    /// <summary>
    /// Gets whether WPF NT keeps top-level windows on the screen (docs/REMOTE.md and docs/WASM.md, "Dialogs and other
    /// windows"): where the screen is a page that can be as small as a phone (the remote and browser backends), dialogs
    /// and other windows open centered on the work area, never larger than it (as far as their minimum size allows),
    /// with their caption on screen, and are fitted again when the screen changes its size. The default is false.
    /// </summary>
    bool KeepsWindowsOnScreen => false;

    /// <summary>
    /// Keeps the display awake (no screen blanking, screen saver or idle lock) while <paramref name="awake"/> is true:
    /// WPF NT asks for it while a <c>MediaPlayer</c> plays video (<see cref="Media.PlatformMedia.KeepDisplayAwake"/>
    /// counts the players). Called on any thread. The default ignores it; the Wayland backend puts an idle inhibitor
    /// (<c>zwp_idle_inhibit_manager_v1</c>) on a shown window.
    /// </summary>
    void SetKeepDisplayAwake(bool awake)
    {
    }
}

/// <summary>The kind of a native window.</summary>
public enum PlatformWindowKind
{
    /// <summary>A top-level application window with decorations.</summary>
    TopLevel,

    /// <summary>An undecorated window (popups, menus, tooltips).</summary>
    Popup,
}

/// <summary>Creation parameters of a native window. Sizes are in logical units (1/96 inch).</summary>
public sealed class PlatformWindowOptions
{
    /// <summary>Gets or sets the kind of window.</summary>
    public PlatformWindowKind Kind { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the client width, in logical units.</summary>
    public double Width { get; set; } = 640;

    /// <summary>Gets or sets the client height, in logical units.</summary>
    public double Height { get; set; } = 480;

    /// <summary>Gets or sets the position of the client area on the screen in logical units, or null to let the system choose.</summary>
    public (double X, double Y)? Position { get; set; }

    /// <summary>Gets or sets whether the user can resize the window.</summary>
    public bool Resizable { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the user can minimize a top-level window from its decorations (false for WPF's
    /// <c>ResizeMode.NoResize</c>, which has neither a minimize nor a maximize button). Platforms without the choice ignore it.
    /// </summary>
    public bool Minimizable { get; set; } = true;

    /// <summary>Gets or sets the owner window, or null.</summary>
    public IPlatformWindow? Owner { get; set; }

    /// <summary>
    /// Gets or sets whether a top-level window has the system's decorations (title bar and frame); false for WPF's
    /// <c>WindowStyle.None</c>. Platforms that cannot remove them ignore it.
    /// </summary>
    public bool Decorated { get; set; } = true;

    /// <summary>Gets or sets whether a top-level window stays above other applications' windows (<c>Window.Topmost</c>).</summary>
    public bool Topmost { get; set; }

    /// <summary>
    /// Gets or sets what the window is for (a dialog, a tool window, ...), which window managers use to place and
    /// decorate it. Popups get their role with <see cref="IPlatformWindow.SetRole"/> once their content is known.
    /// </summary>
    public PlatformWindowRole Role { get; set; }

    /// <summary>Gets or sets whether a top-level window is a modal dialog (<c>ShowDialog</c>) of its owner.</summary>
    public bool Modal { get; set; }

    /// <summary>Gets or sets the smallest client size the user can resize the window to (logical units), or null.</summary>
    public (double Width, double Height)? MinSize { get; set; }

    /// <summary>Gets or sets the largest client size the user can resize the window to (logical units), or null.</summary>
    public (double Width, double Height)? MaxSize { get; set; }

    /// <summary>
    /// Gets or sets whether the window shows the per-pixel alpha of its frames (WPF's <c>AllowsTransparency</c>, a
    /// transparent popup). Used when <see cref="IWindowingPlatform.SupportsTransparency"/> is true.
    /// </summary>
    public bool Transparent { get; set; }

    /// <summary>
    /// Gets or sets whether the window is the application's main window (<c>Application.MainWindow</c>) when it is
    /// created; <see cref="IPlatformWindow.SetApplicationMain"/> follows later changes. A platform whose application
    /// has one surface (a web page) shows the main window as that surface (<see cref="IPlatformWindow.IsApplicationSurface"/>).
    /// </summary>
    public bool ApplicationMain { get; set; }
}

/// <summary>What a native window is for, as window managers distinguish them (EWMH's window types).</summary>
public enum PlatformWindowRole
{
    /// <summary>An application window (or a popup of no particular kind).</summary>
    Normal,

    /// <summary>A dialog box (an owned window, or one shown with <c>ShowDialog</c>).</summary>
    Dialog,

    /// <summary>A tool window (<c>WindowStyle.ToolWindow</c>).</summary>
    Utility,

    /// <summary>A context menu.</summary>
    Menu,

    /// <summary>A menu dropped down from a menu bar, or a submenu.</summary>
    DropDownMenu,

    /// <summary>A tooltip.</summary>
    ToolTip,

    /// <summary>The drop-down list of a combo box.</summary>
    ComboBox,
}

/// <summary>The state of a top-level window, as WPF's <c>WindowState</c>.</summary>
public enum PlatformWindowState
{
    /// <summary>Restored.</summary>
    Normal,

    /// <summary>Minimized.</summary>
    Minimized,

    /// <summary>Maximized.</summary>
    Maximized,
}

/// <summary>A native window: a client area WPF draws into and that delivers input.</summary>
public interface IPlatformWindow : IDisposable
{
    /// <summary>Gets or sets the title.</summary>
    string Title { get; set; }

    /// <summary>Gets the client area size in device pixels.</summary>
    PixelSize ClientSize { get; }

    /// <summary>Gets the ratio of device pixels to logical units (1.0 at 96 DPI).</summary>
    double Scale { get; }

    /// <summary>Gets the position of the client area's origin on the screen, in device pixels.</summary>
    PixelPoint ScreenPosition { get; }

    /// <summary>Gets the surface WPF's renderer presents to.</summary>
    IPlatformSurface Surface { get; }

    /// <summary>Gets a handle identifying the window (for <c>HwndSource.Handle</c>-like uses), unique per process.</summary>
    IntPtr Handle { get; }

    /// <summary>Shows the window, optionally activating it.</summary>
    void Show(bool activate = true);

    /// <summary>Hides the window.</summary>
    void Hide();

    /// <summary>Resizes the client area (logical units).</summary>
    void Resize(double width, double height);

    /// <summary>Moves the client area (logical units, screen coordinates).</summary>
    void Move(double x, double y);

    /// <summary>Asks the system to capture the pointer for this window (or releases it).</summary>
    void SetCapture(bool capture);

    /// <summary>Sets the cursor shape.</summary>
    void SetCursor(PlatformCursor cursor);

    /// <summary>
    /// Sets a cursor loaded from a cursor file (<c>new Cursor(stream)</c>, <c>.cur</c> or animated <c>.ani</c>). The
    /// default shows the arrow.
    /// </summary>
    void SetCursor(PlatformCursorImage cursor) => SetCursor(PlatformCursor.Arrow);

    /// <summary>
    /// Gives a top-level window custom chrome (WPF's <c>WindowChrome</c>: the client area covers the title bar and
    /// frame, and <see cref="IPlatformWindowClient.HitTest"/> tells what is under the pointer), or the system's frame
    /// back (null). Returns false when the platform cannot (the default): the window keeps the system's frame.
    /// </summary>
    bool SetChrome(PlatformWindowChrome? chrome) => false;

    /// <summary>
    /// Changes the window's owner after it was created (<c>Window.Owner</c> set on a window that has its handle:
    /// docking libraries own their floating windows once they are loaded), or removes it (null): the window stays
    /// above its owner and is not listed on its own, as with <see cref="PlatformWindowOptions.Owner"/>. Returns false
    /// when the platform cannot (the default): the window keeps the owner it was created with.
    /// </summary>
    bool SetOwner(IPlatformWindow? owner) => false;

    /// <summary>
    /// Tells the input method where text is entered: <paramref name="area"/> is the caret or composition (device
    /// pixels, client area), <paramref name="cursorOffset"/> the caret's horizontal offset in it. Input methods place
    /// their candidate window next to it. The default ignores it.
    /// </summary>
    void SetTextInputArea(PixelRect area, int cursorOffset)
    {
    }

    /// <summary>
    /// Enables or disables the window's input, as Win32's <c>EnableWindow</c> (a window disabled by a modal dialog). WPF
    /// NT also filters the input of a disabled window itself; the default ignores it.
    /// </summary>
    void SetEnabled(bool enabled)
    {
    }

    /// <summary>
    /// Minimizes, maximizes or restores the window with the system's own window states; returns false when the platform
    /// has none (the default), and WPF NT then maximizes by moving the window over its screen's work area.
    /// </summary>
    bool SetState(PlatformWindowState state) => false;

    /// <summary>
    /// Moves the window with the pointer as a drag of its title bar does (<c>Window.DragMove</c>, called while the left
    /// button that went down in the window is still down): the system's move (Win32's move loop with snapping, the
    /// window manager's move, the macOS backend's own move tracking). Returns true when the move was taken over (on
    /// Win32 and macOS it is over when this returns), and the button's release is then the system's; false when the
    /// platform has no system move (the default): WPF NT then moves the window itself by the pointer's movement until
    /// the button is released.
    /// </summary>
    bool BeginMove() => false;

    /// <summary>
    /// Sets what the window is for (a popup's kind, known once its content is): called before the window is shown.
    /// The default ignores it.
    /// </summary>
    void SetRole(PlatformWindowRole role)
    {
    }

    /// <summary>
    /// Sets the window's icon (<c>Window.Icon</c>): 32-bit BGRA pixels, not premultiplied, top-down rows without
    /// padding. The default ignores it.
    /// </summary>
    void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
    }

    /// <summary>
    /// Drags content out of the window (<c>DragDrop.DoDragDrop</c>): runs the system's drag loop until the content is
    /// dropped or the drag is canceled, and returns the effect the drop target performed. The pointer button that
    /// started the drag is down. Returns null when the platform cannot drag (the default): WPF NT then drags inside
    /// the application only.
    /// </summary>
    PlatformDragEffects? DoDragDrop(PlatformClipboardContent content, PlatformDragEffects allowedEffects, IPlatformDragSource source) => null;

    /// <summary>
    /// Sets the opacity of the whole window, frame included (0 to 1; <c>Window.Opacity</c> of a window without
    /// <c>AllowsTransparency</c>, and Motion's window animations): Win32 layered window alpha, AppKit's
    /// <c>alphaValue</c>, <c>_NET_WM_WINDOW_OPACITY</c> on X11, <c>SDL_SetWindowOpacity</c>. Returns false when the
    /// platform cannot (the default, and on Android and iOS, whose windows fill the screen).
    /// </summary>
    bool SetOpacity(double opacity) => false;

    /// <summary>
    /// The application ended the input method's composition (focus moved, the caret was moved under it, the text was
    /// changed from code): its text stays as it is shown, and the input method must forget it. The default ignores it.
    /// </summary>
    void EndComposition()
    {
    }

    /// <summary>
    /// Gets the system frame's extents around the client area (device pixels), for Win32's window rectangle
    /// (<c>GetWindowRect</c>, docs/COMPATIBILITY.md): <c>_NET_FRAME_EXTENTS</c> on X11, the frame of an AppKit window,
    /// Win32's window rectangle, SDL's border sizes. Null when the platform does not know it (the default): the window
    /// rectangle is then the client rectangle.
    /// </summary>
    PlatformFrameExtents? FrameExtents => null;

    /// <summary>
    /// Asks the user to look at the window (<c>FlashWindowEx</c>) or stops asking (<paramref name="attention"/> false):
    /// <c>_NET_WM_STATE_DEMANDS_ATTENTION</c> on X11, <c>requestUserAttention</c> on macOS, <c>FlashWindowEx</c> on Win32,
    /// <c>SDL_FlashWindow</c>. Returns false when the platform cannot (the default).
    /// </summary>
    bool RequestAttention(bool attention) => false;

    /// <summary>
    /// Tells the window that it became, or no longer is, the application's main window (<c>Application.MainWindow</c>
    /// was assigned). Platforms that treat the main window as any other ignore it (the default).
    /// </summary>
    void SetApplicationMain(bool main)
    {
    }

    /// <summary>
    /// Gets whether the window is the application's surface on a platform that has one: the page of a web application
    /// (docs/WASM.md, "The main window is the page"). Such a window always fills the surface and has no frame; the
    /// platform ignores <see cref="Hide"/>, <see cref="Resize"/>, <see cref="Move"/> and state changes and reports
    /// <see cref="PlatformWindowState.Maximized"/>; the user cannot close it, only code can
    /// (<see cref="IDisposable.Dispose"/>). WPF keeps such a window visible and ignores the system commands for it.
    /// False on every other platform (the default).
    /// </summary>
    bool IsApplicationSurface => false;
}

/// <summary>The thickness of a window's system frame around its client area, in device pixels.</summary>
public readonly record struct PlatformFrameExtents(int Left, int Top, int Right, int Bottom);

/// <summary>
/// A hook that sees a window's native messages before the window handles them, as <c>HwndSource.AddHook</c>: set
/// <paramref name="handled"/> to keep the window from handling a message.
/// </summary>
public delegate IntPtr PlatformWindowMessageHook(int message, IntPtr wParam, IntPtr lParam, ref bool handled);

/// <summary>
/// A platform window that has Win32 window messages of its own (the native Windows backend): WPF NT passes them to
/// <c>HwndSource</c>'s hooks instead of synthesizing them (docs/COMPATIBILITY.md, "HwndSource").
/// </summary>
public interface IPlatformWindowMessages
{
    /// <summary>Gets or sets the hook that sees every message of the window first (null: none).</summary>
    PlatformWindowMessageHook? MessageHook { get; set; }
}

/// <summary>Receives a window's events, on the window's dispatcher thread.</summary>
public interface IPlatformWindowClient
{
    /// <summary>The client area changed size (device pixels) or scale.</summary>
    void OnResized(PixelSize size, double scale);

    /// <summary>
    /// Renders the window's content now and returns when the frame is presented: a live resize, where the system shows
    /// the window at its new size when the size message returns (Win32's sizing loop). The default does nothing (the
    /// frame follows asynchronously).
    /// </summary>
    void RenderNow()
    {
    }

    /// <summary>The client area moved on the screen (device pixels).</summary>
    void OnMoved(PixelPoint position);

    /// <summary>The window needs its content again (exposed or restored).</summary>
    void OnExposed();

    /// <summary>The window gained or lost activation (keyboard focus).</summary>
    void OnActivated(bool active);

    /// <summary>The user asked to close the window; return false to keep it open.</summary>
    bool OnCloseRequested();

    /// <summary>The window was destroyed.</summary>
    void OnClosed();

    /// <summary>A pointer event (positions in device pixels relative to the client area).</summary>
    void OnPointer(in PointerEvent e);

    /// <summary>A key went down or up.</summary>
    void OnKey(in KeyEvent e);

    /// <summary>Text was entered (after keyboard layout and input method processing).</summary>
    void OnTextInput(string text);

    /// <summary>
    /// A pen event: WPF's stylus events (WPF's pointer stylus stack, which WPF NT runs outside Win32) promoted to the
    /// mouse. The default reports it as the left mouse button (the barrel button as the right one).
    /// </summary>
    void OnPen(in PenEvent e)
    {
        PointerButton button = e.Barrel ? PointerButton.Right : PointerButton.Left;
        switch (e.Kind)
        {
            case PenEventKind.Down:
                OnPointer(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                OnPointer(new PointerEvent(PointerEventKind.ButtonDown, e.X, e.Y, button, 1, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
            case PenEventKind.Up:
                OnPointer(new PointerEvent(PointerEventKind.ButtonUp, e.X, e.Y, button, 1, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
            case PenEventKind.Leave:
                OnPointer(new PointerEvent(PointerEventKind.Leave, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
            default:
                OnPointer(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
        }
    }

    /// <summary>
    /// A touch screen event: WPF's touch events and manipulations, the primary finger promoted to the mouse when its
    /// touch is not handled. The default reports the primary finger as the left mouse button, and the others not.
    /// </summary>
    void OnTouch(in TouchEvent e)
    {
        if (!e.Primary)
        {
            return;
        }

        switch (e.Kind)
        {
            case TouchEventKind.Down:
                OnPointer(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                OnPointer(new PointerEvent(PointerEventKind.ButtonDown, e.X, e.Y, PointerButton.Left, 1, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
            case TouchEventKind.Move:
                OnPointer(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
            default:
                OnPointer(new PointerEvent(PointerEventKind.ButtonUp, e.X, e.Y, PointerButton.Left, 1, 0, 0, KeyModifiers.None, e.Timestamp));
                OnPointer(new PointerEvent(PointerEventKind.Leave, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp));
                break;
        }
    }

    /// <summary>
    /// Tells what is under a point (device pixels, client area) of a window with custom chrome
    /// (<see cref="IPlatformWindow.SetChrome"/>). The default is the client area.
    /// </summary>
    PlatformHitTest HitTest(double x, double y) => PlatformHitTest.Client;

    /// <summary>
    /// An input method composition event: WPF's composition events (<c>TextInputStart</c>, <c>TextInputUpdate</c>,
    /// <c>TextInput</c>) and, in text boxes, the composition shown underlined in place. The default enters committed
    /// text as text input and ignores the rest.
    /// </summary>
    void OnComposition(in CompositionEvent e)
    {
        if (e.Kind == CompositionEventKind.Commit && e.Text.Length > 0)
        {
            OnTextInput(e.Text);
        }
    }

    /// <summary>
    /// Files from the system are dragged over or dropped on the window (WPF's DragEnter, DragOver, DragLeave and
    /// Drop with <c>DataFormats.FileDrop</c>). Returns whether the element under the point accepts them (a drop
    /// effect other than None), for platforms that show it. The default ignores file drops.
    /// </summary>
    bool OnFileDrop(in FileDropEvent e) => false;

    /// <summary>
    /// As <see cref="OnFileDrop"/>, returning the effect the element under the point chose (None when it does not
    /// accept the drop), for platforms that tell it to the drag source (XDND). The default asks
    /// <see cref="OnFileDrop"/> and answers a copy.
    /// </summary>
    PlatformDragEffects OnDragDrop(in FileDropEvent e) => OnFileDrop(e) ? PlatformDragEffects.Copy : PlatformDragEffects.None;

    /// <summary>
    /// The user minimized, maximized or restored the window with the system's controls (platforms with window states,
    /// see <see cref="IPlatformWindow.SetState"/>). The default ignores it.
    /// </summary>
    void OnStateChanged(PlatformWindowState state)
    {
    }

    /// <summary>
    /// The platform is about to take the window away and can only ask whether to warn the user first (a web page
    /// that is being closed or left: <c>beforeunload</c>). WPF raises <c>Window.Closing</c>; false when a handler
    /// canceled it. The window is not closed by this call, whatever it returns.
    /// </summary>
    bool OnCloseQuery() => true;

    /// <summary>
    /// The window became visible on screen (true) or hidden (false), such as when a mobile application goes to the
    /// background: rendering stops while hidden and the window is rendered again when it is shown.
    /// </summary>
    void OnVisibilityChanged(bool visible)
    {
    }
}

/// <summary>A point in device pixels.</summary>
public readonly record struct PixelPoint(int X, int Y);

/// <summary>A size in device pixels.</summary>
public readonly record struct PixelSize(int Width, int Height);

/// <summary>The surface of a window: WPF's renderer presents complete frames to it.</summary>
public interface IPlatformSurface
{
    /// <summary>
    /// Presents a frame of 32-bit premultiplied BGRA pixels. May be called from the render thread; the surface copies
    /// what it needs before returning.
    /// </summary>
    void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride);

    /// <summary>
    /// Presents a frame that differs from the previous one presented to this surface only inside <paramref name="dirty"/>
    /// (dirty regions; empty: anywhere). <paramref name="pixels"/> still hold the whole frame, so a surface may copy and
    /// show only the dirty rectangles. The default presents the whole frame.
    /// </summary>
    void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty) => Present(pixels, width, height, stride);
}

/// <summary>
/// A surface that shows frames directly from the GPU, without a copy to memory, while System.Drawing.Managed's optional
/// GPU package holds their pixels there.
/// </summary>
public interface IPlatformGpuSurface : IPlatformSurface
{
    /// <summary>Shows a whole frame of the window's size, if its pixels are on the GPU. The renderer's thread calls it.</summary>
    /// <returns>
    /// What happened: after <see cref="System.Drawing.Imaging.PresentResult.InMemory"/> the frame is still to be presented
    /// as pixels, and completely when the one before it was shown from the GPU.
    /// </returns>
    System.Drawing.Imaging.PresentResult Present(System.Drawing.Bitmap frame);
}

/// <summary>The standard cursors.</summary>
public enum PlatformCursor
{
    /// <summary>The default arrow.</summary>
    Arrow,

    /// <summary>The text insertion beam.</summary>
    IBeam,

    /// <summary>Busy.</summary>
    Wait,

    /// <summary>A hand (links).</summary>
    Hand,

    /// <summary>Crosshair.</summary>
    Cross,

    /// <summary>Resize west-east.</summary>
    SizeWE,

    /// <summary>Resize north-south.</summary>
    SizeNS,

    /// <summary>Resize northwest-southeast.</summary>
    SizeNWSE,

    /// <summary>Resize northeast-southwest.</summary>
    SizeNESW,

    /// <summary>Move.</summary>
    SizeAll,

    /// <summary>Not allowed.</summary>
    No,

    /// <summary>No cursor.</summary>
    None,

    /// <summary>The arrow with a small busy sign (an application starting).</summary>
    AppStarting,

    /// <summary>The arrow with a question mark.</summary>
    Help,

    /// <summary>An arrow pointing up.</summary>
    UpArrow,

    /// <summary>A pen.</summary>
    Pen,

    /// <summary>Scrolling north-south (middle-button panning).</summary>
    ScrollNS,

    /// <summary>Scrolling west-east.</summary>
    ScrollWE,

    /// <summary>Scrolling in every direction.</summary>
    ScrollAll,

    /// <summary>Scrolling north.</summary>
    ScrollN,

    /// <summary>Scrolling south.</summary>
    ScrollS,

    /// <summary>Scrolling west.</summary>
    ScrollW,

    /// <summary>Scrolling east.</summary>
    ScrollE,

    /// <summary>Scrolling northwest.</summary>
    ScrollNW,

    /// <summary>Scrolling northeast.</summary>
    ScrollNE,

    /// <summary>Scrolling southwest.</summary>
    ScrollSW,

    /// <summary>Scrolling southeast.</summary>
    ScrollSE,

    /// <summary>The arrow with a CD (WPF's <c>Cursors.ArrowCD</c>).</summary>
    ArrowCD,
}
