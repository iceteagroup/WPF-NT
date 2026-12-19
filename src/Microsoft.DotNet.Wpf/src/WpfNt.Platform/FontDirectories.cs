// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;

namespace WpfNt.Platform;

/// <summary>The directories where the operating system keeps fonts.</summary>
public static class FontDirectories
{
    /// <summary>Gets the usual font directories of the current operating system; the system directory first.</summary>
    public static IReadOnlyList<string> Default { get; } = Compute();

    private static string[] Compute()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            string windows = Environment.GetEnvironmentVariable("windir") ?? @"C:\Windows";
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return [Path.Combine(windows, "Fonts"), Path.Combine(local, "Microsoft", "Windows", "Fonts")];
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsIOS())
        {
            return ["/System/Library/Fonts", "/Library/Fonts", Path.Combine(home, "Library", "Fonts")];
        }

        if (OperatingSystem.IsAndroid())
        {
            return ["/system/fonts"];
        }

        string dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".local", "share");
        return ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(dataHome, "fonts"), Path.Combine(home, ".fonts")];
    }
}
