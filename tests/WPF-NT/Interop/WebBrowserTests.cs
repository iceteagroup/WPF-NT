// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Web;
using WpfNt.Platform.Web.WebKitGtk;
using WpfNt.Platform.Windowing;
using WF = System.Windows.Forms;

namespace WpfNt.Modern.Tests;

/// <summary>
/// winforms-nt's <c>WebBrowser</c> on the bridge: its web view is WPF NT's web engine
/// (<c>BridgePlatform.CreateWebView</c>, Microsoft.Web.WebView2.WinForms' <c>WinFormsNtWebViews</c>; here the headless
/// platform's engine). Without it the control painted "Web content is not available on this platform", which is what
/// LINQPad's results panel (a <c>WebBrowser</c> in a <see cref="WindowsFormsHost"/>) showed.
/// </summary>
public sealed class WebBrowserTests : ModernTest
{
    static WebBrowserTests() => WindowsFormsHost.EnableWindowsFormsInterop();

    [Test]
    public void WebBrowser_InWindowsFormsHost_LoadsDocumentsWithWpfNtEngine()
    {
        var browser = new WF.WebBrowser();
        var completed = new List<string>();
        browser.DocumentCompleted += (_, e) => completed.Add(e.Url?.ToString());
        var host = new WindowsFormsHost { Child = browser, Width = 320, Height = 200 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 400, 260, padding: new Thickness(20));

        browser.DocumentText = "<html><head><title>Results</title></head><body><p>8 rows</p></body></html>";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (browser.DocumentTitle != "Results" && watch.ElapsedMilliseconds < 5000)
        {
            DoEvents(20);
        }

        Equal("Results", browser.DocumentTitle);
        True(completed.Count > 0, "DocumentCompleted was raised");
        Equal(WF.WebBrowserReadyState.Complete, browser.ReadyState);

        // The control has an engine view: it does not paint winforms-nt's placeholder for platforms without one.
        object site = typeof(WF.WebBrowser).GetProperty("NTHasNoEngine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(browser);
        True(site is null or false, "the WebBrowser has a web view");
        _ = window;
    }
    /// <summary>
    /// The developer tools of a winforms-nt web view (<c>IPlatformWebView.DevToolsEnabled</c>, <c>OpenDevTools</c>):
    /// WPF NT's engine settings (<c>CoreWebView2Settings.AreDevToolsEnabled</c>, true by default) and
    /// <c>CoreWebView2.OpenDevToolsWindow</c>, and F12 / Ctrl+Shift+I in the control open them (docs/WEBVIEW.md,
    /// "Developer tools"). The interface's defaults read false and opened nothing.
    /// </summary>
    [Test]
    public void WebBrowser_DevTools_ReachTheEngine()
    {
        var browser = new WF.WebBrowser();
        var host = new WindowsFormsHost { Child = browser, Width = 320, Height = 200 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 400, 260, padding: new Thickness(20));
        browser.DocumentText = "<html><head><title>Inspect</title></head><body><p>page</p></body></html>";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (browser.DocumentTitle != "Inspect" && watch.ElapsedMilliseconds < 5000)
        {
            DoEvents(20);
        }

        Equal("Inspect", browser.DocumentTitle);
        WF.Platform.IPlatformWebView view = ViewOf(browser);
        True(view is not null, "the WebBrowser has a web view");
        HeadlessWebView engine = ((HeadlessWebEngine)Platform.Web).Views.Last();

        // On by default, as in WPF NT's WebView2, and given to the engine.
        True(view.DevToolsEnabled, "DevToolsEnabled is true by default");
        True(engine.Settings.DevToolsEnabled, "the engine has the developer tools on");

        // The setting reaches the core's settings and the engine.
        view.DevToolsEnabled = false;
        True(!view.DevToolsEnabled, "DevToolsEnabled is false");
        True(!engine.Settings.DevToolsEnabled, "the engine has the developer tools off");
        view.OpenDevTools();
        Equal(0, engine.DevToolsOpenCount);
        view.DevToolsEnabled = true;
        True(engine.Settings.DevToolsEnabled);

        // OpenDevTools reaches the engine.
        view.OpenDevTools();
        Equal(1, engine.DevToolsOpenCount);

        // An engine that cannot open them from code: nothing happens (the interface's contract), no exception.
        engine.DevToolsUnsupported = true;
        view.OpenDevTools();
        Equal(1, engine.DevToolsOpenCount);
        engine.DevToolsUnsupported = false;

        // F12 and Ctrl+Shift+I in the control (winforms-nt forwards its keys to the view) open them; the page gets
        // neither. Disabled, F12 is the page's.
        Point p = PointIn(host, new Point(100, 60));
        window.Click(p.X, p.Y);
        DoEvents();
        engine.Input.Clear();
        window.Key(0x7B);
        DoEvents();
        Equal(2, engine.DevToolsOpenCount);
        window.Key(0x49, KeyModifiers.Control | KeyModifiers.Shift);
        DoEvents();
        Equal(3, engine.DevToolsOpenCount);
        True(!engine.Input.Exists(s => s.Contains("F12", StringComparison.Ordinal)), string.Join(" | ", engine.Input));
        view.DevToolsEnabled = false;
        window.Key(0x7B);
        DoEvents();
        Equal(3, engine.DevToolsOpenCount);
        True(engine.Input.Exists(s => s.StartsWith("KeyDown F12", StringComparison.Ordinal)), string.Join(" | ", engine.Input));
        view.DevToolsEnabled = true;

        // After the control is disposed: off, and opening does nothing.
        browser.Dispose();
        DoEvents();
        True(!view.DevToolsEnabled, "DevToolsEnabled is false");
        view.OpenDevTools();
        Equal(3, engine.DevToolsOpenCount);
    }

    /// <summary>
    /// The same on WebKitGTK (Linux, with a display): the developer extras follow <c>DevToolsEnabled</c>, and F12 in the
    /// control shows WebKit's Web Inspector in a mapped window of its own.
    /// </summary>
    [Test]
    public void WebBrowser_WebKitGtk_F12ShowsTheInspector()
    {
        var engine = new WebKitGtkEngine();
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DISPLAY") is null || !engine.IsAvailable(out _))
        {
            Console.WriteLine("  (skipped: WebKitGTK or a display is not available)");
            return;
        }

        PlatformWeb.Use(engine);
        try
        {
            var browser = new WF.WebBrowser();
            var host = new WindowsFormsHost { Child = browser, Width = 1100, Height = 800 };
            HeadlessWindow window = Host(new StackPanel { Children = { host } }, 1140, 840, padding: new Thickness(20));
            browser.DocumentText = "<html><head><title>gtk inspect</title></head><body><p>inspect me</p></body></html>";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (browser.DocumentTitle != "gtk inspect" && watch.ElapsedMilliseconds < 20000)
            {
                DoEvents(20);
            }

            Equal("gtk inspect", browser.DocumentTitle);
            WF.Platform.IPlatformWebView view = ViewOf(browser);
            object gtkView = EngineViewOf(view);
            Equal("WebKitGtkView", gtkView?.GetType().Name);
            bool Internal(string name) => (bool)gtkView.GetType().GetProperty(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(gtkView);

            True(view.DevToolsEnabled, "DevToolsEnabled is true by default");
            True(Internal("DeveloperExtrasEnabled"), "WebKit's developer extras are on");
            view.DevToolsEnabled = false;
            True(!Internal("DeveloperExtrasEnabled"), "the developer extras follow DevToolsEnabled");
            view.OpenDevTools();
            DoEvents(200);
            True(!Internal("InspectorShown"), "nothing opens while disabled");
            view.DevToolsEnabled = true;

            Point p = PointIn(host, new Point(100, 60));
            window.Click(p.X, p.Y);
            DoEvents();
            window.Key(0x7B);
            watch.Restart();
            while (!Internal("InspectorShown") && watch.ElapsedMilliseconds < 20000)
            {
                DoEvents(50);
            }

            True(Internal("InspectorShown"), "F12 shows the Web Inspector in a mapped window of its own");
            browser.Dispose();
            DoEvents();
        }
        finally
        {
            PlatformWeb.Use(null);
        }
    }

    private static object EngineViewOf(WF.Platform.IPlatformWebView view)
    {
        const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        object controller = view?.GetType().GetField("_controller", Instance)?.GetValue(view);
        return controller?.GetType().GetProperty("View", Instance)?.GetValue(controller);
    }

    private static WF.Platform.IPlatformWebView ViewOf(WF.WebBrowser browser)
    {
        const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        object site = typeof(WF.WebBrowser).GetField("_siteField", Instance)?.GetValue(browser);
        return site?.GetType().GetProperty("View", Instance)?.GetValue(site) as WF.Platform.IPlatformWebView;
    }
}
