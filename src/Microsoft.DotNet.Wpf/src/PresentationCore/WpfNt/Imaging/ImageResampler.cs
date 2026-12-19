// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// Resampling of premultiplied 0xAARRGGBB images: separable filters (bilinear, or exact area averaging when
    /// reducing, as WIC's Fant scaler does; the renderer prefilters high quality reductions with it).
    /// </summary>
    internal static class ImageResampler
    {
        /// <summary>Reads a bitmap as premultiplied 0xAARRGGBB texels, row by row.</summary>
        internal static uint[] ReadPremultiplied(WicBitmap bitmap)
        {
            var texels = new uint[checked(bitmap.Width * bitmap.Height)];
            PixelFormatEnum format = bitmap.Format;
            uint[] palette = bitmap.Palette?.Colors;
            Parallel.For(0, bitmap.Height, y =>
            {
                WicPixelConverter.ReadRowPremultiplied(format, bitmap.Pixels.AsSpan(y * bitmap.Stride, bitmap.Stride), 0, palette, texels.AsSpan(y * bitmap.Width, bitmap.Width));
            });
            return texels;
        }

        /// <summary>Resizes premultiplied texels.</summary>
        /// <param name="area">Average the covered source area when reducing (otherwise bilinear).</param>
        internal static uint[] Resize(uint[] source, int width, int height, int newWidth, int newHeight, bool area)
        {
            (int Start, float[] Weights)[] columns = Weights(width, newWidth, area);
            (int Start, float[] Weights)[] rows = Weights(height, newHeight, area);

            // Horizontal pass into floats (4 channels per texel), then vertical pass.
            var horizontal = new float[checked(newWidth * height * 4)];
            Parallel.For(0, height, y =>
            {
                int rowStart = y * width;
                int o = y * newWidth * 4;
                for (int x = 0; x < newWidth; x++)
                {
                    (int start, float[] weights) = columns[x];
                    float a = 0, r = 0, g = 0, b = 0;
                    for (int k = 0; k < weights.Length; k++)
                    {
                        uint c = source[rowStart + start + k];
                        float w = weights[k];
                        a += (c >> 24) * w;
                        r += ((c >> 16) & 0xFF) * w;
                        g += ((c >> 8) & 0xFF) * w;
                        b += (c & 0xFF) * w;
                    }

                    horizontal[o++] = a;
                    horizontal[o++] = r;
                    horizontal[o++] = g;
                    horizontal[o++] = b;
                }
            });

            var result = new uint[checked(newWidth * newHeight)];
            Parallel.For(0, newHeight, y =>
            {
                (int start, float[] weights) = rows[y];
                for (int x = 0; x < newWidth; x++)
                {
                    float a = 0, r = 0, g = 0, b = 0;
                    for (int k = 0; k < weights.Length; k++)
                    {
                        int o = (((start + k) * newWidth) + x) * 4;
                        float w = weights[k];
                        a += horizontal[o] * w;
                        r += horizontal[o + 1] * w;
                        g += horizontal[o + 2] * w;
                        b += horizontal[o + 3] * w;
                    }

                    uint ia = ToByte(a);
                    result[(y * newWidth) + x] = (ia << 24) | (Math.Min(ia, ToByte(r)) << 16) | (Math.Min(ia, ToByte(g)) << 8) | Math.Min(ia, ToByte(b));
                }
            });

            return result;
        }

        private static uint ToByte(float v) => (uint)Math.Clamp((int)(v + 0.5f), 0, 255);

        private static (int Start, float[] Weights)[] Weights(int size, int newSize, bool area)
        {
            var result = new (int, float[])[newSize];
            double scale = (double)size / newSize;
            for (int i = 0; i < newSize; i++)
            {
                if (area && scale > 1)
                {
                    double from = i * scale, to = (i + 1) * scale;
                    int start = (int)Math.Floor(from);
                    int end = Math.Min(size, (int)Math.Ceiling(to));
                    var weights = new float[end - start];
                    for (int k = start; k < end; k++)
                    {
                        weights[k - start] = (float)((Math.Min(to, k + 1) - Math.Max(from, k)) / scale);
                    }

                    result[i] = (start, weights);
                }
                else
                {
                    // Bilinear: the destination pixel center mapped into the source, between two source centers.
                    double center = ((i + 0.5) * scale) - 0.5;
                    int left = (int)Math.Floor(center);
                    float t = (float)(center - left);
                    int l = Math.Clamp(left, 0, size - 1), r = Math.Clamp(left + 1, 0, size - 1);
                    result[i] = l == r ? (l, new[] { 1f }) : (l, new[] { 1 - t, t });
                }
            }

            return result;
        }
    }
}
