// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>The highlight of a selection without the focus (<see cref="System.Windows.Controls.Primitives.TextBoxBase.IsInactiveSelectionHighlightEnabled"/>).</summary>
public sealed class InactiveSelectionScrollTests : ModernTest
{
    [Test]
    public void Highlight_FollowsTheTextWhenItScrolls()
    {
        foreach (Control other in new Control[] { new Button { Content = "button" }, new TextBox() })
        {
            string text = string.Concat(Enumerable.Repeat("some text here ", 400));
            var box = new RichTextBox(new FlowDocument(new Paragraph(new Run(text)))) { IsInactiveSelectionHighlightEnabled = true, SelectionBrush = Brushes.Yellow, SelectionOpacity = 0.5, VerticalScrollBarVisibility = ScrollBarVisibility.Visible };
            var panel = new DockPanel();
            DockPanel.SetDock(other, Dock.Bottom);
            panel.Children.Add(other);
            panel.Children.Add(box);
            HeadlessWindow window = Host(panel, 300, 200);
            box.Focus();
            box.SelectAll();
            DoEvents();
            other.Focus();
            DoEvents();
            for (int i = 0; i < 9; i++)
            {
                box.ScrollToVerticalOffset(i * 7.3);
                DoEvents();
            }

            // The selection covers the text in every row of pixels.
            System.Windows.Point start = PointIn(box, new System.Windows.Point(200, 5));
            System.Windows.Point end = PointIn(box, new System.Windows.Point(200, box.ActualHeight - 3));
            for (int y = (int)start.Y; y < (int)end.Y; y++)
            {
                Color color = PixelAt(window, (int)start.X, y);
                True(color.B < color.R, $"no highlight at {y}: {color}, focus on: {other}");
            }

            CloseWindows();
        }
    }
}
