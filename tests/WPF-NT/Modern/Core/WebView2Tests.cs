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
        window.WheelSideways(50, 40, 1);
        DoEvents();
        True(view.Input.Exists(s => s.StartsWith("Wheel 50,40", StringComparison.Ordinal) && s.Contains("wheel=1,0", StringComparison.Ordinal)), string.Join(" | ", view.Input));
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
            throw new TestSkippedException("WebKitGTK or a display is not available");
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
            throw new TestSkippedException("WebKitGTK or a display is not available");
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
            throw new TestSkippedException("WebKitGTK or a display is not available");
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

    // PermissionRequested. The headless engine has no permissions: the client gets the request an engine would hand it.

    private static List<bool?> Ask(CoreWebView2Controller controller, params PlatformWebPermission[] permissions)
    {
        var answers = new List<bool?>();
        PlatformWebPermissions.Ask(ViewOf(controller).Client, permissions, "https://editor.example.com:8443/doc?id=1", false, answers.Add);
        return answers;
    }

    private static void DoneAfter(CoreWebView2Controller controller, List<bool?> answers, params bool?[] expected)
    {
        Pump(() => answers.Count >= expected.Length);
        DoEvents();
        Equal(string.Join(",", expected), string.Join(",", answers));
    }

    [Test]
    public void PermissionRequestedAnswersAPage()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2 core = controller.CoreWebView2;
        DoneAfter(controller, Ask(controller, PlatformWebPermission.ClipboardRead), [null]);

        var state = CoreWebView2PermissionState.Default;
        CoreWebView2PermissionRequestedEventArgs last = null;
        int thread = 0;
        core.PermissionRequested += (_, e) =>
        {
            (last, thread) = (e, System.Environment.CurrentManagedThreadId);
            e.State = state;
        };
        DoneAfter(controller, Ask(controller, PlatformWebPermission.ClipboardRead), [null]);
        Equal("https://editor.example.com:8443/", last.Uri);
        Equal(CoreWebView2PermissionKind.ClipboardRead, last.PermissionKind);
        Equal(System.Environment.CurrentManagedThreadId, thread);
        state = CoreWebView2PermissionState.Allow;
        DoneAfter(controller, Ask(controller, PlatformWebPermission.Microphone), true);
        state = CoreWebView2PermissionState.Deny;
        DoneAfter(controller, Ask(controller, PlatformWebPermission.Camera), false);
        controller.Close();
        state = CoreWebView2PermissionState.Allow;
        last = null;
        DoneAfter(controller, Ask(controller, PlatformWebPermission.Camera), false);
        True(last is null, "a closed view raises nothing");
    }

    [Test]
    public void PermissionForMicrophoneAndCameraNeedsBoth()
    {
        CoreWebView2Controller controller = NewController();
        var allowed = new HashSet<CoreWebView2PermissionKind>();
        controller.CoreWebView2.PermissionRequested += (_, e) => e.State = allowed.Contains(e.PermissionKind) ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        DoneAfter(controller, Ask(controller, PlatformWebPermissions.MicrophoneAndCamera), false);
        allowed.Add(CoreWebView2PermissionKind.Microphone);
        DoneAfter(controller, Ask(controller, PlatformWebPermissions.MicrophoneAndCamera), false);
        allowed.Add(CoreWebView2PermissionKind.Camera);
        DoneAfter(controller, Ask(controller, PlatformWebPermissions.MicrophoneAndCamera), true);
        allowed.Remove(CoreWebView2PermissionKind.Microphone);
        DoneAfter(controller, Ask(controller, PlatformWebPermissions.MicrophoneAndCamera), false);
        controller.Close();
    }

    [Test]
    public void PermissionDeferralAnswersOnceOnTheControllersThread()
    {
        CoreWebView2Controller controller = NewController();
        CoreWebView2PermissionRequestedEventArgs request = null;
        CoreWebView2Deferral deferral = null;
        controller.CoreWebView2.PermissionRequested += (_, e) => (request, deferral) = (e, e.GetDeferral());
        int answeredOn = 0;
        var answers = new List<bool?>();
        PlatformWebPermissions.Ask(ViewOf(controller).Client, [PlatformWebPermission.Microphone], "app://host/x", false, allow =>
        {
            answeredOn = System.Environment.CurrentManagedThreadId;
            answers.Add(allow);
        });
        Pump(() => deferral is not null);
        Equal(0, answers.Count);
        request.State = CoreWebView2PermissionState.Allow;
        var other = new Thread(deferral.Complete);
        other.Start();
        other.Join();
        DoneAfter(controller, answers, true);
        Equal(System.Environment.CurrentManagedThreadId, answeredOn);
        request.State = CoreWebView2PermissionState.Deny;
        deferral.Complete();
        DoneAfter(controller, answers, true);
        controller.Close();
    }

    private const string PermissionPage = """
        <html><body style="margin:0;height:100vh" onclick="run()"><script>
        const calls = {
          clipboard: async () => 'text ' + await navigator.clipboard.readText(),
          microphone: async () => 'tracks ' + (await navigator.mediaDevices.getUserMedia({ audio: true })).getTracks().length,
          camera: async () => 'tracks ' + (await navigator.mediaDevices.getUserMedia({ video: true })).getTracks().length,
          both: async () => 'tracks ' + (await navigator.mediaDevices.getUserMedia({ audio: true, video: true })).getTracks().length };
        async function run() {
          const kind = window.kind;
          try { document.title = kind + ': ' + await calls[kind](); } catch (e) { document.title = kind + ': ' + e.name; }
        }
        document.title = 'ready';
        </script></body></html>
        """;

    [System.Runtime.InteropServices.DllImport("libwebkit2gtk-4.1.so.0")]
    private static extern void webkit_settings_set_enable_mock_capture_devices(nint settings, int enabled);

    [System.Runtime.InteropServices.DllImport("libwebkit2gtk-4.1.so.0")]
    private static extern nint webkit_web_view_get_settings(nint view);

    /// <summary>
    /// A click in a real page asks WebKitGTK for the clipboard, the microphone, the camera or the last two together. The
    /// devices are WebKit's mock ones; the request, its signal and its answer are the real ones.
    /// </summary>
    [Test]
    public void WebKitGtkPermissionsAreAnswered()
    {
        var engine = new WebKitGtkEngine();
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is null || !engine.IsAvailable(out string reason))
        {
            throw new TestSkippedException("WebKitGTK or a display is not available");
        }

        PlatformWeb.Use(engine);
        try
        {
            // (each answer in a view of its own: WebKit keeps the answer about a device for the page)
            foreach (string kind in new[] { "clipboard", "microphone", "camera" })
            {
                string allowed = kind == "clipboard" ? "clipboard: text" : kind + ": tracks 1";
                string denied = kind + ": NotAllowedError";
                Equal(denied, AskPage(kind, null));
                Equal(denied, AskPage(kind, e => e.State = CoreWebView2PermissionState.Deny));
                Equal(denied, AskPage(kind, _ => { }));
                StringAssert(AskPage(kind, e =>
                {
                    Equal("wpfnt-test://host/", e.Uri);
                    Equal(kind == "clipboard" ? CoreWebView2PermissionKind.ClipboardRead : Enum.Parse<CoreWebView2PermissionKind>(kind, true), e.PermissionKind);
                    Equal(kind == "clipboard", e.IsUserInitiated);
                    e.State = CoreWebView2PermissionState.Allow;
                }), allowed);
                StringAssert(AskPage(kind, e =>
                {
                    CoreWebView2Deferral deferral = e.GetDeferral();
                    var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    later.Tick += (_, _) =>
                    {
                        later.Stop();
                        e.State = CoreWebView2PermissionState.Allow;
                        deferral.Complete();
                    };
                    later.Start();
                }), allowed);

                // Closed while the request waits: it is denied, and the late answer touches nothing.
                CoreWebView2PermissionRequestedEventArgs request = null;
                CoreWebView2Deferral open = null;
                (CoreWebView2Controller controller, CoreWebView2 core) = OpenPermissionPage(e => (request, open) = (e, e.GetDeferral()));
                ClickPage(controller, kind);
                Pump(() => open is not null, 20000);
                var view = (WebKitGtkView)controller.View;
                Equal(1, view.PendingPermissions);
                controller.Close();
                Pump(() => view.PendingPermissions == 0);
                request.State = CoreWebView2PermissionState.Allow;
                open.Complete();
                DoEvents();
            }

            Equal("both: tracks 2", AskPage("both", e => e.State = CoreWebView2PermissionState.Allow));
            Equal("both: NotAllowedError", AskPage("both", e => e.State = e.PermissionKind == CoreWebView2PermissionKind.Camera ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny));
            Equal("both: NotAllowedError", AskPage("both", e => e.State = e.PermissionKind == CoreWebView2PermissionKind.Microphone ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny));
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    private static (CoreWebView2Controller Controller, CoreWebView2 Core) OpenPermissionPage(Action<CoreWebView2PermissionRequestedEventArgs> answer)
    {
        CoreWebView2Controller controller = NewController(new List<CoreWebView2CustomSchemeRegistration> { new("wpfnt-test") { TreatAsSecure = true, HasAuthorityComponent = true } });
        CoreWebView2 core = controller.CoreWebView2;
        controller.SetPlacement(0, 0, 320, 200, 1);
        nint view = ((WebKitGtkView)controller.View).WebView;
        GtkThread.Invoke(() =>
        {
            webkit_settings_set_enable_mock_capture_devices(webkit_web_view_get_settings(view), 1);
            return true;
        });
        core.AddWebResourceRequestedFilter("wpfnt-test://*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(Encoding.UTF8.GetBytes(PermissionPage)), 200, "OK", "Content-Type: text/html");
        if (answer is not null)
        {
            core.PermissionRequested += (_, e) => answer(e);
        }

        core.Navigate("wpfnt-test://host/page.html");
        Pump(() => core.DocumentTitle == "ready", 20000);
        return (controller, core);
    }

    private static void ClickPage(CoreWebView2Controller controller, string kind)
    {
        Await(controller.CoreWebView2.ExecuteScriptAsync($"window.kind = '{kind}'; document.title = 'asking'"));
        Pump(() => controller.CoreWebView2.DocumentTitle == "asking");
        foreach (PlatformWebPointerKind pointer in new[] { PlatformWebPointerKind.Move, PlatformWebPointerKind.Down, PlatformWebPointerKind.Up })
        {
            controller.View.SendPointer(new PlatformWebPointerEvent(pointer, 100, 100, pointer == PlatformWebPointerKind.Move ? 0 : 1, 1, 0, 0, PlatformWebModifiers.None));
        }
    }

    /// <summary>What the page got.</summary>
    private static string AskPage(string kind, Action<CoreWebView2PermissionRequestedEventArgs> answer)
    {
        (CoreWebView2Controller controller, CoreWebView2 core) = OpenPermissionPage(answer);
        ClickPage(controller, kind);
        Pump(() => core.DocumentTitle != "asking", 20000);
        string title = core.DocumentTitle;
        controller.Close();
        return title;
    }

    private static void StringAssert(string actual, string expectedPart)
        => True(actual is not null && actual.Contains(expectedPart, StringComparison.Ordinal), $"'{actual}' contains '{expectedPart}'");

    private static void False(bool condition, string message = "expected false") => True(!condition, message);
}
