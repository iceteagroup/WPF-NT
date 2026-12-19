// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MS.Internal.Text.TextInterface;

internal static class ModuleInitializer
{
    /// <summary>
    /// DirectWriteForwarder has a module constructor that implements
    /// the setting of the default DPI awareness for the process.
    /// We need to load DirectWriteForwarder the instant PresentationCore
    /// loads in order to ensure that this is set before any DPI sensitive
    /// operations are carried out.  To do this, we simply call LoadDwrite
    /// as the module constructor for DirectWriteForwarder would do this anyway.
    /// </summary>
#pragma warning disable CA2255
    [ModuleInitializer]
    public static void Initialize()
    {
        // WPF NT: DPI awareness and DirectWrite are Windows concerns; the platform layer handles them elsewhere.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        IsProcessDpiAware();

        DWriteLoader.LoadDWrite();

        AppDomain.CurrentDomain.ProcessExit += static (object sender, EventArgs e) =>
        {
            DWriteLoader.UnloadDWrite();
        };

        MS.Internal.NativeWPFDLLLoader.LoadDwrite();
    }
#pragma warning restore CA2255

    private static void IsProcessDpiAware()
    {
        bool disableDpiAware = false;

        // By default, Application is DPIAware.
        Assembly assemblyApp = Assembly.GetEntryAssembly();

        // Check if the Application has explicitly set DisableDpiAwareness attribute.
        if (assemblyApp != null && Attribute.IsDefined(assemblyApp, typeof(System.Windows.Media.DisableDpiAwarenessAttribute)))
        {
            disableDpiAware = true;
        }

        if (!disableDpiAware)
        {
            // WPF NT: with a platform backend (the native Windows backend, SDL) the process is per-monitor DPI aware (v2),
            // as Win32 applications declare in their manifest, rather than system aware with per-monitor threads (mixed
            // mode, where the title bar of a window on a monitor whose scale differs from the system DPI was taller than
            // a native window's). An application manifest that set the awareness first wins.
            if (!SetProcessDpiAwarenessContext_Internal(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
            {
                // DpiAware composition is enabled for this application.
                SetProcessDPIAware_Internal();
            }
        }

        // Only when DisableDpiAwareness attribute is set in Application assembly,
        // It will ignore the SetProcessDPIAware API call.
    }

    [DllImport("user32.dll", EntryPoint = "SetProcessDPIAware")]
    private static extern void SetProcessDPIAware_Internal();

    private const nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;

    [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext_Native(nint context);

    private static bool SetProcessDpiAwarenessContext_Internal(nint context)
    {
        try
        {
            return SetProcessDpiAwarenessContext_Native(context);
        }
        catch (EntryPointNotFoundException)
        {
            // Before Windows 10 1703.
            return false;
        }
    }
}
