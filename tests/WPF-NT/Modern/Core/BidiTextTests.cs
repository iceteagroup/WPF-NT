// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// WPF NT core text: bidirectional text (UAX #9 levels, reordering, mirrored brackets) and Arabic shaping on the
/// simple text line, through WPF's public text APIs (TextFormatter, FormattedText) and the controls that use them
/// (TextBlock, TextBox).
/// </summary>
public sealed class BidiTextTests : ModernTest
{
    private const string Hebrew = "\u05D0\u05D1\u05D2";       // alef bet gimel
    private const string Salam = "\u0633\u0644\u0627\u0645";  // seen lam alef meem

    // "Arabic is written from right to left, and its letters join one another." (in Arabic)
    private const string Paragraph = "\u062A\u064F\u0643\u062A\u0628 \u0627\u0644\u0644\u063A\u0629 \u0627\u0644\u0639\u0631\u0628\u064A\u0629 \u0645\u0646 \u0627\u0644\u064A\u0645\u064A\u0646 \u0625\u0644\u0649 \u0627\u0644\u064A\u0633\u0627\u0631\u060C \u0648\u062A\u062A\u0635\u0644 \u062D\u0631\u0648\u0641\u0647\u0627 \u0628\u0639\u0636\u0647\u0627 \u0628\u0628\u0639\u0636 (2024).";

    private static readonly Typeface Liberation = TestFonts.Regular(TestFonts.LiberationSans);
    private static readonly Typeface DejaVu = TestFonts.Regular(TestFonts.DejaVuSans);

    /// <summary>A font with Arabic letters: the bundled DejaVu Sans (TestFonts), the same on every operating system.</summary>
    private static Typeface ArabicTypeface() => DejaVu;

    // 1. Levels and reordering (TextFormatter).

    /// <summary>
    /// "abc ABG 123" (ABG: the Hebrew letters alef, bet, gimel) in a left-to-right paragraph: the Hebrew letters go right to left, and the number
    /// after them joins their right-to-left run (UAX #9 rules W7, N1, I1), so the line reads "abc 123 GBA".
    /// </summary>
    [Test]
    public void LeftToRightParagraph_ReversesTheHebrewRun()
    {
        string text = "abc " + Hebrew + " 123";
        using TextLine line = Format(text, Liberation, FlowDirection.LeftToRight);
        double[] x = Leading(line, text.Length);
        True(x[0] < x[1] && x[1] < x[2], "abc left to right");
        True(x[4] > x[5] && x[5] > x[6], $"Hebrew right to left: {x[4]:0.0} {x[5]:0.0} {x[6]:0.0}");
        True(x[2] < x[8] && x[10] < x[6], $"abc, then 123, then the Hebrew word: {x[2]:0.0} {x[8]:0.0} {x[10]:0.0} {x[6]:0.0}");
        True(x[8] < x[9] && x[9] < x[10], "123 left to right");
        Near(line.Width, line.WidthIncludingTrailingWhitespace, 0.01);

        // The Hebrew run is its own right-to-left glyph run.
        IndexedGlyphRun hebrew = line.GetIndexedGlyphRuns().Single(r => r.TextSourceCharacterIndex <= 4 && r.TextSourceCharacterIndex + r.TextSourceLength > 4);
        True(hebrew.GlyphRun.BidiLevel % 2 == 1, $"bidi level {hebrew.GlyphRun.BidiLevel}");
    }

    /// <summary>
    /// The same text in a right-to-left paragraph reads "123 GBA abc" from the left (the first word at the
    /// right); distances run from the right edge.
    /// </summary>
    [Test]
    public void RightToLeftParagraph_OrdersRunsFromTheRight()
    {
        string text = "abc " + Hebrew + " 123";
        using TextLine line = Format(text, Liberation, FlowDirection.RightToLeft, width: 400);

        // Distances are measured from the leading (right) edge: abc first, then the Hebrew word, then the digits.
        double[] u = Leading(line, text.Length);
        True(u[0] < u[4] && u[6] < u[10], $"abc, Hebrew, 123 from the right edge: {u[0]:0.0} {u[4]:0.0} {u[6]:0.0} {u[10]:0.0}");
        True(u[4] < u[5] && u[5] < u[6], $"Hebrew from the right edge: {u[4]:0.0} {u[5]:0.0} {u[6]:0.0}");
        True(u[0] > u[1] && u[1] > u[2], "abc reads left to right (decreasing distance from the right edge)");
        True(u[8] > u[9] && u[9] > u[10], "123 reads left to right");

        // Hit testing returns to the characters.
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ')
            {
                continue;
            }

            double leading = line.GetDistanceFromCharacterHit(new CharacterHit(i, 0));
            double trailing = line.GetDistanceFromCharacterHit(new CharacterHit(i, 1));
            CharacterHit hit = line.GetCharacterHitFromDistance((leading + trailing) / 2 + (leading < trailing ? -0.5 : 0.5));
            Equal(i, hit.FirstCharacterIndex);
        }
    }

    /// <summary>Brackets in a right-to-left run are drawn with their mirrored glyphs (rule L4).</summary>
    [Test]
    public void Brackets_AreMirroredInRightToLeftText()
    {
        GlyphTypeface glyphs = GlyphsOf(Liberation);
        ushort open = glyphs.CharacterToGlyphMap['('];
        ushort close = glyphs.CharacterToGlyphMap[')'];

        string rtl = "\u05D0(\u05D1)";
        using TextLine line = Format(rtl, Liberation, FlowDirection.RightToLeft, width: 300);
        Equal(close, GlyphOf(line, 1));
        Equal(open, GlyphOf(line, 3));

        // Left to right: the glyphs of the characters.
        using TextLine ltr = Format("a(b)", Liberation, FlowDirection.LeftToRight);
        Equal(open, GlyphOf(ltr, 1));
    }

    /// <summary>Explicit embeddings and isolates: an RLO override reverses Latin letters; an LRI isolate keeps a Latin phrase.</summary>
    [Test]
    public void ExplicitOverridesAndIsolates()
    {
        // abc in a right-to-left override: c b a.
        string over = "\u202Eabc\u202C";
        using TextLine line = Format(over, Liberation, FlowDirection.LeftToRight);
        double[] x = Leading(line, over.Length);
        True(x[1] > x[2] && x[2] > x[3], $"overridden right to left: {x[1]:0.0} {x[2]:0.0} {x[3]:0.0}");

        // A Latin phrase isolated in Hebrew keeps its order and stays between the Hebrew words.
        string isolated = "\u05D0 \u2066ab cd\u2069 \u05D1";
        using TextLine mixed = Format(isolated, Liberation, FlowDirection.RightToLeft, width: 400);
        double[] u = Leading(mixed, isolated.Length);
        True(u[0] < u[3] && u[7] < u[10], "the isolate between the Hebrew words");
        True(u[3] > u[4] && u[6] > u[7], "ab and cd read left to right");
        True(u[6] < u[3], "cd right of ab (nearer the right edge)");
    }

    // 2. Arabic shaping.

    /// <summary>
    /// "salam" takes its joining forms from the font's GSUB (init, medi/fina, and the lam-alef rlig ligature): seen
    /// initial, lam-alef final as one glyph, meem isolated, in a right-to-left glyph run.
    /// </summary>
    [Test]
    public void Arabic_JoiningFormsAndLamAlef()
    {
        Typeface arabic = ArabicTypeface();
        Console.WriteLine($"  font: {arabic.FontFamily}");
        GlyphTypeface glyphs = GlyphsOf(arabic);
        using TextLine line = Format(Salam, arabic, FlowDirection.RightToLeft, width: 300);
        GlyphRun run = line.GetIndexedGlyphRuns().Single().GlyphRun;
        Console.WriteLine($"  glyphs {string.Join(' ', run.GlyphIndices)}; cluster map {string.Join(' ', run.ClusterMap ?? Array.Empty<ushort>())}");
        True(run.BidiLevel % 2 == 1, "right to left");
        Equal(3, run.GlyphIndices.Count);
        Equal(run.ClusterMap[1], run.ClusterMap[2]);
        IDictionary<int, ushort> cmap = glyphs.CharacterToGlyphMap;
        True(run.GlyphIndices[0] != cmap[0x0633], "seen is not the isolated form");
        if (cmap.TryGetValue(0xFEB3, out ushort seenInitial) && cmap.TryGetValue(0xFEFC, out ushort lamAlefFinal))
        {
            Equal(seenInitial, run.GlyphIndices[0]);
            Equal(lamAlefFinal, run.GlyphIndices[1]);
        }

        // Meem after lam-alef (which does not join to the left) takes its isolated form: the glyph the font shapes for
        // a lone meem (the base glyph, or the font's own 'isol' substitute, as in Geeza Pro).
        using (TextLine meem = Format("\u0645", arabic, FlowDirection.RightToLeft, width: 300))
        {
            Equal(meem.GetIndexedGlyphRuns().Single().GlyphRun.GlyphIndices[0], run.GlyphIndices[2]);
        }

        // The shaped word is narrower than its isolated letters.
        double isolated = 0;
        foreach (char c in Salam)
        {
            using TextLine letter = Format(c.ToString(), arabic, FlowDirection.RightToLeft, width: 300);
            isolated += letter.WidthIncludingTrailingWhitespace;
        }

        True(line.WidthIncludingTrailingWhitespace < isolated - 1, $"joined {line.WidthIncludingTrailingWhitespace:0.0} < isolated {isolated:0.0}");
    }

    /// <summary>
    /// Arabic in a font without Arabic (Liberation Sans) is drawn and shaped with a fallback font: the machine's (DejaVu
    /// Sans on Linux, Segoe UI on Windows, Geeza Pro on macOS), so only what every such font does is checked: the letters
    /// take their joining forms. Fonts differ in the lam-alef ligature (DejaVu Sans forms it, the Segoe UI of the
    /// Windows runner draws lam and alef as two joined glyphs), so the run has 3 or 4 glyphs.
    /// </summary>
    [Test]
    public void Arabic_FallbackFontIsShaped()
    {
        using TextLine line = Format(Salam, Liberation, FlowDirection.RightToLeft, width: 300);
        GlyphRun run = line.GetIndexedGlyphRuns().Single().GlyphRun;
        Console.WriteLine($"  fallback: {string.Join(", ", run.GlyphTypeface.FamilyNames.Values)}; glyphs {string.Join(' ', run.GlyphIndices)}");
        IDictionary<int, ushort> cmap = run.GlyphTypeface.CharacterToGlyphMap;
        True(cmap.ContainsKey(0x0633), "the fallback font has Arabic");
        True(run.GlyphIndices.Count is 3 or 4, $"3 or 4 glyphs ({run.GlyphIndices.Count})");
        True(run.GlyphIndices[0] != cmap[0x0633], "seen takes its initial form");
        True(run.GlyphIndices[1] != cmap[0x0644], "lam is joined (medial form or lam-alef)");
    }

    // 3. Controls.

    /// <summary>
    /// TextBlock runs in three colors (Latin red, Hebrew green, digits blue): left to right they appear red, blue, green
    /// (the number joins the Hebrew run); right to left blue, green, red. The Hebrew letters in three colors appear in
    /// reverse order.
    /// </summary>
    [Test]
    public void TextBlock_DrawsRunsInVisualOrder()
    {
        double[] Centers(FlowDirection direction, params (string Text, Color Color)[] runs)
        {
            var block = new TextBlock { FontFamily = TestFonts.LiberationSans, FontSize = 32, FlowDirection = direction, Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var (text, color) in runs)
            {
                block.Inlines.Add(new Run(text) { Foreground = new SolidColorBrush(color) });
            }

            HeadlessWindow window = Host(new Grid { Children = { block } }, 360, 60);
            double[] centers = runs.Select(r => string.IsNullOrWhiteSpace(r.Text) ? double.NaN : ColumnCenter(window, r.Color, 360, 50)).ToArray();
            CloseWindows();
            return centers;
        }

        (string, Color)[] words = [("abc", Colors.Red), (" ", Colors.Black), (Hebrew, Colors.Lime), (" ", Colors.Black), ("123", Colors.Blue)];
        double[] ltr = Centers(FlowDirection.LeftToRight, words);
        True(ltr[0] < ltr[4] && ltr[4] < ltr[2], $"left to right (the number joins the Hebrew run): {ltr[0]:0} {ltr[4]:0} {ltr[2]:0}");
        double[] rtl = Centers(FlowDirection.RightToLeft, words);
        True(rtl[4] < rtl[2] && rtl[2] < rtl[0], $"right to left: {rtl[0]:0} {rtl[2]:0} {rtl[4]:0}");
        True(rtl[0] > 250, "the Latin word starts the right-to-left line at the right");

        double[] letters = Centers(FlowDirection.LeftToRight, ("\u05D0", Colors.Red), ("\u05D1", Colors.Lime), ("\u05D2", Colors.Blue));
        True(letters[2] < letters[1] && letters[1] < letters[0], $"gimel bet alef from the left: {letters[2]:0} {letters[1]:0} {letters[0]:0}");
    }

    /// <summary>A TextBox with mixed text: the caret rectangles of the Hebrew characters go right to left.</summary>
    [Test]
    public void TextBox_CaretPositionsFollowTheVisualOrder()
    {
        var box = new TextBox { Text = "ab " + Hebrew + " cd", FontFamily = TestFonts.LiberationSans, FontSize = 20, Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Host(new Grid { Children = { box } }, 320, 60);
        double[] x = Enumerable.Range(0, box.Text.Length).Select(i => box.GetRectFromCharacterIndex(i).X).ToArray();
        True(x[0] < x[1] && x[1] < x[3], "ab, then the Hebrew word");
        True(x[3] > x[4] && x[4] > x[5], $"Hebrew right to left: {x[3]:0.0} {x[4]:0.0} {x[5]:0.0}");
        True(x[7] > x[3] && x[7] < x[8], "cd after the Hebrew word");

        // The trailing edge of alef (leading side of the visual run) is the right end of the Hebrew word.
        double alefTrailing = box.GetRectFromCharacterIndex(3, trailingEdge: true).X;
        True(alefTrailing < x[3], $"alef's trailing edge {alefTrailing:0.0} left of its leading edge {x[3]:0.0}");

        // Selecting the Hebrew word covers it.
        box.Focus();
        box.Select(3, 3);
        DoEvents();
        True(box.SelectedText == Hebrew, "selected the Hebrew word");
    }

    /// <summary>FormattedText (used by the modern controls) highlights the Hebrew characters right to left.</summary>
    [Test]
    public void FormattedText_HighlightsInVisualOrder()
    {
        string text = "ab " + Hebrew;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Liberation, 20, Brushes.Black, 1.0);
        double Left(int i) => ft.BuildHighlightGeometry(new Point(0, 0), i, 1).Bounds.Left;
        True(Left(0) < Left(1) && Left(1) < Left(5), "ab, then the Hebrew word");
        True(Left(3) > Left(4) && Left(4) > Left(5), $"Hebrew right to left: {Left(3):0.0} {Left(4):0.0} {Left(5):0.0}");

        var rtl = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.RightToLeft, Liberation, 20, Brushes.Black, 1.0) { MaxTextWidth = 300 };
        double RtlLeft(int i) => rtl.BuildHighlightGeometry(new Point(0, 0), i, 1).Bounds.Left;
        True(RtlLeft(0) > RtlLeft(3), $"right to left: a ({RtlLeft(0):0.0}) right of alef ({RtlLeft(3):0.0})");
        True(RtlLeft(3) > RtlLeft(4) && RtlLeft(4) > RtlLeft(5), "Hebrew right to left");
        True(RtlLeft(1) > 280, $"b at the right edge ({RtlLeft(1):0.0})");
    }

    /// <summary>
    /// Modern controls lay out each text in the direction of its first strong character and align it to the
    /// element's start: a Hebrew-first label "ABG abc" reads right to left (the Hebrew word at its right end), in a
    /// right-to-left meter at the right edge, in a left-to-right meter at the left edge.
    /// </summary>
    [Test]
    public void ModernControls_LayOutTextsInTheirOwnDirection()
    {
        const int Rows = 17;
        int[,] Ink(string label, FlowDirection direction)
        {
            var meter = new MeterBar { Label = label, ValueText = " ", Value = 42, Maximum = 120, Width = 300, FlowDirection = direction, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            HeadlessWindow window = Host(new Grid { Children = { meter } }, 300, 60);
            var ink = new int[Rows, 300];
            for (int y = 0; y < Rows; y++)
            {
                for (int x = 0; x < 300; x++)
                {
                    Color c = PixelAt(window, x, y);
                    ink[y, x] = 255 - ((c.R + c.G + c.B) / 3);
                }
            }

            CloseWindows();
            return ink;
        }

        static int Last(int[,] ink)
        {
            for (int x = ink.GetLength(1) - 1; x >= 0; x--)
            {
                for (int y = 0; y < Rows; y++)
                {
                    if (ink[y, x] > 60)
                    {
                        return x;
                    }
                }
            }

            return -1;
        }

        static int First(int[,] ink)
        {
            for (int x = 0; x < ink.GetLength(1); x++)
            {
                for (int y = 0; y < Rows; y++)
                {
                    if (ink[y, x] > 60)
                    {
                        return x;
                    }
                }
            }

            return -1;
        }

        static long Difference(int[,] a, int[,] b, int from, int to, out long total)
        {
            long difference = 0;
            total = 0;
            for (int y = 0; y < Rows; y++)
            {
                for (int x = from; x <= to; x++)
                {
                    difference += Math.Abs(a[y, x] - b[y, x]);
                    total += a[y, x];
                }
            }

            return difference;
        }

        // Right to left: the mixed label ends (at the right edge) with the Hebrew word, as the Hebrew word alone.
        string mixedLabel = Hebrew + " abc";
        int[,] hebrew = Ink(Hebrew, FlowDirection.RightToLeft), mixed = Ink(mixedLabel, FlowDirection.RightToLeft);
        int end = Last(hebrew);
        True(end > 290 && Last(mixed) == end, $"both end at the right edge: {end} and {Last(mixed)}");
        long difference = Difference(hebrew, mixed, end - 20, end, out long total);
        True(difference * 10 < total, $"the Hebrew word at the right edge (difference {difference} of {total})");

        // Left to right: the same label starts (at the left edge) with "abc", the end of its right-to-left line.
        int[,] abc = Ink("abc", FlowDirection.LeftToRight), ltr = Ink(mixedLabel, FlowDirection.LeftToRight);
        int start = First(abc);
        True(start < 4 && First(ltr) == start, $"both start at the left edge: {start} and {First(ltr)}");
        difference = Difference(abc, ltr, start, start + 20, out total);
        True(difference * 10 < total, $"abc at the left edge (difference {difference} of {total})");
    }

    /// <summary>
    /// A wrapped Arabic paragraph: every line is right to left (its first word at the right edge of a right-to-left
    /// TextBlock); a trimmed one ends with the ellipsis at its left end.
    /// </summary>
    [Test]
    public void WrappedAndTrimmedRightToLeftText()
    {
        // Twice the paragraph, so that it wraps into three lines or more whatever the fallback font's width.
        var wrapped = new TextBlock { Text = Paragraph + " " + Paragraph, TextWrapping = TextWrapping.Wrap, FontSize = 16, Width = 220, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var trimmed = new TextBlock { Text = Paragraph, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 16, Width = 220, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        HeadlessWindow window = Host(new StackPanel { Children = { wrapped, trimmed } }, 240, 200);
        double line = trimmed.ActualHeight;
        True(wrapped.ActualHeight > 2.5 * line, $"wrapped into lines: {wrapped.ActualHeight:0} / {line:0}");

        // Each wrapped line starts at the right edge (right-to-left lines aligned to their start).
        for (int y = 2; y + 4 < (int)wrapped.ActualHeight; y += (int)Math.Round(line))
        {
            int last = -1;
            for (int yy = y; yy < y + (int)line - 2; yy++)
            {
                for (int x = 0; x < 220; x++)
                {
                    Color c = PixelAt(window, x, yy);
                    if (c.R + c.G + c.B < 300)
                    {
                        last = Math.Max(last, x);
                    }
                }
            }

            True(last > 205, $"line at {y} ends at the right edge ({last})");
        }

        // The trimmed line is the start of the text (at the right) and an ellipsis (at the left).
        int top = (int)wrapped.ActualHeight;
        int first = -1;
        for (int x = 0; x < 220 && first < 0; x++)
        {
            for (int y = top + 2; y < top + (int)line - 2; y++)
            {
                Color c = PixelAt(window, x, y);
                if (c.R + c.G + c.B < 300)
                {
                    first = x;
                    break;
                }
            }
        }

        True(first >= 0 && first < 40, $"the trimmed line fills the width ({first})");
    }

    /// <summary>Light and dark snapshots of mixed-direction text in TextBlocks of both flow directions.</summary>
    [Test]
    public void Sampler_Snapshots()
    {
        string[] samples =
        [
            "abc " + Hebrew + " 123",
            "\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD (Hello, world)",
            "\u0645\u0631\u062D\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645",
            Salam + " \u2014 Peace",
            "\u0627\u0644\u0637\u0644\u0628 \u0631\u0642\u0645 1024 [\u062C\u062F\u064A\u062F]",
            "Order #11077 (\u05D7\u05D3\u05E9)!",
        ];

        FrameworkElement Create()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (FlowDirection direction in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
            {
                var panel = new StackPanel { FlowDirection = direction, Margin = new Thickness(8, 0, 8, 0) };
                panel.Children.Add(new TextBlock { Text = direction.ToString(), FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 0, 0, 6), Foreground = Brushes.Gray });
                foreach (string sample in samples)
                {
                    panel.Children.Add(new TextBlock { Text = sample, FontSize = 18, Margin = new Thickness(0, 3, 0, 3) });
                }

                panel.Children.Add(new TextBox { Text = "abc " + Hebrew + " " + Salam, FontSize = 16, Margin = new Thickness(0, 6, 0, 0) });
                panel.Children.Add(new MeterBar { Label = "\u0627\u0644\u062A\u062E\u0632\u064A\u0646 (Storage)", Value = 42, Maximum = 120, Margin = new Thickness(0, 10, 0, 0) });
                panel.Children.Add(new ChipLabel { Text = "\u05D7\u05D3\u05E9 \u00B7 New", Tone = ChipTone.Success, ShowDot = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) });
                panel.Children.Add(new TextBlock { Text = Paragraph, TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0, 10, 0, 0) });
                panel.Children.Add(new TextBlock { Text = Paragraph, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 15, Margin = new Thickness(0, 6, 0, 0) });
                Grid.SetColumn(panel, direction == FlowDirection.LeftToRight ? 0 : 1);
                grid.Children.Add(panel);
            }

            return grid;
        }

        SnapshotThemes("Text", "bidi-sampler", 760, 440, Create);
    }

    // Helpers.

    private static GlyphTypeface GlyphsOf(Typeface typeface)
    {
        True(typeface.TryGetGlyphTypeface(out GlyphTypeface glyphs), $"{typeface.FontFamily} installed");
        return glyphs;
    }

    private static double[] Leading(TextLine line, int length) =>
        Enumerable.Range(0, length).Select(i => line.GetDistanceFromCharacterHit(new CharacterHit(i, 0))).ToArray();

    /// <summary>The glyph drawn for the character at <paramref name="index"/>.</summary>
    private static ushort GlyphOf(TextLine line, int index)
    {
        foreach (IndexedGlyphRun run in line.GetIndexedGlyphRuns())
        {
            int offset = index - run.TextSourceCharacterIndex;
            if (offset >= 0 && offset < run.TextSourceLength)
            {
                int glyph = run.GlyphRun.ClusterMap is { } map ? map[offset] : offset;
                return run.GlyphRun.GlyphIndices[glyph];
            }
        }

        throw new Exception($"no glyph for character {index}");
    }

    /// <summary>The mean x of the pixels close to <paramref name="color"/>.</summary>
    private static double ColumnCenter(HeadlessWindow window, Color color, int width, int height)
    {
        double sum = 0;
        int count = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color c = PixelAt(window, x, y);
                if (Math.Abs(c.R - color.R) + Math.Abs(c.G - color.G) + Math.Abs(c.B - color.B) < 120 && c.R + c.G + c.B < 600)
                {
                    sum += x;
                    count++;
                }
            }
        }

        True(count > 10, $"pixels of {color}");
        return sum / count;
    }

    private static TextLine Format(string text, Typeface typeface, FlowDirection direction, double width = 0)
    {
        var source = new Source(text, new RunProperties(typeface, 20));
        return TextFormatter.Create().FormatLine(source, 0, width, new ParagraphProperties(direction, source.Properties), null);
    }

    private sealed class Source(string text, TextRunProperties properties) : TextSource
    {
        public TextRunProperties Properties => properties;

        public override TextRun GetTextRun(int textSourceCharacterIndex) =>
            textSourceCharacterIndex < text.Length
                ? new TextCharacters(text, textSourceCharacterIndex, text.Length - textSourceCharacterIndex, properties)
                : new TextEndOfParagraph(1);

        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
            new(0, new CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, CharacterBufferRange.Empty));

        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
    }

    private sealed class RunProperties(Typeface typeface, double size) : TextRunProperties
    {
        public override Typeface Typeface => typeface;

        public override double FontRenderingEmSize => size;

        public override double FontHintingEmSize => size;

        public override TextDecorationCollection TextDecorations => null;

        public override Brush ForegroundBrush => Brushes.Black;

        public override Brush BackgroundBrush => null;

        public override CultureInfo CultureInfo => CultureInfo.InvariantCulture;

        public override TextEffectCollection TextEffects => null;
    }

    private sealed class ParagraphProperties(FlowDirection direction, TextRunProperties properties) : TextParagraphProperties
    {
        public override FlowDirection FlowDirection => direction;

        public override TextAlignment TextAlignment => TextAlignment.Left;

        public override double LineHeight => 0;

        public override bool FirstLineInParagraph => true;

        public override TextRunProperties DefaultTextRunProperties => properties;

        public override TextWrapping TextWrapping => TextWrapping.NoWrap;

        public override TextMarkerProperties TextMarkerProperties => null;

        public override double Indent => 0;
    }
}
