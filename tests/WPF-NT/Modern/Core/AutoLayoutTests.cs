// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <see cref="AutoLayout"/>: stacking with spacing and padding, stretching children, distribution, alignments on both
/// axes, fixed lengths, independent children, collapsed children, the drawn background and border, the corner clip
/// (artifacts/snapshots/modern/Layout/AutoLayout.{light,dark}.png).
/// </summary>
public sealed class AutoLayoutTests : ModernTest
{
    private sealed class Box : FrameworkElement
    {
        private readonly Size _size;

        public Box(double w, double h) => _size = new Size(w, h);

        protected override Size MeasureOverride(Size availableSize) =>
            new Size(Math.Min(_size.Width, availableSize.Width), Math.Min(_size.Height, availableSize.Height));
    }

    private static void DoLayout(FrameworkElement root, double width = double.PositiveInfinity, double height = double.PositiveInfinity)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(new Size(double.IsInfinity(width) ? root.DesiredSize.Width : width, double.IsInfinity(height) ? root.DesiredSize.Height : height)));
    }

    private static Rect Slot(FrameworkElement child, Visual root) => new Rect(child.TransformToAncestor(root).Transform(default), child.RenderSize);

    [Test]
    public void Stacks_WithSpacingPaddingAndBorder_SkippingCollapsed()
    {
        var a = new Box(30, 20);
        var hidden = new Box(30, 20) { Visibility = Visibility.Collapsed };
        var b = new Box(40, 10);
        var panel = new AutoLayout { Spacing = 8, Padding = new Thickness(6), BorderThickness = new Thickness(2), Children = { a, hidden, b } };
        DoLayout(panel);
        Equal(new Size(56, 54), panel.DesiredSize); // 40 + 16; 20 + 8 + 10 + 16
        Equal(new Rect(8, 8, 40, 20), Slot(a, panel)); // counter axis: stretch by default
        Equal(new Rect(8, 36, 40, 10), Slot(b, panel));
    }

    [Test]
    public void StretchingChildren_ShareTheRest()
    {
        var fixedOne = new Box(50, 10);
        var s1 = new Box(1, 10);
        var s2 = new Box(1, 10);
        AutoLayout.SetPrimaryAlignment(s1, AutoLayoutSizing.Stretch);
        AutoLayout.SetPrimaryAlignment(s2, AutoLayoutSizing.Stretch);
        var panel = new AutoLayout { Orientation = Orientation.Horizontal, Spacing = 10, Children = { fixedOne, s1, s2 } };
        DoLayout(panel, 250, 30);
        Equal(new Rect(0, 0, 50, 30), Slot(fixedOne, panel));
        Equal(new Rect(60, 0, 90, 30), Slot(s1, panel)); // (250 - 50 - 20) / 2
        Equal(new Rect(160, 0, 90, 30), Slot(s2, panel));
    }

    [Test]
    public void SpaceBetween_AndPrimaryAxisAlignments()
    {
        var a = new Box(20, 10);
        var b = new Box(20, 10);
        var c = new Box(20, 10);
        var panel = new AutoLayout { Orientation = Orientation.Horizontal, Spacing = 5, Justify = AutoLayoutJustify.SpaceBetween, Children = { a, b, c } };
        DoLayout(panel, 200, 10);
        Equal(0.0, Slot(a, panel).X);
        Equal(90.0, Slot(b, panel).X);
        Equal(180.0, Slot(c, panel).X);

        panel.Justify = AutoLayoutJustify.Stack;
        panel.PrimaryAxisAlignment = AutoLayoutAlignment.Center;
        DoLayout(panel, 200, 10);
        Equal(65.0, Slot(a, panel).X); // (200 - 70) / 2
        panel.PrimaryAxisAlignment = AutoLayoutAlignment.End;
        DoLayout(panel, 200, 10);
        Equal(130.0, Slot(a, panel).X);
        panel.PrimaryAxisAlignment = AutoLayoutAlignment.Stretch;
        DoLayout(panel, 200, 10);
        Near(20 + (130.0 / 3), Slot(a, panel).Width, 0.5); // each child gets an equal share of the extra space (layout rounding)
    }

    [Test]
    public void CounterAlignment_FixedLengths_AndIndependentChildren()
    {
        var start = new Box(10, 10);
        var center = new Box(10, 10);
        var end = new Box(10, 10);
        var sized = new Box(10, 10);
        var overlay = new Box(16, 16) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        AutoLayout.SetCounterAlignment(start, AutoLayoutAlignment.Start);
        AutoLayout.SetCounterAlignment(center, AutoLayoutAlignment.Center);
        AutoLayout.SetCounterAlignment(end, AutoLayoutAlignment.End);
        AutoLayout.SetPrimaryLength(sized, 30);
        AutoLayout.SetCounterLength(sized, 12);
        AutoLayout.SetIsIndependentLayout(overlay, true);
        var panel = new AutoLayout { Orientation = Orientation.Horizontal, Padding = new Thickness(4), Children = { start, center, end, sized, overlay } };
        DoLayout(panel, 100, 48);
        Equal(new Rect(4, 4, 10, 10), Slot(start, panel));
        Equal(new Rect(14, 19, 10, 10), Slot(center, panel)); // inner height 40
        Equal(new Rect(24, 34, 10, 10), Slot(end, panel));
        Equal(new Rect(34, 4, 30, 12), Slot(sized, panel));
        Equal(new Rect(80, 4, 16, 16), Slot(overlay, panel)); // over the content box, top right
    }

    [Test]
    public void BackgroundBorder_AndCornerClip_AreDrawn()
    {
        var panel = new AutoLayout
        {
            Width = 120, Height = 80, Background = Brushes.White, BorderBrush = Brushes.Blue, BorderThickness = new Thickness(4),
            CornerRadius = new CornerRadius(16), Children = { new Border { Background = Brushes.Red } },
        };
        AutoLayout.SetPrimaryAlignment(panel.Children[0], AutoLayoutSizing.Stretch);
        WpfNt.Windows.Controls.Layout.SetClipToCornerRadius(panel, true);
        var root = new Grid { Background = Brushes.Black, Children = { panel } };
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        panel.VerticalAlignment = VerticalAlignment.Top;
        panel.Margin = new Thickness(10);
        var window = new Window { Width = 200, Height = 120, WindowStyle = WindowStyle.None, Content = root };
        window.Show();
        var headless = Windowing.Windows.Last(w => w.Kind == WpfNt.Platform.Windowing.PlatformWindowKind.TopLevel);
        DoEvents();
        try
        {
            Equal(Colors.Black, PixelAt(headless, 11, 11)); // outside the rounded corner: clipped
            Equal(Colors.Blue, PixelAt(headless, 70, 11)); // the border along the top
            Equal(Colors.Red, PixelAt(headless, 70, 50)); // the stretching child inside the border
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Layout", "AutoLayout", 360, 200, () =>
        {
            Brush card = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xFB));
            Brush accent = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            FrameworkElement Chip(string text, Brush back) => new Border
            {
                Background = back, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6),
                Child = new TextBlock { Text = text, Foreground = Brushes.White },
            };
            var stretch = new Border { Background = card, CornerRadius = new CornerRadius(6), Height = 28 };
            AutoLayout.SetPrimaryAlignment(stretch, AutoLayoutSizing.Stretch);
            var row = new AutoLayout { Orientation = Orientation.Horizontal, Spacing = 8, CounterAxisAlignment = AutoLayoutAlignment.Center, Children = { Chip("One", accent), stretch, Chip("Two", accent) } };
            var between = new AutoLayout { Orientation = Orientation.Horizontal, Justify = AutoLayoutJustify.SpaceBetween, Children = { Chip("Start", accent), Chip("Middle", accent), Chip("End", accent) } };
            var panel = new AutoLayout
            {
                Spacing = 12, Padding = new Thickness(16), Background = Brushes.White, BorderBrush = accent, BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(14), Children = { row, between },
            };
            WpfNt.Windows.Controls.Layout.SetClipToCornerRadius(panel, true);
            return panel;
        });
    }
}
