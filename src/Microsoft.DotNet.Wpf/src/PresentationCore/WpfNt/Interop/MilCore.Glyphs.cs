// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing;
using IPathSink = System.Drawing.Engine.Geometry.IPathSink;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using MS.Internal.Text.TextInterface;
using WpfPoint = System.Windows.Point;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's glyph outlines (GlyphTypeface.ComputeGlyphOutline, behind GlyphRun.BuildGeometry,
    // FormattedText.BuildGeometry and GlyphTypeface.GetGlyphOutline): DirectWrite's GetGlyphRunOutline for one glyph,
    // here from the font's outlines through SDM's OpenType face.
    internal static unsafe partial class MilCore
    {
        /// <summary>The shear of oblique simulation (as the renderer draws it).</summary>
        private const float ObliqueSimulationSkew = 0.3333f;

        /// <summary>
        /// Returns the outline of a glyph as serialized path geometry data (<c>MIL_PATHGEOMETRY</c>, the format of
        /// <c>Geometry.PathGeometryData.SerializedData</c>), in DIPs, y down, the glyph origin on the baseline at (0, 0).
        /// The data is allocated with <see cref="NativeMemory"/> and freed by <see cref="MilGlyphRun_ReleasePathGeometryData"/>.
        /// </summary>
        internal static int MilGlyphRun_GetGlyphOutline(IntPtr pFontFace, ushort glyphIndex, bool sideways, double renderingEmSize, out byte* pPathGeometryData, out uint pSize, out FillRule pFillRule)
        {
            pPathGeometryData = null;
            pSize = 0;
            pFillRule = FillRule.Nonzero;

            // The face reference was added for this call: release it, as milcore does.
            FontFaceReference reference = NativeObject.FromPointer<FontFaceReference>(pFontFace);
            if (reference is null)
            {
                return HResult.InvalidArgument;
            }

            byte[] data;
            try
            {
                data = GlyphOutline(reference.Face, glyphIndex, sideways, renderingEmSize);
            }
            finally
            {
                reference.Release();
            }

            pPathGeometryData = (byte*)NativeMemory.Alloc((nuint)Math.Max(1, data.Length));
            data.AsSpan().CopyTo(new Span<byte>(pPathGeometryData, data.Length));
            pSize = (uint)data.Length;
            return HResult.Ok;
        }

        internal static int MilGlyphRun_ReleasePathGeometryData(byte* pPathGeometryData)
        {
            NativeMemory.Free(pPathGeometryData);
            return HResult.Ok;
        }

        private static byte[] GlyphOutline(MS.Internal.Text.TextInterface.FontFace fontFace, ushort glyph, bool sideways, double renderingEmSize)
        {
            var face = fontFace.Data.Face;
            float scale = (float)renderingEmSize / face.UnitsPerEm;
            Matrix3x2 transform;
            if (sideways)
            {
                // DirectWrite's sideways glyphs: rotated 90 degrees to the left, with vertical metrics: the vertical
                // origin (the top, at the ascent) on the baseline's start and the glyph centered across the baseline.
                float ascent = fontFace.Data.Metrics.Ascent;
                float halfAdvance = face.GetAdvanceWidth(glyph) / 2f;
                transform = new Matrix3x2(0, -scale, -scale, 0, ascent * scale, halfAdvance * scale);
            }
            else
            {
                transform = new Matrix3x2(scale, 0, 0, -scale, 0, 0);
            }

            FontSimulations simulations = fontFace.SimulationFlags;
            if ((simulations & FontSimulations.Oblique) != 0)
            {
                // Shear around the baseline, in the glyph's own space: x' = x + skew * y (font units, y up).
                transform = new Matrix3x2(1, 0, ObliqueSimulationSkew, 1, 0, 0) * transform;
            }

            var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext context = geometry.Open())
            {
                var sink = new StreamGeometrySink(context);
                face.DecomposeGlyph(glyph, sink, transform);
                if ((simulations & FontSimulations.Bold) != 0)
                {
                    // Emboldening, as the renderer draws it: the glyph again, shifted by 1/24 em.
                    Matrix3x2 bold = transform;
                    bold.M31 += (float)(renderingEmSize / MS.Internal.WpfNt.Composition.Resources.GlyphRunResource.BoldStrength);
                    face.DecomposeGlyph(glyph, sink, bold);
                }
            }

            return geometry.GetPathGeometryData().SerializedData;
        }

        /// <summary>Writes glyph outlines into a stream geometry (closed, filled figures).</summary>
        private sealed class StreamGeometrySink : IPathSink
        {
            private readonly StreamGeometryContext _context;

            internal StreamGeometrySink(StreamGeometryContext context) => _context = context;

            public void MoveTo(PointF point) => _context.BeginFigure(P(point), isFilled: true, isClosed: true);

            public void LineTo(PointF point) => _context.LineTo(P(point), isStroked: true, isSmoothJoin: false);

            public void QuadraticTo(PointF control, PointF end) => _context.QuadraticBezierTo(P(control), P(end), isStroked: true, isSmoothJoin: false);

            public void CubicTo(PointF control1, PointF control2, PointF end) => _context.BezierTo(P(control1), P(control2), P(end), isStroked: true, isSmoothJoin: false);

            public void Close()
            {
            }

            private static WpfPoint P(PointF p) => new(p.X, p.Y);
        }
    }
}
