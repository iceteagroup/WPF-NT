// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Platform;
using Microsoft.Web.WebView2.Core;
using WpfNt.Platform.Web;
using IPlatformWebView = System.Windows.Forms.Platform.IPlatformWebView;
using WebMessageReceivedEventArgs = System.Windows.Forms.Platform.WebMessageReceivedEventArgs;

namespace Microsoft.Web.WebView2.WinForms;

/// <summary>
/// WPF NT's web engine as the web view of winforms-nt's own controls (<c>System.Windows.Forms.WebBrowser</c>): the
/// WPF/WinForms bridge answers winforms-nt's <c>IPlatform.CreateWebView</c> with <see cref="Create"/>
/// (docs/INTEROP.md, docs/WEBVIEW.md). An offscreen view: winforms-nt paints the engine's frames in the control and
/// forwards the control's mouse and keyboard input. Applications built for Windows that show HTML in a
/// <c>WebBrowser</c> control (LINQPad's results) get the platform's engine this way.
/// </summary>
public static class WinFormsNtWebViews
{
    /// <summary>
    /// Creates a web view for a winforms-nt control in <paramref name="host"/>, or returns null when the platform has no
    /// frame-presenting web engine (winforms-nt then paints its placeholder).
    /// </summary>
    public static IPlatformWebView? Create(System.Windows.Forms.Platform.IPlatformWindow host)
    {
        try
        {
            if (!PlatformWeb.Current.IsAvailable(out _))
            {
                return null;
            }

            CoreWebView2Environment environment = CoreWebView2Environment.CreateAsync().GetAwaiter().GetResult();
            CoreWebView2Controller controller = environment.CreateController(null);
            if (controller.View.Presentation != PlatformWebPresentation.Frames)
            {
                controller.Close();
                return null;
            }

            return new WinFormsNtWebView(controller, host);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or DllNotFoundException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>A <see cref="CoreWebView2Controller"/> behind winforms-nt's offscreen web view interface.</summary>
internal sealed class WinFormsNtWebView : IPlatformOffscreenWebView
{
    // winforms-nt's script bridge (IPlatformWebView): __wfntPostMessage raises WebMessageReceived.
    private const string BridgeScript =
        "window.__wfntPostMessage=function(m){window.chrome.webview.postMessage(String(m));};";

    private readonly CoreWebView2Controller _controller;
    private readonly CoreWebView2 _core;
    private readonly System.Windows.Forms.Platform.IPlatformWindow _host;
    private readonly Dictionary<string, Task<string>> _scripts = new(StringComparer.Ordinal);
    private Bitmap? _frame;
    private bool _loading;
    private bool _focused;
    private bool _disposed;
    private string? _userAgent;
    private Keys _devToolsKey;

    internal WinFormsNtWebView(CoreWebView2Controller controller, System.Windows.Forms.Platform.IPlatformWindow host)
    {
        _controller = controller;
        _core = controller.CoreWebView2;
        _host = host;
        _ = _core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript);
        controller.FrameReady += OnFrameReady;
        controller.GotFocus += (_, _) =>
        {
            if (!_focused)
            {
                _focused = true;
                GotFocus?.Invoke(this, EventArgs.Empty);
            }
        };
        controller.MoveFocusRequested += (_, e) =>
        {
            FocusLeaving?.Invoke(this, new WebViewFocusLeavingEventArgs(e.Reason != CoreWebView2MoveFocusReason.Previous));
            e.Handled = true;
        };
        _core.NavigationStarting += (_, e) =>
        {
            var args = new WebViewNavigationStartingEventArgs(ToUri(e.Uri), e.IsUserInitiated, e.IsRedirected);
            NavigationStarting?.Invoke(this, args);
            e.Cancel = args.Cancel;
            _loading = !args.Cancel;
        };
        _core.ContentLoading += (_, _) => NavigationCommitted?.Invoke(this, new WebViewNavigationEventArgs(Source));
        _core.NavigationCompleted += (_, e) =>
        {
            _loading = false;
            NavigationCompleted?.Invoke(this, new WebViewNavigationCompletedEventArgs(Source, e.IsSuccess, e.HttpStatusCode, e.IsSuccess ? null : e.WebErrorStatus.ToString(), (WebViewErrorKind)(int)e.WebErrorStatus));
        };
        _core.SourceChanged += (_, _) => SourceChanged?.Invoke(this, EventArgs.Empty);
        _core.DocumentTitleChanged += (_, _) => DocumentTitleChanged?.Invoke(this, EventArgs.Empty);
        _core.HistoryChanged += (_, _) => HistoryChanged?.Invoke(this, EventArgs.Empty);
        _core.StatusBarTextChanged += (_, _) => StatusTextChanged?.Invoke(this, new WebViewStatusTextChangedEventArgs(_core.StatusBarText ?? string.Empty));
        _core.NewWindowRequested += (_, e) =>
        {
            var args = new WebViewNewWindowRequestedEventArgs(ToUri(e.Uri), e.IsUserInitiated);
            NewWindowRequested?.Invoke(this, args);
            if (args.Cancel)
            {
                e.Handled = true;
            }
            else
            {
                // Not canceled: the engine opens it in this view.
                e.NewWindow = _core;
                e.Handled = true;
            }
        };
        _core.WebMessageReceived += (_, e) =>
        {
            string? message;
            try
            {
                message = e.TryGetWebMessageAsString();
            }
            catch (ArgumentException)
            {
                message = e.WebMessageAsJson;
            }

            if (message is not null)
            {
                WebMessageReceived?.Invoke(this, new WebMessageReceivedEventArgs(message));
            }
        };
    }

    public event EventHandler<WebViewNavigationStartingEventArgs>? NavigationStarting;

    public event EventHandler<WebViewNavigationEventArgs>? NavigationCommitted;

    public event EventHandler<WebViewNavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler? SourceChanged;

    public event EventHandler? DocumentTitleChanged;

    public event EventHandler? HistoryChanged;

    public event EventHandler<WebViewNewWindowRequestedEventArgs>? NewWindowRequested;

#pragma warning disable CS0067 // The engines report no progress, context menus, accelerator keys, downloads or script errors here.
    public event EventHandler<WebViewProgressChangedEventArgs>? ProgressChanged;

    public event EventHandler<WebViewContextMenuRequestedEventArgs>? ContextMenuRequested;

    public event EventHandler<WebViewAcceleratorKeyEventArgs>? AcceleratorKeyPressed;

    public event EventHandler<WebViewNavigationStartingEventArgs>? DownloadStarting;

    public event EventHandler<WebViewScriptErrorEventArgs>? ScriptError;
#pragma warning restore CS0067

    public event EventHandler<WebViewStatusTextChangedEventArgs>? StatusTextChanged;

    public event EventHandler<WebMessageReceivedEventArgs>? WebMessageReceived;

    public event EventHandler? GotFocus;

    public event EventHandler<WebViewFocusLeavingEventArgs>? FocusLeaving;

    public event EventHandler? FrameReady;

    public bool HasFocus => _focused;

    public bool CanGoBack => _core.CanGoBack;

    public bool CanGoForward => _core.CanGoForward;

    public Uri? Source => ToUri(_core.Source);

    public string DocumentTitle => _core.DocumentTitle ?? string.Empty;

    public bool IsLoading => _loading;

    public Version EngineVersion
    {
        get
        {
            string? text = PlatformWeb.Current.Version;
            int end = 0;
            while (text is not null && end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
            {
                end++;
            }

            return text is not null && Version.TryParse(text.AsSpan(0, end), out Version? version) ? version : new Version(0, 0);
        }
    }

    public double ZoomFactor
    {
        get => _controller.ZoomFactor;
        set => _controller.ZoomFactor = value;
    }

    public string? UserAgent
    {
        get => _userAgent ?? _core.Settings.UserAgent;
        set
        {
            _userAgent = string.IsNullOrEmpty(value) ? null : value;
            if (_userAgent is not null)
            {
                _core.Settings.UserAgent = _userAgent;
            }
        }
    }

    /// <summary>
    /// The engine's developer tools switch: <see cref="CoreWebView2Settings.AreDevToolsEnabled"/> (true by default, as in
    /// WPF NT's WebView2; docs/WEBVIEW.md, "Developer tools"). WebKitGTK's developer extras on Linux.
    /// </summary>
    public bool DevToolsEnabled
    {
        get => !_disposed && _core.Settings.AreDevToolsEnabled;
        set
        {
            if (!_disposed)
            {
                _core.Settings.AreDevToolsEnabled = value;
            }
        }
    }

    /// <summary>
    /// Opens the engine's developer tools (<see cref="CoreWebView2.OpenDevToolsWindow"/>: WebKit's Web Inspector in a
    /// window of its own). Nothing while they are disabled, after <see cref="Dispose"/>, or on an engine that cannot open
    /// them from code (logged with <c>WPFNT_WEBVIEW_TRACE=1</c>), as the interface's contract says.
    /// </summary>
    public void OpenDevTools()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _core.OpenDevToolsWindow();
        }
        catch (NotSupportedException e)
        {
            if (WebViewTrace.Enabled)
            {
                WebViewTrace.Write("WinForms web view: OpenDevTools: " + e.Message);
            }
        }
    }

    public void SetBounds(Rectangle bounds)
    {
        if (!_disposed)
        {
            // Frames have the control's size in winforms-nt's units; the window's scale makes them device pixels.
            float scale = _host.Scale > 0 ? _host.Scale : 1;
            _controller.SetPlacement(0, 0, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), scale);
        }
    }

    public void SetClip(Rectangle[]? visibleRegion)
    {
        // The control paints the frames: winforms-nt clips them like any other painting.
    }

    public void SetVisible(bool visible)
    {
        if (!_disposed)
        {
            _controller.IsVisible = visible;
        }
    }

    public void Focus(WebViewFocusReason reason)
    {
        if (_disposed)
        {
            return;
        }

        _focused = true;
        _controller.MoveFocus(reason switch
        {
            WebViewFocusReason.Next => CoreWebView2MoveFocusReason.Next,
            WebViewFocusReason.Previous => CoreWebView2MoveFocusReason.Previous,
            _ => CoreWebView2MoveFocusReason.Programmatic,
        });
    }

    public void ReleaseFocus()
    {
        if (_focused && !_disposed)
        {
            _focused = false;
            _controller.LoseFocus();
        }
    }

    public void Navigate(Uri uri, byte[]? postData = null, string? headers = null)
    {
        _loading = true;
        _core.Navigate(uri.AbsoluteUri);
    }

    public void NavigateToString(string html)
    {
        _loading = true;
        _core.NavigateToString(html ?? string.Empty);
    }

    public void GoBack() => _core.GoBack();

    public void GoForward() => _core.GoForward();

    public void Reload() => _core.Reload();

    public void Stop() => _core.Stop();

    public Task<string> ExecuteScriptAsync(string script) => _core.ExecuteScriptAsync(script);

    public void AddScriptToExecuteOnDocumentCreated(string script)
    {
        if (!_scripts.ContainsKey(script))
        {
            _scripts[script] = _core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        }
    }

    public bool RemoveScriptToExecuteOnDocumentCreated(string script)
    {
        if (_scripts.Remove(script, out Task<string>? id) && id.IsCompletedSuccessfully)
        {
            _core.RemoveScriptToExecuteOnDocumentCreated(id.Result);
            return true;
        }

        return false;
    }

    public void PostWebMessage(string message)
        => _ = _core.ExecuteScriptAsync("window.__wfntReceiveMessage&&window.__wfntReceiveMessage(" + JsonSerializer.Serialize(message) + ")");

    public async Task<Bitmap?> CaptureAsync()
    {
        try
        {
            using var png = new MemoryStream();
            await _core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png).ConfigureAwait(true);
            png.Position = 0;
            using var decoded = new Bitmap(png);
            return new Bitmap(decoded);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return _frame is null ? null : new Bitmap(_frame);
        }
    }

    public bool PaintFrame(Graphics graphics, Rectangle destination)
    {
        if (_frame is null)
        {
            return false;
        }

        graphics.DrawImage(_frame, destination);
        return true;
    }

    private void OnFrameReady()
    {
        if (_disposed)
        {
            return;
        }

        bool read = _controller.View.ReadFrame((pixels, width, height, stride, dirty) =>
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
        });
        if (read)
        {
            FrameReady?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SendMouse(WebViewMouseKind kind, Point location, MouseButtons button, int clicks, int delta, Keys modifiers)
    {
        if (_disposed)
        {
            return;
        }

        int number = button switch
        {
            MouseButtons.Left => 1,
            MouseButtons.Middle => 2,
            MouseButtons.Right => 3,
            MouseButtons.XButton1 => 4,
            MouseButtons.XButton2 => 5,
            _ => 0,
        };
        PlatformWebModifiers m = Modifiers(modifiers);
        MouseButtons down = Control.MouseButtons;
        if ((down & MouseButtons.Left) != 0)
        {
            m |= PlatformWebModifiers.LeftButton;
        }

        if ((down & MouseButtons.Middle) != 0)
        {
            m |= PlatformWebModifiers.MiddleButton;
        }

        if ((down & MouseButtons.Right) != 0)
        {
            m |= PlatformWebModifiers.RightButton;
        }

        double wheel = delta / 120.0;
        PlatformWebPointerEvent e = kind switch
        {
            WebViewMouseKind.Down => new(PlatformWebPointerKind.Down, location.X, location.Y, number, Math.Max(1, clicks), 0, 0, m),
            WebViewMouseKind.Up => new(PlatformWebPointerKind.Up, location.X, location.Y, number, Math.Max(1, clicks), 0, 0, m),
            WebViewMouseKind.Wheel => new(PlatformWebPointerKind.Wheel, location.X, location.Y, 0, 0, 0, wheel, m),
            WebViewMouseKind.HorizontalWheel => new(PlatformWebPointerKind.Wheel, location.X, location.Y, 0, 0, wheel, 0, m),
            WebViewMouseKind.Leave => new(PlatformWebPointerKind.Leave, location.X, location.Y, 0, 0, 0, 0, m),
            _ => new(PlatformWebPointerKind.Move, location.X, location.Y, 0, 0, 0, 0, m),
        };
        _controller.View.SendPointer(e);
    }

    public void SendKey(Keys keyData, bool down)
    {
        Keys modifiers = keyData & Keys.Modifiers;
        if (_disposed)
        {
            return;
        }

        // Edge's DevTools shortcuts (F12, Ctrl+Shift+I), as in WPF NT's WebView2 control: WebKit has none of its own.
        // The key up of a shortcut that opened them is not sent either.
        if (down && WebView2.IsDevToolsKey(keyData) && _core.Settings.AreDevToolsEnabled && _core.Settings.AreBrowserAcceleratorKeysEnabled)
        {
            _devToolsKey = keyData & Keys.KeyCode;
            OpenDevTools();
            return;
        }

        if (!down && _devToolsKey != Keys.None && (keyData & Keys.KeyCode) == _devToolsKey)
        {
            _devToolsKey = Keys.None;
            return;
        }

        if (KeyName(keyData & Keys.KeyCode, !down || (modifiers & (Keys.Control | Keys.Alt)) != 0) is { } name)
        {
            _controller.View.SendKey(new PlatformWebKeyEvent(name, down, false, Modifiers(modifiers)));
        }
    }

    public void SendCharacter(char character, Keys modifiers)
    {
        if (!_disposed && character >= ' ' && character != '\u007f' && (modifiers & (Keys.Control | Keys.Alt)) == 0)
        {
            _controller.View.SendText(character.ToString());
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.FrameReady -= OnFrameReady;
        _controller.Close();
        _frame?.Dispose();
        _frame = null;
    }

    private static Uri? ToUri(string? text) => Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ? uri : null;

    private static PlatformWebModifiers Modifiers(Keys keys)
    {
        PlatformWebModifiers m = PlatformWebModifiers.None;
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

        return m;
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
}
