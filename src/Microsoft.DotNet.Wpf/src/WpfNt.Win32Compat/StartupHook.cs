// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

/// <summary>
/// The .NET startup hook of the Win32 compatibility layer (<c>DOTNET_STARTUP_HOOKS</c>, or <c>STARTUP_HOOKS</c> in a
/// runtimeconfig): the WPF NT desktop runtime's launcher (<c>wpf-nt</c>) names this assembly, so the layer is
/// installed before the application's <c>Main</c> runs, without changes to the application. It also starts the Windows
/// Forms activation (<see cref="WpfNt.Win32Compat.WindowsFormsActivation"/>): Windows Forms applications show their
/// forms through WPF NT.
/// </summary>
internal static class StartupHook
{
    /// <summary>Called by the runtime before the application's entry point.</summary>
    public static void Initialize()
    {
        WpfNt.Win32Compat.Win32Compat.Install();
        WpfNt.Win32Compat.WindowsFormsActivation.Install();
    }
}
