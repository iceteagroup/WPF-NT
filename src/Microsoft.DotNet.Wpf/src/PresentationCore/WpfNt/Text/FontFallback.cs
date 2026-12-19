// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace MS.Internal.WpfNt.Text
{
    /// <summary>
    /// System font fallback (as DirectWrite's): characters a font has no glyphs for are drawn with an installed font
    /// that has them, instead of the font's .notdef box. The simple text line splits its runs with <see cref="Split"/>;
    /// on the full text path WPF's TypefaceMap maps the characters no family of its list (or composite font) has with
    /// <see cref="MapUnresolved"/>.
    /// </summary>
    internal static class FontFallback
    {
        /// <summary>
        /// Families tried first, in order (wide coverage of symbols, then the rest of the system fonts). The bitmap-only
        /// colour emoji fonts (Noto Color Emoji, Apple Color Emoji) are not candidates: WPF NT draws glyphs from outlines,
        /// and a face without outlines covers no characters (<c>TextInterface.Font.HasCharacter</c>), so emoji come from
        /// outline fonts (Noto Emoji, DejaVu Sans, Segoe UI Emoji and Segoe UI Symbol, Symbola, ...) in one colour.
        /// </summary>
        private static readonly string[] s_preferred =
        [
            "DejaVu Sans",
            "Roboto",
            "Noto Sans Symbols 2",
            "Noto Sans Symbols",
            "Noto Sans",
            "FreeSans",
            "FreeSerif",
            "Noto Sans CJK SC",
            "WenQuanYi Zen Hei",
            "IPAGothic",
            "Noto Emoji",
            // macOS
            "Arial Unicode MS",
            "Apple Symbols",
            "PingFang SC",
            "Hiragino Sans",
            "Apple SD Gothic Neo",
            // Windows
            "Segoe UI",
            "Segoe UI Symbol",
            "Segoe UI Historic",
            "Microsoft YaHei",
            "Yu Gothic UI",
            "Malgun Gothic",
            "Nirmala UI",
            "Segoe UI Emoji",
        ];

        /// <summary>
        /// Families tried first for right-to-left scripts, before the general list: Noto's Arabic and Hebrew faces
        /// (Linux distributions, Android's /system/fonts), then DejaVu Sans (Arabic and Hebrew) and FreeSerif/FreeSans.
        /// </summary>
        private static readonly string[] s_arabic =
        [
            "Noto Sans Arabic UI",
            "Noto Sans Arabic",
            "Noto Naskh Arabic UI",
            "Noto Naskh Arabic",
            "DejaVu Sans",
            "FreeSerif",
            "Geeza Pro", // macOS
            "Arial Unicode MS",
            "Segoe UI", // Windows
            "Arial",
            "Tahoma",
        ];

        private static readonly string[] s_hebrew =
        [
            "Noto Sans Hebrew",
            "DejaVu Sans",
            "FreeSans",
            "FreeSerif",
            "Arial Hebrew", // macOS
            "Lucida Grande",
            "Arial Unicode MS",
            "Segoe UI", // Windows
            "Arial",
            "David",
        ];

        // (code point, weight, style, stretch) -> fallback family, or null when no installed font has the character.
        private static readonly ConcurrentDictionary<(int, int, int, int), FontFamily> s_cache = new();

        private static List<FontFamily> s_families;

        /// <summary>
        /// Splits the start of <paramref name="text"/> into a run drawn with one font: returns the number of characters
        /// <paramref name="typeface"/> can draw from the start (<paramref name="fallback"/> null), or, when it cannot draw
        /// the first character, the number of characters a fallback font draws (<paramref name="fallback"/> its typeface).
        /// Returns the whole length when nothing needs to change.
        /// </summary>
        internal static int Split(Typeface typeface, CharacterBufferRange text, out Typeface fallback)
        {
            fallback = null;
            GlyphTypeface primary = typeface.TryGetGlyphTypeface();
            if (primary is null || typeface.Symbol || text.Length == 0)
            {
                return text.Length;
            }

            IDictionary<int, ushort> map = primary.CharacterToGlyphMap;
            if (IsMissing(map, text[0]))
            {
                FontFamily family = FindFamily(text[0], typeface);
                if (family is null)
                {
                    return CountWhile(text, 0, c => IsMissing(map, c) && FindFamily(c, typeface) is null);
                }

                fallback = new Typeface(family, typeface.Style, typeface.Weight, typeface.Stretch);
                GlyphTypeface fallbackGlyphs = fallback.TryGetGlyphTypeface();
                IDictionary<int, ushort> fallbackMap = fallbackGlyphs.CharacterToGlyphMap;

                // Spaces between fallback characters stay in the fallback run.
                return CountWhile(text, 1, c => (IsMissing(map, c) && !IsMissing(fallbackMap, c)) || (c == ' ' && fallbackMap.ContainsKey(' '))) + 1;
            }

            return CountWhile(text, 0, c => !IsMissing(map, c) || FindFamily(c, typeface) is null);
        }

        /// <summary>
        /// Finds a system font for the start of <paramref name="text"/>, characters that no family of a TypefaceMap
        /// has: returns the number of characters (from the start) the font has glyphs for, and the font's family, or 0
        /// when no installed font has the first character.
        /// </summary>
        internal static int MapUnresolved(CharacterBufferRange text, FontStyle style, FontWeight weight, FontStretch stretch, out FontFamily family)
        {
            family = null;
            if (text.Length == 0)
            {
                return 0;
            }

            int codePoint = CodePointAt(text, 0, out _);
            if (codePoint < 0x20 || char.IsControl((char)Math.Min(codePoint, 0xFFFF)) || codePoint == ' ')
            {
                return 0;
            }

            var typeface = new Typeface(s_anyFamily, style, weight, stretch);
            var key = (codePoint, typeface.Weight.ToOpenTypeWeight(), typeface.Style.GetStyleForInternalConstruction(), typeface.Stretch.ToOpenTypeStretch());
            family = s_cache.GetOrAdd(key, static (k, t) => Search(k.Item1, t), typeface);
            if (family is null)
            {
                return 0;
            }

            GlyphTypeface glyphs = new Typeface(family, style, weight, stretch).TryGetGlyphTypeface();
            if (glyphs is null)
            {
                family = null;
                return 0;
            }

            // The following characters the font has (spaces between them stay with them).
            IDictionary<int, ushort> map = glyphs.CharacterToGlyphMap;
            int i = 0;
            while (i < text.Length)
            {
                int cp = CodePointAt(text, i, out int units);
                if (!map.ContainsKey(cp) && cp != ' ')
                {
                    break;
                }

                i += units;
            }

            return Math.Max(i, 1);
        }

        private static readonly FontFamily s_anyFamily = new("Arial");

        private static int CodePointAt(CharacterBufferRange text, int index, out int units)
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

        private static int CountWhile(CharacterBufferRange text, int start, Func<char, bool> predicate)
        {
            int i = start;
            while (i < text.Length && predicate(text[i]))
            {
                i++;
            }

            return i - start;
        }

        // Surrogates and control characters are left to the fast path (it maps UTF-16 code units).
        private static bool IsMissing(IDictionary<int, ushort> map, char c) =>
            c >= 0x20 && !char.IsSurrogate(c) && c != ' ' && !char.IsControl(c) && !map.ContainsKey(c);

        private static FontFamily FindFamily(char c, Typeface typeface)
        {
            if (!IsMissingAnywhere(c))
            {
                return null;
            }

            var key = ((int)c, typeface.Weight.ToOpenTypeWeight(), typeface.Style.GetStyleForInternalConstruction(), typeface.Stretch.ToOpenTypeStretch());
            return s_cache.GetOrAdd(key, static (k, t) => Search(k.Item1, t), typeface);
        }

        private static bool IsMissingAnywhere(char c) => c >= 0x20 && !char.IsSurrogate(c) && !char.IsControl(c);

        private static FontFamily Search(int codePoint, Typeface typeface)
        {
            string[] script = codePoint is >= 0x0590 and < 0x0600 or >= 0xFB1D and < 0xFB50 ? s_hebrew
                : codePoint is >= 0x0600 and < 0x0900 or >= 0xFB50 and < 0xFE00 or >= 0xFE70 and < 0xFF00 ? s_arabic
                : null;
            foreach (string name in script ?? [])
            {
                var family = new FontFamily(name);
                if (Has(family, codePoint, typeface, name))
                {
                    return family;
                }
            }

            foreach (string name in s_preferred)
            {
                var family = new FontFamily(name);
                if (Has(family, codePoint, typeface, name))
                {
                    return family;
                }
            }

            foreach (FontFamily family in Families)
            {
                if (Has(family, codePoint, typeface, null))
                {
                    return family;
                }
            }

            return null;
        }

        private static List<FontFamily> Families
        {
            get
            {
                if (s_families is null)
                {
                    var families = new List<FontFamily>();
                    try
                    {
                        families.AddRange(System.Windows.Media.Fonts.SystemFontFamilies);
                    }
                    catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
                    {
                    }

                    families.Sort((a, b) => string.CompareOrdinal(a.Source, b.Source));
                    s_families = families;
                }

                return s_families;
            }
        }

        private static bool Has(FontFamily family, int codePoint, Typeface typeface, string name)
        {
            try
            {
                GlyphTypeface glyphs = new Typeface(family, typeface.Style, typeface.Weight, typeface.Stretch).TryGetGlyphTypeface();

                // A family that is not installed resolves to the default font: only accept the family asked for.
                return glyphs is not null && glyphs.CharacterToGlyphMap.ContainsKey(codePoint)
                    && (name is null || Contains(glyphs.FamilyNames.Values, name));
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }

        private static bool Contains(ICollection<string> names, string source)
        {
            foreach (string name in names)
            {
                if (string.Equals(name, source, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
