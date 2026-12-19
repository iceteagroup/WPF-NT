// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// Scan conversion of glyph runs the way WPF renders text as bitmaps in grayscale (milcore's
    /// <c>CGlyphRunRealization</c> over DirectWrite's ClearType natural mode, and <c>CSWGlyphRunPainter</c>):
    /// <list type="bullet">
    /// <item>The outlines are grid-fitted vertically (the caller passes them; see
    /// <c>GlyphRunResource.TryGetGridFittedContours</c>) and every pixel row samples them once, on its center line: no
    /// vertical antialiasing, so horizontal stems fill whole rows. Parts thinner than a row that fall between two
    /// centers (serif feet) still darken the row they lie in (dropout control).</item>
    /// <item>Horizontally, the grayscale painter samples the middle subpixel of DirectWrite's 3x1 ClearType texture,
    /// whose subpixels are filtered over a pixel's width: each pixel takes the exact coverage of its width on the
    /// row's center line.</item>
    /// <item>The realization applies the enhanced contrast table (<c>EnhancedContrastTable</c>, alpha' = alpha (k + 1)
    /// / (alpha k + 1)) with DirectWrite's default ClearType contrast, k = 0.5. This is the extra ink of WPF's small
    /// text. The painter's gamma correction (<c>CGammaHandler</c>) is the identity (gamma 1.0) for a
    /// <c>RenderTargetBitmap</c>, the reference the fidelity corpus measures against.</item>
    /// </list>
    /// The constants were fitted on the fidelity corpus (docs/FIDELITY.md): contrast 0.5 without gamma correction and
    /// the pixel-wide filter give WPF's ink at 7 to 48 pixels.
    /// </summary>
    internal static class GlyphRasterizer
    {
        /// <summary>The largest size (pixels per em) drawn as bitmaps; larger text is drawn as geometry (outline mode).</summary>
        internal const float MaxPixelsPerEm = 100;

        /// <summary>The lines per pixel row for outlines that are not grid-fitted (CFF faces, sideways runs).</summary>
        internal const int UnfittedRowSamples = 4;

        /// <summary>DirectWrite's default enhanced contrast for ClearType rendering parameters.</summary>
        private const float Contrast = 0.5f;

        internal const int Subpixels = 3;

        private static readonly byte[] s_contrast = BuildContrastTable(Contrast);

        /// <summary>
        /// Rasterizes device-space contours (nonzero winding) into an alpha mask of <paramref name="bounds"/>.Width x
        /// Height bytes, rows top to bottom, within <paramref name="clip"/>. Each pixel row samples the outlines on
        /// <paramref name="rowSamples"/> lines (1: its center line, for grid-fitted outlines, with dropout control);
        /// each pixel takes the coverage of its width (<paramref name="aliased"/>: all or nothing, by its center). Null
        /// when nothing is covered.
        /// </summary>
        internal static byte[] Rasterize(List<PointF[]> contours, Rectangle clip, int rowSamples, bool aliased, out Rectangle bounds)
        {
            float[] coverage = RasterizeCoverage(contours, clip, rowSamples, out bounds);
            if (coverage is null)
            {
                return null;
            }

            return ToMask(coverage, bounds.Width, bounds.Height, aliased);
        }

        /// <summary>
        /// The coverage of <see cref="Rasterize"/> before it becomes a mask: per pixel row, the coverage of each third of a
        /// pixel (subpixel bin), <see cref="Subpixels"/> x <paramref name="bounds"/>.Width per row, dropout control applied.
        /// Coverages of glyphs that do not overlap add up to the coverage of their union (the glyph cache composes runs
        /// from them). Null when nothing is covered.
        /// </summary>
        internal static float[] RasterizeCoverage(List<PointF[]> contours, Rectangle clip, int rowSamples, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;

            // Reused per thread: glyphs are rasterized one at a time, often many per frame.
            List<Edge> edges = s_edges ??= new List<Edge>();
            edges.Clear();
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (PointF[] contour in contours)
            {
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    PointF a = contour[j], b = contour[i];
                    minX = Math.Min(minX, b.X);
                    maxX = Math.Max(maxX, b.X);
                    minY = Math.Min(minY, b.Y);
                    maxY = Math.Max(maxY, b.Y);
                    if (a != b)
                    {
                        edges.Add(new Edge(a, b));
                    }
                }
            }

            if (!(minX <= maxX) || !(minY <= maxY))
            {
                return null;
            }

            int x0 = Math.Max((int)MathF.Floor(minX), clip.Left), x1 = Math.Min((int)MathF.Ceiling(maxX), clip.Right);
            int y0 = Math.Max((int)MathF.Floor(minY), clip.Top), y1 = Math.Min((int)MathF.Ceiling(maxY), clip.Bottom);
            if (x1 <= x0 || y1 <= y0)
            {
                return null;
            }

            int width = x1 - x0, height = y1 - y0;
            int bins = width * Subpixels;

            // Horizontally relative to the mask's left pixel (exact: the points are on 1/256 pixel), so the same outline
            // moved by whole pixels gives the same coverage (a horizontal scroll shifts text drawn before; a crossing
            // computed at another magnitude rounds differently, as the vertical one would without its whole rows).
            for (int i = 0; i < edges.Count; i++)
            {
                Edge e = edges[i];
                edges[i] = new Edge(new PointF(e.A.X - x0, e.A.Y), new PointF(e.B.X - x0, e.B.Y));
            }

            // Coverage of bins a third of a pixel wide (the subpixels).
            var coverage = new float[height * bins];
            List<(float At, int Winding)> crossings = s_crossings ??= new List<(float At, int Winding)>();
            crossings.Clear();
            bool any = false;
            float weight = 1f / rowSamples;

            // Edges by their top, so a line visits only the edges that can cross it.
            edges.Sort((p, q) => p.MinY.CompareTo(q.MinY));
            List<Edge> active = s_active ??= new List<Edge>();
            active.Clear();
            int next = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int s = 0; s < rowSamples; s++)
                {
                    float line = y + ((s + 0.5f) / rowSamples);
                    while (next < edges.Count && edges[next].MinY <= line)
                    {
                        active.Add(edges[next++]);
                    }

                    RemoveBefore(active, line, vertical: true);
                    crossings.Clear();
                    foreach (Edge e in active)
                    {
                        if ((e.A.Y <= line) != (e.B.Y <= line))
                        {
                            crossings.Add((e.A.X + ((line - e.A.Y) * (e.B.X - e.A.X) / (e.B.Y - e.A.Y)), e.B.Y > e.A.Y ? 1 : -1));
                        }
                    }

                    crossings.Sort((p, q) => p.At.CompareTo(q.At));
                    int winding = 0;
                    float start = 0;
                    foreach ((float x, int w) in crossings)
                    {
                        bool inside = winding != 0;
                        winding += w;
                        if (!inside && winding != 0)
                        {
                            start = x;
                        }
                        else if (inside && winding == 0)
                        {
                            AddSpan(coverage.AsSpan((y - y0) * bins, bins), start * Subpixels, x * Subpixels, weight);
                            any = true;
                        }
                    }
                }
            }

            if (rowSamples == 1)
            {
                // Dropout control (TrueType's SCANCTRL, which a rasterizer sampling rows once applies): a part of the
                // outline thinner than a row that falls between two row centers, such as a serif's foot, still darkens the
                // row it lies in, in every subpixel column it crosses.
                edges.Sort((p, q) => p.MinX.CompareTo(q.MinX));
                active.Clear();
                next = 0;
                for (int b = 0; b < bins; b++)
                {
                    float column = (b + 0.5f) / Subpixels;
                    while (next < edges.Count && edges[next].MinX <= column)
                    {
                        active.Add(edges[next++]);
                    }

                    RemoveBefore(active, column, vertical: false);
                    crossings.Clear();
                    foreach (Edge e in active)
                    {
                        if ((e.A.X <= column) != (e.B.X <= column))
                        {
                            crossings.Add((e.A.Y + ((column - e.A.X) * (e.B.Y - e.A.Y) / (e.B.X - e.A.X)), e.B.X > e.A.X ? 1 : -1));
                        }
                    }

                    crossings.Sort((p, q) => p.At.CompareTo(q.At));
                    int winding = 0;
                    float start = 0;
                    foreach ((float yc, int w) in crossings)
                    {
                        bool inside = winding != 0;
                        winding += w;
                        if (!inside && winding != 0)
                        {
                            start = yc;
                        }
                        else if (inside && winding == 0 && MathF.Floor(start - 0.5f) == MathF.Floor(yc - 0.5f))
                        {
                            int row = (int)MathF.Floor((start + yc) / 2) - y0;
                            if (row >= 0 && row < height)
                            {
                                ref float c = ref coverage[(row * bins) + b];
                                c = Math.Max(c, 1);
                                any = true;
                            }
                        }
                    }
                }
            }

            if (!any)
            {
                return null;
            }

            bounds = new Rectangle(x0, y0, width, height);
            return coverage;
        }

        /// <summary>
        /// Converts subpixel coverage (<see cref="RasterizeCoverage"/>, or the sum of several glyphs', each bin taken up
        /// to 1) to an alpha mask: each pixel the mean of its three bins (<paramref name="aliased"/>: its middle bin, all or
        /// nothing).
        /// </summary>
        [ThreadStatic]
        private static List<Edge> s_edges;

        [ThreadStatic]
        private static List<Edge> s_active;

        [ThreadStatic]
        private static List<(float At, int Winding)> s_crossings;

        // Removes the active edges that end before a scan line (rows) or column, keeping the others in order (as
        // List.RemoveAll, without a closure per line).
        private static void RemoveBefore(List<Edge> active, float line, bool vertical)
        {
            int kept = 0;
            for (int i = 0; i < active.Count; i++)
            {
                Edge e = active[i];
                if (!((vertical ? e.MaxY : e.MaxX) < line))
                {
                    active[kept++] = e;
                }
            }

            active.RemoveRange(kept, active.Count - kept);
        }

        internal static byte[] ToMask(float[] coverage, int width, int height, bool aliased)
        {
            int bins = width * Subpixels;
            var mask = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<float> row = coverage.AsSpan(y * bins, bins);
                for (int x = 0; x < width; x++)
                {
                    int c = x * Subpixels;
                    float v = aliased ? (Math.Min(row[c + 1], 1) >= 0.5f ? 1 : 0) : (Math.Min(row[c], 1) + Math.Min(row[c + 1], 1) + Math.Min(row[c + 2], 1)) / Subpixels;
                    mask[(y * width) + x] = v >= 1 ? (byte)255 : v <= 0 ? (byte)0 : (byte)((v * 255) + 0.5f);
                }
            }

            return mask;
        }

        /// <summary>Adds <paramref name="weight"/> times the coverage of the span [a, b) (in bins) to the bins it crosses.</summary>
        private static void AddSpan(Span<float> row, float a, float b, float weight)
        {
            a = Math.Max(a, 0);
            b = Math.Min(b, row.Length);
            if (!(b > a))
            {
                return;
            }

            int ia = (int)a, ib = (int)b;
            if (ia == ib)
            {
                row[ia] += (b - a) * weight;
                return;
            }

            row[ia] += (ia + 1 - a) * weight;
            for (int i = ia + 1; i < ib; i++)
            {
                row[i] += weight;
            }

            if (ib < row.Length)
            {
                row[ib] += (b - ib) * weight;
            }
        }

        /// <summary>
        /// Shifts a mask down by a fraction of a pixel (0..1), interpolating between rows as milcore samples a glyph
        /// bitmap at a fractional vertical offset; the mask grows by one row.
        /// </summary>
        internal static byte[] ShiftDown(byte[] mask, ref Rectangle bounds, float fraction)
        {
            int w = bounds.Width, h = bounds.Height;
            var shifted = new byte[w * (h + 1)];
            int f = (int)((fraction * 256) + 0.5f);
            for (int y = 0; y <= h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int above = y > 0 ? mask[((y - 1) * w) + x] : 0;
                    int here = y < h ? mask[(y * w) + x] : 0;
                    shifted[(y * w) + x] = (byte)(((here * (256 - f)) + (above * f) + 128) >> 8);
                }
            }

            bounds = new Rectangle(bounds.X, bounds.Y, w, h + 1);
            return shifted;
        }

        /// <summary>
        /// Resamples a mask (of <paramref name="source"/> bounds in work space) into the device through the work-to-device
        /// transform, bilinearly at the device pixels' centers as milcore samples a glyph bitmap under a rotation, a skew
        /// or a mirror. Null when nothing lands inside <paramref name="clip"/>.
        /// </summary>
        internal static byte[] Resample(byte[] mask, Rectangle source, double m11, double m12, double m21, double m22, double dx, double dy, Rectangle clip, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            double det = (m11 * m22) - (m12 * m21);
            if (!(Math.Abs(det) > 1e-12))
            {
                return null;
            }

            // The device bounds of the source rectangle.
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach ((double u, double v) in new[] { (source.Left, source.Top), (source.Right, source.Top), ((double)source.Left, (double)source.Bottom), (source.Right, source.Bottom) })
            {
                double x = (u * m11) + (v * m21) + dx, y = (u * m12) + (v * m22) + dy;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            var device = Rectangle.FromLTRB((int)Math.Floor(minX) - 1, (int)Math.Floor(minY) - 1, (int)Math.Ceiling(maxX) + 1, (int)Math.Ceiling(maxY) + 1);
            device.Intersect(clip);
            if (device.Width <= 0 || device.Height <= 0)
            {
                return null;
            }

            // The inverse transform, device to work space.
            double i11 = m22 / det, i12 = -m12 / det, i21 = -m21 / det, i22 = m11 / det;
            double idx = -((dx * i11) + (dy * i21)), idy = -((dx * i12) + (dy * i22));
            int w = source.Width, h = source.Height;
            var result = new byte[device.Width * device.Height];
            bool any = false;
            for (int y = 0; y < device.Height; y++)
            {
                double cy = device.Y + y + 0.5;
                for (int x = 0; x < device.Width; x++)
                {
                    double cx = device.X + x + 0.5;

                    // Texel centers are at half pixels: the four nearest ones and the weights between them.
                    double u = (cx * i11) + (cy * i21) + idx - source.X - 0.5, v = (cx * i12) + (cy * i22) + idy - source.Y - 0.5;
                    int iu = (int)Math.Floor(u), iv = (int)Math.Floor(v);
                    if (iu < -1 || iv < -1 || iu >= w || iv >= h)
                    {
                        continue;
                    }

                    double fu = u - iu, fv = v - iv;
                    double a00 = Texel(mask, w, h, iu, iv), a01 = Texel(mask, w, h, iu + 1, iv);
                    double a10 = Texel(mask, w, h, iu, iv + 1), a11 = Texel(mask, w, h, iu + 1, iv + 1);
                    double a = ((a00 + ((a01 - a00) * fu)) * (1 - fv)) + ((a10 + ((a11 - a10) * fu)) * fv);
                    if (a > 0.5)
                    {
                        result[(y * device.Width) + x] = (byte)Math.Min(255, a + 0.5);
                        any = true;
                    }
                }
            }

            bounds = device;
            return any ? result : null;
        }

        private static int Texel(byte[] mask, int w, int h, int u, int v) => (uint)u < (uint)w && (uint)v < (uint)h ? mask[(v * w) + u] : 0;

        /// <summary>
        /// Applies the enhanced contrast of the realization (<c>EnhancedContrastTable</c>: alpha' = alpha (k + 1) /
        /// (alpha k + 1)) to a mask.
        /// </summary>
        internal static void ApplyContrast(byte[] mask)
        {
            byte[] table = s_contrast;
            for (int i = 0; i < mask.Length; i++)
            {
                mask[i] = table[mask[i]];
            }
        }

        private static byte[] BuildContrastTable(float k)
        {
            var table = new byte[256];
            for (int i = 1; i < 255; i++)
            {
                float a = i / 255f;
                table[i] = (byte)((a * (k + 1) / ((a * k) + 1) * 255) + 0.5f);
            }

            table[255] = 255;
            return table;
        }

        /// <summary>An edge of a contour, with its extent.</summary>
        private readonly struct Edge
        {
            internal Edge(PointF a, PointF b)
            {
                A = a;
                B = b;
                MinX = Math.Min(a.X, b.X);
                MaxX = Math.Max(a.X, b.X);
                MinY = Math.Min(a.Y, b.Y);
                MaxY = Math.Max(a.Y, b.Y);
            }

            internal PointF A { get; }

            internal PointF B { get; }

            internal float MinX { get; }

            internal float MaxX { get; }

            internal float MinY { get; }

            internal float MaxY { get; }
        }
    }
}
