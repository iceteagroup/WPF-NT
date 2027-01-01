// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Modern.Tests;

/// <summary>
/// A TextBlock draws the lines it formatted to measure itself (TextBlockCache): the same pixels as lines formatted to
/// draw them, and only while nothing changed in between.
/// </summary>
public sealed class MeasuredLinesTests : ModernTest
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    // The lines kept since the measure pass.
    private static int KeptLines(TextBlock text)
    {
        object? cache = typeof(TextBlock).GetField("_textBlockCache", Any)!.GetValue(text);
        return cache?.GetType().GetField("_lines", Any)!.GetValue(cache) is System.Collections.ICollection lines ? lines.Count : 0;
    }

    private static byte[] Draw(TextBlock text)
    {
        var bitmap = new RenderTargetBitmap(340, 260, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(text);
        var pixels = new byte[340 * 260 * 4];
        bitmap.CopyPixels(pixels, 340 * 4, 0);
        return pixels;
    }

    private static void Arrange(TextBlock text, Size size) => text.Arrange(new Rect(size));

    // Drawn again without measuring: every line is formatted to draw it.
    private static byte[] DrawFormattedAgain(TextBlock text)
    {
        Size size = text.DesiredSize;
        text.InvalidateVisual();
        text.UpdateLayout();
        Arrange(text, size);
        Equal(0, KeptLines(text));
        return Draw(text);
    }

    private static TextBlock Text(string content) => new()
    {
        Text = content, FontFamily = TestFonts.DejaVuSans, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };

    /// <summary>Many texts, widths, alignments, wrappings, trimmings and directions draw as if formatted to draw them.</summary>
    [Test]
    public void DrawnLinesEqualFormattedLines()
    {
        string[] contents =
        [
            "12.5", "", "   ", "ABCDE IAATA Corp. AVATAR To We Ta", "one\ntwo  \n\nfour words here   ", "office difficult fjord e\u0301 x\u0308 end",
            "latin \u05E9\u05DC\u05D5\u05DD (abc) \u0645\u0631\u062D\u0628\u0627 12 end", "averyveryverylongwordwithoutanybreakopportunityinit and more", "a\tb\tc tabs and\u00A0no break",
        ];
        int kept = 0, notKept = 0;
        foreach (string content in contents)
        {
            foreach (double width in new[] { 20.0, 83.0, 160.5, 320.0, double.PositiveInfinity })
            {
                for (int variant = 0; variant < 12; variant++)
                {
                    TextBlock text = Text(content);
                    switch (variant)
                    {
                        case 1: text.TextWrapping = TextWrapping.NoWrap; break;
                        case 2: text.TextWrapping = TextWrapping.WrapWithOverflow; break;
                        case 3: text.TextAlignment = TextAlignment.Right; break;
                        case 4: text.TextAlignment = TextAlignment.Center; break;
                        case 5: text.TextAlignment = TextAlignment.Justify; break;
                        case 6: text.TextTrimming = TextTrimming.CharacterEllipsis; break;
                        case 7: text.FlowDirection = FlowDirection.RightToLeft; break;
                        case 8: text.Padding = new Thickness(3.3, 2, 5.7, 1); text.LineHeight = 21; break;
                        case 9: text.TextDecorations = TextDecorations.Underline; text.FontWeight = FontWeights.Bold; break;
                        case 10: TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display); break;
                        case 11: text.HorizontalAlignment = HorizontalAlignment.Stretch; break;
                    }

                    text.Measure(new Size(width, 250));
                    bool keeps = KeptLines(text) > 0;
                    True(keeps == variant is not (3 or 4 or 5 or 6 or 7), $"variant {variant} keeps lines: {keeps}");
                    _ = keeps ? kept++ : notKept++;
                    Arrange(text, text.DesiredSize);
                    Equal(0, KeptLines(text));
                    byte[] drawn = Draw(text);
                    True(drawn.AsSpan().SequenceEqual(DrawFormattedAgain(text)), $"\"{content}\" width {width} variant {variant}");
                }
            }
        }

        True(kept > 200 && notKept > 200, $"{kept} kept, {notKept} not");
    }

    /// <summary>What changes between measuring and drawing is drawn, not the lines measured before.</summary>
    [Test]
    public void ChangesAfterMeasuringAreDrawn()
    {
        (string Name, Action<TextBlock> Change)[] changes =
        [
            ("foreground", t => t.Foreground = Brushes.Red),
            ("text", t => t.Text = "other words"),
            ("size", t => t.FontSize = 19),
            ("decoration", t => t.TextDecorations = TextDecorations.Strikethrough),
            ("alignment", t => t.TextAlignment = TextAlignment.Right),
            ("trimming", t => t.TextTrimming = TextTrimming.WordEllipsis),
            ("inlines", t => t.Inlines.Add(new Bold(new Run("more")))),
            ("inherited", t => TextElement.SetForeground(t, Brushes.Blue)),
        ];
        foreach ((string name, Action<TextBlock> change) in changes)
        {
            var size = new Size(120, 200);
            TextBlock text = Text("some words to wrap here"), expected = Text("some words to wrap here");
            text.Measure(size);
            True(KeptLines(text) > 1, "lines are kept");
            change(text);
            change(expected);
            foreach (TextBlock t in new[] { text, expected })
            {
                t.Measure(size);
                Arrange(t, t.DesiredSize);
            }

            byte[] drawn = Draw(text);
            True(drawn.AsSpan().SequenceEqual(Draw(expected)), name);
            True(drawn.AsSpan().SequenceEqual(DrawFormattedAgain(text)), name + ", formatted again");
        }
    }

    /// <summary>Measured at several sizes, the last one counts; a long text keeps only its first lines and draws all.</summary>
    [Test]
    public void MeasuredAgainAndLongTexts()
    {
        TextBlock text = Text("some words to wrap here and there");
        foreach (double width in new[] { double.PositiveInfinity, 60, 140 })
        {
            text.Measure(new Size(width, 1000));
        }

        Arrange(text, text.DesiredSize);
        byte[] drawn = Draw(text);
        True(drawn.AsSpan().SequenceEqual(DrawFormattedAgain(text)), "measured three times");

        TextBlock lines = Text(string.Join("\n", Enumerable.Range(0, 200)));
        lines.FontSize = 1.2;
        lines.Measure(new Size(300, 1000));
        Equal(64, KeptLines(lines));
        Arrange(lines, lines.DesiredSize);
        drawn = Draw(lines);
        True(drawn.AsSpan().SequenceEqual(DrawFormattedAgain(lines)), "200 lines");
    }
}
