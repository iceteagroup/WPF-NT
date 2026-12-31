// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Browser;

namespace HelloWasm;

/// <summary>
/// The entry point of the page. What follows <c>BrowserApplication.RunAsync</c> is what a desktop Main does, written
/// with the asynchronous calls so that it runs in every browser:
/// <code>
/// var app = new App();
/// app.InitializeComponent();
/// await app.RunAsync(new MainWindow());
/// </code>
/// With <c>?blocking</c> the page runs the blocking form instead (<c>app.Run(new MainWindow())</c> inside
/// <c>BrowserApplication.Run</c>), which needs a browser with JavaScript Promise Integration.
/// </summary>
public static class Program
{
    public static async Task Main(string[] args)
    {
        // A page has no system fonts: the fonts the application serves are fetched before WPF starts.
        await BrowserApplication.LoadFontsAsync("fonts/LiberationSans-Regular.ttf", "fonts/DejaVuSans.ttf");

        // The main window is the page (the default). ?windowed: a window on the page's desktop instead;
        // ?exitUrl=...: where the page goes when the application has ended and the tab could not be closed;
        // ?endText=...: the text of the end page.
        BrowserApplication.MainWindowIsPage &= !args.Contains("--windowed");
        if (Option(args, "--exitUrl") is { } exitUrl)
        {
            BrowserApplication.ExitUrl = exitUrl;
        }

        if (Option(args, "--endText") is { } endText)
        {
            BrowserApplication.EndPageText = endText;
        }

        // ?blocking: Main as a desktop application writes it, with the blocking Application.Run. It runs in browsers
        // with JavaScript Promise Integration; elsewhere the page shows why it cannot (the exception names RunAsync).
        if (args.Contains("--blocking"))
        {
            BrowserApplication.Run(() =>
            {
                if (args.Contains("--test"))
                {
                    TestHook.Install();
                }

                var app = new App();
                app.InitializeComponent();
                int exitCode = app.Run(new MainWindow());
                TestHook.Log("exit " + exitCode);
            });
            return;
        }

        BrowserApplication.RunAsync(async () =>
        {
            // ?test: the smoke test's console lines (TestHook).
            if (args.Contains("--test"))
            {
                TestHook.Install();
            }

            // ?load=Name: an assembly that is not part of the startup download is needed now (docs/WASM.md,
            // "Assemblies loaded after startup"); ?loadAsync=Name awaits its download first.
            if (Option(args, "--loadAsync") is { } awaited)
            {
                TestHook.Log($"loadAsync {awaited}: {await BrowserApplication.LoadAssembliesAsync(awaited)}");
            }

            if (Option(args, "--load") is { } needed)
            {
                try
                {
                    TestHook.Log($"load {needed}: {System.Reflection.Assembly.Load(needed).GetName().Name}");
                }
                catch (System.IO.FileNotFoundException e)
                {
                    TestHook.Log($"load {needed} failed: {e.Message}");
                }
            }

            // ?test&browserApi: the browser API (WpfNt.Web.Browser, WpfNt.Devices.Device) as the page answers it, in one
            // line (eng/WPF-NT/wasm/browser-api.js checks it; the remote backend's side: tests/remote/browser.js).
            if (args.Contains("--browserApi"))
            {
                TestHook.Log("browser-api " + await TestHook.BrowserApiAsync());
            }

            var app = new App();
            app.InitializeComponent();
            // ?a11ytest: ordinary controls for assistive technologies (AccessibilityWindow, eng/WPF-NT/wasm/accessibility.js).
            int exitCode = await app.RunAsync(args.Contains("--a11ytest") ? new AccessibilityWindow() : new MainWindow());
            TestHook.Log("exit " + exitCode);
        });
    }

    private static string? Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
