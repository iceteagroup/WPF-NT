// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>Scrolling a <see cref="StackPanel"/> child by child when some children are collapsed.</summary>
public sealed class StackPanelCollapsedScrollTests : ModernTest
{
    [Test]
    public void EachLine_MovesOneVisibleChild()
    {
        var panel = new StackPanel();
        for (int i = 0; i < 40; i++)
        {
            panel.Children.Add(new Border { Height = 20, Visibility = i < 9 || i == 12 || i == 13 ? Visibility.Collapsed : Visibility.Visible });
        }

        var viewer = new ScrollViewer { CanContentScroll = true, Content = panel, Width = 200, Height = 100 };
        Host(viewer, 300, 200);
        double Top(int child) => panel.Children[child].TranslatePoint(default, viewer).Y;
        double start = Top(20);
        for (int line = 1; line <= 6; line++)
        {
            viewer.LineDown();
            DoEvents();
            Near(start - line * 20, Top(20), 0.01);
        }

        for (int line = 5; line >= 0; line--)
        {
            viewer.LineUp();
            DoEvents();
            Near(start - line * 20, Top(20), 0.01);
        }

        ((System.Windows.Controls.Primitives.IScrollInfo)panel).MouseWheelDown();
        DoEvents();
        Near(start - SystemParameters.WheelScrollLines * 20, Top(20), 0.01);

        // Without collapsed children a line is one index, as before.
        foreach (UIElement child in panel.Children)
        {
            child.Visibility = Visibility.Visible;
        }

        viewer.ScrollToTop();
        DoEvents();
        viewer.LineDown();
        DoEvents();
        Equal(1.0, viewer.VerticalOffset);
        viewer.ScrollToBottom();
        viewer.LineDown();
        DoEvents();
        Equal(35.0, viewer.VerticalOffset);
    }
}
