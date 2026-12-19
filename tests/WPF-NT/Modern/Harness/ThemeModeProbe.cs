// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>WpfNt.Modern.Tests --theme-mode-probe &lt;mode&gt;</c>: sets <c>Application.ThemeMode</c> right after
/// <c>new Application()</c>, before any window, InitializeComponent or Run (as an application's Main can), and prints
/// the theme dictionary Application.Resources then has. The platform is selected as an application's is (no
/// <c>PlatformServices.Use</c>).
/// </summary>
internal static class ThemeModeProbe
{
    internal const string Argument = "--theme-mode-probe";

    internal static int Run(string mode)
    {
        try
        {
            var app = new Application();
            app.ThemeMode = new ThemeMode(mode);
            string source = app.Resources.MergedDictionaries.Count > 0 ? app.Resources.MergedDictionaries[0].Source?.ToString() ?? "(no source)" : "(none)";
            Console.WriteLine($"PROBE ok {app.ThemeMode.Value} {source}");
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            Console.WriteLine($"PROBE {e.GetType().Name}: {e.Message}");
        }

        return 0;
    }
}
