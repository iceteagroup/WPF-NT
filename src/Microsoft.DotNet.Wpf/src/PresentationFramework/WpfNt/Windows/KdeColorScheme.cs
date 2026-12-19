// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace MS.Internal.WpfNt.Windows
{
    /// <summary>
    /// The KDE Plasma desktop and its color scheme, for the Breeze theme (PresentationFramework.Breeze): whether the
    /// session is a KDE session (<c>ThemeMode="Native"</c> picks Breeze there), and the colors of the user's scheme
    /// from <c>kdeglobals</c> (<c>[Colors:View]</c>, <c>[Colors:Window]</c>, <c>[Colors:Button]</c>...), which
    /// replace the Breeze palette when the theme follows the system (<c>"Breeze"</c>, <c>"Native"</c>).
    /// </summary>
    /// <remarks>
    /// The Breeze theme names its palette after KDE's color roles: the color <c>Breeze.&lt;Set&gt;.&lt;Role&gt;</c>
    /// (<c>Breeze.View.BackgroundNormal</c>) and the brush <c>Breeze.&lt;Set&gt;.&lt;Role&gt;Brush</c>; its styles
    /// use the brushes as dynamic resources, so replacing them in the loaded dictionary restyles every control. The
    /// colors derived from roles (the theme's tokens such as <c>Breeze.ViewBackground</c>, and the palette names of the
    /// modern controls) are listed in the string resource <c>Breeze.Roles</c>
    /// (<c>"ChipLabel.Success=View.ForegroundPositive;..."</c>), written by eng/WPF-NT/generate-desktop-themes.py.
    /// </remarks>
    internal static class KdeColorScheme
    {
        /// <summary>The color sets of a KDE color scheme the Breeze theme uses.</summary>
        internal static readonly string[] Sets = { "View", "Window", "Button", "Selection", "Tooltip", "Header", "Complementary" };

        /// <summary>The color roles of each set.</summary>
        internal static readonly string[] Roles =
        {
            "BackgroundNormal", "BackgroundAlternate", "ForegroundNormal", "ForegroundInactive", "ForegroundActive",
            "ForegroundLink", "ForegroundVisited", "ForegroundNegative", "ForegroundNeutral", "ForegroundPositive",
            "DecorationFocus", "DecorationHover",
        };

        // The system colors the Breeze theme defines, by role (kept in step with the generator's SYSTEM_COLORS).
        private static readonly (ResourceKey Key, string Role)[] s_systemColors =
        {
            (SystemColors.WindowBrushKey, "View.BackgroundNormal"),
            (SystemColors.WindowTextBrushKey, "View.ForegroundNormal"),
            (SystemColors.ControlBrushKey, "Window.BackgroundNormal"),
            (SystemColors.ControlTextBrushKey, "Window.ForegroundNormal"),
            (SystemColors.GrayTextBrushKey, "Window.ForegroundInactive"),
            (SystemColors.HighlightBrushKey, "Selection.BackgroundNormal"),
            (SystemColors.HighlightTextBrushKey, "Selection.ForegroundNormal"),
            (SystemColors.InactiveSelectionHighlightBrushKey, "Selection.BackgroundAlternate"),
            (SystemColors.InactiveSelectionHighlightTextBrushKey, "View.ForegroundNormal"),
            (SystemColors.MenuBrushKey, "Window.BackgroundNormal"),
            (SystemColors.MenuTextBrushKey, "Window.ForegroundNormal"),
            (SystemColors.InfoBrushKey, "Tooltip.BackgroundNormal"),
            (SystemColors.InfoTextBrushKey, "Tooltip.ForegroundNormal"),
            (SystemColors.HotTrackBrushKey, "View.ForegroundLink"),
        };

        private static string s_cachedPath;
        private static DateTime s_cachedTime;
        private static Dictionary<string, Color> s_cached;

        /// <summary>
        /// Whether this is a KDE Plasma session (Linux and the BSDs): <c>XDG_CURRENT_DESKTOP</c> names KDE, or
        /// <c>KDE_FULL_SESSION</c> is set.
        /// </summary>
        internal static bool IsKdeDesktop()
        {
            if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
            {
                return false;
            }

            string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
            if (!string.IsNullOrEmpty(desktop))
            {
                foreach (string name in desktop.Split(':'))
                {
                    if (string.Equals(name.Trim(), "KDE", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            return string.Equals(Environment.GetEnvironmentVariable("KDE_FULL_SESSION"), "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The user's color scheme ("Window.BackgroundNormal" to its color), or null where <c>kdeglobals</c> has none
        /// (no <c>[Colors:Window]</c> background) or cannot be read. Read again when the file changes.
        /// </summary>
        internal static Dictionary<string, Color> Load()
        {
            try
            {
                string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrEmpty(config))
                {
                    string home = Environment.GetEnvironmentVariable("HOME");
                    if (string.IsNullOrEmpty(home))
                    {
                        return null;
                    }

                    config = Path.Combine(home, ".config");
                }

                string path = Path.Combine(config, "kdeglobals");
                if (!File.Exists(path))
                {
                    return null;
                }

                DateTime time = File.GetLastWriteTimeUtc(path);
                if (path != s_cachedPath || time != s_cachedTime)
                {
                    s_cached = Parse(File.ReadAllText(path));
                    s_cachedPath = path;
                    s_cachedTime = time;
                }

                return s_cached;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Parses the <c>[Colors:&lt;Set&gt;]</c> sections of a <c>kdeglobals</c> file (<c>Role=r,g,b</c> or
        /// <c>#rrggbb</c>). Null without a <c>[Colors:Window]</c> <c>BackgroundNormal</c>.
        /// </summary>
        internal static Dictionary<string, Color> Parse(string text)
        {
            var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
            string set = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith('['))
                {
                    set = null;
                    if (line.StartsWith("[Colors:", StringComparison.Ordinal) && line.EndsWith(']'))
                    {
                        string name = line.Substring("[Colors:".Length, line.Length - "[Colors:".Length - 1);
                        set = Array.IndexOf(Sets, name) >= 0 ? name : null;
                    }

                    continue;
                }

                int equals = line.IndexOf('=');
                if (set is null || equals <= 0)
                {
                    continue;
                }

                string role = line.Substring(0, equals).Trim();
                if (Array.IndexOf(Roles, role) >= 0 && TryParseColor(line.Substring(equals + 1).Trim(), out Color color))
                {
                    colors[set + "." + role] = color;
                }
            }

            return colors.ContainsKey("Window.BackgroundNormal") ? colors : null;
        }

        /// <summary>Whether a scheme is light: its window background is lighter than mid-gray.</summary>
        internal static bool IsLight(Dictionary<string, Color> scheme)
        {
            Color c = scheme["Window.BackgroundNormal"];
            return (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B) >= 128;
        }

        /// <summary>
        /// Replaces the palette of a loaded Breeze theme dictionary with the scheme's colors: the role colors
        /// (<c>Breeze.View.BackgroundNormal</c>) and brushes (<c>...Brush</c>), the colors the string resource
        /// <c>Breeze.Roles</c> derives from roles (<c>"Breeze.Border=Window.ForegroundNormal@0.2;..."</c>: the theme's
        /// tokens and the palette names of the modern controls, with their brushes where the dictionary has them), and
        /// the system colors.
        /// </summary>
        internal static void Apply(ResourceDictionary dictionary, Dictionary<string, Color> scheme)
        {
            foreach ((string role, Color color) in scheme)
            {
                Set(dictionary, "Breeze." + role, color);
            }

            if (dictionary.Contains("Breeze.Roles") && dictionary["Breeze.Roles"] is string roles)
            {
                foreach (string entry in roles.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    int equals = entry.IndexOf('=');
                    if (equals > 0 && TryResolve(scheme, entry.Substring(equals + 1), out Color color))
                    {
                        Set(dictionary, entry.Substring(0, equals), color);
                    }
                }
            }

            foreach ((ResourceKey key, string role) in s_systemColors)
            {
                if (scheme.TryGetValue(role, out Color color) && dictionary.Contains(key))
                {
                    dictionary[key] = Frozen(color);
                }
            }

            dictionary["ModernTheme.IsDark"] = !IsLight(scheme);
        }

        // "Set.Role" or "Set.Role@alpha" (the role's color with that opacity).
        internal static bool TryResolve(Dictionary<string, Color> scheme, string spec, out Color color)
        {
            int at = spec.IndexOf('@');
            string role = at < 0 ? spec : spec.Substring(0, at);
            if (!scheme.TryGetValue(role, out color))
            {
                return false;
            }

            if (at >= 0 && double.TryParse(spec.AsSpan(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double alpha))
            {
                color = Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * color.A), color.R, color.G, color.B);
            }

            return true;
        }

        // The color "key" and, where the dictionary has it, the brush "key" + "Brush".
        private static void Set(ResourceDictionary dictionary, string key, Color color)
        {
            if (dictionary.Contains(key))
            {
                dictionary[key] = color;
            }

            if (dictionary.Contains(key + "Brush"))
            {
                dictionary[key + "Brush"] = Frozen(color);
            }
        }

        private static SolidColorBrush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static bool TryParseColor(string value, out Color color)
        {
            color = default;
            if (value.StartsWith('#') && value.Length == 7
                && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex))
            {
                color = Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
                return true;
            }

            string[] parts = value.Split(',');
            if (parts.Length >= 3
                && byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte r)
                && byte.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte g)
                && byte.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
            {
                color = Color.FromRgb(r, g, b);
                return true;
            }

            return false;
        }
    }
}
