// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.Win32
{
    /// <summary>
    /// The values WPF NT's registry answers without a stored value: what Windows applications read most. The theme
    /// (<c>Themes\Personalize</c> AppsUseLightTheme / SystemUsesLightTheme, <c>Themes</c> CurrentTheme) and the accent
    /// color (<c>DWM</c> ColorizationColor / AccentColor, <c>Explorer\Accent</c> AccentPalette) come from WPF NT's platform
    /// when they are read; the Windows version is the one the Win32 compatibility layer reports (Windows 10 22H2, build
    /// 19045: docs/COMPATIBILITY.md, "Reported Windows version"); .NET Framework 4.8.1 is reported installed.
    /// </summary>
    internal static class RegistryDefaults
    {
        private const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string Themes = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes";
        private const string Dwm = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM";
        private const string Accent = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
        private const string NtCurrentVersion = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        private const string NetFramework = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full";

        private static readonly Dictionary<string, (string Name, RegistryValueKind Kind, Func<object> Value)[]> s_values = new(StringComparer.OrdinalIgnoreCase)
        {
            [Personalize] =
            [
                ("AppsUseLightTheme", RegistryValueKind.DWord, () => Dark() ? 0 : 1),
                ("SystemUsesLightTheme", RegistryValueKind.DWord, () => Dark() ? 0 : 1),
                ("EnableTransparency", RegistryValueKind.DWord, () => 1),
                ("ColorPrevalence", RegistryValueKind.DWord, () => 0),
            ],
            [Themes] =
            [
                ("CurrentTheme", RegistryValueKind.String, () => Dark() ? @"C:\Windows\resources\Themes\dark.theme" : @"C:\Windows\resources\Themes\aero.theme"),
            ],
            [Dwm] =
            [
                ("ColorizationColor", RegistryValueKind.DWord, () => unchecked((int)(0xC4000000u | Argb(AccentColor()))) ),
                ("AccentColor", RegistryValueKind.DWord, () => unchecked((int)(0xFF000000u | Abgr(AccentColor())))),
                ("ColorPrevalence", RegistryValueKind.DWord, () => 0),
                ("EnableWindowColorization", RegistryValueKind.DWord, () => 0),
            ],
            [Accent] =
            [
                ("AccentPalette", RegistryValueKind.Binary, () => Palette(AccentColor())),
                ("AccentColorMenu", RegistryValueKind.DWord, () => unchecked((int)(0xFF000000u | Abgr(AccentColor())))),
                ("StartColorMenu", RegistryValueKind.DWord, () => unchecked((int)(0xFF000000u | Abgr(Shade(AccentColor(), -0.5))))),
            ],
            [NtCurrentVersion] =
            [
                ("ProductName", RegistryValueKind.String, () => "Windows 10 Pro"),
                ("EditionID", RegistryValueKind.String, () => "Professional"),
                ("InstallationType", RegistryValueKind.String, () => "Client"),
                ("CurrentVersion", RegistryValueKind.String, () => "6.3"),
                ("CurrentMajorVersionNumber", RegistryValueKind.DWord, () => 10),
                ("CurrentMinorVersionNumber", RegistryValueKind.DWord, () => 0),
                ("CurrentBuild", RegistryValueKind.String, () => "19045"),
                ("CurrentBuildNumber", RegistryValueKind.String, () => "19045"),
                ("DisplayVersion", RegistryValueKind.String, () => "22H2"),
                ("ReleaseId", RegistryValueKind.String, () => "2009"),
                ("UBR", RegistryValueKind.DWord, () => 0),
            ],
            [NetFramework] =
            [
                ("Release", RegistryValueKind.DWord, () => 533320),
                ("Version", RegistryValueKind.String, () => "4.8.09032"),
                ("Install", RegistryValueKind.DWord, () => 1),
            ],
        };

        /// <summary>Whether a key exists by default (one with values, or a parent of one).</summary>
        internal static bool KeyExists(string path) =>
            s_values.Keys.Any(k => string.Equals(k, path, StringComparison.OrdinalIgnoreCase) || k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase));

        /// <summary>The default subkeys of a key.</summary>
        internal static IEnumerable<string> SubKeyNames(string path) =>
            s_values.Keys
                .Where(k => k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))
                .Select(k => k.Substring(path.Length + 1).Split('\\')[0])
                .Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>The names of the default values of a key.</summary>
        internal static IEnumerable<string> ValueNames(string path) =>
            s_values.TryGetValue(path, out var values) ? values.Select(v => v.Name) : Enumerable.Empty<string>();

        internal static bool TryGetValue(string path, string name, out RegistryValueKind kind, out object? value)
        {
            if (s_values.TryGetValue(path, out var values))
            {
                foreach (var entry in values)
                {
                    if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        kind = entry.Kind;
                        value = entry.Value();
                        return true;
                    }
                }
            }

            kind = RegistryValueKind.Unknown;
            value = null;
            return false;
        }

        private static bool Dark()
        {
            try
            {
                return WpfNt.Platform.PlatformServices.Current.SystemSettings.PrefersDarkTheme;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return false;
            }
        }

        // Windows' default accent color (#0078D4) when the platform has none.
        private static (byte R, byte G, byte B) AccentColor()
        {
            try
            {
                if (WpfNt.Platform.PlatformServices.Current.SystemSettings.AccentColor is { } c)
                {
                    return (c.R, c.G, c.B);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
            }

            return (0x00, 0x78, 0xD4);
        }

        private static uint Argb((byte R, byte G, byte B) c) => ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

        private static uint Abgr((byte R, byte G, byte B) c) => ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;

        // Toward white (amount > 0) or black (amount < 0).
        private static (byte R, byte G, byte B) Shade((byte R, byte G, byte B) c, double amount)
        {
            byte Mix(byte v) => (byte)Math.Round(amount >= 0 ? v + ((255 - v) * amount) : v * (1 + amount));
            return (Mix(c.R), Mix(c.G), Mix(c.B));
        }

        // The eight RGBA entries of Explorer\Accent AccentPalette: three lighter shades, the accent, three darker, a gray.
        private static byte[] Palette((byte R, byte G, byte B) c)
        {
            var shades = new[] { Shade(c, 0.75), Shade(c, 0.5), Shade(c, 0.25), c, Shade(c, -0.25), Shade(c, -0.5), Shade(c, -0.75), ((byte)0x88, (byte)0x17, (byte)0x98) };
            byte[] bytes = new byte[32];
            for (int i = 0; i < shades.Length; i++)
            {
                bytes[(i * 4) + 0] = shades[i].Item1;
                bytes[(i * 4) + 1] = shades[i].Item2;
                bytes[(i * 4) + 2] = shades[i].Item3;
                bytes[(i * 4) + 3] = 0;
            }

            return bytes;
        }
    }
}
