// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="TabPanel"/> arranged with other headers than it measured.</summary>
public sealed class TabPanelTests : ModernTest
{
    /// <summary>A panel whose arrange pass can be run on its own.</summary>
    private sealed class Panel : TabPanel
    {
        public Size Arrange2(Size size) => ArrangeOverride(size);
    }

    private static Border Header(double width) => new() { Width = width, Height = 20 };

    private static Panel Measured(double width, params double[] headers)
    {
        var panel = new Panel();
        foreach (double header in headers)
        {
            panel.Children.Add(Header(header));
        }

        panel.Measure(new Size(width, 200));
        return panel;
    }

    private static void ArrangeAfterChange(Panel panel, double width)
    {
        foreach (UIElement child in panel.Children)
        {
            child.Measure(new Size(width, 200));
        }

        panel.Arrange2(new Size(width, 60));
    }

    [Test]
    public void HeadersAddedAfterTheMeasure_AreArranged()
    {
        // One row measured, then two.
        foreach (double[] headers in new[] { new double[] { 40, 40 }, new double[] { 40, 40, 40, 40 } })
        {
            Panel panel = Measured(100, headers);
            for (int i = 0; i < 8; i++)
            {
                panel.Children.Add(Header(10 + (i * 10)));
            }

            ArrangeAfterChange(panel, 100);
            panel.InvalidateMeasure();
            panel.Measure(new Size(100, 1000));
            panel.Arrange(new Rect(0, 0, 100, panel.DesiredSize.Height));
            Equal(20.0, panel.Children[^1].RenderSize.Height);
        }
    }

    [Test]
    public void WiderHeadersAndHeadersRemovedAfterTheMeasure_AreArranged()
    {
        Panel panel = Measured(100, 40, 40, 40, 40, 40, 40);
        foreach (Border header in panel.Children)
        {
            header.Width = 90;
        }

        ArrangeAfterChange(panel, 100);

        panel = Measured(100, 40, 40, 40, 40, 40, 40);
        panel.Children.RemoveRange(1, 5);
        ArrangeAfterChange(panel, 100);
        panel.Children.Clear();
        ArrangeAfterChange(panel, 100);
    }

    [Test]
    public void RowsOfHeaders_StillFillTheWidth()
    {
        Panel panel = Measured(100, 40, 40, 40, 40);
        Equal(40.0, panel.DesiredSize.Height);
        panel.Arrange(new Rect(0, 0, 100, 40));
        Equal(new Size(50, 20), new Size(LayoutInformation.GetLayoutSlot((Border)panel.Children[0]).Width, 20));
        Equal(new Rect(50, 0, 50, 20).Size, LayoutInformation.GetLayoutSlot((Border)panel.Children[3]).Size);
    }
}
