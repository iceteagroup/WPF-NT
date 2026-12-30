// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Web;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// WKWebView as WPF NT's web engine on macOS (docs/WEBVIEW.md): each view is a <c>WKWebView</c> placed above the
/// window's content view over the WebView2 element (<see cref="PlatformWebPresentation.NativeView"/>), so AppKit
/// handles its input and drawing. Custom schemes are <c>WKURLSchemeHandler</c>s; messages go through a
/// <c>WKScriptMessageHandler</c> under WebView2's <c>window.chrome.webview</c>. Runs on the main thread (the
/// dispatcher's). Not verified on a Mac yet (compiled on Linux).
/// </summary>
public sealed class MacWebEngine : IPlatformWebEngine
{
    /// <inheritdoc/>
    public string Name => "WKWebView";

    /// <inheritdoc/>
    public string? Version => OperatingSystem.IsMacOS() ? "macOS " + Environment.OSVersion.Version : null;

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        if (!OperatingSystem.IsMacOS())
        {
            reason = "WPF NT: WKWebView is available on macOS only.";
            return false;
        }

        reason = ObjC.EnsureLoaded();
        if (reason is null && !NativeLibrary.TryLoad("/System/Library/Frameworks/WebKit.framework/WebKit", out _))
        {
            reason = "WPF NT: WebKit.framework could not be loaded.";
        }

        return reason is null;
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options)
    {
        if (!IsAvailable(out string? reason))
        {
            throw new PlatformNotSupportedException(reason);
        }

        return new MacWebContext(options);
    }
}

/// <summary>A browsing context: a <c>WKWebsiteDataStore</c> (default or non-persistent) and the custom schemes.</summary>
internal sealed class MacWebContext : IPlatformWebContext
{
    internal MacWebContext(PlatformWebContextOptions options)
    {
        Options = options;

        // Separate data folders need macOS 14's identified stores; WPF NT uses the default store (or a
        // non-persistent one for InPrivate profiles).
        DataStore = ObjC.Retain(options.Ephemeral
            ? ObjC.Send(ObjC.Class("WKWebsiteDataStore"), "nonPersistentDataStore")
            : ObjC.Send(ObjC.Class("WKWebsiteDataStore"), "defaultDataStore"));
    }

    internal PlatformWebContextOptions Options { get; }

    internal nint DataStore { get; }

    public IPlatformWebView CreateView(IPlatformWebViewClient client) => new MacWebView(this, client);

    private nint CookieStore => ObjC.Send(DataStore, "httpCookieStore");

    public unsafe Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri)
    {
        var result = new TaskCompletionSource<IReadOnlyList<PlatformWebCookie>>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? host = Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) ? parsed.Host : null;
        nint block = ObjCBlock.Create((delegate* unmanaged<nint, nint, void>)&OnCookies, (result, host));
        ObjC.Send(CookieStore, "getAllCookies:", block);
        return result.Task;
    }

    [UnmanagedCallersOnly]
    private static void OnCookies(nint block, nint array)
    {
        var (result, host) = ((TaskCompletionSource<IReadOnlyList<PlatformWebCookie>>, string?))ObjCBlock.TakeState(block)!;
        var cookies = new List<PlatformWebCookie>();
        nint count = ObjC.Send(array, "count");
        for (nint i = 0; i < count; i++)
        {
            nint cookie = ObjC.Send(array, "objectAtIndex:", i);
            string domain = ObjC.ToManagedString(ObjC.Send(cookie, "domain")) ?? "";
            if (host is not null && !host.EndsWith(domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            nint expires = ObjC.Send(cookie, "expiresDate");
            string? sameSite = ObjC.ToManagedString(ObjC.Send(cookie, "sameSitePolicy"));
            cookies.Add(new PlatformWebCookie
            {
                Name = ObjC.ToManagedString(ObjC.Send(cookie, "name")) ?? "",
                Value = ObjC.ToManagedString(ObjC.Send(cookie, "value")) ?? "",
                Domain = domain,
                Path = ObjC.ToManagedString(ObjC.Send(cookie, "path")) ?? "/",
                Expires = expires == 0 ? null : DateTime.UnixEpoch.AddSeconds(ObjC.SendDouble(expires, "timeIntervalSince1970")),
                HttpOnly = ObjC.SendBool(cookie, "isHTTPOnly"),
                Secure = ObjC.SendBool(cookie, "isSecure"),
                SameSite = sameSite == "strict" ? 2 : sameSite == "lax" ? 1 : 0,
            });
        }

        result.SetResult(cookies);
    }

    public unsafe Task SetCookieAsync(PlatformWebCookie cookie)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint properties = ObjC.Send(ObjC.Class("NSMutableDictionary"), "dictionary");
        void Set(string key, nint value) => ObjC.Send(properties, "setObject:forKey:", value, ObjC.NSString(key));
        Set("Name", ObjC.NSString(cookie.Name));
        Set("Value", ObjC.NSString(cookie.Value));
        Set("Domain", ObjC.NSString(cookie.Domain));
        Set("Path", ObjC.NSString(string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path));
        if (cookie.Secure)
        {
            Set("Secure", ObjC.NSString("TRUE"));
        }

        if (cookie.Expires is DateTime expires)
        {
            Set("Expires", ObjC.SendDouble(ObjC.Class("NSDate"), "dateWithTimeIntervalSince1970:", (expires.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds));
        }

        nint nsCookie = ObjC.Send(ObjC.Class("NSHTTPCookie"), "cookieWithProperties:", properties);
        nint block = ObjCBlock.Create((delegate* unmanaged<nint, void>)&OnDone, result);
        ObjC.Send(CookieStore, "setCookie:completionHandler:", nsCookie, block);
        return result.Task;
    }

    public async Task DeleteCookieAsync(PlatformWebCookie cookie)
    {
        foreach (nint nsCookie in await MatchingCookiesAsync(cookie).ConfigureAwait(true))
        {
            await DeleteOne(nsCookie).ConfigureAwait(true);
        }
    }

    private unsafe Task DeleteOne(nint nsCookie)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjC.Send(CookieStore, "deleteCookie:completionHandler:", nsCookie, ObjCBlock.Create((delegate* unmanaged<nint, void>)&OnDone, result));
        ObjC.Release(nsCookie);
        return result.Task;
    }

    public Task DeleteAllCookiesAsync() => DeleteCookieAsync(new PlatformWebCookie { Name = "*" });

    private unsafe Task<List<nint>> MatchingCookiesAsync(PlatformWebCookie match)
    {
        var result = new TaskCompletionSource<List<nint>>(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjC.Send(CookieStore, "getAllCookies:", ObjCBlock.Create((delegate* unmanaged<nint, nint, void>)&OnMatchingCookies, (result, match)));
        return result.Task;
    }

    [UnmanagedCallersOnly]
    private static void OnMatchingCookies(nint block, nint array)
    {
        var (result, match) = ((TaskCompletionSource<List<nint>>, PlatformWebCookie))ObjCBlock.TakeState(block)!;
        var cookies = new List<nint>();
        nint count = ObjC.Send(array, "count");
        for (nint i = 0; i < count; i++)
        {
            nint cookie = ObjC.Send(array, "objectAtIndex:", i);
            if (match.Name == "*"
                || (ObjC.ToManagedString(ObjC.Send(cookie, "name")) == match.Name
                    && string.Equals(ObjC.ToManagedString(ObjC.Send(cookie, "domain")), match.Domain, StringComparison.OrdinalIgnoreCase)
                    && ObjC.ToManagedString(ObjC.Send(cookie, "path")) == match.Path))
            {
                cookies.Add(ObjC.Retain(cookie));
            }
        }

        result.SetResult(cookies);
    }

    [UnmanagedCallersOnly]
    private static void OnDone(nint block)
    {
        var result = (TaskCompletionSource<bool>)ObjCBlock.TakeState(block)!;
        result.SetResult(true);
    }

    public void Dispose()
    {
    }
}

/// <summary>A <c>WKWebView</c> over a WebView2 element.</summary>
internal sealed unsafe class MacWebView : IPlatformWebView
{
    private const string MessageHandler = "wpfntWebView";
    private static readonly ConcurrentDictionary<nint, MacWebView> s_views = new();
    private static nint s_delegateClass;

    private readonly MacWebContext _context;
    private readonly IPlatformWebViewClient _client;
    private readonly Dictionary<string, string> _userScripts = new();
    private readonly Dictionary<nint, ulong> _navigations = new();
    private readonly HashSet<nint> _stoppedTasks = new();
    private nint _webView;
    private nint _delegate;
    private nint _contentManager;
    private MacWindow? _host;
    private double _x, _y, _width, _height;
    private bool _visible = true;
    private ulong _nextNavigation;
    private ulong _pendingNavigation;
    private int _statusCode;
    private PlatformWebSettings _settings = new();
    private bool _disposed;

    // The decision handlers of permission requests that wait for their answer (main thread).
    private readonly HashSet<nint> _permissions = new();

    internal MacWebView(MacWebContext context, IPlatformWebViewClient client)
    {
        _context = context;
        _client = client;
        EnsureDelegateClass();
        _delegate = ObjC.New("WpfNtWebViewDelegate");
        s_views[_delegate] = this;

        nint configuration = ObjC.New("WKWebViewConfiguration");
        ObjC.Send(configuration, "setWebsiteDataStore:", context.DataStore);
        _contentManager = ObjC.Send(configuration, "userContentController");
        ObjC.Send(_contentManager, "addScriptMessageHandler:name:", _delegate, ObjC.NSString(MessageHandler));
        foreach (PlatformWebScheme scheme in context.Options.Schemes)
        {
            ObjC.Send(configuration, "setURLSchemeHandler:forURLScheme:", _delegate, ObjC.NSString(scheme.Name.ToLowerInvariant()));
        }

        _webView = ObjC.Send(ObjC.Send(ObjC.Class("WKWebView"), "alloc"), "initWithFrame:configuration:", new NSRect(0, 0, 1, 1), configuration);
        ObjC.Release(configuration);
        ObjC.Send(_webView, "setNavigationDelegate:", _delegate);
        ObjC.Send(_webView, "setUIDelegate:", _delegate);
        ObjC.Send(_webView, "addObserver:forKeyPath:options:context:", _delegate, ObjC.NSString("title"), 1, 0);
        ObjC.Send(_webView, "addObserver:forKeyPath:options:context:", _delegate, ObjC.NSString("URL"), 1, 0);
        ApplyInspectable();
        ReloadScripts();
    }

    public PlatformWebPresentation Presentation => PlatformWebPresentation.NativeView;

    public string UserAgent => ObjC.ToManagedString(ObjC.Send(_webView, "customUserAgent")) is { Length: > 0 } agent ? agent : "Mozilla/5.0 (Macintosh) AppleWebKit (WPF NT WKWebView)";

    private static void EnsureDelegateClass()
    {
        if (s_delegateClass != 0)
        {
            return;
        }

        s_delegateClass = ObjC.DefineClass("WpfNtWebViewDelegate", "NSObject", cls =>
        {
            ObjC.AddMethod(cls, "webView:decidePolicyForNavigationAction:decisionHandler:", (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecideNavigation, "v@:@@@?");
            ObjC.AddMethod(cls, "webView:decidePolicyForNavigationResponse:decisionHandler:", (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecideResponse, "v@:@@@?");
            ObjC.AddMethod(cls, "webView:didStartProvisionalNavigation:", (delegate* unmanaged<nint, nint, nint, nint, void>)&DidStart, "v@:@@");
            ObjC.AddMethod(cls, "webView:didCommitNavigation:", (delegate* unmanaged<nint, nint, nint, nint, void>)&DidCommit, "v@:@@");
            ObjC.AddMethod(cls, "webView:didFinishNavigation:", (delegate* unmanaged<nint, nint, nint, nint, void>)&DidFinish, "v@:@@");
            ObjC.AddMethod(cls, "webView:didFailProvisionalNavigation:withError:", (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@");
            ObjC.AddMethod(cls, "webView:didFailNavigation:withError:", (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFail, "v@:@@@");
            ObjC.AddMethod(cls, "webViewWebContentProcessDidTerminate:", (delegate* unmanaged<nint, nint, nint, void>)&ProcessTerminated, "v@:@");
            ObjC.AddMethod(cls, "webView:didReceiveAuthenticationChallenge:completionHandler:", (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&AuthenticationChallenge, "v@:@@@?");
            ObjC.AddMethod(cls, "webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:", (delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&CreateWebView, "@@:@@@@");
            // macOS 12; earlier versions never ask it.
            ObjC.AddMethod(cls, "webView:requestMediaCapturePermissionForOrigin:initiatedByFrame:type:decisionHandler:", (delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void>)&RequestMediaCapturePermission, "v@:@@@q@?");
            ObjC.AddMethod(cls, "webViewDidClose:", (delegate* unmanaged<nint, nint, nint, void>)&DidClose, "v@:@");
            ObjC.AddMethod(cls, "userContentController:didReceiveScriptMessage:", (delegate* unmanaged<nint, nint, nint, nint, void>)&ScriptMessage, "v@:@@");
            ObjC.AddMethod(cls, "webView:startURLSchemeTask:", (delegate* unmanaged<nint, nint, nint, nint, void>)&StartSchemeTask, "v@:@@");
            ObjC.AddMethod(cls, "webView:stopURLSchemeTask:", (delegate* unmanaged<nint, nint, nint, nint, void>)&StopSchemeTask, "v@:@@");
            ObjC.AddMethod(cls, "observeValueForKeyPath:ofObject:change:context:", (delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&ObserveValue, "v@:@@@^v");
        }, "WKNavigationDelegate", "WKUIDelegate", "WKScriptMessageHandler", "WKURLSchemeHandler");
    }

    private static MacWebView? From(nint self) => s_views.TryGetValue(self, out MacWebView? view) && !view._disposed ? view : null;

    private static string UrlString(nint url) => url == 0 ? "" : ObjC.ToManagedString(ObjC.Send(url, "absoluteString")) ?? "";

    // Navigation delegate.

    [UnmanagedCallersOnly]
    private static void DecideNavigation(nint self, nint sel, nint webView, nint action, nint handler)
    {
        MacWebView? view = From(self);
        nint block = ObjCBlock.Copy(handler);
        void Decide(bool allow)
        {
            ((delegate* unmanaged<nint, nint, void>)ObjCBlock.InvokeOf(block))(block, allow ? 1 : 0);
            ObjCBlock.Release(block);
        }

        if (view is null)
        {
            Decide(true);
            return;
        }

        nint request = ObjC.Send(action, "request");
        nint frame = ObjC.Send(action, "targetFrame");
        bool mainFrame = frame == 0 || ObjC.SendBool(frame, "isMainFrame");
        ulong id = ++view._nextNavigation;
        if (mainFrame)
        {
            view._pendingNavigation = id;
        }

        var navigation = new PlatformWebNavigation
        {
            Id = id,
            Uri = UrlString(ObjC.Send(request, "URL")),
            IsUserInitiated = ObjC.Send(action, "navigationType") == 0,
            IsMainFrame = mainFrame,
            Method = ObjC.ToManagedString(ObjC.Send(request, "HTTPMethod")) ?? "GET",
        };
        view._client.OnNavigationStarting(navigation, allow =>
        {
            Decide(allow);
            if (!allow && mainFrame)
            {
                view._client.OnNavigationCompleted(id, false, 0, PlatformWebError.OperationCanceled);
            }
        });
    }

    [UnmanagedCallersOnly]
    private static void DecideResponse(nint self, nint sel, nint webView, nint navigationResponse, nint handler)
    {
        MacWebView? view = From(self);
        nint response = ObjC.Send(navigationResponse, "response");
        if (view is not null && ObjC.SendBool(navigationResponse, "isForMainFrame") && ObjC.SendBool(response, "isKindOfClass:", ObjC.Class("NSHTTPURLResponse")))
        {
            view._statusCode = (int)ObjC.Send(response, "statusCode");
        }

        ((delegate* unmanaged<nint, nint, void>)ObjCBlock.InvokeOf(handler))(handler, 1);
    }

    [UnmanagedCallersOnly]
    private static void DidStart(nint self, nint sel, nint webView, nint navigation)
    {
        if (From(self) is { } view)
        {
            view._navigations[navigation] = view._pendingNavigation != 0 ? view._pendingNavigation : ++view._nextNavigation;
            view._pendingNavigation = 0;
            view._statusCode = 0;
        }
    }

    private ulong IdOf(nint navigation) => _navigations.TryGetValue(navigation, out ulong id) ? id : _nextNavigation;

    [UnmanagedCallersOnly]
    private static void DidCommit(nint self, nint sel, nint webView, nint navigation)
    {
        if (From(self) is { } view)
        {
            view._client.OnSourceChanged(UrlString(ObjC.Send(view._webView, "URL")), true);
            view._client.OnContentLoading(view.IdOf(navigation));
            view._client.OnHistoryChanged(ObjC.SendBool(view._webView, "canGoBack"), ObjC.SendBool(view._webView, "canGoForward"));
        }
    }

    [UnmanagedCallersOnly]
    private static void DidFinish(nint self, nint sel, nint webView, nint navigation)
    {
        if (From(self) is { } view)
        {
            ulong id = view.IdOf(navigation);
            view._navigations.Remove(navigation);
            bool success = view._statusCode == 0 || view._statusCode < 400;
            view._client.OnNavigationCompleted(id, success, view._statusCode, PlatformWebError.Unknown);
        }
    }

    [UnmanagedCallersOnly]
    private static void DidFail(nint self, nint sel, nint webView, nint navigation, nint error)
    {
        if (From(self) is { } view)
        {
            ulong id = view.IdOf(navigation);
            view._navigations.Remove(navigation);
            long code = ObjC.Send(error, "code");

            // NSURLErrorDomain codes.
            PlatformWebError status = code switch
            {
                -999 => PlatformWebError.OperationCanceled,
                -1001 => PlatformWebError.Timeout,
                -1003 => PlatformWebError.HostNameNotResolved,
                -1004 => PlatformWebError.CannotConnect,
                -1005 => PlatformWebError.ConnectionReset,
                -1009 => PlatformWebError.Disconnected,
                -1202 or -1203 or -1204 or -1205 or -1206 => PlatformWebError.CertificateIsInvalid,
                -1201 => PlatformWebError.CertificateExpired,
                _ => PlatformWebError.UnexpectedError,
            };
            view._client.OnNavigationCompleted(id, false, view._statusCode, status);
        }
    }

    [UnmanagedCallersOnly]
    private static void ProcessTerminated(nint self, nint sel, nint webView) => From(self)?._client.OnProcessFailed(PlatformWebProcessFailure.Crashed);

    [UnmanagedCallersOnly]
    private static void AuthenticationChallenge(nint self, nint sel, nint webView, nint challenge, nint handler)
    {
        MacWebView? view = From(self);
        nint block = ObjCBlock.Copy(handler);
        void Respond(nint disposition, nint credential)
        {
            ((delegate* unmanaged<nint, nint, nint, void>)ObjCBlock.InvokeOf(block))(block, disposition, credential);
            ObjCBlock.Release(block);
        }

        nint space = ObjC.Send(challenge, "protectionSpace");
        string method = ObjC.ToManagedString(ObjC.Send(space, "authenticationMethod")) ?? "";
        if (view is null || (method != "NSURLAuthenticationMethodHTTPBasic" && method != "NSURLAuthenticationMethodHTTPDigest" && method != "NSURLAuthenticationMethodDefault"))
        {
            // NSURLSessionAuthChallengePerformDefaultHandling
            Respond(1, 0);
            return;
        }

        string host = ObjC.ToManagedString(ObjC.Send(space, "host")) ?? "";
        string protocol = ObjC.ToManagedString(ObjC.Send(space, "protocol")) ?? "https";
        string realm = ObjC.ToManagedString(ObjC.Send(space, "realm")) ?? "";
        view._client.OnAuthenticationRequested(protocol + "://" + host + "/", realm, credentials =>
        {
            if (credentials is { } c)
            {
                nint credential = ObjC.Send(ObjC.Class("NSURLCredential"), "credentialWithUser:password:persistence:", ObjC.NSString(c.UserName), ObjC.NSString(c.Password), 1);
                Respond(0, credential);
            }
            else
            {
                // NSURLSessionAuthChallengeCancelAuthenticationChallenge
                Respond(2, 0);
            }
        });
    }

    /// <summary>
    /// A page asks for the microphone, the camera or both (<c>WKMediaCaptureType</c>). The answer is a
    /// <c>WKPermissionDecision</c>; the default, prompt, is WebKit's own without this method.
    /// </summary>
    [UnmanagedCallersOnly]
    private static void RequestMediaCapturePermission(nint self, nint sel, nint webView, nint origin, nint frame, nint type, nint handler)
    {
        nint block = ObjCBlock.Copy(handler);
        if (From(self) is not { } view)
        {
            AnswerPermission(block, false);
            return;
        }

        string host = ObjC.ToManagedString(ObjC.Send(origin, "host")) ?? "";
        string protocol = ObjC.ToManagedString(ObjC.Send(origin, "protocol")) ?? "https";
        nint port = ObjC.Send(origin, "port");
        PlatformWebPermission[] kinds = type switch
        {
            0 => new[] { PlatformWebPermission.Camera },
            1 => new[] { PlatformWebPermission.Microphone },
            _ => PlatformWebPermissions.MicrophoneAndCamera,
        };
        view._permissions.Add(block);
        bool answered = false;
        PlatformWebPermissions.Ask(view._client, kinds, protocol + "://" + host + (port > 0 ? ":" + port : "") + "/", false, allow =>
        {
            // WebKit wants exactly one answer; Dispose denies what is still open.
            if (!answered && !view._disposed)
            {
                answered = true;
                view._permissions.Remove(block);
                AnswerPermission(block, allow);
            }
        });
    }

    private static void AnswerPermission(nint block, bool? allow)
    {
        // WKPermissionDecisionPrompt, Grant, Deny
        nint decision = allow switch { null => 0, true => 1, false => 2 };
        ((delegate* unmanaged<nint, nint, void>)ObjCBlock.InvokeOf(block))(block, decision);
        ObjCBlock.Release(block);
    }

    [UnmanagedCallersOnly]
    private static nint CreateWebView(nint self, nint sel, nint webView, nint configuration, nint action, nint features)
    {
        if (From(self) is { } view)
        {
            view._client.OnNewWindowRequested(UrlString(ObjC.Send(ObjC.Send(action, "request"), "URL")), ObjC.Send(action, "navigationType") == 0, _ => { });
        }

        return 0;
    }

    [UnmanagedCallersOnly]
    private static void DidClose(nint self, nint sel, nint webView) => From(self)?._client.OnCloseRequested();

    [UnmanagedCallersOnly]
    private static void ObserveValue(nint self, nint sel, nint keyPath, nint obj, nint change, nint context)
    {
        if (From(self) is not { } view)
        {
            return;
        }

        string? path = ObjC.ToManagedString(keyPath);
        if (path == "title")
        {
            view._client.OnTitleChanged(ObjC.ToManagedString(ObjC.Send(view._webView, "title")) ?? "");
        }
        else if (path == "URL" && !ObjC.SendBool(view._webView, "isLoading"))
        {
            // In-page navigations (fragments, the History API); loads report the URI when they commit.
            view._client.OnSourceChanged(UrlString(ObjC.Send(view._webView, "URL")), false);
        }
    }

    // Messages.

    [UnmanagedCallersOnly]
    private static void ScriptMessage(nint self, nint sel, nint controller, nint message)
    {
        if (From(self) is { } view && ObjC.ToManagedString(ObjC.Send(message, "body")) is { } text)
        {
            // The sender as WebKit knows it (the page's own claim can be anything): the shown page for the main frame, none
            // for a frame inside it.
            bool mainFrame = ObjC.SendBool(ObjC.Send(message, "frameInfo"), "isMainFrame");
            string source = mainFrame ? UrlString(ObjC.Send(view._webView, "URL")) : "";
            NativeWebScripts.HandleBridgeMessage(text, view._client, view._nextNavigation, view._settings.WebMessageEnabled, source);
        }
    }

    // Custom schemes.

    [UnmanagedCallersOnly]
    private static void StartSchemeTask(nint self, nint sel, nint webView, nint task)
    {
        MacWebView? view = From(self);
        if (view is null)
        {
            return;
        }

        nint request = ObjC.Send(task, "request");
        string uri = UrlString(ObjC.Send(request, "URL"));
        var headers = new List<KeyValuePair<string, string>>();
        nint fields = ObjC.Send(request, "allHTTPHeaderFields");
        if (fields != 0)
        {
            nint keys = ObjC.Send(fields, "allKeys");
            nint count = ObjC.Send(keys, "count");
            for (nint i = 0; i < count; i++)
            {
                nint key = ObjC.Send(keys, "objectAtIndex:", i);
                headers.Add(new(ObjC.ToManagedString(key) ?? "", ObjC.ToManagedString(ObjC.Send(fields, "objectForKey:", key)) ?? ""));
            }
        }

        byte[]? body = null;
        nint data = ObjC.Send(request, "HTTPBody");
        if (data != 0)
        {
            body = new byte[ObjC.Send(data, "length")];
            Marshal.Copy(ObjC.Send(data, "bytes"), body, 0, body.Length);
        }

        ObjC.Retain(task);
        view._stoppedTasks.Remove(task);
        var platformRequest = new PlatformWebRequest
        {
            Uri = uri,
            Method = ObjC.ToManagedString(ObjC.Send(request, "HTTPMethod")) ?? "GET",
            Headers = headers,
            Body = body,
            IsMainFrameDocument = ObjC.Send(request, "mainDocumentURL") is nint main && main != 0 && UrlString(main) == uri,
        };
        view._client.OnResourceRequested(platformRequest, response =>
        {
            if (view._stoppedTasks.Remove(task))
            {
                ObjC.Release(task);
                return;
            }

            nint url = ObjC.Send(request, "URL");
            if (response is null)
            {
                nint error = ObjC.Send(ObjC.Class("NSError"), "errorWithDomain:code:userInfo:", ObjC.NSString("NSURLErrorDomain"), -1100, 0);
                ObjC.Send(task, "didFailWithError:", error);
            }
            else
            {
                nint fieldsOut = ObjC.Send(ObjC.Class("NSMutableDictionary"), "dictionary");
                bool hasType = false;
                foreach (KeyValuePair<string, string> header in response.Headers)
                {
                    hasType |= string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase);
                    ObjC.Send(fieldsOut, "setObject:forKey:", ObjC.NSString(header.Value), ObjC.NSString(header.Key));
                }

                if (!hasType)
                {
                    ObjC.Send(fieldsOut, "setObject:forKey:", ObjC.NSString(NativeWebScripts.ContentTypeOf(uri)), ObjC.NSString("Content-Type"));
                }

                nint httpResponse = ObjC.Send(ObjC.Send(ObjC.Class("NSHTTPURLResponse"), "alloc"), "initWithURL:statusCode:HTTPVersion:headerFields:", url, response.StatusCode, ObjC.NSString("HTTP/1.1"), fieldsOut);
                ObjC.Send(task, "didReceiveResponse:", httpResponse);
                ObjC.Release(httpResponse);
                fixed (byte* bytes = response.Body)
                {
                    ObjC.Send(task, "didReceiveData:", ObjC.Send(ObjC.Class("NSData"), "dataWithBytes:length:", (nint)bytes, response.Body.Length));
                }

                ObjC.Send(task, "didFinish");
            }

            ObjC.Release(task);
        });
    }

    [UnmanagedCallersOnly]
    private static void StopSchemeTask(nint self, nint sel, nint webView, nint task) => From(self)?._stoppedTasks.Add(task);

    // IPlatformWebView.

    public void Navigate(string uri)
        => ObjC.Send(_webView, "loadRequest:", ObjC.Send(ObjC.Class("NSURLRequest"), "requestWithURL:", ObjC.Send(ObjC.Class("NSURL"), "URLWithString:", ObjC.NSString(uri))));

    public void LoadHtml(string html) => ObjC.Send(_webView, "loadHTMLString:baseURL:", ObjC.NSString(html), 0);

    public void Reload() => ObjC.Send(_webView, "reload");

    public void Stop() => ObjC.Send(_webView, "stopLoading");

    public void GoBack() => ObjC.Send(_webView, "goBack");

    public void GoForward() => ObjC.Send(_webView, "goForward");

    public Task<string> ExecuteScriptAsync(string script)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint block = ObjCBlock.Create((delegate* unmanaged<nint, nint, nint, void>)&OnEvaluated, result);
        ObjC.Send(_webView, "evaluateJavaScript:completionHandler:", ObjC.NSString(NativeWebScripts.JsonResult(script)), block);
        return result.Task;
    }

    [UnmanagedCallersOnly]
    private static void OnEvaluated(nint block, nint value, nint error)
    {
        var result = (TaskCompletionSource<string>)ObjCBlock.TakeState(block)!;
        result.SetResult(value != 0 && ObjC.SendBool(value, "isKindOfClass:", ObjC.Class("NSString")) ? ObjC.ToManagedString(value) ?? "null" : "null");
    }

    public void AddUserScript(string id, string source)
    {
        _userScripts[id] = source;
        ReloadScripts();
    }

    public void RemoveUserScript(string id)
    {
        if (_userScripts.Remove(id))
        {
            ReloadScripts();
        }
    }

    private void ReloadScripts()
    {
        ObjC.Send(_contentManager, "removeAllUserScripts");
        AddScript(PlatformWeb.BridgeScript("function(m){window.webkit.messageHandlers." + MessageHandler + ".postMessage(m);}"));
        foreach (string source in _userScripts.Values)
        {
            AddScript(source);
        }
    }

    private void AddScript(string source)
    {
        // WKUserScriptInjectionTimeAtDocumentStart, every frame.
        nint script = ObjC.SendFlag(ObjC.Send(ObjC.Class("WKUserScript"), "alloc"), "initWithSource:injectionTime:forMainFrameOnly:", ObjC.NSString(source), 0, false);
        ObjC.Send(_contentManager, "addUserScript:", script);
        ObjC.Release(script);
    }

    public void PostWebMessage(string json)
    {
        if (_settings.WebMessageEnabled)
        {
            ObjC.Send(_webView, "evaluateJavaScript:completionHandler:", ObjC.NSString(PlatformWeb.DispatchScript(json)), 0);
        }
    }

    public void ApplySettings(PlatformWebSettings settings)
    {
        _settings = settings;
        nint preferences = ObjC.Send(ObjC.Send(_webView, "configuration"), "defaultWebpagePreferences");
        if (ObjC.SendBool(preferences, "respondsToSelector:", ObjC.Sel("setAllowsContentJavaScript:")))
        {
            ObjC.SendFlag(preferences, "setAllowsContentJavaScript:", settings.ScriptEnabled);
        }

        if (settings.UserAgent is { } agent)
        {
            ObjC.Send(_webView, "setCustomUserAgent:", ObjC.NSString(agent));
        }

        ApplyInspectable();
    }

    // WebView2's AreDevToolsEnabled is WKWebView's isInspectable (macOS 13.3 and later; before, WKWebViews of
    // applications are not inspectable at all).
    private void ApplyInspectable()
    {
        if (ObjC.SendBool(_webView, "respondsToSelector:", ObjC.Sel("setInspectable:")))
        {
            ObjC.SendFlag(_webView, "setInspectable:", _settings.DevToolsEnabled);
        }
    }

    public void SetZoom(double zoom)
    {
        if (ObjC.SendBool(_webView, "respondsToSelector:", ObjC.Sel("setPageZoom:")))
        {
            ObjC.SendDouble(_webView, "setPageZoom:", zoom);
        }
    }

    public void SetBackgroundColor(uint argb)
    {
        // Transparent pages: WKWebView's drawsBackground (key-value coding, as AppKit applications do).
        ObjC.Send(_webView, "setValue:forKey:", ObjC.Send(ObjC.Class("NSNumber"), "numberWithBool:", (argb >> 24) == 0 ? 0 : 1), ObjC.NSString("drawsBackground"));
    }

    public void SetBounds(double x, double y, double width, double height, double scale)
    {
        _x = x;
        _y = y;
        _width = width;
        _height = height;
        Place();
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        ObjC.SendFlag(_webView, "setHidden:", !visible);
    }

    public void SetHost(IPlatformWindow? window)
    {
        _host = window as MacWindow;
        ObjC.Send(_webView, "removeFromSuperview");
        if (_host?.ContentView is nint content && content != 0)
        {
            // Above the window's content view (a layer-hosting view takes no subviews), in its superview.
            nint frameView = ObjC.Send(content, "superview");
            ObjC.Send(frameView, "addSubview:positioned:relativeTo:", _webView, 1, content);
            Place();
        }
    }

    private void Place()
    {
        if (_host?.ContentView is not nint content || content == 0)
        {
            return;
        }

        // Content view coordinates (Cocoa: origin at the bottom left), then the superview's.
        NSRect bounds = ObjC.SendRect(content, "bounds");
        var rect = new NSRect(_x, bounds.Size.Height - _y - _height, _width, _height);
        NSRect inSuperview = ObjC.SendRect(content, "convertRect:toView:", rect, ObjC.Send(content, "superview"));
        ObjC.Send(_webView, "setFrame:", inSuperview);
        ObjC.SendFlag(_webView, "setHidden:", !_visible);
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

    public void SetFocus(bool focused)
    {
        nint window = ObjC.Send(_webView, "window");
        if (window != 0 && focused)
        {
            ObjC.Send(window, "makeFirstResponder:", _webView);
        }
    }

    public void OpenDevTools()
        => throw new NotSupportedException("WKWebView has no public API to open the Web Inspector from code; with AreDevToolsEnabled (WKWebView's isInspectable, macOS 13.3 or later) the page is inspected from Safari's Develop menu");

    public Task<bool> CapturePngAsync(Stream png) => Task.FromResult(false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (nint block in _permissions)
        {
            AnswerPermission(block, false);
        }

        _permissions.Clear();
        ObjC.Send(_webView, "removeObserver:forKeyPath:", _delegate, ObjC.NSString("title"));
        ObjC.Send(_webView, "removeObserver:forKeyPath:", _delegate, ObjC.NSString("URL"));
        ObjC.Send(_contentManager, "removeScriptMessageHandlerForName:", ObjC.NSString(MessageHandler));
        ObjC.Send(_webView, "setNavigationDelegate:", 0);
        ObjC.Send(_webView, "setUIDelegate:", 0);
        ObjC.Send(_webView, "removeFromSuperview");
        ObjC.Release(_webView);
        s_views.TryRemove(_delegate, out _);
        ObjC.Release(_delegate);
        _webView = _delegate = 0;
    }
}
