// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using WpfNt.Platform.Web;
using WpfNt.Platform.Windowing;

namespace Microsoft.Web.WebView2.Core;

/// <summary>
/// The hosting side of a web view: visibility, bounds, zoom, focus and background. WPF NT's WebView2 controls own
/// one each and place it over their element.
/// </summary>
public class CoreWebView2Controller
{
    private readonly ControllerClient _client;
    private bool _isVisible = true;
    private Rectangle _bounds;
    private double _zoomFactor = 1;
    private double _rasterizationScale = 1;
    private Color _background = Color.White;
    private bool _closed;

    internal CoreWebView2Controller(CoreWebView2Environment environment, IPlatformWebContext context, CoreWebView2ControllerOptions? options, SynchronizationContext? synchronizationContext)
    {
        _client = new ControllerClient(synchronizationContext);
        View = context.CreateView(_client);
        string profileName = options?.ProfileName ?? "";
        var cookies = new CoreWebView2CookieManager(context);
        var profile = new CoreWebView2Profile(profileName.Length == 0 ? "Default" : profileName, options?.IsInPrivateModeEnabled ?? false, Path.Combine(environment.UserDataFolder, "EBWebView", profileName.Length == 0 ? "Default" : profileName), cookies);
        CoreWebView2 = new CoreWebView2(environment, this, View, cookies, profile);
        _client.Core = CoreWebView2;
        _client.Controller = this;
        if (options is not null && options.DefaultBackgroundColor != Color.White)
        {
            DefaultBackgroundColor = options.DefaultBackgroundColor;
        }
    }

    /// <summary>The engine's view (frames and input for the controls).</summary>
    internal IPlatformWebView View { get; }

    /// <summary>A new frame is ready (frame-presenting engines); raised on the controller's thread.</summary>
    internal event Action? FrameReady;

    /// <summary>The page asks for another cursor; raised on the controller's thread.</summary>
    internal event Action<PlatformWebCursor>? CursorChanged;

    /// <summary>A &lt;select&gt; list opens (frame-presenting engines); raised on the controller's thread.</summary>
    internal event Action<IReadOnlyList<PlatformWebMenuItem>, PlatformWebRect, Action<int>>? OptionMenuRequested;

    internal void RaiseFrameReady() => FrameReady?.Invoke();

    internal void RaiseCursorChanged(PlatformWebCursor cursor) => CursorChanged?.Invoke(cursor);

    internal void RaiseOptionMenu(IReadOnlyList<PlatformWebMenuItem> items, PlatformWebRect bounds, Action<int> choose)
    {
        if (OptionMenuRequested is { } handler)
        {
            handler(items, bounds, choose);
        }
        else
        {
            choose(-1);
        }
    }

    /// <summary>Places the view: position in the window's client area and size in logical units, and the window's scale.</summary>
    internal void SetPlacement(double x, double y, double width, double height, double scale)
    {
        ThrowIfClosed();
        _rasterizationScale = scale;
        _bounds = new Rectangle((int)Math.Round(x * scale), (int)Math.Round(y * scale), (int)Math.Round(width * scale), (int)Math.Round(height * scale));
        View.SetBounds(x, y, width, height, scale);
    }

    /// <summary>For native-view engines: the window the view is a child of.</summary>
    internal void SetHostWindow(IPlatformWindow? window) => View.SetHost(window);

    /// <summary>Gets the web view.</summary>
    public CoreWebView2 CoreWebView2 { get; }

    /// <summary>Gets or sets whether the web view is shown.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            ThrowIfClosed();
            if (_isVisible != value)
            {
                _isVisible = value;
                View.SetVisible(value);
            }
        }
    }

    /// <summary>Gets or sets the bounds in device pixels, relative to the parent window.</summary>
    public Rectangle Bounds
    {
        get => _bounds;
        set
        {
            ThrowIfClosed();
            _bounds = value;
            double scale = _rasterizationScale;
            View.SetBounds(value.X / scale, value.Y / scale, value.Width / scale, value.Height / scale, scale);
        }
    }

    /// <summary>Gets or sets how bounds are interpreted (WPF NT always uses the rasterization scale).</summary>
    public CoreWebView2BoundsMode BoundsMode { get; set; } = CoreWebView2BoundsMode.UseRawPixels;

    /// <summary>Gets or sets the scale of the content (device pixels per logical unit).</summary>
    public double RasterizationScale
    {
        get => _rasterizationScale;
        set
        {
            if (_rasterizationScale != value)
            {
                _rasterizationScale = value;
                RasterizationScaleChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets or sets whether the scale follows the monitor (the controls set it from WPF's DPI).</summary>
    public bool ShouldDetectMonitorScaleChanges { get; set; } = true;

    /// <summary>Gets or sets the zoom (1 is 100%).</summary>
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            ThrowIfClosed();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (_zoomFactor != value)
            {
                _zoomFactor = value;
                View.SetZoom(value);
                ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets or sets the parent window handle (WPF NT does not place the view in it).</summary>
    public IntPtr ParentWindow { get; set; }

    /// <summary>Gets or sets the color behind the page; only fully opaque or fully transparent colors.</summary>
    public Color DefaultBackgroundColor
    {
        get => _background;
        set
        {
            ThrowIfClosed();
            if (value.A != 0 && value.A != 255)
            {
                throw new ArgumentException("WebView2 supports only opaque or fully transparent background colors.", nameof(value));
            }

            _background = value;
            View.SetBackgroundColor((uint)value.ToArgb());
        }
    }

    /// <summary>Gets or sets whether files can be dropped on the page (not supported: drops are not forwarded).</summary>
    public bool AllowExternalDrop { get; set; }

    /// <summary>Raised when <see cref="ZoomFactor"/> changes.</summary>
    public event EventHandler<object>? ZoomFactorChanged;

    /// <summary>Raised when the page asks to move the focus out.</summary>
    public event EventHandler<CoreWebView2MoveFocusRequestedEventArgs>? MoveFocusRequested;

    /// <summary>Raised when the page gets the focus.</summary>
    public event EventHandler<object>? GotFocus;

    /// <summary>Raised when the page loses the focus.</summary>
    public event EventHandler<object>? LostFocus;

    /// <summary>Raised for keys offered to the host (see <see cref="CoreWebView2AcceleratorKeyPressedEventArgs"/>).</summary>
    public event EventHandler<CoreWebView2AcceleratorKeyPressedEventArgs>? AcceleratorKeyPressed;

    /// <summary>Raised when <see cref="RasterizationScale"/> changes.</summary>
    public event EventHandler<object>? RasterizationScaleChanged;

    /// <summary>Gives the page the keyboard focus.</summary>
    public void MoveFocus(CoreWebView2MoveFocusReason reason)
    {
        ThrowIfClosed();
        View.SetFocus(true);
        GotFocus?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes the keyboard focus from the page (WPF NT's controls call it when they lose the focus).</summary>
    internal void LoseFocus()
    {
        if (!_closed)
        {
            View.SetFocus(false);
            LostFocus?.Invoke(this, EventArgs.Empty);
        }
    }

    internal bool RaiseAcceleratorKey(CoreWebView2KeyEventKind kind, uint virtualKey)
    {
        if (AcceleratorKeyPressed is null)
        {
            return false;
        }

        var args = new CoreWebView2AcceleratorKeyPressedEventArgs(kind, virtualKey);
        AcceleratorKeyPressed(this, args);
        return args.Handled;
    }

    internal bool RaiseMoveFocusRequested(CoreWebView2MoveFocusReason reason)
    {
        var args = new CoreWebView2MoveFocusRequestedEventArgs(reason);
        MoveFocusRequested?.Invoke(this, args);
        return args.Handled;
    }

    /// <summary>Tells the view its window moved (nothing to do: positions are relative to the window).</summary>
    public void NotifyParentWindowPositionChanged()
    {
    }

    /// <summary>Sets the bounds and the zoom together.</summary>
    public void SetBoundsAndZoomFactor(Rectangle Bounds, double ZoomFactor)
    {
        this.Bounds = Bounds;
        this.ZoomFactor = ZoomFactor;
    }

    /// <summary>Closes the web view: its engine view is released and its CoreWebView2 can no longer be used.</summary>
    public void Close()
    {
        if (!_closed)
        {
            _closed = true;
            CoreWebView2.MarkClosed();
            View.Dispose();
        }
    }

    internal bool IsClosed => _closed;

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new InvalidOperationException("The CoreWebView2Controller has been closed.");
        }
    }
}
