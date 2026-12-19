// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;

namespace WpfNt.Win32Compat;

/// <summary>
/// Makes Windows Forms applications built for Windows show their forms through WPF NT on the desktop runtime
/// (docs/COMPATIBILITY.md, "Windows Forms"). The runtime carries winforms-nt as <c>System.Windows.Forms</c> and the
/// WPF/WinForms bridge (<c>WindowsFormsIntegration</c>); in a WPF application PresentationFramework installs the bridge
/// when winforms-nt is loaded (docs/INTEROP.md, "Applications"), but a Windows Forms application never loads WPF. So
/// the runtime's startup hook watches for winforms-nt and, when it is loaded, asks the bridge to install itself on the
/// loading thread (<c>WinFormsBridge.TryEnableForWindowsFormsApplication</c>), which then runs a WPF dispatcher.
/// </summary>
/// <remarks>
/// It also lets references to Microsoft's <c>System.Windows.Forms</c> (version 4.0.0.0 to 10.0.0.0) bind to winforms-nt's
/// (version 1.0.0.0, from the WinForms-NT package): <see cref="OnResolving"/>.
/// Off on Windows, when the AppContext switch <c>WpfNt.WindowsForms.DisableAutomaticBridge</c> is set, and when
/// <c>WindowsFormsIntegration</c> cannot be loaded. The bridge declines when winforms-nt already chose its platform or
/// a WPF <c>Application</c> exists (then WPF's own hook decides).
/// </remarks>
internal static class WindowsFormsActivation
{
    internal const string DisableSwitch = "WpfNt.WindowsForms.DisableAutomaticBridge";

    private static int s_installed;
    private static int s_done;

    /// <summary>Starts watching for winforms-nt (once per process).</summary>
    internal static void Install()
    {
        if (OperatingSystem.IsWindows()
            || (AppContext.TryGetSwitch(DisableSwitch, out bool disabled) && disabled)
            || Interlocked.Exchange(ref s_installed, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
        AssemblyLoadContext.Default.Resolving += OnResolving;
    }

    [ThreadStatic]
    private static bool t_resolving;

    /// <summary>
    /// winforms-nt comes from its NuGet package (WinForms-NT), whose <c>System.Windows.Forms</c> is version 1.0.0.0, and
    /// applications built on Windows reference Microsoft's (4.0.0.0 to 10.0.0.0). The default binder refuses an assembly
    /// older than the reference; it then asks here, and the reference is given the <c>System.Windows.Forms</c> the
    /// application has (the runtime's Windows Forms add-on, or the package next to the application) when it is
    /// winforms-nt.
    /// </summary>
    private static Assembly? OnResolving(AssemblyLoadContext context, AssemblyName name)
    {
        if (name.Name != "System.Windows.Forms" || name.Version is null || t_resolving)
        {
            return null;
        }

        t_resolving = true;
        try
        {
            Assembly assembly = context.LoadFromAssemblyName(new AssemblyName("System.Windows.Forms"));
            return IsWinFormsNt(assembly) ? assembly : null;
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return null;
        }
        finally
        {
            t_resolving = false;
        }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
    {
        if (Volatile.Read(ref s_done) != 0 || !IsWinFormsNt(args.LoadedAssembly) || Interlocked.Exchange(ref s_done, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        Activate(args.LoadedAssembly.GetName().Name);
    }

    /// <summary>
    /// winforms-nt's controls assembly: <c>System.Windows.Forms.NT</c>, or <c>System.Windows.Forms</c> with winforms-nt's
    /// platform interface (Microsoft's Windows Forms has none).
    /// </summary>
    internal static bool IsWinFormsNt(Assembly assembly)
    {
        if (assembly.IsDynamic || assembly.FullName is not { } fullName || !fullName.StartsWith("System.Windows.Forms", StringComparison.Ordinal))
        {
            return false;
        }

        string? name = assembly.GetName().Name;
        if (name == "System.Windows.Forms.NT")
        {
            return true;
        }

        if (name != "System.Windows.Forms")
        {
            return false;
        }

        try
        {
            return assembly.GetType("System.Windows.Forms.Platform.IPlatform", throwOnError: false) is not null;
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        {
            return false;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "WindowsFormsIntegration is optional; its entry point is kept by DynamicDependency.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "WindowsFormsIntegration is optional; its entry point is kept by DynamicDependency.")]
    [DynamicDependency("TryEnableForWindowsFormsApplication", "System.Windows.Forms.Integration.WinFormsBridge", "WindowsFormsIntegration")]
    private static void Activate(string? loaded)
    {
        try
        {
            Type? bridge = Assembly.Load(new AssemblyName("WindowsFormsIntegration")).GetType("System.Windows.Forms.Integration.WinFormsBridge", throwOnError: false);
            MethodInfo? enable = bridge?.GetMethod("TryEnableForWindowsFormsApplication", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
            if (enable is null)
            {
                Trace.Write("Windows Forms: WindowsFormsIntegration has no TryEnableForWindowsFormsApplication; winforms-nt keeps its own platform");
                return;
            }

            bool installed = enable.Invoke(null, null) is true;
            Trace.Write(installed ? $"Windows Forms: {loaded} loaded; the WPF NT bridge is winforms-nt's platform (thread {Environment.CurrentManagedThreadId})" : "Windows Forms: the WPF NT bridge declined (a WPF Application decides, or winforms-nt has a platform)");
        }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            // No bridge in the runtime: winforms-nt keeps its own platform choice.
        }
        catch (TargetInvocationException e)
        {
            Trace.Write($"Windows Forms: the bridge could not be installed: {e.InnerException?.Message}");
        }
    }
}
