// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using MS.Internal.WpfNt.Hosting;
using WpfNt.Platform.Web;
using WpfNt.Platform.Windowing;

namespace Microsoft.Web.WebView2.Wpf;

/// <summary>
/// A web view in WPF (docs/WEBVIEW.md). Like Microsoft's control it derives from <see cref="HwndHost"/>; on WPF NT
/// no child window is created: with frame-presenting engines (WebKitGTK) the control draws the page itself and
/// forwards WPF's pointer, keyboard and focus input to it, so the page composes with WPF content (clipping,
/// transforms, opacity); with native-view engines (WKWebView, Android's WebView) the engine's view is placed over
/// the control.
/// </summary>
public class WebView2 : HwndHost, IWebView2, ISidewaysWheelTarget
{
    /// <summary>Identifies <see cref="CreationProperties"/>.</summary>
    public static readonly DependencyProperty CreationPropertiesProperty = DependencyProperty.Register(
        nameof(CreationProperties), typeof(CoreWebView2CreationProperties), typeof(WebView2), new PropertyMetadata(null, OnCreationPropertiesChanged));

    /// <summary>Identifies <see cref="Source"/>.</summary>
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(Uri), typeof(WebView2), new PropertyMetadata(null, OnSourceChanged), ValidateSource);

    /// <summary>Identifies <see cref="CanGoBack"/>.</summary>
    public static readonly DependencyProperty CanGoBackProperty = DependencyProperty.Register(
        nameof(CanGoBack), typeof(bool), typeof(WebView2), new PropertyMetadata(false));

    /// <summary>Identifies <see cref="CanGoForward"/>.</summary>
    public static readonly DependencyProperty CanGoForwardProperty = DependencyProperty.Register(
        nameof(CanGoForward), typeof(bool), typeof(WebView2), new PropertyMetadata(false));

    /// <summary>Identifies <see cref="ZoomFactor"/>.</summary>
    public static readonly DependencyProperty ZoomFactorProperty = DependencyProperty.Register(
        nameof(ZoomFactor), typeof(double), typeof(WebView2), new PropertyMetadata(1.0, OnZoomFactorChanged), ValidateZoomFactor);

    /// <summary>Identifies <see cref="DefaultBackgroundColor"/>.</summary>
    public static readonly DependencyProperty DefaultBackgroundColorProperty = DependencyProperty.Register(
        nameof(DefaultBackgroundColor), typeof(System.Drawing.Color), typeof(WebView2), new PropertyMetadata(System.Drawing.Color.White, OnDefaultBackgroundColorChanged));

    /// <summary>Identifies <see cref="DesignModeForegroundColor"/>.</summary>
    public static readonly DependencyProperty DesignModeForegroundColorProperty = DependencyProperty.Register(
        nameof(DesignModeForegroundColor), typeof(System.Drawing.Color), typeof(WebView2), new PropertyMetadata(System.Drawing.Color.Black));

    /// <summary>Identifies <see cref="AllowExternalDrop"/>.</summary>
    public static readonly DependencyProperty AllowExternalDropProperty = DependencyProperty.Register(
        nameof(AllowExternalDrop), typeof(bool), typeof(WebView2), new PropertyMetadata(true));

    private Task? _initTask;
    private CoreWebView2Controller? _controller;
    private WriteableBitmap? _bitmap;
    private bool _updatingSource;
    private bool _disposed;
    private Rect _placement = Rect.Empty;
    private double _placementScale;
    private PresentationSource? _hostSource;
    private readonly HashSet<Key> _keysDown = new();
    private PlatformWebModifiers _buttons;

    static WebView2()
    {
        FocusableProperty.OverrideMetadata(typeof(WebView2), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(WebView2), new FrameworkPropertyMetadata(true));
    }

    /// <summary>Creates the control.</summary>
    public WebView2()
    {
        LayoutUpdated += (_, _) => UpdatePlacement();
        IsVisibleChanged += (_, _) =>
        {
            if (_controller is { IsClosed: false } controller)
            {
                controller.IsVisible = IsVisible;
            }
        };
        PresentationSource.AddSourceChangedHandler(this, (_, e) => OnPresentationSourceChanged(e.NewSource));
    }

    // Properties.

    /// <summary>Gets or sets the properties of the environment the control creates for itself (before initialization).</summary>
    public CoreWebView2CreationProperties? CreationProperties
    {
        get => (CoreWebView2CreationProperties?)GetValue(CreationPropertiesProperty);
        set => SetValue(CreationPropertiesProperty, value);
    }

    /// <summary>Gets or sets the URI shown; setting it starts the initialization and navigates.</summary>
    public Uri? Source
    {
        get => (Uri?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Gets whether the history can go back.</summary>
    [Browsable(false)]
    public bool CanGoBack => (bool)GetValue(CanGoBackProperty);

    /// <summary>Gets whether the history can go forward.</summary>
    [Browsable(false)]
    public bool CanGoForward => (bool)GetValue(CanGoForwardProperty);

    /// <summary>Gets or sets the zoom (1 is 100%).</summary>
    public double ZoomFactor
    {
        get => (double)GetValue(ZoomFactorProperty);
        set => SetValue(ZoomFactorProperty, value);
    }

    /// <summary>Gets or sets the color behind the page.</summary>
    public System.Drawing.Color DefaultBackgroundColor
    {
        get => (System.Drawing.Color)GetValue(DefaultBackgroundColorProperty);
        set => SetValue(DefaultBackgroundColorProperty, value);
    }

    /// <summary>Gets or sets the foreground color in design mode.</summary>
    public System.Drawing.Color DesignModeForegroundColor
    {
        get => (System.Drawing.Color)GetValue(DesignModeForegroundColorProperty);
        set => SetValue(DesignModeForegroundColorProperty, value);
    }

    /// <summary>Gets or sets whether files can be dropped on the page (drops are not forwarded on WPF NT).</summary>
    public bool AllowExternalDrop
    {
        get => (bool)GetValue(AllowExternalDropProperty);
        set => SetValue(AllowExternalDropProperty, value);
    }

    /// <summary>Gets the web view, or null before the initialization completed.</summary>
    [Browsable(false)]
    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;

    // Events.

    /// <summary>Raised when the initialization ended.</summary>
    public event EventHandler<CoreWebView2InitializationCompletedEventArgs>? CoreWebView2InitializationCompleted;

    /// <summary>Raised when the source changed.</summary>
    public event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    /// <summary>Raised before a navigation.</summary>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    /// <summary>Raised when a navigation ended.</summary>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>Raised when the new document starts loading.</summary>
    public event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    /// <summary>Raised when the page posts a message.</summary>
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary>Raised when the zoom changed.</summary>
    public event EventHandler<EventArgs>? ZoomFactorChanged;

    // Initialization.

    /// <summary>Initializes the web view with the default environment (or the one of <see cref="CreationProperties"/>).</summary>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null) => EnsureCoreWebView2Async(environment, null);

    /// <summary>Initializes the web view with an environment and controller options; later calls return the same task.</summary>
    public Task EnsureCoreWebView2Async(CoreWebView2Environment? environment, CoreWebView2ControllerOptions? controllerOptions)
    {
        VerifyAccess();
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WebView2));
        }

        return _initTask ??= InitializeAsync(environment, controllerOptions);
    }

    private async Task InitializeAsync(CoreWebView2Environment? environment, CoreWebView2ControllerOptions? controllerOptions)
    {
        try
        {
            if (environment is null)
            {
                environment = CreationProperties is { } properties
                    ? await properties.CreateEnvironmentAsync().ConfigureAwait(true)
                    : await CoreWebView2Environment.CreateAsync().ConfigureAwait(true);
            }

            if (controllerOptions is null && CreationProperties is { } creation && (creation.ProfileName is not null || creation.IsInPrivateModeEnabled is not null))
            {
                controllerOptions = environment.CreateCoreWebView2ControllerOptions();
                controllerOptions.ProfileName = creation.ProfileName;
                controllerOptions.IsInPrivateModeEnabled = creation.IsInPrivateModeEnabled ?? false;
            }

            CoreWebView2Controller controller = environment.CreateController(controllerOptions);
            if (_disposed)
            {
                controller.Close();
                throw new ObjectDisposedException(nameof(WebView2));
            }

            _controller = controller;
            Attach(controller);
        }
        catch (Exception e)
        {
            CoreWebView2InitializationCompleted?.Invoke(this, new CoreWebView2InitializationCompletedEventArgs(e));
            throw;
        }

        CoreWebView2InitializationCompleted?.Invoke(this, new CoreWebView2InitializationCompletedEventArgs());
        if (Source is { } source && !_disposed)
        {
            _controller.CoreWebView2.Navigate(source.AbsoluteUri);
        }
    }

    private void Attach(CoreWebView2Controller controller)
    {
        CoreWebView2 core = controller.CoreWebView2;
        controller.DefaultBackgroundColor = DefaultBackgroundColor;
        if (ZoomFactor != 1)
        {
            controller.ZoomFactor = ZoomFactor;
        }

        controller.IsVisible = IsVisible;
        controller.ZoomFactorChanged += (_, _) =>
        {
            ZoomFactor = controller.ZoomFactor;
            ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
        };
        controller.FrameReady += OnFrameReady;
        controller.CursorChanged += cursor => Cursor = cursor switch
        {
            PlatformWebCursor.Hand => Cursors.Hand,
            PlatformWebCursor.IBeam => Cursors.IBeam,
            _ => null,
        };
        controller.OptionMenuRequested += ShowOptionMenu;
        core.NavigationStarting += (_, e) => NavigationStarting?.Invoke(this, e);
        core.NavigationCompleted += (_, e) => NavigationCompleted?.Invoke(this, e);
        core.ContentLoading += (_, e) => ContentLoading?.Invoke(this, e);
        core.WebMessageReceived += (_, e) => WebMessageReceived?.Invoke(this, e);
        core.HistoryChanged += (_, _) =>
        {
            SetValue(CanGoBackProperty, core.CanGoBack);
            SetValue(CanGoForwardProperty, core.CanGoForward);
        };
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

        _placement = Rect.Empty;
        UpdatePlacement();
        if (_hostSource is not null)
        {
            controller.SetHostWindow(PlatformWindowOf(_hostSource));
        }

        if (IsKeyboardFocused)
        {
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
    }

    // Property changes.

    private static bool ValidateSource(object? value) => value is null || ((Uri)value).IsAbsoluteUri;

    private static bool ValidateZoomFactor(object value) => value is double zoom && zoom > 0;

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (WebView2)d;
        if (view._updatingSource || e.NewValue is not Uri uri)
        {
            if (e.NewValue is null && e.OldValue is not null && !view._updatingSource)
            {
                throw new NotImplementedException("The Source property cannot be set to null.");
            }

            return;
        }

        if (view.CoreWebView2 is { } core)
        {
            if (core.Source != uri.AbsoluteUri)
            {
                core.Navigate(uri.AbsoluteUri);
            }
        }
        else
        {
            _ = view.EnsureCoreWebView2Async();
        }
    }

    private static void OnCreationPropertiesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((WebView2)d)._initTask is not null)
        {
            throw new InvalidOperationException("CreationProperties cannot be changed after the initialization started.");
        }
    }

    private static void OnZoomFactorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (((WebView2)d)._controller is { IsClosed: false } controller)
        {
            controller.ZoomFactor = (double)e.NewValue;
        }
    }

    private static void OnDefaultBackgroundColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (WebView2)d;
        if (view._controller is { IsClosed: false } controller)
        {
            controller.DefaultBackgroundColor = (System.Drawing.Color)e.NewValue;
        }

        view.InvalidateVisual();
    }

    // Navigation shortcuts.

    /// <summary>Runs a script (see <see cref="CoreWebView2.ExecuteScriptAsync"/>).</summary>
    public Task<string> ExecuteScriptAsync(string javaScript) => RequireCore().ExecuteScriptAsync(javaScript);

    /// <summary>Goes back.</summary>
    public void GoBack() => CoreWebView2?.GoBack();

    /// <summary>Goes forward.</summary>
    public void GoForward() => CoreWebView2?.GoForward();

    /// <summary>Reloads.</summary>
    public void Reload() => RequireCore().Reload();

    /// <summary>Stops loading.</summary>
    public void Stop() => RequireCore().Stop();

    /// <summary>Shows an HTML document.</summary>
    public void NavigateToString(string htmlContent) => RequireCore().NavigateToString(htmlContent);

    private CoreWebView2 RequireCore() => CoreWebView2 ?? throw new InvalidOperationException("The WebView2 control is not initialized yet: await EnsureCoreWebView2Async first.");

    // Placement and frames.

    private void OnPresentationSourceChanged(PresentationSource? source)
    {
        _hostSource = source;
        _placement = Rect.Empty;
        if (_controller is { IsClosed: false } controller)
        {
            controller.SetHostWindow(source is null ? null : PlatformWindowOf(source));
            UpdatePlacement();
        }
    }

    /// <summary>The platform window of a WPF NT presentation source (its internal <c>Window</c>), for native-view engines.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "PlatformPresentationSource.Window is kept by WPF NT's trimming roots (the WPF assemblies are rooted).")]
    private static IPlatformWindow? PlatformWindowOf(PresentationSource source)
        => source.GetType().GetProperty("Window", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(source) as IPlatformWindow;

    private void UpdatePlacement()
    {
        if (_controller is not { IsClosed: false } controller || _hostSource?.RootVisual is not Visual root || !root.IsAncestorOf(this))
        {
            return;
        }

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Point origin;
        try
        {
            origin = TransformToAncestor(root).Transform(default);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var placement = new Rect(origin, RenderSize);
        if (placement != _placement || scale != _placementScale)
        {
            _placement = placement;
            _placementScale = scale;
            controller.SetPlacement(placement.X, placement.Y, placement.Width, placement.Height, scale);
            controller.RasterizationScale = scale;
        }
    }

    private void OnFrameReady()
    {
        if (_controller is not { IsClosed: false } controller)
        {
            return;
        }

        bool replaced = false;
        controller.View.ReadFrame((pixels, width, height, stride, dirty) =>
        {
            double dpi = 96 * (_placementScale > 0 ? _placementScale : 1);
            if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height || _bitmap.DpiX != dpi)
            {
                _bitmap = new WriteableBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32, null);
                dirty = new WpfNt.Platform.PixelRect(0, 0, width, height);
                replaced = true;
            }

            if (dirty.Width > 0 && dirty.Height > 0)
            {
                _bitmap.WritePixels(new Int32Rect(dirty.X, dirty.Y, dirty.Width, dirty.Height), pixels, stride * height, stride, dirty.X, dirty.Y);
            }
        });
        if (replaced)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        var bounds = new Rect(RenderSize);
        if (_bitmap is not null && _controller is { IsClosed: false, View.Presentation: PlatformWebPresentation.Frames })
        {
            drawingContext.DrawImage(_bitmap, new Rect(0, 0, _bitmap.Width, _bitmap.Height));
            return;
        }

        if (_controller is not { View.Presentation: PlatformWebPresentation.NativeView })
        {
            System.Drawing.Color c = DefaultBackgroundColor;
            drawingContext.DrawRectangle(new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)), null, bounds);
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint) => default;

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeSize) => arrangeSize;

    // Input (frame-presenting engines).

    private bool ForwardsInput => _controller is { IsClosed: false, View.Presentation: PlatformWebPresentation.Frames };

    private PlatformWebModifiers Modifiers()
    {
        PlatformWebModifiers m = _buttons;
        ModifierKeys keys = Keyboard.Modifiers;
        if ((keys & ModifierKeys.Shift) != 0)
        {
            m |= PlatformWebModifiers.Shift;
        }

        if ((keys & ModifierKeys.Control) != 0)
        {
            m |= PlatformWebModifiers.Control;
        }

        if ((keys & ModifierKeys.Alt) != 0)
        {
            m |= PlatformWebModifiers.Alt;
        }

        if ((keys & ModifierKeys.Windows) != 0)
        {
            m |= PlatformWebModifiers.Meta;
        }

        return m;
    }

    private void SendPointer(PlatformWebPointerKind kind, MouseEventArgs e, int button = 0, int clicks = 0, double wheelY = 0)
    {
        Point p = e.GetPosition(this);
        _controller!.View.SendPointer(new PlatformWebPointerEvent(kind, p.X, p.Y, button, clicks, 0, wheelY, Modifiers()));
    }

    private static int ButtonNumber(MouseButton button) => button switch
    {
        MouseButton.Left => 1,
        MouseButton.Middle => 2,
        MouseButton.Right => 3,
        MouseButton.XButton1 => 4,
        _ => 5,
    };

    private static PlatformWebModifiers ButtonFlag(MouseButton button) => button switch
    {
        MouseButton.Left => PlatformWebModifiers.LeftButton,
        MouseButton.Middle => PlatformWebModifiers.MiddleButton,
        MouseButton.Right => PlatformWebModifiers.RightButton,
        _ => PlatformWebModifiers.None,
    };

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!ForwardsInput || e.Handled)
        {
            return;
        }

        Focus();
        CaptureMouse();
        SendPointer(PlatformWebPointerKind.Down, e, ButtonNumber(e.ChangedButton), e.ClickCount);
        _buttons |= ButtonFlag(e.ChangedButton);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!ForwardsInput || e.Handled)
        {
            return;
        }

        _buttons &= ~ButtonFlag(e.ChangedButton);
        SendPointer(PlatformWebPointerKind.Up, e, ButtonNumber(e.ChangedButton), e.ClickCount);
        if (_buttons == PlatformWebModifiers.None && IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ForwardsInput)
        {
            SendPointer(PlatformWebPointerKind.Move, e);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (ForwardsInput)
        {
            SendPointer(PlatformWebPointerKind.Enter, e);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (ForwardsInput)
        {
            SendPointer(PlatformWebPointerKind.Leave, e);
        }
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _buttons = PlatformWebModifiers.None;
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!ForwardsInput || e.Handled)
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && CoreWebView2!.Settings.IsZoomControlEnabled)
        {
            ZoomFactor = Math.Clamp(ZoomFactor * (e.Delta > 0 ? 1.1 : 1 / 1.1), 0.25, 5);
        }
        else
        {
            SendPointer(PlatformWebPointerKind.Wheel, e, wheelY: e.Delta / 120.0);
        }

        e.Handled = true;
    }

    void ISidewaysWheelTarget.OnSidewaysWheel(double notches)
    {
        if (ForwardsInput)
        {
            Point p = Mouse.GetPosition(this);
            _controller!.View.SendPointer(new PlatformWebPointerEvent(PlatformWebPointerKind.Wheel, p.X, p.Y, 0, 0, notches, 0, Modifiers()));
        }
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (_controller is { IsClosed: false } controller && ReferenceEquals(e.NewFocus, this))
        {
            controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (ReferenceEquals(e.OldFocus, this))
        {
            _controller?.LoseFocus();
        }
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(RoutedEventArgs e) => base.OnGotFocus(e);

    /// <inheritdoc/>
    protected override void OnPreviewKeyDown(KeyEventArgs e) => base.OnPreviewKeyDown(e);

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Trace($"KeyDown {e.Key} handled={e.Handled}");
        if (!ForwardsInput || e.Handled)
        {
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        PlatformWebModifiers modifiers = Modifiers();
        if (KeyName(key, modifiers) is not { } name)
        {
            // A key that types text: its TextInput carries the text.
            return;
        }

        if (_controller!.RaiseAcceleratorKey(e.Key == Key.System ? CoreWebView2KeyEventKind.SystemKeyDown : CoreWebView2KeyEventKind.KeyDown, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            e.Handled = true;
            return;
        }

        // Edge's DevTools shortcuts (F12, Ctrl+Shift+I) while AreDevToolsEnabled and the browser's keys are on; WebKit
        // has none of its own.
        CoreWebView2Settings settings = _controller.CoreWebView2.Settings;
        if (IsDevToolsKey(key, modifiers) && settings.AreDevToolsEnabled && settings.AreBrowserAcceleratorKeysEnabled)
        {
            _controller.CoreWebView2.OpenDevToolsWindow();
            e.Handled = true;
            return;
        }

        _keysDown.Add(key);
        Trace($"key {name} down {modifiers}");
        _controller.View.SendKey(new PlatformWebKeyEvent(name, true, e.IsRepeat, modifiers));
        e.Handled = true;
    }

    /// <summary>Gets whether a key opens the developer tools in Edge: F12 or Ctrl+Shift+I.</summary>
    internal static bool IsDevToolsKey(Key key, PlatformWebModifiers modifiers)
        => (key == Key.F12 && modifiers == PlatformWebModifiers.None)
           || (key == Key.I && modifiers == (PlatformWebModifiers.Control | PlatformWebModifiers.Shift));

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!ForwardsInput || !_keysDown.Remove(key))
        {
            return;
        }

        if (KeyName(key, Modifiers() | PlatformWebModifiers.Control) is { } name)
        {
            _controller!.View.SendKey(new PlatformWebKeyEvent(name, false, false, Modifiers()));
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        Trace($"TextInput '{e.Text}' handled={e.Handled}");
        if (!ForwardsInput || e.Handled || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        string text = e.Text;
        if (text.Length == 1 && (text[0] < ' ' || text[0] == '\u007f'))
        {
            return;
        }

        Trace($"text '{text}'");
        _controller!.View.SendText(text);
        e.Handled = true;
    }

    /// <summary>
    /// The W3C key name of a key that types no text (or of a character key pressed with Control, Alt or Meta), or
    /// null for keys whose text comes as TextInput.
    /// </summary>
    internal static string? KeyName(Key key, PlatformWebModifiers modifiers)
    {
        switch (key)
        {
            case Key.Enter: return "Enter";
            case Key.Tab: return "Tab";
            case Key.Back: return "Backspace";
            case Key.Escape: return "Escape";
            case Key.Delete: return "Delete";
            case Key.Insert: return "Insert";
            case Key.Home: return "Home";
            case Key.End: return "End";
            case Key.PageUp: return "PageUp";
            case Key.PageDown: return "PageDown";
            case Key.Left: return "ArrowLeft";
            case Key.Up: return "ArrowUp";
            case Key.Right: return "ArrowRight";
            case Key.Down: return "ArrowDown";
            case Key.LeftShift or Key.RightShift: return "Shift";
            case Key.LeftCtrl or Key.RightCtrl: return "Control";
            case Key.LeftAlt or Key.RightAlt: return "Alt";
            case Key.LWin or Key.RWin: return "Meta";
            case Key.CapsLock: return "CapsLock";
            case Key.Apps: return "ContextMenu";
        }

        if (key >= Key.F1 && key <= Key.F24)
        {
            return "F" + (key - Key.F1 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if ((modifiers & (PlatformWebModifiers.Control | PlatformWebModifiers.Alt | PlatformWebModifiers.Meta)) == 0)
        {
            return null;
        }

        if (key >= Key.A && key <= Key.Z)
        {
            return ((char)('a' + (key - Key.A))).ToString();
        }

        if (key >= Key.D0 && key <= Key.D9)
        {
            return ((char)('0' + (key - Key.D0))).ToString();
        }

        return key switch
        {
            Key.Space => " ",
            Key.OemPlus or Key.Add => "+",
            Key.OemMinus or Key.Subtract => "-",
            _ => null,
        };
    }

    private void ShowOptionMenu(IReadOnlyList<PlatformWebMenuItem> items, PlatformWebRect bounds, Action<int> choose)
    {
        int chosen = -1;
        var menu = new ContextMenu
        {
            PlacementTarget = this,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            HorizontalOffset = bounds.X,
            VerticalOffset = bounds.Y + bounds.Height,
            MinWidth = bounds.Width,
        };
        for (int i = 0; i < items.Count; i++)
        {
            PlatformWebMenuItem item = items[i];
            int index = i;
            var menuItem = new MenuItem
            {
                Header = item.Label,
                IsEnabled = item.IsEnabled && !item.IsGroupLabel,
                IsChecked = item.IsSelected,
                FontWeight = item.IsGroupLabel ? FontWeights.Bold : FontWeights.Normal,
            };
            menuItem.Click += (_, _) => chosen = index;
            menu.Items.Add(menuItem);
        }

        menu.Closed += (_, _) => choose(chosen);
        menu.IsOpen = true;
    }

    private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_WEBVIEW_TRACE") == "1";

    private static void Trace(string message)
    {
        if (s_trace)
        {
            Console.Error.WriteLine("WPF NT WebView2 control: " + message);
        }
    }

    // HwndHost.

    /// <summary>Not used on WPF NT: no child window is created.</summary>
    protected override HandleRef BuildWindowCore(HandleRef hwndParent) => new(this, IntPtr.Zero);

    /// <summary>Not used on WPF NT: no child window is created.</summary>
    protected override void DestroyWindowCore(HandleRef hwnd)
    {
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                _controller?.Close();
                _controller = null;
                _bitmap = null;
            }
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// The members of the WPF WebView2 controls. <see cref="WebView2"/> implements them through this interface, as the
/// SDK's control does, so they are virtual: applications whose own interfaces are satisfied by the inherited members
/// (LINQPad's browser control) load.
/// </summary>
public interface IWebView2 : IDisposable
{
    CoreWebView2? CoreWebView2 { get; }

    CoreWebView2CreationProperties? CreationProperties { get; set; }

    Uri? Source { get; set; }

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    double ZoomFactor { get; set; }

    System.Drawing.Color DefaultBackgroundColor { get; set; }

    System.Drawing.Color DesignModeForegroundColor { get; set; }

    bool AllowExternalDrop { get; set; }

    event EventHandler<CoreWebView2InitializationCompletedEventArgs>? CoreWebView2InitializationCompleted;

    event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    event EventHandler<EventArgs>? ZoomFactorChanged;

    Task EnsureCoreWebView2Async(CoreWebView2Environment? environment = null);

    Task EnsureCoreWebView2Async(CoreWebView2Environment? environment, CoreWebView2ControllerOptions? controllerOptions);

    Task<string> ExecuteScriptAsync(string javaScript);

    void GoBack();

    void GoForward();

    void Reload();

    void Stop();

    void NavigateToString(string htmlContent);
}

/// <summary>The environment and profile a <see cref="WebView2"/> creates for itself.</summary>
public class CoreWebView2CreationProperties : INotifyPropertyChanged
{
    private string? _browserExecutableFolder;
    private string? _userDataFolder;
    private string? _language;
    private string? _additionalBrowserArguments;
    private string? _profileName;
    private bool? _isInPrivateModeEnabled;
    private bool? _areBrowserExtensionsEnabled;
    private string? _scriptLocale;

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets or sets the browser folder (ignored on WPF NT).</summary>
    public string? BrowserExecutableFolder
    {
        get => _browserExecutableFolder;
        set => Set(ref _browserExecutableFolder, value);
    }

    /// <summary>Gets or sets the user data folder.</summary>
    public string? UserDataFolder
    {
        get => _userDataFolder;
        set => Set(ref _userDataFolder, value);
    }

    /// <summary>Gets or sets the language.</summary>
    public string? Language
    {
        get => _language;
        set => Set(ref _language, value);
    }

    /// <summary>Gets or sets browser arguments (ignored).</summary>
    public string? AdditionalBrowserArguments
    {
        get => _additionalBrowserArguments;
        set => Set(ref _additionalBrowserArguments, value);
    }

    /// <summary>Gets or sets the profile name.</summary>
    public string? ProfileName
    {
        get => _profileName;
        set => Set(ref _profileName, value);
    }

    /// <summary>Gets or sets InPrivate mode.</summary>
    public bool? IsInPrivateModeEnabled
    {
        get => _isInPrivateModeEnabled;
        set => Set(ref _isInPrivateModeEnabled, value);
    }

    /// <summary>Gets or sets browser extensions (not supported; ignored).</summary>
    public bool? AreBrowserExtensionsEnabled
    {
        get => _areBrowserExtensionsEnabled;
        set => Set(ref _areBrowserExtensionsEnabled, value);
    }

    /// <summary>Gets or sets the script locale (ignored).</summary>
    public string? ScriptLocale
    {
        get => _scriptLocale;
        set => Set(ref _scriptLocale, value);
    }

    /// <summary>Creates the environment.</summary>
    public Task<CoreWebView2Environment> CreateEnvironmentAsync()
        => CoreWebView2Environment.CreateAsync(BrowserExecutableFolder, UserDataFolder, new CoreWebView2EnvironmentOptions(AdditionalBrowserArguments, Language));

    /// <summary>Creates the controller options of the profile.</summary>
    public CoreWebView2ControllerOptions CreateCoreWebView2ControllerOptions(CoreWebView2Environment environment)
    {
        CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
        options.ProfileName = ProfileName;
        options.IsInPrivateModeEnabled = IsInPrivateModeEnabled ?? false;
        options.ScriptLocale = ScriptLocale;
        return options;
    }

    private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
