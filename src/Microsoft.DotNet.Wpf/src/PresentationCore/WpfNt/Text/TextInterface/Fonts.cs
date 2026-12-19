// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing.Engine.Text.OpenType;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.Text.TextInterface
{
    /// <summary>
    /// Creates font collections, faces and text analyzers (DirectWriteForwarder's <c>Factory</c>), over the SDM font
    /// engine.
    /// </summary>
    internal sealed unsafe class Factory
    {
        private readonly IFontSourceCollectionFactory _fontSourceCollectionFactory;
        private readonly IFontSourceFactory _fontSourceFactory;
        private FontCollection _systemFontCollection;

        private Factory(IFontSourceCollectionFactory fontSourceCollectionFactory, IFontSourceFactory fontSourceFactory)
        {
            _fontSourceCollectionFactory = fontSourceCollectionFactory;
            _fontSourceFactory = fontSourceFactory;
        }

        /// <summary>Gets the DirectWrite factory: there is none in WPF NT.</summary>
        internal Native.IDWriteFactory* DWriteFactory => null;

        internal IFontSourceFactory FontSourceFactory => _fontSourceFactory;

        internal static Factory Create(FactoryType factoryType, IFontSourceCollectionFactory fontSourceCollectionFactory, IFontSourceFactory fontSourceFactory) =>
            new(fontSourceCollectionFactory, fontSourceFactory);

        internal FontFile CreateFontFile(Uri filePathUri) => new(filePathUri);

        internal FontFace CreateFontFace(Uri filePathUri, uint faceIndex) => CreateFontFace(filePathUri, faceIndex, FontSimulations.None);

        internal FontFace CreateFontFace(Uri filePathUri, uint faceIndex, FontSimulations fontSimulationFlags) =>
            new(FontData.Load(filePathUri, (int)faceIndex, _fontSourceFactory), fontSimulationFlags);

        internal FontCollection GetSystemFontCollection()
        {
            if (_systemFontCollection is null)
            {
                // The startup trace: the time the first text waits for the installed fonts (the index is built on the
                // thread pool at startup, MS.Internal.WpfNt.StartupWarmup).
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                _systemFontCollection = new FontCollection(this, SystemFaces(), isSystem: true);
                global::WpfNt.Platform.Diagnostics.StartupTrace.AddDuration("system_font_collection", start);
            }

            return _systemFontCollection;
        }

        /// <summary>
        /// The installed fonts: SDM's index (fontconfig on Linux, the system folders on Windows and macOS), or on
        /// Android and iOS the platform's font directories (/system/fonts; on iOS /System/Library/Fonts, which in the
        /// iOS Simulator is the simulated system's below IPHONE_SIMULATOR_ROOT, not the Mac's that SDM would find); both
        /// through the persistent font index cache (FontIndexCache).
        /// </summary>
        private static IEnumerable<FontFaceInfo> SystemFaces()
        {
            if (OperatingSystem.IsAndroid() || (OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst()))
            {
                return MS.Internal.WpfNt.Text.FontIndexCache.Load(global::WpfNt.Platform.PlatformServices.Current.FontDirectories).Faces;
            }

            return MS.Internal.WpfNt.Text.FontIndexCache.SystemIndex.Faces;
        }

        /// <summary>Gets the collection of the fonts in a folder (or the folder of a file).</summary>
        internal FontCollection GetFontCollection(Uri uri)
        {
            var faces = new List<FontFaceInfo>();
            if (uri.IsFile && File.Exists(uri.LocalPath))
            {
                // A font file (file:///fonts/font.ttf#Family) rather than a folder.
                try
                {
                    faces.AddRange(FontInfoReader.ReadFile(uri.LocalPath));
                }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
                {
                }
            }
            else if (uri.IsFile && Directory.Exists(uri.LocalPath))
            {
                foreach (string file in Directory.EnumerateFiles(uri.LocalPath))
                {
                    try
                    {
                        faces.AddRange(FontInfoReader.ReadFile(file));
                    }
                    catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
            else if (!uri.IsFile && _fontSourceCollectionFactory is not null)
            {
                // Resources and other non-file locations (a missing file or folder has no fonts).
                foreach (IFontSource source in _fontSourceCollectionFactory.Create(uri.AbsoluteUri))
                {
                    try
                    {
                        using UnmanagedMemoryStream stream = source.GetUnmanagedStream();
                        byte[] bytes = new byte[stream.Length];
                        stream.ReadExactly(bytes);
                        foreach (FontFaceInfo info in FontInfoReader.ReadMemory(bytes))
                        {
                            faces.Add(info);
                            _sourceUris[info] = source.Uri;
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }

            return new FontCollection(this, faces);
        }

        internal TextAnalyzer CreateTextAnalyzer() => new();

        internal static bool IsLocalUri(Uri uri) => uri.IsFile && uri.IsLoopback && !uri.IsUnc;

        /// <summary>The URI of a face read from memory (non-file font sources).</summary>
        private readonly Dictionary<FontFaceInfo, Uri> _sourceUris = new();

        internal Uri SourceOf(FontFaceInfo info) =>
            _sourceUris.TryGetValue(info, out Uri uri) ? uri : new Uri(info.Path ?? throw new InvalidOperationException("WPF NT: font without a source."));
    }

    /// <summary>A collection of font families.</summary>
    internal sealed class FontCollection
    {
        private readonly List<FontFamily> _families;
        private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);

        private readonly bool _isSystem;

        internal FontCollection(Factory factory, IEnumerable<FontFaceInfo> faces, bool isSystem = false)
        {
            Factory = factory;
            _isSystem = isSystem;
            _families = faces
                .GroupBy(FamilyNameOf, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new FontFamily(this, g.Key, g.ToList()))
                .ToList();
            for (int i = 0; i < _families.Count; i++)
            {
                foreach (string name in _families[i].AllNames)
                {
                    _index.TryAdd(name, i);
                }
            }
        }

        internal Factory Factory { get; }

        internal uint FamilyCount => (uint)_families.Count;

        internal FontFamily this[uint familyIndex] => _families[(int)familyIndex];

        internal FontFamily this[string familyName] => FindFamilyName(familyName, out uint index) ? _families[(int)index] : null;

        internal bool FindFamilyName(string familyName, out uint index)
        {
            if (familyName is not null && _index.TryGetValue(familyName, out int i))
            {
                index = (uint)i;
                return true;
            }

            // System fonts: well-known Windows families resolve to installed, metric-compatible substitutes (Arial →
            // Liberation Sans, Calibri → Carlito, ...), and Windows UI fonts to the platform's sans serif.
            if (_isSystem && familyName is not null)
            {
                foreach (string substitute in Substitutes(familyName))
                {
                    if (_index.TryGetValue(substitute, out i))
                    {
                        _index.TryAdd(familyName, i);
                        index = (uint)i;
                        return true;
                    }
                }
            }

            index = uint.MaxValue;
            return false;
        }

        private static IEnumerable<string> Substitutes(string familyName)
        {
            // Verdana is a wide face (its lowercase is about a sixth wider than Arial's). SDM lists the Arial-metric
            // fonts for it, which makes text set in Verdana (LINQPad's result grids) narrow and tight; DejaVu Sans and
            // Bitstream Vera Sans, drawn to Verdana's proportions, come first.
            if (familyName.Trim().Equals("Verdana", StringComparison.OrdinalIgnoreCase))
            {
                yield return "DejaVu Sans";
                yield return "Bitstream Vera Sans";
            }

            foreach (string name in FontCollectionIndex.GetSubstitutes(familyName))
            {
                yield return name;
            }

            switch (familyName.Trim().ToLowerInvariant())
            {
                case "segoe ui":
                case "segoe ui variable":
                case "tahoma":
                case "microsoft sans serif":
                case "ms shell dlg":
                case "ms shell dlg 2":
                    foreach (string name in FontCollectionIndex.GetGenericFamilyCandidates(GenericFamily.SansSerif))
                    {
                        yield return name;
                    }

                    break;
            }

            // Android (/system/fonts) has none of the families above: Roboto is its UI sans serif, Noto Serif its
            // serif, Droid Sans Mono its monospace font. Unknown web fonts (Inter) also map to Roboto there.
            // macOS has the Windows core fonts but not the Linux ones (Liberation, DejaVu, Noto): those map to
            // Helvetica Neue, Times and Menlo.
            // Windows has its core fonts but not the Linux ones (Liberation, DejaVu, Noto) nor web fonts (Inter):
            // those map to Segoe UI, Times New Roman and Consolas.
            IEnumerable<string> platform = OperatingSystem.IsAndroid() ? AndroidSubstitutes(familyName)
                : OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? MacSubstitutes(familyName)
                : OperatingSystem.IsWindows() ? WindowsSubstitutes(familyName)
                : [];
            foreach (string name in platform)
            {
                yield return name;
            }
        }

        private static IEnumerable<string> MacSubstitutes(string familyName)
        {
            switch (familyName.Trim().ToLowerInvariant())
            {
                case "liberation serif":
                case "dejavu serif":
                case "noto serif":
                case "freeserif":
                case "tinos":
                case "cambria":
                case "ms serif":
                    return ["Times New Roman", "Times"];
                case "liberation mono":
                case "dejavu sans mono":
                case "noto sans mono":
                case "freemono":
                case "cousine":
                case "consolas":
                case "lucida console":
                case "cascadia mono":
                case "cascadia code":
                    return ["Menlo", "Courier New", "Courier"];
                case "segoe ui":
                case "segoe ui variable":
                case "segoe ui variable text":
                case "segoe ui variable display":
                case "liberation sans":
                case "dejavu sans":
                case "noto sans":
                case "freesans":
                case "arimo":
                case "carlito":
                case "calibri":
                case "roboto":
                case "inter":
                case "microsoft sans serif":
                case "ms sans serif":
                case "ms shell dlg":
                case "ms shell dlg 2":
                    return ["Helvetica Neue", "Helvetica", "Arial"];
                default:
                    return [];
            }
        }

        private static IEnumerable<string> WindowsSubstitutes(string familyName)
        {
            switch (familyName.Trim().ToLowerInvariant())
            {
                case "liberation serif":
                case "dejavu serif":
                case "noto serif":
                case "freeserif":
                case "tinos":
                case "times":
                case "new york":
                    return ["Times New Roman", "Georgia"];
                case "liberation mono":
                case "dejavu sans mono":
                case "noto sans mono":
                case "freemono":
                case "cousine":
                case "menlo":
                case "monaco":
                case "sf mono":
                case "droid sans mono":
                case "ubuntu mono":
                    return ["Consolas", "Cascadia Mono", "Courier New"];
                case "liberation sans":
                case "dejavu sans":
                case "noto sans":
                case "freesans":
                case "arimo":
                case "roboto":
                case "inter":
                case "helvetica":
                case "helvetica neue":
                case "sf pro":
                case "sf pro text":
                case "sf pro display":
                case "san francisco":
                case "ubuntu":
                case "cantarell":
                case "droid sans":
                    return ["Segoe UI", "Arial"];
                default:
                    return [];
            }
        }

        private static IEnumerable<string> AndroidSubstitutes(string familyName)
        {
            switch (familyName.Trim().ToLowerInvariant())
            {
                case "times new roman":
                case "times":
                case "georgia":
                case "cambria":
                case "ms serif":
                case "liberation serif":
                case "dejavu serif":
                    return ["Noto Serif", "Droid Serif"];
                case "courier new":
                case "courier":
                case "consolas":
                case "lucida console":
                case "cascadia mono":
                case "cascadia code":
                case "liberation mono":
                case "dejavu sans mono":
                    return ["Droid Sans Mono", "Cutive Mono", "Noto Sans Mono"];
                case "segoe ui":
                case "segoe ui variable":
                case "segoe ui variable text":
                case "segoe ui variable display":
                case "tahoma":
                case "verdana":
                case "arial":
                case "helvetica":
                case "calibri":
                case "microsoft sans serif":
                case "ms sans serif":
                case "ms shell dlg":
                case "ms shell dlg 2":
                case "liberation sans":
                case "dejavu sans":
                case "noto sans":
                case "inter":
                    return ["Roboto", "Droid Sans"];
                default:
                    return [];
            }
        }

        internal Font GetFontFromFontFace(FontFace fontFace)
        {
            foreach (FontFamily family in _families)
            {
                foreach (Font font in family)
                {
                    if (font.Matches(fontFace.Data.Source, fontFace.Data.FaceIndex, fontFace.Data.Coordinates))
                    {
                        return font.WithSimulations(fontFace.SimulationFlags);
                    }
                }
            }

            return null;
        }

        /// <summary>The family a face belongs to: its WWS family, else typographic family, else legacy family.</summary>
        private static string FamilyNameOf(FontFaceInfo info) =>
            info.WwsFamilyNames.Count > 0 ? info.WwsFamilyNames[0] : info.TypographicFamilyNames.Count > 0 ? info.TypographicFamilyNames[0] : info.FamilyName;
    }

    /// <summary>A list of fonts.</summary>
    internal class FontList : IEnumerable<Font>
    {
        private protected readonly List<Font> _fonts;

        internal FontList(FontCollection collection, List<Font> fonts)
        {
            FontsCollection = collection;
            _fonts = fonts;
        }

        internal FontCollection FontsCollection { get; }

        internal uint Count => (uint)_fonts.Count;

        internal Font this[uint index] => _fonts[(int)index];

        public IEnumerator<Font> GetEnumerator() => _fonts.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>A font family: fonts that differ only by weight, stretch and style.</summary>
    internal sealed class FontFamily : FontList
    {
        private readonly List<FontFaceInfo> _faces;
        private LocalizedStrings _familyNames;

        internal FontFamily(FontCollection collection, string name, List<FontFaceInfo> faces)
            : base(collection, new List<Font>())
        {
            OrdinalName = name;
            _faces = faces;
            foreach (FontFaceInfo face in faces)
            {
                _fonts.Add(new Font(this, face, FontSimulations.None));
            }

            AddSimulatedFonts();
        }

        /// <summary>
        /// Adds the simulated fonts DirectWrite lists in a family that lacks faces: an oblique of every upright face
        /// without an italic of its weight and stretch, and an emboldened version of the heaviest regular-weight face of
        /// each stretch and slope that has no semibold or heavier face. WPF picks typefaces from the family's list
        /// (<c>PhysicalFontFamily.MapGlyphTypeface</c>), so this is how bold and italic text in such a family is
        /// synthesized.
        /// </summary>
        private void AddSimulatedFonts()
        {
            var fonts = new List<Font>(_fonts);
            foreach (Font font in _fonts)
            {
                if (font.Style == FontStyle.Normal
                    && !_fonts.Exists(f => f.Style != FontStyle.Normal && f.Stretch == font.Stretch && f.Weight == font.Weight))
                {
                    fonts.Add(font.WithSimulations(FontSimulations.Oblique));
                }
            }

            int count = fonts.Count;
            for (int i = 0; i < count; i++)
            {
                Font font = fonts[i];
                bool slanted = font.Style != FontStyle.Normal;
                int weight = (int)font.Weight;
                if (weight < 350 || weight >= 600)
                {
                    continue;
                }

                bool SameGroup(Font f) => f.Stretch == font.Stretch && (f.Style != FontStyle.Normal) == slanted;
                if (fonts.Exists(f => SameGroup(f) && ((int)f.Weight >= 600 || ((int)f.Weight > weight && (int)f.Weight < 600))))
                {
                    continue;
                }

                fonts.Add(font.WithSimulations(font.SimulationFlags | FontSimulations.Bold));
            }

            _fonts.Clear();
            _fonts.AddRange(fonts);
        }

        internal string OrdinalName { get; }

        internal bool IsComposite => false;

        internal bool IsPhysical => true;

        internal IEnumerable<string> AllNames =>
            _faces.SelectMany(f => f.WwsFamilyNames.Concat(f.TypographicFamilyNames).Concat(f.FamilyNames)).Append(OrdinalName).Distinct(StringComparer.OrdinalIgnoreCase);

        internal LocalizedStrings FamilyNames => _familyNames ??= new LocalizedStrings(new[] { new KeyValuePair<CultureInfo, string>(CultureInfo.GetCultureInfo("en-US"), OrdinalName) });

        internal FontMetrics Metrics => GetFirstMatchingFont(FontWeight.Normal, FontStretch.Normal, FontStyle.Normal).Metrics;

        internal FontMetrics DisplayMetrics(float emSize, float pixelsPerDip) => Metrics;

        /// <summary>The best match for a weight, stretch and style (DirectWrite's rules), simulating bold or oblique when needed.</summary>
        internal Font GetFirstMatchingFont(FontWeight weight, FontStretch stretch, FontStyle style)
        {
            Font best = _fonts.OrderBy(f => MatchScore(f, weight, stretch, style)).First();
            var simulations = FontSimulations.None;
            if ((int)weight >= 600 && (int)best.Weight < 600 && (int)best.Weight + 150 < (int)weight)
            {
                simulations |= FontSimulations.Bold;
            }

            if (style != FontStyle.Normal && best.Style == FontStyle.Normal)
            {
                simulations |= FontSimulations.Oblique;
            }

            return simulations == FontSimulations.None ? best : best.WithSimulations(simulations);
        }

        internal FontList GetMatchingFonts(FontWeight weight, FontStretch stretch, FontStyle style) =>
            new(FontsCollection, _fonts.OrderBy(f => MatchScore(f, weight, stretch, style)).ToList());

        private static int MatchScore(Font font, FontWeight weight, FontStretch stretch, FontStyle style)
        {
            int score = Math.Abs((int)font.Stretch - (int)stretch) * 10000;
            if (font.Style != style)
            {
                score += style == FontStyle.Normal || font.Style == FontStyle.Normal ? 5000 : 1000;
            }

            int w = (int)weight, fw = (int)font.Weight;
            score += w <= 500 ? (fw <= w ? w - fw : 500 + fw - w) : (fw >= w ? fw - w : 500 + w - fw);
            return score;
        }
    }

    /// <summary>A font of a family: one face, possibly with simulations.</summary>
    internal sealed class Font
    {
        private readonly FontFaceInfo _info;
        private FontData _data;
        private FontFace _face;

        internal Font(FontFamily family, FontFaceInfo info, FontSimulations simulations)
        {
            Family = family;
            _info = info;
            SimulationFlags = simulations;
        }

        internal FontFamily Family { get; }

        internal FontSimulations SimulationFlags { get; }

        internal FontWeight Weight => (SimulationFlags & FontSimulations.Bold) != 0 ? FontWeight.Bold : (FontWeight)Math.Clamp(_info.Weight, 1, 999);

        internal FontStretch Stretch => (FontStretch)Math.Clamp((int)_info.WidthClass, 1, 9);

        internal FontStyle Style => (SimulationFlags & FontSimulations.Oblique) != 0 ? FontStyle.Oblique : _info.IsItalic ? FontStyle.Italic : FontStyle.Normal;

        internal bool IsSymbolFont => _info.IsSymbol;

        internal FontMetrics Metrics => Data.Metrics;

        internal FontMetrics DisplayMetrics(float emSize, float pixelsPerDip) => Metrics;

        internal double Version => Data.Face.Head.FontRevision;

        internal LocalizedStrings FaceNames => Data.GetNames(NameIds.TypographicSubfamilyName, NameIds.SubfamilyName);

        /// <summary>
        /// Gets a native-style pointer to this font, for the composition engine (the glyph run resource releases it).
        /// </summary>
        internal IntPtr DWriteFontAddRef => new FontReference(this).Pointer;

        internal FontData Data => _data ??= FontData.Load(Family.FontsCollection.Factory.SourceOf(_info), _info.FaceIndex, _info.Coordinates, Family.FontsCollection.Factory.FontSourceFactory);

        internal static void ResetFontFaceCache()
        {
        }

        internal FontFace GetFontFace() => _face ??= new FontFace(Data, SimulationFlags);

        internal bool GetInformationalStrings(InformationalStringID informationalStringID, out LocalizedStrings informationalStrings)
        {
            int nameId = informationalStringID switch
            {
                InformationalStringID.CopyrightNotice => 0,
                InformationalStringID.VersionStrings => 5,
                InformationalStringID.Trademark => 7,
                InformationalStringID.Manufacturer => 8,
                InformationalStringID.Designer => 9,
                InformationalStringID.DesignerURL => 12,
                InformationalStringID.Description => 10,
                InformationalStringID.FontVendorURL => 11,
                InformationalStringID.LicenseDescription => 13,
                InformationalStringID.LicenseInfoURL => 14,
                InformationalStringID.WIN32FamilyNames => 1,
                InformationalStringID.Win32SubFamilyNames => 2,
                InformationalStringID.PreferredFamilyNames => 16,
                InformationalStringID.PreferredSubFamilyNames => 17,
                InformationalStringID.SampleText => 19,
                _ => -1,
            };

            informationalStrings = nameId < 0 ? new LocalizedStrings(Array.Empty<KeyValuePair<CultureInfo, string>>()) : Data.GetNames(nameId);
            return informationalStrings.Count > 0;
        }

        /// <summary>
        /// Whether the face has glyph outlines (<c>glyf</c>, <c>CFF </c> or <c>CFF2</c>). Bitmap-only faces (the colour
        /// emoji fonts Noto Color Emoji, CBDT, and Apple Color Emoji, sbix) have none, and WPF NT draws glyphs from
        /// outlines only (no colour glyphs, docs/sdm-issues/colour-fonts.md).
        /// </summary>
        internal bool HasOutlines => _info.OutlineFormat != OutlineFormat.None;

        /// <summary>
        /// Whether the font has a glyph for a character. A face without outlines has none it could draw: it stays in
        /// the collection (listed and resolvable by name, as DirectWrite lists it) but covers no characters, so WPF's
        /// font mapping and the system fallback (FontFallback) draw its characters with a font that has outlines,
        /// instead of empty advances.
        /// </summary>
        internal bool HasCharacter(uint unicodeValue) => HasOutlines && Data.Face.GetGlyphIndex((int)unicodeValue) != 0;

        internal bool Matches(Uri source, int faceIndex, float[] coordinates) =>
            _info.FaceIndex == faceIndex && FontData.SameInstance(_info.Coordinates, coordinates) &&
            string.Equals(Family.FontsCollection.Factory.SourceOf(_info).AbsoluteUri, source.AbsoluteUri, StringComparison.Ordinal);

        internal Font WithSimulations(FontSimulations simulations) =>
            simulations == SimulationFlags ? this : new Font(Family, _info, simulations);
    }

    /// <summary>The native-pointer form of a <see cref="Font"/> (what <c>IDWriteFont*</c> was in glyph run commands).</summary>
    internal sealed class FontReference : NativeObject
    {
        internal FontReference(Font font) => Font = font;

        internal Font Font { get; }
    }

    /// <summary>The native-pointer form of a <see cref="FontFace"/> (what <c>IDWriteFontFace*</c> was).</summary>
    internal sealed class FontFaceReference : NativeObject
    {
        internal FontFaceReference(FontFace face) => Face = face;

        internal FontFace Face { get; }
    }

    /// <summary>A font face: glyphs, metrics and tables of one face, with simulations.</summary>
    internal sealed unsafe class FontFace : IDisposable
    {
        internal FontFace(FontData data, FontSimulations simulations)
        {
            Data = data;
            SimulationFlags = simulations;
        }

        internal FontData Data { get; }

        internal ushort GlyphCount => (ushort)Math.Min(Data.Face.GlyphCount, ushort.MaxValue);

        internal FontMetrics Metrics => Data.Metrics;

        internal bool IsSymbolFont => Data.IsSymbol;

        internal FontSimulations SimulationFlags { get; }

        internal uint Index => (uint)Data.FaceIndex;

        internal FontFaceType Type => Data.Face.OutlineFormat == OutlineFormat.Cff ? FontFaceType.CFF : FontFaceType.TrueType;

        /// <summary>Gets a native-style pointer to this face, for milcore entry points (which release it).</summary>
        internal IntPtr DWriteFontFaceAddRef => new FontFaceReference(this).Pointer;

        internal FontFile GetFileZero() => new(Data.Source);

        internal void AddRef()
        {
        }

        internal void Release()
        {
        }

        internal void GetDesignGlyphMetrics(ushort* pGlyphIndices, uint glyphCount, GlyphMetrics* pGlyphMetrics)
        {
            OpenTypeFace face = Data.Face;
            int verticalOrigin = Data.Metrics.Ascent;
            for (uint i = 0; i < glyphCount; i++)
            {
                int glyph = pGlyphIndices[i];
                int advance = face.GetAdvanceWidth(glyph);
                System.Drawing.RectangleF bounds = face.GetGlyphBounds(glyph);
                int lsb = bounds.IsEmpty ? face.GetLeftSideBearing(glyph) : (int)bounds.Left;
                int width = bounds.IsEmpty ? 0 : (int)(bounds.Right - bounds.Left);
                int advanceHeight = face.Vhea is not null ? face.GetAdvanceHeight(glyph) : Data.Metrics.Ascent + Data.Metrics.Descent;
                int top = bounds.IsEmpty ? 0 : (int)bounds.Bottom; // font units, y up: the top of the glyph
                int bottom = bounds.IsEmpty ? 0 : (int)bounds.Top;
                pGlyphMetrics[i] = new GlyphMetrics
                {
                    LeftSideBearing = lsb,
                    AdvanceWidth = (uint)Math.Max(0, advance),
                    RightSideBearing = advance - lsb - width,
                    TopSideBearing = bounds.IsEmpty ? 0 : verticalOrigin - top,
                    AdvanceHeight = (uint)Math.Max(0, advanceHeight),
                    BottomSideBearing = bounds.IsEmpty ? 0 : advanceHeight - (verticalOrigin - bottom),
                    VerticalOriginY = verticalOrigin,
                };
            }
        }

        internal void GetDisplayGlyphMetrics(ushort* pGlyphIndices, uint glyphCount, GlyphMetrics* pGlyphMetrics, float emSize, bool useDisplayNatural, bool isSideways, float pixelsPerDip)
        {
            // Hinted (GDI-compatible) metrics come with the TrueType hinter; design metrics until then.
            GetDesignGlyphMetrics(pGlyphIndices, glyphCount, pGlyphMetrics);
        }

        internal void GetArrayOfGlyphIndices(uint* pCodePoints, uint glyphCount, ushort* pGlyphIndices)
        {
            OpenTypeFace face = Data.Face;
            for (uint i = 0; i < glyphCount; i++)
            {
                pGlyphIndices[i] = (ushort)face.GetGlyphIndex((int)pCodePoints[i]);
            }
        }

        internal bool TryGetFontTable(OpenTypeTableTag openTypeTableTag, out byte[] tableData)
        {
            ReadOnlySpan<byte> table = Data.Face.GetTable(BinaryTag((uint)openTypeTableTag));
            tableData = table.IsEmpty ? null : table.ToArray();
            return tableData is not null;
        }

        internal bool ReadFontEmbeddingRights(out ushort fsType)
        {
            fsType = Data.Face.Os2?.FsType ?? 0;
            return Data.Face.Os2 is not null;
        }

        public void Dispose()
        {
        }

        /// <summary>DirectWrite table tags are little-endian four-character codes; SDM's are big-endian.</summary>
        private static uint BinaryTag(uint tag) =>
            ((tag & 0xFF) << 24) | ((tag & 0xFF00) << 8) | ((tag >> 8) & 0xFF00) | (tag >> 24);
    }

    /// <summary>A font file.</summary>
    internal sealed class FontFile : IDisposable
    {
        private readonly Uri _uri;

        internal FontFile(Uri uri) => _uri = uri;

        internal string GetUriPath() => _uri.IsFile ? _uri.LocalPath : _uri.AbsoluteUri;

        public void Dispose()
        {
        }
    }

    /// <summary>Strings by culture (DirectWrite's <c>IDWriteLocalizedStrings</c>), read-only.</summary>
    internal sealed class LocalizedStrings : IDictionary<CultureInfo, string>
    {
        private readonly List<KeyValuePair<CultureInfo, string>> _items;

        internal LocalizedStrings()
            : this(Array.Empty<KeyValuePair<CultureInfo, string>>())
        {
        }

        internal LocalizedStrings(IEnumerable<KeyValuePair<CultureInfo, string>> items) => _items = items.ToList();

        public bool IsReadOnly => true;

        public int Count => _items.Count;

        internal uint StringsCount => (uint)_items.Count;

        public ICollection<string> Values => _items.Select(i => i.Value).ToList();

        public ICollection<CultureInfo> Keys => _items.Select(i => i.Key).ToList();

        public string this[CultureInfo key]
        {
            get => TryGetValue(key, out string value) ? value : throw new KeyNotFoundException();
            set => throw new NotSupportedException();
        }

        internal bool FindLocaleName(string localeName, out uint index)
        {
            int i = _items.FindIndex(item => string.Equals(item.Key.Name, localeName, StringComparison.OrdinalIgnoreCase));
            index = i < 0 ? 0 : (uint)i;
            return i >= 0;
        }

        internal string GetLocaleName(uint index) => _items[(int)index].Key.Name;

        internal string GetString(uint index) => _items[(int)index].Value;

        public bool ContainsKey(CultureInfo key) => _items.Exists(i => i.Key.Equals(key));

        public bool TryGetValue(CultureInfo key, out string value)
        {
            int i = _items.FindIndex(item => item.Key.Equals(key));
            value = i >= 0 ? _items[i].Value : null;
            return i >= 0;
        }

        public bool Contains(KeyValuePair<CultureInfo, string> item) => _items.Contains(item);

        public void CopyTo(KeyValuePair<CultureInfo, string>[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

        public IEnumerator<KeyValuePair<CultureInfo, string>> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(KeyValuePair<CultureInfo, string> item) => throw new NotSupportedException();

        public void Add(CultureInfo key, string value) => throw new NotSupportedException();

        public bool Remove(KeyValuePair<CultureInfo, string> item) => throw new NotSupportedException();

        public bool Remove(CultureInfo key) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();
    }
}
