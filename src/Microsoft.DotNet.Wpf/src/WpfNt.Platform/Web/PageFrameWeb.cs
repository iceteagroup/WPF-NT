// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Web;

/// <summary>
/// The page of the browser or remote backend, as the iframe web engine (<see cref="PageFrameWebEngine"/>) uses it: its
/// calls go to the page's script (wpf-nt.js <c>webview*</c> functions), whose events come back through
/// <see cref="PageFrameWebEngine.OnEvent"/>.
/// </summary>
public interface IPageFrames
{
    /// <summary>The page's id of a window of the backend, or -1 when the window is not one.</summary>
    int WindowId(IPlatformWindow window);

    /// <summary>Calls a <c>webview*</c> function of the page's script.</summary>
    void Call(string function, params object?[] arguments);
}

/// <summary>
/// The web engine of the browser and remote backends: an &lt;iframe&gt; over the window's canvas (in the window's
/// element, so it moves and stacks with it). The browser's rules apply: a page of another origin is only shown (no
/// script, no messages, and only when the site allows framing); a page of the application's origin, and HTML documents,
/// get scripts, <c>chrome.webview</c> messages and the title. The view keeps its own history (the iframe's would move
/// the whole page's). No custom schemes: a HybridWebView needs the application's files served by the page's server.
/// </summary>
public sealed class PageFrameWebEngine : IPlatformWebEngine
{
    private readonly IPageFrames _page;
    private readonly Dictionary<int, PageFrameWebView> _views = new();
    private int _nextId = 1;

    /// <summary>Creates the engine of a backend's page.</summary>
    public PageFrameWebEngine(string name, IPageFrames page)
    {
        Name = name;
        _page = page;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public string? Version => null;

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        reason = null;
        return true;
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options) => new Context(this);

    /// <summary>
    /// An event of a view's iframe (wpf-nt.js <c>pushView</c>): 1 loaded (<paramref name="text"/> the URL when the page
    /// can tell, <paramref name="extra"/> the title), 2 a bridge message, 3 the title, 5 a script's result
    /// (<paramref name="request"/>, <paramref name="ok"/>).
    /// </summary>
    public void OnEvent(int id, int kind, string text, string extra, bool ok, int request)
    {
        if (_views.TryGetValue(id, out PageFrameWebView? view))
        {
            view.OnEvent(kind, text, extra, ok, request);
        }
    }

    internal int Add(PageFrameWebView view)
    {
        int id = _nextId++;
        _views[id] = view;
        return id;
    }

    internal void Remove(int id) => _views.Remove(id);

    internal IPageFrames Page => _page;

    private sealed class Context : IPlatformWebContext
    {
        private readonly PageFrameWebEngine _engine;

        internal Context(PageFrameWebEngine engine) => _engine = engine;

        public IPlatformWebView CreateView(IPlatformWebViewClient client) => new PageFrameWebView(_engine, client);

        // The page's cookies are the browser's: not reachable from here.
        public Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri) => Task.FromResult<IReadOnlyList<PlatformWebCookie>>(Array.Empty<PlatformWebCookie>());

        public Task SetCookieAsync(PlatformWebCookie cookie) => Task.CompletedTask;

        public Task DeleteCookieAsync(PlatformWebCookie cookie) => Task.CompletedTask;

        public Task DeleteAllCookiesAsync() => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}

/// <summary>A view of <see cref="PageFrameWebEngine"/>: one iframe.</summary>
internal sealed class PageFrameWebView : IPlatformWebView
{
    private const string Post = "function(m){window.__wpfntPost(m);}";

    private readonly PageFrameWebEngine _engine;
    private readonly IPlatformWebViewClient _client;
    private readonly int _id;
    private readonly Dictionary<string, string> _userScripts = new();
    private readonly Dictionary<int, TaskCompletionSource<string>> _scripts = new();
    private readonly List<(string Uri, string? Html)> _history = new();
    private PlatformWebSettings _settings = new();
    private int _index = -1;
    private int _nextRequest;
    private ulong _navigation;
    private int _windowId = -1;
    private bool _visible = true; // as WebView2's controller
    private (double X, double Y, double Width, double Height) _bounds;
    private bool _disposed;

    internal PageFrameWebView(PageFrameWebEngine engine, IPlatformWebViewClient client)
    {
        _engine = engine;
        _client = client;
        _id = engine.Add(this);
    }

    public PlatformWebPresentation Presentation => PlatformWebPresentation.NativeView;

    public string UserAgent => _settings.UserAgent ?? "";

    public void SetHost(IPlatformWindow? window)
    {
        int windowId = window is null ? -1 : _engine.Page.WindowId(window);
        if (windowId == _windowId || _disposed)
        {
            return;
        }

        if (_windowId >= 0)
        {
            _engine.Page.Call("webviewDestroy", _id);
        }

        _windowId = windowId;
        if (windowId >= 0)
        {
            _engine.Page.Call("webviewCreate", windowId, _id);
            _engine.Page.Call("webviewBounds", _id, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height);
            _engine.Page.Call("webviewVisible", _id, _visible);
            UpdateScripts();
        }
    }

    public void SetBounds(double x, double y, double width, double height, double scale)
    {
        _bounds = (x, y, width, height);
        Call("webviewBounds", _id, x, y, width, height);
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        Call("webviewVisible", _id, visible);
    }

    public void SetFocus(bool focused)
    {
        if (focused)
        {
            Call("webviewFocus", _id);
        }
    }

    public void Navigate(string uri) => Load(uri, null, true);

    public void LoadHtml(string html) => Load("about:blank", html, true);

    private void Load(string uri, string? html, bool addToHistory)
    {
        ulong id = ++_navigation;
        _client.OnNavigationStarting(new PlatformWebNavigation { Id = id, Uri = uri }, allow =>
        {
            if (_disposed || id != _navigation)
            {
                return;
            }

            if (!allow)
            {
                _client.OnNavigationCompleted(id, false, 0, PlatformWebError.OperationCanceled);
                return;
            }

            if (addToHistory)
            {
                if (_index < _history.Count - 1)
                {
                    _history.RemoveRange(_index + 1, _history.Count - _index - 1);
                }

                _history.Add((uri, html));
                _index = _history.Count - 1;
            }

            _client.OnSourceChanged(uri, true);
            _client.OnContentLoading(id);
            _client.OnHistoryChanged(_index > 0, _index < _history.Count - 1);
            if (html is not null)
            {
                Call("webviewHtml", _id, html);
            }
            else
            {
                Call("webviewNavigate", _id, uri);
            }
        });
    }

    public void Reload()
    {
        if (_index >= 0)
        {
            (string uri, string? html) = _history[_index];
            Load(uri, html, false);
        }
    }

    public void Stop() => Call("webviewStop", _id);

    public void GoBack()
    {
        if (_index > 0)
        {
            _index--;
            Reload();
        }
    }

    public void GoForward()
    {
        if (_index < _history.Count - 1)
        {
            _index++;
            Reload();
        }
    }

    public Task<string> ExecuteScriptAsync(string script)
    {
        if (_windowId < 0 || _disposed)
        {
            return Task.FromException<string>(new InvalidOperationException("The web view is not shown."));
        }

        int request = ++_nextRequest;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _scripts[request] = result;
        Call("webviewEval", _id, request, NativeWebScripts.JsonResult(script));
        return result.Task;
    }

    public void AddUserScript(string id, string source)
    {
        _userScripts[id] = source;
        UpdateScripts();
    }

    public void RemoveUserScript(string id)
    {
        _userScripts.Remove(id);
        UpdateScripts();
    }

    // Run in each document of the application's origin when it loads (an iframe has no document-start hook).
    private void UpdateScripts()
    {
        var scripts = new List<string> { PlatformWeb.BridgeScript(Post) };
        scripts.AddRange(_userScripts.Values);
        Call("webviewScripts", _id, scripts.ToArray());
    }

    public void PostWebMessage(string json) => Call("webviewPost", _id, json);

    public void ApplySettings(PlatformWebSettings settings) => _settings = settings;

    public void SetZoom(double zoom)
    {
    }

    public void SetBackgroundColor(uint argb)
    {
    }

    public bool ReadFrame(PlatformWebFrameReader reader) => false;

    public void SendPointer(PlatformWebPointerEvent e)
    {
    }

    public void SendKey(PlatformWebKeyEvent e)
    {
    }

    public void SendText(string text)
    {
    }

    public void OpenDevTools()
    {
    }

    public Task<bool> CapturePngAsync(Stream png) => Task.FromResult(false);

    internal void OnEvent(int kind, string text, string extra, bool ok, int request)
    {
        switch (kind)
        {
            case 1:
                if (text.Length > 0 && _index >= 0 && text != _history[_index].Uri && !text.StartsWith("about:", StringComparison.Ordinal))
                {
                    // A link followed inside a page of the application's origin.
                    _history.RemoveRange(_index + 1, _history.Count - _index - 1);
                    _history.Add((text, null));
                    _index = _history.Count - 1;
                    _client.OnSourceChanged(text, true);
                    _client.OnHistoryChanged(_index > 0, false);
                }

                if (extra.Length > 0)
                {
                    _client.OnTitleChanged(extra);
                }

                _client.OnNavigationCompleted(_navigation, ok, ok ? 200 : 0, ok ? PlatformWebError.Unknown : PlatformWebError.CannotConnect);
                break;
            case 2:
                NativeWebScripts.HandleBridgeMessage(text, _client, _navigation, _settings.WebMessageEnabled);
                break;
            case 3:
                _client.OnTitleChanged(text);
                break;
            case 5:
                if (_scripts.Remove(request, out TaskCompletionSource<string>? result))
                {
                    if (ok)
                    {
                        result.TrySetResult(text);
                    }
                    else
                    {
                        result.TrySetException(new InvalidOperationException("The script cannot run in this page (another origin): " + text));
                    }
                }

                break;
        }
    }

    private void Call(string function, params object?[] arguments)
    {
        if (_windowId >= 0 && !_disposed)
        {
            _engine.Page.Call(function, arguments);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_windowId >= 0)
        {
            _engine.Page.Call("webviewDestroy", _id);
        }

        _disposed = true;
        _engine.Remove(_id);
        foreach (TaskCompletionSource<string> script in _scripts.Values)
        {
            script.TrySetCanceled();
        }
    }
}
