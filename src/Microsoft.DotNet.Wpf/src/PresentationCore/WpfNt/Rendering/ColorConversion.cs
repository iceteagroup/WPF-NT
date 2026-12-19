// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>Color conversions between PresentationCore's linear scRGB floats and 8-bit sRGB pixels.</summary>
    internal static class ColorConversion
    {
        /// <summary>Converts a linear scRGB color (with an extra opacity) to premultiplied 8-bit sRGB BGRA.</summary>
        internal static uint ToPremultipliedBgra(MilColorF color, double opacity)
        {
            double a = Math.Clamp(color.a * opacity, 0, 1);
            uint alpha = (uint)Math.Round(a * 255);
            uint r = (uint)Math.Round(LinearToSrgb(color.r) * a * 255);
            uint g = (uint)Math.Round(LinearToSrgb(color.g) * a * 255);
            uint b = (uint)Math.Round(LinearToSrgb(color.b) * a * 255);
            return (alpha << 24) | (r << 16) | (g << 8) | b;
        }

        /// <summary>Converts a linear scRGB color (with an extra opacity) to straight 8-bit sRGB, 0xAARRGGBB.</summary>
        internal static uint ToStraightArgb(MilColorF color, double opacity)
        {
            uint alpha = (uint)Math.Round(Math.Clamp(color.a * opacity, 0, 1) * 255);
            uint r = (uint)Math.Round(LinearToSrgb(color.r) * 255);
            uint g = (uint)Math.Round(LinearToSrgb(color.g) * 255);
            uint b = (uint)Math.Round(LinearToSrgb(color.b) * 255);
            return (alpha << 24) | (r << 16) | (g << 8) | b;
        }

        /// <summary>The inverse sRGB transfer function, clamped to [0, 1].</summary>
        internal static double SrgbToLinear(double value)
        {
            value = Math.Clamp(value, 0, 1);
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        /// <summary>The sRGB transfer function (IEC 61966-2-1), clamped to [0, 1].</summary>
        internal static double LinearToSrgb(double value)
        {
            value = Math.Clamp(value, 0, 1);
            return value <= 0.0031308 ? value * 12.92 : (1.055 * Math.Pow(value, 1 / 2.4)) - 0.055;
        }
    }
}
