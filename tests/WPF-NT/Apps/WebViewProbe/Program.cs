// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WebViewProbe;

/// <summary>
/// Exercises WPF NT's WebView2 control on the platform's web engine (see the project file). Each check prints
/// CHECK name=ok|FAIL detail; the run ends with RESULT=PASS or RESULT=FAIL.
/// </summary>
public static class Program
{
    private const string Scheme = "wpfnt-probe";

    private static readonly List<string> s_events = new();
    private static int s_failures;
    private static TextBlock? s_status;

    [STAThread]
    public static int Main(string[] args)
    {
        string output = Directory.GetCurrentDirectory();
        double hold = 0;
        bool input = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--out":
                    output = args[++i];
                    break;
                case "--hold":
                    hold = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--input":
                    input = true;
                    break;
            }
        }

        Directory.CreateDirectory(output);
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var webView = new WebView2 { Width = 760, Height = 420, DefaultBackgroundColor = System.Drawing.Color.LightYellow };
        s_status = new TextBlock { Margin = new Thickness(0, 8, 0, 0), FontSize = 14, Text = "Starting" };
        var header = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Text = "WPF NT WebView2 probe", Margin = new Thickness(0, 0, 0, 8) };
        var root = new StackPanel { Margin = new Thickness(16), Children = { header, new Border { BorderBrush = Brushes.SteelBlue, BorderThickness = new Thickness(2), Child = webView, HorizontalAlignment = HorizontalAlignment.Left }, s_status } };
        var window = new Window { Title = "WPF NT WebViewProbe", Width = 820, Height = 560, Background = Brushes.White, Content = root, Left = 40, Top = 40 };
        int exitCode = 1;
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60 + hold) };
        watchdog.Tick += (_, _) =>
        {
            Console.WriteLine("RESULT=FAIL (timeout) events=" + string.Join(",", s_events));
            window.Close();
        };
        window.Loaded += async (_, _) =>
        {
            try
            {
                await RunAsync(window, root, webView, output, input);
                exitCode = s_failures == 0 ? 0 : 1;
            }
            catch (Exception e)
            {
                Console.WriteLine("ERROR=" + e);
                exitCode = 1;
            }

            Console.WriteLine("RESULT=" + (exitCode == 0 ? "PASS" : "FAIL"));
            Status(exitCode == 0 ? "All checks passed" : $"{s_failures} checks failed");
            await Task.Delay(TimeSpan.FromSeconds(hold));
            window.Close();
        };
        watchdog.Start();
        app.Run(window);
        return exitCode;
    }

    private static void Status(string text)
    {
        if (s_status is not null)
        {
            s_status.Text = text;
        }
    }

    private static void Check(string name, bool ok, string detail = "")
    {
        if (!ok)
        {
            s_failures++;
        }

        Console.WriteLine($"CHECK {name}={(ok ? "ok" : "FAIL")} {detail}".TrimEnd());
    }

    private static async Task<T> WithTimeout<T>(Task<T> task, string what, int seconds = 15)
    {
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds))) != task)
        {
            throw new TimeoutException("timed out waiting for " + what + "; events: " + string.Join(",", s_events));
        }

        return await task;
    }

    private static Task<CoreWebView2NavigationCompletedEventArgs> NextNavigation(CoreWebView2 core)
    {
        var done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
        void Handler(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            core.NavigationCompleted -= Handler;
            done.TrySetResult(e);
        }

        core.NavigationCompleted += Handler;
        return done.Task;
    }

    private static async Task RunAsync(Window window, FrameworkElement root, WebView2 webView, string output, bool input)
    {
        Console.WriteLine("ENGINE=" + WpfNt.Platform.Web.PlatformWeb.Current.Name + " PLATFORM=" + WpfNt.Platform.PlatformServices.Current.Name);
        string dataFolder = Path.Combine(Path.GetTempPath(), "wpfnt-webviewprobe-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        var scheme = new CoreWebView2CustomSchemeRegistration(Scheme) { TreatAsSecure = true, HasAuthorityComponent = true, AllowedOrigins = new List<string> { "*" } };
        CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, new CoreWebView2EnvironmentOptions(customSchemeRegistrations: new List<CoreWebView2CustomSchemeRegistration> { scheme }));
        Console.WriteLine("BROWSER=" + environment.BrowserVersionString);
        await webView.EnsureCoreWebView2Async(environment);
        CoreWebView2 core = webView.CoreWebView2!;
        Check("initialized", core is not null);

        core.NavigationStarting += (_, e) => s_events.Add("NavigationStarting");
        core.SourceChanged += (_, e) => s_events.Add("SourceChanged" + (e.IsNewDocument ? "" : "(same document)"));
        core.ContentLoading += (_, _) => s_events.Add("ContentLoading");
        core.DOMContentLoaded += (_, _) => s_events.Add("DOMContentLoaded");
        core.HistoryChanged += (_, _) => s_events.Add("HistoryChanged");
        core.NavigationCompleted += (_, e) => s_events.Add("NavigationCompleted(" + e.IsSuccess + ")");
        core.DocumentTitleChanged += (_, _) => s_events.Add("DocumentTitleChanged");

        // NavigateToString and scripts.
        Status("NavigateToString");
        Task<CoreWebView2NavigationCompletedEventArgs> navigated = NextNavigation(core);
        webView.NavigateToString("<html><head><title>From a string</title></head><body style='font-family:sans-serif;background:#eef'><h1 id='t'>Hello from NavigateToString</h1></body></html>");
        CoreWebView2NavigationCompletedEventArgs completed = await WithTimeout(navigated, "NavigateToString");
        Check("navigate-to-string", completed.IsSuccess, "status=" + completed.HttpStatusCode);
        // The engine reports the title after the navigation completed (DocumentTitleChanged is the last event): wait for it.
        for (int i = 0; i < 40 && core.DocumentTitle != "From a string"; i++)
        {
            await Task.Delay(50);
        }

        Check("title", core.DocumentTitle == "From a string", core.DocumentTitle);
        string text = await WithTimeout(core.ExecuteScriptAsync("document.getElementById('t').textContent"), "script");
        Check("script-string", text == "\"Hello from NavigateToString\"", text);
        string sum = await WithTimeout(core.ExecuteScriptAsync("1 + 2"), "script");
        Check("script-number", sum == "3", sum);
        string obj = await WithTimeout(core.ExecuteScriptAsync("({ a: [1, 2], b: 'x' })"), "script");
        Check("script-object", obj == "{\"a\":[1,2],\"b\":\"x\"}", obj);
        string undef = await WithTimeout(core.ExecuteScriptAsync("undefined"), "script");
        Check("script-undefined", undef == "null", undef);
        string thrown = await WithTimeout(core.ExecuteScriptAsync("throw new Error('x')"), "script");
        Check("script-throws", thrown == "null", thrown);
        string order = string.Join(",", s_events);
        Console.WriteLine("EVENTS string=" + order);
        Check("event-order", order.StartsWith("NavigationStarting,SourceChanged,ContentLoading", StringComparison.Ordinal) && order.Contains("NavigationCompleted(True)", StringComparison.Ordinal), order);

        // A custom scheme answered by WebResourceRequested; messages both ways.
        Status("Custom scheme");
        core.AddWebResourceRequestedFilter(Scheme + "://*", CoreWebView2WebResourceContext.All);
        var served = new List<string>();
        core.WebResourceRequested += (_, e) =>
        {
            string uri = e.Request.Uri;
            served.Add(uri[(uri.LastIndexOf('/') + 1)..] + ":" + e.ResourceContext);
            (string body, string type, int status) = Serve(uri);
            CoreWebView2Deferral? deferral = uri.EndsWith(".json", StringComparison.Ordinal) ? e.GetDeferral() : null;
            CoreWebView2WebResourceResponse response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)), status, status == 200 ? "OK" : "Not Found", "Content-Type: " + type + "\r\nX-Probe: 1");
            if (deferral is null)
            {
                e.Response = response;
            }
            else
            {
                // An answer that comes later (a deferral).
                _ = Task.Delay(50).ContinueWith(_ =>
                {
                    e.Response = response;
                    deferral.Complete();
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        };
        var messages = new List<string>();
        var ready = new TaskCompletionSource<string>();
        var echo = new TaskCompletionSource<string>();
        core.WebMessageReceived += (_, e) =>
        {
            messages.Add(e.WebMessageAsJson);
            if (e.WebMessageAsJson.Contains("\"ready\"", StringComparison.Ordinal))
            {
                ready.TrySetResult(e.WebMessageAsJson);
            }
            else if (e.WebMessageAsJson.Contains("\"echo\"", StringComparison.Ordinal))
            {
                echo.TrySetResult(e.WebMessageAsJson);
            }
        };
        s_events.Clear();
        navigated = NextNavigation(core);
        core.Navigate(Scheme + "://app/index.html");
        completed = await WithTimeout(navigated, "custom scheme page");
        Check("custom-scheme-navigation", completed.IsSuccess && completed.HttpStatusCode == 200, $"success={completed.IsSuccess} status={completed.HttpStatusCode} error={completed.WebErrorStatus}");
        Check("source", core.Source == Scheme + "://app/index.html", core.Source);
        string readyMessage = await WithTimeout(ready.Task, "the page's ready message");
        Check("message-from-page", readyMessage.Contains("\"items\":[1,2,3]", StringComparison.Ordinal), readyMessage);
        core.PostWebMessageAsJson("{\"reply\":\"pong\",\"n\":42}");
        string echoMessage = await WithTimeout(echo.Task, "the page's echo");
        Check("message-to-page", echoMessage.Contains("\"got\":\"pong\"", StringComparison.Ordinal) && echoMessage.Contains("\"n\":42", StringComparison.Ordinal), echoMessage);
        Console.WriteLine("SERVED=" + string.Join(",", served));
        Check("served-resources", served.Count >= 4 && served[0] == "index.html:Document", string.Join(",", served));
        string styled = await WithTimeout(core.ExecuteScriptAsync("getComputedStyle(document.body).backgroundColor"), "script");
        Check("stylesheet", styled == "\"rgb(32, 96, 160)\"", styled);
        string order2 = string.Join(",", s_events);
        Console.WriteLine("EVENTS scheme=" + order2);
        Check("dom-content-loaded", order2.Contains("DOMContentLoaded", StringComparison.Ordinal), order2);
        string asString = await WithTimeout(core.ExecuteScriptAsync("window.__lastString || null"), "script");
        core.PostWebMessageAsString("plain text");
        await Task.Delay(300);
        asString = await WithTimeout(core.ExecuteScriptAsync("window.__lastString || null"), "script");
        Check("string-message-to-page", asString == "\"plain text\"", asString);

        // A script added for every document.
        string scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync("window.__injected = 'yes';");
        navigated = NextNavigation(core);
        core.Reload();
        await WithTimeout(navigated, "reload");
        string injected = await WithTimeout(core.ExecuteScriptAsync("window.__injected || null"), "script");
        Check("document-created-script", injected == "\"yes\"", injected);
        core.RemoveScriptToExecuteOnDocumentCreated(scriptId);

        // A navigation canceled in NavigationStarting.
        void Cancel(object? sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (e.Uri.EndsWith("blocked.html", StringComparison.Ordinal))
            {
                e.Cancel = true;
            }
        }

        core.NavigationStarting += Cancel;
        navigated = NextNavigation(core);
        core.Navigate(Scheme + "://app/blocked.html");
        completed = await WithTimeout(navigated, "canceled navigation");
        Check("cancel", !completed.IsSuccess && completed.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled && core.Source.EndsWith("index.html", StringComparison.Ordinal), $"success={completed.IsSuccess} error={completed.WebErrorStatus} source={core.Source}");
        core.NavigationStarting -= Cancel;

        // A missing resource: the handler answers 404.
        navigated = NextNavigation(core);
        core.Navigate(Scheme + "://app/missing.html");
        completed = await WithTimeout(navigated, "404 page");
        Check("http-404", !completed.IsSuccess && completed.HttpStatusCode == 404, $"success={completed.IsSuccess} status={completed.HttpStatusCode}");
        Check("history", core.CanGoBack && webView.CanGoBack, "canGoBack=" + core.CanGoBack);
        navigated = NextNavigation(core);
        core.GoBack();
        await WithTimeout(navigated, "back");
        await WithTimeout(ready.Task, "ready");

        // Cookies of the profile.
        CoreWebView2Cookie cookie = core.CookieManager.CreateCookie("probe", "1", "example.com", "/");
        core.CookieManager.AddOrUpdateCookie(cookie);
        await Task.Delay(200);
        List<CoreWebView2Cookie> cookies = await WithTimeout(core.CookieManager.GetCookiesAsync("https://example.com/"), "cookies");
        Check("cookies", cookies.Exists(c => c.Name == "probe" && c.Value == "1"), string.Join(";", cookies.ConvertAll(c => c.Name + "=" + c.Value)));

        // Zoom.
        webView.ZoomFactor = 1.25;
        await Task.Delay(300);
        string zoomed = await WithTimeout(core.ExecuteScriptAsync("Math.round(window.innerWidth)"), "script");
        Check("zoom", int.TryParse(zoomed, out int innerWidth) && innerWidth is > 560 and < 640, "innerWidth=" + zoomed);
        webView.ZoomFactor = 1;
        await Task.Delay(300);

        // Typed input through the platform (X11: xdotool clicks the text box and types).
        if (input)
        {
            Status("Typing");
            await TypeAsync(window, webView, core);
        }

        // The rendered window: the page's pixels are drawn by WPF.
        await Task.Delay(500);
        Status("Snapshot");
        await Task.Delay(100);
        Snapshot(window, root, webView, Path.Combine(output, "webviewprobe.png"));

        // Developer tools (last: WebKit's inspector opens a window of its own): on by default, as in Microsoft's
        // WebView2; OpenDevToolsWindow opens WebKit's Web Inspector on Linux and throws NotSupportedException where
        // the engine cannot open it from code (WKWebView, Android's WebView).
        Status("DevTools");
        string devTools;
        try
        {
            core.OpenDevToolsWindow();
            devTools = "opened";
        }
        catch (NotSupportedException e)
        {
            devTools = "unsupported: " + e.Message;
        }

        Check("devtools", core.Settings.AreDevToolsEnabled && (OperatingSystem.IsLinux() ? devTools == "opened" : devTools.StartsWith("unsupported", StringComparison.Ordinal)), devTools);
        await Task.Delay(1500);
    }

    private static (string Body, string Type, int Status) Serve(string uri)
    {
        string name = uri[(uri.LastIndexOf('/') + 1)..];
        return name switch
        {
            "index.html" => ("""
                <!DOCTYPE html>
                <html><head><title>Custom scheme page</title><link rel="stylesheet" href="style.css"><script src="script.js"></script></head>
                <body><h1>Served by WebResourceRequested</h1>
                <p id="status">loading</p>
                <p><input id="in" style="font-size:18px;width:300px" placeholder="type here"> <button id="b" onclick="document.getElementById('status').textContent='clicked'">Button</button></p>
                <p><select id="s"><option>One</option><option>Two</option><option>Three</option></select> <a href="https://example.com/">a link</a></p>
                </body></html>
                """, "text/html; charset=utf-8", 200),
            "style.css" => ("body { background: rgb(32, 96, 160); color: white; font-family: sans-serif; } h1 { font-size: 28px; }", "text/css", 200),
            "script.js" => ("""
                window.addEventListener('DOMContentLoaded', async () => {
                  const data = await (await fetch('data.json')).json();
                  document.getElementById('status').textContent = 'fetched ' + JSON.stringify(data);
                  window.chrome.webview.addEventListener('message', e => {
                    if (typeof e.data === 'string') { window.__lastString = e.data; return; }
                    document.getElementById('status').textContent = 'host said ' + e.data.reply;
                    window.chrome.webview.postMessage({ kind: 'echo', got: e.data.reply, n: e.data.n });
                  });
                  window.chrome.webview.postMessage({ kind: 'ready', data: data });
                });
                """, "text/javascript", 200),
            "data.json" => ("{\"items\":[1,2,3]}", "application/json", 200),
            _ => ("<html><body><h1>404</h1></body></html>", "text/html", 404),
        };
    }

    private static async Task TypeAsync(Window window, WebView2 webView, CoreWebView2 core)
    {
        string rect = await core.ExecuteScriptAsync("(() => { const r = document.getElementById('in').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; })()");
        double[] center = System.Text.Json.JsonSerializer.Deserialize<double[]>(rect)!;
        Point screen = webView.PointToScreen(new Point(center[0], center[1]));
        Console.WriteLine($"TYPE at {screen.X:0},{screen.Y:0}");
        Xdotool("mousemove", screen.X.ToString("0", CultureInfo.InvariantCulture), screen.Y.ToString("0", CultureInfo.InvariantCulture), "click", "1");
        await Task.Delay(400);
        Xdotool("type", "--delay", "30", "Hello WPF");
        Xdotool("key", "BackSpace", "BackSpace", "BackSpace", "N", "T");
        await Task.Delay(800);
        string value = await core.ExecuteScriptAsync("document.getElementById('in').value");
        Check("typed-text", value == "\"Hello NT\"", value);
        string focused = await core.ExecuteScriptAsync("document.activeElement && document.activeElement.id");
        Check("focus", focused == "\"in\"", focused);

        string button = await core.ExecuteScriptAsync("(() => { const r = document.getElementById('b').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; })()");
        double[] b = System.Text.Json.JsonSerializer.Deserialize<double[]>(button)!;
        Point bs = webView.PointToScreen(new Point(b[0], b[1]));
        Xdotool("mousemove", bs.X.ToString("0", CultureInfo.InvariantCulture), bs.Y.ToString("0", CultureInfo.InvariantCulture), "click", "1");
        await Task.Delay(500);
        string status = await core.ExecuteScriptAsync("document.getElementById('status').textContent");
        Check("click", status == "\"clicked\"", status);

        // A <select> list opens as a WPF menu; the keyboard picks its third item.
        string select = await core.ExecuteScriptAsync("(() => { const r = document.getElementById('s').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; })()");
        double[] sc = System.Text.Json.JsonSerializer.Deserialize<double[]>(select)!;
        Point ss = webView.PointToScreen(new Point(sc[0], sc[1]));
        Xdotool("mousemove", ss.X.ToString("0", CultureInfo.InvariantCulture), ss.Y.ToString("0", CultureInfo.InvariantCulture), "click", "1");
        await Task.Delay(600);
        Xdotool("key", "Down", "Down", "Down", "Return");
        await Task.Delay(600);
        string chosen = await core.ExecuteScriptAsync("document.getElementById('s').value");
        Check("select", chosen == "\"Three\"", chosen);
    }

    private static void Xdotool(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("xdotool", arguments) { UseShellExecute = false });
        process?.WaitForExit(5000);
    }

    private static void Snapshot(Window window, FrameworkElement root, WebView2 webView, string path)
    {
        int width = (int)Math.Ceiling(window.ActualWidth), height = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new RenderTargetBitmap(Math.Max(1, width), Math.Max(1, height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        Console.WriteLine("SNAPSHOT=" + path);
        byte[] pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        Point origin = webView.TranslatePoint(new Point(0, 0), root);

        // The page's body background (rgb(32, 96, 160)) near the bottom of the web view.
        int x = (int)(origin.X + 40), y = (int)(origin.Y + webView.ActualHeight - 20);
        int index = ((y * width) + x) * 4;
        Color actual = Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]);
        bool match = Math.Abs(actual.R - 32) <= 12 && Math.Abs(actual.G - 96) <= 12 && Math.Abs(actual.B - 160) <= 12;
        Check("rendered-page", match, $"pixel at {x},{y} is {actual}");
    }
}
