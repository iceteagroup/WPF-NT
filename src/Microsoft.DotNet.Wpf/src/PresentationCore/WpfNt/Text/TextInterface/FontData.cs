// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing.Engine.Text.OpenType;
using System.Globalization;
using System.IO;

namespace MS.Internal.Text.TextInterface
{
    /// <summary>
    /// A parsed font face (one face of a font file, or a named instance of a variable face) and the DirectWrite-style
    /// values derived from it: design metrics, weight/stretch/style and names. Faces are shared and cached by source,
    /// index and instance. A file that was replaced is another source.
    /// </summary>
    internal sealed class FontData
    {
        private static readonly ConcurrentDictionary<(string Source, int Index, string Instance), FontData> s_cache = new();

        // The files the faces come from, so that the instances of a variable face share one.
        private static readonly ConcurrentDictionary<string, System.Drawing.Engine.Text.OpenType.FontFile> s_files = new();

        private FontMetrics _metrics;

        private FontData(OpenTypeFace face, Uri source, int faceIndex, float[] coordinates)
        {
            Face = face;
            Source = source;
            FaceIndex = faceIndex;
            Coordinates = coordinates;
        }

        internal OpenTypeFace Face { get; }

        internal Uri Source { get; }

        internal int FaceIndex { get; }

        /// <summary>
        /// Gets the design coordinates of the named instance of a variable face (SDM's <see cref="FontFaceInfo.Coordinates"/>),
        /// or null for a static face or the default instance.
        /// </summary>
        internal float[] Coordinates { get; }

        internal FontWeight Weight => (FontWeight)Math.Clamp((int)Face.Weight, 1, 999);

        internal FontStretch Stretch => (FontStretch)Math.Clamp((int)(Face.Os2?.WidthClass ?? 5), 1, 9);

        internal FontStyle Style => Face.IsItalic ? FontStyle.Italic : FontStyle.Normal;

        internal bool IsSymbol => Face.IsSymbol;

        /// <summary>Gets the design metrics, computed the way DirectWrite does.</summary>
        internal FontMetrics Metrics => _metrics ??= ComputeMetrics(Face);

        /// <summary>Loads (or gets from the cache) a face of a font file.</summary>
        /// <param name="source">The file or resource the font comes from.</param>
        /// <param name="faceIndex">The face index in a collection (TTC) file.</param>
        /// <param name="sourceFactory">Opens non-file sources (pack URIs, resources).</param>
        internal static FontData Load(Uri source, int faceIndex, IFontSourceFactory sourceFactory) => Load(source, faceIndex, null, sourceFactory);

        /// <summary>Loads (or gets from the cache) a face of a font file, at a named instance of a variable face.</summary>
        /// <param name="source">The file or resource the font comes from.</param>
        /// <param name="faceIndex">The face index in a collection (TTC) file.</param>
        /// <param name="coordinates">The design coordinates of the instance (one per axis), or null for the default instance.</param>
        /// <param name="sourceFactory">Opens non-file sources (pack URIs, resources).</param>
        internal static FontData Load(Uri source, int faceIndex, float[] coordinates, IFontSourceFactory sourceFactory)
        {
            string instance = coordinates is null ? string.Empty : string.Join(",", coordinates);
            var fontFile = source.IsFile ? new FileInfo(source.LocalPath) : null;
            string key = fontFile is { Exists: true }
                ? string.Create(CultureInfo.InvariantCulture, $"{source.AbsoluteUri}|{fontFile.LastWriteTimeUtc.Ticks}|{(global::MS.Internal.WpfNt.Text.FontIndexCache.LengthOf(fontFile.FullName))}")
                : source.AbsoluteUri;
            return s_cache.GetOrAdd((key, faceIndex, instance), _ =>
            {
                System.Drawing.Engine.Text.OpenType.FontFile file = s_files.GetOrAdd(key, _ => fontFile is { Exists: true }
                    ? System.Drawing.Engine.Text.OpenType.FontFile.Load(source.LocalPath)
                    : System.Drawing.Engine.Text.OpenType.FontFile.Load(ReadSource(source, sourceFactory)));
                return new FontData(file.GetFace(faceIndex, coordinates), source, faceIndex, coordinates);
            });
        }

        /// <summary>Whether two instances' coordinates are the same (null: the default instance).</summary>
        internal static bool SameInstance(float[] a, float[] b) =>
            a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

        /// <summary>Gets the localized values of a name ID, keyed by culture (English first).</summary>
        internal LocalizedStrings GetNames(params int[] nameIds)
        {
            var values = new List<KeyValuePair<CultureInfo, string>>();
            foreach (int nameId in nameIds)
            {
                foreach (NameRecord record in Face.Names.Records)
                {
                    if (record.NameId != nameId || record.PlatformId != 3 || string.IsNullOrEmpty(record.Value))
                    {
                        continue;
                    }

                    CultureInfo culture = CultureFromLcid(record.LanguageId);
                    if (culture is not null && !values.Exists(v => v.Key.Equals(culture)))
                    {
                        values.Add(new KeyValuePair<CultureInfo, string>(culture, record.Value));
                    }
                }

                if (values.Count > 0)
                {
                    break;
                }
            }

            if (values.Count == 0)
            {
                // Fonts without Windows-platform names (some Mac fonts): use the decoded English name.
                foreach (int nameId in nameIds)
                {
                    string name = Face.Names.GetName(nameId);
                    if (!string.IsNullOrEmpty(name))
                    {
                        values.Add(new KeyValuePair<CultureInfo, string>(CultureInfo.GetCultureInfo("en-US"), name));
                        break;
                    }
                }
            }

            values.Sort((a, b) => (a.Key.Name == "en-US" ? 0 : 1).CompareTo(b.Key.Name == "en-US" ? 0 : 1));
            return new LocalizedStrings(values);
        }

        private static CultureInfo CultureFromLcid(int lcid)
        {
            try
            {
                return CultureInfo.GetCultureInfo(lcid);
            }
            catch (CultureNotFoundException)
            {
                return null;
            }
        }

        private static byte[] ReadSource(Uri source, IFontSourceFactory sourceFactory)
        {
            if (sourceFactory is null)
            {
                throw new FileNotFoundException("WPF NT: cannot open font source.", source.ToString());
            }

            IFontSource fontSource = sourceFactory.Create(source.AbsoluteUri);
            using UnmanagedMemoryStream stream = fontSource.GetUnmanagedStream();
            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        /// <summary>DirectWrite's font metrics from the OpenType tables.</summary>
        private static FontMetrics ComputeMetrics(OpenTypeFace face)
        {
            int unitsPerEm = face.UnitsPerEm;
            Os2Table os2 = face.Os2;
            HorizontalHeaderTable hhea = face.Hhea;

            int ascent, descent, lineGap;
            const int UseTypoMetrics = 1 << 7;
            if (os2 is not null && os2.HasTypoAndWinMetrics && (os2.FsSelection & UseTypoMetrics) != 0)
            {
                ascent = os2.TypoAscender;
                descent = -os2.TypoDescender;
                lineGap = os2.TypoLineGap;
            }
            else if (os2 is not null && os2.HasTypoAndWinMetrics && os2.WinAscent + os2.WinDescent > 0)
            {
                ascent = os2.WinAscent;
                descent = os2.WinDescent;
                lineGap = Math.Max(0, (hhea.Ascender - hhea.Descender + hhea.LineGap) - (ascent + descent));
            }
            else
            {
                ascent = hhea.Ascender;
                descent = -hhea.Descender;
                lineGap = hhea.LineGap;
            }

            int capHeight = os2 is { Version: >= 2, CapHeight: > 0 } ? os2.CapHeight : (int)(unitsPerEm * 0.7);
            int xHeight = os2 is { Version: >= 2, XHeight: > 0 } ? os2.XHeight : (int)(unitsPerEm * 0.5);
            PostTable post = face.Post;
            int underlineThickness = post is { UnderlineThickness: > 0 } ? post.UnderlineThickness : Math.Max(1, unitsPerEm / 14);
            int underlinePosition = post is { UnderlinePosition: not 0 } ? post.UnderlinePosition : -unitsPerEm / 10;
            int strikeThickness = os2 is { StrikeoutSize: > 0 } ? os2.StrikeoutSize : underlineThickness;
            int strikePosition = os2 is { StrikeoutPosition: > 0 } ? os2.StrikeoutPosition : xHeight / 2;

            return new FontMetrics
            {
                DesignUnitsPerEm = (ushort)unitsPerEm,
                Ascent = (ushort)Math.Clamp(ascent, 0, ushort.MaxValue),
                Descent = (ushort)Math.Clamp(descent, 0, ushort.MaxValue),
                LineGap = (short)Math.Clamp(lineGap, short.MinValue, short.MaxValue),
                CapHeight = (ushort)Math.Clamp(capHeight, 0, ushort.MaxValue),
                XHeight = (ushort)Math.Clamp(xHeight, 0, ushort.MaxValue),
                UnderlinePosition = (short)underlinePosition,
                UnderlineThickness = (ushort)underlineThickness,
                StrikethroughPosition = (short)strikePosition,
                StrikethroughThickness = (ushort)strikeThickness,
            };
        }
    }
}
