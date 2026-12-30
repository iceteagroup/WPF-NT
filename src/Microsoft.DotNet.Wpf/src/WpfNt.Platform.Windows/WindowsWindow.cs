// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// A Win32 window hosting WPF content. Top-level windows are overlapped windows (owned by their owner's window, so
/// dialogs stay above it and modal dialogs disable it with <c>EnableWindow</c>); popups, menus and tooltips are
/// <c>WS_POPUP</c> windows that never activate (<c>WS_EX_NOACTIVATE</c>, <c>MA_NOACTIVATE</c>) and stay on top. The
/// process is per-monitor DPI aware (v2): sizes are scaled by the window's monitor and follow <c>WM_DPICHANGED</c>.
/// </summary>
/// <remarks>
/// Frames are copied into a 32-bit top-down DIB section (WPF's premultiplied BGRA is its memory layout) and shown with
/// <c>BitBlt</c>; popups and transparent windows (<c>AllowsTransparency</c>) are layered windows shown with
/// <c>UpdateLayeredWindow</c>, which keeps the frame's per-pixel alpha. The renderer presents from its own thread: the frame is copied under a lock and the window's thread is woken
/// with a posted message to show it.
/// </remarks>
internal sealed unsafe class WindowsWindow : NativeWindow, IPlatformWindow, IPlatformGpuSurface, IPlatformWindowMessages
{
    private const uint WM_PRESENT = Win32.WM_APP + 2;

    private static readonly bool s_traceTouch = Environment.GetEnvironmentVariable("WPFNT_TRACE_TOUCH") is not null;
        private static readonly IntPtr[] s_cursors = new IntPtr[(int)PlatformCursor.ArrowCD + 1];

    private readonly WindowsPlatform _platform;
    private readonly IPlatformWindowClient _client;
    private readonly bool _isPopup;

    /// <summary>Whether frames are shown with their per-pixel alpha (<c>UpdateLayeredWindow</c>): popups and transparent windows.</summary>
    private readonly bool _perPixelAlpha;
    private readonly int _threadId;
    private readonly IntPtr _handle;
    private readonly System.Threading.Lock _frameLock = new();
    private readonly ClickCounter _clicks = new();
    private readonly uint _style;
    private readonly uint _exStyle;
    private string _title;
    private uint _dpi = 96;
    private PixelSize _size;
    private IntPtr _bitmap;
    private void* _bits;

    /// <summary>What changed in the frame since it was last shown (partial presentation).</summary>
    private readonly FrameDamage _damage = new();
    private int _frameWidth;
    private int _frameHeight;

    // The DIB section's own size (top-level windows: at least the frame's, kept while a resize drag changes the frame
    // size with every step; popups and transparent windows: the frame's, as UpdateLayeredWindow takes it whole).
    private int _bitmapWidth;
    private int _bitmapHeight;
    private int _presentPosted;
    private IntPtr _cursor;
    private bool _tracking;
    private bool _active;
    private bool _visible;
    private bool _closed;

    /// <summary>Whether Windows' modal sizing loop runs (WM_ENTERSIZEMOVE to WM_EXITSIZEMOVE).</summary>
    private bool _sizing;

    /// <summary><c>WPFNT_WINDOWS_ASYNC_RESIZE=1</c>: a live resize renders its frames asynchronously (as before).</summary>
    private static readonly bool s_asyncResize = Environment.GetEnvironmentVariable("WPFNT_WINDOWS_ASYNC_RESIZE") == "1";

    /// <summary>Which steps of a live resize are rendered synchronously (<see cref="LiveResizePacer"/>).</summary>
    private readonly LiveResizePacer _resizePacer = new();
    private bool _composing;
    private bool _imeSuppressed;
    private char _highSurrogate;
    private PlatformWindowState _state;
    private PlatformWindowState? _pendingState;
    private PlatformWindowChrome? _chrome;
    private bool _ncTracking;
    private WindowIcon? _icon;
    private TsfTextStore? _tsf;
    private byte[]? _iconPixels;
    private int _iconWidth;
    private int _iconHeight;

    internal WindowsWindow(WindowsPlatform platform, PlatformWindowOptions options, IPlatformWindowClient client)
    {
        _platform = platform;
        _client = client;
        _title = options.Title ?? string.Empty;
        _isPopup = options.Kind == PlatformWindowKind.Popup;
        _perPixelAlpha = _isPopup || options.Transparent;
        _threadId = Environment.CurrentManagedThreadId;
        WindowsPlatform.EnsureThreadDpiAwareness();

        var owner = options.Owner as WindowsWindow;
        if (_isPopup)
        {
            _style = Win32.WS_POPUP | Win32.WS_CLIPCHILDREN;
            _exStyle = Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOPMOST | Win32.WS_EX_LAYERED;
        }
        else
        {
            _style = Styles(options.Decorated, options.Resizable, options.Minimizable);
            _exStyle = (options.Topmost ? Win32.WS_EX_TOPMOST : 0) | (_perPixelAlpha ? Win32.WS_EX_LAYERED : 0);
        }

        // The scale the window is created at: its owner's (popups are placed in their owner's device pixels), else
        // that of the monitor its logical position falls on.
        double scale = owner is not null ? owner.Scale : _platform.WindowsScreens.ScaleAt(options.Position);
        _dpi = (uint)Math.Round(scale * 96);
        int clientWidth = Math.Max(1, (int)Math.Round(options.Width * scale));
        int clientHeight = Math.Max(1, (int)Math.Round(options.Height * scale));
        Win32.RECT frame = Frame(clientWidth, clientHeight, _dpi);
        int x = Win32.CW_USEDEFAULT;
        int y = Win32.CW_USEDEFAULT;
        if (options.Position is { } position)
        {
            x = (int)Math.Round(position.X * scale) + frame.Left;
            y = (int)Math.Round(position.Y * scale) + frame.Top;
        }

        CreateHandle(_exStyle, _isPopup ? PopupClass : WindowClass, _title, _style, x, y, frame.Width, frame.Height, owner?.Hwnd ?? IntPtr.Zero);
        _handle = Hwnd;
        _cursor = Cursor(PlatformCursor.Arrow);

        // The window may have landed on a monitor with another scale than the one assumed (CW_USEDEFAULT, or a
        // position on the edge of two monitors): its client area keeps the asked logical size.
        uint dpi = Win32.GetDpiForWindow(Hwnd);
        if (dpi != 0 && dpi != _dpi)
        {
            double actual = dpi / 96.0;
            _dpi = dpi;
            frame = Frame(Math.Max(1, (int)Math.Round(options.Width * actual)), Math.Max(1, (int)Math.Round(options.Height * actual)), _dpi);
            Win32.SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, frame.Width, frame.Height, Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        }

        if (!_isPopup && _platform.ApplicationIcon(out IntPtr large, out IntPtr small))
        {
            Win32.SendMessage(Hwnd, Win32.WM_SETICON, Win32.ICON_BIG, large);
            Win32.SendMessage(Hwnd, Win32.WM_SETICON, Win32.ICON_SMALL, small);
        }

        if (!_isPopup)
        {
            _platform.DropTargets.Register(this);

            // Text input through TSF (IMM32's messages remain the fallback when TSF is not available).
            _tsf = TsfTextStore.Create(this);
        }

        UpdateMetrics();
    }

    internal IPlatformWindowClient Client => _client;

    internal bool IsPopup => _isPopup;

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (Hwnd != IntPtr.Zero)
            {
                Win32.SetWindowText(Hwnd, _title);
            }
        }
    }

    public PixelSize ClientSize => _size;

    public double Scale => _dpi / 96.0;

    public PixelPoint ScreenPosition
    {
        get
        {
            var origin = default(Win32.POINT);
            if (Hwnd != IntPtr.Zero)
            {
                Win32.ClientToScreen(Hwnd, ref origin);
            }

            return new PixelPoint(origin.X, origin.Y);
        }
    }

    public IPlatformSurface Surface => this;

    public IntPtr Handle => _handle;

    /// <summary>The window styles of a top-level window.</summary>
    internal static uint Styles(bool decorated, bool resizable, bool minimizable = true)
    {
        if (!decorated)
        {
            return Win32.WS_POPUP | Win32.WS_CLIPCHILDREN | Win32.WS_SYSMENU | Win32.WS_MINIMIZEBOX;
        }

        uint style = Win32.WS_OVERLAPPEDWINDOW | Win32.WS_CLIPCHILDREN;
        if (!resizable)
        {
            style &= ~(Win32.WS_THICKFRAME | Win32.WS_MAXIMIZEBOX);
        }

        // ResizeMode.NoResize: no minimize button either (Window.CreateSourceWindow's style).
        if (!minimizable)
        {
            style &= ~Win32.WS_MINIMIZEBOX;
        }

        return style;
    }

    public void Show(bool activate = true)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_isPopup)
        {
            Win32.ShowWindow(Hwnd, Win32.SW_SHOWNOACTIVATE);
            Win32.SetWindowPos(Hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
        else
        {
            PlatformWindowState? pending = _pendingState;
            _pendingState = null;
            int command = pending switch
            {
                PlatformWindowState.Maximized => Win32.SW_SHOWMAXIMIZED,
                PlatformWindowState.Minimized => Win32.SW_SHOWMINIMIZED,
                _ => _visible && Win32.IsIconic(Hwnd) ? Win32.SW_RESTORE : activate ? Win32.SW_SHOW : Win32.SW_SHOWNA,
            };
            Win32.ShowWindow(Hwnd, command);
            if (activate)
            {
                Win32.SetForegroundWindow(Hwnd);
            }
        }

        _visible = true;
        SetRendering(WindowsInput.IsRendered(true, Win32.IsIconic(Hwnd)));
        PresentFrame();
    }

    public void Hide()
    {
        _visible = false;
        if (Hwnd != IntPtr.Zero)
        {
            Win32.ShowWindow(Hwnd, Win32.SW_HIDE);
        }

        SetRendering(WindowsInput.IsRendered(false, false));
    }

    private bool _renderingStopped;

    // Stops rendering into a hidden or minimized window, and resumes it (IPlatformWindowClient.OnVisibilityChanged).
    private void SetRendering(bool rendering)
    {
        if (_renderingStopped == !rendering || Hwnd == IntPtr.Zero)
        {
            return;
        }

        _renderingStopped = !rendering;
        _client.OnVisibilityChanged(rendering);
    }

    public void Resize(double width, double height)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        int clientWidth = Math.Max(1, (int)Math.Round(width * Scale));
        int clientHeight = Math.Max(1, (int)Math.Round(height * Scale));
        if (clientWidth == _size.Width && clientHeight == _size.Height)
        {
            return;
        }

        Win32.RECT frame = Frame(clientWidth, clientHeight, _dpi);
        Win32.SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, frame.Width, frame.Height, Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
    }

    public void Move(double x, double y)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        // The client area's origin goes to (x, y): the frame's offset is measured (it differs between styles,
        // Windows versions and DPI).
        PixelPoint client = ScreenPosition;
        Win32.GetWindowRect(Hwnd, out Win32.RECT window);
        int targetX = (int)Math.Round(x * Scale);
        int targetY = (int)Math.Round(y * Scale);
        if (targetX == client.X && targetY == client.Y)
        {
            return;
        }

        Win32.SetWindowPos(Hwnd, IntPtr.Zero, targetX - (client.X - window.Left), targetY - (client.Y - window.Top), 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
    }

    public void SetCapture(bool capture)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        if (capture)
        {
            Win32.SetCapture(Hwnd);
        }
        else if (Win32.GetCapture() == Hwnd)
        {
            Win32.ReleaseCapture();
        }
    }

    public void SetCursor(PlatformCursor cursor)
    {
        _cursor = Cursor(cursor);
        if (Hwnd != IntPtr.Zero && _tracking)
        {
            Win32.SetCursor(_cursor);
        }
    }

    /// <inheritdoc/>
    public void SetCursor(PlatformCursorImage cursor)
    {
        IntPtr handle = WindowsIcons.Cursor(cursor);
        _cursor = handle != IntPtr.Zero ? handle : Cursor(PlatformCursor.Arrow);
        if (Hwnd != IntPtr.Zero && _tracking)
        {
            Win32.SetCursor(_cursor);
        }
    }

    /// <summary>
    /// Whole-window opacity: a popup or transparent window (already a layered window) blends its frames with the
    /// constant alpha; another top-level window becomes a layered window (<c>WS_EX_LAYERED</c>) with <c>SetLayeredWindowAttributes(LWA_ALPHA)</c>, and stops
    /// being one at full opacity again (DWM composes layered windows through a redirection surface).
    /// </summary>
    public bool SetOpacity(double opacity)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return false;
        }

        byte alpha = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        if (alpha == _alpha)
        {
            return true;
        }

        _alpha = alpha;
        if (_perPixelAlpha)
        {
            lock (_frameLock)
            {
                _damage.AddAll();
            }

            PresentFrame();
            return true;
        }

        long style = (long)Win32.GetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE);
        if (alpha < 255)
        {
            if (_onGpu)
            {
                // The next frame comes from memory (Present(Bitmap)).
                _client.OnExposed();
            }

            bool wasLayered = (style & Win32.WS_EX_LAYERED) != 0;
            if (!wasLayered)
            {
                Win32.SetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE, (IntPtr)(style | Win32.WS_EX_LAYERED));
            }

            bool set = Win32.SetLayeredWindowAttributes(Hwnd, 0, alpha, Win32.LWA_ALPHA);
            if (!wasLayered)
            {
                // The layered window gets a new redirection surface: client area and frame are painted again.
                Repaint();
            }

            return set;
        }

        if ((style & Win32.WS_EX_LAYERED) != 0)
        {
            // Opaque again: no longer layered. As the layered-window documentation says, the window is then painted again
            // with its frame (RDW_FRAME: the caption too; InvalidateRect would repaint the client area only).
            Win32.SetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE, (IntPtr)(style & ~(long)Win32.WS_EX_LAYERED));
            Repaint();
        }

        return true;
    }

    private void Repaint() => Win32.RedrawWindow(Hwnd, null, IntPtr.Zero, Win32.RDW_INVALIDATE | Win32.RDW_FRAME | Win32.RDW_ALLCHILDREN);

    private byte _alpha = 255;

    // Shows the frames that the GPU holds, over the bitmap (Present(Bitmap)). The renderer's thread uses it, the window's
    // thread ends it, under a lock that a message of the window never waits for.
    private readonly Lock _gpuLock = new();
    private WindowPresenter? _presenter;
    private volatile bool _onGpu;

    /// <summary>
    /// Sets the window's icon from <c>Window.Icon</c>: big and small icons (<c>WM_SETICON</c>) at the sizes of the
    /// window's DPI, made again when the DPI changes.
    /// </summary>
    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (_isPopup || Hwnd == IntPtr.Zero || width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return;
        }

        _iconPixels = pixels[..(width * height * 4)].ToArray();
        _iconWidth = width;
        _iconHeight = height;
        ApplyIcon();
    }

    private void ApplyIcon()
    {
        if (_iconPixels is null)
        {
            return;
        }

        WindowIcon icon = WindowIcon.Create(_iconPixels, _iconWidth, _iconHeight, _dpi);
        Win32.SendMessage(Hwnd, Win32.WM_SETICON, Win32.ICON_BIG, icon.Big);
        Win32.SendMessage(Hwnd, Win32.WM_SETICON, Win32.ICON_SMALL, icon.Small);
        _icon?.Dispose();
        _icon = icon;
    }

    /// <summary>
    /// Custom chrome (<c>WindowChrome</c>): the client area covers the frame (<c>WM_NCCALCSIZE</c>, less the resize border
    /// on <c>NonClientFrameEdges</c>), <c>WM_NCHITTEST</c> asks WPF, and the glass frame extends into the client area
    /// (<c>DwmExtendFrameIntoClientArea</c>). The client size stays as it was: the window's frame shrinks around it.
    /// </summary>
    public bool SetChrome(PlatformWindowChrome? chrome)
    {
        if (_isPopup || Hwnd == IntPtr.Zero)
        {
            return false;
        }

        PixelSize client = _size;
        PixelPoint origin = ScreenPosition;
        _chrome = chrome;
        var margins = default(Win32.MARGINS);
        if (chrome is not null && chrome.HasGlass)
        {
            (margins.Left, margins.Right, margins.Top, margins.Bottom) = WindowsInput.GlassMargins(chrome, Scale, ResizeBorderX, ResizeBorderY);
        }

        Win32.DwmExtendFrameIntoClientArea(Hwnd, &margins);
        Win32.SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, 0, 0, Win32.SWP_FRAMECHANGED | Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        if (!Win32.IsZoomed(Hwnd) && !Win32.IsIconic(Hwnd))
        {
            Win32.RECT frame = Frame(client.Width, client.Height, _dpi);
            Win32.SetWindowPos(Hwnd, IntPtr.Zero, origin.X + frame.Left, origin.Y + frame.Top, frame.Width, frame.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        }

        return true;
    }

    /// <summary>
    /// <c>Window.DragMove</c>: Windows' move loop, as a press on the caption starts it (WPF's <c>SC_MOUSEMOVE</c>,
    /// <c>SC_MOVE | HTCAPTION</c>): the window follows the pointer with snapping, snap layouts and Aero Shake until the
    /// button is released; the loop runs inside this call.
    /// </summary>
    public bool BeginMove()
    {
        if (_isPopup || Hwnd == IntPtr.Zero)
        {
            return false;
        }

        const int SC_MOUSEMOVE = 0xF012;
        Win32.ReleaseCapture();
        Win32.SendMessage(Hwnd, Win32.WM_SYSCOMMAND, (IntPtr)SC_MOUSEMOVE, IntPtr.Zero);
        return true;
    }

    // The resize border of the window's DPI (WindowResizeBorderThickness: the sizing frame and the padded border).
    private int ResizeBorderX => Win32.GetSystemMetricsForDpi(Win32.SM_CXSIZEFRAME, _dpi) + Win32.GetSystemMetricsForDpi(Win32.SM_CXPADDEDBORDER, _dpi);

    private int ResizeBorderY => Win32.GetSystemMetricsForDpi(Win32.SM_CYSIZEFRAME, _dpi) + Win32.GetSystemMetricsForDpi(Win32.SM_CXPADDEDBORDER, _dpi);

    public void SetEnabled(bool enabled)
    {
        if (Hwnd != IntPtr.Zero)
        {
            Win32.EnableWindow(Hwnd, enabled);
        }
    }

    public bool SetState(PlatformWindowState state)
    {
        if (_isPopup || Hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (!_visible)
        {
            // Applied when the window is shown (SW_SHOWMAXIMIZED, SW_SHOWMINIMIZED).
            _pendingState = state;
            return true;
        }

        if (state != CurrentState())
        {
            Win32.ShowWindow(Hwnd, state switch
            {
                PlatformWindowState.Maximized => Win32.SW_SHOWMAXIMIZED,
                PlatformWindowState.Minimized => Win32.SW_MINIMIZE,
                _ => Win32.SW_RESTORE,
            });
        }

        return true;
    }

    public void SetTextInputArea(PixelRect area, int cursorOffset)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        _tsf?.SetArea(new PixelRect(area.X + cursorOffset, area.Y, Math.Max(1, area.Width - cursorOffset), area.Height));

        IntPtr himc = Imm32.ImmGetContext(Hwnd);
        if (himc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var composition = new Imm32.COMPOSITIONFORM
            {
                DwStyle = Imm32.CFS_POINT,
                PtCurrentPos = new Win32.POINT { X = area.X + cursorOffset, Y = area.Y },
            };
            Imm32.ImmSetCompositionWindow(himc, &composition);

            // The candidate list goes below the text, and never over it.
            var candidate = new Imm32.CANDIDATEFORM
            {
                DwIndex = 0,
                DwStyle = Imm32.CFS_EXCLUDE,
                PtCurrentPos = new Win32.POINT { X = area.X + cursorOffset, Y = area.Y + area.Height },
                RcArea = new Win32.RECT { Left = area.X, Top = area.Y, Right = area.X + Math.Max(1, area.Width), Bottom = area.Y + Math.Max(1, area.Height) },
            };
            Imm32.ImmSetCandidateWindow(himc, &candidate);
        }
        finally
        {
            Imm32.ImmReleaseContext(Hwnd, himc);
        }
    }

    /// <inheritdoc/>
    public PlatformDragEffects? DoDragDrop(PlatformClipboardContent content, PlatformDragEffects allowedEffects, IPlatformDragSource source) =>
        Hwnd == IntPtr.Zero ? null : WindowsDragSource.Run(this, content, allowedEffects, source);

    public void EndComposition()
    {
        if (_tsf is { Composing: true })
        {
            _tsf.EndComposition();
            return;
        }

        if (!_composing || Hwnd == IntPtr.Zero)
        {
            _composing = false;
            return;
        }

        _composing = false;
        IntPtr himc = Imm32.ImmGetContext(Hwnd);
        if (himc == IntPtr.Zero)
        {
            return;
        }

        // The input method forgets the composition; what it sends meanwhile is not WPF's anymore.
        _imeSuppressed = true;
        try
        {
            Imm32.ImmNotifyIME(himc, Imm32.NI_COMPOSITIONSTR, Imm32.CPS_CANCEL, 0);
        }
        finally
        {
            _imeSuppressed = false;
            Imm32.ImmReleaseContext(Hwnd, himc);
        }
    }

    /// <summary>Called by the renderer (any thread): copies the frame and shows it on the window's thread.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Called by the renderer (any thread): copies what changed in the frame and shows it on the window's thread
    /// (partial presentation: only the dirty rectangles are copied and blitted).
    /// </summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        StopGpu();
        lock (_frameLock)
        {
            if (_closed)
            {
                return;
            }

            if (_bitmap == IntPtr.Zero || width != _frameWidth || height != _frameHeight)
            {
                // A top-level window keeps a DIB section that holds the frame and is not more than twice its area (a
                // resize drag: a new 8 MB section per step at 1920x1080 otherwise), with an eighth more room when a
                // new one is made for a larger frame; a layered window's (per-pixel alpha) is the frame's size.
                bool fits = _bitmap != IntPtr.Zero && width <= _bitmapWidth && height <= _bitmapHeight
                    && (long)_bitmapWidth * _bitmapHeight <= 2L * width * height;
                if (_perPixelAlpha || !fits)
                {
                    bool grow = !_perPixelAlpha && _bitmap != IntPtr.Zero;
                    FreeBitmap();
                    int bitmapWidth = grow ? width + (width / 8) : width;
                    int bitmapHeight = grow ? height + (height / 8) : height;
                    var header = new Win32.BITMAPINFOHEADER
                    {
                        BiSize = (uint)sizeof(Win32.BITMAPINFOHEADER),
                        BiWidth = bitmapWidth,
                        BiHeight = -bitmapHeight,
                        BiPlanes = 1,
                        BiBitCount = 32,
                    };
                    void* bits;
                    _bitmap = Win32.CreateDIBSection(IntPtr.Zero, &header, Win32.DIB_RGB_COLORS, &bits, IntPtr.Zero, 0);
                    if (_bitmap == IntPtr.Zero)
                    {
                        return;
                    }

                    _bits = bits;
                    _bitmapWidth = bitmapWidth;
                    _bitmapHeight = bitmapHeight;
                }

                _frameWidth = width;
                _frameHeight = height;
                dirty = ReadOnlySpan<PixelRect>.Empty;
            }

            FrameDamage.Copy(pixels, stride, new Span<byte>(_bits, _bitmapWidth * _bitmapHeight * 4), _bitmapWidth * 4, width, height, dirty);
            _damage.Add(dirty, width, height);
        }

        if (Environment.CurrentManagedThreadId == _threadId || (!_perPixelAlpha && !s_presentOnWindowThread))
        {
            // Opaque top-level windows are presented on the rendering thread itself (GDI draws into another thread's window):
            // the frame reaches the screen without waiting for the window's thread, which may be busy with the next
            // input's layout, or blocked in a live resize until the frame of the new size is shown (OnSize).
            PresentFrame();
        }
        else if (Interlocked.Exchange(ref _presentPosted, 1) == 0)
        {
            IntPtr hwnd = Hwnd;
            if (hwnd == IntPtr.Zero || !Win32.PostMessage(hwnd, WM_PRESENT, IntPtr.Zero, IntPtr.Zero))
            {
                Volatile.Write(ref _presentPosted, 0);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The picture is a DirectComposition visual over what GDI draws in the window. Layered windows (popups, and windows
    /// with an opacity) and a glass frame need the pixels in memory.
    /// </remarks>
    public PresentResult Present(Bitmap frame)
    {
        lock (_gpuLock)
        {
            if (_closed || Hwnd == IntPtr.Zero || _isPopup || _alpha < 255 || _chrome is { HasGlass: true })
            {
                return PresentResult.InMemory;
            }

            _presenter ??= WindowPresenter.ForWin32Window(Hwnd, opaque: true);
            PresentResult result = _presenter.TryPresent(frame);
            _onGpu |= result is PresentResult.Shown or PresentResult.NotVisible;
            return result;
        }
    }

    // The window shows its bitmap again, which the next frame fills completely.
    private void StopGpu()
    {
        lock (_gpuLock)
        {
            _onGpu = false;
            _presenter?.Dispose();
            _presenter = null;
        }
    }

    public void Dispose()
    {
        if (Hwnd != IntPtr.Zero)
        {
            Win32.DestroyWindow(Hwnd);
        }
    }

    protected override void OnDestroyed()
    {
        if (Win32.GetCapture() == Hwnd)
        {
            Win32.ReleaseCapture();
        }

        lock (_gpuLock)
        {
            _closed = true;
            _presenter?.Dispose();
            _presenter = null;
        }

        _platform.DropTargets.Revoke(this);
        _icon?.Dispose();
        _icon = null;
        _tsf?.Dispose();
        _tsf = null;
        lock (_frameLock)
        {
            _closed = true;
            FreeBitmap();
        }

        _client.OnClosed();
    }

    /// <summary>
    /// Gets or sets the hook that sees the window's messages first (<c>HwndSource.AddHook</c> of the window's source, as
    /// HwndSource calls its public hooks before it handles a message); WPF NT's own present message is not shown to it.
    /// </summary>
    public PlatformWindowMessageHook? MessageHook { get; set; }

    /// <summary>The frame around the client area: the window rectangle (<c>GetWindowRect</c>) less the client's.</summary>
    public PlatformFrameExtents? FrameExtents
    {
        get
        {
            if (Hwnd == IntPtr.Zero || !Win32.GetWindowRect(Hwnd, out Win32.RECT window) || !Win32.GetClientRect(Hwnd, out Win32.RECT client))
            {
                return null;
            }

            var origin = new Win32.POINT();
            if (!Win32.ClientToScreen(Hwnd, ref origin))
            {
                return null;
            }

            return new PlatformFrameExtents(origin.X - window.Left, origin.Y - window.Top, window.Right - (origin.X + client.Width), window.Bottom - (origin.Y + client.Height));
        }
    }

    /// <summary><c>FlashWindowEx</c>: the caption and taskbar button flash until the window comes to the foreground.</summary>
    public bool RequestAttention(bool attention)
    {
        if (Hwnd == IntPtr.Zero)
        {
            return false;
        }

        var info = new Win32.FLASHWINFO
        {
            CbSize = (uint)sizeof(Win32.FLASHWINFO),
            Hwnd = Hwnd,
            Flags = attention ? 3u | 0xCu : 0u, // FLASHW_ALL | FLASHW_TIMERNOFG, or FLASHW_STOP
        };
        Win32.FlashWindowEx(ref info);
        return true;
    }

    protected override IntPtr WndProc(uint message, IntPtr wParam, IntPtr lParam)
    {
        if (MessageHook is { } hook && message != WM_PRESENT)
        {
            bool handled = false;
            IntPtr result = hook((int)message, wParam, lParam, ref handled);
            if (handled)
            {
                return result;
            }
        }

        switch (message)
        {
            case WM_PRESENT:
                Volatile.Write(ref _presentPosted, 0);
                PresentFrame();
                return IntPtr.Zero;

            case Win32.WM_ERASEBKGND:
                return 1;

            case Win32.WM_PAINT:
                Paint();
                return IntPtr.Zero;

            case Win32.WM_SIZE:
                OnSize((int)(long)wParam);
                return IntPtr.Zero;

            case Win32.WM_ENTERSIZEMOVE:
                _sizing = true;
                _resizePacer.Begin();
                break;

            case Win32.WM_EXITSIZEMOVE:
                _sizing = false;
                if (!_isPopup && !s_asyncResize)
                {
                    // The last size of the drag, if its step was left to the asynchronous render: its frame now.
                    _resizePacer.End(RenderNow);
                }

                break;

            case Win32.WM_MOVE:
                if (!Win32.IsIconic(Hwnd))
                {
                    _client.OnMoved(ScreenPosition);
                }

                return IntPtr.Zero;

            case Win32.WM_DPICHANGED:
            {
                _dpi = (uint)Win32.LoWordUnsigned(wParam);
                Win32.RECT* suggested = (Win32.RECT*)lParam;
                Win32.SetWindowPos(Hwnd, IntPtr.Zero, suggested->Left, suggested->Top, suggested->Width, suggested->Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                ApplyIcon();
                if (_chrome is { HasGlass: true } chrome)
                {
                    var margins = default(Win32.MARGINS);
                    (margins.Left, margins.Right, margins.Top, margins.Bottom) = WindowsInput.GlassMargins(chrome, Scale, ResizeBorderX, ResizeBorderY);
                    Win32.DwmExtendFrameIntoClientArea(Hwnd, &margins);
                }

                if (UpdateMetrics())
                {
                    _client.OnResized(_size, Scale);
                }

                return IntPtr.Zero;
            }

            case Win32.WM_ACTIVATE:
            {
                bool active = Win32.LoWord(wParam) != Win32.WA_INACTIVE;
                if (active != _active)
                {
                    _active = active;
                    _client.OnActivated(active);
                }

                break;
            }

            case Win32.WM_ACTIVATEAPP:
                _platform.SetApplicationActive(wParam != IntPtr.Zero);
                break;

            case Win32.WM_MOUSEACTIVATE when _isPopup:
                return Win32.MA_NOACTIVATE;

            case Win32.WM_CLOSE:
                if (_client.OnCloseRequested())
                {
                    Dispose();
                }

                return IntPtr.Zero;

            case Win32.WM_NCCALCSIZE when _chrome is not null:
            {
                // The first rectangle of NCCALCSIZE_PARAMS (or the RECT itself) becomes the client area.
                Win32.RECT* rect = (Win32.RECT*)lParam;
                // Maximized, the window overhangs the monitor by its resize border: the client area is kept on the monitor.
                bool maximized = wParam != IntPtr.Zero && Win32.IsZoomed(Hwnd);
                (rect->Left, rect->Top, rect->Right, rect->Bottom) = WindowsInput.ChromeClientRect(rect->Left, rect->Top, rect->Right, rect->Bottom, _chrome.NonClientFrameEdges, ResizeBorderX, ResizeBorderY, maximized);
                return wParam != IntPtr.Zero ? Win32.WVR_REDRAW : IntPtr.Zero;
            }

            case Win32.WM_NCRBUTTONUP when _chrome is not null && (int)(long)wParam == WindowsInput.HTCAPTION:
                // As WindowChromeWorker: Windows does not show the window menu for a caption it does not draw.
                ShowSystemMenu(Win32.LoWord(lParam), Win32.HiWord(lParam));
                return IntPtr.Zero;

            case Win32.WM_NCACTIVATE when _chrome is not null:
                // lParam -1: Windows does not draw the caption over the client area.
                return Win32.DefWindowProc(Hwnd, message, wParam, new IntPtr(-1));

            case Win32.WM_NCHITTEST when _chrome is not null:
                return ChromeHitTest(wParam, lParam);

            case Win32.WM_NCMOUSEMOVE when _chrome is not null && (int)(long)wParam == WindowsInput.HTMAXBUTTON:
                OnNonClientMouse(PointerEventKind.Move, lParam);
                return Win32.DefWindowProc(Hwnd, message, wParam, lParam);

            case Win32.WM_NCLBUTTONDOWN when _chrome is not null && (int)(long)wParam == WindowsInput.HTMAXBUTTON:
            case Win32.WM_NCLBUTTONDBLCLK when _chrome is not null && (int)(long)wParam == WindowsInput.HTMAXBUTTON:
                // WPF's maximize button gets the click (Windows would maximize the window itself).
                OnNonClientMouse(PointerEventKind.ButtonDown, lParam);
                return IntPtr.Zero;

            case Win32.WM_NCLBUTTONUP when _chrome is not null && (int)(long)wParam == WindowsInput.HTMAXBUTTON:
                OnNonClientMouse(PointerEventKind.ButtonUp, lParam);
                return IntPtr.Zero;

            case Win32.WM_NCMOUSELEAVE:
                if (_ncTracking)
                {
                    _ncTracking = false;
                    if (!_tracking)
                    {
                        _client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, CurrentModifiers(), MessageTime()));
                    }
                }

                break;

            case Win32.WM_SETCURSOR when Win32.LoWord(lParam) == Win32.HTCLIENT && wParam == Hwnd:
                Win32.SetCursor(_cursor);
                return 1;

            case Win32.WM_MOUSEMOVE:
                OnMouseMove(lParam);
                return IntPtr.Zero;

            case Win32.WM_MOUSELEAVE:
                _tracking = false;
                if (_ncTracking)
                {
                    // Into WPF's maximize button, which is outside the client area for Windows.
                    return IntPtr.Zero;
                }

                _client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, CurrentModifiers(), MessageTime()));
                return IntPtr.Zero;

            case Win32.WM_LBUTTONDOWN:
            case Win32.WM_LBUTTONDBLCLK:
                OnButton(PointerButton.Left, true, lParam);
                return IntPtr.Zero;
            case Win32.WM_LBUTTONUP:
                OnButton(PointerButton.Left, false, lParam);
                return IntPtr.Zero;
            case Win32.WM_RBUTTONDOWN:
            case Win32.WM_RBUTTONDBLCLK:
                OnButton(PointerButton.Right, true, lParam);
                return IntPtr.Zero;
            case Win32.WM_RBUTTONUP:
                OnButton(PointerButton.Right, false, lParam);
                return IntPtr.Zero;
            case Win32.WM_MBUTTONDOWN:
            case Win32.WM_MBUTTONDBLCLK:
                OnButton(PointerButton.Middle, true, lParam);
                return IntPtr.Zero;
            case Win32.WM_MBUTTONUP:
                OnButton(PointerButton.Middle, false, lParam);
                return IntPtr.Zero;
            case Win32.WM_XBUTTONDOWN:
            case Win32.WM_XBUTTONDBLCLK:
                OnButton(Win32.HiWordUnsigned(wParam) == 1 ? PointerButton.XButton1 : PointerButton.XButton2, true, lParam);
                return 1;
            case Win32.WM_XBUTTONUP:
                OnButton(Win32.HiWordUnsigned(wParam) == 1 ? PointerButton.XButton1 : PointerButton.XButton2, false, lParam);
                return 1;

            case Win32.WM_MOUSEWHEEL:
            case Win32.WM_MOUSEHWHEEL:
            {
                // Wheel positions are in screen coordinates.
                var point = new Win32.POINT { X = Win32.LoWord(lParam), Y = Win32.HiWord(lParam) };
                Win32.ScreenToClient(Hwnd, ref point);
                double notches = WindowsInput.WheelNotches(wParam);
                bool horizontal = message == Win32.WM_MOUSEHWHEEL;
                _client.OnPointer(new PointerEvent(PointerEventKind.Wheel, point.X, point.Y, PointerButton.None, 0, horizontal ? notches : 0, horizontal ? 0 : notches, CurrentModifiers(), MessageTime()));
                return IntPtr.Zero;
            }

            case Win32.WM_KEYDOWN:
            case Win32.WM_KEYUP:
            case Win32.WM_SYSKEYDOWN:
            case Win32.WM_SYSKEYUP:
            {
                bool down = message is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                KeyEvent e = WindowsInput.TranslateKey(down, (int)(long)wParam, (long)lParam, CurrentModifiers(), MessageTime());
                _client.OnKey(e);
                if (message is Win32.WM_SYSKEYDOWN or Win32.WM_SYSKEYUP)
                {
                    // Alt+F4 and Alt+Space go on to Windows (close, the window menu); WPF has the others (menus,
                    // access keys), so the window never enters Win32's menu mode.
                    bool alt = ((long)lParam & (1L << 29)) != 0;
                    return alt && WindowsInput.PassSystemKeyToWindows((int)(long)wParam) ? Win32.DefWindowProc(Hwnd, message, wParam, lParam) : IntPtr.Zero;
                }

                return IntPtr.Zero;
            }

            case Win32.WM_CHAR:
                if (WindowsInput.CharText((char)(long)wParam, ref _highSurrogate) is { } text)
                {
                    _client.OnTextInput(text);
                }

                return IntPtr.Zero;

            case Win32.WM_UNICHAR:
                if ((long)wParam == 0xFFFF)
                {
                    return 1;
                }

                if ((long)wParam >= 0x20 && Rune.IsValid((int)(long)wParam))
                {
                    _client.OnTextInput(char.ConvertFromUtf32((int)(long)wParam));
                }

                return IntPtr.Zero;

            case Win32.WM_SYSCHAR when (long)wParam == ' ' && !_isPopup:
                // Alt+Space: DefWindowProc opens the window menu (SC_KEYMENU).
                return Win32.DefWindowProc(Hwnd, message, wParam, lParam);

            case Win32.WM_SYSCHAR:
            case Win32.WM_SYSDEADCHAR:
                return IntPtr.Zero;

            case Win32.WM_IME_SETCONTEXT:
                // WPF NT shows the composition in the text: the input method's composition window stays hidden.
                return Win32.DefWindowProc(Hwnd, message, wParam, new IntPtr((long)lParam & ~Imm32.ISC_SHOWUICOMPOSITIONWINDOW));

            case Win32.WM_IME_STARTCOMPOSITION:
                if (!_imeSuppressed && !_composing)
                {
                    _composing = true;
                    _client.OnComposition(CompositionEvent.Start());
                }

                return IntPtr.Zero;

            case Win32.WM_IME_COMPOSITION:
                OnImeComposition((long)lParam);
                return IntPtr.Zero;

            case Win32.WM_IME_ENDCOMPOSITION:
                if (_composing && !_imeSuppressed)
                {
                    _composing = false;
                    _client.OnComposition(CompositionEvent.Cancel());
                }

                _composing = false;
                return IntPtr.Zero;

            case Win32.WM_POINTERDOWN:
            case Win32.WM_POINTERUP:
            case Win32.WM_POINTERUPDATE:
            case Win32.WM_POINTERENTER:
            case Win32.WM_POINTERLEAVE:
                if (OnPointerMessage(message, wParam))
                {
                    return IntPtr.Zero;
                }

                break;

            case Win32.WM_GETOBJECT:
                // UI Automation: WPF's provider of the window's content, as HwndTarget answers it on Win32.
                if (PlatformAccessibility.Win32GetObject is { } getObject)
                {
                    try
                    {
                        IntPtr result = getObject(_client, Hwnd, wParam, lParam);
                        if (result != IntPtr.Zero)
                        {
                            return result;
                        }
                    }
                    catch (Exception e)
                    {
                        // An accessibility client must not take the application down.
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine("WPF NT: WM_GETOBJECT failed: " + e.Message);
                    }
                }

                break;
        }

        return Win32.DefWindowProc(Hwnd, message, wParam, lParam);
    }

    private void OnSize(int kind)
    {
        PlatformWindowState state = kind switch
        {
            Win32.SIZE_MINIMIZED => PlatformWindowState.Minimized,
            Win32.SIZE_MAXIMIZED => PlatformWindowState.Maximized,
            _ => PlatformWindowState.Normal,
        };

        // A minimized window keeps its size: WPF does not lay out at 0x0.
        if (state != PlatformWindowState.Minimized && UpdateMetrics())
        {
            _client.OnResized(_size, Scale);
            if (_sizing && !_isPopup && !s_asyncResize)
            {
                // A live resize (the user drags a border; Windows' modal sizing loop sends a WM_SIZE per move): the
                // frame of the new size is rendered and presented before Windows shows the window at that size, as
                // HwndTarget renders synchronously in WM_SIZE, when that fits a frame's time (LiveResizePacer). A
                // window too large for that (a whole layout and frame of 1920x1080 per mouse move blocked the sizing
                // loop, and the border lagged far behind the pointer) leaves the step to the render OnResized posted,
                // which the sizing loop runs before the next move; strips the last frame does not cover are painted
                // with its background (Paint).
                _resizePacer.Step((long)_size.Width * _size.Height, RenderNow);
            }
        }

        // As HwndTarget: a minimized window is not rendered (its next frame is drawn whole when it is restored).
        SetRendering(WindowsInput.IsRendered(_visible, state == PlatformWindowState.Minimized));

        if (!_isPopup && state != _state)
        {
            _state = state;
            _client.OnStateChanged(state);
        }
    }

    // A live resize's frame, rendered and on the screen when this returns. A layered window's frames are presented by a
    // posted message (Present): here at once.
    private void RenderNow()
    {
        _client.RenderNow();
        if (_perPixelAlpha)
        {
            PresentFrame();
        }
    }

    private void OnMouseMove(IntPtr lParam)
    {
        int time = MessageTime();
        if (!_tracking)
        {
            var track = new Win32.TRACKMOUSEEVENT { CbSize = (uint)sizeof(Win32.TRACKMOUSEEVENT), DwFlags = Win32.TME_LEAVE, HwndTrack = Hwnd };
            _tracking = Win32.TrackMouseEvent(&track);
            _client.OnPointer(new PointerEvent(PointerEventKind.Enter, Win32.LoWord(lParam), Win32.HiWord(lParam), PointerButton.None, 0, 0, 0, CurrentModifiers(), time));
        }

        _client.OnPointer(new PointerEvent(PointerEventKind.Move, Win32.LoWord(lParam), Win32.HiWord(lParam), PointerButton.None, 0, 0, 0, CurrentModifiers(), time));
    }

    private void OnButton(PointerButton button, bool down, IntPtr lParam)
    {
        int x = Win32.LoWord(lParam);
        int y = Win32.HiWord(lParam);
        int time = MessageTime();
        int clicks = 1;
        if (down)
        {
            clicks = _clicks.Press(button, x, y, time, _platform.WindowsSettings.DoubleClickTime, Win32.GetSystemMetrics(Win32.SM_CXDOUBLECLK), Win32.GetSystemMetrics(Win32.SM_CYDOUBLECLK));
        }

        _client.OnPointer(new PointerEvent(down ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp, x, y, button, clicks, 0, 0, CurrentModifiers(), time));
    }

    private void OnImeComposition(long flags)
    {
        if (_imeSuppressed)
        {
            return;
        }

        IntPtr himc = Imm32.ImmGetContext(Hwnd);
        if (himc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if ((flags & Imm32.GCS_RESULTSTR) != 0)
            {
                string result = Imm32.GetString(himc, Imm32.GCS_RESULTSTR);
                if (!_composing)
                {
                    _client.OnComposition(CompositionEvent.Start());
                }

                _composing = false;
                _client.OnComposition(CompositionEvent.Commit(result));
            }

            if ((flags & Imm32.GCS_COMPSTR) != 0)
            {
                string text = Imm32.GetString(himc, Imm32.GCS_COMPSTR);
                if (text.Length == 0 && !_composing)
                {
                    return;
                }

                if (!_composing)
                {
                    _composing = true;
                    _client.OnComposition(CompositionEvent.Start());
                }

                int caret = (flags & Imm32.GCS_CURSORPOS) != 0 ? Imm32.ImmGetCompositionString(himc, Imm32.GCS_CURSORPOS, null, 0) : -1;
                var clauses = (flags & Imm32.GCS_COMPATTR) != 0 ? WindowsInput.Clauses(Imm32.GetAttributes(himc), text.Length) : null;
                _client.OnComposition(CompositionEvent.Update(text, caret < 0 || caret > text.Length ? -1 : caret, clauses));
            }
        }
        finally
        {
            Imm32.ImmReleaseContext(Hwnd, himc);
        }
    }

    // Pen input (WM_POINTER*): WPF's stylus events with pressure, tilt, the eraser and the barrel button. Touch and
    // mouse pointers go on to DefWindowProc, which promotes them to mouse messages.
    private bool OnPointerMessage(uint message, IntPtr wParam)
    {
        uint id = (uint)Win32.LoWordUnsigned(wParam);
        if (!Win32.GetPointerType(id, out uint type))
        {
            return false;
        }

        if (type == Win32.PT_TOUCH)
        {
            return OnTouchMessage(message, id);
        }

        if (type != Win32.PT_PEN)
        {
            return false;
        }

        Win32.POINTER_PEN_INFO info;
        if (!Win32.GetPointerPenInfo(id, &info))
        {
            return false;
        }

        Win32.POINT point = info.PointerInfo.PtPixelLocation;
        Win32.ScreenToClient(Hwnd, ref point);
        PenEventKind kind = message switch
        {
            Win32.WM_POINTERDOWN => PenEventKind.Down,
            Win32.WM_POINTERUP => PenEventKind.Up,
            Win32.WM_POINTERENTER => PenEventKind.Enter,
            Win32.WM_POINTERLEAVE => PenEventKind.Leave,
            _ => PenEventKind.Move,
        };
        bool eraser = (info.PenFlags & (Win32.PEN_FLAG_INVERTED | Win32.PEN_FLAG_ERASER)) != 0;
        bool barrel = (info.PenFlags & Win32.PEN_FLAG_BARREL) != 0;
        double pressure = WindowsInput.PenPressure(info.Pressure, (info.PenMask & Win32.PEN_MASK_PRESSURE) != 0);
        double tiltX = (info.PenMask & Win32.PEN_MASK_TILT_X) != 0 ? info.TiltX : 0;
        double tiltY = (info.PenMask & Win32.PEN_MASK_TILT_Y) != 0 ? info.TiltY : 0;
        _client.OnPen(new PenEvent(kind, point.X, point.Y, pressure, eraser, barrel, tiltX, tiltY, (int)info.PointerInfo.DwTime));
        return true;
    }

    // Touch input (WM_POINTER* of touch pointers): WPF's touch events; WPF promotes the primary finger to the mouse,
    // so Windows does not (the messages are handled).
    private bool OnTouchMessage(uint message, uint id)
    {
        Win32.POINTER_INFO info;
        if (!Win32.GetPointerInfo(id, &info))
        {
            return false;
        }

        if (WindowsInput.TouchKind(message, info.PointerFlags) is not { } kind)
        {
            // WM_POINTERENTER and WM_POINTERLEAVE: nothing to tell WPF.
            return message is Win32.WM_POINTERENTER or Win32.WM_POINTERLEAVE;
        }

        Win32.POINT point = info.PtPixelLocation;
        Win32.ScreenToClient(Hwnd, ref point);
        bool primary = (info.PointerFlags & WindowsInput.POINTER_FLAG_PRIMARY) != 0;
        if (s_traceTouch)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine(FormattableString.Invariant($"WPF NT touch: {kind} id={id} at {point.X},{point.Y} flags=0x{info.PointerFlags:X} primary={primary}"));
        }

        if (kind == TouchEventKind.Down && !_isPopup && Win32.GetForegroundWindow() != Hwnd)
        {
            // As a mouse press: the touched window is activated.
            Win32.SetForegroundWindow(Hwnd);
        }

        _client.OnTouch(new TouchEvent(kind, (int)id, point.X, point.Y, primary, (int)info.DwTime));
        return true;
    }

    // WM_NCHITTEST of a window with custom chrome: outside the client area (NonClientFrameEdges) the system's frame;
    // inside, WPF's answer (WindowChromeWorker's: elements visible in chrome, resize grips, caption and borders), with
    // DWM's caption buttons on glass first.
    private IntPtr ChromeHitTest(IntPtr wParam, IntPtr lParam)
    {
        var point = new Win32.POINT { X = Win32.LoWord(lParam), Y = Win32.HiWord(lParam) };
        Win32.ScreenToClient(Hwnd, ref point);
        Win32.GetClientRect(Hwnd, out Win32.RECT client);
        if (point.X < 0 || point.Y < 0 || point.X >= client.Width || point.Y >= client.Height)
        {
            return Win32.DefWindowProc(Hwnd, Win32.WM_NCHITTEST, wParam, lParam);
        }

        PlatformHitTest hit = _client.HitTest(point.X, point.Y);
        if (hit is PlatformHitTest.Caption or PlatformHitTest.Top or PlatformHitTest.TopRight && _chrome is { HasGlass: true })
        {
            IntPtr result;
            if (Win32.DwmDefWindowProc(Hwnd, Win32.WM_NCHITTEST, wParam, lParam, &result) && result != IntPtr.Zero)
            {
                return result;
            }
        }

        return WindowsInput.HitTestCode(hit);
    }

    // The window menu at a screen point (WindowChromeWorker: SystemCommands.ShowSystemMenu), its items enabled for the
    // window's state; the chosen command goes to the window as WM_SYSCOMMAND.
    private void ShowSystemMenu(int x, int y)
    {
        IntPtr menu = Win32.GetSystemMenu(Hwnd, false);
        if (menu == IntPtr.Zero)
        {
            return;
        }

        const uint MF_BYCOMMAND = 0, MF_ENABLED = 0, MF_GRAYED = 1;
        const uint SC_SIZE = 0xF000, SC_MOVE = 0xF010, SC_MINIMIZE = 0xF020, SC_MAXIMIZE = 0xF030, SC_RESTORE = 0xF120;
        bool maximized = Win32.IsZoomed(Hwnd);
        bool minimized = Win32.IsIconic(Hwnd);
        bool sizable = (_style & Win32.WS_THICKFRAME) != 0;
        Win32.EnableMenuItem(menu, SC_RESTORE, MF_BYCOMMAND | (maximized || minimized ? MF_ENABLED : MF_GRAYED));
        Win32.EnableMenuItem(menu, SC_MOVE, MF_BYCOMMAND | (maximized ? MF_GRAYED : MF_ENABLED));
        Win32.EnableMenuItem(menu, SC_SIZE, MF_BYCOMMAND | (sizable && !maximized ? MF_ENABLED : MF_GRAYED));
        Win32.EnableMenuItem(menu, SC_MINIMIZE, MF_BYCOMMAND | ((_style & Win32.WS_MINIMIZEBOX) != 0 && !minimized ? MF_ENABLED : MF_GRAYED));
        Win32.EnableMenuItem(menu, SC_MAXIMIZE, MF_BYCOMMAND | ((_style & Win32.WS_MAXIMIZEBOX) != 0 && !maximized ? MF_ENABLED : MF_GRAYED));

        const uint TPM_RETURNCMD = 0x0100, TPM_RIGHTBUTTON = 0x0002;
        uint command = Win32.TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, x, y, Hwnd, IntPtr.Zero);
        if (command != 0)
        {
            Win32.PostMessage(Hwnd, Win32.WM_SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
        }
    }

    // Mouse input over WPF's maximize button (HTMAXBUTTON, a non-client area for Windows) goes to WPF.
    private void OnNonClientMouse(PointerEventKind kind, IntPtr lParam)
    {
        var point = new Win32.POINT { X = Win32.LoWord(lParam), Y = Win32.HiWord(lParam) };
        Win32.ScreenToClient(Hwnd, ref point);
        int time = MessageTime();
        if (!_ncTracking)
        {
            var track = new Win32.TRACKMOUSEEVENT { CbSize = (uint)sizeof(Win32.TRACKMOUSEEVENT), DwFlags = Win32.TME_LEAVE | Win32.TME_NONCLIENT, HwndTrack = Hwnd };
            _ncTracking = Win32.TrackMouseEvent(&track);
            if (!_tracking)
            {
                _client.OnPointer(new PointerEvent(PointerEventKind.Enter, point.X, point.Y, PointerButton.None, 0, 0, 0, CurrentModifiers(), time));
            }
        }

        int clicks = kind == PointerEventKind.ButtonDown ? _clicks.Press(PointerButton.Left, point.X, point.Y, time, _platform.WindowsSettings.DoubleClickTime, Win32.GetSystemMetrics(Win32.SM_CXDOUBLECLK), Win32.GetSystemMetrics(Win32.SM_CYDOUBLECLK)) : 1;
        PointerButton button = kind == PointerEventKind.Move ? PointerButton.None : PointerButton.Left;
        _client.OnPointer(new PointerEvent(kind, point.X, point.Y, button, kind == PointerEventKind.Move ? 0 : clicks, 0, 0, CurrentModifiers(), time));
    }

    private void Paint()
    {
        Win32.PAINTSTRUCT paint;
        IntPtr hdc = Win32.BeginPaint(Hwnd, &paint);
        bool hasFrame;
        try
        {
            lock (_frameLock)
            {
                hasFrame = _bitmap != IntPtr.Zero;
                int covered = 0;
                int coveredHeight = 0;
                if (hasFrame && !_onGpu)
                {
                    Blit(hdc);
                    covered = _frameWidth;
                    coveredHeight = _frameHeight;
                }

                // What the frame does not cover (the window grew and the next frame is coming): the color of the
                // frame's bottom right pixel (the window's background, mostly), not the system's window color (a white
                // strip along a dark window).
                IntPtr brush = hasFrame ? Win32.CreateSolidBrush(EdgeColor()) : Win32.GetSysColorBrush(Win32.COLOR_WINDOW);
                if (covered < _size.Width)
                {
                    var right = new Win32.RECT { Left = covered, Top = 0, Right = _size.Width, Bottom = _size.Height };
                    Win32.FillRect(hdc, &right, brush);
                }

                if (coveredHeight < _size.Height)
                {
                    var bottom = new Win32.RECT { Left = 0, Top = coveredHeight, Right = Math.Min(covered, _size.Width), Bottom = _size.Height };
                    Win32.FillRect(hdc, &bottom, brush);
                }

                if (hasFrame)
                {
                    Win32.DeleteObject(brush);
                }
            }
        }
        finally
        {
            Win32.EndPaint(Hwnd, &paint);
        }

        if (!hasFrame && !_onGpu)
        {
            _client.OnExposed();
        }
    }

    /// <summary>
    /// <c>WPFNT_WINDOWS_PRESENT_ON_UI=1</c>: frames are presented on the window's thread (a posted message), as before
    /// they were presented on the rendering thread (for comparisons).
    /// </summary>
    private static readonly bool s_presentOnWindowThread = Environment.GetEnvironmentVariable("WPFNT_WINDOWS_PRESENT_ON_UI") == "1";

    /// <summary>Shows the latest frame (the window's thread, or the rendering thread for opaque top-level windows).</summary>
    private void PresentFrame()
    {
        if (Hwnd == IntPtr.Zero)
        {
            return;
        }

        lock (_frameLock)
        {
            // The window is destroyed on its thread after OnDestroyed (under this lock) marked it closed.
            if (_bitmap == IntPtr.Zero || _closed || Hwnd == IntPtr.Zero || _onGpu)
            {
                return;
            }

            if (_perPixelAlpha)
            {
                // UpdateLayeredWindow also sizes the window: a frame of another size than the window (rendered
                // before a resize) is skipped, the one for the new size follows.
                if (_frameWidth != _size.Width || _frameHeight != _size.Height)
                {
                    return;
                }

                IntPtr screen = Win32.GetDC(IntPtr.Zero);
                IntPtr memory = Win32.CreateCompatibleDC(screen);
                IntPtr old = Win32.SelectObject(memory, _bitmap);
                var size = new Win32.SIZE { Cx = _frameWidth, Cy = _frameHeight };
                var source = default(Win32.POINT);
                var blend = new Win32.BLENDFUNCTION { BlendOp = Win32.AC_SRC_OVER, SourceConstantAlpha = _alpha, AlphaFormat = Win32.AC_SRC_ALPHA };
                bool updated = false;
                if (!_damage.IsAll)
                {
                    // Only the dirty area is recomposed (UpdateLayeredWindowIndirect's dirty rectangle).
                    PixelRect bounds = _damage.Bounds(_frameWidth, _frameHeight);
                    var dirtyRect = new Win32.RECT { Left = bounds.X, Top = bounds.Y, Right = bounds.Right, Bottom = bounds.Bottom };
                    var info = new Win32.UPDATELAYEREDWINDOWINFO
                    {
                        CbSize = (uint)sizeof(Win32.UPDATELAYEREDWINDOWINFO),
                        HdcDst = screen,
                        Psize = &size,
                        HdcSrc = memory,
                        PptSrc = &source,
                        Pblend = &blend,
                        DwFlags = Win32.ULW_ALPHA,
                        PrcDirty = &dirtyRect,
                    };
                    updated = bounds.Width <= 0 || Win32.UpdateLayeredWindowIndirect(Hwnd, &info);
                }

                if (!updated)
                {
                    Win32.UpdateLayeredWindow(Hwnd, screen, null, &size, memory, &source, 0, &blend, Win32.ULW_ALPHA);
                }

                Win32.SelectObject(memory, old);
                Win32.DeleteDC(memory);
                Win32.ReleaseDC(IntPtr.Zero, screen);
            }
            else
            {
                IntPtr hdc = Win32.GetDC(Hwnd);
                if (_damage.IsAll)
                {
                    Blit(hdc);
                }
                else
                {
                    // Partial presentation: only the dirty rectangles are blitted.
                    IntPtr memory = Win32.CreateCompatibleDC(hdc);
                    IntPtr old = Win32.SelectObject(memory, _bitmap);
                    foreach (PixelRect r in _damage.Rects)
                    {
                        Win32.BitBlt(hdc, r.X, r.Y, r.Width, r.Height, memory, r.X, r.Y, Win32.SRCCOPY);
                    }

                    Win32.SelectObject(memory, old);
                    Win32.DeleteDC(memory);
                }

                Win32.ReleaseDC(Hwnd, hdc);
            }

            _damage.Clear();
            Win32.GdiFlush();
        }
    }

    // The frame's bottom right pixel as a COLORREF (frame lock held, a frame present).
    private uint EdgeColor()
    {
        uint bgra = ((uint*)_bits)[((_frameHeight - 1) * _bitmapWidth) + _frameWidth - 1];
        // Premultiplied BGRA: a translucent pixel as shown over black.
        uint r = (bgra >> 16) & 0xFF, g = (bgra >> 8) & 0xFF, b = bgra & 0xFF;
        return r | (g << 8) | (b << 16);
    }

    // Copies the frame to a device context (frame lock held).
    private void Blit(IntPtr hdc)
    {
        IntPtr memory = Win32.CreateCompatibleDC(hdc);
        IntPtr old = Win32.SelectObject(memory, _bitmap);
        Win32.BitBlt(hdc, 0, 0, _frameWidth, _frameHeight, memory, 0, 0, Win32.SRCCOPY);
        Win32.SelectObject(memory, old);
        Win32.DeleteDC(memory);
    }

    private void FreeBitmap()
    {
        if (_bitmap != IntPtr.Zero)
        {
            Win32.GdiFlush();
            Win32.DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
            _bits = null;
            _bitmapWidth = 0;
            _bitmapHeight = 0;
        }
    }

    private bool UpdateMetrics()
    {
        if (Hwnd == IntPtr.Zero)
        {
            return false;
        }

        uint dpi = Win32.GetDpiForWindow(Hwnd);
        if (dpi != 0)
        {
            _dpi = dpi;
        }

        Win32.GetClientRect(Hwnd, out Win32.RECT client);
        var size = new PixelSize(Math.Max(1, client.Width), Math.Max(1, client.Height));
        bool changed = size != _size || dpi != _reportedDpi;
        _size = size;
        _reportedDpi = _dpi;
        return changed;
    }

    private uint _reportedDpi;

    private PlatformWindowState CurrentState() =>
        Win32.IsIconic(Hwnd) ? PlatformWindowState.Minimized : Win32.IsZoomed(Hwnd) ? PlatformWindowState.Maximized : PlatformWindowState.Normal;

    // The window rectangle around a client area (top-left relative to the client origin).
    private Win32.RECT Frame(int clientWidth, int clientHeight, uint dpi)
    {
        var rect = new Win32.RECT { Right = clientWidth, Bottom = clientHeight };
        if (_chrome is not null)
        {
            // Custom chrome: the client area is the window, but for the resize border kept on NonClientFrameEdges.
            (int left, int top, int right, int bottom) = WindowsInput.ChromeClientRect(0, 0, 0, 0, _chrome.NonClientFrameEdges, ResizeBorderX, ResizeBorderY);
            return new Win32.RECT { Left = -left, Top = -top, Right = clientWidth - right, Bottom = clientHeight - bottom };
        }

        if (!Win32.AdjustWindowRectExForDpi(ref rect, _style, false, _exStyle, dpi))
        {
            rect = new Win32.RECT { Right = clientWidth, Bottom = clientHeight };
        }

        return rect;
    }

    private static KeyModifiers CurrentModifiers() => WindowsInput.Modifiers(static vk => Win32.GetKeyState(vk));

    private static IntPtr Cursor(PlatformCursor cursor)
    {
        if (cursor == PlatformCursor.None)
        {
            return IntPtr.Zero;
        }

        int index = (int)cursor;
        if (s_cursors[index] == IntPtr.Zero)
        {
            int id = cursor switch
            {
                PlatformCursor.IBeam => Win32.IDC_IBEAM,
                PlatformCursor.Wait => Win32.IDC_WAIT,
                PlatformCursor.Hand => Win32.IDC_HAND,
                PlatformCursor.Cross => Win32.IDC_CROSS,
                PlatformCursor.SizeWE => Win32.IDC_SIZEWE,
                PlatformCursor.SizeNS => Win32.IDC_SIZENS,
                PlatformCursor.SizeNWSE => Win32.IDC_SIZENWSE,
                PlatformCursor.SizeNESW => Win32.IDC_SIZENESW,
                PlatformCursor.SizeAll => Win32.IDC_SIZEALL,
                PlatformCursor.No => Win32.IDC_NO,
                PlatformCursor.AppStarting => Win32.IDC_APPSTARTING,
                PlatformCursor.Help => Win32.IDC_HELP,
                PlatformCursor.UpArrow => Win32.IDC_UPARROW,
                _ => WindowsInput.ExtendedCursorId(cursor),
            };

            // The pen, panning and CD cursors are user32 resources without IDC_ names (WPF's Cursor loads them the
            // same way); the arrow where a Windows version lacks one.
            s_cursors[index] = Win32.LoadCursor(IntPtr.Zero, id);
            if (s_cursors[index] == IntPtr.Zero)
            {
                s_cursors[index] = Win32.LoadCursor(IntPtr.Zero, Win32.IDC_ARROW);
            }
        }

        return s_cursors[index];
    }
}
