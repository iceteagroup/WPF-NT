// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using MS.Internal.WindowsRuntime.Windows.UI.ViewManagement;

namespace MS.Internal.WpfNt.Media
{
    /// <summary>
    /// The accent colors of <see cref="System.Windows.SystemColors"/> (<c>AccentColor</c>, <c>AccentColorLight1</c>...)
    /// outside Windows, where WinRT's <c>UISettings</c> does not exist: the platform's accent color
    /// (<see cref="global::WpfNt.Platform.ISystemSettings.AccentColor"/>: macOS's <c>controlAccentColor</c>, X11's
    /// XSETTINGS or KDE's accent) with lighter and darker shades derived from it, else Windows 11's default palette (as
    /// <c>UISettings</c> reports it there).
    /// </summary>
    internal static class PlatformAccentColors
    {
        // HSL lightness of Windows 11's default shades relative to its accent (#0078D4): Light1 #0093F9, Light2 #60CDFF,
        // Light3 #99EBFF, Dark1 #0067C0, Dark2 #003E92, Dark3 #001A68. Other accents get the same steps.
        private const double Light1 = 0.072, Light2 = 0.272, Light3 = 0.384, Dark1 = -0.04, Dark2 = -0.13, Dark3 = -0.212;

        /// <summary>Gets an accent shade.</summary>
        internal static Color GetColor(UISettingsRCW.UIColorType type)
        {
            global::WpfNt.Platform.Rgb? accent = null;
            try
            {
                accent = global::WpfNt.Platform.PlatformServices.Current.SystemSettings.AccentColor;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A settings reader that fails: the default palette.
            }

            if (accent is not { } rgb)
            {
                return UISettings.Fallback(type);
            }

            return FromAccent(Color.FromRgb(rgb.R, rgb.G, rgb.B), type);
        }

        /// <summary>
        /// An accent shade derived from an accent color (the platform's, or the application's:
        /// <see cref="global::WpfNt.Theming.Accent.Color"/>).
        /// </summary>
        internal static Color FromAccent(Color color, UISettingsRCW.UIColorType type)
        {
            color.A = 0xFF;
            return type switch
            {
                UISettingsRCW.UIColorType.AccentLight1 => Shade(color, Light1),
                UISettingsRCW.UIColorType.AccentLight2 => Shade(color, Light2),
                UISettingsRCW.UIColorType.AccentLight3 => Shade(color, Light3),
                UISettingsRCW.UIColorType.AccentDark1 => Shade(color, Dark1),
                UISettingsRCW.UIColorType.AccentDark2 => Shade(color, Dark2),
                UISettingsRCW.UIColorType.AccentDark3 => Shade(color, Dark3),
                _ => color,
            };
        }

        /// <summary>The color with its HSL lightness moved by <paramref name="delta"/> (clamped to 0..1).</summary>
        internal static Color Shade(Color color, double delta)
        {
            double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2;
            double h = 0, s = 0;
            if (max != min)
            {
                double d = max - min;
                s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
                h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
                h /= 6;
            }

            l = Math.Clamp(l + delta, 0, 1);
            if (s == 0)
            {
                byte v = ToByte(l);
                return Color.FromRgb(v, v, v);
            }

            double q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
            double p = (2 * l) - q;
            return Color.FromRgb(ToByte(Hue(p, q, h + (1.0 / 3))), ToByte(Hue(p, q, h)), ToByte(Hue(p, q, h - (1.0 / 3))));
        }

        private static double Hue(double p, double q, double t)
        {
            if (t < 0)
            {
                t += 1;
            }

            if (t > 1)
            {
                t -= 1;
            }

            return t < 1.0 / 6 ? p + ((q - p) * 6 * t) : t < 0.5 ? q : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6) : p;
        }

        private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
    }
}
