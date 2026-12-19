// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Value types, interfaces and small helpers of WPF's text interface. Upstream they come from the C++/CLI
// DirectWriteForwarder; WPF NT implements them in managed code over the SDM font engine (docs/PLAN.md, section 5.1).

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace MS.Internal
{
    /// <summary>A run of text with an attached element (an <c>ItemProps</c> after itemization).</summary>
    internal sealed class Span
    {
        public object element;
        public int length;

        public Span(object element, int length)
        {
            this.element = element;
            this.length = length;
        }
    }
}

namespace MS.Internal.Text.TextInterface
{
    /// <summary>Glyph metrics in design units (DirectWrite's <c>DWRITE_GLYPH_METRICS</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphMetrics
    {
        public int LeftSideBearing;
        public uint AdvanceWidth;
        public int RightSideBearing;
        public int TopSideBearing;
        public uint AdvanceHeight;
        public int BottomSideBearing;
        public int VerticalOriginY;
    }

    /// <summary>A glyph offset, in the units of the glyph advances.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GlyphOffset
    {
        public int du;
        public int dv;
    }

    /// <summary>An OpenType feature and its parameter.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DWriteFontFeature
    {
        public DWriteFontFeatureTag nameTag;
        public uint parameter;

        public DWriteFontFeature(DWriteFontFeatureTag dwriteNameTag, uint dwriteParameter)
        {
            nameTag = dwriteNameTag;
            parameter = dwriteParameter;
        }
    }

    /// <summary>A 2D transform (DirectWrite's <c>DWRITE_MATRIX</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DWriteMatrix
    {
        public float M11;
        public float M12;
        public float M21;
        public float M22;
        public float Dx;
        public float Dy;
    }

    /// <summary>Font metrics in design units.</summary>
    internal sealed class FontMetrics
    {
        public ushort DesignUnitsPerEm;
        public ushort Ascent;
        public ushort Descent;
        public short LineGap;
        public ushort CapHeight;
        public ushort XHeight;
        public short UnderlinePosition;
        public ushort UnderlineThickness;
        public short StrikethroughPosition;
        public ushort StrikethroughThickness;

        /// <summary>Gets the line spacing in ems.</summary>
        public double LineSpacing => (double)(Ascent + Descent + LineGap) / DesignUnitsPerEm;

        /// <summary>Gets the baseline position in ems.</summary>
        public double Baseline => (Ascent + (LineGap * 0.5)) / DesignUnitsPerEm;
    }

    /// <summary>Character classification used during itemization.</summary>
    internal interface IClassification
    {
        void GetCharAttribute(int unicodeScalar, out bool isCombining, out bool needsCaretInfo, out bool isIndic, out bool isDigit, out bool isLatin, out bool isStrong);
    }

    /// <summary>A source of font file bytes (file, pack URI, resource, stream).</summary>
    internal interface IFontSource
    {
        bool IsComposite { get; }

        Uri Uri { get; }

        void TestFileOpenable();

        UnmanagedMemoryStream GetUnmanagedStream();

        DateTime GetLastWriteTimeUtc();
    }

    /// <summary>Creates font sources from URI strings.</summary>
    internal interface IFontSourceFactory
    {
        IFontSource Create(string uri);
    }

    /// <summary>Localized error messages, set by PresentationCore.</summary>
    internal static class LocalizedErrorMsgs
    {
        internal static string EnumeratorNotStarted { get; set; } = "Enumeration has not started.";

        internal static string EnumeratorReachedEnd { get; set; } = "Enumeration has already finished.";
    }

    /// <summary>Character attribute flags.</summary>
    internal struct CharAttribute
    {
        [Flags]
        public enum Enum
        {
            None = 0,
            IsCombining = 1,
            NeedsCaretInfo = 2,
            IsIndic = 4,
            IsLatin = 8,
            IsStrong = 16,
            IsExtended = 32,
        }
    }

    /// <summary>Script analysis of a run (DirectWrite's <c>DWRITE_SCRIPT_ANALYSIS</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ScriptAnalysis
    {
        public ushort Script;
        public int Shapes;
    }

    /// <summary>The properties of an itemized run that affect shaping.</summary>
    internal sealed unsafe class ItemProps
    {
        private ScriptAnalysis _script;
        private bool _hasScript;

        public bool HasCombiningMark { get; private set; }

        public bool IsLatin { get; private set; }

        public bool IsIndic { get; private set; }

        public bool NeedsCaretInfo { get; private set; }

        public bool HasExtendedCharacter { get; private set; }

        public CultureInfo DigitCulture { get; private set; }

        /// <summary>Gets the script, or <see langword="null"/> (as a <c>DWRITE_SCRIPT_ANALYSIS*</c>, for upstream callers).</summary>
        public void* ScriptAnalysis => null;

        /// <summary>Gets the number substitution (none: digits are substituted by the shaper's digit culture).</summary>
        public void* NumberSubstitutionNoAddRef => null;

        /// <summary>Gets the run's script (Unicode script code, ISO 15924 order as SDM's script runs report it).</summary>
        internal ushort Script => _script.Script;

        internal bool HasScript => _hasScript;

        public bool CanShapeTogether(ItemProps other) =>
            other is not null && Equals(DigitCulture, other.DigitCulture) && _hasScript == other._hasScript && _script.Script == other._script.Script;

        public static ItemProps Create(void* scriptAnalysis, void* numberSubstitution, CultureInfo digitCulture, bool hasCombiningMark, bool needsCaretInfo, bool hasExtendedCharacter, bool isIndic, bool isLatin)
        {
            var props = new ItemProps
            {
                DigitCulture = digitCulture,
                HasCombiningMark = hasCombiningMark,
                NeedsCaretInfo = needsCaretInfo,
                HasExtendedCharacter = hasExtendedCharacter,
                IsIndic = isIndic,
                IsLatin = isLatin,
            };

            if (scriptAnalysis != null)
            {
                props._script = *(ScriptAnalysis*)scriptAnalysis;
                props._hasScript = true;
            }

            return props;
        }

        internal static ItemProps Create(ushort script, CultureInfo digitCulture, bool hasCombiningMark, bool needsCaretInfo, bool hasExtendedCharacter, bool isIndic, bool isLatin)
        {
            ItemProps props = Create(null, null, digitCulture, hasCombiningMark, needsCaretInfo, hasExtendedCharacter, isIndic, isLatin);
            props._script = new ScriptAnalysis { Script = script };
            props._hasScript = true;
            return props;
        }
    }

    // Callbacks into PresentationNative's DirectWrite analysis source/sink; WPF NT's itemizer does not use them.
    internal unsafe delegate void* CreateTextAnalysisSink();

    internal unsafe delegate int CreateTextAnalysisSource(char* text, uint length, char* culture, void* factory, bool isRightToLeft, char* numberCulture, bool ignoreUserOverride, uint numberSubstitutionMethod, void** ppTextAnalysisSource);

    internal unsafe delegate void* GetNumberSubstitutionList(void* analysisSink);

    internal unsafe delegate void* GetScriptAnalysisList(void* analysisSink);

    /// <summary>Conversions between WPF's text interface types and DirectWrite's (only the measuring mode remains).</summary>
    internal static class DWriteTypeConverter
    {
        internal static Native.DWRITE_MEASURING_MODE Convert(System.Windows.Media.TextFormattingMode measuringMode) =>
            measuringMode == System.Windows.Media.TextFormattingMode.Display ? Native.DWRITE_MEASURING_MODE.GdiClassic : Native.DWRITE_MEASURING_MODE.Natural;

        internal static System.Windows.Media.TextFormattingMode Convert(Native.DWRITE_MEASURING_MODE measuringMode) =>
            measuringMode == Native.DWRITE_MEASURING_MODE.Natural ? System.Windows.Media.TextFormattingMode.Ideal : System.Windows.Media.TextFormattingMode.Display;
    }

    /// <summary>Loads DirectWrite: nothing to load in WPF NT.</summary>
    internal static class DWriteLoader
    {
        internal static void LoadDWrite()
        {
        }

        internal static void UnloadDWrite()
        {
        }
    }
}

namespace MS.Internal.Text.TextInterface.Native
{
    /// <summary>DirectWrite's measuring modes.</summary>
    internal enum DWRITE_MEASURING_MODE
    {
        Natural = 0,
        GdiClassic = 1,
        GdiNatural = 2,
    }

    /// <summary>Placeholder for the DirectWrite factory pointer type that upstream code passes around (always null).</summary>
    internal struct IDWriteFactory
    {
    }
}
