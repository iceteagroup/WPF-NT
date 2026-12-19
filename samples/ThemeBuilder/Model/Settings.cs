// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace ThemeBuilder;

/// <summary>The builder's settings: the recently opened files (in the user's application data folder).</summary>
public static class Settings
{
    private const int MaxRecent = 8;

    /// <summary>The folder of settings.json (WPF-NT/ThemeBuilder in the application data folder).</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WPF-NT", "ThemeBuilder");

    private static string File => Path.Combine(Folder, "settings.json");

    public static IReadOnlyList<string> Recent
    {
        get
        {
            try
            {
                return System.IO.File.Exists(File)
                    ? JsonSerializer.Deserialize<Data>(System.IO.File.ReadAllText(File))?.Recent ?? new List<string>()
                    : new List<string>();
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }
    }

    public static void AddRecent(string path)
    {
        var recent = Recent.Where(p => !string.Equals(p, path, StringComparison.Ordinal)).Prepend(path).Take(MaxRecent).ToList();
        try
        {
            Directory.CreateDirectory(Folder);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(new Data { Recent = recent }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience.
        }
    }

    private sealed class Data
    {
        public List<string> Recent { get; set; }
    }
}
