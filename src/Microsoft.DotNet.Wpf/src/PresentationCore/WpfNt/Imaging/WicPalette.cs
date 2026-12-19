// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>The managed stand-in for WIC's <c>IWICPalette</c>: up to 256 straight ARGB colors (0xAARRGGBB).</summary>
    internal sealed class WicPalette : NativeObject
    {
        internal uint[] Colors { get; private set; } = Array.Empty<uint>();

        internal WICPaletteType Type { get; private set; } = WICPaletteType.WICPaletteTypeCustom;

        internal bool HasAlpha => Array.Exists(Colors, c => (c >> 24) != 0xFF);

        internal void InitializeCustom(ReadOnlySpan<uint> colors)
        {
            Colors = colors.ToArray();
            Type = WICPaletteType.WICPaletteTypeCustom;
        }

        internal void InitializeFrom(WicPalette other)
        {
            Colors = (uint[])other.Colors.Clone();
            Type = other.Type;
        }

        internal int InitializePredefined(WICPaletteType type, bool addTransparent)
        {
            var colors = new List<uint>();
            switch (type)
            {
                case WICPaletteType.WICPaletteTypeFixedBW:
                    colors.Add(0xFF000000);
                    colors.Add(0xFFFFFFFF);
                    break;
                case WICPaletteType.WICPaletteTypeFixedGray4:
                    AddGrays(colors, 4);
                    break;
                case WICPaletteType.WICPaletteTypeFixedGray16:
                    AddGrays(colors, 16);
                    break;
                case WICPaletteType.WICPaletteTypeFixedGray256:
                    AddGrays(colors, 256);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone8:
                    AddCube(colors, 2, 2, 2);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone27:
                    AddCube(colors, 3, 3, 3);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone64:
                    AddCube(colors, 4, 4, 4);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone125:
                    AddCube(colors, 5, 5, 5);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone216:
                    AddCube(colors, 6, 6, 6);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone252:
                    AddCube(colors, 6, 7, 6);
                    break;
                case WICPaletteType.WICPaletteTypeFixedHalftone256:
                    AddCube(colors, 8, 8, 4);
                    break;
                default:
                    return HResult.InvalidArgument;
            }

            if (addTransparent && colors.Count < 256)
            {
                colors.Add(0);
            }

            Colors = colors.ToArray();
            Type = type;
            return HResult.Ok;
        }

        /// <summary>Builds a palette of at most <paramref name="count"/> colors for an image (popularity on a 5-bit grid).</summary>
        internal void InitializeFromPixels(ReadOnlySpan<uint> argb, int count, bool addTransparent)
        {
            var histogram = new Dictionary<uint, (int Count, long R, long G, long B)>();
            foreach (uint c in argb)
            {
                uint key = ((c >> 19) & 0x1F) << 10 | ((c >> 11) & 0x1F) << 5 | ((c >> 3) & 0x1F);
                histogram.TryGetValue(key, out var e);
                histogram[key] = (e.Count + 1, e.R + ((c >> 16) & 0xFF), e.G + ((c >> 8) & 0xFF), e.B + (c & 0xFF));
            }

            int max = Math.Clamp(count - (addTransparent ? 1 : 0), 1, 256);
            var entries = new List<(int Count, long R, long G, long B)>(histogram.Values);
            entries.Sort((a, b) => b.Count.CompareTo(a.Count));
            var colors = new List<uint>();
            for (int i = 0; i < entries.Count && i < max; i++)
            {
                var e = entries[i];
                colors.Add(0xFF000000 | (uint)(e.R / e.Count) << 16 | (uint)(e.G / e.Count) << 8 | (uint)(e.B / e.Count));
            }

            if (addTransparent)
            {
                colors.Add(0);
            }

            Colors = colors.ToArray();
            Type = WICPaletteType.WICPaletteTypeOptimal;
        }

        /// <summary>Returns the index of the palette color nearest to a straight ARGB color.</summary>
        internal int Nearest(uint argb)
        {
            int best = 0;
            long bestDistance = long.MaxValue;
            uint[] colors = Colors;
            for (int i = 0; i < colors.Length; i++)
            {
                uint c = colors[i];
                long da = (int)(c >> 24) - (int)(argb >> 24);
                long dr = (int)((c >> 16) & 0xFF) - (int)((argb >> 16) & 0xFF);
                long dg = (int)((c >> 8) & 0xFF) - (int)((argb >> 8) & 0xFF);
                long db = (int)(c & 0xFF) - (int)(argb & 0xFF);
                long d = (da * da * 2) + (dr * dr * 3) + (dg * dg * 4) + (db * db * 2);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                    if (d == 0)
                    {
                        break;
                    }
                }
            }

            return best;
        }

        private static void AddGrays(List<uint> colors, int count)
        {
            for (int i = 0; i < count; i++)
            {
                uint v = (uint)(i * 255 / (count - 1));
                colors.Add(0xFF000000 | v << 16 | v << 8 | v);
            }
        }

        private static void AddCube(List<uint> colors, int reds, int greens, int blues)
        {
            for (int b = 0; b < blues; b++)
            {
                for (int g = 0; g < greens; g++)
                {
                    for (int r = 0; r < reds; r++)
                    {
                        uint rv = (uint)(r * 255 / (reds - 1));
                        uint gv = (uint)(g * 255 / (greens - 1));
                        uint bv = (uint)(b * 255 / (blues - 1));
                        colors.Add(0xFF000000 | rv << 16 | gv << 8 | bv);
                    }
                }
            }
        }
    }
}
