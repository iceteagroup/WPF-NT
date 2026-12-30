// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.Web;

namespace Microsoft.Web.WebView2.Core;

/// <summary>
/// A web view: navigation, scripts, messages, resource requests and their events, over the platform's web engine
/// (docs/WEBVIEW.md). Events are raised on the thread that created the controller.
/// </summary>
public class CoreWebView2
{
    private readonly CoreWebView2Environment _environment;
    private readonly CoreWebView2Controller _controller;
    private readonly IPlatformWebView _view;
    private readonly List<ResourceFilter> _filters = new();
    private int _nextScriptId;
    private bool _closed;
    private string _source = "about:blank";
    private string _title = "";
    private string _statusText = "";
    private bool _canGoBack;
    private bool _canGoForward;

    internal CoreWebView2(CoreWebView2Environment environment, CoreWebView2Controller controller, IPlatformWebView view, CoreWebView2CookieManager cookies, CoreWebView2Profile profile)
    {
        _environment = environment;
        _controller = controller;
        _view = view;
        CookieManager = cookies;
        Profile = profile;
        Settings = new CoreWebView2Settings(view.ApplySettings, () => view.UserAgent);
        Settings.Apply();
    }

    internal void MarkClosed() => _closed = true;

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new InvalidOperationException("The CoreWebView2 has been closed (its controller was closed).");
        }
    }

    // Properties.

    /// <summary>Gets the settings.</summary>
    public CoreWebView2Settings Settings { get; }

    /// <summary>Gets the URI of the current document.</summary>
    public string Source => _source;

    /// <summary>Gets the document's title.</summary>
    public string DocumentTitle => _title;

    /// <summary>Gets whether the history can go back.</summary>
    public bool CanGoBack => _canGoBack;

    /// <summary>Gets whether the history can go forward.</summary>
    public bool CanGoForward => _canGoForward;

    /// <summary>Gets the id of the engine's process (the engines run in or under the application's process: its id).</summary>
    public uint BrowserProcessId => (uint)System.Environment.ProcessId;

    /// <summary>Gets whether an element is full screen (not reported: false).</summary>
    public bool ContainsFullScreenElement => false;

    /// <summary>Gets the environment.</summary>
    public CoreWebView2Environment Environment => _environment;

    /// <summary>Gets the cookie manager of the web view's profile.</summary>
    public CoreWebView2CookieManager CookieManager { get; }

    /// <summary>Gets the profile.</summary>
    public CoreWebView2Profile Profile { get; }

    /// <summary>Gets the status bar text (the URI of the link under the pointer).</summary>
    public string StatusBarText => _statusText;

    /// <summary>Gets the favicon URI (not reported: empty).</summary>
    public string FaviconUri => "";

    /// <summary>Gets whether audio plays (not reported: false).</summary>
    public bool IsDocumentPlayingAudio => false;

    /// <summary>Gets or sets whether audio is muted (ignored).</summary>
    public bool IsMuted { get; set; }

    /// <summary>Gets whether the web view is suspended (never).</summary>
    public bool IsSuspended => false;

    /// <summary>Gets whether the default download dialog is open (never).</summary>
    public bool IsDefaultDownloadDialogOpen => false;

    // Events.

    /// <summary>Raised before a main-frame navigation; setting <c>Cancel</c> stops it.</summary>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? NavigationStarting;

    /// <summary>Raised before a child frame's navigation.</summary>
    public event EventHandler<CoreWebView2NavigationStartingEventArgs>? FrameNavigationStarting;

    /// <summary>Raised when the new document starts loading.</summary>
    public event EventHandler<CoreWebView2ContentLoadingEventArgs>? ContentLoading;

    /// <summary>Raised when <see cref="Source"/> changes.</summary>
    public event EventHandler<CoreWebView2SourceChangedEventArgs>? SourceChanged;

    /// <summary>Raised when the history changes.</summary>
    public event EventHandler<object>? HistoryChanged;

    /// <summary>Raised when the document's DOMContentLoaded event ran.</summary>
    public event EventHandler<CoreWebView2DOMContentLoadedEventArgs>? DOMContentLoaded;

    /// <summary>Raised when a main-frame navigation ends.</summary>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? NavigationCompleted;

    /// <summary>Not raised: child frames' completions are not reported by every engine.</summary>
    public event EventHandler<CoreWebView2NavigationCompletedEventArgs>? FrameNavigationCompleted
    {
        add { }
        remove { }
    }

    /// <summary>Raised when the title changes.</summary>
    public event EventHandler<object>? DocumentTitleChanged;

    /// <summary>Raised when the page posts a message.</summary>
    public event EventHandler<CoreWebView2WebMessageReceivedEventArgs>? WebMessageReceived;

    /// <summary>Raised for requests matching a filter: custom schemes (every engine) and, on engines that can intercept them, other URIs.</summary>
    public event EventHandler<CoreWebView2WebResourceRequestedEventArgs>? WebResourceRequested;

    /// <summary>Raised when the page opens a window.</summary>
    public event EventHandler<CoreWebView2NewWindowRequestedEventArgs>? NewWindowRequested;

    /// <summary>Raised when the page asks for a permission.</summary>
    public event EventHandler<CoreWebView2PermissionRequestedEventArgs>? PermissionRequested;

    /// <summary>Raised when a server asks for credentials.</summary>
    public event EventHandler<CoreWebView2BasicAuthenticationRequestedEventArgs>? BasicAuthenticationRequested;

    /// <summary>Raised when the engine's web content process ends.</summary>
    public event EventHandler<CoreWebView2ProcessFailedEventArgs>? ProcessFailed;

    /// <summary>Raised when the page calls <c>window.close()</c>.</summary>
    public event EventHandler<object>? WindowCloseRequested;

    /// <summary>Raised when <see cref="StatusBarText"/> changes.</summary>
    public event EventHandler<object>? StatusBarTextChanged;

    /// <summary>Not raised (full screen is not reported).</summary>
    public event EventHandler<object>? ContainsFullScreenElementChanged
    {
        add { }
        remove { }
    }

    /// <summary>Not raised (the favicon is not reported).</summary>
    public event EventHandler<object>? FaviconChanged
    {
        add { }
        remove { }
    }

    /// <summary>Not raised (the engines' own dialogs are used).</summary>
    public event EventHandler<CoreWebView2ScriptDialogOpeningEventArgs>? ScriptDialogOpening
    {
        add { }
        remove { }
    }

    /// <summary>Not raised.</summary>
    public event EventHandler<object>? IsMutedChanged
    {
        add { }
        remove { }
    }

    /// <summary>Not raised.</summary>
    public event EventHandler<object>? IsDocumentPlayingAudioChanged
    {
        add { }
        remove { }
    }

    /// <summary>Not raised.</summary>
    public event EventHandler<object>? IsDefaultDownloadDialogOpenChanged
    {
        add { }
        remove { }
    }

    // Navigation.

    /// <summary>Navigates to an absolute URI.</summary>
    public void Navigate(string uri)
    {
        ThrowIfClosed();
        if (!Uri.TryCreate(uri, UriKind.Absolute, out _))
        {
            throw new ArgumentException("The URI is not absolute or not valid.", nameof(uri));
        }

        _view.Navigate(uri);
    }

    /// <summary>Shows an HTML document (its origin is about:blank).</summary>
    public void NavigateToString(string htmlContent)
    {
        ThrowIfClosed();
        _view.LoadHtml(htmlContent ?? "");
    }

    /// <summary>Navigates with a request: GET requests only (the engines take no method, body or headers).</summary>
    public void NavigateWithWebResourceRequest(CoreWebView2WebResourceRequest Request)
    {
        if (!string.Equals(Request.Method, "GET", StringComparison.OrdinalIgnoreCase) || Request.Content is not null)
        {
            throw Unsupported.Member("CoreWebView2.NavigateWithWebResourceRequest with a method other than GET or a body", "the platforms' engines navigate to URIs only");
        }

        Navigate(Request.Uri);
    }

    /// <summary>Reloads the page.</summary>
    public void Reload()
    {
        ThrowIfClosed();
        _view.Reload();
    }

    /// <summary>Stops loading.</summary>
    public void Stop()
    {
        ThrowIfClosed();
        _view.Stop();
    }

    /// <summary>Goes back.</summary>
    public void GoBack()
    {
        ThrowIfClosed();
        _view.GoBack();
    }

    /// <summary>Goes forward.</summary>
    public void GoForward()
    {
        ThrowIfClosed();
        _view.GoForward();
    }

    // Scripts and messages.

    /// <summary>Runs a script in the main frame; the result is JSON ("null" for undefined or when the script throws).</summary>
    public Task<string> ExecuteScriptAsync(string javaScript)
    {
        ThrowIfClosed();
        return _view.ExecuteScriptAsync(javaScript ?? "");
    }

    /// <summary>Adds a script that runs in every new document before the page's own scripts; returns its id.</summary>
    public Task<string> AddScriptToExecuteOnDocumentCreatedAsync(string javaScript)
    {
        ThrowIfClosed();
        string id = "wpfnt-script-" + Interlocked.Increment(ref _nextScriptId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _view.AddUserScript(id, javaScript ?? "");
        return Task.FromResult(id);
    }

    /// <summary>Removes a script added with <see cref="AddScriptToExecuteOnDocumentCreatedAsync"/>.</summary>
    public void RemoveScriptToExecuteOnDocumentCreated(string id)
    {
        ThrowIfClosed();
        _view.RemoveUserScript(id);
    }

    /// <summary>Posts a message (JSON) to the page: <c>window.chrome.webview</c>'s <c>message</c> event.</summary>
    public void PostWebMessageAsJson(string webMessageAsJson)
    {
        ThrowIfClosed();
        try
        {
            using JsonDocument document = JsonDocument.Parse(webMessageAsJson);
        }
        catch (JsonException e)
        {
            throw new ArgumentException("The web message is not valid JSON.", nameof(webMessageAsJson), e);
        }

        if (Settings.IsWebMessageEnabled)
        {
            _view.PostWebMessage(webMessageAsJson);
        }
    }

    /// <summary>Posts a string message to the page.</summary>
    public void PostWebMessageAsString(string webMessageAsString)
    {
        ThrowIfClosed();
        if (Settings.IsWebMessageEnabled)
        {
            _view.PostWebMessage(JsonSerializer.Serialize(webMessageAsString ?? ""));
        }
    }

    /// <summary>Not supported: host objects need COM (IDispatch) proxies in the page.</summary>
    public void AddHostObjectToScript(string name, object rawObject)
        => throw Unsupported.Member("CoreWebView2.AddHostObjectToScript", "host objects are COM (IDispatch) proxies; use WebMessageReceived and PostWebMessageAsJson");

    /// <summary>Not supported (see <see cref="AddHostObjectToScript"/>).</summary>
    public void RemoveHostObjectFromScript(string name)
        => throw Unsupported.Member("CoreWebView2.RemoveHostObjectFromScript", "host objects are COM (IDispatch) proxies");

    /// <summary>
    /// Calls a Chrome DevTools Protocol method. WPF NT answers <c>Browser.getVersion</c> and <c>Runtime.evaluate</c>
    /// (the expression's value); other methods fail with <see cref="NotSupportedException"/> (the engines do not speak
    /// the protocol).
    /// </summary>
    public async Task<string> CallDevToolsProtocolMethodAsync(string methodName, string parametersAsJson)
    {
        ThrowIfClosed();
        switch (methodName)
        {
            case "Browser.getVersion":
                return JsonSerializer.Serialize(new Dictionary<string, string>
                {
                    ["protocolVersion"] = "1.3",
                    ["product"] = _environment.BrowserVersionString,
                    ["revision"] = "",
                    ["userAgent"] = Settings.UserAgent,
                    ["jsVersion"] = "",
                });
            case "Runtime.evaluate":
                using (JsonDocument parameters = JsonDocument.Parse(string.IsNullOrEmpty(parametersAsJson) ? "{}" : parametersAsJson))
                {
                    string expression = parameters.RootElement.TryGetProperty("expression", out JsonElement e) ? e.GetString() ?? "" : "";
                    string value = await _view.ExecuteScriptAsync(expression).ConfigureAwait(true);
                    return "{\"result\":{\"type\":\"object\",\"value\":" + value + "}}";
                }

            default:
                if (WebViewTrace.Enabled)
                {
                    WebViewTrace.Write("CallDevToolsProtocolMethodAsync " + methodName + " " + parametersAsJson);
                }

                throw Unsupported.Member("CoreWebView2.CallDevToolsProtocolMethodAsync(\"" + methodName + "\")", "the platforms' engines do not implement the Chrome DevTools Protocol");
        }
    }

    /// <summary>Not supported: the engines do not implement the Chrome DevTools Protocol.</summary>
    public object GetDevToolsProtocolEventReceiver(string eventName)
        => throw Unsupported.Member("CoreWebView2.GetDevToolsProtocolEventReceiver", "the platforms' engines do not implement the Chrome DevTools Protocol");

    /// <summary>
    /// Opens the engine's developer tools: WebKit's Web Inspector in a window of its own on Linux. Does nothing while
    /// <see cref="CoreWebView2Settings.AreDevToolsEnabled"/> is false. Throws <see cref="NotSupportedException"/> on
    /// the engines that cannot open them from code, with how they are opened there: WKWebView on macOS and iOS
    /// (Safari's Develop menu) and Android's WebView (chrome://inspect).
    /// </summary>
    public void OpenDevToolsWindow()
    {
        ThrowIfClosed();
        if (!Settings.AreDevToolsEnabled)
        {
            if (WebViewTrace.Enabled)
            {
                WebViewTrace.Write("OpenDevToolsWindow: AreDevToolsEnabled is false");
            }

            return;
        }

        try
        {
            _view.OpenDevTools();
        }
        catch (NotSupportedException e)
        {
            throw Unsupported.Member("CoreWebView2.OpenDevToolsWindow", e.Message);
        }
    }

    /// <summary>Not supported: there is no task manager.</summary>
    public void OpenTaskManagerWindow()
        => throw Unsupported.Member("CoreWebView2.OpenTaskManagerWindow", "the engines have no task manager");

    /// <summary>Writes an image of the visible page to <paramref name="imageStream"/> (PNG only).</summary>
    public async Task CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat imageFormat, Stream imageStream)
    {
        ThrowIfClosed();
        if (imageFormat != CoreWebView2CapturePreviewImageFormat.Png)
        {
            throw Unsupported.Member("CoreWebView2.CapturePreviewAsync with JPEG", "WPF NT captures PNG images only");
        }

        if (!await _view.CapturePngAsync(imageStream).ConfigureAwait(true))
        {
            throw Unsupported.Member("CoreWebView2.CapturePreviewAsync", "this engine shows the page in a native view and cannot capture it");
        }
    }

    /// <summary>Not supported: virtual host mappings need https interception, which the engines do not offer (use a custom scheme).</summary>
    public void SetVirtualHostNameToFolderMapping(string hostName, string folderPath, CoreWebView2HostResourceAccessKind accessKind)
        => throw Unsupported.Member("CoreWebView2.SetVirtualHostNameToFolderMapping", "the platforms' engines cannot answer https requests from the application; register a custom scheme (CoreWebView2CustomSchemeRegistration) and answer it in WebResourceRequested");

    /// <summary>Not supported (see <see cref="SetVirtualHostNameToFolderMapping"/>).</summary>
    public void ClearVirtualHostNameToFolderMapping(string hostName)
        => throw Unsupported.Member("CoreWebView2.ClearVirtualHostNameToFolderMapping", "virtual host mappings are not supported");

    /// <summary>Not supported: printing to PDF.</summary>
    public Task<bool> PrintToPdfAsync(string ResultFilePath, CoreWebView2PrintSettings? printSettings = null)
        => throw Unsupported.Member("CoreWebView2.PrintToPdfAsync", "printing is not implemented for the platforms' engines yet");

    /// <summary>Does nothing: the web view is never suspended.</summary>
    public Task<bool> TrySuspendAsync() => Task.FromResult(false);

    /// <summary>Does nothing: the web view is never suspended.</summary>
    public void Resume()
    {
    }

    /// <summary>Does nothing (certificate error decisions are not remembered).</summary>
    public Task ClearServerCertificateErrorActionsAsync() => Task.CompletedTask;

    // Resource filters.

    /// <summary>Raises <see cref="WebResourceRequested"/> for URIs matching <paramref name="uri"/> ('*' and '?' wildcards) of a kind.</summary>
    public void AddWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext ResourceContext)
        => AddWebResourceRequestedFilter(uri, ResourceContext, CoreWebView2WebResourceRequestSourceKinds.Document);

    /// <summary>Raises <see cref="WebResourceRequested"/> for matching URIs of a kind from the given sources.</summary>
    public void AddWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext ResourceContext, CoreWebView2WebResourceRequestSourceKinds RequestSourceKinds)
    {
        ThrowIfClosed();
        _filters.Add(new ResourceFilter(uri ?? "*", ResourceContext, RequestSourceKinds));
    }

    /// <summary>Removes a filter.</summary>
    public void RemoveWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext ResourceContext)
        => RemoveWebResourceRequestedFilter(uri, ResourceContext, CoreWebView2WebResourceRequestSourceKinds.Document);

    /// <summary>Removes a filter.</summary>
    public void RemoveWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext ResourceContext, CoreWebView2WebResourceRequestSourceKinds RequestSourceKinds)
        => _filters.RemoveAll(f => f.Pattern == uri && f.Context == ResourceContext && f.SourceKinds == RequestSourceKinds);

    internal bool MatchesFilter(string uri, CoreWebView2WebResourceContext context)
    {
        foreach (ResourceFilter filter in _filters)
        {
            if ((filter.SourceKinds & CoreWebView2WebResourceRequestSourceKinds.Document) == 0)
            {
                continue;
            }

            // The engines do not tell the kind of a custom scheme request: a guess of "Other" matches every kind.
            bool contextMatches = filter.Context == CoreWebView2WebResourceContext.All || filter.Context == context || context == CoreWebView2WebResourceContext.Other;
            if (contextMatches && Wildcard.Matches(filter.Pattern, uri))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The kind of a custom scheme request: the main document, else from the URI's extension.</summary>
    internal static CoreWebView2WebResourceContext GuessContext(PlatformWebRequest request)
    {
        if (request.IsMainFrameDocument)
        {
            return CoreWebView2WebResourceContext.Document;
        }

        string path = request.Uri;
        int end = path.IndexOfAny(['?', '#']);
        if (end >= 0)
        {
            path = path.Substring(0, end);
        }

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".js" or ".mjs" => CoreWebView2WebResourceContext.Script,
            ".css" => CoreWebView2WebResourceContext.Stylesheet,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".svg" or ".webp" or ".ico" or ".bmp" => CoreWebView2WebResourceContext.Image,
            ".woff" or ".woff2" or ".ttf" or ".otf" => CoreWebView2WebResourceContext.Font,
            ".mp4" or ".webm" or ".mp3" or ".ogg" or ".wav" => CoreWebView2WebResourceContext.Media,
            ".vtt" => CoreWebView2WebResourceContext.TextTrack,
            ".html" or ".htm" => CoreWebView2WebResourceContext.Document,
            _ => CoreWebView2WebResourceContext.Other,
        };
    }

    // Notifications from the engine (on the controller's thread).

    internal void OnNavigationStarting(PlatformWebNavigation navigation, Action<bool> decide)
    {
        var args = new CoreWebView2NavigationStartingEventArgs(navigation.Uri, navigation.IsUserInitiated, navigation.IsRedirected, navigation.Id, new CoreWebView2HttpRequestHeaders(navigation.Headers));
        try
        {
            (navigation.IsMainFrame ? NavigationStarting : FrameNavigationStarting)?.Invoke(this, args);
        }
        finally
        {
            decide(!args.Cancel);
        }
    }

    internal void OnContentLoading(ulong id) => ContentLoading?.Invoke(this, new CoreWebView2ContentLoadingEventArgs(id));

    internal void OnSourceChanged(string uri, bool isNewDocument)
    {
        _source = uri;
        SourceChanged?.Invoke(this, new CoreWebView2SourceChangedEventArgs(isNewDocument));
    }

    internal void OnHistoryChanged(bool canGoBack, bool canGoForward)
    {
        _canGoBack = canGoBack;
        _canGoForward = canGoForward;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void OnDomContentLoaded(ulong id) => DOMContentLoaded?.Invoke(this, new CoreWebView2DOMContentLoadedEventArgs(id));

    internal void OnNavigationCompleted(ulong id, bool success, int status, PlatformWebError error)
        => NavigationCompleted?.Invoke(this, new CoreWebView2NavigationCompletedEventArgs(success, success ? CoreWebView2WebErrorStatus.Unknown : (CoreWebView2WebErrorStatus)(int)error, id, status));

    internal void OnTitleChanged(string title)
    {
        if (_title != title)
        {
            _title = title;
            DocumentTitleChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal void OnWebMessage(string json, string source)
    {
        if (Settings.IsWebMessageEnabled)
        {
            WebMessageReceived?.Invoke(this, new CoreWebView2WebMessageReceivedEventArgs(source, json));
        }
    }

    internal void OnResourceRequested(PlatformWebRequest request, Action<PlatformWebResponse?> respond)
    {
        CoreWebView2WebResourceContext context = GuessContext(request);
        if (WebResourceRequested is null || !MatchesFilter(request.Uri, context))
        {
            respond(null);
            return;
        }

        var webRequest = new CoreWebView2WebResourceRequest(request.Uri, request.Method, request.Body is null ? null : new MemoryStream(request.Body, writable: false), request.Headers);
        var args = new CoreWebView2WebResourceRequestedEventArgs(webRequest, context, CoreWebView2WebResourceRequestSourceKinds.Document);
        try
        {
            WebResourceRequested.Invoke(this, args);
        }
        finally
        {
            args.Deferrals.WhenComplete(() =>
            {
                if (args.Response is not { } response)
                {
                    respond(null);
                    return;
                }

                PlatformWebResponse platformResponse;
                try
                {
                    platformResponse = new PlatformWebResponse
                    {
                        StatusCode = response.StatusCode,
                        ReasonPhrase = response.ReasonPhrase,
                        Body = response.ReadContent(),
                    };
                    platformResponse.Headers.AddRange(response.Headers.List);
                }
                catch (Exception e)
                {
                    WebViewTrace.Write("WebResourceRequested response failed: " + e.Message);
                    respond(null);
                    return;
                }

                respond(platformResponse);
            });
        }
    }

    internal void OnNewWindowRequested(string uri, bool isUserInitiated, Action<bool> handled)
    {
        var args = new CoreWebView2NewWindowRequestedEventArgs(uri, isUserInitiated);
        try
        {
            NewWindowRequested?.Invoke(this, args);
        }
        finally
        {
            args.Deferrals.WhenComplete(() =>
            {
                if (args.NewWindow is { } window)
                {
                    window.Navigate(uri);
                }
                else if (!args.Handled)
                {
                    OpenInSystemBrowser(uri);
                }

                handled(true);
            });
        }
    }

    private static void OpenInSystemBrowser(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) || parsed.Scheme is not ("http" or "https" or "mailto"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            WebViewTrace.Write("opening " + uri + " in the system's browser failed: " + e.Message);
        }
    }

    internal void OnPermissionRequested(PlatformWebPermission permission, string uri, bool isUserInitiated, Action<bool?> decide)
    {
        var args = new CoreWebView2PermissionRequestedEventArgs(uri, (CoreWebView2PermissionKind)(int)permission, isUserInitiated);
        try
        {
            PermissionRequested?.Invoke(this, args);
        }
        finally
        {
            args.Deferrals.WhenComplete(() => decide(args.State switch
            {
                CoreWebView2PermissionState.Allow => true,
                CoreWebView2PermissionState.Deny => false,
                _ => null,
            }));
        }
    }

    internal void OnAuthenticationRequested(string uri, string realm, Action<(string UserName, string Password)?> respond)
    {
        var args = new CoreWebView2BasicAuthenticationRequestedEventArgs(uri, realm);
        try
        {
            BasicAuthenticationRequested?.Invoke(this, args);
        }
        finally
        {
            args.Deferrals.WhenComplete(() => respond(args.Cancel || BasicAuthenticationRequested is null || args.Response.UserName is null
                ? null
                : (args.Response.UserName, args.Response.Password ?? "")));
        }
    }

    internal void OnCloseRequested() => WindowCloseRequested?.Invoke(this, EventArgs.Empty);

    internal void OnProcessFailed(PlatformWebProcessFailure failure)
        => ProcessFailed?.Invoke(this, new CoreWebView2ProcessFailedEventArgs(
            failure == PlatformWebProcessFailure.Unresponsive ? CoreWebView2ProcessFailedKind.RenderProcessUnresponsive : CoreWebView2ProcessFailedKind.RenderProcessExited,
            failure switch
            {
                PlatformWebProcessFailure.OutOfMemory => CoreWebView2ProcessFailedReason.OutOfMemory,
                PlatformWebProcessFailure.Terminated => CoreWebView2ProcessFailedReason.Terminated,
                PlatformWebProcessFailure.Unresponsive => CoreWebView2ProcessFailedReason.Unresponsive,
                _ => CoreWebView2ProcessFailedReason.Crashed,
            }));

    internal void OnStatusTextChanged(string text)
    {
        _statusText = text;
        StatusBarTextChanged?.Invoke(this, EventArgs.Empty);
    }

    private readonly record struct ResourceFilter(string Pattern, CoreWebView2WebResourceContext Context, CoreWebView2WebResourceRequestSourceKinds SourceKinds);
}

/// <summary>WebView2's filter wildcards: '*' matches any characters, '?' one character; case-insensitive.</summary>
internal static class Wildcard
{
    internal static bool Matches(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}

/// <summary>Diagnostics: <c>WPFNT_WEBVIEW_TRACE=1</c> writes the facade's decisions to standard error.</summary>
internal static class WebViewTrace
{
    internal static readonly bool Enabled = System.Environment.GetEnvironmentVariable("WPFNT_WEBVIEW_TRACE") == "1";

    internal static void Write(string message)
    {
        if (Enabled)
        {
            Console.Error.WriteLine("WPF NT WebView2: " + message);
        }
    }
}

/// <summary>
/// Receives an engine view's notifications on the engine's thread and raises them on the controller's thread (its
/// synchronization context: the WPF dispatcher), where the events of <see cref="CoreWebView2"/> run.
/// </summary>
internal sealed class ControllerClient : IPlatformWebViewClient
{
    private readonly SynchronizationContext? _context;
    private int _frameQueued;

    internal ControllerClient(SynchronizationContext? context) => _context = context;

    internal CoreWebView2 Core { get; set; } = null!;

    internal CoreWebView2Controller Controller { get; set; } = null!;

    private void Post(Action action)
    {
        if (_context is null)
        {
            Run(action);
        }
        else
        {
            _context.Post(static state => Run((Action)state!), action);
        }
    }

    // An application handler's exception propagates on the controller's thread (the dispatcher), as with WebView2.
    private static void Run(Action action) => action();

    private bool Live => !Controller.IsClosed;

    public void OnNavigationStarting(PlatformWebNavigation navigation, Action<bool> decide)
    {
        WebViewTrace.Write($"NavigationStarting {navigation.Id} {navigation.Uri} main={navigation.IsMainFrame}");
        Post(() =>
        {
            if (Live)
            {
                Core.OnNavigationStarting(navigation, decide);
            }
            else
            {
                decide(false);
            }
        });
    }

    public void OnContentLoading(ulong navigationId) => Post(() =>
    {
        if (Live)
        {
            Core.OnContentLoading(navigationId);
        }
    });

    public void OnSourceChanged(string uri, bool isNewDocument) => Post(() =>
    {
        if (Live)
        {
            Core.OnSourceChanged(uri, isNewDocument);
        }
    });

    public void OnHistoryChanged(bool canGoBack, bool canGoForward) => Post(() =>
    {
        if (Live)
        {
            Core.OnHistoryChanged(canGoBack, canGoForward);
        }
    });

    public void OnDomContentLoaded(ulong navigationId) => Post(() =>
    {
        if (Live)
        {
            Core.OnDomContentLoaded(navigationId);
        }
    });

    public void OnNavigationCompleted(ulong navigationId, bool success, int httpStatusCode, PlatformWebError error)
    {
        WebViewTrace.Write($"NavigationCompleted {navigationId} success={success} status={httpStatusCode} error={error}");
        Post(() =>
        {
            if (Live)
            {
                Core.OnNavigationCompleted(navigationId, success, httpStatusCode, error);
            }
        });
    }

    public void OnTitleChanged(string title) => Post(() =>
    {
        if (Live)
        {
            Core.OnTitleChanged(title);
        }
    });

    public void OnWebMessage(string json, string sourceUri) => Post(() =>
    {
        if (Live)
        {
            Core.OnWebMessage(json, sourceUri);
        }
    });

    public void OnResourceRequested(PlatformWebRequest request, Action<PlatformWebResponse?> respond)
    {
        WebViewTrace.Write($"ResourceRequested {request.Method} {request.Uri} document={request.IsMainFrameDocument}");
        Post(() =>
        {
            if (Live)
            {
                Core.OnResourceRequested(request, respond);
            }
            else
            {
                respond(null);
            }
        });
    }

    public void OnNewWindowRequested(string uri, bool isUserInitiated, Action<bool> handled) => Post(() =>
    {
        if (Live)
        {
            Core.OnNewWindowRequested(uri, isUserInitiated, handled);
        }
    });

    public void OnPermissionRequested(PlatformWebPermission permission, string uri, bool isUserInitiated, Action<bool?> decide) => Post(() =>
    {
        if (Live)
        {
            int thread = System.Environment.CurrentManagedThreadId;
            Core.OnPermissionRequested(permission, uri, isUserInitiated, allow =>
            {
                if (System.Environment.CurrentManagedThreadId == thread)
                {
                    decide(allow);
                }
                else
                {
                    // The deferral was completed on another thread; the system's own views are answered on theirs.
                    Post(() => decide(allow));
                }
            });
        }
        else
        {
            decide(false);
        }
    });

    public void OnAuthenticationRequested(string uri, string realm, Action<(string UserName, string Password)?> respond) => Post(() =>
    {
        if (Live)
        {
            Core.OnAuthenticationRequested(uri, realm, respond);
        }
        else
        {
            respond(null);
        }
    });

    public void OnCloseRequested() => Post(() =>
    {
        if (Live)
        {
            Core.OnCloseRequested();
        }
    });

    public void OnProcessFailed(PlatformWebProcessFailure failure) => Post(() =>
    {
        if (Live)
        {
            Core.OnProcessFailed(failure);
        }
    });

    public void OnFrameReady()
    {
        // Frames are coalesced: one notification is queued until the controller's thread reads the frame.
        if (Interlocked.Exchange(ref _frameQueued, 1) == 0)
        {
            Post(() =>
            {
                Volatile.Write(ref _frameQueued, 0);
                if (Live)
                {
                    Controller.RaiseFrameReady();
                }
            });
        }
    }

    public void OnCursorChanged(PlatformWebCursor cursor) => Post(() =>
    {
        if (Live)
        {
            Controller.RaiseCursorChanged(cursor);
        }
    });

    public void OnStatusTextChanged(string text) => Post(() =>
    {
        if (Live)
        {
            Core.OnStatusTextChanged(text);
        }
    });

    public void OnShowOptionMenu(IReadOnlyList<PlatformWebMenuItem> items, PlatformWebRect bounds, Action<int> choose) => Post(() =>
    {
        if (Live)
        {
            Controller.RaiseOptionMenu(items, bounds, choose);
        }
        else
        {
            choose(-1);
        }
    });
}
