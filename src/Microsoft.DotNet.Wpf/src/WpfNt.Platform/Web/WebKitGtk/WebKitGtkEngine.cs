// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static WpfNt.Platform.Web.WebKitGtk.WebKitApi;

namespace WpfNt.Platform.Web.WebKitGtk;

/// <summary>
/// WebKitGTK (webkit2gtk-4.1) as WPF NT's web engine on Linux (docs/WEBVIEW.md). GTK runs on a thread of its own
/// (<see cref="GtkThread"/>), which owns every GTK and WebKit object; views render into GTK offscreen windows and
/// hand their pixels to WPF (<see cref="PlatformWebPresentation.Frames"/>), so they work with every desktop backend
/// (X11, SDL on X11 or Wayland) and compose with WPF content. GTK needs a display (X11 or Wayland).
/// </summary>
public sealed class WebKitGtkEngine : IPlatformWebEngine
{
    /// <inheritdoc/>
    public string Name => "WebKitGTK";

    /// <inheritdoc/>
    public string? Version => EnsureLoaded(out _) ? VersionString : null;

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        if (!EnsureLoaded(out reason))
        {
            return false;
        }

        if (NativeUI.WebViewSandbox && WebKitSandbox.Problem is { } problem)
        {
            reason = problem;
            return false;
        }

        return GtkThread.EnsureStarted(out reason);
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options)
    {
        if (!IsAvailable(out string? reason))
        {
            throw new PlatformNotSupportedException(reason);
        }

        return GtkThread.Invoke(() => new WebKitGtkContext(options));
    }
}

/// <summary>
/// The thread GTK and WebKit run on: <c>gtk_init_check</c> and <c>gtk_main</c>. Work from other threads is queued
/// to it with <c>g_idle_add_full</c>.
/// </summary>
internal static unsafe class GtkThread
{
    private static readonly object s_lock = new();
    private static Thread? s_thread;
    private static string? s_error;
    private static bool s_ready;

    /// <summary>Gets whether the calling thread is the GTK thread.</summary>
    internal static bool IsCurrent => Thread.CurrentThread == s_thread;

    /// <summary>Starts the thread once; false with a reason when GTK cannot start (no display).</summary>
    internal static bool EnsureStarted(out string? reason)
    {
        lock (s_lock)
        {
            if (s_thread is null)
            {
                using var started = new ManualResetEventSlim();
                s_thread = new Thread(() => Run(started)) { IsBackground = true, Name = "WPF NT WebKitGTK" };
                s_thread.Start();
                started.Wait();
            }

            reason = s_error;
            return s_ready;
        }
    }

    private static void Run(ManualResetEventSlim started)
    {
        try
        {
            if (gtk_init_check(0, 0) == 0)
            {
                s_error = "WPF NT: WebKitGTK needs a display; GTK could not open one (DISPLAY or WAYLAND_DISPLAY is not set or not reachable).";
                return;
            }

            // GDK ends the process (_exit) on an X error nobody traps. The synthesized input of offscreen windows
            // can make GTK query the pointer over windows it does not have (BadWindow): a trap that is never popped
            // makes the X errors of GTK's connection non-fatal.
            gdk_error_trap_push();

            // WebKit zooms pages by the desktop's font resolution (Xft.dpi: 192 at 200 %), which is the window's scale
            // that the views zoom them by already (WebKitGtkView.SetBounds): twice too large. GTK draws nothing else here.
            nint settings = gtk_settings_get_default();
            if (settings != 0)
            {
                fixed (byte* name = "gtk-xft-dpi"u8, origin = "WebKitGtkEngine"u8)
                {
                    gtk_settings_set_long_property(settings, name, 96 * 1024, origin);
                }
            }

            s_ready = true;
        }
        catch (Exception e)
        {
            s_error = "WPF NT: GTK failed to start: " + e.Message;
            return;
        }
        finally
        {
            started.Set();
        }

        gtk_main();
    }

    /// <summary>Queues work to the GTK thread (or runs it now when called on it).</summary>
    internal static void Post(Action action)
    {
        if (IsCurrent)
        {
            action();
            return;
        }

        GCHandle handle = GCHandle.Alloc(action);
        g_idle_add_full(0, &RunAction, GCHandle.ToIntPtr(handle), 0);
    }

    /// <summary>Queues work to the GTK thread after the pending redraws (priority below GDK's redraw).</summary>
    internal static void PostAfterRedraw(Action action)
    {
        GCHandle handle = GCHandle.Alloc(action);
        g_idle_add_full(130, &RunAction, GCHandle.ToIntPtr(handle), 0);
    }

    /// <summary>Runs work on the GTK thread and waits for its result.</summary>
    internal static T Invoke<T>(Func<T> function)
    {
        if (IsCurrent)
        {
            return function();
        }

        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim();
        Post(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
        if (error is not null)
        {
            throw new InvalidOperationException(error.Message, error);
        }

        return result;
    }

    [UnmanagedCallersOnly]
    private static int RunAction(nint data)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        var action = (Action)handle.Target!;
        handle.Free();
        try
        {
            action();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("WPF NT WebKitGTK: " + e);
        }

        return 0;
    }
}

/// <summary>
/// A WebKitGTK browsing context: a <c>WebKitWebContext</c> with its <c>WebKitWebsiteDataManager</c> (the data folder,
/// or ephemeral), the custom schemes and the cookie manager. Owned by the GTK thread.
/// </summary>
internal sealed unsafe class WebKitGtkContext : IPlatformWebContext
{
    private readonly GCHandle _self;
    private readonly Dictionary<string, PlatformWebScheme> _schemes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WebKitGtkView> _views = new();
    private nint _context;
    private nint _cookies;

    internal WebKitGtkContext(PlatformWebContextOptions options)
    {
        _self = GCHandle.Alloc(this);
        nint manager;
        if (options.Ephemeral || options.DataFolder is null)
        {
            manager = options.Ephemeral ? webkit_website_data_manager_new_ephemeral() : NewDataManager(null);
        }
        else
        {
            manager = NewDataManager(options.DataFolder);
        }

        _context = webkit_web_context_new_with_website_data_manager(manager);
        g_object_unref(manager);
        if (NativeUI.WebViewSandbox)
        {
            // Before the first web process of the context starts: WebKit ends the application otherwise.
            webkit_web_context_set_sandbox_enabled(_context, 1);
        }

        if (options.Language is { Length: > 0 } language)
        {
            fixed (byte* lang = Utf8(language))
            {
                byte** list = stackalloc byte*[2];
                list[0] = lang;
                list[1] = null;
                webkit_web_context_set_preferred_languages(_context, list);
            }
        }

        _cookies = webkit_web_context_get_cookie_manager(_context);
        if (!options.Ephemeral && options.DataFolder is not null)
        {
            Directory.CreateDirectory(options.DataFolder);
            fixed (byte* file = Utf8(Path.Combine(options.DataFolder, "cookies.sqlite")))
            {
                webkit_cookie_manager_set_persistent_storage(_cookies, file, 1);
            }
        }

        nint security = webkit_web_context_get_security_manager(_context);
        foreach (PlatformWebScheme scheme in options.Schemes)
        {
            string name = scheme.Name.ToLowerInvariant();
            if (_schemes.ContainsKey(name))
            {
                continue;
            }

            _schemes[name] = scheme;
            fixed (byte* s = Utf8(name))
            {
                webkit_web_context_register_uri_scheme(_context, s, &OnSchemeRequest, GCHandle.ToIntPtr(_self), 0);
                if (scheme.TreatAsSecure)
                {
                    webkit_security_manager_register_uri_scheme_as_secure(security, s);
                }

                // Pages of the scheme fetch its resources with fetch() and XMLHttpRequest, and other origins may
                // load them (AllowedOrigins): WebKit only allows that for CORS-enabled schemes.
                webkit_security_manager_register_uri_scheme_as_cors_enabled(security, s);
            }
        }
    }

    private static nint NewDataManager(string? folder)
    {
        // g_object_new (WEBKIT_TYPE_WEBSITE_DATA_MANAGER, "base-data-directory", ..., "base-cache-directory", ...)
        // through the non-variadic g_object_new_with_properties.
        if (folder is null)
        {
            return g_object_new_with_properties(webkit_website_data_manager_get_type(), 0, null, null);
        }

        byte[] dataName = Utf8("base-data-directory"), cacheName = Utf8("base-cache-directory");
        byte[] data = Utf8(Path.Combine(folder, "data")), cache = Utf8(Path.Combine(folder, "cache"));
        GValue* values = stackalloc GValue[2];
        values[0] = default;
        values[1] = default;
        fixed (byte* dn = dataName, cn = cacheName, d = data, c = cache)
        {
            byte** names = stackalloc byte*[2];
            names[0] = dn;
            names[1] = cn;
            g_value_init(&values[0], 16 << 2);
            g_value_init(&values[1], 16 << 2);
            g_value_set_string(&values[0], d);
            g_value_set_string(&values[1], c);
            nint manager = g_object_new_with_properties(webkit_website_data_manager_get_type(), 2, names, values);
            g_value_unset(&values[0]);
            g_value_unset(&values[1]);
            return manager;
        }
    }

    /// <summary>Gets the <c>WebKitWebContext</c>.</summary>
    internal nint Handle => _context;

    /// <inheritdoc/>
    public IPlatformWebView CreateView(IPlatformWebViewClient client)
        => GtkThread.Invoke(() =>
        {
            var view = new WebKitGtkView(this, client);
            _views.Add(view);
            return view;
        });

    internal void Removed(WebKitGtkView view) => _views.Remove(view);

    [UnmanagedCallersOnly]
    private static void OnSchemeRequest(nint request, nint data)
    {
        var context = (WebKitGtkContext)GCHandle.FromIntPtr(data).Target!;
        nint webView = webkit_uri_scheme_request_get_web_view(request);
        foreach (WebKitGtkView view in context._views)
        {
            if (view.WebView == webView)
            {
                view.HandleSchemeRequest(request);
                return;
            }
        }

        FinishError(request, "WPF NT: the request's web view is unknown.");
    }

    internal static void FinishError(nint request, string message)
    {
        fixed (byte* domain = Utf8("wpfnt-webview"), text = Utf8(message))
        {
            nint error = g_error_new_literal(g_quark_from_string(domain), 404, text);
            webkit_uri_scheme_request_finish_error(request, error);
            g_error_free(error);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<PlatformWebCookie>> GetCookiesAsync(string? uri)
    {
        var result = new TaskCompletionSource<IReadOnlyList<PlatformWebCookie>>(TaskCreationOptions.RunContinuationsAsynchronously);
        GtkThread.Post(() =>
        {
            GCHandle handle = GCHandle.Alloc(result);
            if (string.IsNullOrEmpty(uri) && webkit_cookie_manager_get_all_cookies is not null)
            {
                webkit_cookie_manager_get_all_cookies(_cookies, 0, &OnAllCookies, GCHandle.ToIntPtr(handle));
            }
            else
            {
                fixed (byte* u = Utf8(string.IsNullOrEmpty(uri) ? "about:blank" : uri))
                {
                    webkit_cookie_manager_get_cookies(_cookies, u, 0, &OnCookies, GCHandle.ToIntPtr(handle));
                }
            }
        });
        return result.Task;
    }

    [UnmanagedCallersOnly]
    private static void OnCookies(nint source, nint result, nint data) => FinishCookies(source, result, data, all: false);

    [UnmanagedCallersOnly]
    private static void OnAllCookies(nint source, nint result, nint data) => FinishCookies(source, result, data, all: true);

    private static void FinishCookies(nint source, nint result, nint data, bool all)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        var tcs = (TaskCompletionSource<IReadOnlyList<PlatformWebCookie>>)handle.Target!;
        handle.Free();
        nint error = 0;
        nint list = all ? webkit_cookie_manager_get_all_cookies_finish(source, result, &error) : webkit_cookie_manager_get_cookies_finish(source, result, &error);
        if (error != 0)
        {
            tcs.SetException(new InvalidOperationException(TakeError(error)));
            return;
        }

        var cookies = new List<PlatformWebCookie>();
        for (nint node = list; node != 0; node = *(nint*)(node + sizeof(nint)))
        {
            nint cookie = *(nint*)node;
            nint expires = soup_cookie_get_expires(cookie);
            cookies.Add(new PlatformWebCookie
            {
                Name = FromUtf8(soup_cookie_get_name(cookie)) ?? "",
                Value = FromUtf8(soup_cookie_get_value(cookie)) ?? "",
                Domain = FromUtf8(soup_cookie_get_domain(cookie)) ?? "",
                Path = FromUtf8(soup_cookie_get_path(cookie)) ?? "/",
                Expires = expires == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(g_date_time_to_unix(expires)).UtcDateTime,
                HttpOnly = soup_cookie_get_http_only(cookie) != 0,
                Secure = soup_cookie_get_secure(cookie) != 0,
                SameSite = soup_cookie_get_same_site_policy(cookie),
            });
            soup_cookie_free(cookie);
        }

        g_list_free(list);
        tcs.SetResult(cookies);
    }

    /// <inheritdoc/>
    public Task SetCookieAsync(PlatformWebCookie cookie)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        GtkThread.Post(() =>
        {
            nint soupCookie = NewSoupCookie(cookie);
            GCHandle handle = GCHandle.Alloc(result);
            webkit_cookie_manager_add_cookie(_cookies, soupCookie, 0, &OnCookieAdded, GCHandle.ToIntPtr(handle));
            soup_cookie_free(soupCookie);
        });
        return result.Task;
    }

    /// <inheritdoc/>
    public Task DeleteCookieAsync(PlatformWebCookie cookie)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        GtkThread.Post(() =>
        {
            nint soupCookie = NewSoupCookie(cookie);
            GCHandle handle = GCHandle.Alloc(result);
            webkit_cookie_manager_delete_cookie(_cookies, soupCookie, 0, &OnCookieDeleted, GCHandle.ToIntPtr(handle));
            soup_cookie_free(soupCookie);
        });
        return result.Task;
    }

    /// <inheritdoc/>
    public Task DeleteAllCookiesAsync()
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        GtkThread.Post(() =>
        {
            GCHandle handle = GCHandle.Alloc(result);

            // WEBKIT_WEBSITE_DATA_COOKIES, every age.
            webkit_website_data_manager_clear(webkit_web_context_get_website_data_manager(_context), 1 << 8, 0, 0, &OnCleared, GCHandle.ToIntPtr(handle));
        });
        return result.Task;
    }

    private static nint NewSoupCookie(PlatformWebCookie cookie)
    {
        fixed (byte* name = Utf8(cookie.Name), value = Utf8(cookie.Value), domain = Utf8(cookie.Domain), path = Utf8(string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path))
        {
            nint soupCookie = soup_cookie_new(name, value, domain, path, -1);
            if (cookie.Expires is DateTime expires)
            {
                nint time = g_date_time_new_from_unix_utc(new DateTimeOffset(DateTime.SpecifyKind(expires.ToUniversalTime(), DateTimeKind.Utc)).ToUnixTimeSeconds());
                soup_cookie_set_expires(soupCookie, time);
                g_date_time_unref(time);
            }

            soup_cookie_set_http_only(soupCookie, cookie.HttpOnly ? 1 : 0);
            soup_cookie_set_secure(soupCookie, cookie.Secure ? 1 : 0);
            soup_cookie_set_same_site_policy(soupCookie, cookie.SameSite);
            return soupCookie;
        }
    }

    [UnmanagedCallersOnly]
    private static void OnCookieAdded(nint source, nint result, nint data)
    {
        nint error = 0;
        webkit_cookie_manager_add_cookie_finish(source, result, &error);
        Complete(data, error);
    }

    [UnmanagedCallersOnly]
    private static void OnCookieDeleted(nint source, nint result, nint data)
    {
        nint error = 0;
        webkit_cookie_manager_delete_cookie_finish(source, result, &error);
        Complete(data, error);
    }

    [UnmanagedCallersOnly]
    private static void OnCleared(nint source, nint result, nint data)
    {
        nint error = 0;
        webkit_website_data_manager_clear_finish(source, result, &error);
        Complete(data, error);
    }

    private static void Complete(nint data, nint error)
    {
        GCHandle handle = GCHandle.FromIntPtr(data);
        var tcs = (TaskCompletionSource<bool>)handle.Target!;
        handle.Free();
        if (error != 0)
        {
            tcs.SetException(new InvalidOperationException(TakeError(error)));
        }
        else
        {
            tcs.SetResult(true);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // The context stays alive while views use it; WebKit contexts are released with the process (registered
        // schemes keep a pointer to this object).
    }
}
