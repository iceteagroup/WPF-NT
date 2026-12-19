// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// The element under a finger, for the mobile backends' touch decisions made before WPF sees the press (a long press's
/// context menu, the scroll viewers a drag pans, Android's text selection). Compiled into the Android and iOS backends
/// (and the headless tests). It skips what WPF's own input hit test skips: elements that are not visible or not hit test
/// visible. A plain <see cref="VisualTreeHelper"/> hit test does not: a collapsed element keeps its visuals and the
/// drawings of its last render (WPF only makes it transparent), so an overlay that was shown once and then collapsed
/// still covered the page for these decisions: no context menu and no panning under it.
/// </summary>
internal static class TouchHitTest
{
    /// <summary>The visual under a point (the root's coordinates, logical units), as the mouse would find it; null over nothing.</summary>
    internal static DependencyObject? HitTest(Visual root, Point point)
    {
        DependencyObject? hit = null;
        VisualTreeHelper.HitTest(
            root,
            Filter,
            result =>
            {
                hit = result.VisualHit;
                return HitTestResultBehavior.Stop;
            },
            new PointHitTestParameters(point));
        return hit;
    }

    // As UIElement.InputHitTest's filter: invisible elements (collapsed, hidden, or inside one) and elements that are
    // not hit test visible are skipped with their children. Disabled elements are kept (the decisions walk up from the
    // visual hit and look at the elements themselves).
    private static HitTestFilterBehavior Filter(DependencyObject potentialHitTestTarget) =>
        potentialHitTestTarget switch
        {
            UIElement { IsVisible: false } or UIElement { IsHitTestVisible: false } => HitTestFilterBehavior.ContinueSkipSelfAndChildren,
            UIElement3D { IsVisible: false } or UIElement3D { IsHitTestVisible: false } => HitTestFilterBehavior.ContinueSkipSelfAndChildren,
            _ => HitTestFilterBehavior.Continue,
        };

    /// <summary>The parent of an element for the walks up from a hit: visual, else logical (content elements).</summary>
    internal static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>Whether a long press at a point (the root's coordinates) opens a context menu: a text box, or an element with one.</summary>
    internal static bool HasContextMenu(Visual root, Point point)
    {
        for (DependencyObject? d = HitTest(root, point); d is not null; d = Parent(d))
        {
            switch (d)
            {
                case TextBoxBase or PasswordBox:
                    return true;
                case FrameworkElement { ContextMenu: not null }:
                    return true;
            }
        }

        return false;
    }
}
