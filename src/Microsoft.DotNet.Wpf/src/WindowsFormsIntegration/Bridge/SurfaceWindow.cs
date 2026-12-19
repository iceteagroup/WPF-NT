// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Threading;
using System.Windows.Forms.Platform;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

/// <summary>
/// A winforms-nt top-level surface (<see cref="IPlatformWindow"/>) shown by WPF. The back buffer winforms-nt presents
/// is copied into a <see cref="WriteableBitmap"/> that a <see cref="SurfaceElement"/> draws; the element's WPF input
/// events go back to winforms-nt through the <see cref="IPlatformWindowSink"/>. Subclasses decide where the element
/// lives: in a <see cref="WindowsFormsHost"/>, a WPF popup or a WPF window.
/// </summary>
internal abstract class SurfaceWindow : IPlatformWindow
{
    private static long s_nextHandle = 0x5750_0000;
    private SD.Rectangle _bounds;
    private bool _winFormsCapture;

    protected SurfaceWindow(BridgePlatform platform, PlatformWindowOptions options, IPlatformWindowSink sink)
    {
        Platform = platform;
        Options = options;
        Sink = sink;
        _bounds = options.Bounds;
        Title = options.Title;
        TopMostValue = options.TopMost;
        MinimumSize = options.MinimumSize;
        MaximumSize = options.MaximumSize;
        NativeHandle = (nint)Interlocked.Increment(ref s_nextHandle);
        Element = new SurfaceElement(this);
    }

    internal BridgePlatform Platform { get; }

    internal PlatformWindowOptions Options { get; }

    internal IPlatformWindowSink Sink { get; }

    /// <summary>The WPF element that shows the surface and receives input.</summary>
    internal SurfaceElement Element { get; }

    /// <summary>The last presented frame.</summary>
    internal WriteableBitmap? Bitmap { get; private set; }

    /// <summary>How many frames winforms-nt presented (tests).</summary>
    internal int PresentCount { get; private set; }

    internal bool IsDisposed { get; private set; }

    protected bool TopMostValue { get; set; }

    /// <summary>A managed identifier (not a native handle) that maps a winforms-nt control back to its surface.</summary>
    public nint NativeHandle { get; }

    public SD.Rectangle Bounds
    {
        get => _bounds;
        set
        {
            if (_bounds != value)
            {
                _bounds = value;
                OnBoundsSet();
            }
        }
    }

    public float Scale => (float)Element.DpiScale;

    public string Title { get; set; }

    public bool Visible { get; protected set; }

    public virtual FormWindowState WindowState { get; set; }

    public virtual bool TopMost
    {
        get => TopMostValue;
        set => TopMostValue = value;
    }

    public virtual double Opacity
    {
        get => Element.Opacity;
        set => Element.Opacity = value;
    }

    public SD.Size MinimumSize { get; set; }

    public SD.Size MaximumSize { get; set; }

    public abstract void Show(bool activate);

    public abstract void Hide();

    public abstract void Activate();

    /// <summary>winforms-nt moved or resized the surface (<see cref="Bounds"/> was set).</summary>
    protected virtual void OnBoundsSet()
    {
    }

    /// <summary>The bridge moved or resized the surface: tells winforms-nt.</summary>
    internal void ReportBounds(SD.Rectangle bounds)
    {
        if (_bounds == bounds || IsDisposed)
        {
            return;
        }

        _bounds = bounds;
        Sink.OnBoundsChanged(bounds);
    }

    public void Present(SD.Bitmap surface, SD.Rectangle dirty)
    {
        if (IsDisposed)
        {
            return;
        }

        int width = surface.Width;
        int height = surface.Height;
        var full = new SD.Rectangle(0, 0, width, height);
        if (Bitmap is null || Bitmap.PixelWidth != width || Bitmap.PixelHeight != height)
        {
            double dpi = 96.0 * Scale;
            Bitmap = new WriteableBitmap(width, height, dpi, dpi, PixelFormats.Bgra32, null);
            dirty = full;
            Element.OnBitmapChanged();
        }

        dirty.Intersect(full);
        if (dirty.Width <= 0 || dirty.Height <= 0)
        {
            return;
        }

        SDI.BitmapData data = surface.LockBits(dirty, SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
        try
        {
            Bitmap.WritePixels(new Int32Rect(dirty.X, dirty.Y, dirty.Width, dirty.Height), data.Scan0, data.Stride * dirty.Height, data.Stride);
        }
        finally
        {
            surface.UnlockBits(data);
        }

        PresentCount++;
        Element.InvalidateVisual();
    }

    public void SetIcon(SD.Bitmap? icon)
    {
    }

    public void SetCursor(PlatformCursorShape shape, SD.Bitmap? custom = null, SD.Point hotSpot = default)
        => Element.Cursor = InputMapping.ToCursor(shape);

    public void SetMouseCapture(bool capture)
    {
        _winFormsCapture = capture;
        if (capture)
        {
            Element.CaptureMouse();
        }
        else if (Element.IsMouseCaptured && Mouse.LeftButton != MouseButtonState.Pressed && Mouse.RightButton != MouseButtonState.Pressed)
        {
            Element.ReleaseMouseCapture();
        }
    }

    /// <summary>Whether winforms-nt asked for the mouse capture.</summary>
    internal bool WinFormsCapture => _winFormsCapture;

    public void StartTextInput(SD.Rectangle caret)
    {
    }

    public void StopTextInput()
    {
    }

    /// <summary>Called before a mouse press is forwarded (activation, focus). Returns <see langword="true"/> when handled.</summary>
    internal virtual bool OnMouseDownPreview(SD.Point location, MouseButtons button) => false;

    /// <summary>Called on a mouse move; returns <see langword="true"/> when the bridge handled it (a window drag).</summary>
    internal virtual bool OnMouseMovePreview(SD.Point location) => false;

    /// <summary>Called on a mouse release; returns <see langword="true"/> when the bridge handled it.</summary>
    internal virtual bool OnMouseUpPreview(SD.Point location, MouseButtons button) => false;

    /// <summary>A key went down on the element. Returns <see langword="true"/> when the bridge handled it (focus navigation).</summary>
    internal virtual bool OnKeyDownPreview(KeyEventArgs e) => false;

    /// <summary>The element got or lost the WPF keyboard focus.</summary>
    internal virtual void OnKeyboardFocusChanged(bool focused)
    {
    }

    /// <summary>Makes sure the winforms-nt window is active before input (keyboard focus is in the element).</summary>
    internal virtual void EnsureActive()
    {
    }

    public virtual void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        Visible = false;
        Platform.Remove(this);
    }
}
