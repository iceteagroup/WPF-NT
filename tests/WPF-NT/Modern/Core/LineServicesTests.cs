// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// WPF NT's managed LineServices: WPF's full text line (FullTextLine, TextStore and the LineServices callbacks) over
/// the managed line engine. Multi-run lines, hyperlinks, access keys, inline objects, tabs, OpenType features of Latin
/// text, number substitution, justification, hit testing and caret stops.
/// </summary>
public sealed class LineServicesTests : ModernTest
{
    private static readonly Typeface Liberation = TestFonts.Regular(TestFonts.LiberationSans);
    private static readonly Typeface DejaVu = TestFonts.Regular(TestFonts.DejaVuSans);

    // 1. Controls.

    /// <summary>A TextBlock with bold, italic, underlined and sized runs and a hyperlink renders and wraps.</summary>
    [Test]
    public void TextBlock_WithInlines_RendersAndWraps()
    {
        var link = new Hyperlink(new Run("a hyperlink"));
        var block = new TextBlock
        {
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            Width = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        block.Inlines.Add(new Run("Plain, "));
        block.Inlines.Add(new Bold(new Run("bold, ")));
        block.Inlines.Add(new Italic(new Run("italic, ")));
        block.Inlines.Add(new Underline(new Run("underlined")));
        block.Inlines.Add(new Run(", "));
        block.Inlines.Add(new Run("large") { FontSize = 26 });
        block.Inlines.Add(new Run(" and "));
        block.Inlines.Add(link);
        block.Inlines.Add(new Run(" in one paragraph that wraps over several lines."));
        HeadlessWindow window = Host(block, 300, 200, padding: new Thickness(10));
        Snapshot(window, "Text", "lineservices-inlines");

        double line = block.FontFamily.LineSpacing * 16;
        True(block.ActualHeight > 2.5 * line, $"wrapped: {block.ActualHeight:0.0} for lines of {line:0.0}");
        True(InkCount(window, 10, 10, 260, (int)block.ActualHeight) > 500, "text drawn");
    }

    /// <summary>A click on a hyperlink in a TextBlock raises its Click event.</summary>
    [Test]
    public void Hyperlink_Click()
    {
        int clicks = 0;
        var link = new Hyperlink(new Run("click here"));
        link.Click += (_, _) => clicks++;
        var block = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        block.Inlines.Add(new Run("Please "));
        block.Inlines.Add(link);
        block.Inlines.Add(new Run(" now."));
        HeadlessWindow window = Host(block, 300, 100, padding: new Thickness(10));

        Rect start = link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Rect end = link.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        True(end.X - start.X > 40, $"the hyperlink has a width: {start.X:0.0} to {end.X:0.0}");
        Point p = PointIn(block, new Point((start.X + end.X) / 2, start.Y + (start.Height / 2)));
        True(block.InputHitTest(new Point((start.X + end.X) / 2, start.Y + (start.Height / 2))) is Run { Parent: Hyperlink }, "hit test finds the hyperlink's run");

        // Move, press and release with the input processed in between (the hyperlink captures the mouse on press).
        window.MouseMove(p.X, p.Y);
        DoEvents();
        window.MouseDown(p.X, p.Y);
        DoEvents();
        window.MouseUp(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
    }

    /// <summary>Access keys: AccessText underlines its access key when keyboard cues show, and a label draws it.</summary>
    [Test]
    public void AccessText_UnderlinesTheAccessKey()
    {
        var text = new AccessText { Text = "_File", FontSize = 20 };
        var underlined = new TextBlock { FontSize = 20 };
        underlined.Inlines.Add(new Underline(new Run("F")));
        underlined.Inlines.Add(new Run("ile"));
        var panel = new StackPanel { Children = { text, underlined, new Label { Content = "_Edit", FontSize = 20 } } };
        // Keyboard cues (shown while Alt is down): KeyboardNavigation.ShowKeyboardCues is internal.
        var cues = (DependencyProperty)typeof(System.Windows.Input.KeyboardNavigation).GetField("ShowKeyboardCuesProperty", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
        panel.SetValue(cues, true);
        HeadlessWindow window = Host(panel, 200, 140, padding: new Thickness(10));
        Snapshot(window, "Text", "lineservices-accesskeys");

        // The underline of the F: a dark row below the baseline under the first letter only.
        Rect f = new Rect(PointIn(underlined, new Point(0, 0)), new Size(12, underlined.ActualHeight));
        int row = UnderlineRow(window, f);
        True(row > 0, "an underline under the F");
        True(InkCount(window, (int)f.X + 16, row, 30, 1) == 0, "no underline under ile");

        Equal("File", text.Text.Replace("_", string.Empty));
        Rect a = new Rect(PointIn(text, new Point(0, 0)), new Size(12, text.ActualHeight));
        True(UnderlineRow(window, a) > 0, "AccessText underlines F with keyboard cues");
    }

    /// <summary>An InlineUIContainer's element is laid out and drawn inline, after the text before it.</summary>
    [Test]
    public void InlineUIContainer_DrawsTheElementInline()
    {
        var box = new Rectangle { Width = 30, Height = 14, Fill = Brushes.Red };
        var block = new TextBlock { FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        block.Inlines.Add(new Run("Before "));
        block.Inlines.Add(new InlineUIContainer(box));
        block.Inlines.Add(new Run(" after"));
        HeadlessWindow window = Host(block, 300, 80, padding: new Thickness(10));
        Snapshot(window, "Text", "lineservices-inlineuicontainer");

        Point origin = PointIn(box, new Point(15, 7));
        Color c = PixelAt(window, (int)origin.X, (int)origin.Y);
        True(c.R > 200 && c.G < 60, $"red box drawn at its layout position: {c}");
        Point textEnd = PointIn(block, new Point(block.ActualWidth, 0));
        True(origin.X > 50 && origin.X < textEnd.X - 30, $"box between the words: {origin.X:0} (block ends at {textEnd.X:0})");
    }

    // 2. Text formatter.

    /// <summary>Tabs move to the next incremental tab stop.</summary>
    [Test]
    public void Tabs_AlignToTabStops()
    {
        using TextLine line = Format(new[] { ("a\tb\tc", Props(Liberation, 20)) }, paragraph: p => p.IncrementalTab = 100);
        Near(100, line.GetDistanceFromCharacterHit(new CharacterHit(2, 0)), 0.6);
        Near(200, line.GetDistanceFromCharacterHit(new CharacterHit(4, 0)), 0.6);
    }

    /// <summary>A line of runs with different fonts and sizes: widths add up and hit testing finds every character.</summary>
    [Test]
    public void MultiRunLine_HitTestingAndCaret()
    {
        string first = "Hello ", second = "World", third = " again";
        using TextLine line = Format(new[] { (first, Props(Liberation, 20)), (second, Props(DejaVu, 30)), (third, Props(Liberation, 14)) });
        int length = first.Length + second.Length + third.Length;
        Equal(length + 1, line.Length);
        double previous = -1;
        for (int i = 0; i < length; i++)
        {
            double leading = line.GetDistanceFromCharacterHit(new CharacterHit(i, 0));
            double trailing = line.GetDistanceFromCharacterHit(new CharacterHit(i, 1));
            True(leading > previous && trailing > leading, $"character {i}: {leading:0.0}..{trailing:0.0}");
            previous = leading;
            Equal(i, line.GetCharacterHitFromDistance((leading + trailing) / 2 - 0.5).FirstCharacterIndex);
        }

        // The large run sets the line height; bounds of a range span runs.
        True(line.Height > 30, $"line height {line.Height:0.0}");
        IList<TextBounds> bounds = line.GetTextBounds(3, 6);
        Equal(1, bounds.Count);
        Equal(2, bounds[0].TextRunBounds.Count);
        Near(line.GetDistanceFromCharacterHit(new CharacterHit(3, 0)), bounds[0].Rectangle.Left, 0.01);
    }

    /// <summary>A base letter with a combining mark is one caret stop.</summary>
    [Test]
    public void CombiningMark_IsOneCaretStop()
    {
        using TextLine line = Format(new[] { ("éx", Props(DejaVu, 20)) });
        CharacterHit next = line.GetNextCaretCharacterHit(new CharacterHit(0, 0));
        Equal(0, next.FirstCharacterIndex);
        Equal(2, next.TrailingLength);
        Near(line.GetDistanceFromCharacterHit(new CharacterHit(0, 2)), line.GetDistanceFromCharacterHit(new CharacterHit(2, 0)), 0.01);
    }

    /// <summary>Kerning (GPOS) of Latin text: "AV" is narrower than A and V apart, unless Typography.Kerning is off.</summary>
    [Test]
    public void Kerning_TightensPairs()
    {
        double pair = Width("AV", Props(Liberation, 40));
        double apart = Width("A", Props(Liberation, 40)) + Width("V", Props(Liberation, 40));
        True(pair < apart - 1, $"kerned: {pair:0.0} < {apart:0.0}");

        var typography = new Typo(kerning: false);
        double off = Width("AV", Props(Liberation, 40, typography));
        Near(apart, off, 0.05);
    }

    /// <summary>Standard ligatures (GSUB liga): "fi" is one glyph in DejaVu Sans, two with Typography.StandardLigatures off.</summary>
    [Test]
    public void Ligatures_FormOneGlyph()
    {
        using TextLine line = Format(new[] { ("fi", Props(DejaVu, 30)) });
        Equal(1, line.GetIndexedGlyphRuns().Sum(r => r.GlyphRun.GlyphIndices.Count));

        // Caret stops inside the ligature split it evenly.
        double half = line.GetDistanceFromCharacterHit(new CharacterHit(1, 0));
        True(half > 1 && half < line.Width - 1, $"caret inside the ligature at {half:0.0} of {line.Width:0.0}");

        using TextLine plain = Format(new[] { ("fi", Props(DejaVu, 30, new Typo(standardLigatures: false))) });
        Equal(2, plain.GetIndexedGlyphRuns().Sum(r => r.GlyphRun.GlyphIndices.Count));
    }

    /// <summary>Number substitution: Latin digits drawn as Arabic-Indic digits (NativeNational, Arabic culture).</summary>
    [Test]
    public void NumberSubstitution_DrawsNativeDigits()
    {
        Typeface arabic = DejaVu;
        var culture = new CultureInfo("ar-EG");
        var props = Props(arabic, 20, number: new NumberSubstitution(NumberCultureSource.Override, culture, NumberSubstitutionMethod.NativeNational), culture: culture);
        using TextLine line = Format(new[] { ("123", props) });
        arabic.TryGetGlyphTypeface(out GlyphTypeface glyphs);
        ushort one = glyphs.CharacterToGlyphMap['1'];
        ushort arabicOne = glyphs.CharacterToGlyphMap[0x0661];
        ushort drawn = line.GetIndexedGlyphRuns().First().GlyphRun.GlyphIndices[0];
        True(drawn == arabicOne && drawn != one, $"glyph {drawn} (1: {one}, Arabic-Indic one: {arabicOne})");
    }

    /// <summary>Justified paragraphs: wrapped lines fill the width; the last line does not.</summary>
    [Test]
    public void Justification_FillsWrappedLines()
    {
        string text = "The quick brown fox jumps over the lazy dog and keeps running far away.";
        var source = new Source(new[] { (text, Props(Liberation, 18)) });
        var paragraph = new Paragraph(FlowDirection.LeftToRight, source.Runs[0].Props) { Alignment = TextAlignment.Justify, Wrapping = TextWrapping.Wrap };
        TextFormatter formatter = TextFormatter.Create();
        int position = 0;
        var widths = new List<double>();
        while (position < text.Length)
        {
            using TextLine line = formatter.FormatLine(source, position, 250, paragraph, null);
            widths.Add(line.Width);
            position += line.Length;
        }

        True(widths.Count >= 3, $"lines: {widths.Count}");
        for (int i = 0; i < widths.Count - 1; i++)
        {
            Near(250, widths[i], 0.6);
        }

        True(widths[^1] < 240, $"last line not justified: {widths[^1]:0.0}");

        var block = new TextBlock { Text = text, TextAlignment = TextAlignment.Justify, TextWrapping = TextWrapping.Wrap, Width = 250, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Left };
        HeadlessWindow window = Host(block, 280, 160, padding: new Thickness(10));
        Snapshot(window, "Text", "lineservices-justify");
    }

    /// <summary>Wrapping breaks at spaces; a word longer than the line breaks within it (Wrap) or overflows (WrapWithOverflow).</summary>
    [Test]
    public void Wrapping_BreaksAtOpportunities()
    {
        string text = "alpha beta gamma";
        var props = Props(Liberation, 20);
        var source = new Source(new[] { (text, props) });
        double beta = Width("alpha beta", props);
        TextFormatter formatter = TextFormatter.Create();
        var paragraph = new Paragraph(FlowDirection.LeftToRight, props) { Wrapping = TextWrapping.Wrap };
        using (TextLine line = formatter.FormatLine(source, 0, beta + 5, paragraph, null))
        {
            Equal(11, line.Length);
            Equal(1, line.TrailingWhitespaceLength);
            Near(beta, line.Width, 0.6);
        }

        var longWord = new Source(new[] { ("abcdefghijklmnopqrstuvwxyz", props) });
        using (TextLine line = formatter.FormatLine(longWord, 0, 100, paragraph, null))
        {
            True(line.Length > 2 && line.Length < 26, $"emergency break: {line.Length}");
            True(line.Width <= 100.5, $"width {line.Width:0.0}");
        }

        var overflow = new Paragraph(FlowDirection.LeftToRight, props) { Wrapping = TextWrapping.WrapWithOverflow };
        using (TextLine line = formatter.FormatLine(longWord, 0, 100, overflow, null))
        {
            Equal(27, line.Length);
            True(line.Width > 100, $"overflows: {line.Width:0.0}");
        }
    }

    /// <summary>
    /// Trimming of full lines: Collapse returns a collapsed line (HasCollapsed, a collapsed range, the ellipsis within
    /// the width) for both trimming styles, on wrapped and single lines, in both directions.
    /// </summary>
    [Test]
    public void Trimming_CollapsesFullLines()
    {
        var props = Props(Liberation, 18);
        var bold = Props(new Typeface(Liberation.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 18);
        // The tabs take the lines off the simple path.
        var runs = new[] { ("A long\tline of text ", props), ("with bold words", bold), (" that cannot fit in the width.", props) };
        TextFormatter formatter = TextFormatter.Create();
        foreach (FlowDirection direction in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
        {
            foreach (TextWrapping wrapping in new[] { TextWrapping.NoWrap, TextWrapping.WrapWithOverflow })
            {
                var paragraph = new Paragraph(direction, props) { Wrapping = wrapping };
                string word = wrapping == TextWrapping.NoWrap ? "" : "Supercalifragilisticexpialidocious";
                var source = new Source(wrapping == TextWrapping.NoWrap ? runs : new[] { (word + "\tend", props) });
                using TextLine line = formatter.FormatLine(source, 0, 150, paragraph, null);
                True(line.HasOverflowed, $"{direction} {wrapping}: overflowed ({line.Width:0.0})");
                Equal("FullTextLine", line.GetType().Name);
                foreach (TextCollapsingProperties collapsing in new TextCollapsingProperties[]
                {
                    new TextTrailingCharacterEllipsis(150, props),
                    new TextTrailingWordEllipsis(150, props),
                })
                {
                    using TextLine collapsed = line.Collapse(collapsing);
                    string what = $"{direction} {wrapping} {collapsing.Style}";
                    True(collapsed.HasCollapsed, $"{what}: HasCollapsed");
                    True(!collapsed.HasOverflowed, $"{what}: no longer overflowed");
                    True(collapsed.Width <= 150.5, $"{what}: width {collapsed.Width:0.0}");
                    Equal(line.Length, collapsed.Length);
                    IList<TextCollapsedRange> ranges = collapsed.GetTextCollapsedRanges();
                    True(ranges is { Count: 1 } && ranges[0].Length > 0, $"{what}: a collapsed range");
                    True(collapsed.GetIndexedGlyphRuns() != null, $"{what}: glyph runs");
                    CharacterHit hit = collapsed.GetCharacterHitFromDistance(collapsed.Width + 10);
                    True(hit.FirstCharacterIndex + hit.TrailingLength <= line.Length, $"{what}: hit {hit.FirstCharacterIndex}+{hit.TrailingLength}");
                    True(collapsed.GetTextBounds(0, line.Length).Count > 0, $"{what}: bounds");
                }

                // A collapsing width the overflowed line fits in: still a collapsed line, nothing hidden, no symbol.
                using TextLine wide = line.Collapse(new TextTrailingCharacterEllipsis(line.Width + 20, props));
                True(wide.HasCollapsed && !wide.HasOverflowed, $"{direction} {wrapping}: collapsed at a width it fits");
                True(wide.GetTextCollapsedRanges() == null, $"{direction} {wrapping}: nothing hidden");
                Equal(line.Length, wide.Length);
                Near(line.Width, wide.Width, 0.6);
            }
        }
    }

    /// <summary>TextBlocks and a flow document with mixed inlines and trimming render, hit test and draw the ellipsis.</summary>
    [Test]
    public void Trimming_TextBlockAndFlowDocument()
    {
        var panel = new StackPanel { Width = 180, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        foreach (TextTrimming trimming in new[] { TextTrimming.CharacterEllipsis, TextTrimming.WordEllipsis })
        {
            foreach (TextWrapping wrapping in new[] { TextWrapping.NoWrap, TextWrapping.Wrap })
            {
                foreach (FlowDirection direction in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
                {
                    var block = new TextBlock { FontSize = 15, TextTrimming = trimming, TextWrapping = wrapping, FlowDirection = direction, MaxHeight = 40 };
                    block.Inlines.Add(new Run("Some "));
                    block.Inlines.Add(new Bold(new Run("bold")));
                    block.Inlines.Add(new Run(" and a "));
                    block.Inlines.Add(new Hyperlink(new Run("hyperlink")));
                    block.Inlines.Add(new Run(" with an extraordinarily long continuation that needs trimming"));
                    panel.Children.Add(block);
                }
            }
        }

        // A rich text box's paragraphs (PTS lines) trim with the box's TextBlock.TextTrimming.
        var document = new FlowDocument { PagePadding = new Thickness(0), FontSize = 15 };
        var para = new System.Windows.Documents.Paragraph();
        para.Inlines.Add(new Run("Flow "));
        para.Inlines.Add(new Italic(new Run("document")));
        para.Inlines.Add(new Run(" paragraph_with_a_very_long_word_that_will_not_fit_on_the_line_at_all and more"));
        document.Blocks.Add(para);
        var rich = new RichTextBox { Document = document, Height = 60, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
        rich.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        panel.Children.Add(rich);

        HeadlessWindow window = Host(panel, 220, 520, padding: new Thickness(10));
        foreach (TextBlock block in panel.Children.OfType<TextBlock>())
        {
            True(block.ActualWidth <= 180.5, "within the width");
            // Hit testing over the trimmed line goes through the collapsed line.
            for (double x = 2; x < block.ActualWidth; x += 20)
            {
                _ = block.InputHitTest(new Point(x, 8));
            }

            TextPointer end = block.ContentEnd;
            _ = end.GetCharacterRect(LogicalDirection.Backward);
        }

        True(InkCount(window, 10, 10, 180, 300) > 1000, "text drawn");
        Rect last = document.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        True(!last.IsEmpty, "the rich text box's paragraph has positions");
    }

    // Helpers.

    private static int InkCount(HeadlessWindow window, int x0, int y0, int width, int height)
    {
        int count = 0;
        for (int y = y0; y < y0 + height; y++)
        {
            for (int x = x0; x < x0 + width; x++)
            {
                Color c = PixelAt(window, x, y);
                if (c.R + c.G + c.B < 300)
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>The first row (from the bottom of <paramref name="area"/>) that is dark over most of its width, or -1.</summary>
    private static int UnderlineRow(HeadlessWindow window, Rect area)
    {
        for (int y = (int)area.Bottom - 1; y > (int)area.Top + (area.Height / 2); y--)
        {
            int dark = InkCount(window, (int)area.X + 1, y, (int)area.Width - 2, 1);
            if (dark >= area.Width - 4)
            {
                return y;
            }
        }

        return -1;
    }

    private static double Width(string text, RunProps props)
    {
        using TextLine line = Format(new[] { (text, props) });
        return line.WidthIncludingTrailingWhitespace;
    }

    private static TextLine Format((string Text, RunProps Props)[] runs, Action<Paragraph> paragraph = null)
    {
        var source = new Source(runs);
        var p = new Paragraph(FlowDirection.LeftToRight, runs[0].Props);
        paragraph?.Invoke(p);
        return TextFormatter.Create().FormatLine(source, 0, 0, p, null);
    }

    private static RunProps Props(Typeface typeface, double size, TextRunTypographyProperties typography = null, NumberSubstitution number = null, CultureInfo culture = null) =>
        new(typeface, size, typography, number, culture ?? CultureInfo.InvariantCulture);

    private sealed class Source((string Text, RunProps Props)[] runs) : TextSource
    {
        public (string Text, RunProps Props)[] Runs => runs;

        public override TextRun GetTextRun(int textSourceCharacterIndex)
        {
            int start = 0;
            foreach ((string text, RunProps props) in runs)
            {
                if (textSourceCharacterIndex < start + text.Length)
                {
                    return new TextCharacters(text, textSourceCharacterIndex - start, text.Length - (textSourceCharacterIndex - start), props);
                }

                start += text.Length;
            }

            return new TextEndOfParagraph(1);
        }

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
    }

    private sealed class RunProps(Typeface typeface, double size, TextRunTypographyProperties typography, NumberSubstitution number, CultureInfo culture) : TextRunProperties
    {
        public override Typeface Typeface => typeface;

        public override double FontRenderingEmSize => size;

        public override double FontHintingEmSize => size;

        public override TextDecorationCollection TextDecorations => null;

        public override Brush ForegroundBrush => Brushes.Black;

        public override Brush BackgroundBrush => null;

        public override CultureInfo CultureInfo => culture;

        public override TextEffectCollection TextEffects => null;

        public override TextRunTypographyProperties TypographyProperties => typography;

        public override NumberSubstitution NumberSubstitution => number;
    }

    private sealed class Paragraph(FlowDirection direction, TextRunProperties properties) : TextParagraphProperties
    {
        public TextAlignment Alignment { get; set; } = TextAlignment.Left;

        public TextWrapping Wrapping { get; set; } = TextWrapping.NoWrap;

        public double IncrementalTab { get; set; } = 96;

        public override FlowDirection FlowDirection => direction;

        public override TextAlignment TextAlignment => Alignment;

        public override double LineHeight => 0;

        public override bool FirstLineInParagraph => true;

        public override TextRunProperties DefaultTextRunProperties => properties;

        public override TextWrapping TextWrapping => Wrapping;

        public override TextMarkerProperties TextMarkerProperties => null;

        public override double Indent => 0;

        public override double DefaultIncrementalTab => IncrementalTab;
    }

    /// <summary>Typography properties with WPF's defaults, kerning and standard ligatures settable.</summary>
    private sealed class Typo(bool kerning = true, bool standardLigatures = true) : TextRunTypographyProperties
    {
        public override bool StandardLigatures => standardLigatures;

        public override bool ContextualLigatures => true;

        public override bool DiscretionaryLigatures => false;

        public override bool HistoricalLigatures => false;

        public override bool ContextualAlternates => true;

        public override bool HistoricalForms => false;

        public override bool Kerning => kerning;

        public override bool CapitalSpacing => false;

        public override bool CaseSensitiveForms => false;

        public override bool StylisticSet1 => false;

        public override bool StylisticSet2 => false;

        public override bool StylisticSet3 => false;

        public override bool StylisticSet4 => false;

        public override bool StylisticSet5 => false;

        public override bool StylisticSet6 => false;

        public override bool StylisticSet7 => false;

        public override bool StylisticSet8 => false;

        public override bool StylisticSet9 => false;

        public override bool StylisticSet10 => false;

        public override bool StylisticSet11 => false;

        public override bool StylisticSet12 => false;

        public override bool StylisticSet13 => false;

        public override bool StylisticSet14 => false;

        public override bool StylisticSet15 => false;

        public override bool StylisticSet16 => false;

        public override bool StylisticSet17 => false;

        public override bool StylisticSet18 => false;

        public override bool StylisticSet19 => false;

        public override bool StylisticSet20 => false;

        public override FontFraction Fraction => FontFraction.Normal;

        public override bool SlashedZero => false;

        public override bool MathematicalGreek => false;

        public override bool EastAsianExpertForms => false;

        public override FontVariants Variants => FontVariants.Normal;

        public override FontCapitals Capitals => FontCapitals.Normal;

        public override FontNumeralStyle NumeralStyle => FontNumeralStyle.Normal;

        public override FontNumeralAlignment NumeralAlignment => FontNumeralAlignment.Normal;

        public override FontEastAsianWidths EastAsianWidths => FontEastAsianWidths.Normal;

        public override FontEastAsianLanguage EastAsianLanguage => FontEastAsianLanguage.Normal;

        public override int StandardSwashes => 0;

        public override int ContextualSwashes => 0;

        public override int StylisticAlternates => 0;

        public override int AnnotationAlternates => 0;
    }
}
