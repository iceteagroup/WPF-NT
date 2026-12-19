// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using MS.Internal.WpfNt.Text;
using BidiClass = System.Drawing.Engine.Text.Unicode.BidiClass;
using BidiParagraphDirection = System.Drawing.Engine.Text.Unicode.BidiParagraphDirection;
using BidiText = System.Drawing.Engine.Text.Unicode.BidiText;
using UnicodeProperties = System.Drawing.Engine.Text.Unicode.UnicodeProperties;

namespace MS.Internal.TextFormatting
{
    /// <summary>
    /// WPF NT: bidirectional and complex-script lines on the simple text path while the managed LineServices is not
    /// available (docs/PLAN.md, section 5.2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A line whose paragraph is right to left, that contains right-to-left or Arabic-number characters or bidi
    /// controls, or that has a shaped run (<see cref="ShapedText"/>) gets a visual layout: the Unicode Bidirectional
    /// Algorithm (UAX #9, SDM's <c>BidiText</c>: explicit embeddings, overrides and isolates, weak and neutral types,
    /// bracket pairs, implicit levels) resolves the levels of the line's characters at the paragraph level of the
    /// paragraph's FlowDirection (WPF's rule, not the first strong character), rule L1 resets trailing whitespace and
    /// separators, rule L2 reorders, and characters of odd levels with Bidi_Mirrored are drawn with their mirroring
    /// glyph (L4). Other lines keep the upstream left-to-right code.
    /// </para>
    /// <para>
    /// Distances follow LineServices: they are measured in the flow direction from the paragraph's leading edge (from
    /// the right edge in a right-to-left paragraph), and a right-to-left line is drawn at
    /// <c>paragraphWidth - distance</c>, so that TextBlock, TextBox and FormattedText (which mirror or convert these
    /// distances for a right-to-left paragraph) place it and its caret, selection and hit tests as with LineServices.
    /// The levels are resolved per line (LineServices resolves them per paragraph): a neutral at the start of a wrapped
    /// line, and an embedding or isolate that spans lines, resolve from the line's own text.
    /// </para>
    /// </remarks>
    internal partial class SimpleTextLine
    {
        private BidiLayout _bidi;

        /// <summary>The visual layout of a bidirectional or shaped line (per character of the line).</summary>
        private sealed class BidiLayout
        {
            internal bool RightToLeft { get; init; }
            internal int ParagraphWidth { get; init; }    // ideal
            internal int Total { get; init; }             // ideal width of the line (with trailing whitespace)
            internal char[] Chars { get; init; }
            internal byte[] Levels { get; init; }         // after L1
            internal int[] VisualToLogical { get; init; }
            internal int[] Left { get; init; }            // ideal x from the line's visual left edge
            internal int[] Width { get; init; }           // ideal
            internal int[] RunIndex { get; init; }
            internal int[] RunOffset { get; init; }
        }

        /// <summary>A visual piece of the line: characters of one run and one level, contiguous in logical order.</summary>
        private readonly struct Piece
        {
            internal Piece(int run, int first, int end, byte level, int left, int right)
            {
                Run = run;
                First = first;
                End = end;
                Level = level;
                Left = left;
                Right = right;
            }

            internal int Run { get; }

            internal int First { get; }     // first character (line index)

            internal int End { get; }       // after the last character

            internal byte Level { get; }

            internal int Left { get; }      // ideal, visual

            internal int Right { get; }     // ideal, visual
        }

        /// <summary>Builds the visual layout when the line needs one (called at the end of the constructor).</summary>
        private void InitializeBidi(ParaProp pap, int paragraphWidth)
        {
            bool needed = pap.RightToLeft;
            int n = 0;
            foreach (SimpleRun run in _runs)
            {
                n += Math.Max(0, run.Length);
                needed |= run.Shaped is not null;
            }

            var chars = new char[n];
            var width = new int[n];
            var runIndex = new int[n];
            var runOffset = new int[n];
            int k = 0;
            for (int r = 0; r < _runs.Length; r++)
            {
                SimpleRun run = _runs[r];
                for (int i = 0; i < run.Length; i++, k++)
                {
                    chars[k] = CharOf(run, i);
                    width[k] = WidthOf(run, i);
                    runIndex[k] = r;
                    runOffset[k] = i;
                    needed = needed || NeedsBidi(chars[k]);
                }
            }

            if (!needed)
            {
                return;
            }

            BidiText bidi = BidiText.Create(chars, pap.RightToLeft ? BidiParagraphDirection.RightToLeft : BidiParagraphDirection.LeftToRight);
            var levels = new byte[n];
            bidi.GetLineLevels(0, n, levels);

            // The characters of a cluster (a ligature, a base and its marks) stay together at the level of the first.
            for (k = 0; k < n; k++)
            {
                ShapedText shaped = _runs[runIndex[k]].Shaped;
                if (shaped is not null && shaped.ClusterHead[runOffset[k]] != runOffset[k])
                {
                    levels[k] = levels[k - (runOffset[k] - shaped.ClusterHead[runOffset[k]])];
                }
            }

            var map = new int[n];
            for (k = 0; k < n; k++)
            {
                map[k] = k;
            }

            BidiText.ReorderByLevels(levels, map);
            var left = new int[n];
            int x = 0;
            for (int v = 0; v < n; v++)
            {
                left[map[v]] = x;
                x += width[map[v]];
            }

            _bidi = new BidiLayout
            {
                RightToLeft = pap.RightToLeft,
                ParagraphWidth = paragraphWidth,
                Total = x,
                Chars = chars,
                Levels = levels,
                VisualToLogical = map,
                Left = left,
                Width = width,
                RunIndex = runIndex,
                RunOffset = runOffset,
            };
        }

        private static char CharOf(SimpleRun run, int i)
        {
            if (run.Ghost)
            {
                // End of paragraph (CR, LF, end of line) or hidden text.
                return run.EOT ? '\u2029' : '\u200B';
            }

            if (run.Tab)
            {
                return '\t';
            }

            if (run.TextRun is TextCharacters)
            {
                return run.CharBufferReference.CharacterBuffer[run.CharBufferReference.OffsetToFirstChar + i];
            }

            return '\uFFFC';
        }

        private static int WidthOf(SimpleRun run, int i)
        {
            if (run.Ghost || run.Tab || run.NominalAdvances is null)
            {
                return i == 0 ? run.IdealWidth : 0;
            }

            return i < run.NominalAdvances.Length ? run.NominalAdvances[i] : 0;
        }

        /// <summary>Whether a character makes a left-to-right line bidirectional.</summary>
        private static bool NeedsBidi(char c)
        {
            if (c < '\u0590')
            {
                return false;
            }

            return UnicodeProperties.GetBidiClass(char.IsSurrogate(c) ? 'a' : c) is BidiClass.R or BidiClass.AL or BidiClass.AN
                or BidiClass.RLE or BidiClass.RLO or BidiClass.RLI or BidiClass.LRE or BidiClass.LRO or BidiClass.LRI or BidiClass.FSI;
        }

        /// <summary>Gets the distance from the leading edge (ideal) of a visual x of the line (ideal).</summary>
        private int FlowFromVisual(int x) => _bidi.RightToLeft ? _idealOffsetUnRounded + _bidi.Total - x : _idealOffsetUnRounded + x;

        /// <summary>Gets the visual x of the line (ideal) at a distance from the leading edge (ideal).</summary>
        private int VisualFromFlow(int u) => _bidi.RightToLeft ? _idealOffsetUnRounded + _bidi.Total - u : u - _idealOffsetUnRounded;

        private double ToReal(int ideal) => _settings.Formatter.IdealToReal(ideal, PixelsPerDip);

        /// <summary>Gets the drawing x of a visual x of the line, as LineServices places it (LSRun.UVToXY).</summary>
        private double DrawX(int x, Point origin, bool antiInversion)
        {
            if (!_bidi.RightToLeft)
            {
                return origin.X + ToReal(FlowFromVisual(x));
            }

            return ToReal(_bidi.ParagraphWidth - FlowFromVisual(x)) + (antiInversion ? -origin.X : origin.X);
        }

        /// <summary>The visual pieces of the line, left to right.</summary>
        private List<Piece> Pieces()
        {
            int[] map = _bidi.VisualToLogical;
            int n = map.Length;
            var pieces = new List<Piece>();
            int v = 0;
            while (v < n)
            {
                int k = map[v];
                int run = _bidi.RunIndex[k];
                byte level = _bidi.Levels[k];
                int step = (level & 1) != 0 ? -1 : 1;
                int w = v + 1;
                while (w < n && _bidi.RunIndex[map[w]] == run && _bidi.Levels[map[w]] == level && map[w] == map[w - 1] + step)
                {
                    w++;
                }

                int first = Math.Min(map[v], map[w - 1]);
                int end = Math.Max(map[v], map[w - 1]) + 1;
                int last = map[w - 1];
                pieces.Add(new Piece(run, first, end, level, _bidi.Left[map[v]], _bidi.Left[last] + _bidi.Width[last]));
                v = w;
            }

            return pieces;
        }

        /// <summary>
        /// Creates the glyph run of a piece with its left edge at <paramref name="left"/> (its baseline origin at the
        /// left edge, or at the right edge for an odd level), or null for pieces that draw nothing.
        /// </summary>
        private GlyphRun CreateGlyphRun(Piece piece, double left, double y)
        {
            SimpleRun run = _runs[piece.Run];
            if (run.Ghost || run.Tab || !(run.TextRun is TextCharacters) || piece.End <= piece.First)
            {
                return null;
            }

            GlyphTypeface glyphTypeface = run.Typeface.TryGetGlyphTypeface();
            if (glyphTypeface is null)
            {
                return null;
            }

            bool odd = (piece.Level & 1) != 0;
            ShapedText shaped = run.Shaped;
            IDictionary<int, ushort> cmap = glyphTypeface.CharacterToGlyphMap;
            int count = piece.End - piece.First;
            int firstOffset = _bidi.RunOffset[piece.First];
            var characters = new char[count];
            var clusterMap = new ushort[count];
            var glyphs = new List<ushort>(count);
            var advances = new List<double>(count);
            var positions = new List<(double X, double Y)>(count);
            bool identityMap = true;
            for (int k = piece.First; k < piece.End;)
            {
                int offset = _bidi.RunOffset[k];
                int head = shaped?.ClusterHead[offset] ?? offset;
                int clusterEnd = shaped is null ? offset + 1 : Math.Max(offset + 1, shaped.ClusterEnd[head]);
                int chars = Math.Min(clusterEnd - offset, piece.End - k);

                // The cluster's visual extent.
                int clusterLeft = int.MaxValue, clusterRight = int.MinValue;
                for (int c = k; c < k + chars; c++)
                {
                    clusterLeft = Math.Min(clusterLeft, _bidi.Left[c]);
                    clusterRight = Math.Max(clusterRight, _bidi.Left[c] + _bidi.Width[c]);
                }

                double clusterX = ToReal(clusterLeft - piece.Left);
                int firstGlyph = glyphs.Count;
                if (shaped is not null && head == offset)
                {
                    int g0 = shaped.FirstGlyph[head];
                    int gn = shaped.GlyphCount[head];
                    for (int g = g0; g < g0 + gn; g++)
                    {
                        ushort glyph = shaped.Glyphs[g];
                        if (gn == 1 && chars == 1 && odd)
                        {
                            glyph = Mirrored(cmap, _bidi.Chars[k], glyph);
                        }

                        glyphs.Add(glyph);
                        advances.Add(shaped.GlyphAdvances[g]);
                        positions.Add((clusterX + shaped.GlyphX[g], shaped.GlyphY[g]));
                    }
                }
                else if (shaped is null)
                {
                    char ch = _bidi.Chars[k];
                    cmap.TryGetValue(ch, out ushort glyph);
                    glyphs.Add(odd ? Mirrored(cmap, ch, glyph) : glyph);
                    advances.Add(ToReal(clusterRight - piece.Left) - clusterX);
                    positions.Add((clusterX, 0));
                }

                if (glyphs.Count == firstGlyph && glyphs.Count == 0)
                {
                    // A piece that starts inside a cluster (only with inconsistent levels): no glyph of its own.
                    glyphs.Add(glyphTypeface.BlankGlyphIndex);
                    advances.Add(0);
                    positions.Add((clusterX, 0));
                }

                identityMap &= glyphs.Count - firstGlyph == 1 && chars == 1;
                for (int c = 0; c < chars; c++)
                {
                    characters[k - piece.First + c] = _bidi.Chars[k + c];
                    clusterMap[k - piece.First + c] = (ushort)Math.Min(firstGlyph, glyphs.Count - 1);
                }

                k += chars;
            }

            // Glyph offsets that put each glyph at its position: the pen moves by the advances from the left edge (or
            // leftwards from the right edge for an odd level).
            double width = ToReal(piece.Right - piece.Left);
            var offsets = new Point[glyphs.Count];
            bool hasOffsets = false;
            double pen = 0;
            for (int g = 0; g < glyphs.Count; g++)
            {
                double dx = odd ? width - pen - advances[g] - positions[g].X : positions[g].X - pen;
                offsets[g] = new Point(dx, positions[g].Y);
                hasOffsets |= Math.Abs(dx) > 1e-6 || Math.Abs(positions[g].Y) > 1e-6;
                pen += advances[g];
            }

            CultureInfo culture = CultureMapper.GetSpecificCulture(run.TextRun.Properties.CultureInfo);
            return GlyphRun.TryCreate(
                glyphTypeface,
                piece.Level,
                false,
                run.EmSize,
                (float)PixelsPerDip,
                glyphs,
                new Point(odd ? left + width : left, y),
                advances,
                hasOffsets ? offsets : null,
                characters,
                null,
                identityMap ? null : clusterMap,
                null,
                XmlLanguage.GetLanguage(culture.IetfLanguageTag),
                _settings.TextFormattingMode);
        }

        /// <summary>Rule L4: the glyph of the mirroring character of a Bidi_Mirrored character at an odd level.</summary>
        private static ushort Mirrored(IDictionary<int, ushort> cmap, char c, ushort glyph)
        {
            if (UnicodeProperties.IsBidiMirrored(c) && UnicodeProperties.TryGetBidiMirroringGlyph(c, out int mirror) && cmap.TryGetValue(mirror, out ushort mirrored))
            {
                return mirrored;
            }

            return glyph;
        }

        private void DrawBidi(DrawingContext drawingContext, Point origin, InvertAxes inversion)
        {
            MatrixTransform antiInversion = TextFormatterImp.CreateAntiInversionTransform(inversion, _paragraphWidth, _height);
            if (antiInversion is null)
            {
                DrawBidiLine(drawingContext, origin, false);
                return;
            }

            drawingContext.PushTransform(antiInversion);
            try
            {
                DrawBidiLine(drawingContext, origin, true);
            }
            finally
            {
                drawingContext.Pop();
            }
        }

        private void DrawBidiLine(DrawingContext drawingContext, Point origin, bool antiInversion)
        {
            double y = origin.Y + Baseline;
            Rect box = Rect.Empty;
            drawingContext?.PushGuidelineY1(y);
            try
            {
                int trailingStart = _bidi.Chars.Length - _trailing;
                foreach (Piece piece in Pieces())
                {
                    SimpleRun run = _runs[piece.Run];
                    double left = DrawX(piece.Left, origin, antiInversion);
                    GlyphRun glyphRun = CreateGlyphRun(piece, left, y);
                    if (glyphRun is null)
                    {
                        continue;
                    }

                    Rect ink = glyphRun.ComputeInkBoundingBox();
                    if (!ink.IsEmpty)
                    {
                        ink.Offset(glyphRun.BaselineOrigin.X, glyphRun.BaselineOrigin.Y);
                        box.Union(ink);
                    }

                    if (drawingContext is null)
                    {
                        continue;
                    }

                    Brush foreground = run.TextRun.Properties.ForegroundBrush;
                    glyphRun.EmitBackground(drawingContext, run.TextRun.Properties.BackgroundBrush);
                    drawingContext.DrawGlyphRun(foreground, glyphRun);

                    if (run.Underline is not null)
                    {
                        // Trailing whitespace of the line is not underlined (as SimpleRun.Draw).
                        int from = int.MaxValue, to = int.MinValue;
                        for (int k = piece.First; k < piece.End; k++)
                        {
                            if (run.TrimTrailingUnderline && k >= trailingStart)
                            {
                                continue;
                            }

                            from = Math.Min(from, _bidi.Left[k]);
                            to = Math.Max(to, _bidi.Left[k] + _bidi.Width[k]);
                        }

                        if (from < to)
                        {
                            double offset = -run.Typeface.UnderlinePosition * run.EmSize;
                            double thickness = run.Typeface.UnderlineThickness * run.EmSize;
                            double x0 = DrawX(from, origin, antiInversion);
                            var rect = new Rect(x0, y + offset - (thickness * 0.5), DrawX(to, origin, antiInversion) - x0, thickness);
                            drawingContext.PushGuidelineY2(y, rect.Y - y);
                            try
                            {
                                drawingContext.DrawRectangle(foreground, null, rect);
                            }
                            finally
                            {
                                drawingContext.Pop();
                            }

                            box.Union(rect);
                        }
                    }
                }
            }
            finally
            {
                drawingContext?.Pop();
            }

            if (box.IsEmpty)
            {
                box = new Rect(Start, 0, 0, 0);
            }
            else
            {
                // Distances from the leading edge, as the line's other metrics.
                double x = box.X - origin.X;
                if (_bidi.RightToLeft)
                {
                    x = (antiInversion ? _paragraphWidth - (2 * origin.X) : _paragraphWidth) - (box.Right - origin.X);
                }

                box = new Rect(x, box.Y - origin.Y, box.Width, box.Height);
            }

            _boundingBox = box;
            _statusFlags |= StatusFlags.BoundingBoxComputed;
        }

        private CharacterHit BidiCharacterHitFromDistance(double distance)
        {
            int x = VisualFromFlow(TextFormatterImp.RealToIdeal(distance));
            int[] map = _bidi.VisualToLogical;
            int hit = -1;
            int last = -1;
            for (int v = 0; v < map.Length; v++)
            {
                int k = map[v];
                if (_runs[_bidi.RunIndex[k]].Ghost || _bidi.Width[k] <= 0)
                {
                    continue;
                }

                last = k;
                if (x < _bidi.Left[k] + _bidi.Width[k])
                {
                    hit = k;
                    break;
                }
            }

            hit = hit < 0 ? last : hit;
            if (hit < 0)
            {
                return new CharacterHit(_cpFirst, 0);
            }

            bool rightHalf = 2 * (x - _bidi.Left[hit]) >= _bidi.Width[hit];
            bool trailing = (_bidi.Levels[hit] & 1) != 0 ? !rightHalf : rightHalf;
            return new CharacterHit(_cpFirst + hit, trailing ? 1 : 0);
        }

        private double BidiDistanceFromCharacterHit(CharacterHit characterHit)
        {
            int n = _bidi.Chars.Length;
            int k = characterHit.FirstCharacterIndex - _cpFirst;
            bool trailing = characterHit.TrailingLength != 0;
            if (n == 0)
            {
                return ToReal(_idealOffsetUnRounded);
            }

            if (k >= n)
            {
                k = n - 1;
                trailing = true;
            }
            else if (k < 0)
            {
                k = 0;
                trailing = false;
            }

            // The leading edge of a left-to-right character is its left side, of a right-to-left one its right side.
            bool right = ((_bidi.Levels[k] & 1) != 0) != trailing;
            return ToReal(FlowFromVisual(_bidi.Left[k] + (right ? _bidi.Width[k] : 0)));
        }

        private List<TextBounds> BidiTextBounds(int first, int length)
        {
            int start = first - _cpFirst;
            int end = start + length;
            var bounds = new List<TextBounds>(2);
            int[] map = _bidi.VisualToLogical;
            int v = 0;
            while (v < map.Length)
            {
                int k = map[v];
                if (k < start || k >= end || _runs[_bidi.RunIndex[k]].Ghost)
                {
                    v++;
                    continue;
                }

                // Visually contiguous characters of the range with one direction.
                bool odd = (_bidi.Levels[k] & 1) != 0;
                int w = v + 1;
                while (w < map.Length && map[w] >= start && map[w] < end && !_runs[_bidi.RunIndex[map[w]]].Ghost && ((_bidi.Levels[map[w]] & 1) != 0) == odd)
                {
                    w++;
                }

                var runBounds = new List<TextRunBounds>(1);
                int s = v;
                while (s < w)
                {
                    int run = _bidi.RunIndex[map[s]];
                    int e = s + 1;
                    while (e < w && _bidi.RunIndex[map[e]] == run)
                    {
                        e++;
                    }

                    SimpleRun simpleRun = _runs[run];
                    if (!simpleRun.EOT)
                    {
                        int cpMin = int.MaxValue, cpMax = int.MinValue;
                        for (int i = s; i < e; i++)
                        {
                            cpMin = Math.Min(cpMin, map[i]);
                            cpMax = Math.Max(cpMax, map[i]);
                        }

                        Rect rect = FlowRect(_bidi.Left[map[s]], _bidi.Left[map[e - 1]] + _bidi.Width[map[e - 1]], _baselineOffset - simpleRun.Baseline, simpleRun.Height);
                        runBounds.Add(new TextRunBounds(rect, _cpFirst + cpMin, _cpFirst + cpMax + 1, simpleRun.TextRun));
                    }

                    s = e;
                }

                Rect line = FlowRect(_bidi.Left[map[v]], _bidi.Left[map[w - 1]] + _bidi.Width[map[w - 1]], 0, _height);
                bounds.Add(new TextBounds(line, odd ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, runBounds.Count > 0 ? runBounds : null));
                v = w;
            }

            if (bounds.Count == 0)
            {
                double x = BidiDistanceFromCharacterHit(new CharacterHit(first, 0));
                bounds.Add(new TextBounds(new Rect(x, 0, 0, _height), _bidi.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, null));
            }

            return bounds;
        }

        /// <summary>A rectangle in distances from the leading edge over the visual x range [left, right) of the line.</summary>
        private Rect FlowRect(int left, int right, double top, double height)
        {
            double a = ToReal(FlowFromVisual(left));
            double b = ToReal(FlowFromVisual(right));
            return new Rect(Math.Min(a, b), top, Math.Abs(b - a), height);
        }

        private List<IndexedGlyphRun> BidiIndexedGlyphRuns()
        {
            List<Piece> pieces = Pieces();
            pieces.Sort((a, b) => a.First.CompareTo(b.First));
            var result = new List<IndexedGlyphRun>(pieces.Count);
            foreach (Piece piece in pieces)
            {
                GlyphRun glyphRun = CreateGlyphRun(piece, 0, 0);
                if (glyphRun is not null)
                {
                    result.Add(new IndexedGlyphRun(_cpFirst + piece.First, piece.End - piece.First, glyphRun));
                }
            }

            return result;
        }
    }

    /// <summary>WPF NT: complex-script shaping of a simple run (see <see cref="ShapedText"/>).</summary>
    internal sealed partial class SimpleRun
    {
        /// <summary>The run's shaped glyphs, or null for text drawn with its nominal glyphs.</summary>
        internal ShapedText Shaped { get; private set; }

        /// <summary>Shapes the run when it contains complex-script text: its nominal advances become the shaped ones.</summary>
        private void Shape(TextFormatterImp formatter, double pixelsPerDip)
        {
            Shaped = ShapedText.Create(
                Typeface.TryGetGlyphTypeface(),
                new CharacterBufferRange(CharBufferReference, Length),
                TextRun,
                NominalAdvances,
                EmSize,
                pixelsPerDip,
                formatter.TextFormattingMode);
            if (Shaped is not null)
            {
                NominalAdvances = Shaped.CharAdvances;
                IdealWidth = Shaped.IdealWidth;
            }
        }
    }
}
