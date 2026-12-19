// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Engine.Text.OpenType;
using System.Drawing.Engine.Text.OpenType.Hinting;
using System.Drawing.Engine.Geometry;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.Text.TextInterface;
using MS.Internal.WpfNt.Geometry;
using MS.Internal.WpfNt.Interop;
using FontData = MS.Internal.Text.TextInterface.FontData;
using WpfPoint = System.Windows.Point;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// A glyph run (milcore's <c>CGlyphRunResource</c>): the font, glyph indices, advances and offsets. It renders as
    /// the filled outlines of its glyphs (grayscale antialiasing).
    /// </summary>
    internal sealed class GlyphRunResource : ServerResource
    {
        private protected override bool KeepsCommand => true;

        private const float ObliqueSkew = 0.3333f;

        /// <summary>The horizontal widening of simulated bold strokes, as a fraction of the em (1/24).</summary>
        internal const float BoldStrength = 24;

        private FontReference _font;
        private ushort[] _indices = Array.Empty<ushort>();
        private float[] _advances = Array.Empty<float>();
        private float[] _offsets;
        private PointF _origin;
        private float _emSize;
        private bool _sideways;
        private int _bidiLevel;
        private WpfPath _outline;

        /// <summary>The font, kept after the run is deleted (RenderDataDiff compares the runs of the last frame).</summary>
        private object _fontIdentity;

        internal GlyphRunResource(Channel channel)
            : base(channel)
        {
        }

        internal System.Windows.Rect Bounds { get; private set; }

        /// <summary>Gets the baseline origin of the run.</summary>
        internal PointF Origin => _origin;

        /// <summary>Gets the em size of the run, in its own units.</summary>
        internal float EmSize => _emSize;

        /// <summary>Gets a value indicating whether the run was measured for display (<c>TextFormattingMode.Display</c>).</summary>
        internal bool IsDisplayMeasured { get; private set; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command != MILCMD.MilCmdGlyphRunCreate)
            {
                return;
            }

            var cmd = (DUCE.MILCMD_GLYPHRUN_CREATE*)data;
            ReleaseFont();
            if (cmd->pIDWriteFont != 0)
            {
                // The client passed an added reference: the resource owns it.
                _font = NativeObject.FromPointer<FontReference>((IntPtr)(long)cmd->pIDWriteFont);
                _fontIdentity = _font.Font;
            }

            _origin = new PointF(cmd->Origin.X, cmd->Origin.Y);
            _emSize = cmd->MuSize;
            _sideways = (cmd->GlyphRunFlags & (ushort)MilGlyphRun.Sideways) != 0;
            _bidiLevel = cmd->BidiLevel;
            IsDisplayMeasured = cmd->DWriteTextMeasuringMethod != 0;
            Bounds = cmd->ManagedBounds;
            int count = cmd->GlyphCount;
            byte* p = data + sizeof(DUCE.MILCMD_GLYPHRUN_CREATE);
            byte* end = data + size;
            _indices = new ushort[count];
            _advances = new float[count];
            _offsets = null;
            if (p + count * (sizeof(ushort) + sizeof(float)) > end)
            {
                _indices = Array.Empty<ushort>();
                _advances = Array.Empty<float>();
                _outline = null;
                return;
            }

            new ReadOnlySpan<ushort>(p, count).CopyTo(_indices);
            p += count * sizeof(ushort);
            new ReadOnlySpan<float>(p, count).CopyTo(_advances);
            p += count * sizeof(float);
            if ((cmd->GlyphRunFlags & (ushort)MilGlyphRun.HasOffsets) != 0 && p + count * 2 * sizeof(float) <= end)
            {
                _offsets = new ReadOnlySpan<float>(p, count * 2).ToArray();
            }

            _outline = null;
        }

        protected override void OnDeleted() => ReleaseFont();

        // The command names the font by a reference made for each run: the same font and glyphs draw the same.
        private protected override bool? DrawsSameAs(ServerResource other) =>
            other is GlyphRunResource run && LastCommand is not null && run.LastCommand is not null && _fontIdentity is not null && ReferenceEquals(_fontIdentity, run._fontIdentity) &&
            _origin == run._origin && _emSize == run._emSize && _sideways == run._sideways && _bidiLevel == run._bidiLevel &&
            IsDisplayMeasured == run.IsDisplayMeasured && Bounds == run.Bounds && _indices.AsSpan().SequenceEqual(run._indices) &&
            _advances.AsSpan().SequenceEqual(run._advances) && (_offsets ?? Array.Empty<float>()).AsSpan().SequenceEqual(run._offsets ?? Array.Empty<float>());

        private void ReleaseFont()
        {
            _font?.Release();
            _font = null;
        }

        /// <summary>Gets the glyph outlines in the run's space (y down, baseline origin applied).</summary>
        internal WpfPath GetOutline()
        {
            if (_outline is not null)
            {
                return _outline;
            }

            var path = new WpfPath { FillRule = System.Windows.Media.FillRule.Nonzero };
            if (_font is null || _indices.Length == 0)
            {
                return _outline = path;
            }

            FontData data = _font.Font.Data;
            var face = data.Face;
            FontSimulations simulations = _font.Font.SimulationFlags;
            float scale = _emSize / face.UnitsPerEm;
            bool rtl = (_bidiLevel & 1) != 0;
            var sink = new WpfPathSink(path);
            float x = 0;
            for (int i = 0; i < _indices.Length; i++)
            {
                float advance = _advances[i];
                float dx = _offsets is null ? 0 : _offsets[2 * i];
                float dy = _offsets is null ? 0 : _offsets[(2 * i) + 1];

                // Right-to-left runs advance leftwards; the glyph sits to the left of its pen position.
                float penX = rtl ? -(x + advance) : x;
                float gx = _origin.X + penX + (rtl ? -dx : dx);
                float gy = _origin.Y - dy;
                var transform = new Matrix3x2(scale, 0, 0, -scale, gx, gy);
                if ((simulations & FontSimulations.Oblique) != 0)
                {
                    // Shear around the baseline: x' = x + skew * (baseline - y).
                    transform = new Matrix3x2(scale, 0, ObliqueSkew * scale, -scale, gx, gy);
                }

                face.DecomposeGlyph(_indices[i], sink, transform);
                if ((simulations & FontSimulations.Bold) != 0)
                {
                    // Emboldening: the glyph again, shifted by 1/24 em, widens every stroke horizontally by the strength
                    // DirectWrite's bold simulation uses (an outline dilation of 1/24 em in x).
                    var bold = transform;
                    bold.M31 += _emSize / BoldStrength;
                    face.DecomposeGlyph(_indices[i], sink, bold);
                }

                x += advance;
            }

            sink.Flush();
            return _outline = path;
        }

        /// <summary>
        /// Gets the run's glyphs grid-fitted for a device scale (<paramref name="scaleX"/>, <paramref name="scaleY"/>
        /// pixels per unit) with the run's origin at (<paramref name="originX"/>, <paramref name="baselineY"/>) in
        /// pixels: the outlines DirectWrite's natural modes rasterize. The font's TrueType instructions run for the
        /// vertical size rounded to whole pixels per em (TrueType sizes are integral; at 19.6 pixels a capital is as tall
        /// as at 20, as in WPF) whatever the font's <c>gasp</c> table says; y takes the grid-fitted coordinates, x the
        /// natural ones unless <paramref name="fitX"/> (text measured for display, at a uniform scale). Simulated faces are
        /// emboldened and slanted after grid fitting. False when the glyphs cannot be grid-fitted (sideways runs, CFF
        /// outlines).
        /// </summary>
        /// <param name="mode">The hinting mode: ClearType, or monochrome for aliased text.</param>
        internal bool TryGetGridFittedContours(float scaleX, float scaleY, float originX, float baselineY, bool fitX, HintingMode mode, List<PointF[]> contours)
        {
            if (!CanGridFit(scaleY))
            {
                return false;
            }

            var placements = new List<GlyphPlacement>(_indices.Length);
            GetPlacements(scaleX, scaleY, originX, baselineY, placements);
            var points = new List<PointF>();
            foreach (GlyphPlacement placement in placements)
            {
                AddGlyphContours(placement.Glyph, placement.X, placement.Y, scaleX, scaleY, fitX, mode, contours, points);
            }

            return true;
        }

        /// <summary>A glyph of the run and its pen position in device pixels (the origin of its grid-fitted outline).</summary>
        internal readonly record struct GlyphPlacement(ushort Glyph, float X, float Y);

        /// <summary>Gets the font face the run's glyphs come from, or null.</summary>
        internal OpenTypeFace Face => _font?.Font.Data.Face;

        /// <summary>Gets the simulations (bold, oblique) applied to the run's glyphs.</summary>
        internal FontSimulations Simulations => _font?.Font.SimulationFlags ?? FontSimulations.None;

        /// <summary>
        /// Whether <see cref="TryGetGridFittedContours"/> can grid-fit the run at a vertical scale (TrueType outlines,
        /// not sideways).
        /// </summary>
        internal bool CanGridFit(float scaleY) =>
            _font is not null && _indices.Length > 0 && !_sideways && _font.Font.Data.Face.Glyf is not null && MathF.Round(_emSize * scaleY) >= 1;

        /// <summary>
        /// The pen positions of the run's glyphs in device pixels, for the scale (<paramref name="scaleX"/>,
        /// <paramref name="scaleY"/> pixels per unit) with the run's origin at (<paramref name="originX"/>,
        /// <paramref name="baselineY"/>): advances, offsets and right-to-left order applied.
        /// </summary>
        internal void GetPlacements(float scaleX, float scaleY, float originX, float baselineY, List<GlyphPlacement> placements)
        {
            bool rtl = (_bidiLevel & 1) != 0;
            float x = 0;
            for (int i = 0; i < _indices.Length; i++)
            {
                float advance = _advances[i];
                float dx = _offsets is null ? 0 : _offsets[2 * i];
                float dy = _offsets is null ? 0 : _offsets[(2 * i) + 1];
                float penX = rtl ? -(x + advance) : x;
                placements.Add(new GlyphPlacement(_indices[i], originX + ((penX + (rtl ? -dx : dx)) * scaleX), baselineY - (dy * scaleY)));
                x += advance;
            }
        }

        /// <summary>
        /// Adds a glyph's grid-fitted contours (see <see cref="TryGetGridFittedContours"/>) with its origin at
        /// (<paramref name="gx"/>, <paramref name="gy"/>) device pixels. Call only when <see cref="CanGridFit"/>.
        /// </summary>
        internal void AddGlyphContours(ushort glyph, float gx, float gy, float scaleX, float scaleY, bool fitX, HintingMode mode, List<PointF[]> contours, List<PointF> points)
        {
            OpenTypeFace face = _font.Font.Data.Face;
            float ppem = MathF.Round(_emSize * scaleY);
            fitX &= MathF.Abs(scaleX - scaleY) <= 1e-4f * scaleY;
            FontSimulations simulations = _font.Font.SimulationFlags;
            float unitScaleX = _emSize * scaleX / face.UnitsPerEm;
            float skew = (simulations & FontSimulations.Oblique) != 0 ? ObliqueSkew * scaleX / scaleY : 0;
            float bold = (simulations & FontSimulations.Bold) != 0 ? _emSize * scaleX / BoldStrength : 0;
            GlyphOutlineCache cache = GlyphOutlineCache.Shared;
            GlyphOutline fitted = cache.GetGridFitted(face, glyph, ppem, mode);
            if (fitted.IsEmpty)
            {
                return;
            }

            // Natural x (the outline in font units, scaled) with grid-fitted y, when both outlines have the same points.
            ReadOnlySpan<PointF> fp = fitted.Points;
            ReadOnlySpan<OutlineVerb> verbs = fitted.Verbs;
            ReadOnlySpan<PointF> np = default;
            bool natural = false;
            if (!fitX)
            {
                GlyphOutline unscaled = cache.GetUnscaled(face, glyph);
                np = unscaled.Points;
                natural = np.Length == fp.Length && verbs.SequenceEqual(unscaled.Verbs);
            }

            // The emboldening simulation draws the glyph twice, the second time shifted by 1/24 em (see GetOutline).
            for (int pass = 0; pass < (bold > 0 ? 2 : 1); pass++)
            {
                float shift = gx + (pass * bold);
                int k = 0;
                PointF current = default;
                PointF Place(ReadOnlySpan<PointF> f, ReadOnlySpan<PointF> n, int index) =>
                    new(shift + (natural ? n[index].X * unitScaleX : f[index].X * scaleX / scaleY) - (skew * f[index].Y), gy + f[index].Y);

                foreach (OutlineVerb verb in verbs)
                {
                    switch (verb)
                    {
                        case OutlineVerb.MoveTo:
                            CloseContour(points, contours);
                            current = Place(fp, np, k++);
                            points.Add(current);
                            break;
                        case OutlineVerb.LineTo:
                            current = Place(fp, np, k++);
                            points.Add(current);
                            break;
                        case OutlineVerb.QuadraticTo:
                        {
                            PointF c = Place(fp, np, k++), e = Place(fp, np, k++);
                            FlattenQuadratic(points, current, c, e);
                            current = e;
                            break;
                        }

                        case OutlineVerb.CubicTo:
                        {
                            PointF c1 = Place(fp, np, k++), c2 = Place(fp, np, k++), e = Place(fp, np, k++);
                            FlattenCubic(points, current, c1, c2, e);
                            current = e;
                            break;
                        }

                        case OutlineVerb.Close:
                            CloseContour(points, contours);
                            break;
                    }
                }

                CloseContour(points, contours);
            }
        }

        private static void CloseContour(List<PointF> points, List<PointF[]> contours)
        {
            if (points.Count >= 3)
            {
                contours.Add(points.ToArray());
            }

            points.Clear();
        }

        private static void FlattenQuadratic(List<PointF> points, PointF p0, PointF c, PointF p1)
        {
            float d = MathF.Abs(p0.X - (2 * c.X) + p1.X) + MathF.Abs(p0.Y - (2 * c.Y) + p1.Y);
            int n = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(d * 4)), 1, 32);
            for (int i = 1; i <= n; i++)
            {
                float t = (float)i / n, u = 1 - t;
                points.Add(new PointF((u * u * p0.X) + (2 * u * t * c.X) + (t * t * p1.X), (u * u * p0.Y) + (2 * u * t * c.Y) + (t * t * p1.Y)));
            }
        }

        private static void FlattenCubic(List<PointF> points, PointF p0, PointF c1, PointF c2, PointF p1)
        {
            float d = MathF.Abs(p0.X - (2 * c1.X) + c2.X) + MathF.Abs(p0.Y - (2 * c1.Y) + c2.Y)
                + MathF.Abs(c1.X - (2 * c2.X) + p1.X) + MathF.Abs(c1.Y - (2 * c2.Y) + p1.Y);
            int n = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(d * 6)), 1, 48);
            for (int i = 1; i <= n; i++)
            {
                float t = (float)i / n, u = 1 - t;
                float a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, e = t * t * t;
                points.Add(new PointF((a * p0.X) + (b * c1.X) + (c * c2.X) + (e * p1.X), (a * p0.Y) + (b * c1.Y) + (c * c2.Y) + (e * p1.Y)));
            }
        }

        /// <summary>Builds a <see cref="WpfPath"/> from glyph outlines.</summary>
        private sealed class WpfPathSink : IPathSink
        {
            private readonly WpfPath _path;
            private PathFigureData _figure;
            private WpfPoint _current;

            internal WpfPathSink(WpfPath path) => _path = path;

            public void MoveTo(PointF point)
            {
                Flush();
                _current = new WpfPoint(point.X, point.Y);
                _figure = new PathFigureData { Start = _current, IsClosed = true };
            }

            public void LineTo(PointF point)
            {
                EnsureFigure();
                _current = new WpfPoint(point.X, point.Y);
                _figure.Segments.Add(PathSegmentData.Line(_current));
            }

            public void QuadraticTo(PointF control, PointF end)
            {
                EnsureFigure();
                var c = new WpfPoint(control.X, control.Y);
                var e = new WpfPoint(end.X, end.Y);
                var c1 = new WpfPoint(_current.X + (2.0 / 3.0 * (c.X - _current.X)), _current.Y + (2.0 / 3.0 * (c.Y - _current.Y)));
                var c2 = new WpfPoint(e.X + (2.0 / 3.0 * (c.X - e.X)), e.Y + (2.0 / 3.0 * (c.Y - e.Y)));
                _figure.Segments.Add(PathSegmentData.Bezier(c1, c2, e));
                _current = e;
            }

            public void CubicTo(PointF control1, PointF control2, PointF end)
            {
                EnsureFigure();
                _current = new WpfPoint(end.X, end.Y);
                _figure.Segments.Add(PathSegmentData.Bezier(new WpfPoint(control1.X, control1.Y), new WpfPoint(control2.X, control2.Y), _current));
            }

            public void Close() => Flush();

            internal void Flush()
            {
                if (_figure is { Segments.Count: > 0 })
                {
                    _path.Figures.Add(_figure);
                }

                _figure = null;
            }

            private void EnsureFigure() => _figure ??= new PathFigureData { Start = _current, IsClosed = true };
        }
    }
}
