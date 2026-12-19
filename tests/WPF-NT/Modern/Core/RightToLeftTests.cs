// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Right-to-left: representative modern controls under <see cref="FlowDirection.RightToLeft"/>. WPF mirrors the
/// layout and drawing of an RTL element; the controls draw their texts in the element's flow direction (readable,
/// right-aligned), keep icons, values and charts unmirrored where mirroring would change their meaning, and mirror
/// directional art (arrows, progress) with the layout.
/// </summary>
public sealed class RightToLeftTests : ModernTest
{
    private static FrameworkElement Gallery()
    {
        var segments = new SegmentedButton { HorizontalAlignment = HorizontalAlignment.Left };
        foreach (string text in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = text });
        }

        segments.SelectedIndex = 0;
        var chips = new WrapPanel
        {
            Children =
            {
                new ChipLabel { Text = "Active", Tone = ChipTone.Success, ShowDot = true, Margin = new Thickness(0, 0, 8, 0) },
                new ChipLabel { Text = "Closable", Closable = true, Margin = new Thickness(0, 0, 8, 0) },
                new Avatar { Text = "Maya Chen", Label = "Maya Chen", SubLabel = "Account lead", Presence = AvatarPresence.Online },
            },
        };
        var meter = new MeterBar { Label = "Storage", Value = 42, Maximum = 120, Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var kpi = new KpiPanel { Title = "REVENUE", Value = "$1.2M", Caption = "vs. last quarter", Trend = 12.5m, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        Stepper stepper = StepperTests.Create();
        ActionCard card = ActionCardTests.Create("Approve roadmap", ActionCardTone.Primary, "New", ActionCardTone.Success, primary: true);
        card.Width = 420;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        return new StackPanel
        {
            Children =
            {
                Spaced(segments),
                Spaced(chips),
                Spaced(meter),
                Spaced(kpi),
                Spaced(stepper),
                Spaced(card),
            },
        };
    }

    private static FrameworkElement Spaced(FrameworkElement element)
    {
        element.Margin = new Thickness(element.Margin.Left, element.Margin.Top, element.Margin.Right, 14);
        return element;
    }

    /// <summary>
    /// The label of a right-to-left meter is at the right and reads left to right: its pixels match the left-to-right
    /// label's as they are, not mirrored.
    /// </summary>
    [Test]
    public void TextIsNotMirrored()
    {
        const int Rows = 17; // the label line, above the bar
        int[,] Ink(FlowDirection direction)
        {
            var meter = new MeterBar { Label = "Fly", ValueText = " ", Value = 42, Maximum = 120, Width = 300, FlowDirection = direction, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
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

        static (int First, int Last) Columns(int[,] ink)
        {
            int first = -1, last = -1;
            for (int x = 0; x < ink.GetLength(1); x++)
            {
                int sum = 0;
                for (int y = 0; y < Rows; y++)
                {
                    sum += ink[y, x];
                }

                if (sum > 60)
                {
                    first = first < 0 ? x : first;
                    last = x;
                }
            }

            return (first, last);
        }

        int[,] ltr = Ink(FlowDirection.LeftToRight), rtl = Ink(FlowDirection.RightToLeft);
        (int l0, int l1) = Columns(ltr);
        (int r0, int r1) = Columns(rtl);
        True(l0 < 4 && r1 > 295, $"label at the start: {l0}..{l1} and {r0}..{r1}");
        True(Math.Abs((l1 - l0) - (r1 - r0)) <= 1, $"label widths {l1 - l0} and {r1 - r0}");

        // The best match within a pixel of shift (the labels sit at different subpixel positions).
        long Difference(bool mirrored) => Enumerable.Range(-1, 3).Min(shift =>
        {
            long sum = 0;
            for (int y = 0; y < Rows; y++)
            {
                for (int i = 0; i <= l1 - l0; i++)
                {
                    int x = (mirrored ? r1 - i : r0 + i) + shift;
                    sum += Math.Abs(ltr[y, l0 + i] - (x >= 0 && x < 300 ? rtl[y, x] : 0));
                }
            }

            return sum;
        });

        long same = Difference(mirrored: false), flipped = Difference(mirrored: true);
        True(same * 2 < flipped, $"reads left to right (difference {same}, mirrored {flipped})");
    }

    /// <summary>
    /// WPF NT core: a right-to-left TextBlock (laid out by the simple text line while LineServices is not available)
    /// starts at its right edge; right alignment puts it at the left edge.
    /// </summary>
    [Test]
    public void TextBlockStartsAtTheRightEdge()
    {
        (int First, int Last) InkColumns(TextAlignment alignment)
        {
            var text = new TextBlock { Text = "Northwind", FontSize = 16, Width = 300, TextAlignment = alignment, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            HeadlessWindow window = Host(new Grid { Children = { text } }, 300, 40);
            int first = -1, last = -1;
            for (int x = 0; x < 300; x++)
            {
                for (int y = 0; y < 24; y++)
                {
                    if (PixelAt(window, x, y).R < 128)
                    {
                        first = first < 0 ? x : first;
                        last = x;
                        break;
                    }
                }
            }

            CloseWindows();
            return (first, last);
        }

        (int first, int last) = InkColumns(TextAlignment.Left);
        True(last > 294 && first > 200, $"start-aligned at the right: {first}..{last}");
        (first, last) = InkColumns(TextAlignment.Right);
        True(first < 6 && last < 100, $"end-aligned at the left: {first}..{last}");
    }

    [Test]
    public void Snapshot()
    {
        foreach (FlowDirection direction in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
        {
            foreach (bool dark in new[] { false, true })
            {
                FrameworkElement content = Gallery();
                content.FlowDirection = direction;
                HeadlessWindow window = Host(content, 760, 640, dark, new Thickness(16));
                Snapshot(window, "RightToLeft", $"Controls.{(direction == FlowDirection.RightToLeft ? "rtl" : "ltr")}.{(dark ? "dark" : "light")}");
                CloseWindows();
            }
        }
    }
}
