// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing.Engine.Text.OpenType;
using System.Drawing.Engine.Text.Unicode;
using System.Globalization;
using System.Text;
using OpenTypeShaper = MS.Internal.WpfNt.Text.OpenTypeShaper;

namespace MS.Internal.Text.TextInterface
{
    /// <summary>
    /// Itemization and glyph shaping (DirectWriteForwarder's <c>TextAnalyzer</c>), over the SDM font engine.
    /// </summary>
    /// <remarks>
    /// Shaping goes through SDM's OpenType shaper (<see cref="OpenTypeShaper"/>): GSUB and GPOS with DirectWrite's
    /// default features (ligatures, contextual alternates, kerning, mark positioning, the script's forms) and the
    /// run's typography features, mirrored glyphs in right-to-left runs and native digits for number substitution.
    /// </remarks>
    internal sealed unsafe class TextAnalyzer
    {
        internal const char CharHyphen = '-';

        // DWRITE_SHAPING_GLYPH_PROPERTIES / DWRITE_SHAPING_TEXT_PROPERTIES bits.
        private const uint GlyphIsClusterStart = 1 << 4;
        private const uint GlyphIsZeroWidthSpace = 1 << 6;
        private const ushort TextCanBreakShapingAfter = 1 << 2;

        // NumberSubstitutionMethod values that always substitute (NativeNational, Traditional).
        private const uint NativeNational = 3;
        private const uint Traditional = 4;

        [ThreadStatic]
        private static Shaped s_lastShaped;

        [ThreadStatic]
        private static ShapedCache s_shapedCache;

        internal TextAnalyzer()
        {
        }

        /// <summary>Splits text into runs with the same shaping properties.</summary>
        internal static IList<Span> Itemize(
            char* text,
            uint length,
            CultureInfo culture,
            Native.IDWriteFactory* pDWriteFactory,
            bool isRightToLeftParagraph,
            CultureInfo numberCulture,
            bool ignoreUserOverride,
            uint numberSubstitutionMethod,
            IClassification classificationUtility,
            CreateTextAnalysisSink pfnCreateTextAnalysisSink,
            GetScriptAnalysisList pfnGetScriptAnalysisList,
            GetNumberSubstitutionList pfnGetNumberSubstitutionList,
            CreateTextAnalysisSource pfnCreateTextAnalysisSource)
        {
            var spans = new List<Span>();
            if (length == 0)
            {
                return spans;
            }

            // Number substitution (resolved by the caller to European, Traditional or NativeNational): the runs with
            // digits are shaped with the digits of the number culture when it has native digits of its own.
            CultureInfo digitCulture = null;
            if (numberCulture != null
                && numberSubstitutionMethod is NativeNational or Traditional
                && numberCulture.NumberFormat.NativeDigits is { Length: 10 } native
                && native[0] != "0")
            {
                digitCulture = numberCulture;
            }

            // Runs split where the character attributes that matter for shaping change.
            int start = 0;
            Flags runFlags = default;
            for (int i = 0; i < (int)length;)
            {
                int codePoint = CodePointAt(text, (int)length, i, out int units);
                classificationUtility.GetCharAttribute(codePoint, out bool isCombining, out bool needsCaretInfo, out bool isIndic, out bool isDigit, out bool isLatin, out bool isStrong);
                bool isExtended = codePoint > 0xFFFF;
                var flags = new Flags(isIndic, isLatin || isDigit || !isStrong, isCombining, needsCaretInfo, isExtended, digitCulture != null && isDigit);

                if (i > start && flags.Breaks(runFlags))
                {
                    spans.Add(new Span(runFlags.ToItemProps(digitCulture), i - start));
                    start = i;
                    runFlags = default;
                }

                runFlags = runFlags.Merge(flags);
                i += units;
            }

            spans.Add(new Span(runFlags.ToItemProps(digitCulture), (int)length - start));
            return spans;
        }

        internal static void AnalyzeExtendedCharactersAndDigits(char* text, uint length, object textItemizer, byte* pCharAttribute, CultureInfo numberCulture, IClassification classificationUtility)
        {
        }

        internal void GetGlyphsAndTheirPlacements(
            char* textString,
            uint textLength,
            Font font,
            ushort blankGlyphIndex,
            bool isSideways,
            bool isRightToLeft,
            CultureInfo cultureInfo,
            DWriteFontFeature[][] features,
            uint[] featureRangeLengths,
            double fontEmSize,
            double scalingFactor,
            float pixelsPerDip,
            System.Windows.Media.TextFormattingMode textFormattingMode,
            ItemProps itemProps,
            out ushort[] clusterMap,
            out ushort[] glyphIndices,
            out int[] glyphAdvances,
            out GlyphOffset[] glyphOffsets)
        {
            Shaped shaped = Shape(textString, (int)textLength, font, blankGlyphIndex, isRightToLeft, features, featureRangeLengths, itemProps);
            clusterMap = (ushort[])shaped.ClusterMap.Clone();
            glyphIndices = (ushort[])shaped.Glyphs.Clone();
            glyphAdvances = new int[shaped.Glyphs.Length];
            glyphOffsets = new GlyphOffset[shaped.Glyphs.Length];
            Place(shaped, font, fontEmSize, scalingFactor, pixelsPerDip, textFormattingMode, glyphAdvances, glyphOffsets);
        }

        internal void GetGlyphs(
            char* textString,
            uint textLength,
            Font font,
            ushort blankGlyphIndex,
            bool isSideways,
            bool isRightToLeft,
            CultureInfo cultureInfo,
            DWriteFontFeature[][] features,
            uint[] featureRangeLengths,
            uint maxGlyphCount,
            System.Windows.Media.TextFormattingMode textFormattingMode,
            ItemProps itemProps,
            ushort* clusterMap,
            ushort* textProps,
            ushort* glyphIndices,
            uint* glyphProps,
            int* pfCanGlyphAlone,
            out uint actualGlyphCount)
        {
            Shaped shaped = Shape(textString, (int)textLength, font, blankGlyphIndex, isRightToLeft, features, featureRangeLengths, itemProps);
            actualGlyphCount = (uint)shaped.Glyphs.Length;
            if (shaped.Glyphs.Length > maxGlyphCount)
            {
                // The caller's buffers are too small: it calls again with buffers of the returned size.
                return;
            }

            for (int i = 0; i < textLength; i++)
            {
                clusterMap[i] = shaped.ClusterMap[i];
                textProps[i] = shaped.TextProps[i];
                if (pfCanGlyphAlone != null)
                {
                    pfCanGlyphAlone[i] = shaped.CanGlyphAlone[i] ? 1 : 0;
                }
            }

            for (int g = 0; g < shaped.Glyphs.Length; g++)
            {
                glyphIndices[g] = shaped.Glyphs[g];
                glyphProps[g] = shaped.GlyphProps[g];
            }
        }

        internal void GetGlyphPlacements(
            char* textString,
            ushort* clusterMap,
            ushort* textProps,
            uint textLength,
            ushort* glyphIndices,
            uint* glyphProps,
            uint glyphCount,
            Font font,
            double fontEmSize,
            double scalingFactor,
            bool isSideways,
            bool isRightToLeft,
            CultureInfo cultureInfo,
            DWriteFontFeature[][] features,
            uint[] featureRangeLengths,
            System.Windows.Media.TextFormattingMode textFormattingMode,
            ItemProps itemProps,
            float pixelsPerDip,
            int* glyphAdvances,
            out GlyphOffset[] glyphOffsets)
        {
            glyphOffsets = new GlyphOffset[glyphCount];
            var advances = new int[glyphCount];
            Shaped shaped = s_lastShaped;
            bool same = shaped != null && ReferenceEquals(shaped.Font, font) && shaped.Glyphs.Length == glyphCount && shaped.Text.Length == textLength;
            for (int i = 0; same && i < textLength; i++)
            {
                same = shaped.Text[i] == textString[i];
            }

            for (int g = 0; same && g < glyphCount; g++)
            {
                same = shaped.Glyphs[g] == glyphIndices[g];
            }

            if (!same)
            {
                shaped = Shape(textString, (int)textLength, font, 0, isRightToLeft, features, featureRangeLengths, itemProps);
                same = shaped.Glyphs.Length == glyphCount;
                for (int g = 0; same && g < glyphCount; g++)
                {
                    same = shaped.Glyphs[g] == glyphIndices[g] || (glyphProps[g] & GlyphIsZeroWidthSpace) != 0;
                }
            }

            if (same)
            {
                Place(shaped, font, fontEmSize, scalingFactor, pixelsPerDip, textFormattingMode, advances, glyphOffsets);
            }
            else
            {
                // Glyphs that are not this text's shaping: their nominal advances.
                var glyphs = new ushort[glyphCount];
                for (int i = 0; i < glyphCount; i++)
                {
                    glyphs[i] = glyphIndices[i];
                }

                Advances(font, glyphs, fontEmSize, scalingFactor, pixelsPerDip, textFormattingMode, advances);
            }

            for (int i = 0; i < glyphCount; i++)
            {
                glyphAdvances[i] = (glyphProps[i] & GlyphIsZeroWidthSpace) != 0 ? 0 : advances[i];
            }
        }

        /// <summary>
        /// Shapes the text with the font. Recent results are kept: GetGlyphPlacements follows GetGlyphs with the same
        /// text, and a line is formatted to measure it and again to draw it.
        /// </summary>
        private static Shaped Shape(char* textString, int length, Font font, ushort blankGlyph, bool isRightToLeft, DWriteFontFeature[][] features, uint[] featureRangeLengths, ItemProps itemProps)
        {
            var text = new string(textString, 0, length);
            StringBuilder keyBuilder = new StringBuilder(32).Append(isRightToLeft ? 'R' : 'L').Append(blankGlyph).Append('/').Append(itemProps?.DigitCulture?.Name);
            if (features != null && featureRangeLengths != null)
            {
                for (int r = 0; r < features.Length && r < featureRangeLengths.Length; r++)
                {
                    keyBuilder.Append('|').Append(featureRangeLengths[r]);
                    foreach (DWriteFontFeature feature in features[r] ?? Array.Empty<DWriteFontFeature>())
                    {
                        keyBuilder.Append(',').Append((int)feature.nameTag).Append('=').Append(feature.parameter);
                    }
                }
            }

            string key = keyBuilder.ToString();
            Shaped last = s_lastShaped;
            if (last != null && ReferenceEquals(last.Font, font) && last.Key == key && last.Text == text)
            {
                return last;
            }

            ShapedCache cache = length >= ShapedCache.MinLength ? s_shapedCache ??= new ShapedCache() : null;
            Shaped shaped = null;
            if (cache?.TryGet(font, key, text, out shaped) != true)
            {
                shaped = ShapeText(text, font, blankGlyph, isRightToLeft, features, featureRangeLengths, itemProps);
                shaped.Text = text;
                shaped.Key = key;
                shaped.Font = font;
                cache?.Add(shaped);
            }

            s_lastShaped = shaped;
            return shaped;
        }

        private static Shaped ShapeText(string original, Font font, ushort blankGlyph, bool isRightToLeft, DWriteFontFeature[][] features, uint[] featureRangeLengths, ItemProps itemProps)
        {
            OpenTypeFace face = font.Data.Face;
            int length = original.Length;
            char[] chars = original.ToCharArray();

            // Number substitution: the digit culture's native digits.
            if (itemProps?.DigitCulture?.NumberFormat.NativeDigits is { Length: 10 } digits)
            {
                for (int i = 0; i < length; i++)
                {
                    if (chars[i] >= '0' && chars[i] <= '9' && digits[chars[i] - '0'].Length == 1)
                    {
                        chars[i] = digits[chars[i] - '0'][0];
                    }
                }
            }

            var text = new ReadOnlyMemory<char>(chars);

            // Mirrored glyphs (bidi rule L4) in right-to-left text.
            int[] nominal = Array.Empty<int>();
            if (isRightToLeft)
            {
                nominal = new int[length];
                for (int i = 0; i < length;)
                {
                    int cp = CodePointAt(chars, i, out int units);
                    for (int u = 0; u < units; u++)
                    {
                        nominal[i + u] = -1;
                    }

                    if (UnicodeProperties.TryGetBidiMirroringGlyph(cp, out int mirror))
                    {
                        int glyph = face.GetGlyphIndex(mirror);
                        if (glyph != 0)
                        {
                            nominal[i] = glyph;
                        }
                    }

                    i += units;
                }
            }

            UnicodeScript script = ScriptOf(chars);
            var glyphs = new List<ushort>(length);
            var clusters = new List<int>(length);
            var advances = new List<int>(length);
            var xs = new List<int>(length);
            var ys = new List<int>(length);
            var hidden = new List<bool>(length);

            // Ranges with different features are shaped separately, in logical order.
            foreach ((int start, int count, uint[] enabled, uint[] disabled) in FeatureSegments(length, features, featureRangeLengths))
            {
                if (count <= 0)
                {
                    continue;
                }

                OpenTypeShaper.Result result = OpenTypeShaper.Shape(face, text, start, count, nominal, script, isRightToLeft, enabled, disabled);
                int pen = 0;
                for (int g = 0; g < result.Glyphs.Length; g++)
                {
                    // Offsets from the nominal pen position (in the reading direction for right-to-left runs).
                    int advance = result.Advances[g];
                    int nominalX = isRightToLeft ? result.Total - pen - advance : pen;
                    glyphs.Add(result.Glyphs[g]);
                    clusters.Add(result.Clusters[g]);
                    advances.Add(advance);
                    xs.Add(isRightToLeft ? nominalX - result.X[g] : result.X[g] - nominalX);
                    ys.Add(result.Y[g]);
                    hidden.Add(result.Hidden[g]);
                    pen += advance;
                }
            }

            var shaped = new Shaped
            {
                ClusterMap = new ushort[length],
                TextProps = new ushort[length],
                CanGlyphAlone = new bool[length],
            };

            // Clusters: the smallest groups of glyphs and characters that do not mix with others (a boundary falls
            // between glyphs k-1 and k when every cluster value before it is smaller than every one after it).
            int n = glyphs.Count;
            var glyphProps = new uint[n];
            var suffixMin = new int[n + 1];
            suffixMin[n] = length;
            for (int k = n - 1; k >= 0; k--)
            {
                suffixMin[k] = Math.Min(suffixMin[k + 1], clusters[k]);
            }

            // Clusters do not split a grapheme cluster (a base and its marks are one caret stop, as with DirectWrite).
            var graphemes = new bool[length + 1];
            System.Drawing.Engine.Text.Unicode.TextSegmenter.GetGraphemeClusterBoundaries(original, graphemes);
            int prefixMax = int.MinValue;
            int groupStart = 0;
            int charStart = 0;
            for (int k = 0; k < n; k++)
            {
                prefixMax = Math.Max(prefixMax, clusters[k]);
                if (k < n - 1 && (prefixMax >= suffixMin[k + 1] || !graphemes[Math.Clamp(suffixMin[k + 1], 0, length)]))
                {
                    continue;
                }

                int charEnd = k == n - 1 ? length : Math.Clamp(suffixMin[k + 1], charStart + 1, length);
                for (int c = charStart; c < charEnd; c++)
                {
                    shaped.ClusterMap[c] = (ushort)groupStart;
                    shaped.CanGlyphAlone[c] = charEnd - charStart == 1 && k == groupStart;
                }

                glyphProps[groupStart] |= GlyphIsClusterStart;
                groupStart = k + 1;
                charStart = charEnd;
            }

            for (int c = charStart; c < length; c++)
            {
                shaped.ClusterMap[c] = (ushort)Math.Max(0, n - 1);
            }

            for (int c = 0; c < length; c++)
            {
                shaped.TextProps[c] = TextCanBreakShapingAfter;
            }

            // Control characters and default ignorables: the blank glyph, without width.
            for (int g = 0; g < n; g++)
            {
                int cluster = Math.Clamp(clusters[g], 0, length - 1);
                if (hidden[g] || IsControl(original[cluster]))
                {
                    glyphs[g] = blankGlyph;
                    advances[g] = 0;
                    xs[g] = 0;
                    ys[g] = 0;
                    glyphProps[g] |= GlyphIsZeroWidthSpace;
                }
            }

            shaped.Glyphs = glyphs.ToArray();
            shaped.GlyphProps = glyphProps;
            shaped.DesignAdvances = advances.ToArray();
            shaped.OffsetX = xs.ToArray();
            shaped.OffsetY = ys.ToArray();
            return shaped;
        }

        /// <summary>The ranges of the text with the same features, with the features turned on and off in each.</summary>
        private static List<(int Start, int Count, uint[] Enabled, uint[] Disabled)> FeatureSegments(int length, DWriteFontFeature[][] features, uint[] featureRangeLengths)
        {
            var segments = new List<(int, int, uint[], uint[])>();
            if (features == null || featureRangeLengths == null || features.Length == 0)
            {
                segments.Add((0, length, null, null));
                return segments;
            }

            int start = 0;
            int segmentStart = 0;
            string previous = null;
            uint[] enabled = null, disabled = null;
            for (int r = 0; r < features.Length && r < featureRangeLengths.Length && start < length; r++)
            {
                int count = (int)Math.Min(featureRangeLengths[r], (uint)(length - start));
                var on = new List<uint>();
                var off = new List<uint>();
                foreach (DWriteFontFeature feature in features[r] ?? Array.Empty<DWriteFontFeature>())
                {
                    uint tag = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness((uint)feature.nameTag);
                    (feature.parameter == 0 ? off : on).Add(tag);
                }

                string name = string.Join(",", on) + "/" + string.Join(",", off);
                if (previous != null && name != previous)
                {
                    segments.Add((segmentStart, start - segmentStart, enabled, disabled));
                    segmentStart = start;
                }

                previous = name;
                enabled = on.ToArray();
                disabled = off.ToArray();
                start += count;
            }

            if (length > segmentStart)
            {
                segments.Add((segmentStart, length - segmentStart, enabled, disabled));
            }

            return segments;
        }

        /// <summary>The script of the text: its first script that is not Common or Inherited (Latin without one).</summary>
        private static UnicodeScript ScriptOf(char[] chars)
        {
            for (int i = 0; i < chars.Length;)
            {
                int cp = CodePointAt(chars, i, out int units);
                UnicodeScript script = UnicodeProperties.GetScript(cp);
                if (script is not (UnicodeScript.Common or UnicodeScript.Inherited or UnicodeScript.Unknown))
                {
                    return script;
                }

                i += units;
            }

            return UnicodeScript.Latin;
        }

        /// <summary>Glyph advances and offsets in the caller's units (DirectWriteForwarder's formulas for ideal and display modes).</summary>
        private static void Place(Shaped shaped, Font font, double fontEmSize, double scalingFactor, float pixelsPerDip, System.Windows.Media.TextFormattingMode mode, int[] advances, GlyphOffset[] offsets)
        {
            OpenTypeFace face = font.Data.Face;
            double designToEm = fontEmSize / face.UnitsPerEm;
            bool bold = (font.SimulationFlags & FontSimulations.Bold) != 0;
            bool display = mode == System.Windows.Media.TextFormattingMode.Display && pixelsPerDip > 0;
            for (int i = 0; i < shaped.Glyphs.Length; i++)
            {
                double advance = shaped.DesignAdvances[i] * designToEm;
                if (bold && advance > 0)
                {
                    // DirectWrite widens emboldened glyphs by 1/64 em.
                    advance += fontEmSize / 64;
                }

                double dx = shaped.OffsetX[i] * designToEm;
                double dy = shaped.OffsetY[i] * designToEm;
                if (display)
                {
                    advance = Math.Round(advance * pixelsPerDip) / pixelsPerDip;
                    dx = Math.Round(dx * pixelsPerDip) / pixelsPerDip;
                    dy = Math.Round(dy * pixelsPerDip) / pixelsPerDip;
                }

                advances[i] = (int)Math.Round(advance * scalingFactor);
                offsets[i].du = (int)Math.Round(dx * scalingFactor);
                offsets[i].dv = (int)Math.Round(dy * scalingFactor);
            }
        }

        /// <summary>Glyph advances in the caller's units (DirectWriteForwarder's formulas for ideal and display modes).</summary>
        private static void Advances(Font font, ushort[] glyphs, double fontEmSize, double scalingFactor, float pixelsPerDip, System.Windows.Media.TextFormattingMode mode, int[] advances)
        {
            OpenTypeFace face = font.Data.Face;
            double designToEm = fontEmSize / face.UnitsPerEm;
            bool bold = (font.SimulationFlags & FontSimulations.Bold) != 0;
            for (int i = 0; i < glyphs.Length; i++)
            {
                double advance = face.GetAdvanceWidth(glyphs[i]) * designToEm;
                if (bold && advance > 0)
                {
                    advance += fontEmSize / 64;
                }

                if (mode == System.Windows.Media.TextFormattingMode.Display && pixelsPerDip > 0)
                {
                    advance = Math.Round(advance * pixelsPerDip) / pixelsPerDip;
                }

                advances[i] = (int)Math.Round(advance * scalingFactor);
            }
        }

        private static bool IsControl(int codePoint) =>
            codePoint < 0x20 || (codePoint >= 0x7F && codePoint < 0xA0) || codePoint is 0x2028 or 0x2029 or 0x200B or 0xFEFF;

        private static int CodePointAt(char* text, int length, int index, out int units)
        {
            char c = text[index];
            if (char.IsHighSurrogate(c) && index + 1 < length && char.IsLowSurrogate(text[index + 1]))
            {
                units = 2;
                return char.ConvertToUtf32(c, text[index + 1]);
            }

            units = 1;
            return c;
        }

        private static int CodePointAt(char[] text, int index, out int units)
        {
            char c = text[index];
            if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                units = 2;
                return char.ConvertToUtf32(c, text[index + 1]);
            }

            units = 1;
            return c;
        }

        /// <summary>The shaping of a text with a font: glyphs in logical order, clusters, positions in font units.</summary>
        private sealed class Shaped
        {
            internal string Text { get; set; }
            internal string Key { get; set; }
            internal Font Font { get; set; }
            internal ushort[] Glyphs { get; set; }
            internal uint[] GlyphProps { get; set; }
            internal ushort[] ClusterMap { get; set; }
            internal ushort[] TextProps { get; set; }
            internal bool[] CanGlyphAlone { get; set; }
            internal int[] DesignAdvances { get; set; }
            internal int[] OffsetX { get; set; }
            internal int[] OffsetY { get; set; }
        }

        /// <summary>
        /// The texts a thread shaped last, never changed after shaping (their size, position and rounding are applied to a
        /// copy). Two halves: when the newer one is full, it becomes the older one, and what was not used since goes.
        /// </summary>
        private sealed class ShapedCache
        {
            /// <summary>
            /// Shorter texts are not kept: they are shaped fast, and many small results that live for a few frames (the
            /// changing cells of a grid) cost the garbage collector more than shaping them again.
            /// </summary>
            internal const int MinLength = 32;

            /// <summary>The characters a half holds (about 30 bytes each): two halves hold the lines of a page of text.</summary>
            private const int MaxCharacters = 64 * 1024;

            /// <summary>What an entry costs besides its characters, counted in characters.</summary>
            private const int EntryCost = 16;

            private Dictionary<(Font Font, string Key, string Text), Shaped> _newer = new();
            private Dictionary<(Font Font, string Key, string Text), Shaped> _older = new();
            private int _characters;

            internal bool TryGet(Font font, string key, string text, out Shaped shaped)
            {
                if (_newer.TryGetValue((font, key, text), out shaped))
                {
                    return true;
                }

                if (!_older.Remove((font, key, text), out shaped))
                {
                    return false;
                }

                Add(shaped);
                return true;
            }

            internal void Add(Shaped shaped)
            {
                int cost = shaped.Text.Length + EntryCost;
                if (_characters + cost > MaxCharacters)
                {
                    (_newer, _older) = (_older, _newer);
                    _newer.Clear();
                    _characters = 0;
                }

                _newer[(shaped.Font, shaped.Key, shaped.Text)] = shaped;
                _characters += cost;
            }
        }

        private readonly record struct Flags(bool IsIndic, bool IsLatin, bool HasCombiningMark, bool NeedsCaretInfo, bool HasExtended, bool HasDigits, bool IsSet = true)
        {
            internal bool Breaks(Flags run) => run.IsSet && (IsIndic != run.IsIndic || IsLatin != run.IsLatin || HasDigits != run.HasDigits);

            internal Flags Merge(Flags other) => !IsSet
                ? other
                : new Flags(IsIndic, IsLatin, HasCombiningMark || other.HasCombiningMark, NeedsCaretInfo || other.NeedsCaretInfo, HasExtended || other.HasExtended, HasDigits);

            internal ItemProps ToItemProps(CultureInfo digitCulture) =>
                ItemProps.Create(IsLatin ? (ushort)25 : (ushort)0, HasDigits ? digitCulture : null, HasCombiningMark, NeedsCaretInfo, HasExtended, IsIndic, IsLatin);
        }
    }
}
