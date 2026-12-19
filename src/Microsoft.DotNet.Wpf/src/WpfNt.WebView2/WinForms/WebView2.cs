// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WpfNt.Platform.Web;

namespace Microsoft.Web.WebView2.WinForms;

/// <summary>
/// A web view in Windows Forms (winforms-nt, docs/INTEROP.md), the thin variant of WPF NT's WebView2
/// (docs/WEBVIEW.md): it paints the frames of frame-presenting engines (WebKitGTK) and forwards mouse, wheel and
/// keyboard input. Native-view engines (WKWebView, Android's WebView) are not shown in Windows Forms.
/// </summary>
public class WebView2 : Control, ISupportInitialize
{
    private Task? _initTask;
    private CoreWebView2Controller? _controller;
    private Bitmap? _frame;
    private Uri? _source;
    private double _zoomFactor = 1;
    private Color _defaultBackgroundColor = Color.White;
    private bool _updatingSource;
    private Keys _devToolsKey;

    /// <summary>Creates the control.</summary>
    public WebView2()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
    }

    /// <summary>Gets or sets the properties of the environment the control creates for itself.</summary>
    [Browsable(false)]
    public CoreWebView2CreationProperties? CreationProperties { get; set; }

    /// <summary>Gets the web view, or null before the initialization completed.</summary>
    [Browsable(false)]
    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;

    /// <summary>Gets or sets the URI shown; setting it starts the initialization and navigates.</summary>
    public Uri? Source
    {
        get => _source;
        set
        {
            if (value is null || !value.IsAbsoluteUri)
            {
                throw new ArgumentException("The source must be an absolute URI.", nameof(value));
            }

            _source = value;
            if (_updatingSource)
            {
                return;
            }

            if (CoreWebView2 is { } core)
            {
                if (core.Source != value.AbsoluteUri)
                {
                    core.Navigate(value.AbsoluteUri);
                }
            }
            else
            {
                _ = EnsureCoreWebView2Async();
            }
        }
    }

    /// <summary>Gets or sets the zoom.</summary>
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            _zoomFactor = value;
            if (_controller is { IsClosed: false } controller)
            {
                controller.ZoomFactor = value;
            }
        }
    }

    /// <summary>Gets or sets the color behind the page.</summary>
    public Color DefaultBackgroundColor
    {
        get => _defaultBackgroundColor;
        set
        {
            _defaultBackgroundColor = value;
            if (_controller is { IsClosed: false } controller)
            {
                controller.DefaultBackgroundColor = value;
            }

            Invalidate();
        }
    }

    /// <summary>Gets or sets whether files can be dropped on the page (not forwarded).</summary>
    public bool AllowExternalDrop { get; set; } = true;

    /// <summary>Gets whether the history can go back.</summary>
    [Browsable(false)]
    public bool CanGoBack => CoreWebView2?.CanGoBack ?? false;

    /// <summary>Gets whether the history can go forward.</summary>
    [Browsable(false)]
    public bool CanGoForward => CoreWebView2?.CanGoForward ?? false;

    /// <summary>Raised when the initialization ended.</summary>
    public event EventHandler<CoreWebView2InitializationCompletedEventArgs>? CoreWebView2InitializationCompleted;

    /// <summary>Raised before a navigation.</summary>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    /// <summary>Raised when a navigation ended.</summary>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>Raised when the page posts a message.</summary>
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary>Raised when the source changed.</summary>
    public event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    /// <summary>Raised when the new document starts loading.</summary>
    public event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    /// <summary>Raised when the zoom changed.</summary>
    public event EventHandler<EventArgs>? ZoomFactorChanged;

    /// <summary>Initializes the web view with the default environment (or the one of <see cref="CreationProperties"/>).</summary>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null) => EnsureCoreWebView2Async(environment, null);

    /// <summary>Initializes the web view; later calls return the same task.</summary>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment, CoreWebView2ControllerOptions? controllerOptions)
        => _initTask ??= InitializeAsync(environment, controllerOptions);

    private async Task InitializeAsync(CoreWebView2Environment? environment, CoreWebView2ControllerOptions? controllerOptions)
    {
        try
        {
            environment ??= CreationProperties is { } properties
                ? await properties.CreateEnvironmentAsync().ConfigureAwait(true)
                : await CoreWebView2Environment.CreateAsync().ConfigureAwait(true);
            if (controllerOptions is null && CreationProperties is { } creation)
            {
                controllerOptions = creation.CreateCoreWebView2ControllerOptions(environment);
            }

            CoreWebView2Controller controller = environment.CreateController(controllerOptions);
            _controller = controller;
            controller.DefaultBackgroundColor = _defaultBackgroundColor;
            if (_zoomFactor != 1)
            {
                controller.ZoomFactor = _zoomFactor;
            }

            controller.ZoomFactorChanged += (_, _) =>
            {
                _zoomFactor = controller.ZoomFactor;
                ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
            };
            controller.FrameReady += OnFrameReady;
            controller.CursorChanged += cursor => Cursor = cursor switch
            {
                PlatformWebCursor.Hand => Cursors.Hand,
                PlatformWebCursor.IBeam => Cursors.IBeam,
                _ => Cursors.Default,
            };
            CoreWebView2 core = controller.CoreWebView2;
            core.NavigationStarting += (_, e) => NavigationStarting?.Invoke(this, e);
            core.NavigationCompleted += (_, e) => NavigationCompleted?.Invoke(this, e);
            core.ContentLoading += (_, e) => ContentLoading?.Invoke(this, e);
            core.WebMessageReceived += (_, e) => WebMessageReceived?.Invoke(this, e);
            core.SourceChanged += (_, e) =>
            {
                if (Uri.TryCreate(core.Source, UriKind.Absolute, out Uri? uri))
                {
                    _updatingSource = true;
                    try
                    {
                        Source = uri;
                    }
                    finally
                    {
                        _updatingSource = false;
                    }
                }

                SourceChanged?.Invoke(this, e);
            };
            UpdatePlacement();
        }
        catch (Exception e)
        {
            CoreWebView2InitializationCompleted?.Invoke(this, new CoreWebView2InitializationCompletedEventArgs(e));
            throw;
        }

        CoreWebView2InitializationCompleted?.Invoke(this, new CoreWebView2InitializationCompletedEventArgs());
        if (_source is { } source)
        {
            _controller.CoreWebView2.Navigate(source.AbsoluteUri);
        }
    }

    /// <summary>Runs a script.</summary>
    public Task<string> ExecuteScriptAsync(string script) => (CoreWebView2 ?? throw new InvalidOperationException("The WebView2 control is not initialized yet.")).ExecuteScriptAsync(script);

    /// <summary>Goes back.</summary>
    public void GoBack() => CoreWebView2?.GoBack();

    /// <summary>Goes forward.</summary>
    public void GoForward() => CoreWebView2?.GoForward();

    /// <summary>Reloads.</summary>
    public void Reload() => CoreWebView2?.Reload();

    /// <summary>Stops loading.</summary>
    public void Stop() => CoreWebView2?.Stop();

    /// <summary>Shows an HTML document.</summary>
    public void NavigateToString(string htmlContent) => (CoreWebView2 ?? throw new InvalidOperationException("The WebView2 control is not initialized yet.")).NavigateToString(htmlContent);

    /// <inheritdoc/>
    public void BeginInit()
    {
    }

    /// <inheritdoc/>
    public void EndInit()
    {
    }

    private void UpdatePlacement()
    {
        if (_controller is { IsClosed: false } controller)
        {
            controller.SetPlacement(0, 0, Math.Max(1, Width), Math.Max(1, Height), 1);
        }
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdatePlacement();
    }

    /// <inheritdoc/>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (_controller is { IsClosed: false } controller)
        {
            controller.IsVisible = Visible;
        }
    }

    private void OnFrameReady()
    {
        if (_controller is not { IsClosed: false } controller)
        {
            return;
        }

        controller.View.ReadFrame((pixels, width, height, stride, dirty) =>
        {
            if (_frame is null || _frame.Width != width || _frame.Height != height)
            {
                _frame?.Dispose();
                _frame = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                dirty = new WpfNt.Platform.PixelRect(0, 0, width, height);
            }

            if (dirty.Width <= 0 || dirty.Height <= 0)
            {
                return;
            }

            var rect = new Rectangle(dirty.X, dirty.Y, dirty.Width, dirty.Height);
            BitmapData data = _frame.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte[] row = new byte[dirty.Width * 4];
                for (int y = 0; y < dirty.Height; y++)
                {
                    Marshal.Copy(pixels + ((dirty.Y + y) * stride) + (dirty.X * 4), row, 0, row.Length);
                    Marshal.Copy(row, 0, data.Scan0 + (y * data.Stride), row.Length);
                }
            }
            finally
            {
                _frame.UnlockBits(data);
            }

            Invalidate(rect);
        });
    }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        if (_frame is not null)
        {
            e.Graphics.DrawImage(_frame, 0, 0, _frame.Width, _frame.Height);
        }
        else
        {
            using var brush = new SolidBrush(_defaultBackgroundColor);
            e.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    private PlatformWebModifiers Modifiers()
    {
        PlatformWebModifiers m = PlatformWebModifiers.None;
        Keys keys = ModifierKeys;
        if ((keys & Keys.Shift) != 0)
        {
            m |= PlatformWebModifiers.Shift;
        }

        if ((keys & Keys.Control) != 0)
        {
            m |= PlatformWebModifiers.Control;
        }

        if ((keys & Keys.Alt) != 0)
        {
            m |= PlatformWebModifiers.Alt;
        }

        MouseButtons buttons = MouseButtons;
        if ((buttons & MouseButtons.Left) != 0)
        {
            m |= PlatformWebModifiers.LeftButton;
        }

        if ((buttons & MouseButtons.Right) != 0)
        {
            m |= PlatformWebModifiers.RightButton;
        }

        return m;
    }

    private void Pointer(PlatformWebPointerKind kind, MouseEventArgs e, double wheel = 0)
    {
        if (_controller is not { IsClosed: false } controller)
        {
            return;
        }

        int button = e.Button switch
        {
            MouseButtons.Left => 1,
            MouseButtons.Middle => 2,
            MouseButtons.Right => 3,
            MouseButtons.XButton1 => 4,
            MouseButtons.XButton2 => 5,
            _ => 0,
        };
        controller.View.SendPointer(new PlatformWebPointerEvent(kind, e.X, e.Y, button, e.Clicks, 0, wheel, Modifiers()));
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        Pointer(PlatformWebPointerKind.Down, e);
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Pointer(PlatformWebPointerKind.Up, e);
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Pointer(PlatformWebPointerKind.Move, e);
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Pointer(PlatformWebPointerKind.Wheel, e, e.Delta / 120.0);
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _controller?.LoseFocus();
    }

    /// <inheritdoc/>
    protected override bool IsInputKey(Keys keyData) => true;

    /// <summary>Gets whether a key opens the developer tools in Edge: F12 or Ctrl+Shift+I.</summary>
    internal static bool IsDevToolsKey(Keys keyData)
        => keyData == Keys.F12 || keyData == (Keys.I | Keys.Control | Keys.Shift);

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && _controller is { IsClosed: false } devTools && IsDevToolsKey(e.KeyData)
            && devTools.CoreWebView2.Settings.AreDevToolsEnabled && devTools.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled)
        {
            // Edge's DevTools shortcuts (F12, Ctrl+Shift+I), as in the WPF control: WebKit has none of its own.
            _devToolsKey = e.KeyCode;
            e.Handled = true;
            try
            {
                devTools.CoreWebView2.OpenDevToolsWindow();
            }
            catch (NotSupportedException ex)
            {
                // An engine that cannot open them from code: a key press does not end the application.
                WebViewTrace.Write("WinForms WebView2: " + ex.Message);
            }

            return;
        }

        if (!e.Handled && _controller is { IsClosed: false } controller && KeyName(e.KeyCode, e.Control || e.Alt) is { } name)
        {
            controller.View.SendKey(new PlatformWebKeyEvent(name, true, false, Modifiers()));
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_devToolsKey != Keys.None && e.KeyCode == _devToolsKey)
        {
            // The key up of a shortcut that opened the developer tools.
            _devToolsKey = Keys.None;
            e.Handled = true;
            return;
        }

        if (!e.Handled && _controller is { IsClosed: false } controller && KeyName(e.KeyCode, true) is { } name)
        {
            controller.View.SendKey(new PlatformWebKeyEvent(name, false, false, Modifiers()));
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (!e.Handled && e.KeyChar >= ' ' && e.KeyChar != '\u007f' && _controller is { IsClosed: false } controller && (ModifierKeys & (Keys.Control | Keys.Alt)) == 0)
        {
            controller.View.SendText(e.KeyChar.ToString());
            e.Handled = true;
        }
    }

    private static string? KeyName(Keys key, bool withModifier) => key switch
    {
        Keys.Enter => "Enter",
        Keys.Tab => "Tab",
        Keys.Back => "Backspace",
        Keys.Escape => "Escape",
        Keys.Delete => "Delete",
        Keys.Insert => "Insert",
        Keys.Home => "Home",
        Keys.End => "End",
        Keys.PageUp => "PageUp",
        Keys.PageDown => "PageDown",
        Keys.Left => "ArrowLeft",
        Keys.Up => "ArrowUp",
        Keys.Right => "ArrowRight",
        Keys.Down => "ArrowDown",
        >= Keys.F1 and <= Keys.F24 => "F" + (key - Keys.F1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
        >= Keys.A and <= Keys.Z when withModifier => ((char)('a' + (key - Keys.A))).ToString(),
        >= Keys.D0 and <= Keys.D9 when withModifier => ((char)('0' + (key - Keys.D0))).ToString(),
        _ => null,
    };

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller?.Close();
            _controller = null;
            _frame?.Dispose();
            _frame = null;
        }

        base.Dispose(disposing);
    }
}

/// <summary>The environment and profile a <see cref="WebView2"/> creates for itself.</summary>
public class CoreWebView2CreationProperties
{
    /// <summary>Gets or sets the browser folder (ignored on WPF NT).</summary>
    public string? BrowserExecutableFolder { get; set; }

    /// <summary>Gets or sets the user data folder.</summary>
    public string? UserDataFolder { get; set; }

    /// <summary>Gets or sets the language.</summary>
    public string? Language { get; set; }

    /// <summary>Gets or sets browser arguments (ignored).</summary>
    public string? AdditionalBrowserArguments { get; set; }

    /// <summary>Gets or sets the profile name.</summary>
    public string? ProfileName { get; set; }

    /// <summary>Gets or sets InPrivate mode.</summary>
    public bool? IsInPrivateModeEnabled { get; set; }

    /// <summary>Gets or sets the script locale (ignored).</summary>
    public string? ScriptLocale { get; set; }

    internal Task<CoreWebView2Environment> CreateEnvironmentAsync()
        => CoreWebView2Environment.CreateAsync(BrowserExecutableFolder, UserDataFolder, new CoreWebView2EnvironmentOptions(AdditionalBrowserArguments, Language));

    internal CoreWebView2ControllerOptions CreateCoreWebView2ControllerOptions(CoreWebView2Environment environment)
    {
        CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = ProfileName;
        options.IsInPrivateModeEnabled = IsInPrivateModeEnabled ?? false;
        options.ScriptLocale = ScriptLocale;
        return options;
    }
}
