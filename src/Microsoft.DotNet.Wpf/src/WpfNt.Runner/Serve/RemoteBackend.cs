// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;

namespace WpfNt.Runner.Serve;

/// <summary>
/// Where an application started with the remote backend (<c>WPFNT_PLATFORM=remote</c>: wpf-nt serve; docs/REMOTE.md)
/// finds it:
/// <list type="bullet">
/// <item>A compiled Windows build (wpf-nt run, on the WPF NT desktop runtime): WpfNt.Platform.Remote.dll of the
/// desktop runtime, an assembly of its Microsoft.WindowsDesktop.App framework, loaded by name with the rest of WPF NT.</item>
/// <item>An application built on WPF NT: its own copy (the samples and every desktop application built in this
/// repository reference it, eng/WPF-NT/WpfNtApp.targets; or the DLL next to it). Else the runner's copy (the desktop
/// runtime's, or remote/ next to the runner), as a startup hook (DOTNET_STARTUP_HOOKS): the runtime loads it before
/// the application's Main and it answers WPF NT's request for WpfNt.Platform.Remote by name. That copy is built against
/// the runner's WPF NT, so it serves applications built on the same WPF NT.</item>
/// </list>
/// </summary>
internal static class RemoteBackend
{
    /// <summary>The short name of the backend (WPFNT_PLATFORM).</summary>
    internal const string Platform = "remote";

    /// <summary>The assembly of the backend.</summary>
    internal const string AssemblyName = "WpfNt.Platform.Remote";

    internal const string FileName = AssemblyName + ".dll";

    /// <summary>The runner's copy of the backend (the desktop runtime's, else remote/ next to the runner), or null.</summary>
    internal static string? RunnerCopy(DesktopRuntime? runtime)
    {
        if (runtime is not null && runtime.Has(FileName))
        {
            return runtime.FrameworkFile(FileName);
        }

        string beside = Path.Combine(AppContext.BaseDirectory, "remote", FileName);
        return File.Exists(beside) ? beside : null;
    }

    /// <summary>
    /// Whether a WPF NT application has the backend itself: its deps.json lists it (the runtime finds it by name) or the
    /// DLL is next to it (WPF NT loads WpfNt.Platform.&lt;Name&gt; from the application's folder).
    /// </summary>
    internal static bool ShippedWith(string assembly)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(assembly))!;
        if (File.Exists(Path.Combine(folder, FileName)))
        {
            return true;
        }

        string deps = Path.ChangeExtension(assembly, ".deps.json");
        try
        {
            if (!File.Exists(deps))
            {
                return false;
            }

            string text = File.ReadAllText(deps);
            return text.Contains($"\"{AssemblyName}/", StringComparison.Ordinal) || text.Contains($"/{FileName}\"", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Checks that an application can get the backend, before it is started: null when it can, else why not.</summary>
    internal static string? Missing(string assembly, bool wpfNt, DesktopRuntime? runtime)
    {
        if (wpfNt)
        {
            return ShippedWith(assembly) || RunnerCopy(runtime) is not null
                ? null
                : $"'{Path.GetFileName(assembly)}' has no {FileName} (reference the backend, or ship it next to the application), and the runner has none either (its desktop runtime, or remote/ next to it).";
        }

        if (runtime is null)
        {
            return $"'{Path.GetFileName(assembly)}' is a Windows build: it runs on the WPF NT desktop runtime, which was not found (docs/RUNNER.md; WPFNT_RUNTIME).";
        }

        return runtime.Has(FileName)
            ? null
            : $"the desktop runtime {runtime.Root} has no {FileName}: make it again (eng/WPF-NT/make-desktop-runtime.sh) from a prebuilt with the remote backend.";
    }

    /// <summary>
    /// The start of a WPF NT application with the remote backend: WPFNT_PLATFORM=remote, and the runner's copy as a
    /// startup hook when the application does not have its own. A Windows build needs neither: wpf-nt run starts it on
    /// the desktop runtime, whose framework has the backend (only the variable is set).
    /// </summary>
    internal static void Prepare(ProcessStartInfo start, string assembly, bool wpfNt, DesktopRuntime? runtime)
    {
        start.Environment["WPFNT_PLATFORM"] = Platform;
        if (!wpfNt || ShippedWith(assembly) || RunnerCopy(runtime) is not { } hook)
        {
            return;
        }

        string? hooks = start.Environment.TryGetValue("DOTNET_STARTUP_HOOKS", out string? existing) ? existing : null;
        start.Environment["DOTNET_STARTUP_HOOKS"] = string.IsNullOrEmpty(hooks) ? hook : hooks + Path.PathSeparator + hook;
    }
}
