// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Headless;

/// <summary>
/// Windows without a display, for tests: each window keeps the last frame WPF presented to it, and tests inject
/// pointer, key and text input that goes through WPF's whole input stack.
/// </summary>
public sealed class HeadlessWindowing : IWindowingPlatform
{
    private readonly List<HeadlessWindow> _windows = new();
    private int _nextHandle = 1;

    /// <summary>
    /// Gets or sets the scale (device pixels per logical unit) of the windows created from now on: 1.0 unless the
    /// <c>WPFNT_HEADLESS_SCALE</c> environment variable sets another (high-DPI measurements, docs/PERFORMANCE.md).
    /// </summary>
    public double Scale { get; set; } = DefaultScale();

    internal static double DefaultScale() =>
        double.TryParse(Environment.GetEnvironmentVariable("WPFNT_HEADLESS_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double scale) &&
        scale >= 0.5 && scale <= 8 ? scale : 1.0;

    /// <summary>Gets the open windows, oldest first.</summary>
    public IReadOnlyList<HeadlessWindow> Windows => _windows;

    /// <summary>
    /// Gets or sets the size (device pixels) of the application's surface. When set, the application's main window is
    /// that surface, as the page of a web application is (<see cref="IPlatformWindow.IsApplicationSurface"/>): it
    /// fills it, cannot be hidden, moved, resized or minimized, and only code closes it. Null (the default): the main
    /// window is a window like the others. Set it before the windows are created; for tests of the behaviour the
    /// browser backend has.
    /// </summary>
    public PixelSize? ApplicationSurface { get; set; }

    /// <summary>
    /// Gets or sets whether windows are kept on the screen (<see cref="IWindowingPlatform.KeepsWindowsOnScreen"/>), as
    /// the remote and browser backends do; for tests of that behaviour. False by default.
    /// </summary>
    public bool KeepsWindowsOnScreen { get; set; }

    /// <summary>Gets the topmost visible window (popups first, most recently shown first) containing a screen point.</summary>
    public HeadlessWindow? WindowAt(int screenX, int screenY)
    {
        foreach (bool popups in new[] { true, false })
        {
            for (int i = _windows.Count - 1; i >= 0; i--)
            {
                HeadlessWindow w = _windows[i];
                if (w.IsVisible && (w.Kind == PlatformWindowKind.Popup) == popups && w.Contains(screenX, screenY))
                {
                    return w;
                }
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        var window = new HeadlessWindow(this, options, client, (IntPtr)_nextHandle++);
        _windows.Add(window);
        return window;
    }

    internal void Remove(HeadlessWindow window) => _windows.Remove(window);

    internal void BringToFront(HeadlessWindow window)
    {
        _windows.Remove(window);
        _windows.Add(window);
    }
}

/// <summary>A headless window: a frame buffer and an input injector.</summary>
public sealed class HeadlessWindow : IPlatformWindow, IPlatformSurface
{
    private readonly HeadlessWindowing _owner;
    private readonly IPlatformWindowClient _client;
    private HeadlessWindow? _parent;
    private readonly object _frameLock = new();
    private byte[]? _frame;
    private int _frameWidth;
    private int _frameHeight;
    private PixelSize _size;
    private PixelPoint _position;
    private bool _disposed;
    private KeyModifiers _modifiers;
    private bool _applicationMain;
    private (double Width, double Height) _requested;

    internal HeadlessWindow(HeadlessWindowing owner, PlatformWindowOptions options, IPlatformWindowClient client, IntPtr handle)
    {
        _owner = owner;
        _client = client;
        Handle = handle;
        Kind = options.Kind;
        Title = options.Title;
        Decorated = options.Decorated;
        Minimizable = options.Minimizable;
        Topmost = options.Topmost;
        _parent = options.Owner as HeadlessWindow;
        _applicationMain = options.ApplicationMain && options.Kind == PlatformWindowKind.TopLevel;
        _requested = (options.Width, options.Height);
        Scale = owner.Scale;
        _size = new PixelSize(Math.Max(1, (int)Math.Round(options.Width * Scale)), Math.Max(1, (int)Math.Round(options.Height * Scale)));
        _position = options.Position is { } p ? new PixelPoint((int)Math.Round(p.X * Scale), (int)Math.Round(p.Y * Scale)) : new PixelPoint(0, 0);
    }

    /// <summary>Gets the kind of window.</summary>
    public PlatformWindowKind Kind { get; }

    /// <summary>Gets whether the window is shown.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Gets the number of frames presented so far.</summary>
    public int FrameCount { get; private set; }

    /// <summary>Gets what the UI thread captured when it committed the last frame presented (<see cref="CompositionFrames"/>; the tests).</summary>
    public object? FrameState { get; private set; }

    /// <inheritdoc/>
    public string Title { get; set; }

    /// <inheritdoc/>
    public PixelSize ClientSize => _size;

    /// <inheritdoc/>
    public double Scale { get; private set; } = 1.0;

    /// <inheritdoc/>
    public PixelPoint ScreenPosition => _position;

    /// <inheritdoc/>
    public IPlatformSurface Surface => this;

    /// <inheritdoc/>
    public IntPtr Handle { get; }

    /// <summary>Gets the cursor WPF last asked for.</summary>
    public PlatformCursor Cursor { get; private set; }

    /// <summary>Gets the owner window, or null.</summary>
    public HeadlessWindow? Owner => _parent;

    /// <summary>Gets whether the window was created with the system's decorations (<see cref="PlatformWindowOptions.Decorated"/>).</summary>
    public bool Decorated { get; }

    /// <summary>Gets whether the window can be minimized from its decorations (<see cref="PlatformWindowOptions.Minimizable"/>).</summary>
    public bool Minimizable { get; }

    /// <summary>Gets whether the window was created topmost.</summary>
    public bool Topmost { get; }

    /// <summary>Gets whether the window takes input (false while WPF NT disabled it for a modal dialog).</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Gets whether WPF holds the pointer capture on this window.</summary>
    public bool HasCapture { get; private set; }

    internal bool Contains(int x, int y) => x >= _position.X && y >= _position.Y && x < _position.X + _size.Width && y < _position.Y + _size.Height;

    /// <inheritdoc/>
    public void Show(bool activate = true)
    {
        IsVisible = true;
        _owner.BringToFront(this);
        if (IsApplicationSurface)
        {
            FillSurface();
        }

        _client.OnResized(_size, Scale);
        if (IsApplicationSurface)
        {
            _client.OnMoved(_position);
            _client.OnStateChanged(PlatformWindowState.Maximized);
        }

        if (activate && Kind == PlatformWindowKind.TopLevel)
        {
            _client.OnActivated(true);
        }
    }

    /// <inheritdoc/>
    public void Hide()
    {
        // The application's surface stays shown.
        if (!IsApplicationSurface)
        {
            IsVisible = false;
        }
    }

    /// <inheritdoc/>
    public bool IsApplicationSurface => _applicationMain && _owner.ApplicationSurface is not null && !_disposed;

    /// <inheritdoc/>
    public void SetApplicationMain(bool main)
    {
        if (Kind != PlatformWindowKind.TopLevel || main == _applicationMain)
        {
            return;
        }

        _applicationMain = main;
        if (_owner.ApplicationSurface is null || _disposed)
        {
            return;
        }

        if (main)
        {
            FillSurface();
            _client.OnResized(_size, Scale);
            _client.OnMoved(_position);
            _client.OnStateChanged(PlatformWindowState.Maximized);
        }
        else
        {
            // A window like the others again, at the size it asked for.
            _size = new PixelSize(Math.Max(1, (int)Math.Round(_requested.Width * Scale)), Math.Max(1, (int)Math.Round(_requested.Height * Scale)));
            _client.OnResized(_size, Scale);
            _client.OnStateChanged(PlatformWindowState.Normal);
        }
    }

    /// <inheritdoc/>
    public bool SetState(PlatformWindowState state) => IsApplicationSurface; // the surface stays as it is

    private void FillSurface()
    {
        if (_owner.ApplicationSurface is { } surface)
        {
            _size = surface;
            _position = default;
        }
    }

    /// <inheritdoc/>
    public void Resize(double width, double height)
    {
        _requested = (width, height);
        if (IsApplicationSurface)
        {
            return;
        }

        var size = new PixelSize(Math.Max(1, (int)Math.Round(width * Scale)), Math.Max(1, (int)Math.Round(height * Scale)));
        if (size != _size)
        {
            _size = size;
            _client.OnResized(_size, Scale);
        }
    }

    /// <inheritdoc/>
    public void Move(double x, double y)
    {
        if (IsApplicationSurface)
        {
            return;
        }

        var position = new PixelPoint((int)Math.Round(x * Scale), (int)Math.Round(y * Scale));
        if (position != _position)
        {
            _position = position;
            _client.OnMoved(_position);
        }
    }

    /// <summary>Resizes the client area as the user would (a resize drag), in device pixels.</summary>
    public void UserResize(int width, int height) => Resize(width / Scale, height / Scale);

    /// <summary>
    /// Changes the window's scale as a move to a monitor of another DPI does (Win32's <c>WM_DPICHANGED</c>): the client
    /// area keeps its logical size.
    /// </summary>
    public void ChangeScale(double scale)
    {
        double old = Scale;
        Scale = scale;
        _size = new PixelSize(Math.Max(1, (int)Math.Round(_size.Width * scale / old)), Math.Max(1, (int)Math.Round(_size.Height * scale / old)));
        _client.OnResized(_size, scale);
    }

    /// <summary>Moves the window as the user would (a title bar drag), in device pixels.</summary>
    public void UserMove(int x, int y) => Move(x / Scale, y / Scale);

    /// <summary>
    /// Changes the window's state as a window manager does for the user (the maximize button): the new bounds first,
    /// in device pixels, then the state.
    /// </summary>
    public void UserSetState(PlatformWindowState state, PixelRect bounds)
    {
        Move(bounds.X / Scale, bounds.Y / Scale);
        Resize(bounds.Width / Scale, bounds.Height / Scale);
        _client.OnStateChanged(state);
    }

    /// <inheritdoc/>
    public void SetCapture(bool capture) => HasCapture = capture;

    /// <inheritdoc/>
    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    /// <inheritdoc/>
    public void SetCursor(PlatformCursor cursor)
    {
        Cursor = cursor;
        CustomCursor = null;
    }

    /// <inheritdoc/>
    public void SetCursor(PlatformCursorImage cursor)
    {
        Cursor = PlatformCursor.Arrow;
        CustomCursor = cursor;
    }

    /// <summary>Gets the cursor file last set (<c>new Cursor(stream)</c>), or null for a standard cursor.</summary>
    public PlatformCursorImage? CustomCursor { get; private set; }

    /// <summary>Gets the window's custom chrome (<c>WindowChrome</c>), or null for the system's frame.</summary>
    public PlatformWindowChrome? Chrome { get; private set; }

    /// <summary>Gets the size of the icon last set (<c>Window.Icon</c>), or null.</summary>
    public (int Width, int Height)? IconSize { get; private set; }

    /// <inheritdoc/>
    public bool SetOwner(IPlatformWindow? owner)
    {
        if (Kind != PlatformWindowKind.TopLevel || ReferenceEquals(owner, this))
        {
            return false;
        }

        _parent = owner as HeadlessWindow;
        return true;
    }

    /// <inheritdoc/>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        Chrome = chrome;
        return Kind == PlatformWindowKind.TopLevel;
    }

    /// <inheritdoc/>
    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height) => IconSize = (width, height);

    /// <summary>Gets the window's opacity (<see cref="SetOpacity"/>), 1 until set.</summary>
    public double Opacity { get; private set; } = 1;

    /// <summary>Gets the opacities set so far, in order.</summary>
    public List<double> OpacityHistory { get; } = new();

    /// <inheritdoc/>
    public bool SetOpacity(double opacity)
    {
        Opacity = Math.Clamp(opacity, 0, 1);
        OpacityHistory.Add(Opacity);
        return true;
    }

    /// <summary>Asks what is under a client point of a window with custom chrome (as a platform's <c>WM_NCHITTEST</c>).</summary>
    public PlatformHitTest HitTest(double x, double y) => _client.HitTest(x, y);

    /// <summary>A touch screen event at a client point.</summary>
    public void Touch(TouchEventKind kind, int id, double x, double y, bool primary = true) =>
        _client.OnTouch(new TouchEvent(kind, id, x, y, primary, Environment.TickCount));

    /// <summary>A tap of one finger at a client point.</summary>
    public void Tap(double x, double y, int id = 1)
    {
        Touch(TouchEventKind.Down, id, x, y);
        Touch(TouchEventKind.Up, id, x, y);
    }

    /// <inheritdoc/>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <inheritdoc/>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        lock (_frameLock)
        {
            FrameState = CompositionFrames.Presenting;
            int length = width * 4 * height;
            if (_frame is null || _frameWidth != width || _frameHeight != height)
            {
                // A frame of another size: the buffer is kept while it holds it and is not more than twice too large
                // (a resize drag changes the size with every step), as the native surfaces keep theirs.
                if (_frame is null || _frame.Length < length || _frame.Length / 2 > length)
                {
                    _frame = new byte[_frame is null ? length : length + (length / 8)];
                }

                dirty = ReadOnlySpan<PixelRect>.Empty;
            }

            // Partial presentation keeps the rest of the last frame, as native surfaces do.
            FrameDamage.Copy(pixels, stride, _frame, width * 4, width, height, dirty);
            LastDirtyRects = dirty.ToArray();
            _frameWidth = width;
            _frameHeight = height;
            FrameCount++;
        }
    }

    /// <summary>Gets the dirty rectangles of the last frame presented (empty: it was presented whole).</summary>
    public PixelRect[] LastDirtyRects { get; private set; } = Array.Empty<PixelRect>();

    /// <summary>Returns a copy of the last presented frame (premultiplied BGRA, stride = width * 4), or null.</summary>
    public (byte[] Pixels, int Width, int Height)? GetFrame()
    {
        lock (_frameLock)
        {
            return _frame is null ? null : (_frame.AsSpan(0, _frameWidth * 4 * _frameHeight).ToArray(), _frameWidth, _frameHeight);
        }
    }

    /// <summary>Activates or deactivates the window (keyboard focus).</summary>
    public void Activate(bool active = true) => _client.OnActivated(active);

    /// <summary>Moves the pointer to a client point.</summary>
    public void MouseMove(double x, double y) => Pointer(PointerEventKind.Move, x, y, PointerButton.None, 0);

    /// <summary>Presses a button at a client point.</summary>
    public void MouseDown(double x, double y, PointerButton button = PointerButton.Left, int clickCount = 1) => Pointer(PointerEventKind.ButtonDown, x, y, button, clickCount);

    /// <summary>Releases a button at a client point.</summary>
    public void MouseUp(double x, double y, PointerButton button = PointerButton.Left) => Pointer(PointerEventKind.ButtonUp, x, y, button, 1);

    /// <summary>
    /// A pointer event at a client point with the timestamp a backend gives it (milliseconds, <see cref="Environment.TickCount"/>'s
    /// clock): WPF counts double clicks from these, as the touch-first backends' tests check.
    /// </summary>
    public void Pointer(PointerEventKind kind, double x, double y, PointerButton button, int clicks, int timestamp)
    {
        InputState.SetCursorPosition(_position.X + (int)Math.Round(x), _position.Y + (int)Math.Round(y));
        _client.OnPointer(new PointerEvent(kind, x, y, button, clicks, 0, 0, _modifiers, timestamp));
    }

    /// <summary>Moves to, presses and releases a button at a client point.</summary>
    public void Click(double x, double y, PointerButton button = PointerButton.Left)
    {
        MouseMove(x, y);
        MouseDown(x, y, button);
        MouseUp(x, y, button);
    }

    /// <summary>Double-clicks at a client point.</summary>
    public void DoubleClick(double x, double y)
    {
        Click(x, y);
        MouseDown(x, y, PointerButton.Left, 2);
        MouseUp(x, y);
    }

    /// <summary>
    /// Drags with the left button from one client point to another in <paramref name="steps"/> moves. When a handler starts
    /// <c>DragDrop.DoDragDrop</c> on the way, the rest of the moves and the release go to that drag, which has ended when
    /// this returns.
    /// </summary>
    public void Drag(double x0, double y0, double x1, double y1, int steps = 8)
    {
        SimulatedInput.Send(Events());

        IEnumerable<Action> Events()
        {
            yield return () => MouseMove(x0, y0);
            yield return () => MouseDown(x0, y0);
            for (int i = 1; i <= steps; i++)
            {
                double x = x0 + ((x1 - x0) * i / steps), y = y0 + ((y1 - y0) * i / steps);
                yield return () => MouseMove(x, y);
            }

            yield return () => MouseUp(x1, y1);
        }
    }

    /// <summary>Turns the wheel by <paramref name="notches"/> (positive: away from the user) at a client point.</summary>
    public void Wheel(double x, double y, double notches) =>
        _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x, y, PointerButton.None, 0, 0, notches, _modifiers, Environment.TickCount));

    /// <summary>Turns the wheel sideways by <paramref name="notches"/> (positive: to the right) at a client point.</summary>
    public void WheelSideways(double x, double y, double notches) =>
        _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x, y, PointerButton.None, 0, notches, 0, _modifiers, Environment.TickCount));

    /// <summary>The pointer leaves the window.</summary>
    public void MouseLeave() => _client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, _modifiers, Environment.TickCount));

    /// <summary>
    /// Presses a key and holds it (a Win32 virtual-key code); Shift, Control and Alt stay among the modifiers of the
    /// following events until <see cref="KeyUp"/>.
    /// </summary>
    public void KeyDown(int virtualKey)
    {
        _modifiers |= ModifierOf(virtualKey);
        _client.OnKey(new KeyEvent(true, virtualKey, 0, false, _modifiers, Environment.TickCount));
    }

    /// <summary>Releases a key pressed with <see cref="KeyDown"/>.</summary>
    public void KeyUp(int virtualKey)
    {
        _modifiers &= ~ModifierOf(virtualKey);
        _client.OnKey(new KeyEvent(false, virtualKey, 0, false, _modifiers, Environment.TickCount));
    }

    private static KeyModifiers ModifierOf(int virtualKey) => virtualKey switch
    {
        0x10 => KeyModifiers.Shift,
        0x11 => KeyModifiers.Control,
        0x12 => KeyModifiers.Alt,
        _ => KeyModifiers.None,
    };

    /// <summary>Presses (and releases) a key, as a Win32 virtual-key code, with modifiers held.</summary>
    public void Key(int virtualKey, KeyModifiers modifiers = KeyModifiers.None)
    {
        _modifiers = modifiers;
        foreach ((KeyModifiers flag, int vk) in s_modifierKeys)
        {
            if ((modifiers & flag) != 0)
            {
                _client.OnKey(new KeyEvent(true, vk, 0, false, modifiers, Environment.TickCount));
            }
        }

        _client.OnKey(new KeyEvent(true, virtualKey, 0, false, modifiers, Environment.TickCount));
        _client.OnKey(new KeyEvent(false, virtualKey, 0, false, modifiers, Environment.TickCount));
        foreach ((KeyModifiers flag, int vk) in s_modifierKeys.Reverse())
        {
            if ((modifiers & flag) != 0)
            {
                _client.OnKey(new KeyEvent(false, vk, 0, false, KeyModifiers.None, Environment.TickCount));
            }
        }

        _modifiers = KeyModifiers.None;
    }

    /// <summary>Types text (one text input event per character, after a key down/up of letters and digits).</summary>
    public void Type(string text)
    {
        foreach (char c in text)
        {
            int vk = char.IsLetter(c) ? char.ToUpperInvariant(c) : char.IsDigit(c) ? c : c == ' ' ? 0x20 : 0;
            if (vk != 0)
            {
                _client.OnKey(new KeyEvent(true, vk, 0, false, KeyModifiers.None, Environment.TickCount));
            }

            _client.OnTextInput(c.ToString());
            if (vk != 0)
            {
                _client.OnKey(new KeyEvent(false, vk, 0, false, KeyModifiers.None, Environment.TickCount));
            }
        }
    }

    /// <summary>Gets the area the application last gave the input method (<see cref="IPlatformWindow.SetTextInputArea"/>), or null.</summary>
    public PixelRect? TextInputArea { get; private set; }

    /// <summary>Gets the caret offset in <see cref="TextInputArea"/>.</summary>
    public int TextInputCursorOffset { get; private set; }

    /// <summary>Gets how often the application ended the input method's composition (<see cref="IPlatformWindow.EndComposition"/>).</summary>
    public int CompositionsEnded { get; private set; }

    /// <inheritdoc/>
    public void SetTextInputArea(PixelRect area, int cursorOffset)
    {
        TextInputArea = area;
        TextInputCursorOffset = cursorOffset;
    }

    /// <inheritdoc/>
    public void EndComposition() => CompositionsEnded++;

    /// <summary>Gets or sets the system frame around the client area (tests of the Win32 window rectangle); null by default.</summary>
    public PlatformFrameExtents? FrameExtents { get; set; }

    /// <summary>Gets whether the window asks for the user's attention (<see cref="IPlatformWindow.RequestAttention"/>).</summary>
    public bool DemandsAttention { get; private set; }

    /// <inheritdoc/>
    public bool RequestAttention(bool attention)
    {
        DemandsAttention = attention;
        return true;
    }

    /// <summary>A pen event at a client point (pressure 0 to 1; the eraser end; the barrel button).</summary>
    public void Pen(PenEventKind kind, double x, double y, double pressure = 0.5, bool eraser = false, bool barrel = false) =>
        _client.OnPen(new PenEvent(kind, x, y, pressure, eraser, barrel, 0, 0, Environment.TickCount));

    /// <summary>Draws a pen stroke from one client point to another with the given pressures at its ends.</summary>
    public void PenStroke(double x0, double y0, double x1, double y1, double pressure0 = 0.2, double pressure1 = 1.0, int steps = 16, bool eraser = false)
    {
        Pen(PenEventKind.Enter, x0, y0, 0, eraser);
        Pen(PenEventKind.Down, x0, y0, pressure0, eraser);
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            Pen(PenEventKind.Move, x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), pressure0 + ((pressure1 - pressure0) * t), eraser);
        }

        Pen(PenEventKind.Up, x1, y1, 0, eraser);
        Pen(PenEventKind.Leave, x1, y1, 0, eraser);
    }

    /// <summary>
    /// Gets the window's client (WPF's side of the window), for tests that drive a platform backend's logic against a
    /// headless window (the Android input method's text handling).
    /// </summary>
    public IPlatformWindowClient Client => _client;

    /// <summary>An input method starts a composition.</summary>
    public void StartComposition() => _client.OnComposition(CompositionEvent.Start());

    /// <summary>An input method sets the composition's text (with its caret and clauses).</summary>
    public void Compose(string text, int caret = -1, IReadOnlyList<CompositionClause>? clauses = null) => _client.OnComposition(CompositionEvent.Update(text, caret, clauses));

    /// <summary>An input method commits <paramref name="text"/> (ending the composition).</summary>
    public void CommitComposition(string text) => _client.OnComposition(CompositionEvent.Commit(text));

    /// <summary>An input method abandons the composition.</summary>
    public void CancelComposition() => _client.OnComposition(CompositionEvent.Cancel());

    /// <summary>
    /// Files dragged from the system enter the window at a client point; returns whether the target accepts them. As
    /// with SDL, the drag carries no file names (they are known only at the drop, <see cref="DropFiles"/>): the target
    /// sees <c>DataFormats.FileDrop</c> with an empty list.
    /// </summary>
    public bool DragFilesEnter(double x, double y, KeyModifiers modifiers = KeyModifiers.None)
        => _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Enter, x, y, Array.Empty<string>(), modifiers));

    /// <summary>The dragged files move over a client point; returns whether the target accepts them.</summary>
    public bool DragFilesOver(double x, double y, KeyModifiers modifiers = KeyModifiers.None)
        => _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Over, x, y, Array.Empty<string>(), modifiers));

    /// <summary>The dragged files leave the window (or the drag is canceled).</summary>
    public void DragFilesLeave() => _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, Array.Empty<string>(), KeyModifiers.None));

    /// <summary>
    /// Drags files from the system to a client point and drops them there (enter, a move over the point, drop), as a
    /// file manager does; returns whether the drop target accepted them.
    /// </summary>
    public bool DropFiles(double x, double y, params string[] files)
    {
        DragFilesEnter(x, y);
        DragFilesOver(x, y);
        return _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Drop, x, y, files, KeyModifiers.None));
    }

    /// <summary>
    /// Drags text from another application to a client point and drops it there (enter, a move over the point, drop);
    /// returns whether the drop target accepted it.
    /// </summary>
    public bool DropText(double x, double y, string text)
    {
        DragFilesEnter(x, y);
        DragFilesOver(x, y);
        return _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Drop, x, y, Array.Empty<string>(), KeyModifiers.None, text));
    }

    /// <summary>
    /// Asks, as a web page does when the user closes its tab (beforeunload), whether closing would be canceled:
    /// <c>Window.Closing</c> is raised and the window stays. False when a handler canceled.
    /// </summary>
    public bool QueryClose() => _client.OnCloseQuery();

    /// <summary>Asks to close the window as the user would (the close button).</summary>
    public bool RequestClose()
    {
        if (_client.OnCloseRequested())
        {
            Dispose();
            return true;
        }

        return false;
    }

    private static readonly (KeyModifiers Flag, int Vk)[] s_modifierKeys =
    {
        (KeyModifiers.Control, 0xA2),
        (KeyModifiers.Shift, 0xA0),
        (KeyModifiers.Alt, 0xA4),
    };

    private void Pointer(PointerEventKind kind, double x, double y, PointerButton button, int clicks)
    {
        InputState.SetCursorPosition(_position.X + (int)Math.Round(x), _position.Y + (int)Math.Round(y));
        _client.OnPointer(new PointerEvent(kind, x, y, button, clicks, 0, 0, _modifiers, Environment.TickCount));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsVisible = false;
        _owner.Remove(this);
        _client.OnClosed();
    }
}
