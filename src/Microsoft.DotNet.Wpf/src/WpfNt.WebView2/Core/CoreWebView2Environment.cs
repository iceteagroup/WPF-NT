// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.Web;

namespace Microsoft.Web.WebView2.Core;

/// <summary>
/// The browser environment: the web engine, the user data folder and the custom schemes shared by the web views
/// created from it. On WPF NT the engine is the platform's (docs/WEBVIEW.md), not Microsoft Edge.
/// </summary>
public class CoreWebView2Environment
{
    private readonly object _lock = new();
    private readonly IPlatformWebEngine _engine;
    private readonly CoreWebView2EnvironmentOptions _options;
    private IPlatformWebContext? _defaultContext;
    private readonly Dictionary<string, IPlatformWebContext> _profiles = new(StringComparer.OrdinalIgnoreCase);

    internal CoreWebView2Environment(IPlatformWebEngine engine, string userDataFolder, CoreWebView2EnvironmentOptions options)
    {
        _engine = engine;
        UserDataFolder = userDataFolder;
        _options = options;
    }

    /// <summary>
    /// Creates an environment. <paramref name="browserExecutableFolder"/> is ignored (the platform's engine is used);
    /// <paramref name="userDataFolder"/> holds cookies, caches and storage (by default a "WebView2" folder of the
    /// application's local data folder). Throws <see cref="WebView2RuntimeNotFoundException"/> when the platform has no
    /// usable web engine (on Linux: WebKitGTK is not installed or there is no display).
    /// </summary>
    public static Task<CoreWebView2Environment> CreateAsync(string? browserExecutableFolder = null, string? userDataFolder = null, CoreWebView2EnvironmentOptions? options = null)
    {
        IPlatformWebEngine engine = PlatformWeb.Current;
        if (!engine.IsAvailable(out string? reason))
        {
            return Task.FromException<CoreWebView2Environment>(new WebView2RuntimeNotFoundException(reason ?? "WPF NT: no web engine is available."));
        }

        string folder = string.IsNullOrEmpty(userDataFolder) ? DefaultUserDataFolder() : Path.GetFullPath(userDataFolder);
        return Task.FromResult(new CoreWebView2Environment(engine, folder, options ?? new CoreWebView2EnvironmentOptions()));
    }

    /// <summary>
    /// Creates an environment with the options' settings (WebView2's <c>CreateWithOptionsAsync</c>, kept for callers of
    /// older SDKs).
    /// </summary>
    public static Task<CoreWebView2Environment> CreateWithOptionsAsync(string? browserExecutableFolder, string? userDataFolder, CoreWebView2EnvironmentOptions? options)
        => CreateAsync(browserExecutableFolder, userDataFolder, options);

    private static string DefaultUserDataFolder()
    {
        string app = Assembly.GetEntryAssembly()?.GetName().Name ?? "WebView2App";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrEmpty(local))
        {
            local = Path.GetTempPath();
        }

        return Path.Combine(local, app + ".WebView2");
    }

    /// <summary>Gets the engine's version, for example "WebKitGTK 2.52.6".</summary>
    public static string GetAvailableBrowserVersionString(string? browserExecutableFolder = null)
    {
        IPlatformWebEngine engine = PlatformWeb.Current;
        if (!engine.IsAvailable(out string? reason))
        {
            throw new WebView2RuntimeNotFoundException(reason ?? "WPF NT: no web engine is available.");
        }

        return engine.Name + " " + engine.Version;
    }

    /// <summary>Gets the engine's version (see <see cref="GetAvailableBrowserVersionString(string)"/>).</summary>
    public static string GetAvailableBrowserVersionString(string? browserExecutableFolder, CoreWebView2EnvironmentOptions? options)
        => GetAvailableBrowserVersionString(browserExecutableFolder);

    /// <summary>Compares two version strings: negative, zero or positive as <paramref name="version1"/> is older, equal or newer.</summary>
    public static int CompareBrowserVersions(string version1, string version2)
    {
        static Version Parse(string text)
        {
            int start = 0;
            while (start < text.Length && !char.IsDigit(text[start]))
            {
                start++;
            }

            int end = start;
            while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
            {
                end++;
            }

            return System.Version.TryParse(text.AsSpan(start, end - start), out Version? v) ? v : new Version(0, 0);
        }

        return Parse(version1).CompareTo(Parse(version2));
    }

    /// <summary>Gets the engine's version, for example "WebKitGTK 2.52.6".</summary>
    public string BrowserVersionString => _engine.Name + " " + _engine.Version;

    /// <summary>Gets the user data folder.</summary>
    public string UserDataFolder { get; }

    /// <summary>Gets the folder of crash reports (the user data folder's "Crashpad" folder; the engines write none there).</summary>
    public string FailureReportFolderPath => Path.Combine(UserDataFolder, "Crashpad");

    /// <summary>Not raised: the platform's engine is updated by the system.</summary>
    public event EventHandler<object>? NewBrowserVersionAvailable
    {
        add { }
        remove { }
    }

    /// <summary>Not raised (web content process failures are <see cref="CoreWebView2.ProcessFailed"/>).</summary>
    public event EventHandler<CoreWebView2BrowserProcessExitedEventArgs>? BrowserProcessExited
    {
        add { }
        remove { }
    }

    /// <summary>Not raised.</summary>
    public event EventHandler<object>? ProcessInfosChanged
    {
        add { }
        remove { }
    }

    internal IPlatformWebEngine Engine => _engine;

    internal CoreWebView2EnvironmentOptions Options => _options;

    /// <summary>The engine context of a profile (WebView2 profiles share the environment's user data folder).</summary>
    internal IPlatformWebContext GetContext(CoreWebView2ControllerOptions? options)
    {
        lock (_lock)
        {
            string profile = options?.ProfileName ?? "";
            bool inPrivate = options?.IsInPrivateModeEnabled ?? false;
            if (profile.Length == 0 && !inPrivate)
            {
                return _defaultContext ??= _engine.CreateContext(ContextOptions(Path.Combine(UserDataFolder, "EBWebView", "Default"), false));
            }

            string key = (inPrivate ? "private:" : "") + profile;
            if (!_profiles.TryGetValue(key, out IPlatformWebContext? context))
            {
                context = _engine.CreateContext(ContextOptions(Path.Combine(UserDataFolder, "EBWebView", profile.Length == 0 ? "Default" : profile), inPrivate));
                _profiles[key] = context;
            }

            return context;
        }
    }

    private PlatformWebContextOptions ContextOptions(string folder, bool inPrivate)
    {
        var options = new PlatformWebContextOptions { DataFolder = folder, Ephemeral = inPrivate, Language = _options.Language };
        foreach (CoreWebView2CustomSchemeRegistration registration in _options.CustomSchemeRegistrations)
        {
            var scheme = new PlatformWebScheme(registration.SchemeName)
            {
                TreatAsSecure = registration.TreatAsSecure,
                HasAuthorityComponent = registration.HasAuthorityComponent,
            };
            if (registration.AllowedOrigins is { } origins)
            {
                scheme.AllowedOrigins.AddRange(origins);
            }

            options.Schemes.Add(scheme);
        }

        return options;
    }

    /// <summary>Creates the controller options.</summary>
    public CoreWebView2ControllerOptions CreateCoreWebView2ControllerOptions() => new();

    /// <summary>
    /// Creates a controller for a native parent window. On WPF NT the web view is not placed in that window (use
    /// the WPF or Windows Forms <c>WebView2</c> control to show it); the controller and its <see cref="CoreWebView2"/>
    /// work without being shown (navigation, scripts, messages).
    /// </summary>
    public Task<CoreWebView2Controller> CreateCoreWebView2ControllerAsync(IntPtr ParentWindow)
        => CreateCoreWebView2ControllerAsync(ParentWindow, null);

    /// <summary>Creates a controller for a native parent window with options (see <see cref="CreateCoreWebView2ControllerAsync(IntPtr)"/>).</summary>
    public Task<CoreWebView2Controller> CreateCoreWebView2ControllerAsync(IntPtr ParentWindow, CoreWebView2ControllerOptions? options)
    {
        CoreWebView2Controller controller = CreateController(options);
        controller.ParentWindow = ParentWindow;
        return Task.FromResult(controller);
    }

    /// <summary>Not supported: composition controllers (DirectComposition visuals) exist on Windows only.</summary>
    public Task<CoreWebView2CompositionController> CreateCoreWebView2CompositionControllerAsync(IntPtr ParentWindow)
        => throw Unsupported.Member("CoreWebView2Environment.CreateCoreWebView2CompositionControllerAsync", "composition controllers draw into DirectComposition visuals, which exist on Windows only; WPF NT's WebView2 control presents the page itself");

    /// <summary>Not supported (see <see cref="CreateCoreWebView2CompositionControllerAsync(IntPtr)"/>).</summary>
    public Task<CoreWebView2CompositionController> CreateCoreWebView2CompositionControllerAsync(IntPtr ParentWindow, CoreWebView2ControllerOptions options)
        => CreateCoreWebView2CompositionControllerAsync(ParentWindow);

    /// <summary>Creates a controller on the calling thread (which must have a synchronization context for events, such as a WPF dispatcher thread).</summary>
    internal CoreWebView2Controller CreateController(CoreWebView2ControllerOptions? options)
    {
        IPlatformWebContext context = GetContext(options);
        return new CoreWebView2Controller(this, context, options, SynchronizationContext.Current);
    }

    /// <summary>
    /// Creates a response for <see cref="CoreWebView2.WebResourceRequested"/>. <paramref name="Headers"/> are
    /// "Name: value" lines separated by CR LF.
    /// </summary>
    public CoreWebView2WebResourceResponse CreateWebResourceResponse(Stream? Content, int StatusCode, string? ReasonPhrase, string? Headers)
        => new(Content, StatusCode, ReasonPhrase ?? "", Headers ?? "");

    /// <summary>Creates a request (for <see cref="CoreWebView2.NavigateWithWebResourceRequest"/>).</summary>
    public CoreWebView2WebResourceRequest CreateWebResourceRequest(string uri, string Method, Stream? postData, string? Headers)
        => new(uri, Method, postData, Headers ?? "");

    /// <summary>Not supported: composition pointer input exists on Windows only.</summary>
    public CoreWebView2PointerInfo CreateCoreWebView2PointerInfo()
        => throw Unsupported.Member("CoreWebView2Environment.CreateCoreWebView2PointerInfo", "pointer input is forwarded by WPF NT's WebView2 control");

    /// <summary>Creates print settings (printing is not supported; see <see cref="CoreWebView2.PrintToPdfAsync"/>).</summary>
    public CoreWebView2PrintSettings CreatePrintSettings() => new();
}

/// <summary>Options of <see cref="CoreWebView2Environment.CreateAsync"/>.</summary>
public class CoreWebView2EnvironmentOptions
{
    /// <summary>Creates options.</summary>
    public CoreWebView2EnvironmentOptions(string? additionalBrowserArguments = null, string? language = null, string? targetCompatibleBrowserVersion = null, bool allowSingleSignOnUsingOSPrimaryAccount = false, List<CoreWebView2CustomSchemeRegistration>? customSchemeRegistrations = null)
    {
        AdditionalBrowserArguments = additionalBrowserArguments;
        Language = language;
        TargetCompatibleBrowserVersion = targetCompatibleBrowserVersion;
        AllowSingleSignOnUsingOSPrimaryAccount = allowSingleSignOnUsingOSPrimaryAccount;
        CustomSchemeRegistrations = customSchemeRegistrations ?? new List<CoreWebView2CustomSchemeRegistration>();
    }

    /// <summary>Gets or sets Chromium command line arguments (ignored by the platform's engines).</summary>
    public string? AdditionalBrowserArguments { get; set; }

    /// <summary>Gets or sets the preferred language (for example "en-US").</summary>
    public string? Language { get; set; }

    /// <summary>Gets or sets the minimum browser version (ignored).</summary>
    public string? TargetCompatibleBrowserVersion { get; set; }

    /// <summary>Gets or sets single sign-on with the system account (ignored).</summary>
    public bool AllowSingleSignOnUsingOSPrimaryAccount { get; set; }

    /// <summary>Gets or sets exclusive access to the user data folder (ignored).</summary>
    public bool ExclusiveUserDataFolderAccess { get; set; }

    /// <summary>Gets or sets custom crash reporting (ignored).</summary>
    public bool IsCustomCrashReportingEnabled { get; set; }

    /// <summary>Gets or sets tracking prevention (ignored).</summary>
    public bool EnableTrackingPrevention { get; set; } = true;

    /// <summary>Gets or sets browser extensions (not supported; ignored).</summary>
    public bool AreBrowserExtensionsEnabled { get; set; }

    /// <summary>Gets the custom schemes: their requests go to <see cref="CoreWebView2.WebResourceRequested"/>.</summary>
    public List<CoreWebView2CustomSchemeRegistration> CustomSchemeRegistrations { get; }
}

/// <summary>A custom URI scheme whose requests the application answers in <see cref="CoreWebView2.WebResourceRequested"/>.</summary>
public class CoreWebView2CustomSchemeRegistration
{
    /// <summary>Creates a registration.</summary>
    public CoreWebView2CustomSchemeRegistration(string schemeName)
    {
        SchemeName = schemeName ?? throw new ArgumentNullException(nameof(schemeName));
    }

    /// <summary>Gets the scheme name.</summary>
    public string SchemeName { get; }

    /// <summary>Gets or sets whether the scheme's pages are a secure context.</summary>
    public bool TreatAsSecure { get; set; }

    /// <summary>Gets or sets the origins allowed to load the scheme's resources.</summary>
    public List<string>? AllowedOrigins { get; set; }

    /// <summary>Gets or sets whether URIs of the scheme have an authority (host).</summary>
    public bool HasAuthorityComponent { get; set; }
}

/// <summary>Options of a controller: its profile.</summary>
public class CoreWebView2ControllerOptions
{
    /// <summary>Gets or sets the profile name (profiles have their own cookies and storage).</summary>
    public string? ProfileName { get; set; }

    /// <summary>Gets or sets whether nothing is stored (InPrivate).</summary>
    public bool IsInPrivateModeEnabled { get; set; }

    /// <summary>Gets or sets the script locale (ignored).</summary>
    public string? ScriptLocale { get; set; }

    /// <summary>Gets or sets the default background color.</summary>
    public System.Drawing.Color DefaultBackgroundColor { get; set; } = System.Drawing.Color.White;

    /// <summary>Gets or sets whether the host processes input first (ignored).</summary>
    public bool AllowHostInputProcessing { get; set; }
}

/// <summary>Thrown when no web engine is available (WebView2's "runtime not found").</summary>
public class WebView2RuntimeNotFoundException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WebView2RuntimeNotFoundException()
        : base("WPF NT: no web engine is available.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public WebView2RuntimeNotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    public WebView2RuntimeNotFoundException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>Creates the exception from its cause.</summary>
    public WebView2RuntimeNotFoundException(Exception inner)
        : base(inner?.Message, inner)
    {
    }
}

/// <summary>The NotSupportedException messages of members WPF NT's WebView2 does not have.</summary>
internal static class Unsupported
{
    internal static NotSupportedException Member(string member, string why)
        => new($"WPF NT: {member} is not supported: {why} (docs/WEBVIEW.md, \"Unsupported members\").");
}
