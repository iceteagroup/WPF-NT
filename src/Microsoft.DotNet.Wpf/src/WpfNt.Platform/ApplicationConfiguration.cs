// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WpfNt.Platform;

/// <summary>
/// Whether the application has a .NET configuration file (<c>App.config</c>, built as <c>&lt;assembly&gt;.dll.config</c>)
/// or the runtime a <c>machine.config</c>, the files <c>System.Configuration.ConfigurationManager.AppSettings</c> reads.
/// </summary>
/// <remarks>
/// WPF reads its compatibility preferences from the application settings when its first types are initialized
/// (<c>BaseCompatibilityPreferences</c>, <c>CoreCompatibilityPreferences</c>, <c>FrameworkCompatibilityPreferences</c>).
/// Without either file the settings are empty, and setting up the configuration system to find that out took about
/// 0.1 s of every start (docs/PERFORMANCE.md, "Startup"): WPF NT then uses an empty collection instead.
/// </remarks>
public static class ApplicationConfiguration
{
    private static readonly bool s_mayHaveSettings = Compute();

    /// <summary>
    /// Gets whether <c>ConfigurationManager.AppSettings</c> can have settings: false when neither the application's
    /// configuration file nor the runtime's <c>machine.config</c> exists (and no other file was named with
    /// <c>APP_CONFIG_FILE</c>).
    /// </summary>
    public static bool MayHaveSettings => s_mayHaveSettings;

    private static bool Compute()
    {
        try
        {
            // A configuration file named by the host (as ConfigurationManager's ClientConfigPaths reads it).
            if (AppDomain.CurrentDomain.GetData("APP_CONFIG_FILE") is string external && external.Length > 0)
            {
                return true;
            }

            string? entry = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(entry) || File.Exists(entry + ".config"))
            {
                return true;
            }

            if (Environment.ProcessPath is { Length: > 0 } process && File.Exists(process + ".config"))
            {
                return true;
            }

            string runtime = RuntimeEnvironment.GetRuntimeDirectory();
            return File.Exists(Path.Combine(runtime, "Config", "machine.config")) || File.Exists(Path.Combine(runtime, "config", "machine.config"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return true;
        }
    }
}
