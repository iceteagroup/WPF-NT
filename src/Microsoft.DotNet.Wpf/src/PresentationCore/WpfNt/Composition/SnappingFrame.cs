// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Pixel snapping by guidelines (milcore's <c>CSnappingFrame</c>): the guideline coordinates of a visual
    /// (<c>SnapsToDevicePixels</c>), a <c>GuidelineSet</c> or a text line (<c>PushGuidelineY1/Y2</c>), converted to
    /// device space, each with the offset that moves it onto the nearest pixel boundary. Every device-space point of
    /// the primitives drawn while the frame is active moves by the offset of the guideline nearest to it, so edges that
    /// lie on guidelines come out on pixel boundaries (crisp single-pixel rows instead of two anti-aliased ones).
    /// </summary>
    /// <remarks>
    /// A frame applies only when the transform it is pushed under is a scale and translation (no rotation or skew);
    /// otherwise it is empty and turns snapping off, like milcore's <c>CSnappingFrameEmpty</c>. Dynamic (animated)
    /// guidelines are pairs of a leading coordinate and a shift to the driven coordinate: the leading one is rounded to
    /// the pixel grid and the shift is rounded separately, so the gap between, say, a baseline and an underline stays
    /// constant. milcore also delays snapping while a dynamic guideline moves (subpixel animation); this renderer
    /// snaps every frame, which is what milcore does once the guideline is still.
    /// </remarks>
    internal sealed class SnappingFrame
    {
        // Device coordinates of the guidelines (ascending) followed by their snapping offsets, per axis.
        private readonly float[] _x;
        private readonly float[] _y;

        private SnappingFrame(float[] x, float[] y)
        {
            _x = x;
            _y = y;
        }

        /// <summary>
        /// Creates a frame from guideline coordinates in local space (ascending; pairs of coordinate and shift when
        /// <paramref name="dynamic"/>), or returns null (no snapping) when there are none or the transform rotates or skews.
        /// </summary>
        internal static SnappingFrame Create(ReadOnlySpan<float> x, ReadOnlySpan<float> y, bool dynamic, Matrix transform)
        {
            if (transform.M12 != 0 || transform.M21 != 0)
            {
                return null;
            }

            float[] gx = dynamic ? StoreDynamic(x, transform.M11, transform.OffsetX) : StoreStatic(x, transform.M11, transform.OffsetX);
            float[] gy = dynamic ? StoreDynamic(y, transform.M22, transform.OffsetY) : StoreStatic(y, transform.M22, transform.OffsetY);
            return gx is null && gy is null ? null : new SnappingFrame(gx, gy);
        }

        /// <summary>The difference between the integer nearest to <paramref name="x"/> (halves round up) and x.</summary>
        internal static double OffsetToRounded(double x) => Math.Abs(x) < 8388608 ? Math.Floor(x + 0.5) - x : 0;

        internal static float OffsetToRounded(float x)
        {
            if (!(MathF.Abs(x) < 8388608f))
            {
                return 0;
            }

            return MathF.Floor(x + 0.5f) - x;
        }

        private static float[] StoreStatic(ReadOnlySpan<float> source, double scale, double offset)
        {
            int count = source.Length;
            if (count == 0)
            {
                return null;
            }

            var data = new float[2 * count];
            for (int i = 0; i < count; i++)
            {
                // A negative scale reverses the order: keep the device coordinates ascending.
                float local = scale < 0 ? source[count - 1 - i] : source[i];
                double device = (scale * local) + offset;
                data[i] = (float)RenderWalker.Quantize(device);
                data[count + i] = (float)RenderWalker.Quantize(OffsetToRounded(device));
            }

            return data;
        }

        private static float[] StoreDynamic(ReadOnlySpan<float> source, double scale, double offset)
        {
            int count = source.Length / 2;
            if (count == 0)
            {
                return null;
            }

            var data = new float[2 * count];
            for (int i = 0; i < count; i++)
            {
                int k = scale < 0 ? count - 1 - i : i;
                double leading = (source[2 * k] * scale) + offset;
                double shift = source[(2 * k) + 1] * scale;

                // The driven guideline lies at leading + shift; it moves by the leading guideline's offset plus the
                // shift's own rounding, so the distance between the two is a whole number of pixels.
                // In double precision, rounded to 1/256 pixel: a guideline moved by whole pixels (scrolling) snaps by
                // exactly the same offset (RenderWalker.ToDevice).
                data[i] = (float)RenderWalker.Quantize(leading + shift);
                data[count + i] = (float)RenderWalker.Quantize(OffsetToRounded(leading) + OffsetToRounded(shift));
            }

            return data;
        }

        /// <summary>Snaps a device-space point.</summary>
        internal void SnapPoint(ref float x, ref float y)
        {
            x = SnapCoordinate(x, _x);
            y = SnapCoordinate(y, _y);
        }

        /// <summary>Snaps a device-space y coordinate (glyph run baselines snap vertically only).</summary>
        internal float SnapY(float y) => SnapCoordinate(y, _y);

        /// <summary>Snaps every point of a device-space polygon in place.</summary>
        internal void Snap(Engine.Polygon polygon)
        {
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                for (int i = 0; i < contour.Length; i++)
                {
                    float x = contour[i].X, y = contour[i].Y;
                    SnapPoint(ref x, ref y);
                    contour[i] = new System.Drawing.PointF(x, y);
                }
            }
        }

        /// <summary>Moves <paramref name="z"/> by the offset of the guideline closest to it (binary search).</summary>
        private static float SnapCoordinate(float z, float[] data)
        {
            if (data is null)
            {
                return z;
            }

            int count = data.Length / 2;
            int a = 0;
            float va = data[0];
            if (count > 1 && z > va)
            {
                int b = count - 1;
                float vb = data[b];
                if (z > vb)
                {
                    a = b;
                }
                else
                {
                    while (b - a > 1)
                    {
                        int c = (a + b) >> 1;
                        float vc = data[c];
                        if (z > vc)
                        {
                            a = c;
                            va = vc;
                        }
                        else
                        {
                            b = c;
                            vb = vc;
                        }
                    }

                    if (vb - z < z - va)
                    {
                        a = b;
                    }
                }
            }

            return z + data[a + count];
        }
    }
}
