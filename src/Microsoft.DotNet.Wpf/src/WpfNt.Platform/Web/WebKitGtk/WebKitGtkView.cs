// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using WpfNt.Platform.Windowing;
using static WpfNt.Platform.Web.WebKitGtk.WebKitApi;

namespace WpfNt.Platform.Web.WebKitGtk;

/// <summary>
/// A <c>WebKitWebView</c> in a GTK offscreen window. The window's damage is copied (cairo) into a frame buffer that WPF
/// reads (<see cref="ReadFrame"/>); WPF's pointer and keyboard input is replayed as GDK events. Every GTK call runs on
/// the GTK thread; the public methods queue them there.
/// </summary>
internal sealed unsafe class WebKitGtkView : IPlatformWebView
{
    private const string MessageHandler = "wpfntWebView";

    private readonly WebKitGtkContext _context;
    private readonly IPlatformWebViewClient _client;
    private readonly GCHandle _self;
    private readonly Dictionary<string, nint> _userScripts = new();
    private readonly HashSet<nint> _requests = new();     // of the custom schemes, not answered yet (GTK thread)
    private readonly HashSet<PermissionRequest> _permissions = new(); // not answered yet (GTK thread)
    private readonly object _frameLock = new();
    private nint _window;
    private nint _view;
    private nint _contentManager;

    // Frame buffer: premultiplied BGRA (cairo ARGB32), _frameWidth x _frameHeight, stride _frameWidth * 4.
    private nint _frame;
    private int _frameWidth;
    private int _frameHeight;
    private PixelRect _dirty;      // copied into the frame since the last ReadFrame (frame lock)
    private PixelRect _damage;     // damaged since the last copy (GTK thread)
    private bool _hasFrame;
    private bool _copyQueued;

    // Size of the view in device pixels and the window scale.
    private int _width = 1;
    private int _height = 1;
    private double _scale = 1;
    private double _zoom = 1;
    private PlatformWebSettings _settings = new();
    private string _userAgent = "";

    // Navigation tracking (GTK thread).
    private ulong _nextNavigation;
    private ulong _pendingNavigation;
    private string? _pendingUri;
    private ulong _currentNavigation;
    private bool _loading;
    private string _lastSource = "about:blank";
    private PlatformWebError _loadError;
    private bool _loadFailed;
    private PlatformWebCursor _cursor;
    private string _statusText = "";
    private bool _disposed;

    internal WebKitGtkView(WebKitGtkContext context, IPlatformWebViewClient client)
    {
        _context = context;
        _client = client;
        _self = GCHandle.Alloc(this);
        nint self = GCHandle.ToIntPtr(_self);

        _contentManager = webkit_user_content_manager_new();
        fixed (byte* name = Utf8(MessageHandler))
        {
            webkit_user_content_manager_register_script_message_handler(_contentManager, name);
        }

        Connect(_contentManager, "script-message-received::" + MessageHandler, (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnScriptMessage, self);
        AddScript(PlatformWeb.BridgeScript("function(m){window.webkit.messageHandlers." + MessageHandler + ".postMessage(m);}"));

        // g_object_new (WEBKIT_TYPE_WEB_VIEW, "web-context", context, "user-content-manager", manager)
        byte[] contextName = Utf8("web-context"), managerName = Utf8("user-content-manager");
        GValue* values = stackalloc GValue[2];
        values[0] = default;
        values[1] = default;
        fixed (byte* cn = contextName, mn = managerName)
        {
            byte** names = stackalloc byte*[2];
            names[0] = cn;
            names[1] = mn;
            g_value_init(&values[0], 20 << 2);
            g_value_init(&values[1], 20 << 2);
            g_value_set_object(&values[0], context.Handle);
            g_value_set_object(&values[1], _contentManager);
            _view = g_object_new_with_properties(webkit_web_view_get_type(), 2, names, values);
            g_value_unset(&values[0]);
            g_value_unset(&values[1]);
        }

        _userAgent = FromUtf8(webkit_settings_get_user_agent(webkit_web_view_get_settings(_view))) ?? "";

        // WebKit's developer extras are off by default; WebView2's DevTools are on (WebView2 applies its settings
        // right after, this keeps the engine and the settings equal from the start).
        webkit_settings_set_enable_developer_extras(webkit_web_view_get_settings(_view), _settings.DevToolsEnabled ? 1 : 0);

        // navigator.mediaDevices, which some builds of WebKitGTK have off; its requests come with "permission-request".
        webkit_settings_set_enable_media_stream(webkit_web_view_get_settings(_view), 1);

        // The Web Inspector opens in a window of its own: attached, it would be inside the offscreen window.
        Connect(webkit_web_view_get_inspector(_view), "attach", (nint)(delegate* unmanaged<nint, nint, int>)&OnInspectorAttach, self);

        Connect(_view, "load-changed", (nint)(delegate* unmanaged<nint, int, nint, void>)&OnLoadChanged, self);
        Connect(_view, "load-failed", (nint)(delegate* unmanaged<nint, int, byte*, nint, nint, int>)&OnLoadFailed, self);
        Connect(_view, "decide-policy", (nint)(delegate* unmanaged<nint, nint, int, nint, int>)&OnDecidePolicy, self);
        Connect(_view, "notify::uri", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnUriChanged, self);
        Connect(_view, "notify::title", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnTitleChanged, self);
        Connect(_view, "web-process-terminated", (nint)(delegate* unmanaged<nint, int, nint, void>)&OnProcessTerminated, self);
        Connect(_view, "permission-request", (nint)(delegate* unmanaged<nint, nint, nint, int>)&OnPermissionRequest, self);
        Connect(_view, "authenticate", (nint)(delegate* unmanaged<nint, nint, nint, int>)&OnAuthenticate, self);
        Connect(_view, "mouse-target-changed", (nint)(delegate* unmanaged<nint, nint, uint, nint, void>)&OnMouseTargetChanged, self);
        Connect(_view, "context-menu", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, int>)&OnContextMenu, self);
        Connect(_view, "show-option-menu", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, int>)&OnShowOptionMenu, self);
        Connect(_view, "create", (nint)(delegate* unmanaged<nint, nint, nint, nint>)&OnCreate, self);
        Connect(_view, "close", (nint)(delegate* unmanaged<nint, nint, void>)&OnClose, self);
        Connect(webkit_web_view_get_back_forward_list(_view), "changed", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&OnHistoryChanged, self);

        gtk_widget_set_size_request(_view, _width, _height);
        _window = WebKitGtkFrameWindow.Create(_view);
        Connect(_window, "damage-event", (nint)(delegate* unmanaged<nint, nint, nint, int>)&OnDamage, self);
    }

    /// <summary>Gets the <c>WebKitWebView</c>.</summary>
    internal nint WebView => _view;

    /// <summary>Gets how many permission requests wait for their answer (tests).</summary>
    internal int PendingPermissions => GtkThread.Invoke(() => _permissions.Count);

    public PlatformWebPresentation Presentation => PlatformWebPresentation.Frames;

    public string UserAgent => _userAgent;

    private static void Connect(nint instance, string signal, nint callback, nint data)
    {
        fixed (byte* name = Utf8(signal))
        {
            g_signal_connect_data(instance, name, callback, data, 0, 0);
        }
    }

    private static WebKitGtkView? From(nint data)
    {
        var view = (WebKitGtkView?)GCHandle.FromIntPtr(data).Target;
        return view is null || view._disposed ? null : view;
    }

    private void OnGtk(Action action) => GtkThread.Post(() =>
    {
        if (!_disposed)
        {
            action();
        }
    });

    // Navigation.

    public void Navigate(string uri) => OnGtk(() =>
    {
        _loading = true;
        fixed (byte* u = Utf8(uri))
        {
            webkit_web_view_load_uri(_view, u);
        }
    });

    public void LoadHtml(string html) => OnGtk(() =>
    {
        _loading = true;
        fixed (byte* h = Utf8(html))
        {
            webkit_web_view_load_html(_view, h, null);
        }
    });

    public void Reload() => OnGtk(() =>
    {
        _loading = true;
        webkit_web_view_reload(_view);
    });

    public void Stop() => OnGtk(() => webkit_web_view_stop_loading(_view));

    public void GoBack() => OnGtk(() =>
    {
        if (webkit_web_view_can_go_back(_view) != 0)
        {
            _loading = true;
            webkit_web_view_go_back(_view);
        }
    });

    public void GoForward() => OnGtk(() =>
    {
        if (webkit_web_view_can_go_forward(_view) != 0)
        {
            _loading = true;
            webkit_web_view_go_forward(_view);
        }
    });

    [UnmanagedCallersOnly]
    private static int OnDecidePolicy(nint webView, nint decision, int type, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return 0;
        }

        // New windows: "create" raises NewWindowRequested, the new-window policy itself is allowed. Responses: allowed.
        if (type != WEBKIT_POLICY_DECISION_TYPE_NAVIGATION_ACTION)
        {
            return 0;
        }

        nint action = webkit_navigation_policy_decision_get_navigation_action(decision);

        nint request = webkit_navigation_action_get_request(action);
        string uri = FromUtf8(webkit_uri_request_get_uri(request)) ?? "";
        bool isMainFrame = webkit_navigation_action_get_frame_name is null || webkit_navigation_action_get_frame_name(action) is null;
        bool isRedirect = webkit_navigation_action_is_redirect(action) != 0;
        ulong id = isRedirect && self._pendingNavigation != 0 ? self._pendingNavigation : ++self._nextNavigation;
        if (isMainFrame)
        {
            self._pendingNavigation = id;
            self._pendingUri = uri;
            self._loading = true;
        }

        var navigation = new PlatformWebNavigation
        {
            Id = id,
            Uri = uri,
            IsUserInitiated = webkit_navigation_action_is_user_gesture(action) != 0,
            IsRedirected = isRedirect,
            IsMainFrame = isMainFrame,
            Method = FromUtf8(webkit_uri_request_get_http_method(request)) ?? "GET",
            Headers = ReadHeaders(webkit_uri_request_get_http_headers(request)),
        };

        g_object_ref(decision);
        self._client.OnNavigationStarting(navigation, allow => GtkThread.Post(() =>
        {
            if (allow || self._disposed)
            {
                webkit_policy_decision_use(decision);
            }
            else
            {
                webkit_policy_decision_ignore(decision);
                if (isMainFrame)
                {
                    self._loading = false;
                    self._client.OnNavigationCompleted(id, false, 0, PlatformWebError.OperationCanceled);
                }
            }

            g_object_unref(decision);
        }));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnLoadChanged(nint webView, int loadEvent, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return;
        }

        switch (loadEvent)
        {
            case WEBKIT_LOAD_STARTED:
                self._currentNavigation = self._pendingNavigation != 0 ? self._pendingNavigation : ++self._nextNavigation;
                self._pendingNavigation = 0;
                self._loadFailed = false;
                self._loadError = PlatformWebError.Unknown;
                self._loading = true;
                break;
            case WEBKIT_LOAD_COMMITTED:
                self._loading = false;
                self._lastSource = FromUtf8(webkit_web_view_get_uri(self._view)) ?? "";
                self._client.OnSourceChanged(self._lastSource, true);
                self._client.OnContentLoading(self._currentNavigation);
                break;
            case WEBKIT_LOAD_FINISHED:
                self._loading = false;
                int status = 0;
                nint resource = webkit_web_view_get_main_resource(self._view);
                if (resource != 0 && webkit_web_resource_get_response(resource) is nint response && response != 0)
                {
                    status = (int)webkit_uri_response_get_status_code(response);
                }

                bool success = !self._loadFailed && (status == 0 || status < 400);
                self._client.OnNavigationCompleted(self._currentNavigation, success, status, success ? PlatformWebError.Unknown : self._loadError);
                break;
        }
    }

    [UnmanagedCallersOnly]
    private static int OnLoadFailed(nint webView, int loadEvent, byte* uri, nint error, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is not null)
        {
            self._loadFailed = true;
            self._loadError = MapError(error);
        }

        // Not handled: WebKit shows its error page (WebView2's built-in error page).
        return 0;
    }

    private static PlatformWebError MapError(nint error)
    {
        string domain = FromUtf8(g_quark_to_string(ErrorDomain(error))) ?? "";
        int code = ErrorCode(error);
        return domain switch
        {
            // WEBKIT_NETWORK_ERROR_CANCELLED, WEBKIT_POLICY_ERROR_FRAME_LOAD_INTERRUPTED_BY_POLICY_CHANGE
            "WebKitNetworkError" when code == 302 => PlatformWebError.OperationCanceled,
            "WebKitPolicyError" => PlatformWebError.OperationCanceled,
            "g-resolver-error-quark" => PlatformWebError.HostNameNotResolved,
            "g-tls-error-quark" => PlatformWebError.CertificateIsInvalid,
            "g-io-error-quark" => code switch
            {
                24 => PlatformWebError.Timeout,
                37 or 38 => PlatformWebError.ServerUnreachable,
                39 => PlatformWebError.CannotConnect,
                44 => PlatformWebError.ConnectionReset,
                19 => PlatformWebError.OperationCanceled,
                _ => PlatformWebError.UnexpectedError,
            },
            _ => PlatformWebError.UnexpectedError,
        };
    }

    [UnmanagedCallersOnly]
    private static void OnUriChanged(nint webView, nint spec, nint data)
    {
        WebKitGtkView? self = From(data);

        // WebKit shows a requested URI at once; WebView2 reports it when the document commits. Changes outside loads
        // are in-page navigations (fragments, the History API); a canceled load goes back to the reported URI.
        string uri = self is null ? "" : FromUtf8(webkit_web_view_get_uri(self._view)) ?? "";
        if (self is not null && !self._loading && uri != self._lastSource)
        {
            self._lastSource = uri;
            self._client.OnSourceChanged(uri, false);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnTitleChanged(nint webView, nint spec, nint data)
    {
        WebKitGtkView? self = From(data);
        self?._client.OnTitleChanged(FromUtf8(webkit_web_view_get_title(self._view)) ?? "");
    }

    [UnmanagedCallersOnly]
    private static void OnHistoryChanged(nint list, nint added, nint removed, nint data)
    {
        WebKitGtkView? self = From(data);
        self?._client.OnHistoryChanged(webkit_web_view_can_go_back(self._view) != 0, webkit_web_view_can_go_forward(self._view) != 0);
    }

    [UnmanagedCallersOnly]
    private static void OnProcessTerminated(nint webView, int reason, nint data)
    {
        WebKitGtkView? self = From(data);
        self?._client.OnProcessFailed(reason switch
        {
            1 => PlatformWebProcessFailure.OutOfMemory,
            2 => PlatformWebProcessFailure.Terminated,
            _ => PlatformWebProcessFailure.Crashed,
        });
    }

    [UnmanagedCallersOnly]
    private static nint OnCreate(nint webView, nint action, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is not null)
        {
            nint request = webkit_navigation_action_get_request(action);
            string uri = FromUtf8(webkit_uri_request_get_uri(request)) ?? "";
            self._client.OnNewWindowRequested(uri, webkit_navigation_action_is_user_gesture(action) != 0, _ => { });
        }

        // No new WebKit view: the host opens the window (WebView2's NewWindowRequested).
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void OnClose(nint webView, nint data) => From(data)?._client.OnCloseRequested();

    // Custom schemes.

    internal void HandleSchemeRequest(nint request)
    {
        string uri = FromUtf8(webkit_uri_scheme_request_get_uri(request)) ?? "";
        byte[]? body = null;
        nint stream = webkit_uri_scheme_request_get_http_body(request);
        if (stream != 0)
        {
            using var buffer = new MemoryStream();
            byte* chunk = stackalloc byte[16384];
            while (true)
            {
                nuint read = 0;
                nint error = 0;
                if (g_input_stream_read_all(stream, chunk, 16384, &read, 0, &error) == 0)
                {
                    TakeError(error);
                    break;
                }

                buffer.Write(new ReadOnlySpan<byte>(chunk, (int)read));
                if (read < 16384)
                {
                    break;
                }
            }

            g_object_unref(stream);
            body = buffer.ToArray();
        }

        var platformRequest = new PlatformWebRequest
        {
            Uri = uri,
            Method = FromUtf8(webkit_uri_scheme_request_get_http_method(request)) ?? "GET",
            Headers = ReadHeaders(webkit_uri_scheme_request_get_http_headers(request)),
            Body = body,
            IsMainFrameDocument = uri == _pendingUri || (_pendingUri is null && uri == FromUtf8(webkit_web_view_get_uri(_view))),
        };

        g_object_ref(request);
        _requests.Add(request);
        _client.OnResourceRequested(platformRequest, response => GtkThread.Post(() =>
        {
            // Answered already, or the view is gone (Dispose).
            if (!_requests.Remove(request))
            {
                return;
            }

            try
            {
                Finish(request, uri, response);
            }
            finally
            {
                g_object_unref(request);
            }
        }));
    }

    private static void Finish(nint request, string uri, PlatformWebResponse? response)
    {
        if (response is null)
        {
            WebKitGtkContext.FinishError(request, "WPF NT: no WebResourceRequested handler answered " + uri);
            return;
        }

        byte[] body = response.Body ?? Array.Empty<byte>();
        nint memory = g_malloc((nuint)Math.Max(1, body.Length));
        Marshal.Copy(body, 0, memory, body.Length);
        nint stream = g_memory_input_stream_new_from_data(memory, body.Length, (nint)g_free);
        nint schemeResponse = webkit_uri_scheme_response_new(stream, body.Length);
        g_object_unref(stream);
        fixed (byte* reason = Utf8(string.IsNullOrEmpty(response.ReasonPhrase) ? "OK" : response.ReasonPhrase))
        {
            webkit_uri_scheme_response_set_status(schemeResponse, (uint)response.StatusCode, reason);
        }

        string contentType = response.ContentType ?? GuessContentType(uri, body);
        string mime = contentType.Split(';')[0].Trim();
        fixed (byte* type = Utf8(mime))
        {
            webkit_uri_scheme_response_set_content_type(schemeResponse, type);
        }

        nint headers = soup_message_headers_new(1);
        foreach (KeyValuePair<string, string> header in response.Headers)
        {
            fixed (byte* name = Utf8(header.Key), value = Utf8(header.Value))
            {
                soup_message_headers_append(headers, name, value);
            }
        }

        webkit_uri_scheme_response_set_http_headers(schemeResponse, headers);
        webkit_uri_scheme_request_finish_with_response(request, schemeResponse);
        g_object_unref(schemeResponse);
    }

    /// <summary>A MIME type from the URI's extension, or from the content (HTML, else bytes).</summary>
    internal static string GuessContentType(string uri, ReadOnlySpan<byte> body)
    {
        string path = uri;
        int end = path.IndexOfAny(['?', '#']);
        if (end >= 0)
        {
            path = path.Substring(0, end);
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();
        switch (extension)
        {
            case ".html" or ".htm": return "text/html";
            case ".js" or ".mjs": return "text/javascript";
            case ".css": return "text/css";
            case ".json": return "application/json";
            case ".svg": return "image/svg+xml";
            case ".png": return "image/png";
            case ".jpg" or ".jpeg": return "image/jpeg";
            case ".gif": return "image/gif";
            case ".webp": return "image/webp";
            case ".ico": return "image/x-icon";
            case ".woff": return "font/woff";
            case ".woff2": return "font/woff2";
            case ".ttf": return "font/ttf";
            case ".txt": return "text/plain";
            case ".xml": return "application/xml";
            case ".wasm": return "application/wasm";
        }

        ReadOnlySpan<byte> start = body.Slice(0, Math.Min(body.Length, 512));
        string head = Encoding.UTF8.GetString(start).TrimStart().ToLowerInvariant();
        return head.StartsWith("<!doctype html", StringComparison.Ordinal) || head.StartsWith("<html", StringComparison.Ordinal) || head.StartsWith('<')
            ? "text/html"
            : "application/octet-stream";
    }

    private static List<KeyValuePair<string, string>> ReadHeaders(nint headers)
    {
        var list = new List<KeyValuePair<string, string>>();
        if (headers != 0)
        {
            GCHandle handle = GCHandle.Alloc(list);
            soup_message_headers_foreach(headers, &OnHeader, GCHandle.ToIntPtr(handle));
            handle.Free();
        }

        return list;
    }

    [UnmanagedCallersOnly]
    private static void OnHeader(byte* name, byte* value, nint data)
    {
        var list = (List<KeyValuePair<string, string>>)GCHandle.FromIntPtr(data).Target!;
        list.Add(new KeyValuePair<string, string>(FromUtf8(name) ?? "", FromUtf8(value) ?? ""));
    }

    // Scripts and messages.

    public Task<string> ExecuteScriptAsync(string script)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnGtk(() => Evaluate(script, result));
        return result.Task;
    }

    private void Evaluate(string script, TaskCompletionSource<string>? result)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(script);
        GCHandle handle = result is null ? default : GCHandle.Alloc(result);
        fixed (byte* s = bytes)
        {
            webkit_web_view_evaluate_javascript(_view, s, bytes.Length, null, null, 0, result is null ? null : &OnEvaluated, result is null ? 0 : GCHandle.ToIntPtr(handle));
        }
    }

    [UnmanagedCallersOnly]
    private static void OnEvaluated(nint source, nint asyncResult, nint data)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        var result = (TaskCompletionSource<string>)handle.Target!;
        handle.Free();
        nint error = 0;
        nint value = webkit_web_view_evaluate_javascript_finish(source, asyncResult, &error);
        if (value == 0)
        {
            // WebView2 answers "null" when the script throws.
            TakeError(error);
            result.SetResult("null");
            return;
        }

        string? json = jsc_value_is_undefined(value) != 0 ? null : TakeUtf8(jsc_value_to_json(value, 0));
        g_object_unref(value);
        result.SetResult(json ?? "null");
    }

    public void AddUserScript(string id, string source) => OnGtk(() =>
    {
        RemoveScript(id);
        _userScripts[id] = AddScript(source);
    });

    public void RemoveUserScript(string id) => OnGtk(() => RemoveScript(id));

    private nint AddScript(string source)
    {
        fixed (byte* s = Utf8(source))
        {
            // WEBKIT_USER_CONTENT_INJECT_ALL_FRAMES, WEBKIT_USER_SCRIPT_INJECT_AT_DOCUMENT_START
            nint script = webkit_user_script_new(s, 0, 0, 0, 0);
            webkit_user_content_manager_add_script(_contentManager, script);
            return script;
        }
    }

    private void RemoveScript(string id)
    {
        if (_userScripts.Remove(id, out nint script))
        {
            webkit_user_content_manager_remove_script(_contentManager, script);
            webkit_user_script_unref(script);
        }
    }

    public void PostWebMessage(string json) => OnGtk(() =>
    {
        if (_settings.WebMessageEnabled)
        {
            Evaluate(PlatformWeb.DispatchScript(json), null);
        }
    });

    [UnmanagedCallersOnly]
    private static void OnScriptMessage(nint manager, nint jsResult, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return;
        }

        // webkit2gtk-4.1 passes a WebKitJavascriptResult (6.0 passes the JSCValue itself).
        nint value = webkit_javascript_result_get_js_value(jsResult);
        string? text = TakeUtf8(jsc_value_to_string(value));
        if (text is null)
        {
            return;
        }

        self.HandleBridgeMessage(text);
    }

    private void HandleBridgeMessage(string text)
    {
        try
        {
            using JsonDocument message = JsonDocument.Parse(text);
            JsonElement root = message.RootElement;
            string kind = root.GetProperty("k").GetString() ?? "";
            if (kind == "dom")
            {
                _client.OnDomContentLoaded(_currentNavigation);
            }
            else if (kind == "message" && _settings.WebMessageEnabled)
            {
                // The page the view shows, as WebKit knows it, not the page's own claim (u): a page can post the bridge's
                // message with any u. WebKitGTK does not say which frame posted, so a frame inside the page counts as the page.
                _client.OnWebMessage(root.GetProperty("d").GetString() ?? "null", FromUtf8(webkit_web_view_get_uri(_view)) ?? "");
            }
        }
        catch (JsonException)
        {
        }
    }

    // Requests from the page.

    /// <summary>A permission request that waits for its answer (an object of its own: the address of a finished request can come again).</summary>
    private sealed class PermissionRequest(nint handle)
    {
        internal nint Handle { get; } = handle;
    }

    [UnmanagedCallersOnly]
    private static int OnPermissionRequest(nint webView, nint request, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return 0;
        }

        // WebKit asks for the clipboard only in a user gesture, and does not tell for the others.
        bool isUserInitiated = false;
        PlatformWebPermission[] kinds = { PlatformWebPermission.Unknown };
        if (g_type_check_instance_is_a(request, webkit_geolocation_permission_request_get_type()) != 0)
        {
            kinds = new[] { PlatformWebPermission.Geolocation };
        }
        else if (g_type_check_instance_is_a(request, webkit_notification_permission_request_get_type()) != 0)
        {
            kinds = new[] { PlatformWebPermission.Notifications };
        }
        else if (g_type_check_instance_is_a(request, webkit_user_media_permission_request_get_type()) != 0)
        {
            // Neither: the page asks for the screen (getDisplayMedia).
            kinds = (webkit_user_media_permission_is_for_audio_device(request) != 0, webkit_user_media_permission_is_for_video_device(request) != 0) switch
            {
                (true, true) => PlatformWebPermissions.MicrophoneAndCamera,
                (true, false) => new[] { PlatformWebPermission.Microphone },
                (false, true) => new[] { PlatformWebPermission.Camera },
                _ => kinds,
            };
        }
        else if (webkit_clipboard_permission_request_get_type is not null && g_type_check_instance_is_a(request, webkit_clipboard_permission_request_get_type()) != 0)
        {
            // Since WebKitGTK 2.42; earlier versions refuse the page without asking.
            kinds = new[] { PlatformWebPermission.ClipboardRead };
            isUserInitiated = true;
        }

        g_object_ref(request);
        var pending = new PermissionRequest(request);
        self._permissions.Add(pending);
        PlatformWebPermissions.Ask(self._client, kinds, FromUtf8(webkit_web_view_get_uri(self._view)) ?? "", isUserInitiated, allow => GtkThread.Post(() =>
        {
            // Answered already, or the view is gone (Dispose).
            if (!self._permissions.Remove(pending))
            {
                return;
            }

            // The default (null) denies, as WebKitGTK does without a handler.
            if (allow == true)
            {
                webkit_permission_request_allow(request);
            }
            else
            {
                webkit_permission_request_deny(request);
            }

            g_object_unref(request);
        }));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static int OnAuthenticate(nint webView, nint request, nint data)
    {
        WebKitGtkView? self = From(data);

        // WEBKIT_AUTHENTICATION_SCHEME_DEFAULT, HTTP_BASIC, HTTP_DIGEST; other schemes keep WebKit's handling.
        int scheme = webkit_authentication_request_get_scheme(request);
        if (self is null || scheme is not (1 or 2 or 3) || webkit_authentication_request_is_for_proxy(request) != 0)
        {
            return 0;
        }

        string uri;
        if (webkit_authentication_request_get_security_origin is not null && webkit_authentication_request_get_security_origin(request) is nint origin && origin != 0)
        {
            uri = (TakeUtf8(webkit_security_origin_to_string(origin)) ?? "") + "/";
            webkit_security_origin_unref(origin);
        }
        else
        {
            uri = "https://" + FromUtf8(webkit_authentication_request_get_host(request)) + ":" + webkit_authentication_request_get_port(request) + "/";
        }

        string realm = FromUtf8(webkit_authentication_request_get_realm(request)) ?? "";
        g_object_ref(request);
        self._client.OnAuthenticationRequested(uri, realm, credentials => GtkThread.Post(() =>
        {
            if (credentials is { } c)
            {
                fixed (byte* user = Utf8(c.UserName), password = Utf8(c.Password))
                {
                    nint credential = webkit_credential_new(user, password, 0);
                    webkit_authentication_request_authenticate(request, credential);
                    webkit_credential_free(credential);
                }
            }
            else
            {
                webkit_authentication_request_cancel(request);
            }

            g_object_unref(request);
        }));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnMouseTargetChanged(nint webView, nint hit, uint modifiers, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return;
        }

        bool link = webkit_hit_test_result_context_is_link(hit) != 0;
        PlatformWebCursor cursor = link ? PlatformWebCursor.Hand
            : webkit_hit_test_result_context_is_editable(hit) != 0 ? PlatformWebCursor.IBeam
            : PlatformWebCursor.Arrow;
        if (cursor != self._cursor)
        {
            self._cursor = cursor;
            self._client.OnCursorChanged(cursor);
        }

        string status = link ? FromUtf8(webkit_hit_test_result_get_link_uri(hit)) ?? "" : "";
        if (status != self._statusText)
        {
            self._statusText = status;
            self._client.OnStatusTextChanged(status);
        }
    }

    [UnmanagedCallersOnly]
    private static int OnContextMenu(nint webView, nint menu, nint gdkEvent, nint hit, nint data)
    {
        // GTK menus are placed relative to the (offscreen) window; the view's context menu is not shown.
        return 1;
    }

    [UnmanagedCallersOnly]
    private static int OnShowOptionMenu(nint webView, nint menu, nint gdkEvent, nint rectangle, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return 0;
        }

        var items = new List<PlatformWebMenuItem>();
        uint count = webkit_option_menu_get_n_items(menu);
        for (uint i = 0; i < count; i++)
        {
            nint item = webkit_option_menu_get_item(menu, i);
            items.Add(new PlatformWebMenuItem(
                FromUtf8(webkit_option_menu_item_get_label(item)) ?? "",
                webkit_option_menu_item_is_enabled(item) != 0,
                webkit_option_menu_item_is_selected(item) != 0,
                webkit_option_menu_item_is_group_label(item) != 0));
        }

        int* r = (int*)rectangle;
        double scale = self._scale;
        var bounds = new PlatformWebRect(r[0] / scale, r[1] / scale, r[2] / scale, r[3] / scale);
        g_object_ref(menu);
        self._client.OnShowOptionMenu(items, bounds, index => GtkThread.Post(() =>
        {
            if (index >= 0 && index < count)
            {
                webkit_option_menu_activate_item(menu, (uint)index);
            }

            webkit_option_menu_close(menu);
            g_object_unref(menu);
        }));
        return 1;
    }

    // Settings and appearance.

    public void ApplySettings(PlatformWebSettings settings) => OnGtk(() =>
    {
        _settings = settings;
        nint s = webkit_web_view_get_settings(_view);
        webkit_settings_set_enable_javascript(s, settings.ScriptEnabled ? 1 : 0);
        webkit_settings_set_enable_developer_extras(s, settings.DevToolsEnabled ? 1 : 0);
        if (settings.UserAgent is { } agent)
        {
            fixed (byte* a = Utf8(agent))
            {
                webkit_settings_set_user_agent(s, a);
            }

            _userAgent = FromUtf8(webkit_settings_get_user_agent(s)) ?? agent;
        }
    });

    public void SetZoom(double zoom) => OnGtk(() =>
    {
        _zoom = zoom;
        webkit_web_view_set_zoom_level(_view, _zoom * _scale);
    });

    public void SetBackgroundColor(uint argb) => OnGtk(() =>
    {
        var color = new GdkRGBA
        {
            Alpha = (argb >> 24) / 255.0,
            Red = ((argb >> 16) & 0xFF) / 255.0,
            Green = ((argb >> 8) & 0xFF) / 255.0,
            Blue = (argb & 0xFF) / 255.0,
        };
        webkit_web_view_set_background_color(_view, &color);
    });

    public void SetBounds(double x, double y, double width, double height, double scale) => OnGtk(() =>
    {
        int w = Math.Max(1, (int)Math.Round(width * scale));
        int h = Math.Max(1, (int)Math.Round(height * scale));
        bool scaleChanged = scale != _scale;
        _scale = scale;
        if (w != _width || h != _height)
        {
            _width = w;
            _height = h;
            gtk_widget_set_size_request(_view, w, h);
            gtk_window_resize(_window, w, h);
        }

        if (scaleChanged)
        {
            webkit_web_view_set_zoom_level(_view, _zoom * _scale);
        }
    });

    public void SetVisible(bool visible) => OnGtk(() =>
    {
        if (visible)
        {
            gtk_widget_show_all(_window);
        }
        else
        {
            gtk_widget_hide(_window);
        }
    });

    public void SetHost(IPlatformWindow? window)
    {
    }

    public void OpenDevTools() => OnGtk(() =>
    {
        // WebView2 calls this only while DevTools are enabled, which ApplySettings gave WebKit (developer extras).
        webkit_web_inspector_show(webkit_web_view_get_inspector(_view));
    });

    /// <summary>Gets whether WebKit's developer extras are on (read on the GTK thread; tests and the probe).</summary>
    internal bool DeveloperExtrasEnabled => GtkThread.Invoke(() => !_disposed && webkit_settings_get_enable_developer_extras(webkit_web_view_get_settings(_view)) != 0);

    /// <summary>
    /// Gets whether the Web Inspector is shown: open, in a mapped window that is not the view's offscreen window, and not
    /// attached to the view.
    /// </summary>
    internal bool InspectorShown => GtkThread.Invoke(() =>
    {
        if (_disposed)
        {
            return false;
        }

        nint inspector = webkit_web_view_get_inspector(_view);
        nint inspectorView = webkit_web_inspector_get_web_view(inspector);
        if (inspectorView == 0 || webkit_web_inspector_is_attached(inspector) != 0)
        {
            return false;
        }

        nint toplevel = gtk_widget_get_toplevel(inspectorView);
        return toplevel != inspectorView && toplevel != _window && gtk_widget_get_mapped(toplevel) != 0;
    });

    // WebKit attaches the inspector to the inspected view when it fits (its own default): here that is inside the
    // offscreen window, where nobody sees it. The attachment is taken over (true) and undone at once, which opens the
    // inspector in a window of its own.
    [UnmanagedCallersOnly]
    private static int OnInspectorAttach(nint inspector, nint data)
    {
        if (From(data) is { } self)
        {
            GtkThread.Post(() =>
            {
                if (!self._disposed)
                {
                    webkit_web_inspector_detach(inspector);
                }
            });
        }

        return 1;
    }

    // Frames.

    [UnmanagedCallersOnly]
    private static int OnDamage(nint widget, nint expose, nint data)
    {
        WebKitGtkView? self = From(data);
        if (self is null)
        {
            return 0;
        }

        // GdkEventExpose: type, window, send_event, then the area (GdkRectangle) at offset 20.
        int* area = (int*)(expose + 20);
        self._damage = Union(self._damage, new PixelRect(area[0], area[1], area[2], area[3]));
        if (!self._copyQueued)
        {
            self._copyQueued = true;
            GtkThread.PostAfterRedraw(self.CopyFrame);
        }

        return 0;
    }

    private static PixelRect Union(PixelRect a, PixelRect b)
    {
        if (a.Width <= 0 || a.Height <= 0)
        {
            return b;
        }

        if (b.Width <= 0 || b.Height <= 0)
        {
            return a;
        }

        int left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.X + a.Width, b.X + b.Width), bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private void CopyFrame()
    {
        _copyQueued = false;
        if (_disposed)
        {
            return;
        }

        nint surface = WebKitGtkFrameWindow.GetSurface(_window);
        if (surface == 0)
        {
            return;
        }

        lock (_frameLock)
        {
            if (_frame == 0 || _frameWidth != _width || _frameHeight != _height)
            {
                if (_frame != 0)
                {
                    Marshal.FreeHGlobal(_frame);
                }

                _frameWidth = _width;
                _frameHeight = _height;
                _frame = Marshal.AllocHGlobal(_frameWidth * _frameHeight * 4);
                new Span<byte>((void*)_frame, _frameWidth * _frameHeight * 4).Clear();
                _damage = new PixelRect(0, 0, _frameWidth, _frameHeight);
            }

            PixelRect dirty = Clip(_damage, _frameWidth, _frameHeight);
            _damage = default;
            if (dirty.Width > 0 && dirty.Height > 0)
            {
                nint target = cairo_image_surface_create_for_data(_frame, CAIRO_FORMAT_ARGB32, _frameWidth, _frameHeight, _frameWidth * 4);
                nint cr = cairo_create(target);
                cairo_set_operator(cr, CAIRO_OPERATOR_SOURCE);
                cairo_rectangle(cr, dirty.X, dirty.Y, dirty.Width, dirty.Height);
                cairo_clip(cr);
                cairo_set_source_surface(cr, surface, 0, 0);
                cairo_paint(cr);
                cairo_destroy(cr);
                cairo_surface_flush(target);
                cairo_surface_destroy(target);
                _dirty = Union(_dirty, dirty);
                _hasFrame = true;
            }
        }

        _client.OnFrameReady();
    }

    private static PixelRect Clip(PixelRect r, int width, int height)
    {
        int left = Math.Max(0, r.X), top = Math.Max(0, r.Y);
        int right = Math.Min(width, r.X + r.Width), bottom = Math.Min(height, r.Y + r.Height);
        return right > left && bottom > top ? new PixelRect(left, top, right - left, bottom - top) : default;
    }

    public bool ReadFrame(PlatformWebFrameReader reader)
    {
        lock (_frameLock)
        {
            if (!_hasFrame || _frame == 0)
            {
                return false;
            }

            PixelRect dirty = Clip(_dirty, _frameWidth, _frameHeight);
            reader(_frame, _frameWidth, _frameHeight, _frameWidth * 4, dirty);
            _dirty = default;
            return true;
        }
    }

    public Task<bool> CapturePngAsync(Stream png)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnGtk(() =>
        {
            var buffer = new MemoryStream();
            lock (_frameLock)
            {
                if (_frame == 0)
                {
                    result.SetResult(false);
                    return;
                }

                nint surface = cairo_image_surface_create_for_data(_frame, CAIRO_FORMAT_ARGB32, _frameWidth, _frameHeight, _frameWidth * 4);
                GCHandle handle = GCHandle.Alloc(buffer);
                cairo_surface_write_to_png_stream(surface, &OnPngData, GCHandle.ToIntPtr(handle));
                handle.Free();
                cairo_surface_destroy(surface);
            }

            buffer.Position = 0;
            buffer.CopyTo(png);
            result.SetResult(true);
        });
        return result.Task;
    }

    [UnmanagedCallersOnly]
    private static int OnPngData(nint closure, byte* data, uint length)
    {
        var stream = (MemoryStream)GCHandle.FromIntPtr(closure).Target!;
        stream.Write(new ReadOnlySpan<byte>(data, (int)length));
        return 0;
    }

    // Input.

    public void SendPointer(PlatformWebPointerEvent e) => OnGtk(() =>
    {
        nint window = gtk_widget_get_window(_view);
        if (window == 0)
        {
            return;
        }

        double x = e.X * _scale, y = e.Y * _scale;
        uint state = State(e.Modifiers);
        uint time = (uint)Environment.TickCount;
        switch (e.Kind)
        {
            case PlatformWebPointerKind.Move:
            {
                nint ev = NewEvent(GDK_MOTION_NOTIFY, window, pointer: true);
                WriteXY(ev, 20, time, x, y);
                *(uint*)(ev + 48) = state;
                *(double*)(ev + 64) = x;
                *(double*)(ev + 72) = y;
                Dispatch(ev);
                break;
            }

            case PlatformWebPointerKind.Down:
            case PlatformWebPointerKind.Up:
            {
                uint button = e.Button switch { 4 => 8u, 5 => 9u, _ => (uint)e.Button };
                SendButton(e.Kind == PlatformWebPointerKind.Down ? GDK_BUTTON_PRESS : GDK_BUTTON_RELEASE, window, time, x, y, state, button);
                if (e.Kind == PlatformWebPointerKind.Down && e.ClickCount is 2 or 3)
                {
                    SendButton(e.ClickCount == 2 ? GDK_2BUTTON_PRESS : GDK_3BUTTON_PRESS, window, time, x, y, state, button);
                }

                break;
            }

            case PlatformWebPointerKind.Wheel:
            {
                // GdkEventScroll: time 20, x 24, y 32, state 40, direction 44, device 48, x_root 56, y_root 64,
                // delta_x 72, delta_y 80. Smooth deltas: one wheel notch is 1.0, positive is down / right.
                nint ev = NewEvent(GDK_SCROLL, window, pointer: true);
                WriteXY(ev, 20, time, x, y);
                *(uint*)(ev + 40) = state;
                *(int*)(ev + 44) = GDK_SCROLL_SMOOTH;
                *(double*)(ev + 56) = x;
                *(double*)(ev + 64) = y;
                *(double*)(ev + 72) = e.WheelX;
                *(double*)(ev + 80) = -e.WheelY;
                Dispatch(ev);
                break;
            }

            case PlatformWebPointerKind.Enter:
            case PlatformWebPointerKind.Leave:
            {
                // GdkEventCrossing: time 32, x 40, y 48, x_root 56, y_root 64, mode 72, detail 76, focus 80, state 84.
                nint ev = NewEvent(e.Kind == PlatformWebPointerKind.Enter ? GDK_ENTER_NOTIFY : GDK_LEAVE_NOTIFY, window, pointer: true);
                *(uint*)(ev + 32) = time;
                *(double*)(ev + 40) = x;
                *(double*)(ev + 48) = y;
                *(double*)(ev + 56) = x;
                *(double*)(ev + 64) = y;
                *(int*)(ev + 76) = 3; // GDK_NOTIFY_NONLINEAR
                *(uint*)(ev + 84) = state;
                Dispatch(ev);
                break;
            }
        }
    });

    private static void SendButton(int type, nint window, uint time, double x, double y, uint state, uint button)
    {
        // GdkEventButton: time 20, x 24, y 32, axes 40, state 48, button 52, device 56, x_root 64, y_root 72.
        nint ev = NewEvent(type, window, pointer: true);
        WriteXY(ev, 20, time, x, y);
        *(uint*)(ev + 48) = state;
        *(uint*)(ev + 52) = button;
        *(double*)(ev + 64) = x;
        *(double*)(ev + 72) = y;
        Dispatch(ev);
    }

    private static void WriteXY(nint ev, int timeOffset, uint time, double x, double y)
    {
        *(uint*)(ev + timeOffset) = time;
        *(double*)(ev + 24) = x;
        *(double*)(ev + 32) = y;
    }

    private static nint NewEvent(int type, nint window, bool pointer)
    {
        nint ev = gdk_event_new(type);

        // GdkEventAny: type, window (a reference the event owns), send_event.
        *(nint*)(ev + 8) = g_object_ref(window);
        *(sbyte*)(ev + 16) = 1;
        nint seat = gdk_display_get_default_seat(gdk_display_get_default());
        nint device = pointer ? gdk_seat_get_pointer(seat) : gdk_seat_get_keyboard(seat);
        gdk_event_set_device(ev, device);
        gdk_event_set_source_device(ev, device);
        return ev;
    }

    private static void Dispatch(nint ev)
    {
        gtk_main_do_event(ev);
        gdk_event_free(ev);
    }

    private static uint State(PlatformWebModifiers m)
    {
        uint state = 0;
        if ((m & PlatformWebModifiers.Shift) != 0)
        {
            state |= GDK_SHIFT_MASK;
        }

        if ((m & PlatformWebModifiers.Control) != 0)
        {
            state |= GDK_CONTROL_MASK;
        }

        if ((m & PlatformWebModifiers.Alt) != 0)
        {
            state |= GDK_MOD1_MASK;
        }

        if ((m & PlatformWebModifiers.Meta) != 0)
        {
            state |= GDK_SUPER_MASK;
        }

        if ((m & PlatformWebModifiers.LeftButton) != 0)
        {
            state |= GDK_BUTTON1_MASK;
        }

        if ((m & PlatformWebModifiers.MiddleButton) != 0)
        {
            state |= GDK_BUTTON2_MASK;
        }

        if ((m & PlatformWebModifiers.RightButton) != 0)
        {
            state |= GDK_BUTTON3_MASK;
        }

        return state;
    }

    public void SendKey(PlatformWebKeyEvent e) => OnGtk(() =>
    {
        uint keyval = KeyvalOf(e.Key);
        if (keyval != 0)
        {
            SendKeyEvent(e.IsDown ? GDK_KEY_PRESS : GDK_KEY_RELEASE, keyval, State(e.Modifiers), null);
        }
    });

    public void SendText(string text) => OnGtk(() =>
    {
        for (int i = 0; i < text.Length; i++)
        {
            int codePoint = char.ConvertToUtf32(text, i);
            if (char.IsHighSurrogate(text[i]))
            {
                i++;
            }

            if (codePoint < 0x20 || codePoint == 0x7F)
            {
                continue;
            }

            uint keyval = gdk_unicode_to_keyval((uint)codePoint);
            string character = char.ConvertFromUtf32(codePoint);
            SendKeyEvent(GDK_KEY_PRESS, keyval, 0, character);
            SendKeyEvent(GDK_KEY_RELEASE, keyval, 0, character);
        }
    });

    private void SendKeyEvent(int type, uint keyval, uint state, string? text)
    {
        nint window = gtk_widget_get_window(_view);
        if (window == 0)
        {
            return;
        }

        // GdkEventKey: time 20, state 24, keyval 28, length 32, string 40, hardware_keycode 48, group 50.
        nint ev = NewEvent(type, window, pointer: false);
        *(uint*)(ev + 20) = (uint)Environment.TickCount;
        *(uint*)(ev + 24) = state;
        *(uint*)(ev + 28) = keyval;
        if (text is not null)
        {
            byte[] utf8 = Utf8(text);
            fixed (byte* t = utf8)
            {
                *(nint*)(ev + 40) = g_strdup(t);
            }

            *(int*)(ev + 32) = utf8.Length - 1;
        }

        nint keys = 0;
        int count = 0;
        if (gdk_keymap_get_entries_for_keyval(gdk_keymap_get_for_display(gdk_display_get_default()), keyval, &keys, &count) != 0 && count > 0)
        {
            // GdkKeymapKey: keycode, group, level.
            *(ushort*)(ev + 48) = (ushort)*(uint*)keys;
            *(byte*)(ev + 50) = (byte)*(int*)(keys + 4);
            g_free(keys);
        }

        Dispatch(ev);
    }

    /// <summary>The GDK keyval of a W3C key name or a character.</summary>
    internal static uint KeyvalOf(string key)
    {
        uint named = key switch
        {
            "Enter" => 0xff0d,
            "Tab" => 0xff09,
            "Backspace" => 0xff08,
            "Escape" => 0xff1b,
            "Delete" => 0xffff,
            "Insert" => 0xff63,
            "Home" => 0xff50,
            "End" => 0xff57,
            "PageUp" => 0xff55,
            "PageDown" => 0xff56,
            "ArrowLeft" => 0xff51,
            "ArrowUp" => 0xff52,
            "ArrowRight" => 0xff53,
            "ArrowDown" => 0xff54,
            "Shift" => 0xffe1,
            "Control" => 0xffe3,
            "Alt" => 0xffe9,
            "Meta" => 0xffeb,
            "CapsLock" => 0xffe5,
            "ContextMenu" => 0xff67,
            " " => 0x20,
            _ => 0,
        };
        if (named != 0)
        {
            return named;
        }

        if (key.Length > 1 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out int f) && f is >= 1 and <= 24)
        {
            return 0xffbe + (uint)(f - 1);
        }

        return key.Length is 1 or 2 && char.ConvertToUtf32(key, 0) is int c ? gdk_unicode_to_keyval((uint)c) : 0;
    }

    public void SetFocus(bool focused) => OnGtk(() =>
    {
        if (focused)
        {
            gtk_widget_grab_focus(_view);
        }

        // The offscreen toplevel gets the focus change WebKit watches (is-active, has-toplevel-focus).
        nint window = gtk_widget_get_window(_window);
        if (window == 0)
        {
            return;
        }

        nint ev = NewEvent(GDK_FOCUS_CHANGE, window, pointer: false);
        *(short*)(ev + 18) = (short)(focused ? 1 : 0);
        Dispatch(ev);
    });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        GtkThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _context.Removed(this);
            foreach (nint script in _userScripts.Values)
            {
                webkit_user_script_unref(script);
            }

            _userScripts.Clear();

            // Nobody answers these any more, and each would keep the page, and its processes, alive.
            foreach (nint request in _requests)
            {
                WebKitGtkContext.FinishError(request, "WPF NT: the web view is closed.");
                g_object_unref(request);
            }

            _requests.Clear();
            foreach (PermissionRequest permission in _permissions)
            {
                webkit_permission_request_deny(permission.Handle);
                g_object_unref(permission.Handle);
            }

            _permissions.Clear();
            gtk_widget_destroy(_window);
            g_object_unref(_contentManager);
            lock (_frameLock)
            {
                if (_frame != 0)
                {
                    Marshal.FreeHGlobal(_frame);
                    _frame = 0;
                }
            }

            // The handle stays allocated: WebKit may still emit a signal of the destroyed view, which then finds nothing. It
            // lets go of this view, and so of its client: the control, its window and all they hold.
            GCHandle self = _self;
            self.Target = null;
        });
    }
}
