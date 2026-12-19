// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The enumerations of WPF's text interface (formerly DirectWriteForwarder), with their DirectWrite values.

namespace MS.Internal.Text.TextInterface
{
    internal enum DWriteFontFeatureTag : int
    {
        AlternativeFractions = 1668441697,
        PetiteCapitalsFromCapitals = 1668297315,
        SmallCapitalsFromCapitals = 1668493923,
        ContextualAlternates = 1953259875,
        CaseSensitiveForms = 1702060387,
        GlyphCompositionDecomposition = 1886217059,
        ContextualLigatures = 1734962275,
        CapitalSpacing = 1886613603,
        ContextualSwash = 1752658787,
        CursivePositioning = 1936880995,
        Default = 1953261156,
        DiscretionaryLigatures = 1734962276,
        ExpertForms = 1953527909,
        Fractions = 1667330662,
        FullWidth = 1684633446,
        HalfForms = 1718378856,
        HalantForms = 1852596584,
        AlternateHalfWidth = 1953259880,
        HistoricalForms = 1953720680,
        HorizontalKanaAlternates = 1634626408,
        HistoricalLigatures = 1734962280,
        HalfWidth = 1684633448,
        HojoKanjiForms = 1869246312,
        JIS04Forms = 875589738,
        JIS78Forms = 943157354,
        JIS83Forms = 859336810,
        JIS90Forms = 809070698,
        Kerning = 1852990827,
        StandardLigatures = 1634167148,
        LiningFigures = 1836412524,
        LocalizedForms = 1818455916,
        MarkPositioning = 1802658157,
        MathematicalGreek = 1802659693,
        MarkToMarkPositioning = 1802333037,
        AlternateAnnotationForms = 1953259886,
        NLCKanjiForms = 1801677934,
        OldStyleFigures = 1836412527,
        Ordinals = 1852076655,
        ProportionalAlternateWidth = 1953259888,
        PetiteCapitals = 1885430640,
        ProportionalFigures = 1836412528,
        ProportionalWidths = 1684633456,
        QuarterWidths = 1684633457,
        RequiredLigatures = 1734962290,
        RubyNotationForms = 2036495730,
        StylisticAlternates = 1953259891,
        ScientificInferiors = 1718511987,
        SmallCapitals = 1885564275,
        SimplifiedForms = 1819307379,
        StylisticSet1 = 825258867,
        StylisticSet2 = 842036083,
        StylisticSet3 = 858813299,
        StylisticSet4 = 875590515,
        StylisticSet5 = 892367731,
        StylisticSet6 = 909144947,
        StylisticSet7 = 925922163,
        StylisticSet8 = 942699379,
        StylisticSet9 = 959476595,
        StylisticSet10 = 808547187,
        StylisticSet11 = 825324403,
        StylisticSet12 = 842101619,
        StylisticSet13 = 858878835,
        StylisticSet14 = 875656051,
        StylisticSet15 = 892433267,
        StylisticSet16 = 909210483,
        StylisticSet17 = 925987699,
        StylisticSet18 = 942764915,
        StylisticSet19 = 959542131,
        StylisticSet20 = 808612723,
        Subscript = 1935832435,
        Superscript = 1936749939,
        Swash = 1752397683,
        Titling = 1819568500,
        TraditionalNameForms = 1835101812,
        TabularFigures = 1836412532,
        TraditionalForms = 1684107892,
        ThirdWidths = 1684633460,
        Unicase = 1667853941,
        SlashedZero = 1869768058,
    }

    internal enum FactoryType : int
    {
        Shared = 0,
        Isolated = 1,
    }

    internal enum FontFaceType : int
    {
        CFF = 0,
        TrueType = 1,
        TrueTypeCollection = 2,
        Type1 = 3,
        Vector = 4,
        Bitmap = 5,
        Unknown = 6,
    }

    internal enum FontFileType : int
    {
        Unknown = 0,
        CFF = 1,
        TrueType = 2,
        TrueTypeCollection = 3,
        Type1PFM = 4,
        Type1PFB = 5,
        Vector = 6,
        Bitmap = 7,
    }

    [System.Flags]
    internal enum FontSimulations : int
    {
        None = 0,
        Bold = 1,
        Oblique = 2,
    }

    internal enum FontStretch : int
    {
        Undefined = 0,
        UltraCondensed = 1,
        ExtraCondensed = 2,
        Condensed = 3,
        SemiCondensed = 4,
        Normal = 5,
        Medium = 5,
        SemiExpanded = 6,
        Expanded = 7,
        ExtraExpanded = 8,
        UltraExpanded = 9,
    }

    internal enum FontStyle : int
    {
        Normal = 0,
        Oblique = 1,
        Italic = 2,
    }

    internal enum FontWeight : int
    {
        Thin = 100,
        ExtraLight = 200,
        UltraLight = 200,
        Light = 300,
        Normal = 400,
        Regular = 400,
        Medium = 500,
        DemiBold = 600,
        SemiBOLD = 600,
        Bold = 700,
        ExtraBold = 800,
        UltraBold = 800,
        Black = 900,
        Heavy = 900,
        ExtraBlack = 950,
        UltraBlack = 950,
    }

    internal enum InformationalStringID : int
    {
        None = 0,
        CopyrightNotice = 1,
        VersionStrings = 2,
        Trademark = 3,
        Manufacturer = 4,
        Designer = 5,
        DesignerURL = 6,
        Description = 7,
        FontVendorURL = 8,
        LicenseDescription = 9,
        LicenseInfoURL = 10,
        WIN32FamilyNames = 11,
        Win32SubFamilyNames = 12,
        PreferredFamilyNames = 13,
        PreferredSubFamilyNames = 14,
        SampleText = 15,
    }

    internal enum OpenTypeTableTag : int
    {
        CharToIndexMap = 1885433187,
        ControlValue = 544503395,
        BitmapData = 1413759557,
        BitmapLocation = 1129071173,
        BitmapScale = 1129529925,
        Editor0 = 812934245,
        Editor1 = 829711461,
        Encryption = 1887007331,
        FontHeader = 1684104552,
        FontProgram = 1835495526,
        GridfitAndScanProc = 1886609767,
        GlyphDirectory = 1919509607,
        GlyphData = 1719233639,
        HoriDeviceMetrics = 2020435048,
        HoriHeader = 1634035816,
        HorizontalMetrics = 2020896104,
        IndexToLoc = 1633906540,
        Kerning = 1852990827,
        LinearThreshold = 1213420620,
        MaxProfile = 1886937453,
        NamingTable = 1701667182,
        OS_2 = 841962319,
        Postscript = 1953722224,
        PreProgram = 1885696624,
        VertDeviceMetrics = 1481458774,
        VertHeader = 1634035830,
        VerticalMetrics = 2020896118,
        PCLT = 1414284112,
        TTO_GSUB = 1112888135,
        TTO_GPOS = 1397706823,
        TTO_GDEF = 1178944583,
        TTO_BASE = 1163084098,
        TTO_JSTF = 1179931466,
    }
}
