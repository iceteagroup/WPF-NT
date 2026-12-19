// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using WpfNt.Platform.Headless;

namespace WpfNt.Platform;

/// <summary>
/// Selects and exposes the platform backend used by WPF.
/// </summary>
/// <remarks>
/// <para>
/// The platform is, in order: the one passed to <see cref="Use"/>; the one named by the <c>WpfNt.Platform</c>
/// AppContext switch or the <c>WPFNT_PLATFORM</c> environment variable (a short name, case-insensitive: Headless,
/// Windows (alias Win32), MacOS (alias Mac), X11, Wayland, Sdl, iOS, Android, Browser, Remote; or an assembly-qualified type
/// name); the first platform assembly next to the application that can run here (the native backend, then SDL; on
/// Linux the session's display decides, see <see cref="DefaultCandidates"/>).
/// </para>
/// <para>
/// A backend that is present but cannot run here throws <see cref="PlatformNotSupportedException"/> (no display, its
/// native library missing) and the next one is tried; any other exception is a bug and propagates. The headless
/// platform is used only when it is asked for or when there is no display at all (Linux and the BSDs without
/// <c>DISPLAY</c> and <c>WAYLAND_DISPLAY</c>, a Windows session that is not interactive): with a display and no backend
/// that can start, selection fails with the reasons instead of running an application nobody can see.
/// </para>
/// </remarks>
/// </remarks>
public static class PlatformServices
{
    private const string SwitchName = "WpfNt.Platform";
    private const string EnvironmentVariable = "WPFNT_PLATFORM";

    private static IPlatform? s_current;
    private static global::WpfNt.Web.WebDeviceModules? s_webDevice;

    /// <summary>Gets the platform backend, selecting it on first use.</summary>
    public static IPlatform Current
    {
        get
        {
            IPlatform? current = Volatile.Read(ref s_current);
            if (current is not null)
            {
                return current;
            }

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            IPlatform selected = SelectPlatform();
            if (Interlocked.CompareExchange(ref s_current, selected, null) is null)
            {
                // System.Drawing's screen coordinates follow the platform's (PlatformScreenCoordinates).
                SdmScreenCoordinates.OnPlatformChosen(selected);
            }

            Diagnostics.StartupTrace.AddDuration("platform_init", start);
            return s_current;
        }
    }

    /// <summary>
    /// Sets the platform backend. Call before any WPF object is created.
    /// </summary>
    public static void Use(IPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        Volatile.Write(ref s_current, platform);
        SdmScreenCoordinates.OnPlatformChosen(platform);
    }

    /// <summary>
    /// Gets the location features: the device's (<see cref="Device"/>), else the desktop platform's
    /// (<see cref="IPlatform.Geolocation"/>: Windows, macOS), else null. <c>WpfNt.Devices.Device.Geolocation</c> uses it.
    /// </summary>
    public static IPlatformGeolocation? Geolocation
    {
        get
        {
            if (Device?.Geolocation is { } geolocation)
            {
                return geolocation;
            }

            try
            {
                return Current.Geolocation;
            }
            catch (InvalidOperationException)
            {
                return null;   // no platform could start
            }
        }
    }

    /// <summary>
    /// Gets the device features of the platform (<see cref="IPlatform.Device"/>); for a platform that shows the
    /// application in a web page and has none of its own (the browser and remote backends), the page's
    /// (<c>navigator.share</c>, <c>navigator.geolocation</c>, <c>navigator.vibrate</c>, links, the page's storage); null
    /// on a desktop, or when no platform could start. <c>WpfNt.Devices.Device</c> uses it.
    /// </summary>
    public static IPlatformDevice? Device
    {
        get
        {
            IPlatform platform;
            try
            {
                platform = Current;
            }
            catch (InvalidOperationException)
            {
                return null;   // no platform could start
            }

            if (platform.Device is { } device)
            {
                return device;
            }

            if (platform.Browser is not { } page)
            {
                return null;
            }

            global::WpfNt.Web.WebDeviceModules? web = s_webDevice;
            if (web is null || web.Page != page)
            {
                s_webDevice = web = new global::WpfNt.Web.WebDeviceModules(page);
            }

            return web;
        }
    }

    /// <summary>
    /// Gets whether blocking calls work on the current platform (<see cref="IPlatform.BlockingCallsSupported"/>):
    /// false only in a web page whose browser has no JavaScript Promise Integration, and in the headless platform's
    /// "no nested loops" mode. Code that must run everywhere uses the asynchronous forms and need not look at it.
    /// </summary>
    public static bool BlockingCallsSupported => Current.BlockingCallsSupported;

    /// <summary>
    /// Throws <see cref="PlatformNotSupportedException"/> naming <paramref name="replacement"/> when blocking calls
    /// do not work on the current platform (<see cref="BlockingCallsSupported"/>). WPF's blocking methods call it first.
    /// </summary>
    /// <param name="api">The blocking method, such as "Window.ShowDialog".</param>
    /// <param name="replacement">Its asynchronous form, such as "await window.ShowDialogAsync()".</param>
    public static void ThrowIfBlockingUnsupported(string api, string replacement)
    {
        if (!BlockingCallsSupported)
        {
            throw new PlatformNotSupportedException(BlockingUnsupportedMessage(api, replacement));
        }
    }

    /// <summary>The message of the exception a blocking method throws where it cannot block.</summary>
    public static string BlockingUnsupportedMessage(string api, string replacement) =>
        $"{api} cannot block on this platform ({Current.Name}: the thread must return to its host, such as a browser without JavaScript Promise Integration). Use {replacement} instead; it works on every platform (docs/WASM.md).";

    /// <summary>
    /// Raised when the platform activates (true) or deactivates (false) the whole application, such as when a mobile
    /// application comes to the foreground or goes to the background. WPF's <c>Application</c> raises its
    /// <c>Activated</c> and <c>Deactivated</c> events from it (on Win32 it uses <c>WM_ACTIVATEAPP</c>). Any thread.
    /// </summary>
    public static event Action<bool>? ApplicationActivationChanged;

    /// <summary>Raises <see cref="ApplicationActivationChanged"/> (platform backends).</summary>
    public static void RaiseApplicationActivationChanged(bool active) => ApplicationActivationChanged?.Invoke(active);

    /// <summary>
    /// Gets or sets the receiver of WPF's automation events outside Win32 (a platform accessibility bridge), or null.
    /// </summary>
    public static IPlatformAutomationEvents? AutomationEvents { get; set; }

    private static string? RequestedPlatformName()
    {
        if (AppContext.GetData(SwitchName) is string name && name.Length > 0)
        {
            return name;
        }

        string? env = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return string.IsNullOrEmpty(env) ? null : env;
    }

    private static IPlatform SelectPlatform()
    {
        string? requested = RequestedPlatformName();
        string source = AppContext.GetData(SwitchName) is string { Length: > 0 } ? "the AppContext switch " + SwitchName : EnvironmentVariable;
        return Select(requested, source, DefaultCandidates(), HasDisplay(), CreateNamedPlatform);
    }

    /// <summary>
    /// The selection itself (tests call it with their own candidates and factory): the requested platform, else the
    /// first candidate that starts, else headless when there is no display, else an error with what was tried.
    /// <paramref name="create"/> returns null when the platform's assembly is not deployed.
    /// </summary>
    internal static IPlatform Select(string? requested, string source, string[] candidates, bool hasDisplay, Func<string, IPlatform?> create)
    {
        if (requested is not null)
        {
            string name = CanonicalName(requested);
            IPlatform? platform;
            try
            {
                platform = create(name);
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                throw new InvalidOperationException($"WPF NT: {source}={requested}, but the {name} platform cannot start here: {e.InnerException.Message}", e.InnerException);
            }

            return platform ?? throw new InvalidOperationException(name.Contains(',')
                ? $"WPF NT: {source}={requested}, but that type cannot be loaded (an assembly-qualified type name implementing IPlatform)."
                : $"WPF NT: {source}={requested}, but WpfNt.Platform.{name}.dll is not next to the application (docs/PACKAGING.md).");
        }

        // Platform assemblies declare their entry point with [assembly: WpfNtPlatform(typeof(...))].
        var tried = new System.Collections.Generic.List<string>();
        foreach (string candidate in candidates)
        {
            IPlatform? platform;
            try
            {
                platform = create(candidate);
            }
            catch (TargetInvocationException e) when (e.InnerException is PlatformNotSupportedException or DllNotFoundException)
            {
                // Present but cannot run here (no reachable display, its native library missing): the next one.
                tried.Add($"{candidate}: {e.InnerException!.Message}");
                continue;
            }

            if (platform is not null)
            {
                return platform;
            }

            tried.Add($"{candidate}: WpfNt.Platform.{candidate}.dll is not next to the application");
        }

        if (!hasDisplay || candidates.Length == 0)
        {
            // Nothing to show windows on (CI, SSH, a service): the headless platform.
            return new HeadlessPlatform();
        }

        throw new InvalidOperationException(
            "WPF NT: no platform backend can start, so the application would run without windows. Tried: " + string.Join("; ", tried)
            + $". Ship the backend for this system (docs/PACKAGING.md), or set {EnvironmentVariable}=Headless to run without a display.");
    }

    /// <summary>A short name as its assembly spells it (case-insensitive, WinForms-NT's names as aliases); other names as they are.</summary>
    internal static string CanonicalName(string name) => name.Trim().ToLowerInvariant() switch
    {
        "headless" => "Headless",
        "windows" or "win32" => "Windows",
        "macos" or "mac" or "osx" => "MacOS",
        "x11" => "X11",
        "wayland" => "Wayland",
        "sdl" or "sdl3" => "Sdl",
        "ios" => "iOS",
        "android" => "Android",
        "browser" or "wasm" => "Browser",
        "remote" => "Remote",
        _ => name.Trim(),
    };

    /// <summary>
    /// Whether windows can be shown at all: on Linux and the BSDs a session display (<c>DISPLAY</c> or
    /// <c>WAYLAND_DISPLAY</c>), on Windows an interactive session; macOS, mobile and the browser always.
    /// </summary>
    private static bool HasDisplay()
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
        {
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        }

        return !OperatingSystem.IsWindows() || Environment.UserInteractive;
    }

    internal static string[] DefaultCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            return ["Windows", "Sdl"];
        }

        // The native backend first, then SDL (when the application ships it). On X11 sessions the native X11 backend
        // (docs/PLAN.md 7.2, verified under Xfce, KWin, Mutter and openbox, HiDPI, several monitors, IBus and Fcitx);
        // on Wayland sessions the native Wayland backend, then X11 through XWayland, then SDL: a backend that cannot run
        // (no compositor answers, a required global is missing, its libraries are not installed) throws
        // PlatformNotSupportedException and the next one is tried. X11 comes before SDL because it is the backend
        // verified on desktops (drag and drop both ways, XIM input methods, several window managers and monitors),
        // while SDL's Wayland clipboard and drops are not verified and it has no drag source (docs/PLAN.md 7.2).
        // WPFNT_PLATFORM=Wayland, Sdl or X11 forces one.
        if (OperatingSystem.IsMacOS())
        {
            return ["MacOS", "Sdl"];
        }

        if (OperatingSystem.IsMacCatalyst())
        {
            return ["MacOS"];
        }

        if (OperatingSystem.IsIOS())
        {
            return ["iOS"];
        }

        if (OperatingSystem.IsAndroid())
        {
            return ["Android"];
        }

        // A web page (docs/WASM.md); BrowserApplication.Run/RunAsync set the platform themselves.
        if (OperatingSystem.IsBrowser())
        {
            return ["Browser"];
        }

        bool wayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        bool x11 = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
        return (wayland, x11) switch
        {
            (true, true) => ["Wayland", "X11", "Sdl"],
            (true, false) => ["Wayland", "Sdl"],
            (false, true) => ["X11", "Sdl"],
            _ => [],
        };
    }

    private static IPlatform? CreateNamedPlatform(string name)
    {
        if (string.Equals(name, "Headless", StringComparison.OrdinalIgnoreCase))
        {
            return new HeadlessPlatform();
        }

        Type? type = name.Contains(',') ? GetTypeByName(name) : FindPlatformType("WpfNt.Platform." + name);
        return type is null ? null : (IPlatform?)Activator.CreateInstance(type);
    }

    // A platform type named by the application (the AppContext switch or WPFNT_PLATFORM, an assembly-qualified name).
    [UnconditionalSuppressMessage("Trimming", "IL2057:UnrecognizedTypeName", Justification = "The type an application names must be kept by it: the WPF NT platform assemblies are rooted by eng/WPF-NT/WpfNt.Trimming.targets; another platform assembly is rooted by the application that names it.")]
    [UnconditionalSuppressMessage("Trimming", "IL2073:ReturnValueMismatch", Justification = "As above: a kept platform type keeps its public parameterless constructor (rooted assemblies keep all members).")]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    private static Type? GetTypeByName(string name) => Type.GetType(name, throwOnError: false);

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    private static Type? FindPlatformType(string assemblyName)
    {
        Assembly assembly;
        try
        {
            assembly = Assembly.Load(new AssemblyName(assemblyName));
        }
        catch (Exception e) when (e is System.IO.FileNotFoundException or System.IO.FileLoadException or BadImageFormatException)
        {
            return null;
        }

        return assembly.GetCustomAttributes<WpfNtPlatformAttribute>().FirstOrDefault()?.PlatformType;
    }
}

/// <summary>
/// Declares the <see cref="IPlatform"/> implementation of a platform assembly.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class WpfNtPlatformAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="WpfNtPlatformAttribute"/> class.</summary>
    public WpfNtPlatformAttribute([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type platformType) => PlatformType = platformType;

    /// <summary>Gets the type implementing <see cref="IPlatform"/>; it needs a public parameterless constructor.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type PlatformType { get; }
}
