// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Media;

namespace ThemeBuilder.Model;

/// <summary>Colors as the definitions write them ("#RRGGBB", "#AARRGGBB"), mixing and WCAG 2 contrast.</summary>
public static class ColorMath
{
    public static bool TryParse(string text, out Color color)
    {
        color = default;
        if (text is null || !Generator.ThemeGenerator.ColorRegex.IsMatch(text.Trim()))
        {
            return false;
        }

        string hex = text.Trim().Substring(1);
        uint v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = hex.Length == 6
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Color Parse(string text) => TryParse(text, out Color c) ? c : Colors.Transparent;

    public static string ToHex(Color c) => c.A == 255
        ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
        : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>A mixed with B: <paramref name="amount"/> 0 is A, 1 is B (alpha kept from A; halves rounded up, as Sass does).</summary>
    public static Color Mix(Color a, Color b, double amount) => Color.FromArgb(
        a.A,
        (byte)Math.Round(a.R + ((b.R - a.R) * amount), MidpointRounding.AwayFromZero),
        (byte)Math.Round(a.G + ((b.G - a.G) * amount), MidpointRounding.AwayFromZero),
        (byte)Math.Round(a.B + ((b.B - a.B) * amount), MidpointRounding.AwayFromZero));

    /// <summary>Mixed with white (Bootstrap's tint-color).</summary>
    public static Color Tint(Color c, double amount) => Mix(c, Colors.White, amount);

    /// <summary>Mixed with black (Bootstrap's shade-color).</summary>
    public static Color Shade(Color c, double amount) => Mix(c, Colors.Black, amount);

    /// <summary>A translucent color drawn over an opaque background.</summary>
    public static Color Over(Color top, Color bottom)
    {
        double a = top.A / 255.0;
        if (bottom.A < 255)
        {
            bottom = Over(bottom, Colors.White);
        }

        return Color.FromRgb(
            (byte)Math.Round((top.R * a) + (bottom.R * (1 - a))),
            (byte)Math.Round((top.G * a) + (bottom.G * (1 - a))),
            (byte)Math.Round((top.B * a) + (bottom.B * (1 - a))));
    }

    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    /// <summary>The WCAG 2 contrast ratio of two opaque colors (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>White or near-black, whichever reads better on a color.</summary>
    public static Color OnColor(Color c) => Contrast(Colors.White, c) >= Contrast(Color.FromRgb(0x1A, 0x1A, 0x1A), c) ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);

    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * (((b - r) / d) + 2) : 60 * (((r - g) / d) + 4);
        return (h < 0 ? h + 360 : h, max == 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double h, double s, double v, byte alpha = 255)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs(((h / 60) % 2) - 1)), m = v - c;
        (double r, double g, double b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
        return Color.FromArgb(alpha, (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
