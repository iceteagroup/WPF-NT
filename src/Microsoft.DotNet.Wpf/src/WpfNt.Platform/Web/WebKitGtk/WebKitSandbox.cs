// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using static WpfNt.Platform.Web.WebKitGtk.WebKitApi;

namespace WpfNt.Platform.Web.WebKitGtk;

/// <summary>
/// Tests whether WebKit's sandbox (<see cref="NativeUI.WebViewSandbox"/>) can start on this computer, before WebKit starts
/// it. It is made with bubblewrap (<c>bwrap</c>), which needs unprivileged user namespaces; where these are not allowed
/// (Ubuntu 24.04 restricts them with AppArmor) WebKit ends the whole process (<c>g_error</c>), which nothing in the
/// application can catch. The engine reports the reason instead (docs/WEBVIEW.md).
/// </summary>
internal static class WebKitSandbox
{
    /// <summary>The program WebKit starts, by its full path (a build option of WebKit; distributions use this one).</summary>
    private const string Bubblewrap = "/usr/bin/bwrap";

    private const string AppArmorRestriction = "/proc/sys/kernel/apparmor_restrict_unprivileged_userns";

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(5);

    private static readonly Lazy<string?> s_problem = new(FindProblem);

    /// <summary>Gets why the sandbox cannot start, with what to do, or null when it can (tested once; WebKitGTK is loaded).</summary>
    internal static string? Problem => s_problem.Value;

    private static string? FindProblem()
    {
        if (!UsesBubblewrap(GetEnvironment, File.Exists) || !File.Exists(Bubblewrap))
        {
            return null;
        }

        string? error = Probe(Arguments(GetEnvironment));
        return error is null ? null : Describe(error, IsRestrictedByAppArmor());
    }

    // The native environment, which WebKit reads (Environment.SetEnvironmentVariable does not change it).
    private static unsafe string? GetEnvironment(string name)
    {
        fixed (byte* n = Utf8(name))
        {
            return FromUtf8(g_getenv(n));
        }
    }

    /// <summary>
    /// Whether WebKit starts bubblewrap, as WebKit decides it (WTF's Sandbox.cpp, WebProcessPoolGLib.cpp): not in
    /// Flatpak and Snap, not when its sandbox was turned off, and in a Podman container only after a test of its own.
    /// </summary>
    internal static bool UsesBubblewrap(Func<string, string?> getEnvironment, Func<string, bool> fileExists)
        => getEnvironment("WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS") is null or "0"
            && !fileExists("/.flatpak-info")
            && !fileExists("/run/.containerenv")
            && (getEnvironment("SNAP") is null || getEnvironment("SNAP_NAME") is null || getEnvironment("SNAP_REVISION") is null);

    /// <summary>A sandbox with the namespaces of WebKit's web process, around a program that does nothing.</summary>
    internal static List<string> Arguments(Func<string, string?> getEnvironment)
    {
        List<string> arguments =
        [
            "--ro-bind", "/usr", "/usr", "--ro-bind-try", "/lib", "/lib", "--ro-bind-try", "/lib64", "/lib64",
            "--dev", "/dev", "--proc", "/proc", "--unshare-uts", "--unshare-pid",
        ];

        // The web process keeps the network for an X server over TCP and for the remote inspector.
        if (getEnvironment("DISPLAY") is null or "" or [':', ..]
            && getEnvironment("WEBKIT_INSPECTOR_SERVER") is null && getEnvironment("WEBKIT_INSPECTOR_HTTP_SERVER") is null)
        {
            arguments.Add("--unshare-net");
        }

        arguments.AddRange(["--", "/usr/bin/true"]);
        return arguments;
    }

    /// <summary>The message for bubblewrap's <paramref name="error"/>.</summary>
    internal static string Describe(string error, bool restrictedByAppArmor)
    {
        string start = $"WPF NT: WebKit's sandbox cannot start on this computer ({error}). ";
        return restrictedByAppArmor
            ? start + "AppArmor does not allow it, as on Ubuntu 24.04. Turn NativeUI.WebViewSandbox off, or install Ubuntu's profile and start the application again: "
                + "sudo apt install apparmor-profiles && sudo cp /usr/share/apparmor/extra-profiles/bwrap-userns-restrict /etc/apparmor.d/ "
                + "&& sudo apparmor_parser -r /etc/apparmor.d/bwrap-userns-restrict"
            : start + "It uses bubblewrap (bwrap), which needs unprivileged user namespaces: turn NativeUI.WebViewSandbox off, or allow them and start the application again.";
    }

    private static bool IsRestrictedByAppArmor()
    {
        try
        {
            return File.ReadAllText(AppArmorRestriction).Trim() is not "0";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs bubblewrap. Returns what it wrote when it failed, <see langword="null"/> when it worked or when there is no
    /// answer (it did not start or did not end in time): WebKit is then used as without the test.
    /// </summary>
    private static string? Probe(List<string> arguments)
    {
        try
        {
            using Process process = new() { StartInfo = new(Bubblewrap, arguments) { RedirectStandardError = true, UseShellExecute = false } };
            process.Start();
            Task<string> output = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(s_timeout))
            {
                process.Kill();
                return null;
            }

            if (process.ExitCode == 0)
            {
                return null;
            }

            string error = output.Wait(s_timeout) ? output.Result.Trim() : string.Empty;
            return error.Length > 0 ? error : $"bwrap: exit code {process.ExitCode}";
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
