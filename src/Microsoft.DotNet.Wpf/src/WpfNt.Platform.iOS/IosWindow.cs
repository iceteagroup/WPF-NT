// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// A WPF NT window on iOS: a rectangle of the screen (the host view) with the last frame WPF presented to it.
/// Top-level windows without an owner always cover the screen (their requested size and position are ignored, as a
/// window manager would); owned windows and popups keep their bounds, clamped to the screen.
/// </summary>
public sealed class IosWindow : IPlatformWindow, IPlatformSurface
{
    private readonly IosPlatform _platform;
    private readonly object _frameLock = new();
    private byte[]? _frame;
    private int _frameWidth;
    private int _frameHeight;
    private PixelSize _size;
    private PixelSize _requestedSize;
    private PixelPoint _position;
    private bool _positioned;
    private bool _disposed;

    internal IosWindow(IosPlatform platform, PlatformWindowOptions options, IPlatformWindowClient client, IntPtr handle)
    {
        _platform = platform;
        Client = client;
        Handle = handle;
        Kind = options.Kind;
        Title = options.Title;
        Owner = options.Owner as IosWindow;
        IsFullScreen = Kind == PlatformWindowKind.TopLevel && Owner is null;
        double scale = platform.Density;
        if (IsFullScreen)
        {
            PixelRect area = platform.WorkArea;
            _size = new PixelSize(area.Width, area.Height);
            _position = new PixelPoint(area.X, area.Y);
        }
        else
        {
            _size = new PixelSize(Math.Max(1, (int)Math.Round(options.Width * scale)), Math.Max(1, (int)Math.Round(options.Height * scale)));
            _requestedSize = _size;
            if (options.Position is { } p)
            {
                _position = new PixelPoint((int)Math.Round(p.X * scale), (int)Math.Round(p.Y * scale));
                _positioned = true;
            }
        }
    }

    /// <summary>Gets the kind of window.</summary>
    public PlatformWindowKind Kind { get; }

    /// <summary>Gets the owner window, or null.</summary>
    public IosWindow? Owner { get; }

    /// <summary>Gets whether the window is a top-level window with an owner (a dialog).</summary>
    public bool IsOwned => Kind == PlatformWindowKind.TopLevel && Owner is not null;

    /// <summary>Gets whether the window always covers the screen.</summary>
    public bool IsFullScreen { get; }

    /// <summary>Gets the window's client (WPF's presentation source).</summary>
    public IPlatformWindowClient Client { get; }

    /// <summary>Gets whether the window is shown.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Gets whether WPF holds the pointer capture on this window.</summary>
    public bool HasCapture { get; private set; }

    /// <inheritdoc/>
    public string Title { get; set; }

    /// <inheritdoc/>
    public PixelSize ClientSize => _size;

    /// <inheritdoc/>
    public double Scale => _platform.Density;

    /// <inheritdoc/>
    public PixelPoint ScreenPosition => _position;

    /// <inheritdoc/>
    public IPlatformSurface Surface => this;

    /// <inheritdoc/>
    public IntPtr Handle { get; }

    internal bool Contains(double x, double y) =>
        x >= _position.X && y >= _position.Y && x < _position.X + _size.Width && y < _position.Y + _size.Height;

    /// <inheritdoc/>
    public void Show(bool activate = true)
    {
        if (_disposed)
        {
            return;
        }

        IsVisible = true;
        _platform.BringToFront(this);
        if (IsFullScreen)
        {
            PixelRect area = _platform.WorkArea;
            _size = new PixelSize(area.Width, area.Height);
            _position = new PixelPoint(area.X, area.Y);
        }
        else if (IsOwned && !_positioned)
        {
            Center();
        }

        Clamp();
        Client.OnResized(_size, Scale);
        if (activate && Kind == PlatformWindowKind.TopLevel)
        {
            _platform.Activate(this);
        }

        _platform.RequestCompose();
    }

    /// <inheritdoc/>
    public void Hide()
    {
        if (!IsVisible)
        {
            return;
        }

        IsVisible = false;
        if (_platform.ActiveWindow == this)
        {
            _platform.ActivateTopmost();
        }

        _platform.RequestCompose();
    }

    /// <inheritdoc/>
    public void Resize(double width, double height)
    {
        if (IsFullScreen)
        {
            // Refused: tell WPF the real size again (after this call, as a window manager would).
            _platform.PostInput(() => Client.OnResized(_size, Scale));
            return;
        }

        double scale = Scale;
        var size = new PixelSize(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        _requestedSize = size;
        if (size != _size)
        {
            _size = size;
            if (IsOwned && !_positioned)
            {
                Center();
            }

            Clamp();
            Client.OnResized(_size, scale);
            _platform.RequestCompose();
        }
    }

    /// <inheritdoc/>
    public void Move(double x, double y)
    {
        if (IsFullScreen)
        {
            return;
        }

        double scale = Scale;
        var position = new PixelPoint((int)Math.Round(x * scale), (int)Math.Round(y * scale));
        _positioned = true;
        if (position != _position)
        {
            _position = position;
            Clamp();
            Client.OnMoved(_position);
            _platform.RequestCompose();
        }
    }

    /// <inheritdoc/>
    public void SetCapture(bool capture) => HasCapture = capture;

    /// <inheritdoc/>
    public void SetCursor(PlatformCursor cursor)
    {
    }

    /// <inheritdoc/>
    public void SetTextInputArea(PixelRect area, int cursorOffset) =>
        _platform.View.SetTextInputArea(new PixelRect(area.X + _position.X, area.Y + _position.Y, area.Width, area.Height));

    /// <inheritdoc/>
    public void EndComposition()
    {
        // WPF ended the composition (focus or caret moved, text changed): the input method starts over.
        _platform.Ime.Reset();
        _platform.View.RestartInput();
    }

    /// <summary>Keeps a copy of a frame (any thread) and asks the view to compose the screen.</summary>
    public void Present(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        lock (_frameLock)
        {
            int length = width * 4 * height;
            if (_frame is null || _frame.Length < length)
            {
                _frame = new byte[length];
            }

            for (int y = 0; y < height; y++)
            {
                pixels.Slice(y * stride, width * 4).CopyTo(_frame.AsSpan(y * width * 4));
            }

            _frameWidth = width;
            _frameHeight = height;
        }

        _platform.RequestCompose();
    }

    /// <summary>Copies the window's frame into the screen's BGRA buffer, clipped to it.</summary>
    internal unsafe void Draw(byte* bits, int bufferWidth, int bufferHeight, int strideBytes)
    {
        lock (_frameLock)
        {
            if (_frame is null)
            {
                return;
            }

            int width = Math.Min(_frameWidth, _size.Width);
            int height = Math.Min(_frameHeight, _size.Height);
            int x0 = Math.Max(0, _position.X);
            int y0 = Math.Max(0, _position.Y);
            int x1 = Math.Min(bufferWidth, _position.X + width);
            int y1 = Math.Min(bufferHeight, _position.Y + height);
            if (x1 <= x0 || y1 <= y0)
            {
                return;
            }

            fixed (byte* frame = _frame)
            {
                int bytes = (x1 - x0) * 4;
                for (int y = y0; y < y1; y++)
                {
                    // BGRA premultiplied, as the layer's image (kCGImageAlphaPremultipliedFirst, 32-bit little-endian);
                    // frames are opaque.
                    byte* source = frame + ((y - _position.Y) * _frameWidth * 4) + ((x0 - _position.X) * 4);
                    byte* target = bits + (y * strideBytes) + (x0 * 4);
                    Buffer.MemoryCopy(source, target, bytes, bytes);
                }
            }
        }
    }

    /// <summary>Drops the copy of the last frame (memory is low while the window is not visible; it is rendered again when shown).</summary>
    internal void DropFrame()
    {
        lock (_frameLock)
        {
            _frame = null;
        }
    }

    /// <summary>
    /// After <see cref="Draw"/>: extends the window's edge pixels to the screen's edges, under the status bar, the sensor
    /// housing and the home indicator (a full-screen window lays out inside them). Returns the mean luminance (0..255) of the top and
    /// bottom rows, to pick the dark or light status bar, or -1 when nothing was drawn.
    /// </summary>
    internal unsafe (int Top, int Bottom) ExtendEdges(byte* bits, int bufferWidth, int bufferHeight, int strideBytes)
    {
        int x0, x1, y0, y1;
        lock (_frameLock)
        {
            if (_frame is null)
            {
                return (-1, -1);
            }

            x0 = Math.Max(0, _position.X);
            y0 = Math.Max(0, _position.Y);
            x1 = Math.Min(bufferWidth, _position.X + Math.Min(_frameWidth, _size.Width));
            y1 = Math.Min(bufferHeight, _position.Y + Math.Min(_frameHeight, _size.Height));
        }

        if (x1 <= x0 || y1 <= y0)
        {
            return (-1, -1);
        }

        for (int y = y0; y < y1; y++)
        {
            uint* row = (uint*)(bits + (y * strideBytes));
            new Span<uint>(row, x0).Fill(row[x0]);
            new Span<uint>(row + x1, bufferWidth - x1).Fill(row[x1 - 1]);
        }

        // Above and below: the color at the start of the edge row (a header's or a page's background), not the whole
        // row, which would smear whatever content is scrolled to the edge.
        uint topColor = ((uint*)(bits + (y0 * strideBytes)))[x0];
        for (int y = 0; y < y0; y++)
        {
            new Span<uint>(bits + (y * strideBytes), bufferWidth).Fill(topColor);
        }

        uint bottomColor = ((uint*)(bits + ((y1 - 1) * strideBytes)))[x0];
        for (int y = y1; y < bufferHeight; y++)
        {
            new Span<uint>(bits + (y * strideBytes), bufferWidth).Fill(bottomColor);
        }

        return (Luminance((uint*)(bits + (y0 * strideBytes)), bufferWidth), Luminance((uint*)(bits + ((y1 - 1) * strideBytes)), bufferWidth));
    }

    private static unsafe int Luminance(uint* row, int width)
    {
        long sum = 0;
        int count = 0;
        for (int x = 0; x < width; x += 8)
        {
            uint v = row[x];
            sum += (((v >> 16) & 0xFF) * 54) + (((v >> 8) & 0xFF) * 183) + ((v & 0xFF) * 19);
            count++;
        }

        return count == 0 ? -1 : (int)(sum / count / 256);
    }

    /// <summary>Gets the window's bounds on the screen (device pixels), as drawn.</summary>
    internal PixelRect Bounds => new(_position.X, _position.Y, _size.Width, _size.Height);

    /// <summary>The screen changed size: full-screen windows follow it, others stay on it.</summary>
    internal void OnScreenChanged()
    {
        if (IsFullScreen)
        {
            PixelRect area = _platform.WorkArea;
            var size = new PixelSize(area.Width, area.Height);
            var position = new PixelPoint(area.X, area.Y);
            if (position != _position)
            {
                _position = position;
                Client.OnMoved(_position);
            }

            if (size != _size)
            {
                _size = size;
                Client.OnResized(_size, Scale);
            }

            return;
        }

        // A dialog gets back the size it asked for (the keyboard closed), else fits the work area again.
        PixelSize sizeBefore = _size;
        if (Kind == PlatformWindowKind.TopLevel)
        {
            _size = _requestedSize;
        }

        if (IsOwned && !_positioned)
        {
            Center();
        }

        PixelPoint before = _position;
        Clamp();
        if (before != _position)
        {
            Client.OnMoved(_position);
        }

        if (sizeBefore != _size)
        {
            Client.OnResized(_size, Scale);
        }
    }

    private void Center()
    {
        PixelRect area = _platform.WorkArea;
        _position = new PixelPoint(area.X + Math.Max(0, (area.Width - _size.Width) / 2), area.Y + Math.Max(0, (area.Height - _size.Height) / 2));
    }

    private void Clamp()
    {
        if (Kind != PlatformWindowKind.TopLevel || IsFullScreen)
        {
            return;
        }

        // A dialog larger than the work area is made to fit it (it lays out at the size it gets).
        PixelRect area = _platform.WorkArea;
        _size = new PixelSize(Math.Min(_size.Width, area.Width), Math.Min(_size.Height, area.Height));
        int x = Math.Clamp(_position.X, area.X, Math.Max(area.X, area.X + area.Width - _size.Width));
        int y = Math.Clamp(_position.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - _size.Height));
        _position = new PixelPoint(x, y);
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
        _platform.Remove(this);
        Client.OnClosed();
    }
}
