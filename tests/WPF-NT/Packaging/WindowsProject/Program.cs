// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace WindowsProject;

/// <summary>
/// Checks what the WPF-NT SDK makes of a project written for Microsoft's WPF (WindowsProject.csproj). Prints one line per
/// check and returns the number of failures.
/// </summary>
internal static class Program
{
    private static int s_failures;

    [STAThread]
    private static int Main()
    {
        string here = AppContext.BaseDirectory;
        bool windows = OperatingSystem.IsWindows();

        Check("runs on .NET 10", Environment.Version.Major == 10, Environment.Version.ToString());
        Check("target framework name kept (item condition)", Net8Only.Name == "net8.0-windows", Net8Only.Name);
#if WINDOWS
        Check("WINDOWS is defined", true);
#else
        Check("WINDOWS is defined", false);
#endif
        Assembly wpf = typeof(System.Windows.Window).Assembly;
        Check("WPF is WPF NT's, next to the application", Path.GetDirectoryName(wpf.Location) == Path.TrimEndingDirectorySeparator(here), wpf.Location);
        Check("no Microsoft.WindowsDesktop.App framework", !File.ReadAllText(Path.Combine(here, "WindowsProject.runtimeconfig.json")).Contains("WindowsDesktop", StringComparison.Ordinal));

        // SystemEvents: dotnet/runtime's throws outside Windows; WPF NT's accepts handlers everywhere.
        UserPreferenceChangedEventHandler handler = (_, _) => { };
        SystemEvents.UserPreferenceChanged += handler;
        SystemEvents.UserPreferenceChanged -= handler;
        Check("Microsoft.Win32.SystemEvents accepts handlers", true);

        if (!windows)
        {
            Check("Win32 compatibility layer next to the application", File.Exists(Path.Combine(here, "WpfNt.Win32Compat.dll")) && Directory.GetFiles(here, "libwpfnt_win32compat.*").Length == 1);
            Check("startup hook declared", File.ReadAllText(Path.Combine(here, "WindowsProject.runtimeconfig.json")).Contains("\"STARTUP_HOOKS\": \"WpfNt.Win32Compat\"", StringComparison.Ordinal));
            Check("Win32 compatibility layer installed", AppDomain.CurrentDomain.GetAssemblies() is var loaded && Array.Exists(loaded, a => a.GetName().Name == "WpfNt.Win32Compat"));

            // The emulated registry: answers, and keeps what the application writes (in a temporary file here).
            Check("registry: Windows version", (string?)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild", null) == "19045");
            Check("registry: theme", Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null) is int);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\WpfNtWindowsProject"))
            {
                key.SetValue("Count", 7);
                Check("registry: write and read", key.GetValue("Count") is 7 && key.GetValueKind("Count") == RegistryValueKind.DWord);
            }

            Registry.CurrentUser.DeleteSubKeyTree(@"Software\WpfNtWindowsProject");
            Check("registry: delete", Registry.CurrentUser.OpenSubKey(@"Software\WpfNtWindowsProject") is null);
        }

#if TEST_WINFORMS
        WinForms.Check(Check, windows);
#endif
        Console.WriteLine(s_failures == 0 ? "WindowsProject: OK" : $"WindowsProject: {s_failures} failed");
        return s_failures;
    }

    internal static void Check(string what, bool ok, string? detail = null)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(detail is null ? string.Empty : " (" + detail + ")")}");
        if (!ok)
        {
            s_failures++;
        }
    }
}
