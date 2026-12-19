// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace WpfNt.Runner;

/// <summary>What this machine offers an application: its RID, a display, the platform backend, a web engine.</summary>
internal static unsafe class HostMachine
{
    /// <summary>The operating system, as RIDs name it: linux, osx, win.</summary>
    public static string Os { get; } = OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsWindows() ? "win" : "linux";

    public static string Rid { get; } = Os + "-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    /// <summary>The processor of this process, as RIDs name it: x64, arm64, x86, arm.</summary>
    public static string Processor { get; } = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public static string WebEngineName => OperatingSystem.IsMacOS() ? "WKWebView" : "WebKitGTK 4.1";

    private static string? Variable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    /// <summary>
    /// The platform backend WPF NT will select (WpfNt.Platform.PlatformServices): the one asked for
    /// (<c>--backend</c>, <c>WPFNT_PLATFORM</c>), else by the session: macOS, X11 on X11 sessions, on Wayland sessions
    /// the native Wayland backend (libwayland-client), else X11 through XWayland, else SDL3. Null: no display, WPF NT
    /// would run headless.
    /// </summary>
    public static string? Backend(string? requested, DesktopRuntime? runtime, out string why)
    {
        if (requested is not null)
        {
            why = "asked for";
            return requested;
        }

        if (OperatingSystem.IsMacOS())
        {
            why = "macOS";
            return runtime is null || runtime.Has("WpfNt.Platform.MacOS.dll") ? "MacOS" : "Sdl";
        }

        string? wayland = Variable("WAYLAND_DISPLAY"), x11 = Variable("DISPLAY");
        if (wayland is not null && (runtime is null || runtime.Has("WpfNt.Platform.Wayland.dll")) && WaylandAvailable())
        {
            why = $"Wayland session, WAYLAND_DISPLAY={wayland}";
            return "Wayland";
        }

        if (x11 is not null && (runtime is null || runtime.Has("WpfNt.Platform.X11.dll")))
        {
            why = wayland is not null ? $"Wayland session through XWayland, DISPLAY={x11}" : $"DISPLAY={x11}";
            return "X11";
        }

        if (wayland is not null || x11 is not null)
        {
            why = wayland is not null ? $"Wayland session, WAYLAND_DISPLAY={wayland}" : $"DISPLAY={x11}";
            return "Sdl";
        }

        why = "neither DISPLAY nor WAYLAND_DISPLAY is set";
        return null;
    }

    // The Wayland backend needs libwayland-client (and xkbcommon for keys; without it WPF NT falls back at run time).
    private static bool WaylandAvailable() => NativeLibrary.TryLoad("libwayland-client.so.0", out _);

    // The SDL backend needs SDL3: the runtime's own, or the system's.
    private static bool SdlAvailable(DesktopRuntime runtime)
    {
        if (!runtime.Has("WpfNt.Platform.Sdl.dll"))
        {
            return false;
        }

        string[] names = OperatingSystem.IsMacOS() ? ["libSDL3.dylib", "libSDL3.0.dylib"] : ["libSDL3.so.0", "libSDL3.so"];
        return names.Any(runtime.Has) || names.Any(n => NativeLibrary.TryLoad(n, out _));
    }

    /// <summary>The backends this runtime can be asked for with <c>--backend</c>.</summary>
    public static List<string> Backends(DesktopRuntime runtime)
    {
        var names = new List<string>();
        foreach (string name in new[] { "X11", "Wayland", "MacOS", "Sdl" })
        {
            if (runtime.Has($"WpfNt.Platform.{name}.dll") && (name != "Sdl" || SdlAvailable(runtime)))
            {
                names.Add(name);
            }
        }

        names.Add("Headless");
        if (runtime.Has("WpfNt.Platform.Remote.dll"))
        {
            names.Add("Remote");
        }

        return names;
    }

    /// <summary>
    /// Why no window can be shown, or null: on Linux without a display WPF NT would silently run headless, and the
    /// application would sit there without a window.
    /// </summary>
    public static string? DisplayProblem(string? requestedBackend, DesktopRuntime? runtime)
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || string.Equals(requestedBackend, "Headless", StringComparison.OrdinalIgnoreCase)
            || string.Equals(requestedBackend, "Remote", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? backend = Backend(requestedBackend, runtime, out _);
        const string Advice =
            "Start wpf-nt from a terminal of the desktop session, or under a virtual display (xvfb-run -a wpf-nt run ...);\n" +
            "--backend Headless runs the application without windows.";
        if (backend is null)
        {
            return "no display: neither DISPLAY nor WAYLAND_DISPLAY is set, so no window can be shown.\n" + Advice;
        }

        if (string.Equals(backend, "X11", StringComparison.OrdinalIgnoreCase))
        {
            if (Variable("DISPLAY") is not { } display)
            {
                return "the X11 backend needs DISPLAY, which is not set.\n" + Advice;
            }

            if (!NativeLibrary.TryLoad("libX11.so.6", out nint x11))
            {
                return "libX11.so.6 is not installed (the X11 backend needs it): install libx11-6 (Debian, Ubuntu) or libX11 (Fedora).";
            }

            try
            {
                var open = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(x11, "XOpenDisplay");
                var close = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(x11, "XCloseDisplay");
                nint connection = open(0);
                if (connection == 0)
                {
                    return $"cannot open the X display \"{display}\" (DISPLAY): no X server answers there, or it refuses this user.\n" + Advice;
                }

                close(connection);
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        if (string.Equals(backend, "Wayland", StringComparison.OrdinalIgnoreCase))
        {
            if (Variable("WAYLAND_DISPLAY") is not { } socket)
            {
                return "the Wayland backend needs WAYLAND_DISPLAY, which is not set.\n" + Advice;
            }

            if (!NativeLibrary.TryLoad("libwayland-client.so.0", out nint client))
            {
                return "libwayland-client.so.0 is not installed (the Wayland backend needs it): install libwayland-client0 (Debian, Ubuntu) or libwayland-client (Fedora).";
            }

            try
            {
                var connect = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(client, "wl_display_connect");
                var disconnect = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(client, "wl_display_disconnect");
                nint connection = connect(0);
                if (connection == 0)
                {
                    return $"cannot connect to the Wayland compositor \"{socket}\" (WAYLAND_DISPLAY): none listens there, or XDG_RUNTIME_DIR is not the session's.\n" + Advice;
                }

                disconnect(connection);
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        return null;
    }

    [DllImport("libc", EntryPoint = "confstr")]
    private static extern nuint ConfStr(int name, byte* buffer, nuint size);

    // macOS: the per-user temporary folder (/var/folders/xx/.../T/), what launchd puts in TMPDIR.
    private static string? DarwinUserTempDir()
    {
        const int CS_DARWIN_USER_TEMP_DIR = 65537;
        try
        {
            byte* buffer = stackalloc byte[1024];
            nuint length = ConfStr(CS_DARWIN_USER_TEMP_DIR, buffer, 1024);
            string? path = length is > 1 and <= 1024 ? Marshal.PtrToStringUTF8((nint)buffer) : null;
            return path is { Length: > 0 } && Directory.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gives the application's environment the temporary folders .NET's named mutexes need (a single-instance check
    /// is one; docs/RUNNER.md, "Troubleshooting"): they live in files under <c>TMPDIR</c> on macOS and under
    /// <c>XDG_RUNTIME_DIR</c> on Linux, with a folder under <c>~/.dotnet</c> when the variable is not set.
    /// <list type="bullet">
    /// <item>macOS: every process of a login session has <c>TMPDIR</c>; an environment without it (cron, <c>env -i</c>,
    /// some launchers) or with a folder that does not exist gets the user's temporary folder. Without it .NET 10.0.15
    /// decides between <c>TMPDIR</c> and the home folder from a buffer it has not written to, and <c>new Mutex(false,
    /// name)</c> then fails with "The system cannot open the device or file specified ... lstat("", ...)".</item>
    /// <item>Linux: an <c>XDG_RUNTIME_DIR</c> that names no folder (left over from another session) is taken away, so
    /// that .NET uses the home folder; one that exists is the user's business.</item>
    /// </list>
    /// Returns what was changed, for a warning; null when nothing was.
    /// </summary>
    public static string? PrepareTemporaryFolders(Dictionary<string, string> environment)
    {
        if (OperatingSystem.IsMacOS())
        {
            environment.TryGetValue("TMPDIR", out string? current);
            if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
            {
                return null;
            }

            string? folder = DarwinUserTempDir();
            if (folder is null)
            {
                // No per-user folder to be had: one of wpf-nt's own, which only this user can write to.
                folder = Path.Combine(Paths.CacheHome, "tmp");
                try
                {
                    Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return null;
                }
            }

            environment["TMPDIR"] = folder;
            return string.IsNullOrEmpty(current)
                ? $"TMPDIR is not set; the application gets TMPDIR={folder} (.NET keeps named mutexes there)."
                : $"TMPDIR={current} is not a folder; the application gets TMPDIR={folder} (.NET keeps named mutexes there).";
        }

        if (OperatingSystem.IsLinux() && environment.TryGetValue("XDG_RUNTIME_DIR", out string? runtime) && runtime.Length > 0 && !Directory.Exists(runtime))
        {
            environment.Remove("XDG_RUNTIME_DIR");
            return $"XDG_RUNTIME_DIR={runtime} is not a folder; the application runs without it (.NET's named mutexes would fail there).";
        }

        return null;
    }

    /// <summary>Why WebView2 content cannot be shown (what to install), or null when the platform's web engine is there.</summary>
    public static string? WebEngineProblem()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        // What WpfNt.Platform's WebKitGTK engine loads (Web/WebKitGtk/WebKitApi.cs).
        foreach (string name in new[] { "libwebkit2gtk-4.1.so.0", "libwebkit2gtk-4.1.so" })
        {
            if (NativeLibrary.TryLoad(name, out _))
            {
                return null;
            }
        }

        return "WebKitGTK 4.1 (libwebkit2gtk-4.1.so.0) is not installed: web content shows an error instead.\n" +
               "Install it: sudo apt install libwebkit2gtk-4.1-0 (Debian, Ubuntu), sudo dnf install webkit2gtk4.1 (Fedora).";
    }
}
