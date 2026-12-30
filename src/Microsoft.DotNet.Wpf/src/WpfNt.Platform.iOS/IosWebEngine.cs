// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CoreGraphics;
using Foundation;
using UIKit;
using WebKit;
using WpfNt.Platform.Web;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// WKWebView as WPF NT's web engine on iOS (docs/WEBVIEW.md): each view is a <c>WKWebView</c> added to the host view
/// over the WebView2 element (<see cref="PlatformWebPresentation.NativeView"/>). UIKit calls run on the main thread;
/// notifications go to the client from there. Custom schemes are <c>WKURLSchemeHandler</c>s; messages go through a
/// <c>WKScriptMessageHandler</c> under WebView2's <c>window.chrome.webview</c>. Not run on a device yet (compiled
/// against the iOS reference assembly).
/// </summary>
public sealed class IosWebEngine : IPlatformWebEngine
{
    private readonly IosPlatform _platform;

    internal IosWebEngine(IosPlatform platform) => _platform = platform;

    /// <inheritdoc/>
    public string Name => "WKWebView";

    /// <inheritdoc/>
    public string? Version => "iOS " + UIDevice.CurrentDevice.SystemVersion;

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        reason = null;
        return true;
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options) => new IosWebContext(_platform, options);
}

/// <summary>A browsing context: the default or a non-persistent data store and the custom schemes.</summary>
internal sealed class IosWebContext : IPlatformWebContext
{
    internal IosWebContext(IosPlatform platform, PlatformWebContextOptions options)
    {
        Platform = platform;
        Options = options;
    }

    internal IosPlatform Platform { get; }

    internal PlatformWebContextOptions Options { get; }

    private WKWebsiteDataStore? _store;

    internal WKWebsiteDataStore Store => _store ??= Options.Ephemeral ? WKWebsiteDataStore.NonPersistentDataStore : WKWebsiteDataStore.DefaultDataStore;

    public IPlatformWebView CreateView(IPlatformWebViewClient client) => new IosWebView(this, client);

    public Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri)
    {
        var result = new TaskCompletionSource<IReadOnlyList<PlatformWebCookie>>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? host = Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) ? parsed.Host : null;
        Platform.RunOnMainThread(() => Store.HttpCookieStore.GetAllCookies(cookies => result.TrySetResult(cookies
            .Where(c => host is null || host.EndsWith(c.Domain.TrimStart('.'), StringComparison.OrdinalIgnoreCase))
            .Select(c => new PlatformWebCookie
            {
                Name = c.Name,
                Value = c.Value,
                Domain = c.Domain,
                Path = c.Path,
                Expires = c.ExpiresDate is null ? null : DateTime.UnixEpoch.AddSeconds(c.ExpiresDate.SecondsSince1970),
                HttpOnly = c.IsHttpOnly,
                Secure = c.IsSecure,
                SameSite = c.SameSitePolicy == "strict" ? 2 : c.SameSitePolicy == "lax" ? 1 : 0,
            })
            .ToArray())));
        return result.Task;
    }

    public Task SetCookieAsync(PlatformWebCookie cookie)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Platform.RunOnMainThread(() =>
        {
            var properties = new NSMutableDictionary
            {
                [NSHttpCookie.KeyName] = new NSString(cookie.Name),
                [NSHttpCookie.KeyValue] = new NSString(cookie.Value),
                [NSHttpCookie.KeyDomain] = new NSString(cookie.Domain),
                [NSHttpCookie.KeyPath] = new NSString(string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path),
            };
            if (cookie.Secure)
            {
                properties[NSHttpCookie.KeySecure] = new NSString("TRUE");
            }

            if (cookie.Expires is DateTime expires)
            {
                properties[NSHttpCookie.KeyExpires] = NSDate.FromTimeIntervalSince1970((expires.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds);
            }

            NSHttpCookie? nsCookie = NSHttpCookie.CookieFromProperties(properties);
            if (nsCookie is null)
            {
                result.TrySetResult(false);
                return;
            }

            Store.HttpCookieStore.SetCookie(nsCookie, () => result.TrySetResult(true));
        });
        return result.Task;
    }

    public Task DeleteCookieAsync(PlatformWebCookie cookie) => Delete(c => c.Name == cookie.Name && string.Equals(c.Domain, cookie.Domain, StringComparison.OrdinalIgnoreCase) && c.Path == cookie.Path);

    public Task DeleteAllCookiesAsync() => Delete(_ => true);

    private Task Delete(Func<NSHttpCookie, bool> match)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Platform.RunOnMainThread(() => Store.HttpCookieStore.GetAllCookies(cookies =>
        {
            NSHttpCookie[] matching = cookies.Where(match).ToArray();
            int pending = matching.Length;
            if (pending == 0)
            {
                result.TrySetResult(true);
            }

            foreach (NSHttpCookie c in matching)
            {
                Store.HttpCookieStore.DeleteCookie(c, () =>
                {
                    if (--pending == 0)
                    {
                        result.TrySetResult(true);
                    }
                });
            }
        }));
        return result.Task;
    }

    public void Dispose()
    {
    }
}

/// <summary>A <c>WKWebView</c> over a WebView2 element.</summary>
internal sealed class IosWebView : IPlatformWebView
{
    private const string MessageHandler = "wpfntWebView";

    private readonly IosWebContext _context;
    private readonly IPlatformWebViewClient _client;
    private readonly Dictionary<string, string> _userScripts = new();
    private readonly Dictionary<WKNavigation, ulong> _navigations = new();
    private readonly HashSet<IWKUrlSchemeTask> _stoppedTasks = new();
    private WKWebView? _view;
    private Handler? _handler;
    private IosWindow? _host;
    private double _x, _y, _width, _height;
    private bool _visible = true;
    private ulong _nextNavigation;
    private ulong _pendingNavigation;
    private int _statusCode;
    private PlatformWebSettings _settings = new();
    private string _userAgent = "";

    internal IosWebView(IosWebContext context, IPlatformWebViewClient client)
    {
        _context = context;
        _client = client;
        Main(() =>
        {
            _handler = new Handler(this);
            var configuration = new WKWebViewConfiguration { WebsiteDataStore = context.Store };
            configuration.UserContentController.AddScriptMessageHandler(_handler, MessageHandler);
            foreach (PlatformWebScheme scheme in context.Options.Schemes)
            {
                configuration.SetUrlSchemeHandler(_handler, scheme.Name.ToLowerInvariant());
            }

            _view = new WKWebView(new CGRect(0, 0, 1, 1), configuration)
            {
                NavigationDelegate = _handler,
                UIDelegate = _handler,
                Hidden = true,
            };
            _view.AddObserver(_handler, "title", NSKeyValueObservingOptions.New, IntPtr.Zero);
            _userAgent = _view.CustomUserAgent ?? "";

            // Settings given before the view existed (WebView2 applies them when it creates the view).
            ApplyToView(_settings);
            ReloadScripts();
        });
    }

    public PlatformWebPresentation Presentation => PlatformWebPresentation.NativeView;

    public string UserAgent => _settings.UserAgent ?? (_userAgent.Length > 0 ? _userAgent : "Mozilla/5.0 (iPhone) AppleWebKit (WPF NT WKWebView)");

    private void Main(Action action) => _context.Platform.RunOnMainThread(action);

    public void Navigate(string uri) => Main(() => _view?.LoadRequest(new NSUrlRequest(new NSUrl(uri))));

    public void LoadHtml(string html) => Main(() => _view?.LoadHtmlString(html, null!));

    public void Reload() => Main(() => _view?.Reload());

    public void Stop() => Main(() => _view?.StopLoading());

    public void GoBack() => Main(() => _view?.GoBack());

    public void GoForward() => Main(() => _view?.GoForward());

    public Task<string> ExecuteScriptAsync(string script)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Main(() => _view?.EvaluateJavaScript(NativeWebScripts.JsonResult(script), (value, error) => result.TrySetResult(value is NSString s ? s.ToString() : "null")));
        return result.Task;
    }

    public void AddUserScript(string id, string source)
    {
        _userScripts[id] = source;
        Main(ReloadScripts);
    }

    public void RemoveUserScript(string id)
    {
        if (_userScripts.Remove(id))
        {
            Main(ReloadScripts);
        }
    }

    private void ReloadScripts()
    {
        if (_view is null)
        {
            return;
        }

        WKUserContentController controller = _view.Configuration.UserContentController;
        controller.RemoveAllUserScripts();
        foreach (string source in new[] { PlatformWeb.BridgeScript("function(m){window.webkit.messageHandlers." + MessageHandler + ".postMessage(m);}") }.Concat(_userScripts.Values))
        {
            controller.AddUserScript(new WKUserScript(new NSString(source), WKUserScriptInjectionTime.AtDocumentStart, false));
        }
    }

    public void PostWebMessage(string json) => Main(() =>
    {
        if (_settings.WebMessageEnabled)
        {
            _view?.EvaluateJavaScript(PlatformWeb.DispatchScript(json), null!);
        }
    });

    public void ApplySettings(PlatformWebSettings settings)
    {
        _settings = settings;
        Main(() =>
        {
            if (_view is not null)
            {
                ApplyToView(settings);
            }
        });
    }

    private void ApplyToView(PlatformWebSettings settings)
    {
        _view!.Configuration.DefaultWebpagePreferences.AllowsContentJavaScript = settings.ScriptEnabled;
        if (settings.UserAgent is { } agent)
        {
            _view.CustomUserAgent = agent;
        }

        // WebView2's AreDevToolsEnabled is WKWebView's Inspectable (iOS 16.4 and later): inspected from Safari on a Mac.
        if (UIDevice.CurrentDevice.CheckSystemVersion(16, 4))
        {
            _view.Inspectable = settings.DevToolsEnabled;
        }
    }

    public void SetZoom(double zoom) => Main(() =>
    {
        if (_view is not null)
        {
            _view.PageZoom = new System.Runtime.InteropServices.NFloat(zoom);
        }
    });

    public void SetBackgroundColor(uint argb) => Main(() =>
    {
        if (_view is not null)
        {
            bool transparent = (argb >> 24) == 0;
            _view.Opaque = !transparent;
            _view.BackgroundColor = UIColor.FromRGBA((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
        }
    });

    public void SetBounds(double x, double y, double width, double height, double scale)
    {
        _x = x;
        _y = y;
        _width = width;
        _height = height;
        Main(Place);
    }

    public void SetVisible(bool visible)
    {
        _visible = visible;
        Main(Place);
    }

    public void SetHost(IPlatformWindow? window)
    {
        _host = window as IosWindow;
        Main(() =>
        {
            if (_view is null)
            {
                return;
            }

            _view.RemoveFromSuperview();
            if (_host is not null)
            {
                _context.Platform.View.AddSubview(_view);
                Place();
            }
        });
    }

    private void Place()
    {
        if (_view is null || _host is null)
        {
            return;
        }

        // The host view is the screen in points; windows are placed on it in device pixels.
        double density = _context.Platform.Density;
        PixelPoint origin = _host.ScreenPosition;
        _view.Frame = new CGRect((origin.X / density) + _x, (origin.Y / density) + _y, _width, _height);
        _view.Hidden = !_visible;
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

    public void SetFocus(bool focused) => Main(() =>
    {
        if (focused)
        {
            _view?.BecomeFirstResponder();
        }
    });

    public void OpenDevTools()
        => throw new NotSupportedException("WKWebView has no public API to open the Web Inspector from code; with AreDevToolsEnabled (WKWebView's Inspectable, iOS 16.4 or later) the page is inspected from Safari's Develop menu on a Mac");

    public Task<bool> CapturePngAsync(Stream png) => Task.FromResult(false);

    public void Dispose() => Main(() =>
    {
        if (_view is not null && _handler is not null)
        {
            _view.RemoveObserver(_handler, "title");
            _view.Configuration.UserContentController.RemoveScriptMessageHandler(MessageHandler);
            _view.NavigationDelegate = null!;
            _view.UIDelegate = null!;
            _view.RemoveFromSuperview();
            _view.Dispose();
            _view = null;
        }
    });

    private ulong IdOf(WKNavigation navigation) => _navigations.TryGetValue(navigation, out ulong id) ? id : _nextNavigation;

    /// <summary>The navigation, UI, script message and scheme delegate of one view.</summary>
    private sealed class Handler(IosWebView owner) : WKNavigationDelegate, IWKUIDelegate, IWKScriptMessageHandler, IWKUrlSchemeHandler
    {
        public override void DecidePolicy(WKWebView webView, WKNavigationAction navigationAction, Action<WKNavigationActionPolicy> decisionHandler)
        {
            bool mainFrame = navigationAction.TargetFrame is null || navigationAction.TargetFrame.MainFrame;
            ulong id = ++owner._nextNavigation;
            if (mainFrame)
            {
                owner._pendingNavigation = id;
            }

            var navigation = new PlatformWebNavigation
            {
                Id = id,
                Uri = navigationAction.Request.Url?.AbsoluteString ?? "",
                IsUserInitiated = navigationAction.NavigationType == WKNavigationType.LinkActivated,
                IsMainFrame = mainFrame,
                Method = navigationAction.Request.HttpMethod ?? "GET",
            };
            owner._client.OnNavigationStarting(navigation, allow => owner.Main(() =>
            {
                decisionHandler(allow ? WKNavigationActionPolicy.Allow : WKNavigationActionPolicy.Cancel);
                if (!allow && mainFrame)
                {
                    owner._client.OnNavigationCompleted(id, false, 0, PlatformWebError.OperationCanceled);
                }
            }));
        }

        public override void DecidePolicy(WKWebView webView, WKNavigationResponse navigationResponse, Action<WKNavigationResponsePolicy> decisionHandler)
        {
            if (navigationResponse.IsForMainFrame && navigationResponse.Response is NSHttpUrlResponse http)
            {
                owner._statusCode = (int)http.StatusCode;
            }

            decisionHandler(WKNavigationResponsePolicy.Allow);
        }

        public override void DidStartProvisionalNavigation(WKWebView webView, WKNavigation navigation)
        {
            owner._navigations[navigation] = owner._pendingNavigation != 0 ? owner._pendingNavigation : ++owner._nextNavigation;
            owner._pendingNavigation = 0;
            owner._statusCode = 0;
        }

        public override void DidCommitNavigation(WKWebView webView, WKNavigation navigation)
        {
            owner._client.OnSourceChanged(webView.Url?.AbsoluteString ?? "", true);
            owner._client.OnContentLoading(owner.IdOf(navigation));
            owner._client.OnHistoryChanged(webView.CanGoBack, webView.CanGoForward);
        }

        public override void DidFinishNavigation(WKWebView webView, WKNavigation navigation)
        {
            ulong id = owner.IdOf(navigation);
            owner._navigations.Remove(navigation);
            bool success = owner._statusCode == 0 || owner._statusCode < 400;
            owner._client.OnNavigationCompleted(id, success, owner._statusCode, PlatformWebError.Unknown);
        }

        public override void DidFailProvisionalNavigation(WKWebView webView, WKNavigation navigation, NSError error) => Failed(navigation, error);

        public override void DidFailNavigation(WKWebView webView, WKNavigation navigation, NSError error) => Failed(navigation, error);

        private void Failed(WKNavigation navigation, NSError error)
        {
            ulong id = owner.IdOf(navigation);
            owner._navigations.Remove(navigation);
            PlatformWebError status = (long)error.Code switch
            {
                -999 => PlatformWebError.OperationCanceled,
                -1001 => PlatformWebError.Timeout,
                -1003 => PlatformWebError.HostNameNotResolved,
                -1004 => PlatformWebError.CannotConnect,
                -1005 => PlatformWebError.ConnectionReset,
                -1009 => PlatformWebError.Disconnected,
                -1201 => PlatformWebError.CertificateExpired,
                -1202 or -1203 or -1204 or -1205 or -1206 => PlatformWebError.CertificateIsInvalid,
                _ => PlatformWebError.UnexpectedError,
            };
            owner._client.OnNavigationCompleted(id, false, owner._statusCode, status);
        }

        public override void ContentProcessDidTerminate(WKWebView webView) => owner._client.OnProcessFailed(PlatformWebProcessFailure.Crashed);

        public override void DidReceiveAuthenticationChallenge(WKWebView webView, NSUrlAuthenticationChallenge challenge, Action<NSUrlSessionAuthChallengeDisposition, NSUrlCredential> completionHandler)
        {
            NSUrlProtectionSpace space = challenge.ProtectionSpace;
            string method = space.AuthenticationMethod;
            if (method != "NSURLAuthenticationMethodHTTPBasic" && method != "NSURLAuthenticationMethodHTTPDigest" && method != "NSURLAuthenticationMethodDefault")
            {
                completionHandler(NSUrlSessionAuthChallengeDisposition.PerformDefaultHandling, null!);
                return;
            }

            owner._client.OnAuthenticationRequested((space.Protocol ?? "https") + "://" + space.Host + "/", space.Realm ?? "", credentials => owner.Main(() =>
            {
                if (credentials is { } c)
                {
                    completionHandler(NSUrlSessionAuthChallengeDisposition.UseCredential, NSUrlCredential.FromUserPasswordPersistance(c.UserName, c.Password, NSUrlCredentialPersistence.ForSession));
                }
                else
                {
                    completionHandler(NSUrlSessionAuthChallengeDisposition.CancelAuthenticationChallenge, null!);
                }
            }));
        }

        [Export("webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:")]
        public WKWebView? CreateWebView(WKWebView webView, WKWebViewConfiguration configuration, WKNavigationAction navigationAction, WKWindowFeatures windowFeatures)
        {
            owner._client.OnNewWindowRequested(navigationAction.Request.Url?.AbsoluteString ?? "", navigationAction.NavigationType == WKNavigationType.LinkActivated, _ => { });
            return null;
        }

        [Export("webViewDidClose:")]
        public void DidClose(WKWebView webView) => owner._client.OnCloseRequested();

        [Export("userContentController:didReceiveScriptMessage:")]
        public void DidReceiveScriptMessage(WKUserContentController userContentController, WKScriptMessage message)
        {
            if (message.Body is NSString text)
            {
                // The sender as WebKit knows it (the page's own claim can be anything): the shown page for the main frame,
                // none for a frame inside it.
                string source = message.FrameInfo.MainFrame ? message.WebView?.Url?.AbsoluteString ?? "" : "";
                NativeWebScripts.HandleBridgeMessage(text.ToString(), owner._client, owner._nextNavigation, owner._settings.WebMessageEnabled, source);
            }
        }

        public override void ObserveValue(NSString keyPath, NSObject ofObject, NSDictionary change, IntPtr context)
        {
            if (keyPath.ToString() == "title" && owner._view is { } view)
            {
                owner._client.OnTitleChanged(view.Title ?? "");
            }
        }

        [Export("webView:startURLSchemeTask:")]
        public void StartUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask)
        {
            NSUrlRequest request = urlSchemeTask.Request;
            string uri = request.Url?.AbsoluteString ?? "";
            var headers = new List<KeyValuePair<string, string>>();
            if (request.Headers is { } fields)
            {
                foreach (KeyValuePair<NSObject, NSObject> field in fields)
                {
                    headers.Add(new(field.Key.ToString(), field.Value.ToString()));
                }
            }

            owner._stoppedTasks.Remove(urlSchemeTask);
            var platformRequest = new PlatformWebRequest
            {
                Uri = uri,
                Method = request.HttpMethod ?? "GET",
                Headers = headers,
                Body = request.Body?.ToArray(),
                IsMainFrameDocument = request.MainDocumentURL?.AbsoluteString == uri,
            };
            owner._client.OnResourceRequested(platformRequest, response => owner.Main(() =>
            {
                if (owner._stoppedTasks.Remove(urlSchemeTask))
                {
                    return;
                }

                if (response is null)
                {
                    urlSchemeTask.DidFailWithError(new NSError(new NSString("NSURLErrorDomain"), -1100));
                    return;
                }

                var fieldsOut = new NSMutableDictionary();
                foreach (KeyValuePair<string, string> header in response.Headers)
                {
                    fieldsOut[header.Key] = new NSString(header.Value);
                }

                if (response.ContentType is null)
                {
                    fieldsOut["Content-Type"] = new NSString(NativeWebScripts.ContentTypeOf(uri));
                }

                using var httpResponse = new NSHttpUrlResponse(request.Url!, response.StatusCode, "HTTP/1.1", fieldsOut);
                urlSchemeTask.DidReceiveResponse(httpResponse);
                urlSchemeTask.DidReceiveData(NSData.FromArray(response.Body));
                urlSchemeTask.DidFinish();
            }));
        }

        [Export("webView:stopURLSchemeTask:")]
        public void StopUrlSchemeTask(WKWebView webView, IWKUrlSchemeTask urlSchemeTask) => owner._stoppedTasks.Add(urlSchemeTask);
    }
}
