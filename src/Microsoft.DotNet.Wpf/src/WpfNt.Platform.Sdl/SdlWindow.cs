// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Sdl;

/// <summary>An SDL window: frames are blitted to its window surface on the UI thread.</summary>
internal sealed unsafe class SdlWindow : IPlatformWindow, IPlatformSurface
{
    private static readonly IntPtr[] s_cursors = new IntPtr[12];

    private readonly SdlPlatform _platform;
    private readonly IPlatformWindowClient _client;
    private readonly object _frameLock = new();
    private IntPtr _window;
    private string _title;
    private byte[]? _frame;
    private int _frameWidth;
    private int _frameHeight;
    private bool _framePending;

    /// <summary>What changed in the frame since it was last shown (partial presentation).</summary>
    private readonly FrameDamage _damage = new();
    private PixelSize _size;
    private double _scale;
    private KeyModifiers _modifiers;
    private List<string>? _dropFiles;
    private string? _dropText;
    private bool _active;
    private bool _focusLostPending;
    private bool _composing;
    private readonly SdlWindow? _parent;
    private int _popupX;
    private int _popupY;
    private GCHandle _hitTestHandle;

    internal SdlWindow(SdlPlatform platform, PlatformWindowOptions options, IPlatformWindowClient client)
    {
        _platform = platform;
        _client = client;
        _title = options.Title;
        ulong flags = Sdl.WindowHidden | Sdl.WindowHighPixelDensity;
        if (options.Resizable && options.Kind == PlatformWindowKind.TopLevel)
        {
            flags |= Sdl.WindowResizable;
        }

        if (options.Kind == PlatformWindowKind.Popup)
        {
            flags |= Sdl.WindowBorderless | Sdl.WindowUtility;
        }

        // Popups are SDL popup windows (positioned relative to their parent); top-level windows only have an owner.
        _parent = options.Kind == PlatformWindowKind.Popup ? options.Owner as SdlWindow : null;
        int width = Math.Max(1, (int)Math.Round(options.Width));
        int height = Math.Max(1, (int)Math.Round(options.Height));
        if (options.Kind == PlatformWindowKind.Popup && _parent is not null)
        {
            // SDL popups are positioned relative to their parent window, in window coordinates.
            (double x, double y) = options.Position ?? (0, 0);
            PixelPoint parentOrigin = _parent.ScreenPosition;
            float density = _parent.PixelDensity;
            _popupX = (int)Math.Round(x - (parentOrigin.X / density));
            _popupY = (int)Math.Round(y - (parentOrigin.Y / density));
            _window = Sdl.CreatePopupWindow(_parent._window, _popupX, _popupY, width, height, Sdl.WindowPopupMenu | Sdl.WindowNotFocusable | Sdl.WindowHidden);
        }
        else
        {
            _window = Sdl.CreateWindow(options.Title, width, height, flags);
        }

        if (_window == IntPtr.Zero)
        {
            throw new InvalidOperationException("WPF NT: SDL_CreateWindow failed: " + Sdl.GetError());
        }

        if (_parent is null && options.Position is { } position)
        {
            Sdl.SetWindowPosition(_window, (int)Math.Round(position.X), (int)Math.Round(position.Y));
        }

        if (options.Kind == PlatformWindowKind.TopLevel && options.Owner is SdlWindow owner && owner._window != IntPtr.Zero)
        {
            // An owned window stays above its owner (SDL 3.2); older SDL versions just ignore it.
            try
            {
                Sdl.SetWindowParent(_window, owner._window);
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        Id = Sdl.GetWindowId(_window);
        UpdateMetrics();
        if (OperatingSystem.IsWindows())
        {
            // UI Automation of the window's WPF content (WM_GETOBJECT).
            Win32Accessibility.Attach(Sdl.GetWin32Handle(_window), client);
        }
    }

    internal uint Id { get; }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            Sdl.SetWindowTitle(_window, _title);
        }
    }

    /// <summary>
    /// Whole-window opacity (<c>SDL_SetWindowOpacity</c>; where the video driver cannot, false). The opacity is applied
    /// again once the window has its surface: SDL recreates the native window for its framebuffer on X11 (the first
    /// <c>SDL_GetWindowSurface</c>) without carrying the opacity over, so an opacity set before the window was shown
    /// (<c>Opacity="0.5"</c> in XAML) was lost.
    /// </summary>
    public bool SetOpacity(double opacity)
    {
        _opacity = (float)Math.Clamp(opacity, 0, 1);
        return _window != IntPtr.Zero && Sdl.SetWindowOpacity(_window, _opacity);
    }

    private float _opacity = 1;
    private bool _hasSurface;

    /// <summary>The window's borders (<c>SDL_GetWindowBordersSize</c>), where the video driver knows them.</summary>
    public PlatformFrameExtents? FrameExtents =>
        _window != IntPtr.Zero && Sdl.GetWindowBordersSize(_window, out int top, out int left, out int bottom, out int right)
            ? new PlatformFrameExtents((int)Math.Round(left * _scale), (int)Math.Round(top * _scale), (int)Math.Round(right * _scale), (int)Math.Round(bottom * _scale))
            : null;

    /// <summary><c>SDL_FlashWindow</c> until the window is focused, or cancels it.</summary>
    public bool RequestAttention(bool attention) =>
        _window != IntPtr.Zero && Sdl.FlashWindow(_window, attention ? 2 : 0); // SDL_FLASH_UNTIL_FOCUSED, SDL_FLASH_CANCEL

    public PixelSize ClientSize => _size;

    public double Scale => _scale;

    public IPlatformSurface Surface => this;

    public PixelPoint ScreenPosition
    {
        get
        {
            float density = PixelDensity;
            if (_parent is not null)
            {
                PixelPoint origin = _parent.ScreenPosition;
                return new PixelPoint(origin.X + (int)Math.Round(_popupX * density), origin.Y + (int)Math.Round(_popupY * density));
            }

            Sdl.GetWindowPosition(_window, out int x, out int y);
            return new PixelPoint((int)Math.Round(x * density), (int)Math.Round(y * density));
        }
    }

    public IntPtr Handle => (IntPtr)Id;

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

    public void Show(bool activate = true)
    {
        Sdl.ShowWindow(_window);
        if (activate && _parent is null)
        {
            Sdl.RaiseWindow(_window);
        }

        Sdl.StartTextInput(_window);
    }

    public void Hide() => Sdl.HideWindow(_window);

    public void Resize(double width, double height) =>
        Sdl.SetWindowSize(_window, Math.Max(1, (int)Math.Round(width)), Math.Max(1, (int)Math.Round(height)));

    public void Move(double x, double y)
    {
        if (_parent is not null)
        {
            PixelPoint parentOrigin = _parent.ScreenPosition;
            float density = _parent.PixelDensity;
            _popupX = (int)Math.Round(x - (parentOrigin.X / density));
            _popupY = (int)Math.Round(y - (parentOrigin.Y / density));
            Sdl.SetWindowPosition(_window, _popupX, _popupY);
            return;
        }

        Sdl.SetWindowPosition(_window, (int)Math.Round(x), (int)Math.Round(y));
    }

    public void SetCapture(bool capture) => Sdl.CaptureMouse(capture);

    public void SetTextInputArea(PixelRect area, int cursorOffset)
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        // SDL wants window coordinates.
        float density = PixelDensity;
        var rect = new Sdl.Rect
        {
            X = (int)Math.Floor(area.X / density),
            Y = (int)Math.Floor(area.Y / density),
            W = Math.Max(1, (int)Math.Ceiling(area.Width / density)),
            H = Math.Max(1, (int)Math.Ceiling(area.Height / density)),
        };
        Sdl.SetTextInputArea(_window, &rect, (int)Math.Round(cursorOffset / density));
    }

    public void EndComposition()
    {
        _composing = false;
        if (_window != IntPtr.Zero)
        {
            Sdl.ClearComposition(_window);
        }
    }

    public void SetCursor(PlatformCursor cursor)
    {
        if (cursor == PlatformCursor.None)
        {
            Sdl.HideCursor();
            return;
        }

        int id = cursor switch
        {
            PlatformCursor.IBeam => 1,
            PlatformCursor.Wait => 2,
            PlatformCursor.AppStarting => 4,
            PlatformCursor.Cross => 3,
            PlatformCursor.SizeNWSE => 5,
            PlatformCursor.SizeNESW => 6,
            PlatformCursor.SizeWE => 7,
            PlatformCursor.SizeNS => 8,
            PlatformCursor.SizeAll or PlatformCursor.ScrollAll or PlatformCursor.ScrollNS or PlatformCursor.ScrollWE => 9,
            PlatformCursor.No => 10,
            PlatformCursor.Hand => 11,
            _ => 0,
        };
        if (s_cursors[id] == IntPtr.Zero)
        {
            s_cursors[id] = Sdl.CreateSystemCursor(id);
        }

        Sdl.SetCursor(s_cursors[id]);
        Sdl.ShowCursor();
    }

    /// <summary>
    /// Custom chrome (<c>WindowChrome</c>): the window loses its decorations and SDL asks WPF what is under the pointer
    /// (<c>SDL_SetWindowHitTest</c>): the caption moves the window and the resize border resizes it, by the system.
    /// </summary>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        if (_parent is not null || _window == IntPtr.Zero)
        {
            return false;
        }

        if (chrome is null)
        {
            Sdl.SetWindowHitTest(_window, null, IntPtr.Zero);
            Sdl.SetWindowBordered(_window, true);
            if (_hitTestHandle.IsAllocated)
            {
                _hitTestHandle.Free();
            }

            return true;
        }

        if (!_hitTestHandle.IsAllocated)
        {
            _hitTestHandle = GCHandle.Alloc(this);
        }

        if (!Sdl.SetWindowHitTest(_window, &HitTestCallback, GCHandle.ToIntPtr(_hitTestHandle)))
        {
            return false;
        }

        Sdl.SetWindowBordered(_window, false);
        return true;
    }

    // SDL_HitTest: called by SDL on the UI thread (window coordinates).
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int HitTestCallback(IntPtr window, int* point, IntPtr data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is SdlWindow self && self._window != IntPtr.Zero)
            {
                float density = self.PixelDensity;
                return SdlHitTestResult(self._client.HitTest(point[0] * density, point[1] * density));
            }
        }
        catch (Exception)
        {
            // An exception must not unwind into SDL.
        }

        return 0;
    }

    /// <summary>The <c>SDL_HitTestResult</c> of a custom chrome hit test (pure logic).</summary>
    internal static int SdlHitTestResult(PlatformHitTest hit) => hit switch
    {
        PlatformHitTest.Caption => 1,
        PlatformHitTest.TopLeft => 2,
        PlatformHitTest.Top => 3,
        PlatformHitTest.TopRight => 4,
        PlatformHitTest.Right => 5,
        PlatformHitTest.BottomRight => 6,
        PlatformHitTest.Bottom => 7,
        PlatformHitTest.BottomLeft => 8,
        PlatformHitTest.Left => 9,
        _ => 0,
    };

    /// <summary>Called by the renderer (any thread): keeps a copy of the frame and wakes the UI thread to show it.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Called by the renderer (any thread): copies what changed in the frame and wakes the UI thread to show it
    /// (partial presentation: only the dirty rectangles are copied, blitted and updated).
    /// </summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        lock (_frameLock)
        {
            int length = width * 4 * height;
            if (_frame is null || _frame.Length < length)
            {
                _frame = new byte[length];
            }

            if (width != _frameWidth || height != _frameHeight)
            {
                dirty = ReadOnlySpan<PixelRect>.Empty;
            }

            FrameDamage.Copy(pixels, stride, _frame, width * 4, width, height, dirty);
            _damage.Add(dirty, width, height);
            _frameWidth = width;
            _frameHeight = height;
            _framePending = true;
        }

        if (Thread.CurrentThread == _platform.UiThread)
        {
            PresentPendingFrame();
        }
        else
        {
            Sdl.Event e = default;
            e.Type = _platform.WakeEventType;
            Sdl.PushEvent(&e);
        }
    }

    /// <summary>Delivers a pending focus loss unless the keyboard focus is on this window or one of its popups.</summary>
    internal void CompleteFocusChange()
    {
        if (!_focusLostPending || _window == IntPtr.Zero)
        {
            return;
        }

        _focusLostPending = false;
        IntPtr focus = Sdl.GetKeyboardFocus();
        for (SdlWindow? w = focus == IntPtr.Zero ? null : _platform.FindWindow(Sdl.GetWindowId(focus)); w is not null; w = w._parent)
        {
            if (w == this)
            {
                return;
            }
        }

        if (_active)
        {
            _active = false;
            _client.OnActivated(false);
        }
    }

    /// <summary>Blits the latest frame to the window (UI thread).</summary>
    internal void PresentPendingFrame()
    {
        lock (_frameLock)
        {
            if (!_framePending || _frame is null || _window == IntPtr.Zero)
            {
                return;
            }

            _framePending = false;
            Blit(_damage.IsAll ? null : _damage.Rects);
            _damage.Clear();
        }
    }

    // Blits the frame, or only the dirty rectangles of it, to the window surface and shows them (frame lock held).
    private void Blit(IReadOnlyList<PixelRect>? dirty = null)
    {
        Sdl.Surface* target = Sdl.GetWindowSurface(_window);
        if (target == null || _frame is null)
        {
            return;
        }

        if (!_hasSurface)
        {
            _hasSurface = true;
            if (_opacity < 1)
            {
                Sdl.SetWindowOpacity(_window, _opacity);
            }
        }

        fixed (byte* pixels = _frame)
        {
            Sdl.Surface* source = Sdl.CreateSurfaceFrom(_frameWidth, _frameHeight, Sdl.PixelFormatArgb8888, pixels, _frameWidth * 4);
            if (source == null)
            {
                return;
            }

            Sdl.SetSurfaceBlendMode(source, Sdl.BlendModeNone);
            if (dirty is null)
            {
                Sdl.BlitSurface(source, null, target, null);
            }
            else
            {
                foreach (PixelRect r in dirty)
                {
                    var rect = new Sdl.Rect { X = r.X, Y = r.Y, W = r.Width, H = r.Height };
                    var destination = rect;
                    Sdl.BlitSurface(source, &rect, target, &destination);
                }
            }

            Sdl.DestroySurface(source);
        }

        if (dirty is null)
        {
            Sdl.UpdateWindowSurface(_window);
            return;
        }

        if (dirty.Count == 0)
        {
            return;
        }

        Sdl.Rect* rects = stackalloc Sdl.Rect[dirty.Count];
        for (int i = 0; i < dirty.Count; i++)
        {
            rects[i] = new Sdl.Rect { X = dirty[i].X, Y = dirty[i].Y, W = dirty[i].Width, H = dirty[i].Height };
        }

        if (!Sdl.UpdateWindowSurfaceRects(_window, rects, dirty.Count))
        {
            Sdl.UpdateWindowSurface(_window);
        }
    }

    internal void HandleEvent(in Sdl.Event e)
    {
        int time = Environment.TickCount;
        switch (e.Type)
        {
            case Sdl.EventWindowResized:
            case Sdl.EventWindowPixelSizeChanged:
            case Sdl.EventWindowDisplayScaleChanged:
                if (UpdateMetrics())
                {
                    _client.OnResized(_size, _scale);
                }

                break;

            case Sdl.EventWindowMoved:
                _client.OnMoved(ScreenPosition);
                break;

            case Sdl.EventWindowExposed:
            case Sdl.EventWindowShown:
            case Sdl.EventWindowRestored:
                lock (_frameLock)
                {
                    if (_frame is not null)
                    {
                        Blit();
                    }
                }

                _client.OnExposed();
                break;

            case Sdl.EventWindowFocusGained:
                _focusLostPending = false;
                if (!_active)
                {
                    _active = true;
                    _client.OnActivated(true);
                }

                break;

            case Sdl.EventWindowFocusLost:
                // Decided after the event batch: focus that moves to this window's own popups is not a deactivation.
                _focusLostPending = true;
                break;

            case Sdl.EventWindowMouseEnter:
                _client.OnPointer(new PointerEvent(PointerEventKind.Enter, 0, 0, PointerButton.None, 0, 0, 0, _modifiers, time));
                break;

            case Sdl.EventWindowMouseLeave:
                _client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, _modifiers, time));
                break;

            case Sdl.EventWindowCloseRequested:
                if (_client.OnCloseRequested())
                {
                    Dispose();
                }

                break;

            case Sdl.EventMouseMotion:
                _client.OnPointer(new PointerEvent(PointerEventKind.Move, e.MotionX * PixelDensity, e.MotionY * PixelDensity, PointerButton.None, 0, 0, 0, _modifiers, time));
                break;

            case Sdl.EventMouseButtonDown:
            case Sdl.EventMouseButtonUp:
            {
                PointerButton button = e.Button switch
                {
                    1 => PointerButton.Left,
                    2 => PointerButton.Middle,
                    3 => PointerButton.Right,
                    4 => PointerButton.XButton1,
                    5 => PointerButton.XButton2,
                    _ => PointerButton.None,
                };
                var kind = e.Type == Sdl.EventMouseButtonDown ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp;
                _client.OnPointer(new PointerEvent(kind, e.ButtonX * PixelDensity, e.ButtonY * PixelDensity, button, e.Clicks, 0, 0, _modifiers, time));
                break;
            }

            case Sdl.EventMouseWheel:
            {
                float sign = e.WheelDirection == 1 ? -1 : 1;
                _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, e.WheelMouseX * PixelDensity, e.WheelMouseY * PixelDensity, PointerButton.None, 0, e.WheelX * sign, e.WheelY * sign, _modifiers, time));
                break;
            }

            case Sdl.EventKeyDown:
            case Sdl.EventKeyUp:
            {
                _modifiers = SdlKeys.Modifiers(e.Mod);
                int vk = SdlKeys.ToVirtualKey(e.Scancode);
                _client.OnKey(new KeyEvent(e.Type == Sdl.EventKeyDown, vk, e.Scancode, e.KeyRepeat != 0, _modifiers, time));
                break;
            }

            // System file drag and drop (SDL_EVENT_DROP_*). SDL 3.2 tells the files only at the drop (one DROP_FILE
            // each, then DROP_COMPLETE): it reads the data (X11: XConvertSelection of text/uri-list after XdndDrop;
            // Wayland: wl_data_offer.receive) only then, and it does not report the offered types while dragging.
            // DROP_BEGIN is sent with the first DROP_POSITION and has no coordinates (0, 0), so the drag enters on the
            // first POSITION (the drop target treats a first move as the enter); the drag events carry no names. Text
            // dragged from another application comes as DROP_TEXT before DROP_COMPLETE; a DROP_COMPLETE with neither
            // files nor text (XdndLeave, wl_data_device.leave) is the drag leaving.
            case Sdl.EventDropBegin:
                _dropFiles = new List<string>();
                _dropText = null;
                break;

            case Sdl.EventDropPosition:
                _dropFiles ??= new List<string>();
                _client.OnFileDrop(new FileDropEvent(FileDropEventKind.Over, e.DropX * PixelDensity, e.DropY * PixelDensity, Array.Empty<string>(), _modifiers));
                break;

            case Sdl.EventDropFile:
                if (Marshal.PtrToStringUTF8((IntPtr)e.DropData) is { Length: > 0 } path)
                {
                    (_dropFiles ??= new List<string>()).Add(path);
                }

                break;

            case Sdl.EventDropText:
                if (Marshal.PtrToStringUTF8((IntPtr)e.DropData) is { Length: > 0 } droppedText)
                {
                    _dropText = _dropText is null ? droppedText : _dropText + droppedText;
                }

                break;

            case Sdl.EventDropComplete:
            {
                List<string>? files = _dropFiles;
                string? dropped = _dropText;
                _dropFiles = null;
                _dropText = null;
                _client.OnFileDrop(files is { Count: > 0 } || dropped is not null
                    ? new FileDropEvent(FileDropEventKind.Drop, e.DropX * PixelDensity, e.DropY * PixelDensity, (IReadOnlyList<string>?)files ?? Array.Empty<string>(), _modifiers, dropped)
                    : new FileDropEvent(FileDropEventKind.Leave, 0, 0, Array.Empty<string>(), _modifiers));
                break;
            }

            case Sdl.EventTextInput:
            {
                string? text = Marshal.PtrToStringUTF8((IntPtr)e.Text);
                if (_composing)
                {
                    // The input method's result ends its composition.
                    _composing = false;
                    _client.OnComposition(CompositionEvent.Commit(text ?? string.Empty));
                }
                else if (!string.IsNullOrEmpty(text))
                {
                    _client.OnTextInput(text);
                }

                break;
            }

            // The input method's composition (preedit): its text, and the selected part (the clause being converted)
            // or the cursor, in characters. An empty text ends it: committed when its result is queued, else canceled.
            case Sdl.EventTextEditing:
            {
                string text = Marshal.PtrToStringUTF8((IntPtr)e.Text) ?? string.Empty;
                if (text.Length == 0)
                {
                    if (_composing && !TextInputQueued())
                    {
                        _composing = false;
                        _client.OnComposition(CompositionEvent.Cancel());
                    }

                    break;
                }

                if (!_composing)
                {
                    _composing = true;
                    _client.OnComposition(CompositionEvent.Start());
                }

                int start = e.EditStart < 0 ? -1 : CharsToUtf16(text, e.EditStart);
                int end = e.EditStart < 0 || e.EditLength <= 0 ? start : CharsToUtf16(text, e.EditStart + e.EditLength);
                List<CompositionClause>? clauses = null;
                if (start >= 0 && end > start)
                {
                    clauses = new List<CompositionClause>(3);
                    if (start > 0)
                    {
                        clauses.Add(new CompositionClause(0, start, CompositionClauseKind.Input));
                    }

                    clauses.Add(new CompositionClause(start, end - start, CompositionClauseKind.Target));
                    if (end < text.Length)
                    {
                        clauses.Add(new CompositionClause(end, text.Length - end, CompositionClauseKind.Input));
                    }
                }

                _client.OnComposition(CompositionEvent.Update(text, start, clauses));
                break;
            }
        }
    }

    // Whether the input method's result (SDL_EVENT_TEXT_INPUT) is queued after the end of its composition.
    private static bool TextInputQueued()
    {
        Sdl.Event queued;
        return Sdl.PeepEvents(&queued, 1, 1 /* SDL_PEEKEVENT */, Sdl.EventTextInput, Sdl.EventTextInput) > 0;
    }

    // A character (code point) index of SDL's editing events as a UTF-16 index.
    private static int CharsToUtf16(string text, int chars)
    {
        int index = 0;
        for (int i = 0; i < chars && index < text.Length; i++)
        {
            index += char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
        }

        return index;
    }

    /// <summary>Ratio of pixels to SDL window coordinates (mouse positions are in window coordinates).</summary>
    internal float PixelDensity => _window == IntPtr.Zero ? 1 : Math.Max(Sdl.GetWindowPixelDensity(_window), 0.01f);

    private bool UpdateMetrics()
    {
        Sdl.GetWindowSizeInPixels(_window, out int w, out int h);
        float scale = Sdl.GetWindowDisplayScale(_window);
        var size = new PixelSize(w, h);
        double newScale = scale > 0 ? scale : 1.0;
        bool changed = size != _size || newScale != _scale;
        _size = size;
        _scale = newScale;
        return changed;
    }

    public void Dispose()
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        _platform.Unregister(this);
        if (_hitTestHandle.IsAllocated)
        {
            Sdl.SetWindowHitTest(_window, null, IntPtr.Zero);
            _hitTestHandle.Free();
        }

        if (OperatingSystem.IsWindows())
        {
            Win32Accessibility.Detach(Sdl.GetWin32Handle(_window));
        }

        Sdl.DestroyWindow(_window);
        _window = IntPtr.Zero;
        _client.OnClosed();
    }
}
