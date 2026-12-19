// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Composition;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Geometry
{
    /// <summary>A WPF pen, in the form the stroker needs.</summary>
    internal readonly record struct PenData(
        double Thickness,
        PenLineCap StartCap,
        PenLineCap EndCap,
        PenLineCap DashCap,
        PenLineJoin LineJoin,
        double MiterLimit,
        double[] Dashes,
        double DashOffset)
    {
        /// <summary>Reads milcore's pen data (<c>MIL_PEN_DATA</c> and its dash array).</summary>
        public static unsafe PenData FromMil(MIL_PEN_DATA* pen, double* dashArray)
        {
            double[] dashes = null;
            if (pen->DashArraySize > 0 && dashArray != null)
            {
                dashes = new double[pen->DashArraySize];
                for (int i = 0; i < dashes.Length; i++)
                {
                    dashes[i] = dashArray[i];
                }
            }

            return new PenData(pen->Thickness, (PenLineCap)pen->StartLineCap, (PenLineCap)pen->EndLineCap, (PenLineCap)pen->DashCap, (PenLineJoin)pen->LineJoin, pen->MiterLimit, dashes, pen->DashOffset);
        }
    }

    /// <summary>Outlines strokes with the SDM engine's stroker.</summary>
    internal static class PenStroker
    {
        /// <summary>The shortest dash or gap the stroker is given, in pattern units (pen thicknesses).</summary>
        private const float MinDash = 1e-3f;

        /// <summary>
        /// Returns the outline polygon (nonzero fill) of <paramref name="path"/> stroked with <paramref name="pen"/>, in
        /// the space of <paramref name="toOutput"/>, flattened to <paramref name="tolerance"/> output units.
        /// </summary>
        public static Engine.Polygon Outline(WpfPath path, in PenData pen, Matrix toOutput, double tolerance)
        {
            if (!(pen.Thickness > 0) || path.IsEmpty)
            {
                return new Engine.Polygon(Engine.FillRule.NonZero);
            }

            var description = new Engine.PenDescription
            {
                Width = (float)pen.Thickness,
                StartCap = Cap(pen.StartCap),
                EndCap = Cap(pen.EndCap),
                DashCap = pen.DashCap switch
                {
                    PenLineCap.Round => Engine.DashCapStyle.Round,
                    PenLineCap.Triangle => Engine.DashCapStyle.Triangle,

                    // Square dash caps (GDI+ has none) are flat ends of dashes lengthened by half the thickness at
                    // both ends (below).
                    _ => Engine.DashCapStyle.Flat,
                },
                LineJoin = pen.LineJoin switch
                {
                    PenLineJoin.Bevel => Engine.JoinStyle.Bevel,
                    PenLineJoin.Round => Engine.JoinStyle.Round,
                    _ => Engine.JoinStyle.Miter,
                },
                MiterLimit = (float)Math.Max(1.0, pen.MiterLimit),
            };

            if (pen.Dashes is { Length: > 0 } dashes && Array.Exists(dashes, d => d > 0))
            {
                var pattern = new float[dashes.Length % 2 == 0 ? dashes.Length : dashes.Length * 2];
                for (int i = 0; i < pattern.Length; i++)
                {
                    // WPF allows zero-length dashes (dots with round caps); the stroker needs a positive length.
                    pattern[i] = (float)Math.Max(dashes[i % dashes.Length], MinDash);
                }

                double offset = pen.DashOffset;
                if (pen.DashCap == PenLineCap.Square)
                {
                    // A square cap extends a dash by half the thickness (one pattern unit is the thickness) at each
                    // end: every dash grows by one unit into its gap, and the pattern starts half a unit earlier.
                    // Dashes whose gap is shorter than that join.
                    for (int i = 0; i + 1 < pattern.Length; i += 2)
                    {
                        float pair = pattern[i] + pattern[i + 1];
                        pattern[i + 1] = Math.Max(pattern[i + 1] - 1, MinDash);
                        pattern[i] = pair - pattern[i + 1];
                    }

                    offset += 0.5;
                }

                description.DashStyle = Engine.DashPatternStyle.Custom;
                description.DashPattern = pattern;
                description.DashOffset = (float)offset;
            }

            var matrix = new Matrix3x2((float)toOutput.M11, (float)toOutput.M12, (float)toOutput.M21, (float)toOutput.M22, (float)toOutput.OffsetX, (float)toOutput.OffsetY);
            return Engine.Stroker.Outline(path.ToStrokePath(), description, matrix, (float)tolerance, 0);
        }

        private static Engine.CapStyle Cap(PenLineCap cap) => cap switch
        {
            PenLineCap.Square => Engine.CapStyle.Square,
            PenLineCap.Round => Engine.CapStyle.Round,
            PenLineCap.Triangle => Engine.CapStyle.Triangle,
            _ => Engine.CapStyle.Flat,
        };
    }
}
