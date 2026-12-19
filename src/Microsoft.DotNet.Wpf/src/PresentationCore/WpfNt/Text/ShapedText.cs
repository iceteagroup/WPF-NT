// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using MS.Internal.TextFormatting;
using BidiClass = System.Drawing.Engine.Text.Unicode.BidiClass;
using OpenTypeFace = System.Drawing.Engine.Text.OpenType.OpenTypeFace;
using ScriptRun = System.Drawing.Engine.Text.Unicode.ScriptRun;
using ScriptRuns = System.Drawing.Engine.Text.Unicode.ScriptRuns;
using ScriptShaping = System.Drawing.Engine.Text.Shaping.ScriptShaping;
using SdmShapedGlyph = System.Drawing.Engine.Text.Shaping.ShapedGlyph;
using ShaperKind = System.Drawing.Engine.Text.Shaping.ShaperKind;
using ShapingProperties = System.Drawing.Engine.Text.Shaping.ShapingProperties;
using TextShaper = System.Drawing.Engine.Text.Shaping.TextShaper;
using UnicodeProperties = System.Drawing.Engine.Text.Unicode.UnicodeProperties;
using UnicodeScript = System.Drawing.Engine.Text.Unicode.UnicodeScript;

namespace MS.Internal.WpfNt.Text
{
    /// <summary>
    /// The glyphs of a simple text run that contains complex-script text (Arabic, Hebrew, Indic and the other scripts
    /// SDM's shaper handles) or combining marks, shaped with the run's font through SDM's OpenType shaper (GSUB/GPOS:
    /// Arabic joining forms and <c>rlig</c> ligatures such as lam-alef, mark positioning, kerning; Unicode
    /// presentation forms when the font has no GSUB for Arabic). Plain text keeps WPF's nominal glyphs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The run is split into clusters: the smallest groups of consecutive characters whose glyphs do not mix with other
    /// characters (a ligature, a base with its marks). Every character of a run belongs to one cluster; characters
    /// outside the shaped segments are clusters of one character with their nominal glyph. The width of a cluster is
    /// split evenly between its characters (<see cref="CharAdvances"/>, the run's nominal advances), so line breaking,
    /// hit testing and the caret see each character, while the glyphs are drawn per cluster.
    /// </para>
    /// <para>
    /// Each segment of one script is shaped in that script's direction (right to left for Arabic, Hebrew and the
    /// other right-to-left scripts); the line's bidi levels only order the clusters. The characters of the text run
    /// around the run (up to <see cref="ContextLength"/> on each side) are joining context, so a word cut by a font
    /// fallback or a run boundary keeps its joining forms.
    /// </para>
    /// </remarks>
    internal sealed class ShapedText
    {
        /// <summary>The characters of the surrounding text run used as shaping context on each side of the run.</summary>
        internal const int ContextLength = 32;

        private ShapedText(int length)
        {
            ClusterHead = new int[length];
            ClusterEnd = new int[length];
            FirstGlyph = new int[length];
            GlyphCount = new int[length];
            CharAdvances = new int[length];
        }

        /// <summary>Gets, per character of the run, the run index of the first character of its cluster.</summary>
        internal int[] ClusterHead { get; }

        /// <summary>Gets, per cluster head, the run index after the last character of the cluster.</summary>
        internal int[] ClusterEnd { get; }

        /// <summary>Gets, per cluster head, the index of the cluster's first glyph.</summary>
        internal int[] FirstGlyph { get; }

        /// <summary>Gets, per cluster head, the number of glyphs of the cluster.</summary>
        internal int[] GlyphCount { get; }

        /// <summary>Gets the advance of each character in ideal units (a cluster's width split between its characters).</summary>
        internal int[] CharAdvances { get; }

        /// <summary>Gets the total advance in ideal units.</summary>
        internal int IdealWidth { get; private set; }

        /// <summary>Gets the glyph indices, cluster by cluster in logical order.</summary>
        internal ushort[] Glyphs { get; private set; }

        /// <summary>Gets the advance of each glyph (DIPs).</summary>
        internal double[] GlyphAdvances { get; private set; }

        /// <summary>Gets the x of each glyph origin relative to the left edge of its cluster (DIPs).</summary>
        internal double[] GlyphX { get; private set; }

        /// <summary>Gets the y of each glyph origin above the baseline (DIPs).</summary>
        internal double[] GlyphY { get; private set; }

        /// <summary>Returns whether <paramref name="chars"/> has characters that need shaping.</summary>
        internal static bool NeedsShaping(CharacterBufferRange chars)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (c < '\u0300')
                {
                    continue;
                }

                int cp = c;
                if (char.IsHighSurrogate(c) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                {
                    cp = char.ConvertToUtf32(c, chars[i + 1]);
                    i++;
                }

                if (NeedsShaping(cp))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool NeedsShaping(int cp) =>
            ShapingProperties.IsMark(cp) || ScriptShaping.GetShaper(UnicodeProperties.GetScript(cp)) != ShaperKind.None;

        /// <summary>
        /// Shapes the characters <paramref name="chars"/> of <paramref name="textRun"/> drawn with
        /// <paramref name="glyphTypeface"/>, or returns null when they need no shaping.
        /// </summary>
        /// <param name="glyphTypeface">The font that draws the run.</param>
        /// <param name="chars">The characters of the run.</param>
        /// <param name="textRun">The text run the characters come from (joining context).</param>
        /// <param name="nominalAdvances">The nominal advances of the characters (ideal units), kept for unshaped ones.</param>
        /// <param name="emSize">The font size (DIPs).</param>
        /// <param name="pixelsPerDip">The pixels per DIP.</param>
        /// <param name="mode">The text formatting mode (Display rounds advances to whole pixels).</param>
        internal static ShapedText Create(GlyphTypeface glyphTypeface, CharacterBufferRange chars, TextRun textRun, int[] nominalAdvances, double emSize, double pixelsPerDip, TextFormattingMode mode)
        {
            if (glyphTypeface is null || chars.Length == 0 || glyphTypeface.Symbol || !NeedsShaping(chars))
            {
                return null;
            }

            OpenTypeFace face = glyphTypeface.FontDWrite?.Data?.Face;
            if (face is null)
            {
                return null;
            }

            char[] text = Context(chars, textRun, out int runStart);
            int length = chars.Length;
            var result = new ShapedText(length);
            var glyphs = new List<ushort>(length);
            var advances = new List<double>(length);
            var xs = new List<double>(length);
            var ys = new List<double>(length);
            double scale = emSize / face.UnitsPerEm;
            IDictionary<int, ushort> cmap = glyphTypeface.CharacterToGlyphMap;
            ushort blank = glyphTypeface.BlankGlyphIndex;

            // One cluster per character (a surrogate pair is one) to start with: nominal glyphs and advances.
            for (int i = 0; i < length; i++)
            {
                result.ClusterHead[i] = i;
                result.ClusterEnd[i] = i + 1;
                result.CharAdvances[i] = nominalAdvances is not null && i < nominalAdvances.Length ? nominalAdvances[i] : 0;
                if (i > 0 && char.IsLowSurrogate(chars[i]) && char.IsHighSurrogate(chars[i - 1]) && result.ClusterHead[i - 1] == i - 1)
                {
                    result.ClusterHead[i] = i - 1;
                    result.ClusterEnd[i - 1] = i + 1;
                }
            }

            // Shaped clusters: (run start, run end, glyphs) in run order; filled below.
            var shaped = new List<(int Start, int End, int Width, SdmShapedGlyph[] Glyphs, int Left)>();
            ReadOnlySpan<char> runChars = new(text, runStart, length);
            List<ScriptRun> scriptRuns = new();
            ScriptRuns.Get(runChars, scriptRuns);
            TextShaper shaper = TextShaper.Rent();
            try
            {
                foreach (ScriptRun sr in scriptRuns)
                {
                    UnicodeScript script = sr.Script;
                    if (script is UnicodeScript.Common or UnicodeScript.Inherited or UnicodeScript.Unknown)
                    {
                        script = OwnScript(runChars, sr.Start, sr.Start + sr.Length);
                    }

                    bool hasMarks = false;
                    bool rtl = false;
                    for (int i = sr.Start; i < sr.Start + sr.Length;)
                    {
                        int cp = UnicodeProperties.DecodeAt(runChars, i, out int units);
                        hasMarks |= cp >= 0x300 && ShapingProperties.IsMark(cp);
                        rtl |= UnicodeProperties.GetBidiClass(cp) is BidiClass.R or BidiClass.AL;
                        i += units;
                    }

                    ShaperKind kind = TextShaper.GetShaperKind(script, hasMarks);
                    if (kind == ShaperKind.None)
                    {
                        continue;
                    }

                    // As SDM's own layout: complex scripts are shaped with their kerning.
                    bool kerning = kind is ShaperKind.Arabic or ShaperKind.Hebrew or ShaperKind.Indic or ShaperKind.Universal;
                    int start = runStart + sr.Start;
                    shaper.Shape(face, text, start, sr.Length, ReadOnlySpan<int>.Empty, script, kind, rtl, kerning);
                    Clusters(shaper, start, sr.Length, rtl, runStart, shaped);
                }
            }
            finally
            {
                TextShaper.Return(shaper);
            }

            foreach (var cluster in shaped)
            {
                for (int i = cluster.Start; i < cluster.End; i++)
                {
                    result.ClusterHead[i] = cluster.Start;
                }

                result.ClusterEnd[cluster.Start] = cluster.End;
                double width = cluster.Width * scale;
                if (mode == TextFormattingMode.Display)
                {
                    width = TextFormatterImp.RoundDipForDisplayMode(width, pixelsPerDip);
                }

                // The cluster's width split evenly between its characters (the remainder on the first).
                int ideal = (int)Math.Round(width * TextFormatterImp.ToIdeal);
                int count = cluster.End - cluster.Start;
                for (int i = cluster.Start; i < cluster.End; i++)
                {
                    result.CharAdvances[i] = ideal / count;
                }

                result.CharAdvances[cluster.Start] += ideal - ((ideal / count) * count);
            }

            // Glyphs, cluster by cluster.
            int s = 0;
            for (int head = 0; head < length; head = result.ClusterEnd[head])
            {
                result.FirstGlyph[head] = glyphs.Count;
                if (s < shaped.Count && shaped[s].Start == head)
                {
                    var cluster = shaped[s++];
                    foreach (SdmShapedGlyph g in cluster.Glyphs)
                    {
                        // Default ignorables (joiners, variation selectors) are not drawn: a blank glyph takes their place.
                        glyphs.Add(g.Hidden ? blank : (ushort)g.Glyph);
                        advances.Add(g.Advance * scale);
                        xs.Add((g.X - cluster.Left) * scale);
                        ys.Add(g.Y * scale);
                    }
                }
                else
                {
                    int cp = UnicodeProperties.DecodeAt(runChars, head, out _);
                    glyphs.Add(cmap.TryGetValue(cp, out ushort glyph) ? glyph : (ushort)0);
                    advances.Add(TextFormatterImp.IdealToRealWithNoRounding(result.CharAdvances[head]));
                    xs.Add(0);
                    ys.Add(0);
                }

                result.GlyphCount[head] = glyphs.Count - result.FirstGlyph[head];
            }

            int total = 0;
            foreach (int advance in result.CharAdvances)
            {
                total += advance;
            }

            result.IdealWidth = total;
            result.Glyphs = glyphs.ToArray();
            result.GlyphAdvances = advances.ToArray();
            result.GlyphX = xs.ToArray();
            result.GlyphY = ys.ToArray();
            return result;
        }

        /// <summary>Gets the run's characters with up to <see cref="ContextLength"/> characters of the text run on each side.</summary>
        private static char[] Context(CharacterBufferRange chars, TextRun textRun, out int runStart)
        {
            int before = 0, after = 0;
            CharacterBuffer buffer = chars.CharacterBuffer;
            int first = chars.OffsetToFirstChar;
            if (textRun is TextCharacters && textRun.CharacterBufferReference.CharacterBuffer == buffer)
            {
                int runFirst = textRun.CharacterBufferReference.OffsetToFirstChar;
                int runEnd = runFirst + textRun.Length;
                if (first >= runFirst && first + chars.Length <= runEnd)
                {
                    before = Math.Min(ContextLength, first - runFirst);
                    after = Math.Min(ContextLength, runEnd - (first + chars.Length));
                }
            }

            var text = new char[before + chars.Length + after];
            for (int i = 0; i < text.Length; i++)
            {
                text[i] = buffer[first - before + i];
            }

            runStart = before;
            return text;
        }

        /// <summary>Returns the first script of [<paramref name="start"/>, <paramref name="end"/>) that has a shaper, else Common.</summary>
        private static UnicodeScript OwnScript(ReadOnlySpan<char> text, int start, int end)
        {
            for (int i = start; i < end;)
            {
                int cp = UnicodeProperties.DecodeAt(text, i, out int units);
                UnicodeScript script = UnicodeProperties.GetScript(cp);
                if (ScriptShaping.GetShaper(script) != ShaperKind.None)
                {
                    return script;
                }

                i += units;
            }

            return UnicodeScript.Common;
        }

        /// <summary>
        /// Splits the glyphs of a shaped segment into clusters (as SDM's text layout does): a boundary falls between
        /// glyphs k-1 and k when every cluster value before it is smaller than every cluster value after it.
        /// </summary>
        private static void Clusters(TextShaper shaper, int start, int count, bool rtl, int runStart, List<(int Start, int End, int Width, SdmShapedGlyph[] Glyphs, int Left)> clusters)
        {
            ReadOnlySpan<SdmShapedGlyph> glyphs = shaper.Glyphs;
            int g = glyphs.Length;
            if (g == 0)
            {
                return;
            }

            int segmentEnd = start + count;
            int[] suffixMin = new int[g + 1];
            suffixMin[g] = segmentEnd;
            for (int k = g - 1; k >= 0; k--)
            {
                suffixMin[k] = Math.Min(suffixMin[k + 1], glyphs[k].Cluster);
            }

            int total = shaper.Advance;
            int cumulative = 0;
            int groupStart = 0;
            int prefixMax = int.MinValue;
            int charStart = start;
            for (int k = 0; k < g; k++)
            {
                prefixMax = Math.Max(prefixMax, glyphs[k].Cluster);
                bool boundary = k == g - 1 || prefixMax < suffixMin[k + 1];
                if (!boundary)
                {
                    continue;
                }

                int charEnd = k == g - 1 ? segmentEnd : Math.Clamp(suffixMin[k + 1], charStart + 1, segmentEnd);
                int width = 0;
                for (int j = groupStart; j <= k; j++)
                {
                    width += glyphs[j].Advance;
                }

                int left = rtl ? total - cumulative - width : cumulative;
                clusters.Add((charStart - runStart, charEnd - runStart, width, glyphs.Slice(groupStart, k - groupStart + 1).ToArray(), left));
                cumulative += width;
                groupStart = k + 1;
                charStart = charEnd;
            }
        }
    }
}
