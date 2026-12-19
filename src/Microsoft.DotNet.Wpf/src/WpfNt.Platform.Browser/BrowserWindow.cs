// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Browser;

/// <summary>
/// A WPF NT window in a web page: an element with a canvas (device pixels), positioned in CSS pixels. The
/// application's main window (<c>Application.MainWindow</c>) is the page: it fills the viewport and follows its size,
/// without a frame, and cannot be hidden, moved, resized, minimized or closed by the user
/// (<see cref="IsApplicationSurface"/>, docs/WASM.md "The main window is the page";
/// <see cref="BrowserApplication.MainWindowIsPage"/> turns that off). The other top-level windows float, with a title
/// bar the page draws when they are decorated; popups are bare canvases above them.
/// </summary>
public sealed unsafe class BrowserWindow : IPlatformWindow, IPlatformSurface
{
    /// <summary>The height of the title bar the page draws above a decorated floating window, in CSS pixels (wpf-nt.js).</summary>
    internal const double TitleBarHeight = 30;

    private readonly BrowserPlatform _platform;
    private readonly bool _transparent;
    private readonly bool _optionsDecorated;
    private bool _applicationMain;
    private PixelSize _size;
    private PixelPoint _position;
    private (double Width, double Height) _requested;
    private bool _positioned;
    private string _title;
    // The size last presented: a frame of a new size is presented whole (the canvas was cleared).
    private int _presentedWidth;
    private int _presentedHeight;

    // The band of a present converted to RGBA for the canvas (an ImageData over WebAssembly memory), one for every
    // window (PresentBands): a window keeps no copy of its surface.
    private static byte* s_band;
    private static int s_bandBytes;
    private double _scale;

    internal BrowserWindow(BrowserPlatform platform, PlatformWindowOptions options, IPlatformWindowClient client, int id)
    {
        _platform = platform;
        Client = client;
        Id = id;
        Kind = options.Kind;
        Owner = options.Owner as BrowserWindow;
        _title = options.Title ?? string.Empty;
        _transparent = options.Transparent;
        _scale = platform.Scale;
        _applicationMain = Kind == PlatformWindowKind.TopLevel && options.ApplicationMain;
        _optionsDecorated = Kind == PlatformWindowKind.TopLevel && options.Decorated;
        IsFullPage = _applicationMain && platform.PageMode && platform.MainWindow is null;
        _requested = (options.Width, options.Height);
        if (IsFullPage)
        {
            platform.MainWindow = this;
            FillPage();
        }
        else
        {
            _size = ToPixels(options.Width, options.Height);
            if (options.Position is { } p)
            {
                _position = new PixelPoint((int)Math.Round(p.X * _scale), (int)Math.Round(p.Y * _scale));
                _positioned = true;
            }
        }

        if (id == 1)
        {
            BrowserInterop.Mark("first-window");
        }

        BrowserInterop.CreateWindow(id, Kind == PlatformWindowKind.Popup ? 1 : 0, _transparent, IsDecorated, _title);
        if (IsFullPage)
        {
            BrowserInterop.SetTitle(id, _title, page: true);
        }

        if (BrowserPlatform.TraceEnabled)
        {
            BrowserPlatform.Trace($"created {id} {_size} at {_position} scale {_scale}");
        }

    }

    internal int Id { get; }

    internal PlatformWindowKind Kind { get; }

    internal BrowserWindow? Owner { get; private set; }

    /// <summary>Gets whether the window is the page: the application's main window, filling the viewport.</summary>
    public bool IsFullPage { get; private set; }

    /// <inheritdoc/>
    public bool IsApplicationSurface => IsFullPage && !IsDisposed;

    // A floating top-level window with a frame drawn by the page (the page itself has none).
    private bool IsDecorated => _optionsDecorated && !IsFullPage;

    /// <inheritdoc/>
    public void SetApplicationMain(bool main)
    {
        if (Kind != PlatformWindowKind.TopLevel || main == _applicationMain || IsDisposed)
        {
            return;
        }

        _applicationMain = main;
        if (!_platform.PageMode)
        {
            return;
        }

        if (main)
        {
            // The window that was the page (a login or splash window) is a window like the others again.
            if (_platform.MainWindow is { } old && old != this)
            {
                old.LeavePage();
            }

            IsFullPage = true;
            _platform.MainWindow = this;
            BrowserInterop.SetDecorated(Id, false);
            BrowserInterop.SetTitle(Id, _title, page: true);
            FillPage();
            UpdateBounds();
            if (IsVisible)
            {
                _platform.BringToFront(this);
                Client.OnResized(_size, _scale);
                Client.OnMoved(_position);
                Client.OnStateChanged(PlatformWindowState.Maximized);
            }
        }
        else if (IsFullPage)
        {
            LeavePage();
        }
    }

    private void LeavePage()
    {
        IsFullPage = false;
        if (_platform.MainWindow == this)
        {
            _platform.MainWindow = null;
        }

        if (IsDisposed)
        {
            return;
        }

        _size = ToPixels(_requested.Width, _requested.Height);
        _positioned = false;
        Center();
        Clamp();
        BrowserInterop.SetDecorated(Id, IsDecorated);
        UpdateBounds();
        if (IsVisible)
        {
            _platform.BringToFront(this);
            Client.OnResized(_size, _scale);
            Client.OnMoved(_position);
            Client.OnStateChanged(PlatformWindowState.Normal);
        }
    }

    /// <inheritdoc/>
    public bool SetState(PlatformWindowState state) => IsApplicationSurface; // the page stays the page

    /// <inheritdoc/>
    public void SetIcon(ReadOnlySpan<byte> pixels, int width, int height)
    {
        // The tab's icon follows the icon of the window that is the page.
        if (!IsFullPage || width <= 0 || height <= 0 || pixels.Length < width * height * 4)
        {
            return;
        }

        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = pixels[i + 2];
            rgba[i + 1] = pixels[i + 1];
            rgba[i + 2] = pixels[i];
            rgba[i + 3] = pixels[i + 3];
        }

        BrowserInterop.SetPageIcon(rgba, width, height);
    }

    internal IPlatformWindowClient Client { get; }

    internal bool IsVisible { get; private set; }

    internal bool IsEnabled { get; private set; } = true;

    internal bool IsDisposed { get; private set; }

    /// <inheritdoc/>
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (!IsDisposed)
            {
                BrowserInterop.SetTitle(Id, _title, IsFullPage);
            }
        }
    }

    /// <inheritdoc/>
    public PixelSize ClientSize => _size;

    /// <inheritdoc/>
    public double Scale => _scale;

    /// <inheritdoc/>
    public PixelPoint ScreenPosition => _position;

    /// <inheritdoc/>
    public IPlatformSurface Surface => this;

    /// <inheritdoc/>
    public IntPtr Handle => Id;

    /// <inheritdoc/>
    public PlatformFrameExtents? FrameExtents => IsDecorated ? new PlatformFrameExtents(0, (int)Math.Round(TitleBarHeight * _scale), 0, 0) : null;

    internal bool Contains(double x, double y) => x >= _position.X && y >= _position.Y && x < _position.X + _size.Width && y < _position.Y + _size.Height;

    private PixelSize ToPixels(double width, double height) =>
        new(Math.Max(1, (int)Math.Round(width * _scale)), Math.Max(1, (int)Math.Round(height * _scale)));

    private void FillPage()
    {
        (double width, double height) = _platform.PageSize;
        _size = ToPixels(width, height);
        _position = default;
    }

    /// <inheritdoc/>
    public void Show(bool activate = true)
    {
        if (IsDisposed)
        {
            return;
        }

        if (BrowserPlatform.TraceEnabled)
        {
            BrowserPlatform.Trace($"Show {Id} activate={activate}");
        }

        bool shown = !IsVisible;
        IsVisible = true;
        if (IsFullPage)
        {
            FillPage();
        }
        else if (Kind == PlatformWindowKind.TopLevel && !_positioned)
        {
            Center();
        }

        Clamp();
        UpdateBounds();
        if (shown)
        {
            BrowserInterop.SetVisible(Id, true);
        }

        _platform.BringToFront(this);
        Client.OnResized(_size, _scale);
        Client.OnMoved(_position);
        if (IsFullPage && shown)
        {
            // As a window manager that keeps the window maximized: WindowState follows.
            Client.OnStateChanged(PlatformWindowState.Maximized);
        }

        if (activate && Kind == PlatformWindowKind.TopLevel)
        {
            _platform.Activate(this);
        }
    }

    /// <inheritdoc/>
    public void Hide()
    {
        // The page cannot be hidden: it shows the main window until code closes it.
        if (!IsVisible || IsApplicationSurface)
        {
            return;
        }

        IsVisible = false;
        if (!IsDisposed)
        {
            BrowserInterop.SetVisible(Id, false);
        }

        _platform.Deactivated(this);
    }

    /// <inheritdoc/>
    public void Resize(double width, double height)
    {
        _requested = (width, height);
        if (IsFullPage)
        {
            // Refused, as a window manager refuses a maximized window: WPF is told the real size again.
            _platform.Post(() =>
            {
                if (!IsDisposed)
                {
                    Client.OnResized(_size, _scale);
                }
            });
            return;
        }

        PixelSize size = ToPixels(width, height);
        if (size != _size)
        {
            _size = size;
            if (Kind == PlatformWindowKind.TopLevel && !_positioned && IsVisible)
            {
                Center();
            }

            UpdateBounds();
            Client.OnResized(_size, _scale);
        }
    }

    /// <inheritdoc/>
    public void Move(double x, double y)
    {
        if (IsFullPage)
        {
            return;
        }

        var position = new PixelPoint((int)Math.Round(x * _scale), (int)Math.Round(y * _scale));
        _positioned = true;
        if (position != _position)
        {
            _position = position;
            Clamp();
            UpdateBounds();
            Client.OnMoved(_position);
        }
    }

    /// <summary>The user dragged the title bar: the client area's new origin in CSS pixels.</summary>
    internal void MovedByUser(double x, double y)
    {
        var position = new PixelPoint((int)Math.Round(x * _scale), (int)Math.Round(y * _scale));
        _positioned = true;
        if (position != _position)
        {
            _position = position;
            Client.OnMoved(_position);
        }
    }

    /// <summary>The page changed size or device pixel ratio.</summary>
    internal void PageChanged()
    {
        double scale = _platform.Scale;
        if (IsFullPage)
        {
            _scale = scale;
            PixelSize old = _size;
            FillPage();
            UpdateBounds();
            if (IsVisible)
            {
                Client.OnResized(_size, _scale);
            }

            return;
        }

        if (scale != _scale)
        {
            // The same place and size in CSS pixels at the new ratio.
            double x = _position.X / _scale, y = _position.Y / _scale;
            _scale = scale;
            _size = ToPixels(_requested.Width, _requested.Height);
            _position = new PixelPoint((int)Math.Round(x * scale), (int)Math.Round(y * scale));
        }

        Clamp();
        UpdateBounds();
        if (IsVisible)
        {
            Client.OnResized(_size, _scale);
            Client.OnMoved(_position);
        }
    }

    private void Center()
    {
        (double pageWidth, double pageHeight) = _platform.PageSize;
        double x = (pageWidth - (_size.Width / _scale)) / 2, y = (pageHeight - (_size.Height / _scale)) / 2;
        if (Owner is { IsVisible: true, IsFullPage: false } owner)
        {
            x = (owner._position.X + ((owner._size.Width - _size.Width) / 2.0)) / _scale;
            y = (owner._position.Y + ((owner._size.Height - _size.Height) / 2.0)) / _scale;
        }

        _position = new PixelPoint((int)Math.Round(Math.Max(0, x) * _scale), (int)Math.Round(Math.Max(IsDecorated ? TitleBarHeight : 0, y) * _scale));
    }

    // A top-level window keeps its title bar inside the page; popups are placed by WPF from the screen's bounds.
    private void Clamp()
    {
        if (Kind != PlatformWindowKind.TopLevel || IsFullPage)
        {
            return;
        }

        (double pageWidth, double pageHeight) = _platform.PageSize;
        int top = (int)Math.Round((IsDecorated ? TitleBarHeight : 0) * _scale);
        int maxX = Math.Max(0, (int)Math.Round(pageWidth * _scale) - (int)Math.Round(48 * _scale));
        int maxY = Math.Max(top, (int)Math.Round(pageHeight * _scale) - (int)Math.Round(24 * _scale));
        _position = new PixelPoint(Math.Clamp(_position.X, Math.Min(0, maxX - _size.Width), maxX), Math.Clamp(_position.Y, top, maxY));
    }

    private void UpdateBounds()
    {
        if (!IsDisposed)
        {
            BrowserInterop.SetBounds(Id, _position.X / _scale, _position.Y / _scale, _size.Width / _scale, _size.Height / _scale, _size.Width, _size.Height);
        }
    }

    /// <inheritdoc/>
    public void SetCapture(bool capture) => _platform.SetCapture(this, capture);

    /// <inheritdoc/>
    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    /// <inheritdoc/>
    public bool SetOwner(IPlatformWindow? owner)
    {
        Owner = owner as BrowserWindow;
        return true;
    }

    /// <inheritdoc/>
    public bool SetOpacity(double opacity)
    {
        if (!IsDisposed)
        {
            BrowserInterop.SetOpacity(Id, Math.Clamp(opacity, 0, 1));
        }

        return true;
    }

    /// <inheritdoc/>
    public void SetCursor(PlatformCursor cursor) => BrowserInterop.SetCursor(cursor switch
    {
        PlatformCursor.IBeam => "text",
        PlatformCursor.Wait => "wait",
        PlatformCursor.Hand => "pointer",
        PlatformCursor.Cross => "crosshair",
        PlatformCursor.SizeWE => "ew-resize",
        PlatformCursor.SizeNS => "ns-resize",
        PlatformCursor.SizeNWSE => "nwse-resize",
        PlatformCursor.SizeNESW => "nesw-resize",
        PlatformCursor.SizeAll => "move",
        PlatformCursor.No => "not-allowed",
        PlatformCursor.None => "none",
        PlatformCursor.AppStarting => "progress",
        PlatformCursor.Help => "help",
        PlatformCursor.UpArrow => "n-resize",
        PlatformCursor.Pen => "crosshair",
        PlatformCursor.ScrollNS => "ns-resize",
        PlatformCursor.ScrollWE => "ew-resize",
        _ => "default",
    });

    /// <inheritdoc/>
    public void SetTextInputArea(PixelRect area, int cursorOffset)
    {
        if (!IsDisposed)
        {
            BrowserInterop.SetTextInput((_position.X + area.X + cursorOffset) / _scale, (_position.Y + area.Y) / _scale, Math.Max(1, area.Height / _scale));
        }
    }

    /// <inheritdoc/>
    public void EndComposition() => BrowserInterop.ResetTextInput();

    // --- Frames ------------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Converts the dirty rectangles of a frame (premultiplied BGRA), in bands of at most 1 MB
    /// (<see cref="PresentBands"/>), into one RGBA buffer in WebAssembly memory shared by every window, and has the page
    /// put each band on the canvas at its place (putImageData from a view of that memory). A window keeps no RGBA copy
    /// of its surface: WebAssembly memory never shrinks.
    /// </summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        if (IsDisposed || width <= 0 || height <= 0)
        {
            return;
        }

        if (BrowserPlatform.TraceEnabled)
        {
            BrowserPlatform.Trace($"Present {Id} {width}x{height} stride {stride} dirty {dirty.Length}");
        }

        // A new size is presented whole (the canvas was cleared).
        bool whole = dirty.IsEmpty || _presentedWidth != width || _presentedHeight != height;
        _presentedWidth = width;
        _presentedHeight = height;
        if (whole)
        {
            PresentRect(pixels, stride, width, height, 0, 0, width, height);
            return;
        }

        foreach (PixelRect rect in dirty)
        {
            int x0 = Math.Max(0, rect.X), y0 = Math.Max(0, rect.Y);
            int x1 = Math.Min(width, rect.Right), y1 = Math.Min(height, rect.Bottom);
            if (x1 > x0 && y1 > y0)
            {
                PresentRect(pixels, stride, width, height, x0, y0, x1 - x0, y1 - y0);
            }
        }
    }

    private void PresentRect(ReadOnlySpan<byte> pixels, int stride, int width, int height, int x, int y, int w, int h)
    {
        int needed = PresentBands.RowsPerBand(w, h) * w * 4;
        if (s_bandBytes < needed)
        {
            NativeMemory.Free(s_band);
            s_bandBytes = PresentBands.BufferBytes(s_bandBytes, needed);
            s_band = (byte*)NativeMemory.Alloc((nuint)s_bandBytes);
        }

        var put = new CanvasBand(Id, (int)(nint)s_band, width, height, x, w);
        fixed (byte* source = pixels)
        {
            PresentBands.Convert(source, stride, x, y, w, h, s_band, s_bandBytes, _transparent ? &Unpremultiply : &SwapOpaque, ref put);
        }
    }

    // A band converted into the shared buffer: the page puts it on the window's canvas.
    private readonly struct CanvasBand(int id, int pointer, int width, int height, int x, int w) : IBandTarget
    {
        public void Put(int top, int rows) => BrowserInterop.Present(id, pointer, width, height, x, top, w, rows);
    }

    // BGRA (0xAARRGGBB little-endian) to RGBA (0xAABBGGRR), alpha forced to 255: the frames of an opaque window.
    private static void SwapOpaque(uint* s, uint* t, int count)
    {
        int i = 0;
        if (Vector128.IsHardwareAccelerated && count >= 4)
        {
            Vector128<byte> shuffle = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
            Vector128<uint> alpha = Vector128.Create(0xFF000000u);
            for (; i + 4 <= count; i += 4)
            {
                Vector128<byte> v = Vector128.Load((byte*)(s + i));
                (Vector128.Shuffle(v, shuffle).AsUInt32() | alpha).Store(t + i);
            }
        }

        for (; i < count; i++)
        {
            uint v = s[i];
            t[i] = (v & 0x0000FF00u) | ((v >> 16) & 0xFFu) | ((v & 0xFFu) << 16) | 0xFF000000u;
        }
    }

    // A canvas holds straight alpha: the frames of a transparent window (a popup's shadow, rounded corners) are divided.
    private static void Unpremultiply(uint* s, uint* t, int count)
    {
        for (int i = 0; i < count; i++)
        {
            uint v = s[i];
            uint a = v >> 24;
            if (a == 255)
            {
                t[i] = (v & 0xFF00FF00u) | ((v >> 16) & 0xFFu) | ((v & 0xFFu) << 16);
            }
            else if (a == 0)
            {
                t[i] = 0;
            }
            else
            {
                uint b = Math.Min(255u, ((v & 0xFFu) * 255u) / a), g = Math.Min(255u, (((v >> 8) & 0xFFu) * 255u) / a), r = Math.Min(255u, (((v >> 16) & 0xFFu) * 255u) / a);
                t[i] = (a << 24) | (b << 16) | (g << 8) | r;
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        bool wasPage = IsFullPage;
        IsVisible = false;
        IsDisposed = true;
        _platform.Remove(this, wasPage);
        BrowserInterop.DestroyWindow(Id);

        Client.OnClosed();
    }
}
