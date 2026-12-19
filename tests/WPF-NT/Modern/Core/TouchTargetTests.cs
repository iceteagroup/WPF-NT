// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Mobile;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The element under a finger for the mobile backends' touch decisions (<see cref="TouchHitTest"/>, compiled into the
/// Android and iOS backends): a long press on a text box opens its context menu, a drag on a scroll viewer pans it,
/// also after an overlay over them was shown and collapsed again. A collapsed element keeps its visuals and its last
/// drawings (WPF only makes it transparent), so a plain visual hit test still found the overlay there: on iOS, after
/// the input page's full-page pinch area had been open once (run 44669617684), a long press on a text box opened no
/// context menu, and the clipboard and hardware keyboard scenarios that follow it failed.
/// </summary>
public sealed class TouchTargetTests : ModernTest
{
    [Test]
    public void CollapsedOrHiddenOverlay_DoesNotHideTheTextBoxOrTheScrollViewer()
    {
        var text = new TextBox { Width = 200, Height = 30, Text = "alpha beta" };
        var rows = new StackPanel();
        for (int i = 0; i < 30; i++)
        {
            rows.Children.Add(new TextBlock { Text = $"Row {i}", Height = 24 });
        }

        var list = new ScrollViewer { Height = 120, Content = rows };
        var page = new StackPanel { Children = { text, list } };
        var overlay = new Label { Background = Brushes.SteelBlue, Content = new TextBlock { Text = "Pinch here" } };
        var layers = new Grid { Children = { page, overlay } };
        Host(layers, 300, 300);

        var root = (Visual)PresentationSource.FromVisual(text).RootVisual;
        Point onText = PointIn(text, new Point(20, 15));
        Point onList = PointIn(list, new Point(40, 60));

        // The overlay is open: it covers both.
        True(!TouchHitTest.HasContextMenu(root, onText), "an open overlay covers the text box");
        True(IsInside(TouchHitTest.HitTest(root, onList), overlay), "an open overlay covers the list");

        // Collapsed after it was shown and rendered: WPF keeps its visuals and drawings (a plain hit test still finds
        // them, the cause of the iOS regression); the touch hit test skips it as WPF's input hit test does.
        overlay.Visibility = Visibility.Collapsed;
        DoEvents();
        True(IsInside(RawHitTest(root, onText), overlay), "a plain visual hit test still finds the collapsed overlay");
        True(TouchHitTest.HasContextMenu(root, onText), "a long press on the text box opens its context menu");
        True(IsInside(TouchHitTest.HitTest(root, onList), list), "a drag on the list pans it");
        True(IsInside(((UIElement)root).InputHitTest(onText) as DependencyObject, text), "WPF's input hit test (the mouse) agrees");

        // Hidden, and not hit test visible: skipped as well.
        overlay.Visibility = Visibility.Hidden;
        DoEvents();
        True(TouchHitTest.HasContextMenu(root, onText), "a hidden overlay does not cover the text box");
        overlay.Visibility = Visibility.Visible;
        overlay.IsHitTestVisible = false;
        DoEvents();
        True(TouchHitTest.HasContextMenu(root, onText), "an overlay that is not hit test visible does not cover the text box");
        True(IsInside(TouchHitTest.HitTest(root, onList), list), "nor the list");

        // An element with a context menu of its own; elsewhere nothing opens.
        overlay.IsHitTestVisible = true;
        overlay.ContextMenu = new ContextMenu();
        DoEvents();
        True(TouchHitTest.HasContextMenu(root, onList), "an element with a context menu opens it");
        overlay.Visibility = Visibility.Collapsed;
        DoEvents();
        True(!TouchHitTest.HasContextMenu(root, onList), "rows have no context menu");
        CloseWindows();
    }

    private static DependencyObject RawHitTest(Visual root, Point point) =>
        VisualTreeHelper.HitTest(root, point)?.VisualHit;

    private static bool IsInside(DependencyObject hit, DependencyObject ancestor)
    {
        for (DependencyObject d = hit; d is not null; d = TouchHitTest.Parent(d))
        {
            if (d == ancestor)
            {
                return true;
            }
        }

        return false;
    }
}
