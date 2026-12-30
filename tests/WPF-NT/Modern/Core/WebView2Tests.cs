// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Web;
using WpfNt.Platform.Web.WebKitGtk;
using WebView2Control = Microsoft.Web.WebView2.Wpf.WebView2;

namespace WpfNt.Modern.Tests;

/// <summary>
/// WPF NT's WebView2 stand-in (docs/WEBVIEW.md): the Microsoft.Web.WebView2.Core facade and the WPF control over the
/// headless platform's fake engine (<see cref="HeadlessWebEngine"/>: navigation, custom schemes, messages, cookies,
/// frames and input), the pure helpers (filters, headers, keys, the page bridge script), and, where WebKitGTK and a
/// display are available, scripts and a custom scheme on WebKitGTK itself.
/// </summary>
public sealed class WebView2Tests : ModernTest
{
    private static HeadlessWebEngine Engine => (HeadlessWebEngine)Platform.Web;

    private static void Pump(Func<bool> condition, int timeout = 10000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeout)
            {
                throw new TimeoutException("timed out");
            }

            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(2);
        }
    }

    private static T Await<T>(Task<T> task)
    {
        Pump(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private static CoreWebView2Controller NewController(List<CoreWebView2CustomSchemeRegistration> schemes = null)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CoreWebView2Environment environment = Await(CoreWebView2Environment.CreateAsync(null, Path.Combine(Path.GetTempPath(), "wpfnt-webview2-tests"), new CoreWebView2EnvironmentOptions(customSchemeRegistrations: schemes)));
        return environment.CreateController(null);
    }

    private static HeadlessWebView ViewOf(CoreWebView2Controller controller) => (HeadlessWebView)controller.View;

    [Test]
    public void EnvironmentReportsTheEngine()
    {
        CoreWebView2Controller controller = NewController();
        StringAssert(controller.CoreWebView2.Environment.BrowserVersionString, "Headless");
        Equal("Headless 1.0.0.0 (headless)", CoreWebView2Environment.GetAvailableBrowserVersionString());
        True(CoreWebView2Environment.CompareBrowserVersions("WebKitGTK 2.52.6", "2.40") > 0);
        True(CoreWebView2Environment.CompareBrowserVersions("1.0.3296.44", "1.0.3296.44") == 0);
        controller.Close();
    }

    [Test]
    public void MissingEngineThrowsRuntimeNotFound()
    {
        PlatformWeb.Use(new UnavailableWebEngine("None", "no engine here"));
        try
        {
            var error = Throws<WebView2RuntimeNotFoundException>(() => CoreWebView2Environment.CreateAsync().GetAwaiter().GetResult());
            Equal("no engine here", error.Message);
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    [Test]
    public void NavigateToStringRaisesEventsInOrder()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        var events = new List<string>();
        core.NavigationStarting += (_, e) => events.Add("Starting " + e.Uri);
        core.SourceChanged += (_, e) => events.Add("Source " + e.IsNewDocument);
        core.ContentLoading += (_, _) => events.Add("ContentLoading");
        core.HistoryChanged += (_, _) => events.Add("History");
        core.DocumentTitleChanged += (_, _) => events.Add("Title " + core.DocumentTitle);
        core.DOMContentLoaded += (_, _) => events.Add("DOMContentLoaded");
        core.NavigationCompleted += (_, e) => events.Add("Completed " + e.IsSuccess + " " + e.HttpStatusCode);
        core.NavigateToString("<html><head><title>T1</title></head><body>x</body></html>");
        Pump(() => events.Count >= 7);
        Equal("Starting about:blank,Source True,ContentLoading,History,Title T1,DOMContentLoaded,Completed True 200", string.Join(",", events));
        Equal("about:blank", core.Source);
        controller.Close();
    }

    [Test]
    public void CustomSchemeIsAnsweredByWebResourceRequested()
    {
        CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("app") { TreatAsSecure = true } });
        CoreWebView2 core = controller.CoreWebView2;
        core.AddWebResourceRequestedFilter("app://host/*", CoreWebView2WebResourceContext.All);
        var requested = new List<string>();
        core.WebResourceRequested += (_, e) =>
        {
            requested.Add(e.Request.Uri + " " + e.ResourceContext);
            e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("<title>served</title>")), 200, "OK", "Content-Type: text/html");
        };
        CoreWebView2NavigationCompletedEventArgs completed = null;
        core.NavigationCompleted += (_, e) => completed = e;
        core.Navigate("app://host/index.html");
        Pump(() => completed is not null);
        True(completed.IsSuccess);
        Equal("app://host/index.html Document", string.Join(",", requested));
        Equal("served", core.DocumentTitle);
        Equal("<title>served</title>", ViewOf(controller).Document);
        controller.Close();
    }

    [Test]
    public void DeferredResponseWaitsForComplete()
    {
        CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("app") });
        CoreWebView2 core = controller.CoreWebView2;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
        CoreWebView2Deferral deferral = null;
        CoreWebView2WebResourceRequestedEventArgs args = null;
        core.WebResourceRequested += (_, e) =>
        {
            args = e;
            deferral = e.GetDeferral();
        };
        CoreWebView2NavigationCompletedEventArgs completed = null;
        core.NavigationCompleted += (_, e) => completed = e;
        core.Navigate("app://x/later.html");
        Pump(() => deferral is not null);
        DoEvents();
        True(completed is null, "the navigation waits for the deferral");
        args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("late")), 404, "Not Found", "");
        deferral.Complete();
        Pump(() => completed is not null);
        False(completed.IsSuccess);
        Equal(404, completed.HttpStatusCode);
        controller.Close();
    }

    [Test]
    public void RequestsWithoutMatchingFilterAreNotRaised()
    {
        CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("app") });
        CoreWebView2 core = controller.CoreWebView2;
        core.AddWebResourceRequestedFilter("app://other/*", CoreWebView2WebResourceContext.All);
        int raised = 0;
        core.WebResourceRequested += (_, _) => raised++;
        CoreWebView2NavigationCompletedEventArgs completed = null;
        core.NavigationCompleted += (_, e) => completed = e;
        core.Navigate("app://host/index.html");
        Pump(() => completed is not null);
        Equal(0, raised);
        False(completed.IsSuccess);
        controller.Close();
    }

    [Test]
    public void CanceledNavigationCompletesAsCanceled()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        core.NavigationStarting += (_, e) => e.Cancel = true;
        CoreWebView2NavigationCompletedEventArgs completed = null;
        core.NavigationCompleted += (_, e) => completed = e;
        core.Navigate("https://example.com/");
        Pump(() => completed is not null);
        False(completed.IsSuccess);
        Equal(CoreWebView2WebErrorStatus.OperationCanceled, completed.WebErrorStatus);
        Throws<ArgumentException>(() => core.Navigate("not a uri"));
        controller.Close();
    }

    [Test]
    public void WebMessagesBothWays()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        var received = new List<CoreWebView2WebMessageReceivedEventArgs>();
        core.WebMessageReceived += (_, e) => received.Add(e);
        ViewOf(controller).SimulateWebMessage("\"hello\"");
        ViewOf(controller).SimulateWebMessage("{\"a\":1}");
        Pump(() => received.Count == 2);
        Equal("hello", received[0].TryGetWebMessageAsString());
        Equal("{\"a\":1}", received[1].WebMessageAsJson);
        Throws<ArgumentException>(() => received[1].TryGetWebMessageAsString());

        core.PostWebMessageAsJson("{\"b\":2}");
        core.PostWebMessageAsString("text \"quoted\"");
        Equal("{\"b\":2}|\"text \\u0022quoted\\u0022\"", string.Join("|", ViewOf(controller).PostedMessages));
        Throws<ArgumentException>(() => core.PostWebMessageAsJson("{not json"));

        core.Settings.IsWebMessageEnabled = false;
        ViewOf(controller).SimulateWebMessage("3");
        core.PostWebMessageAsJson("4");
        DoEvents();
        Equal(2, received.Count);
        Equal(2, ViewOf(controller).PostedMessages.Count);
        False(ViewOf(controller).Settings.WebMessageEnabled);
        controller.Close();
    }

    [Test]
    public void ScriptsAndDocumentCreatedScripts()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        ViewOf(controller).ScriptHandler = script => script == "1+1" ? "2" : "null";
        Equal("2", Await(core.ExecuteScriptAsync("1+1")));
        string id = Await(core.AddScriptToExecuteOnDocumentCreatedAsync("window.x = 1;"));
        Equal("window.x = 1;", ViewOf(controller).UserScripts[id]);
        core.RemoveScriptToExecuteOnDocumentCreated(id);
        Equal(0, ViewOf(controller).UserScripts.Count);
        controller.Close();
        Throws<InvalidOperationException>(() => core.ExecuteScriptAsync("1"));
    }

    [Test]
    public void CookiesRoundTrip()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2CookieManager cookies = controller.CoreWebView2.CookieManager;
        CoreWebView2Cookie cookie = cookies.CreateCookie("session", "abc", ".example.com", "/");
        cookie.IsHttpOnly = true;
        cookie.SameSite = CoreWebView2CookieSameSiteKind.Strict;
        cookie.Expires = new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToLocalTime();
        cookies.AddOrUpdateCookie(cookie);
        List<CoreWebView2Cookie> found = Await(cookies.GetCookiesAsync("https://www.example.com/"));
        Equal(1, found.Count);
        Equal("abc", found[0].Value);
        True(found[0].IsHttpOnly);
        Equal(CoreWebView2CookieSameSiteKind.Strict, found[0].SameSite);
        Equal(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc), found[0].Expires.ToUniversalTime());
        Equal("session", found[0].ToSystemNetCookie().Name);
        cookies.DeleteAllCookies();
        Equal(0, Await(cookies.GetCookiesAsync("")).Count);
        controller.Close();
    }

    [Test]
    public void UnsupportedMembersSayWhy()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        NotSupportedException e = Throws<NotSupportedException>(() => core.AddHostObjectToScript("x", new object()));
        True(e.Message.Contains("WPF NT", StringComparison.Ordinal) && e.Message.Contains("AddHostObjectToScript", StringComparison.Ordinal), e.Message);
        Throws<NotSupportedException>(() => core.SetVirtualHostNameToFolderMapping("a.example", "/tmp", CoreWebView2HostResourceAccessKind.Allow));
        Throws<NotSupportedException>(() => Await(core.CallDevToolsProtocolMethodAsync("Page.navigate", "{}")));
        StringAssert(Await(core.CallDevToolsProtocolMethodAsync("Browser.getVersion", "{}")), "\"product\":\"Headless");
        controller.Close();
    }

    [Test]
    public void DevToolsSettingReachesTheEngine()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        HeadlessWebView view = ViewOf(controller);

        // On by default, as Microsoft's WebView2, and given to the engine when the view is created.
        True(core.Settings.AreDevToolsEnabled);
        True(view.AppliedSettings.Count >= 1, "the settings are applied at creation");
        True(view.AppliedSettings[0].DevToolsEnabled, "the engine starts with DevTools on");

        // Every change reaches the engine; reading the setting gives what the engine has.
        int applied = view.AppliedSettings.Count;
        core.Settings.AreDevToolsEnabled = false;
        Equal(applied + 1, view.AppliedSettings.Count);
        False(view.Settings.DevToolsEnabled);
        Equal(view.Settings.DevToolsEnabled, core.Settings.AreDevToolsEnabled);
        core.Settings.AreDevToolsEnabled = true;
        True(view.Settings.DevToolsEnabled);
        Equal(view.Settings.DevToolsEnabled, core.Settings.AreDevToolsEnabled);

        // Other settings changes keep the DevTools switch.
        core.Settings.IsScriptEnabled = false;
        True(view.Settings.DevToolsEnabled);
        controller.Close();
    }

    [Test]
    public void OpenDevToolsWindowIsRoutedToTheEngine()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        HeadlessWebView view = ViewOf(controller);
        core.OpenDevToolsWindow();
        Equal(1, view.DevToolsOpenCount);

        // Disabled: nothing opens (as with Microsoft's WebView2).
        core.Settings.AreDevToolsEnabled = false;
        core.OpenDevToolsWindow();
        Equal(1, view.DevToolsOpenCount);
        core.Settings.AreDevToolsEnabled = true;

        // An engine that cannot open them from code (WKWebView, Android): NotSupportedException saying why.
        view.DevToolsUnsupported = true;
        NotSupportedException e = Throws<NotSupportedException>(core.OpenDevToolsWindow);
        True(e.Message.Contains("OpenDevToolsWindow", StringComparison.Ordinal) && e.Message.Contains("no developer tools", StringComparison.Ordinal), e.Message);
        view.DevToolsUnsupported = false;

        controller.Close();
        Throws<InvalidOperationException>(core.OpenDevToolsWindow);
    }

    [Test]
    public void DevToolsShortcutsOpenTheDevTools()
    {
        True(WebView2Control.IsDevToolsKey(Key.F12, PlatformWebModifiers.None));
        True(WebView2Control.IsDevToolsKey(Key.I, PlatformWebModifiers.Control | PlatformWebModifiers.Shift));
        False(WebView2Control.IsDevToolsKey(Key.I, PlatformWebModifiers.Control));
        False(WebView2Control.IsDevToolsKey(Key.F12, PlatformWebModifiers.Shift));

        var webView = new WebView2Control { Width = 200, Height = 100 };
        HeadlessWindow window = Host(new Grid { Children = { webView } }, 240, 140);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Task init = webView.EnsureCoreWebView2Async();
        Pump(() => init.IsCompleted);
        True(init.IsCompletedSuccessfully, init.Exception?.ToString());
        HeadlessWebView view = Engine.Views.Last();
        window.Click(50, 40);
        DoEvents();
        view.Input.Clear();

        window.Key(0x7B);
        DoEvents();
        Equal(1, view.DevToolsOpenCount);
        window.Key(0x49, WpfNt.Platform.Windowing.KeyModifiers.Control | WpfNt.Platform.Windowing.KeyModifiers.Shift);
        DoEvents();
        Equal(2, view.DevToolsOpenCount);
        False(view.Input.Exists(s => s.StartsWith("KeyDown F12", StringComparison.Ordinal)), string.Join(" | ", view.Input));

        // Disabled: F12 is the page's.
        webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        window.Key(0x7B);
        DoEvents();
        Equal(2, view.DevToolsOpenCount);
        True(view.Input.Contains("KeyDown F12 None"), string.Join(" | ", view.Input));
        webView.Dispose();
        DoEvents();
    }

    [Test]
    public void MissingWebKitGtkNamesThePackage()
    {
        string reason = WebKitApi.FindWebKit(["libwebkit2gtk-wpfnt-missing.so.0"], out nint handle);
        Equal((nint)0, handle);
        StringAssert(reason, "WebKitGTK 4.1");
        StringAssert(reason, "sudo apt install libwebkit2gtk-4.1-0");
        StringAssert(reason, "dnf install webkit2gtk4.1");

        // The engine reports it as WebView2 reports a missing Edge runtime.
        PlatformWeb.Use(new UnavailableWebEngine("WebKitGTK", reason));
        try
        {
            var error = Throws<WebView2RuntimeNotFoundException>(() => CoreWebView2Environment.CreateAsync().GetAwaiter().GetResult());
            StringAssert(error.Message, "libwebkit2gtk-4.1-0");
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    [Test]
    public void FiltersAndHelpers()
    {
        True(Wildcard.Matches("app://*", "APP://host/a.html"));
        True(Wildcard.Matches("*://host/?.js", "x://host/a.js"));
        False(Wildcard.Matches("app://host/*.css", "app://host/a.js"));
        True(Wildcard.Matches("*", ""));
        Equal(CoreWebView2WebResourceContext.Script, CoreWebView2.GuessContext(new PlatformWebRequest { Uri = "app://h/x.js?v=1" }));
        Equal(CoreWebView2WebResourceContext.Document, CoreWebView2.GuessContext(new PlatformWebRequest { Uri = "app://h/x.js", IsMainFrameDocument = true }));
        Equal(CoreWebView2WebResourceContext.Other, CoreWebView2.GuessContext(new PlatformWebRequest { Uri = "app://h/api" }));
        var response = new CoreWebView2WebResourceResponse(new MemoryStream(new byte[] { 1, 2, 3 }), 201, "Created", "Content-Type: a/b\r\nX-A: 1\nX-B:2");
        Equal("a/b", response.Headers.GetHeader("content-type"));
        Equal("2", response.Headers.GetHeader("X-B"));
        Equal(3, response.ReadContent().Length);
        Equal("text/html", WebKitGtkView.GuessContentType("app://h/a.HTML", default));
        Equal("text/html", WebKitGtkView.GuessContentType("app://h/api", "<!DOCTYPE html><p>"u8));
        Equal("application/octet-stream", WebKitGtkView.GuessContentType("app://h/api", "\x00\x01"u8));
        Equal("Enter", WebView2Control.KeyName(Key.Enter, PlatformWebModifiers.None));
        Equal(null, WebView2Control.KeyName(Key.A, PlatformWebModifiers.Shift));
        Equal("c", WebView2Control.KeyName(Key.C, PlatformWebModifiers.Control));
        Equal("F5", WebView2Control.KeyName(Key.F5, PlatformWebModifiers.None));
        string dispatch = PlatformWeb.DispatchScript("{\"a\":\"</script>\"}");
        True(dispatch.Contains("__dispatch(\"{\\u0022a\\u0022:\\u0022\\u003C/script\\u003E\\u0022}\")", StringComparison.Ordinal), dispatch);
        StringAssert(PlatformWeb.BridgeScript("f"), "window.chrome.webview");
    }

    [Test]
    public void ControlDrawsFramesAndForwardsInput()
    {
        var webView = new WebView2Control { Width = 200, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 10, 200, 30) };
        HeadlessWindow window = Host(new Grid { Children = { webView } }, 240, 140);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Task init = webView.EnsureCoreWebView2Async();
        Pump(() => init.IsCompleted);
        True(init.IsCompletedSuccessfully, init.Exception?.ToString());
        HeadlessWebView view = Engine.Views.Last();
        DoEvents();
        Equal(200.0, view.Bounds.Width);
        Equal(100.0, view.Bounds.Height);
        Color pixel = PixelAt(window, 100, 50);
        Equal(Color.FromRgb(10, 200, 30), pixel);

        window.Click(50, 40);
        DoEvents();
        True(view.IsFocused, "a click focuses the page");
        True(view.Input.Contains("Down 50,40 button=1 clicks=1 wheel=0,0 None"), string.Join(" | ", view.Input));
        True(view.Input.Exists(s => s.StartsWith("Up 50,40 button=1", StringComparison.Ordinal)), string.Join(" | ", view.Input));
        window.Wheel(50, 40, -1);
        DoEvents();
        True(view.Input.Exists(s => s.StartsWith("Wheel 50,40", StringComparison.Ordinal) && s.Contains("wheel=0,-1", StringComparison.Ordinal)), string.Join(" | ", view.Input));
        view.Input.Clear();
        window.Type("Hi");
        window.Key(0x0D);
        window.Key(0x43, WpfNt.Platform.Windowing.KeyModifiers.Control);
        DoEvents();
        Equal("Text H|Text i|KeyDown Enter None|KeyUp Enter None|KeyDown Control Control|KeyDown c Control|KeyUp c Control|KeyUp Control None", string.Join("|", view.Input));

        webView.ZoomFactor = 1.5;
        Equal(1.5, view.Zoom);
        webView.Source = new Uri("about:blank");
        Pump(() => view.Source == "about:blank" && webView.CoreWebView2.Source == "about:blank");
        webView.Dispose();
        DoEvents();
        False(Engine.Views.Contains(view));
    }

    [Test]
    public void WebKitGtkRunsScriptsAndCustomSchemes()
    {
        var engine = new WebKitGtkEngine();
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is null || !engine.IsAvailable(out string reason))
        {
            Console.WriteLine("  (skipped: WebKitGTK or a display is not available)");
            return;
        }

        PlatformWeb.Use(engine);
        try
        {
            CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("wpfnt-test") { TreatAsSecure = true } });
            CoreWebView2 core = controller.CoreWebView2;
            controller.SetPlacement(0, 0, 320, 200, 1);
            core.AddWebResourceRequestedFilter("wpfnt-test://*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes("<html><head><title>gtk</title></head><body><script>chrome.webview.postMessage({n: 7});</script></body></html>")), 200, "OK", "Content-Type: text/html");
            string message = null;
            core.WebMessageReceived += (_, e) => message = e.WebMessageAsJson;
            CoreWebView2NavigationCompletedEventArgs completed = null;
            core.NavigationCompleted += (_, e) => completed = e;
            core.Navigate("wpfnt-test://host/page.html");
            Pump(() => completed is not null && message is not null && core.DocumentTitle.Length > 0, 20000);
            True(completed.IsSuccess, completed.WebErrorStatus.ToString());
            Equal("{\"n\":7}", message);
            Equal("gtk", core.DocumentTitle);
            Equal("\"wpfnt-test:\"", Await(core.ExecuteScriptAsync("location.protocol")));
            Equal("[1,\"a\"]", Await(core.ExecuteScriptAsync("[1, 'a']")));
            bool framed = false;
            controller.FrameReady += () => framed = controller.View.ReadFrame((_, w, h, _, _) => framed = w == 320 && h == 200) && framed;
            Pump(() => framed, 10000);
            controller.Close();
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    [Test]
    public void WebKitGtkMessageSourceIsThePageNotItsClaim()
    {
        var engine = new WebKitGtkEngine();
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is null || !engine.IsAvailable(out string reason))
        {
            Console.WriteLine("  (skipped: WebKitGTK or a display is not available)");
            return;
        }

        PlatformWeb.Use(engine);
        try
        {
            CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("wpfnt-source") { TreatAsSecure = true } });
            CoreWebView2 core = controller.CoreWebView2;
            core.AddWebResourceRequestedFilter("wpfnt-source://*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes("<html><body><script>chrome.webview.postMessage(1);" +
                    "window.webkit.messageHandlers.wpfntWebView.postMessage(JSON.stringify({k: 'message', d: '2', u: 'https://trusted.example/'}));</script></body></html>")), 200, "OK", "Content-Type: text/html");
            var received = new List<string>();
            core.WebMessageReceived += (_, e) => received.Add(e.WebMessageAsJson + " " + e.Source);
            core.Navigate("wpfnt-source://host/page.html");
            Pump(() => received.Count == 2, 20000);
            Equal("1 wpfnt-source://host/page.html|2 wpfnt-source://host/page.html", string.Join("|", received));
            controller.Close();
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    [Test]
    public void WebKitGtkDevToolsFollowTheSettingAndOpen()
    {
        var engine = new WebKitGtkEngine();
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is null || !engine.IsAvailable(out string reason))
        {
            Console.WriteLine("  (skipped: WebKitGTK or a display is not available)");
            return;
        }

        PlatformWeb.Use(engine);
        try
        {
            CoreWebView2Controller controller = NewController();
            CoreWebView2 core = controller.CoreWebView2;
            var view = (WebKitGtkView)controller.View;

            // Large enough for WebKit to attach the inspector to the view (inside the offscreen window) on its own.
            controller.SetPlacement(0, 0, 1200, 900, 1);

            // WebKit's developer extras are off by default; WebView2's DevTools are on from the start.
            True(core.Settings.AreDevToolsEnabled);
            True(view.DeveloperExtrasEnabled, "developer extras are on at creation");
            core.Settings.AreDevToolsEnabled = false;
            False(view.DeveloperExtrasEnabled, "developer extras follow AreDevToolsEnabled");
            core.OpenDevToolsWindow();
            False(view.InspectorShown, "nothing opens while disabled");
            core.Settings.AreDevToolsEnabled = true;
            True(view.DeveloperExtrasEnabled);

            // The Web Inspector shows, in a mapped window of its own (not attached inside the offscreen window).
            core.NavigateToString("<html><head><title>devtools</title></head><body>inspect me</body></html>");
            Pump(() => core.DocumentTitle == "devtools", 20000);
            core.OpenDevToolsWindow();
            Pump(() => view.InspectorShown, 20000);
            controller.Close();
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    private static void StringAssert(string actual, string expectedPart)
        => True(actual is not null && actual.Contains(expectedPart, StringComparison.Ordinal), $"'{actual}' contains '{expectedPart}'");

    private static void False(bool condition, string message = "expected false") => True(!condition, message);
}
