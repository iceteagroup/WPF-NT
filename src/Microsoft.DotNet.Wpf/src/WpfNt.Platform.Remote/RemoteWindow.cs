// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Remote;

/// <summary>
/// A WPF NT window of the remote backend: an element of the page with a canvas (device pixels), positioned in CSS
/// pixels; its frames go to the page as tiles (<see cref="RemoteFrames"/>). The
/// application's main window (<c>Application.MainWindow</c>) is the page: it fills the viewport and follows its size,
/// without a frame, and cannot be hidden, moved, resized, minimized or closed by the user
/// (<see cref="IsApplicationSurface"/>, docs/REMOTE.md "Windows and screens";
/// <see cref="Remote.MainWindowIsPage"/> turns that off). The other top-level windows float, with a title
/// bar the page draws when they are decorated; popups are bare canvases above them.
/// </summary>
public sealed unsafe class RemoteWindow : IPlatformWindow, IPlatformSurface
{
    /// <summary>The height of the title bar the page draws above a decorated floating window, in CSS pixels (wpf-nt.js).</summary>
    internal const double TitleBarHeight = 30;

    private readonly RemotePlatform _platform;
    private readonly bool _transparent;
    private readonly bool _optionsDecorated;
    private bool _applicationMain;
    private PixelSize _size;
    private PixelPoint _position;
    private (double Width, double Height) _requested;
    private bool _positioned;
    private string _title;
    private int _presentedWidth;
    private int _presentedHeight;
    private double _scale;

    internal RemoteWindow(RemotePlatform platform, PlatformWindowOptions options, IPlatformWindowClient client, int id)
    {
        _platform = platform;
        Client = client;
        Id = id;
        Kind = options.Kind;
        Owner = options.Owner as RemoteWindow;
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

        RemoteInterop.CreateWindow(id, Kind == PlatformWindowKind.Popup ? 1 : 0, _transparent, IsDecorated, _title);
        if (IsFullPage)
        {
            RemoteInterop.SetTitle(id, _title, page: true);
        }

        if (RemotePlatform.TraceEnabled)
        {
            RemotePlatform.Trace($"created {id} {_size} at {_position} scale {_scale}");
        }

    }

    internal int Id { get; }

    internal PlatformWindowKind Kind { get; }

    internal RemoteWindow? Owner { get; private set; }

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
            RemoteInterop.SetDecorated(Id, false);
            RemoteInterop.SetTitle(Id, _title, page: true);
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
        RemoteInterop.SetDecorated(Id, IsDecorated);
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

        RemoteInterop.SetPageIcon(rgba, width, height);
    }

    internal IPlatformWindowClient Client { get; }

    internal bool IsVisible { get; private set; }

    internal bool IsEnabled { get; private set; } = true;

    internal bool IsDisposed { get; private set; }

    /// <summary>Gets or sets where the page was told last that text is taken in this window (<see cref="RemoteTextInput.UpdateTextAreas"/>).</summary>
    internal RemoteTextInput.TextAreas TextAreas { get; set; } = RemoteTextInput.TextAreas.None;

    /// <inheritdoc/>
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            if (!IsDisposed)
            {
                RemoteInterop.SetTitle(Id, _title, IsFullPage);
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

        if (RemotePlatform.TraceEnabled)
        {
            RemotePlatform.Trace($"Show {Id} activate={activate}");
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
            RemoteInterop.SetVisible(Id, true);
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
            RemoteInterop.SetVisible(Id, false);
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
            RemoteInterop.SetBounds(Id, _position.X / _scale, _position.Y / _scale, _size.Width / _scale, _size.Height / _scale, _size.Width, _size.Height);
        }
    }

    /// <inheritdoc/>
    public void SetCapture(bool capture) => _platform.SetCapture(this, capture);

    /// <inheritdoc/>
    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    /// <inheritdoc/>
    public bool SetOwner(IPlatformWindow? owner)
    {
        Owner = owner as RemoteWindow;
        return true;
    }

    /// <inheritdoc/>
    public bool SetOpacity(double opacity)
    {
        if (!IsDisposed)
        {
            RemoteInterop.SetOpacity(Id, Math.Clamp(opacity, 0, 1));
        }

        return true;
    }

    /// <inheritdoc/>
    public void SetCursor(PlatformCursor cursor) => RemoteInterop.SetCursor(cursor switch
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
            RemoteInterop.SetTextInput((_position.X + area.X + cursorOffset) / _scale, (_position.Y + area.Y) / _scale, Math.Max(1, area.Height / _scale));
        }
    }

    /// <inheritdoc/>
    public void EndComposition() => RemoteInterop.ResetTextInput();

    // --- Frames ------------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride) => Present(pixels, width, height, stride, ReadOnlySpan<PixelRect>.Empty);

    /// <summary>
    /// Hands the tiles that hold the dirty rectangles of a frame (premultiplied BGRA) to the frames of the session
    /// (<see cref="RemoteFrames"/>): they are copied now, compared with what the page has and sent from the encoder
    /// thread. A frame of a new size is handed over whole. Called on the render thread.
    /// </summary>
    /// <remarks>
    /// The present path in one place: what the page is to show is <paramref name="pixels"/>, the window's back buffer, as
    /// it is; only the changed tiles of it are copied (<see cref="PresentTiles"/>), converted to RGBA, into the pooled
    /// tiles that wait for the encoder. Nothing else keeps a whole image of the window here; the encoder's shadow (what
    /// the page has) is the only one (docs/REMOTE.md, "Frames"). Whatever transforms the picture on its way to the page
    /// (an overscroll offset, say) belongs before <see cref="PresentTiles"/>, as the pixels and dirty rectangles it
    /// hands on.
    /// </remarks>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        if (IsDisposed || width <= 0 || height <= 0 || pixels.Length < ((height - 1) * (long)stride) + (width * 4L))
        {
            return;
        }

        if (RemotePlatform.TraceEnabled)
        {
            RemotePlatform.Trace($"present {Id} {width}x{height} dirty {dirty.Length}");
        }

        double start = RemotePlatform.StatsEnabled ? RemotePlatform.StatsNow : 0;
        System.Drawing.Rectangle presented = PresentTiles(pixels, width, height, stride, dirty);
        if (RemotePlatform.StatsEnabled)
        {
            RemotePlatform.Stats(FormattableString.Invariant(
                $"present {Id} {width}x{height} rects={(dirty.IsEmpty ? 1 : dirty.Length)} tiles={presented.X},{presented.Y} {presented.Width}x{presented.Height} copy={RemotePlatform.StatsNow - start:F1}ms"));
        }
    }

    // Copies the tiles of the dirty rectangles (all of the frame when it has none or a new size) into the frames of the
    // session; returns the bounds of the tiles copied.
    private System.Drawing.Rectangle PresentTiles(ReadOnlySpan<byte> pixels, int width, int height, int stride, ReadOnlySpan<PixelRect> dirty)
    {
        bool whole = dirty.IsEmpty || width != _presentedWidth || height != _presentedHeight;
        _presentedWidth = width;
        _presentedHeight = height;

        // The scroll regions and the input applied as the UI thread knew them when it committed what these pixels show
        // (RemoteScrollRegions, captured at the commit): they go with the last tiles of the frame.
        RemoteScrollRegions.FrameState? state = WpfNt.Platform.Windowing.CompositionFrames.Presenting as RemoteScrollRegions.FrameState;
        RemoteFrames.ScrollRegion[]? regions = state?.For(Id);
        long applied = state?.Applied ?? 0;
        object frameLock = RemoteInterop.Remote?.Frames.FrameLock(Id) ?? new object();
        lock (frameLock)
        fixed (byte* source = pixels)
        {
            if (whole)
            {
                var all = new System.Drawing.Rectangle(0, 0, width, height);
                RemoteInterop.Present(Id, width, height, all, (nint)source, stride, _transparent, regions, applied);
                return all;
            }

            System.Drawing.Rectangle bounds = System.Drawing.Rectangle.Empty;
            int last = -1;
            for (int i = 0; i < dirty.Length; i++)
            {
                if (!RemoteFrames.Tiles(new System.Drawing.Rectangle(dirty[i].X, dirty[i].Y, dirty[i].Width, dirty[i].Height), width, height).IsEmpty)
                {
                    last = i;
                }
            }

            for (int i = 0; i <= last; i++)
            {
                PixelRect rect = dirty[i];
                System.Drawing.Rectangle tiles = RemoteFrames.Tiles(new System.Drawing.Rectangle(rect.X, rect.Y, rect.Width, rect.Height), width, height);
                if (!tiles.IsEmpty)
                {
                    RemoteInterop.Present(Id, width, height, tiles, (nint)(source + ((nint)tiles.Y * stride) + (tiles.X * 4)), stride, _transparent, i == last ? regions : null, applied);
                    bounds = bounds.IsEmpty ? tiles : System.Drawing.Rectangle.Union(bounds, tiles);
                }
            }

            if (last < 0 && regions is not null)
            {
                RemoteInterop.Remote?.Frames.SetScrollRegions(Id, regions, applied);
            }

            return bounds;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsVisible = false;
        IsDisposed = true;
        _platform.Remove(this);
        RemoteInterop.DestroyWindow(Id);

        Client.OnClosed();
    }
}
