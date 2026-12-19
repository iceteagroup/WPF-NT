// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfNt.Platform.Mobile;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The mobile scroll bars (<see cref="MobileScrollBars"/>, which the browser backend turns on for touch-first devices):
/// with the desktop theme, a scroll viewer's content goes under its bars, the bars are hidden at rest, shown while the
/// content scrolls and faded out after it stops; turned off, the theme's bars come back.
/// </summary>
public sealed class MobileScrollBarsTests : ModernTest
{
    [Test]
    public void ScrollBars_OverTheContent_HiddenAtRest_ShownWhileScrolling_RestoredWhenOff()
    {
        // As the browser backend: watching from the start (the viewers that load), turned on and off later.
        MobileScrollBars.Register();
        var rows = new StackPanel();
        for (int i = 0; i < 40; i++)
        {
            rows.Children.Add(new TextBlock { Text = $"Row {i}", Height = 24 });
        }

        var viewer = new ScrollViewer { Width = 200, Height = 120, Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var list = new ListBox { Width = 200, Height = 120 };
        for (int i = 0; i < 40; i++)
        {
            list.Items.Add($"Item {i}");
        }

        Host(new StackPanel { Children = { viewer, list } }, 300, 300);
        var bar = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
        var presenter = (FrameworkElement)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);
        double themeWidth = bar.ActualWidth;
        double contentWidth = presenter.ActualWidth;
        True(themeWidth > 0 && contentWidth < viewer.ActualWidth, "the theme's bar takes its column");

        try
        {
            MobileScrollBars.IsEnabled = true;
            DoEvents();
            Near(viewer.ActualWidth, presenter.ActualWidth, 0.5);
            Near(MobileScrollBars.Thickness, bar.ActualWidth, 0.5);
            True(!MobileScrollBars.IsShown(bar) && !bar.IsHitTestVisible, "hidden at rest, and a finger goes through it");

            viewer.ScrollToVerticalOffset(100);
            DoEvents();
            True(MobileScrollBars.IsShown(bar), "shown while the content scrolls");
            Wait(MobileScrollBars.HoldMs + 700);
            True(!MobileScrollBars.IsShown(bar) && bar.Opacity < 0.01, $"faded out after it stopped (opacity {bar.Opacity})");

            // A list box's scroll viewer (in its template) too.
            ScrollViewer inner = FindViewer(list);
            var innerBar = (ScrollBar)inner.Template.FindName("PART_VerticalScrollBar", inner);
            True(!MobileScrollBars.IsShown(innerBar), "a list box's bar is hidden at rest");
            inner.ScrollToVerticalOffset(5);
            DoEvents();
            True(MobileScrollBars.IsShown(innerBar), "a list box's bar shows while it scrolls");
        }
        finally
        {
            MobileScrollBars.IsEnabled = false;
        }

        DoEvents();
        Near(themeWidth, bar.ActualWidth, 0.5);
        Near(contentWidth, presenter.ActualWidth, 0.5);
        True(bar.Opacity == 1 && bar.IsHitTestVisible, "the theme's bar is back");
    }

    private static ScrollViewer FindViewer(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer viewer || (viewer = FindViewer(child)) is not null)
            {
                return viewer;
            }
        }

        return null;
    }
}
