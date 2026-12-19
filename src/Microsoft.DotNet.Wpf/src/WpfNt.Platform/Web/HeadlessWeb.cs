// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Web;

/// <summary>
/// A deterministic fake web engine for tests and machines without a web engine (<c>WPFNT_WEBVIEW=Headless</c>, the
/// headless platform's default). It runs no scripts and has no network: navigations to custom schemes ask the
/// client for the resource, <c>about:blank</c> and <see cref="IPlatformWebView.LoadHtml"/> succeed, other URIs fail
/// with <see cref="PlatformWebError.CannotConnect"/>. Frames are filled with the background color. Tests reach the
/// views through <see cref="Views"/> to answer scripts (<see cref="HeadlessWebView.ScriptHandler"/>) and to send
/// messages from the "page" (<see cref="HeadlessWebView.SimulateWebMessage"/>).
/// </summary>
public sealed class HeadlessWebEngine : IPlatformWebEngine
{
    private readonly List<HeadlessWebView> _views = new();

    /// <inheritdoc/>
    public string Name => "Headless";

    /// <inheritdoc/>
    public string? Version => "1.0.0.0 (headless)";

    /// <summary>Gets the views created so far, oldest first (disposed ones are removed).</summary>
    public IReadOnlyList<HeadlessWebView> Views
    {
        get
        {
            lock (_views)
            {
                return _views.ToArray();
            }
        }
    }

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        reason = null;
        return true;
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options) => new HeadlessWebContext(this, options);

    internal void Add(HeadlessWebView view)
    {
        lock (_views)
        {
            _views.Add(view);
        }
    }

    internal void Remove(HeadlessWebView view)
    {
        lock (_views)
        {
            _views.Remove(view);
        }
    }
}

/// <summary>A browsing context of <see cref="HeadlessWebEngine"/>: custom schemes and an in-memory cookie jar.</summary>
public sealed class HeadlessWebContext : IPlatformWebContext
{
    private readonly HeadlessWebEngine _engine;
    private readonly List<PlatformWebCookie> _cookies = new();

    internal HeadlessWebContext(HeadlessWebEngine engine, PlatformWebContextOptions options)
    {
        _engine = engine;
        Options = options;
    }

    /// <summary>Gets the options the context was created with.</summary>
    public PlatformWebContextOptions Options { get; }

    /// <inheritdoc/>
    public IPlatformWebView CreateView(IPlatformWebViewClient client)
    {
        var view = new HeadlessWebView(this, client);
        _engine.Add(view);
        return view;
    }

    internal void Removed(HeadlessWebView view) => _engine.Remove(view);

    internal bool IsCustomScheme(string uri)
    {
        int colon = uri.IndexOf(':');
        return colon > 0 && Options.Schemes.Any(s => string.Equals(s.Name, uri.Substring(0, colon), StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri)
    {
        lock (_cookies)
        {
            string? host = Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) ? parsed.Host : null;
            IReadOnlyList<PlatformWebCookie> result = _cookies
                .Where(c => string.IsNullOrEmpty(uri) || host is null || host.EndsWith(c.Domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase))
                .Select(Copy)
                .ToArray();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc/>
    public Task SetCookieAsync(PlatformWebCookie cookie)
    {
        lock (_cookies)
        {
            _cookies.RemoveAll(c => Same(c, cookie));
            _cookies.Add(Copy(cookie));
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DeleteCookieAsync(PlatformWebCookie cookie)
    {
        lock (_cookies)
        {
            _cookies.RemoveAll(c => Same(c, cookie));
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DeleteAllCookiesAsync()
    {
        lock (_cookies)
        {
            _cookies.Clear();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private static bool Same(PlatformWebCookie a, PlatformWebCookie b)
        => a.Name == b.Name && string.Equals(a.Domain, b.Domain, StringComparison.OrdinalIgnoreCase) && a.Path == b.Path;

    private static PlatformWebCookie Copy(PlatformWebCookie c) => new()
    {
        Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path, Expires = c.Expires, HttpOnly = c.HttpOnly, Secure = c.Secure, SameSite = c.SameSite,
    };
}

/// <summary>A view of <see cref="HeadlessWebEngine"/>. Its notifications are raised synchronously on the calling thread.</summary>
public sealed class HeadlessWebView : IPlatformWebView
{
    private readonly HeadlessWebContext _context;
    private readonly IPlatformWebViewClient _client;
    private readonly List<string> _history = new();
    private readonly object _frameLock = new();
    private int _historyIndex = -1;
    private ulong _nextNavigation;
    private byte[]? _frame;
    private int _frameWidth;
    private int _frameHeight;
    private uint _background = 0xFFFFFFFF;
    private bool _disposed;

    internal HeadlessWebView(HeadlessWebContext context, IPlatformWebViewClient client)
    {
        _context = context;
        _client = client;
    }

    /// <summary>
    /// Gets or sets the answer to scripts (<see cref="ExecuteScriptAsync"/>): the script in, its JSON result out; null
    /// answers "null".
    /// </summary>
    public Func<string, string>? ScriptHandler { get; set; }

    /// <summary>Gets the URI of the current document.</summary>
    public string Source { get; private set; } = "about:blank";

    /// <summary>Gets the current document's text (HTML).</summary>
    public string Document { get; private set; } = "";

    /// <summary>Gets the scripts run so far.</summary>
    public List<string> ExecutedScripts { get; } = new();

    /// <summary>Gets the scripts added with <see cref="AddUserScript"/>, by id.</summary>
    public Dictionary<string, string> UserScripts { get; } = new();

    /// <summary>Gets the messages posted to the page (their JSON).</summary>
    public List<string> PostedMessages { get; } = new();

    /// <summary>Gets the pointer, key and text input received, as readable strings.</summary>
    public List<string> Input { get; } = new();

    /// <summary>Gets the settings applied last.</summary>
    public PlatformWebSettings Settings { get; private set; } = new();

    /// <summary>Gets every <see cref="ApplySettings"/> call's settings, in order.</summary>
    public List<PlatformWebSettings> AppliedSettings { get; } = new();

    /// <summary>Gets how many times the developer tools were opened (<see cref="OpenDevTools"/>).</summary>
    public int DevToolsOpenCount { get; private set; }

    /// <summary>Gets or sets whether <see cref="OpenDevTools"/> throws as the engines that cannot open them do.</summary>
    public bool DevToolsUnsupported { get; set; }

    /// <summary>Gets the zoom set last.</summary>
    public double Zoom { get; private set; } = 1;

    /// <summary>Gets the bounds set last (x, y, width, height in logical units).</summary>
    public PlatformWebRect Bounds { get; private set; }

    /// <summary>Gets the scale set last.</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>Gets whether the view is visible.</summary>
    public bool IsVisible { get; private set; } = true;

    /// <summary>Gets whether the view has the keyboard focus.</summary>
    public bool IsFocused { get; private set; }

    /// <summary>Gets the client (to raise notifications from tests).</summary>
    public IPlatformWebViewClient Client => _client;

    /// <inheritdoc/>
    public PlatformWebPresentation Presentation => PlatformWebPresentation.Frames;

    /// <inheritdoc/>
    public string UserAgent => Settings.UserAgent ?? "Mozilla/5.0 (WPF NT headless web view)";

    /// <summary>Sends a message from the page, as <c>chrome.webview.postMessage</c> would.</summary>
    public void SimulateWebMessage(string json) => _client.OnWebMessage(json, Source);

    /// <inheritdoc/>
    public void Navigate(string uri) => Load(uri, null, true);

    /// <inheritdoc/>
    public void LoadHtml(string html) => Load("about:blank", html, true);

    /// <inheritdoc/>
    public void Reload()
    {
        if (_historyIndex >= 0)
        {
            Load(_history[_historyIndex], Source == "about:blank" ? Document : null, false);
        }
    }

    /// <inheritdoc/>
    public void Stop()
    {
    }

    /// <inheritdoc/>
    public void GoBack()
    {
        if (_historyIndex > 0)
        {
            _historyIndex--;
            Load(_history[_historyIndex], null, false);
        }
    }

    /// <inheritdoc/>
    public void GoForward()
    {
        if (_historyIndex < _history.Count - 1)
        {
            _historyIndex++;
            Load(_history[_historyIndex], null, false);
        }
    }

    private void Load(string uri, string? html, bool addToHistory)
    {
        ulong id = ++_nextNavigation;
        var navigation = new PlatformWebNavigation { Id = id, Uri = uri, IsUserInitiated = false };
        _client.OnNavigationStarting(navigation, allow =>
        {
            if (_disposed)
            {
                return;
            }

            if (!allow)
            {
                _client.OnNavigationCompleted(id, false, 0, PlatformWebError.OperationCanceled);
                return;
            }

            if (html is not null || uri == "about:blank")
            {
                Commit(id, uri, html ?? "", 200, addToHistory);
            }
            else if (_context.IsCustomScheme(uri))
            {
                _client.OnResourceRequested(new PlatformWebRequest { Uri = uri, IsMainFrameDocument = true }, response =>
                {
                    if (response is null)
                    {
                        _client.OnNavigationCompleted(id, false, 404, PlatformWebError.Unknown);
                        return;
                    }

                    Commit(id, uri, Encoding.UTF8.GetString(response.Body), response.StatusCode, addToHistory);
                });
            }
            else
            {
                _client.OnNavigationCompleted(id, false, 0, PlatformWebError.CannotConnect);
            }
        });
    }

    private void Commit(ulong id, string uri, string document, int status, bool addToHistory)
    {
        if (addToHistory)
        {
            if (_historyIndex < _history.Count - 1)
            {
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            }

            _history.Add(uri);
            _historyIndex = _history.Count - 1;
        }

        Document = document;
        Source = uri;
        _client.OnSourceChanged(uri, true);
        _client.OnContentLoading(id);
        _client.OnHistoryChanged(_historyIndex > 0, _historyIndex < _history.Count - 1);
        int start = document.IndexOf("<title>", StringComparison.OrdinalIgnoreCase);
        int end = start < 0 ? -1 : document.IndexOf("</title>", start, StringComparison.OrdinalIgnoreCase);
        _client.OnTitleChanged(end > start ? document.Substring(start + 7, end - start - 7) : uri);
        _client.OnDomContentLoaded(id);
        _client.OnNavigationCompleted(id, status is >= 200 and < 400, status, PlatformWebError.Unknown);
        Repaint();
    }

    /// <inheritdoc/>
    public Task<string> ExecuteScriptAsync(string script)
    {
        ExecutedScripts.Add(script);
        return Task.FromResult(ScriptHandler?.Invoke(script) ?? "null");
    }

    /// <inheritdoc/>
    public void AddUserScript(string id, string source) => UserScripts[id] = source;

    /// <inheritdoc/>
    public void RemoveUserScript(string id) => UserScripts.Remove(id);

    /// <inheritdoc/>
    public void PostWebMessage(string json) => PostedMessages.Add(json);

    /// <inheritdoc/>
    public void ApplySettings(PlatformWebSettings settings)
    {
        Settings = settings;
        AppliedSettings.Add(settings);
    }

    /// <inheritdoc/>
    public void SetZoom(double zoom) => Zoom = zoom;

    /// <inheritdoc/>
    public void SetBackgroundColor(uint argb)
    {
        _background = argb;
        Repaint();
    }

    /// <inheritdoc/>
    public void SetBounds(double x, double y, double width, double height, double scale)
    {
        Bounds = new PlatformWebRect(x, y, width, height);
        Scale = scale;
        Repaint();
    }

    /// <inheritdoc/>
    public void SetVisible(bool visible) => IsVisible = visible;

    /// <inheritdoc/>
    public void SetHost(IPlatformWindow? window)
    {
    }

    private void Repaint()
    {
        int width = Math.Max(1, (int)Math.Ceiling(Bounds.Width * Scale));
        int height = Math.Max(1, (int)Math.Ceiling(Bounds.Height * Scale));
        lock (_frameLock)
        {
            _frameWidth = width;
            _frameHeight = height;
            _frame = new byte[width * height * 4];
            uint a = _background >> 24;
            byte b = (byte)((_background & 0xFF) * a / 255), g = (byte)(((_background >> 8) & 0xFF) * a / 255), r = (byte)(((_background >> 16) & 0xFF) * a / 255);
            for (int i = 0; i < _frame.Length; i += 4)
            {
                _frame[i] = b;
                _frame[i + 1] = g;
                _frame[i + 2] = r;
                _frame[i + 3] = (byte)a;
            }
        }

        _client.OnFrameReady();
    }

    /// <inheritdoc/>
    public bool ReadFrame(PlatformWebFrameReader reader)
    {
        lock (_frameLock)
        {
            if (_frame is null)
            {
                return false;
            }

            GCHandle pin = GCHandle.Alloc(_frame, GCHandleType.Pinned);
            try
            {
                reader(pin.AddrOfPinnedObject(), _frameWidth, _frameHeight, _frameWidth * 4, new PixelRect(0, 0, _frameWidth, _frameHeight));
            }
            finally
            {
                pin.Free();
            }

            return true;
        }
    }

    /// <inheritdoc/>
    public void SendPointer(PlatformWebPointerEvent e) => Input.Add(FormattableString.Invariant($"{e.Kind} {e.X:0.#},{e.Y:0.#} button={e.Button} clicks={e.ClickCount} wheel={e.WheelX:0.##},{e.WheelY:0.##} {e.Modifiers}"));

    /// <inheritdoc/>
    public void SendKey(PlatformWebKeyEvent e) => Input.Add($"{(e.IsDown ? "KeyDown" : "KeyUp")} {e.Key} {e.Modifiers}");

    /// <inheritdoc/>
    public void SendText(string text) => Input.Add("Text " + text);

    /// <inheritdoc/>
    public void SetFocus(bool focused) => IsFocused = focused;

    /// <inheritdoc/>
    public void OpenDevTools()
    {
        if (DevToolsUnsupported)
        {
            throw new NotSupportedException("the headless engine was told to have no developer tools");
        }

        DevToolsOpenCount++;
    }

    /// <inheritdoc/>
    public Task<bool> CapturePngAsync(Stream png) => Task.FromResult(false);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _context.Removed(this);
        }
    }
}
