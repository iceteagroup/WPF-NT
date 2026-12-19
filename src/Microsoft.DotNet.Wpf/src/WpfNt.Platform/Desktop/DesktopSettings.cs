// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// The desktop settings that X11 and Wayland sessions share (pure logic, used by the X11 and Wayland backends): Pango
/// font descriptions (GNOME's <c>font-name</c>, XSETTINGS' <c>Gtk/FontName</c>), dark GTK theme names, and KDE
/// Plasma's accent color in <c>kdeglobals</c>.
/// </summary>
internal static class DesktopSettings
{
    /// <summary>Gets KDE Plasma's accent color (<c>kdeglobals</c>), read once, or null.</summary>
    internal static Rgb? KdeAccent => s_kdeAccent.Value;

    private static readonly Lazy<Rgb?> s_kdeAccent = new(ReadKdeAccent);

    private static Rgb? ReadKdeAccent()
    {
        try
        {
            string? config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(config))
            {
                string? home = Environment.GetEnvironmentVariable("HOME");
                if (string.IsNullOrEmpty(home))
                {
                    return null;
                }

                config = System.IO.Path.Combine(home, ".config");
            }

            string path = System.IO.Path.Combine(config, "kdeglobals");
            return System.IO.File.Exists(path) ? ParseKdeAccent(System.IO.File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Parses <c>AccentColor=r,g,b</c> (or <c>#rrggbb</c>) of the <c>[General]</c> section of KDE's <c>kdeglobals</c>.</summary>
    internal static Rgb? ParseKdeAccent(string text)
    {
        bool general = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                general = line == "[General]";
                continue;
            }

            if (!general || !line.StartsWith("AccentColor=", StringComparison.Ordinal))
            {
                continue;
            }

            string value = line["AccentColor=".Length..].Trim();
            if (value.StartsWith('#') && value.Length == 7 && int.TryParse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex))
            {
                return Rgb.FromRgb(hex);
            }

            string[] parts = value.Split(',');
            if (parts.Length >= 3
                && byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte r)
                && byte.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte g)
                && byte.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
            {
                return new Rgb(r, g, b);
            }
        }

        return null;
    }

    /// <summary>Whether a GTK theme name is a dark variant ("Adwaita-dark", "Yaru-dark", "Breeze Dark", ...).</summary>
    internal static bool IsDarkThemeName(string theme) =>
        theme.EndsWith("-dark", StringComparison.OrdinalIgnoreCase) || theme.EndsWith(" Dark", StringComparison.OrdinalIgnoreCase)
        || theme.EndsWith("_dark", StringComparison.OrdinalIgnoreCase) || theme.Contains("-dark-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses a Pango font description as XSETTINGS publishes it ("Cantarell 11", "Noto Sans Bold Italic 10"): the
    /// family, the size in points and the weight and style words before the size.
    /// </summary>
    internal static FontSetting? ParseFontName(string description)
    {
        string[] words = description.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return null;
        }

        double size = 9;
        int end = words.Length;
        if (double.TryParse(words[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
        {
            size = parsed;
            end--;
        }

        int weight = 400;
        bool italic = false;
        while (end > 1)
        {
            string word = words[end - 1].ToLowerInvariant();
            int? w = word switch
            {
                "thin" => 100,
                "ultra-light" or "extra-light" => 200,
                "light" => 300,
                "medium" => 500,
                "semi-bold" or "demi-bold" or "semibold" => 600,
                "bold" => 700,
                "ultra-bold" or "extra-bold" => 800,
                "heavy" or "black" => 900,
                "regular" or "normal" or "book" => 400,
                _ => null,
            };
            if (w is int value)
            {
                weight = value;
            }
            else if (word is "italic" or "oblique")
            {
                italic = true;
            }
            else
            {
                break;
            }

            end--;
        }

        string family = string.Join(' ', words, 0, end).TrimEnd(',');
        return family.Length == 0 ? null : new FontSetting(family, size, weight, italic);
    }
}
