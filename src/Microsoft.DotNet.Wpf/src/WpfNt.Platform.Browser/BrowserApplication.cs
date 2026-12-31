// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;

namespace WpfNt.Platform.Browser;

/// <summary>
/// Starts a WPF NT application in a web page (docs/WASM.md). The page's script (main.js of the samples) installs the
/// hooks of wpf-nt.js, creates the .NET runtime, registers wpf-nt.js as the "wpf-nt" module and runs Main; Main calls
/// <see cref="RunAsync(Func{Task})"/> with what a desktop Main would do:
/// <code>
/// await BrowserApplication.LoadFontsAsync("fonts/DejaVuSans.ttf");
/// BrowserApplication.RunAsync(async () => await new App().RunAsync(new MainWindow()));
/// </code>
/// This runs in every browser. Where the browser has JavaScript Promise Integration
/// (<see cref="BlockingCallsSupported"/>: Chrome and Edge 137 and later) the code can also block, so an unmodified
/// application works too (<see cref="Run(Action)"/> with <c>new App().Run()</c>, <c>ShowDialog</c>,
/// <c>MessageBox.Show</c>); elsewhere those throw <see cref="PlatformNotSupportedException"/> naming their
/// asynchronous forms.
/// </summary>
public static class BrowserApplication
{
    /// <summary>The folder of the page's in-memory file system that holds the fonts WPF sees as the system's.</summary>
    public const string FontDirectory = "/usr/share/fonts/wpfnt";

    private static Action? s_main;
    private static Func<Task>? s_asyncMain;
    private static BrowserPlatform? s_platform;

    /// <summary>
    /// Gets or sets whether the application's main window (<c>Application.MainWindow</c>) is the page (the default):
    /// it fills the browser's viewport and follows its size, has no title bar, borders or caption buttons whatever
    /// <c>WindowStyle</c>, <c>ResizeMode</c>, <c>WindowState</c>, the size and position properties and
    /// <c>WindowChrome</c> say, cannot be moved, resized, minimized, hidden or closed by the user
    /// (<c>WindowState</c> reports <c>Maximized</c>, <c>IsVisible</c> stays true), and only code closes it, which
    /// ends the page (<see cref="EndPageText"/>, <see cref="ExitUrl"/>). False: the main window is a window on the
    /// page's desktop like the others, with a title bar the page draws. Set it before <see cref="Run(Action)"/> or
    /// <see cref="RunAsync(Func{Task})"/>; the environment variable <c>WPFNT_BROWSER_PAGE_MODE=0</c> (a page's
    /// <c>?env.WPFNT_BROWSER_PAGE_MODE=0</c>) turns it off too. docs/WASM.md, "The main window is the page".
    /// </summary>
    public static bool MainWindowIsPage { get; set; } = Environment.GetEnvironmentVariable("WPFNT_BROWSER_PAGE_MODE") != "0";

    /// <summary>
    /// Gets or sets the text of the page shown when the application has ended and the browser did not let the tab be
    /// closed (browsers close only tabs that a script opened).
    /// </summary>
    public static string EndPageText { get; set; } = "The application has ended. You can close this tab.";

    /// <summary>
    /// Gets or sets a URL the page navigates to when the application has ended and the tab could not be closed,
    /// instead of showing <see cref="EndPageText"/>. Null (the default): the end page is shown.
    /// </summary>
    public static string? ExitUrl { get; set; }

    /// <summary>
    /// Gets or sets when the page serves assistive technologies (screen readers) with ARIA elements over the drawn
    /// windows: when the user turns it on (<see cref="BrowserAccessibilityMode.OnRequest"/>, the default), always or
    /// never. Set it before <see cref="Run(Action)"/> or <see cref="RunAsync(Func{Task})"/>; the environment variable
    /// <c>WPFNT_ACCESSIBILITY=0</c> (a page's <c>?env.WPFNT_ACCESSIBILITY=0</c>) and the AppContext switch
    /// <c>WpfNt.Accessibility</c> turn it off, as on the desktop. docs/ACCESSIBILITY.md, "Browser".
    /// </summary>
    public static BrowserAccessibilityMode Accessibility { get; set; } = BrowserAccessibilityMode.OnRequest;

    private static bool? s_touchUserInterface = Environment.GetEnvironmentVariable("WPFNT_BROWSER_TOUCH_UI") switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    /// <summary>
    /// Gets or sets whether the page behaves as a touch-first device (a phone or a tablet): scroll bars are thin, lie
    /// over the content, are hidden at rest and shown while the content scrolls, as mobile applications draw them;
    /// the theme stays the application's. Null (the default): detected by the page, and followed when it changes (a
    /// tablet that gets a mouse): a primary pointer that is coarse and cannot hover, or a browser that says it is
    /// mobile; a laptop with a touch screen is not touch-first. True or false forces it; the environment variable
    /// <c>WPFNT_BROWSER_TOUCH_UI=1</c> or <c>0</c> (a page's <c>?env.WPFNT_BROWSER_TOUCH_UI=1</c>) too. Touch input
    /// itself (panning with a finger, taps, the soft keyboard) works the same either way. docs/WASM.md, "Touch".
    /// </summary>
    public static bool? TouchUserInterface
    {
        get => s_touchUserInterface;
        set
        {
            s_touchUserInterface = value;
            UpdateTouchUserInterface();
        }
    }

    /// <summary>Gets whether the page behaves as a touch-first device now (<see cref="TouchUserInterface"/>, or what the page detected).</summary>
    public static bool IsTouchUserInterface => global::WpfNt.Platform.Mobile.MobileScrollBars.IsEnabled;

    // The page's touch-first state changed (a pointer media query), or the application set TouchUserInterface.
    internal static void UpdateTouchUserInterface()
    {
        if (s_platform is null || !s_entered)
        {
            return;
        }

        global::WpfNt.Platform.Mobile.MobileScrollBars.IsEnabled = s_touchUserInterface ?? BrowserInterop.TouchUi();
    }

    private static bool s_entered;

    private static bool s_ended;

    /// <summary>
    /// Ends the page: the tab is closed where the browser allows it; elsewhere the page navigates to
    /// <see cref="ExitUrl"/> or shows <see cref="EndPageText"/> in place of the application. Called when the main
    /// window (the page) was closed by code and no window is left, and when the application's Main has returned in
    /// page mode with no window left; an application without a page calls it itself.
    /// </summary>
    public static void End()
    {
        if (!s_ended)
        {
            s_ended = true;
            BrowserInterop.EndApplication(EndPageText ?? string.Empty, ExitUrl ?? string.Empty);
        }
    }

    // beforeunload: Window.Closing on the main window; true when a handler canceled (the browser then asks the user).
    internal static bool BeforeUnload()
    {
        try
        {
            return !s_ended && s_platform?.MainWindow is { IsApplicationSurface: true } page && !page.Client.OnCloseQuery();
        }
        catch (Exception e)
        {
            ReportUnhandled(e);
            return false;
        }
    }

    // The application's Main has returned (the asynchronous one: its task completed): in page mode an application
    // whose windows are all gone has ended, also when it never closed the page itself (Application.Shutdown).
    private static void MainCompleted()
    {
        // Directly: the dispatcher's loop may be gone (the application shut down), and nothing would run a posted action.
        if (s_platform is { PageMode: true, PageClosed: true } platform)
        {
            platform.EndIfNoWindows();
        }
    }

    /// <summary>Raised for an exception that no handler caught (a WPF event handler called from the page's input); it is logged to the console.</summary>
    public static event Action<Exception>? UnhandledException;

    /// <summary>Gets the platform, once <see cref="Run(Action)"/> or <see cref="RunAsync(Func{Task})"/> was called.</summary>
    public static BrowserPlatform? Platform => s_platform;

    /// <summary>
    /// Gets whether blocking calls work in this browser (JavaScript Promise Integration). Also
    /// <see cref="PlatformServices.BlockingCallsSupported"/> once the platform is set.
    /// </summary>
    public static bool BlockingCallsSupported => BrowserInterop.BlockingMode() == "jspi";

    /// <summary>
    /// Sets the browser platform and runs <paramref name="main"/> inside the dispatcher loop of the page, where the
    /// code can block (<c>Application.Run</c>, modal dialogs) while the page stays live: browsers with JavaScript
    /// Promise Integration only. Returns at once: <paramref name="main"/> starts after the current JavaScript task.
    /// </summary>
    public static void Run(Action main)
    {
        ArgumentNullException.ThrowIfNull(main);
        s_main = main;
        Start();
    }

    /// <summary>
    /// Sets the browser platform and runs the asynchronous <paramref name="main"/> inside the dispatcher loop of the
    /// page: the form of an application that runs in every browser, with
    /// <c>await application.RunAsync(new MainWindow())</c> in <paramref name="main"/>. Where the browser has JavaScript
    /// Promise Integration the loop blocks inside <paramref name="main"/>; elsewhere <paramref name="main"/> returns at
    /// its first incomplete <see langword="await"/> and the events of the page drive the dispatcher. Returns at once.
    /// </summary>
    public static void RunAsync(Func<Task> main)
    {
        ArgumentNullException.ThrowIfNull(main);
        s_asyncMain = main;
        Start();
    }

    private static void Start()
    {
        if (s_platform is not null)
        {
            throw new InvalidOperationException("The application was already started.");
        }

        // ?env.WPFNT_TRACE_EXCEPTIONS=1: every exception as it is thrown, caught or not, in the console (diagnostics).
        if (Environment.GetEnvironmentVariable("WPFNT_TRACE_EXCEPTIONS") == "1")
        {
            AppDomain.CurrentDomain.FirstChanceException += static (_, e) => BrowserInterop.Log("WPFNT-EXCEPTION " + e.Exception);
        }

        BrowserInterop.Mark("main");
        InstallAssemblyResolver();
        s_platform = new BrowserPlatform();
        PlatformServices.Use(s_platform);
        BrowserInterop.StartLoop();
    }

    /// <summary>
    /// Downloads fonts (TrueType or OpenType files, URLs relative to the page) into the page's in-memory file system,
    /// where WPF finds them as the system's fonts. Call it before the application starts: a page has no access to the
    /// fonts of the computer, so without any font no text is drawn. The Windows family names WPF's themes ask for
    /// (Segoe UI, Arial, ...) resolve to the fonts loaded (Liberation Sans, DejaVu Sans, Inter, ...) through WPF NT's
    /// substitutions. Returns the number of files written.
    /// </summary>
    public static async Task<int> LoadFontsAsync(params string[] urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        Directory.CreateDirectory(FontDirectory);
        int first = await BrowserInterop.FetchFiles(urls).ConfigureAwait(true);
        int written = 0;
        for (int i = 0; i < urls.Length; i++)
        {
            byte[] data = BrowserInterop.FileData(first + i);
            if (data.Length == 0)
            {
                Console.Error.WriteLine($"WPF NT: the font {urls[i]} could not be downloaded.");
                continue;
            }

            string name = urls[i];
            int slash = name.LastIndexOfAny(['/', '\\']);
            name = slash >= 0 ? name[(slash + 1)..] : name;
            int query = name.IndexOfAny(['?', '#']);
            name = query >= 0 ? name[..query] : name;
            File.WriteAllBytes(Path.Combine(FontDirectory, name), data);
            written++;
        }

        BrowserInterop.FilesDone();
        return written;
    }

    /// <summary>
    /// Downloads files (URLs relative to the page) into the in-memory file system under <paramref name="directory"/>,
    /// keeping their relative paths: content an application reads with <see cref="File"/> or by path
    /// (<c>pack://siteoforigin</c>, loose images).
    /// </summary>
    public static async Task<IReadOnlyList<string>> LoadFilesAsync(string directory, params string[] urls)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(urls);
        int first = await BrowserInterop.FetchFiles(urls).ConfigureAwait(true);
        var paths = new List<string>();
        for (int i = 0; i < urls.Length; i++)
        {
            byte[] data = BrowserInterop.FileData(first + i);
            if (data.Length == 0)
            {
                continue;
            }

            string path = Path.Combine(directory, urls[i].TrimStart('/'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            paths.Add(path);
        }

        BrowserInterop.FilesDone();
        return paths;
    }

    /// <summary>
    /// Gets the names of the assemblies that are not part of the startup download (the project's
    /// <c>WpfNtBrowserLazyAssembly</c> items: the other themes, printing and XPS, ...). The page downloads them in the
    /// background once the runtime runs, and the runtime loads one when code first needs it. Code that needs one
    /// before its download has finished waits for it where the browser has JavaScript Promise Integration, and
    /// elsewhere awaits <see cref="LoadAssembliesAsync"/> first.
    /// </summary>
    public static IReadOnlyCollection<string> LazyAssemblies
    {
        get
        {
            InstallAssemblyResolver();
            return s_lazy ?? (IReadOnlyCollection<string>)Array.Empty<string>();
        }
    }

    /// <summary>
    /// Downloads and loads assemblies that are not part of the startup download (<see cref="LazyAssemblies"/>), for
    /// code that needs them at once: <c>await BrowserApplication.LoadAssembliesAsync("PresentationFramework.Fluent")</c>
    /// before setting <c>ThemeMode</c> in the first window, for example. Names that are not lazy are ignored. Returns
    /// the number loaded.
    /// </summary>
    public static async Task<int> LoadAssembliesAsync(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        InstallAssemblyResolver();
        int loaded = 0;
        foreach (string name in names)
        {
            if (s_lazy is not null && s_lazy.Contains(name) && await BrowserInterop.FetchAssembly(name).ConfigureAwait(true)
                && LoadLazy(AssemblyLoadContext.Default, name, wait: false) is not null)
            {
                loaded++;
            }
        }

        return loaded;
    }

    private static HashSet<string>? s_lazy;
    private static Dictionary<string, Assembly>? s_lazyLoaded;
    private static bool s_resolverInstalled;

    private static void InstallAssemblyResolver()
    {
        if (s_resolverInstalled)
        {
            return;
        }

        s_resolverInstalled = true;
        string[] names = BrowserInterop.LazyAssemblies();
        if (names.Length == 0)
        {
            return;
        }

        s_lazy = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        s_lazyLoaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        AssemblyLoadContext.Default.Resolving += static (context, name) =>
        {
            if (name.Name is not { } simple || s_lazy is null || !s_lazy.Contains(simple))
            {
                return null;
            }

            if (LoadLazy(context, simple, wait: true) is { } assembly)
            {
                return assembly;
            }

            // The runtime reports the failed load with its own FileNotFoundException: what to do goes to the console.
            Console.Error.WriteLine(
                $"WPF NT: the assembly '{simple}' is not part of the page's startup download and its download has not finished (docs/WASM.md, \"Assemblies loaded after startup\"). "
                + $"Await BrowserApplication.LoadAssembliesAsync(\"{simple}\") before the code that needs it, or keep it in the startup download: <WpfNtBrowserLazyAssembly Remove=\"{simple}\" /> in the project.");
            return null;
        };
    }

    // Loads a lazy assembly from the bytes the page has downloaded. When they are not there yet and the loop can
    // suspend (JavaScript Promise Integration), waits for the download; only the download runs meanwhile, so nothing
    // else is loaded in the middle of the load that asked.
    private static Assembly? LoadLazy(AssemblyLoadContext context, string simpleName, bool wait)
    {
        if (s_lazyLoaded!.TryGetValue(simpleName, out Assembly? loaded))
        {
            return loaded;
        }

        byte[] data = BrowserInterop.AssemblyData(simpleName);
        if (data.Length == 0 && wait && BrowserInterop.ArmFetch(simpleName) == 1)
        {
            BrowserInterop.Suspend();
            if (s_lazyLoaded.TryGetValue(simpleName, out loaded))
            {
                return loaded;
            }

            data = BrowserInterop.AssemblyData(simpleName);
        }

        if (data.Length == 0)
        {
            return null;
        }

        loaded = context.LoadFromStream(new MemoryStream(data));
        s_lazyLoaded[simpleName] = loaded;
        BrowserInterop.ReleaseAssembly(simpleName);
        return loaded;
    }

    /// <summary>
    /// Creates a dispatcher loop for a platform without windows in the page (the headless platform, whose tests run
    /// in a page this way): it waits by suspending through JavaScript Promise Integration, as the browser platform's
    /// own loop, and ignores the page's input. For <c>HeadlessPlatform.DispatcherLoopFactory</c>; the code must run
    /// inside <see cref="Run(Action)"/> in a browser with JavaScript Promise Integration.
    /// </summary>
    public static Threading.IDispatcherLoop CreateWaitLoop(Threading.IDispatcherLoopClient client) => new BrowserWaitLoop(client);

    /// <summary>Has the browser download a file the application made (a "save" in a page).</summary>
    public static void Download(string fileName, byte[] data, string contentType = "application/octet-stream")
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        BrowserInterop.Download(fileName, data, contentType);
    }

    /// <summary>
    /// Records a startup mark: the milliseconds since the page's navigation, once per name, in
    /// <c>globalThis.__wpfnt.marks</c> and on the browser's performance timeline (<c>wpfnt:name</c>). The backend marks
    /// <c>runtime-ready</c>, <c>main</c>, <c>loop-entered</c>, <c>first-window</c> and <c>first-frame</c>.
    /// </summary>
    public static void Mark(string name) => BrowserInterop.Mark(name);

    /// <summary>Opens a URL in a new tab.</summary>
    public static void OpenUri(string uri) => BrowserInterop.OpenUri(uri);

    // The loop's entry point (BrowserInterop.Entry): Main's code, inside the loop.
    internal static void Enter()
    {
        BrowserInterop.Mark("loop-entered");
        try
        {
            // Touch and the soft keyboard follow WPF's state (class handlers, before any window loads).
            s_entered = true;
            BrowserTextInput.Register();
            global::WpfNt.Platform.Mobile.TextMirror.Register(
                (System.Windows.PresentationSource source, out int window, out double css) =>
                {
                    window = 0;
                    css = 1;
                    return s_platform is { } platform && platform.LocateTextMirror(source, out window, out css);
                },
                BrowserInterop.SetTextMirror);
            global::WpfNt.Platform.Mobile.MobileScrollBars.Register();
            UpdateTouchUserInterface();
            BrowserAccessibility.Start(Accessibility);

            if (s_main is { } blocking)
            {
                blocking();
                MainCompleted();
            }

            if (s_asyncMain is { } main)
            {
                Observe(main());
            }
        }
        catch (Exception e)
        {
            Report(e);
        }

        static async void Observe(Task task)
        {
            try
            {
                await task.ConfigureAwait(true);
                MainCompleted();
            }
            catch (Exception e)
            {
                Report(e);
            }
        }
    }

    internal static int Pump()
    {
        try
        {
            return s_platform?.Loop is { } loop ? loop.PumpOnce() : -1;
        }
        catch (Exception e)
        {
            ReportUnhandled(e);
            return -1;
        }
    }

    // The exception that ended Main. A blocking call where the browser cannot block (Application.Run without JSPI) is
    // the common one: its message, which names the asynchronous replacement, is shown on the page.
    private static void Report(Exception e)
    {
        if (e is PlatformNotSupportedException && !BlockingCallsSupported)
        {
            BrowserInterop.Fatal("WPF NT: this application cannot run in this browser.\n" + e.Message + "\n"
                + "This browser has no JavaScript Promise Integration (Chrome and Edge 137 and later have it): the application has to use the asynchronous methods.");
        }
        else
        {
            BrowserInterop.Fatal("WPF NT: the application ended with an exception.\n" + e);
        }

        Console.Error.WriteLine("WPF NT: unhandled exception: " + e);
    }

    /// <summary>Logs an exception thrown by a handler of a page event; returns true (the event is dropped, the page goes on).</summary>
    internal static bool ReportUnhandled(Exception e)
    {
        Console.Error.WriteLine("WPF NT: unhandled exception: " + e);
        try
        {
            UnhandledException?.Invoke(e);
        }
        catch (Exception)
        {
        }

        return true;
    }
}
