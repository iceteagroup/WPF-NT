// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// Makes winforms-nt (the managed Windows Forms, docs/INTEROP.md) draw through WPF NT in WPF NT applications without
    /// a call to <c>WindowsFormsHost.EnableWindowsFormsInterop()</c>: when winforms-nt is loaded on a thread that runs a
    /// WPF dispatcher, the bridge of <c>WindowsFormsIntegration</c> (when that assembly can be loaded) becomes
    /// winforms-nt's platform, so <c>MessageBox</c>, <c>Form.Show</c> and <c>Screen</c> calls of a WPF application are
    /// WPF NT windows and screens instead of winforms-nt's invisible headless platform.
    /// </summary>
    /// <remarks>
    /// Installed outside Win32 by the <c>Application</c> constructor and the first platform window; it then looks at the
    /// assemblies already loaded and at each one loaded later. It does nothing when winforms-nt already chose its
    /// platform (an explicit <c>Application.SetPlatform</c>, or a winforms-nt call before WPF NT started), and is off
    /// with the AppContext switch <c>WpfNt.WindowsForms.DisableAutomaticBridge</c>.
    /// </remarks>
    internal static class WinFormsInteropHook
    {
        internal const string DisableSwitch = "WpfNt.WindowsForms.DisableAutomaticBridge";

        private static int s_installed;
        private static int s_enabled;

        /// <summary>Installs the hook once (UI thread).</summary>
        internal static void EnsureInstalled()
        {
            if ((AppContext.TryGetSwitch(DisableSwitch, out bool disabled) && disabled)
                || Interlocked.Exchange(ref s_installed, 1) == 1)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (IsWinFormsNt(assembly))
                {
                    TryEnable();
                    break;
                }
            }
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            if (Volatile.Read(ref s_enabled) == 0 && IsWinFormsNt(args.LoadedAssembly))
            {
                TryEnable();
            }
        }

        /// <summary>
        /// winforms-nt's controls assembly: <c>System.Windows.Forms.NT</c>, or an older build named
        /// <c>System.Windows.Forms</c> that has winforms-nt's platform interface (Microsoft's Windows Forms has none).
        /// </summary>
        internal static bool IsWinFormsNt(Assembly assembly)
        {
            // Cheap test first: this runs for every assembly the application loads.
            if (assembly.FullName is not { } fullName || !fullName.StartsWith("System.Windows.Forms", StringComparison.Ordinal))
            {
                return false;
            }

            string name = assembly.GetName().Name;
            if (name == "System.Windows.Forms.NT")
            {
                return true;
            }

            if (name != "System.Windows.Forms" || assembly.IsDynamic)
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

        /// <summary>
        /// Asks WindowsFormsIntegration to install its bridge on this thread's dispatcher (or the application's). When
        /// winforms-nt was loaded on another thread than the dispatcher's, the bridge claims winforms-nt's platform on
        /// this thread, before it goes on: a dispatcher operation would come too late when the application's thread uses
        /// winforms-nt meanwhile (a <c>Screen</c> query), which then chooses its own, invisible platform.
        /// </summary>
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "WindowsFormsIntegration is optional; its entry point is kept by DynamicDependency.")]
        [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "WindowsFormsIntegration is optional; its entry point is kept by DynamicDependency.")]
        [DynamicDependency("TryEnableAutomatically", "System.Windows.Forms.Integration.WinFormsBridge", "WindowsFormsIntegration")]
        private static void TryEnable()
        {
            if (Volatile.Read(ref s_enabled) == 1)
            {
                return;
            }

            Dispatcher dispatcher = Dispatcher.FromThread(Thread.CurrentThread) ?? System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null)
            {
                return;
            }

            Type bridge;
            try
            {
                bridge = Assembly.Load(new AssemblyName("WindowsFormsIntegration")).GetType("System.Windows.Forms.Integration.WinFormsBridge", throwOnError: false);
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                // No bridge next to the application: winforms-nt keeps its own platform choice.
                return;
            }

            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo enable = bridge?.GetMethod("TryEnableAutomatically", Flags, Type.EmptyTypes);
            MethodInfo enableFor = bridge?.GetMethod("TryEnableAutomatically", Flags, [typeof(Dispatcher)]);
            if (enable is null && enableFor is null)
            {
                return;
            }

            void Run(MethodInfo method, object[] arguments)
            {
                try
                {
                    if (method.Invoke(null, arguments) is true)
                    {
                        Volatile.Write(ref s_enabled, 1);
                    }
                }
                catch (TargetInvocationException e)
                {
                    Trace.WriteLine($"WPF NT: the Windows Forms bridge could not be installed: {e.InnerException?.Message}");
                }
            }

            if (dispatcher.CheckAccess() && enable is not null)
            {
                Run(enable, null);
            }
            else if (enableFor is not null)
            {
                // On this thread, for the application's dispatcher (the bridge sets up the rest on its thread).
                Run(enableFor, [dispatcher]);
            }
            else
            {
                // An older bridge: it installs itself on the dispatcher's thread only.
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => Run(enable, null)));
            }
        }
    }
}
