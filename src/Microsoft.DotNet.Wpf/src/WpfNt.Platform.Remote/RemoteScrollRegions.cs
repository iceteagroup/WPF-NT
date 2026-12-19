// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Windows.Controls;
using Rectangle = System.Drawing.Rectangle;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The scroll regions of the remote backend's windows (docs/REMOTE.md, "Local scrolling"): the scroll viewers the page
/// may scroll ahead of the server under the wheel and a finger. Captured on the UI thread each time the composition
/// commits a frame's changes (<see cref="WpfNt.Platform.Windowing.CompositionFrames"/>), with the input applied so far
/// (<see cref="RemotePlatform.AppliedInput"/>), and sent with the pixels of that frame (<c>RemoteWindow.Present</c>):
/// the positions are those of the pixels.
/// </summary>
/// <remarks>
/// A region is a visible <see cref="ScrollViewer"/> that scrolls by pixels (its <see cref="ScrollContentPresenter"/>
/// scrolls the content: a page, a panel; not a virtualizing list that scrolls by items) and has something to scroll:
/// its viewport, its offsets and their largest values, the axes a finger pans it on and whether a pan at its end goes on
/// to the region around it (<see cref="ScrollChaining"/>), what a wheel event scrolls (WPF scrolls 48 logical units per
/// event, whatever its delta), its fling's deceleration, and the parts of it where something else takes the wheel or
/// the finger: a scroll viewer that scrolls by items or a text box with something to scroll, a control that scrolls
/// itself (<see cref="IScrollChainElement"/>: lists, timelines, boards) or handles the wheel itself, scroll bars, thumbs
/// and sliders. The page predicts nothing there: the server's answer comes with the next frame.
/// </remarks>
internal static class RemoteScrollRegions
{
    // WPF's wheel step (ScrollViewer._mouseWheelDelta): what MouseWheelUp/Down of a ScrollContentPresenter scrolls.
    internal const double WheelStep = 48;

    private const double Epsilon = 1e-6;

    private static readonly ConditionalWeakTable<ScrollViewer, object> s_ids = new();
    private static readonly Dictionary<Type, bool> s_takesWheel = new();
    private static int s_nextId;

    // ScrollViewer's ScrollInfo and HandlesMouseWheelScrolling (protected): what scrolls its content, whether it takes the wheel.
    private static readonly PropertyInfo? s_scrollInfo = typeof(ScrollViewer).GetProperty("ScrollInfo", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo? s_handlesWheel = typeof(ScrollViewer).GetProperty("HandlesMouseWheelScrolling", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>What a frame shows: the input applied and the regions of each window, as of the commit that made it.</summary>
    internal sealed class FrameState(long applied, Dictionary<int, RemoteFrames.ScrollRegion[]> regions)
    {
        internal long Applied { get; } = applied;

        /// <summary>The regions of a window (none: an empty array).</summary>
        internal RemoteFrames.ScrollRegion[] For(int window) => regions.TryGetValue(window, out RemoteFrames.ScrollRegion[]? r) ? r : [];
    }

    /// <summary>The state of the platform's windows now (UI thread); null on another thread.</summary>
    internal static FrameState? Capture(RemotePlatform platform)
    {
        if (!platform.IsUiThread)
        {
            return null;
        }

        var all = new Dictionary<int, RemoteFrames.ScrollRegion[]>();
        foreach (RemoteWindow window in platform.Windows)
        {
            if (window.IsVisible && !window.IsDisposed && window.Client is PresentationSource { IsDisposed: false, RootVisual: Visual root } && root.CheckAccess())
            {
                RemoteFrames.ScrollRegion[] regions = Collect(root, window.Scale > 0 ? window.Scale : 1, window.ClientSize.Width, window.ClientSize.Height);
                if (regions.Length > 0)
                {
                    all[window.Id] = regions;
                }
            }
        }

        return new FrameState(platform.AppliedInput, all);
    }

    /// <summary>The regions under a root visual (logical units), in device pixels of a surface of this size (innermost last).</summary>
    internal static RemoteFrames.ScrollRegion[] Collect(Visual root, double scale, int width, int height)
    {
        var regions = new List<Region>();
        Walk(root, root, scale, new Rect(0, 0, width, height), null, regions);
        var result = new List<RemoteFrames.ScrollRegion>(regions.Count);
        foreach (Region region in regions)
        {
            result.Add(region.ToScrollRegion(scale));
        }

        return [.. result];
    }

    private sealed class Region(ScrollViewer viewer, Rect bounds)
    {
        internal ScrollViewer Viewer { get; } = viewer;

        internal Rect Bounds { get; } = bounds;

        internal List<Rectangle> Opaque { get; } = [];

        internal RemoteFrames.ScrollRegion ToScrollRegion(double scale)
        {
            ScrollViewer v = Viewer;
            ScrollChaining.GetTouchAxes(v, out bool horizontal, out bool vertical);
            var flags = RemoteFrames.RegionFlags.None;
            if (horizontal && v.ScrollableWidth > Epsilon)
            {
                flags |= RemoteFrames.RegionFlags.Horizontal;
            }

            if (vertical && v.ScrollableHeight > Epsilon)
            {
                flags |= RemoteFrames.RegionFlags.Vertical;
            }

            if (Chains(v, Orientation.Horizontal))
            {
                flags |= RemoteFrames.RegionFlags.ChainsHorizontally;
            }

            if (Chains(v, Orientation.Vertical))
            {
                flags |= RemoteFrames.RegionFlags.ChainsVertically;
            }

            float wheel = s_handlesWheel?.GetValue(v) is not false && v.ScrollableHeight > Epsilon ? (float)(WheelStep * scale) : 0;
            int id = (int)s_ids.GetValue(v, static _ => System.Threading.Interlocked.Increment(ref s_nextId));
            return new RemoteFrames.ScrollRegion(
                id,
                Round(Bounds),
                new System.Drawing.Point(Pixels(v.HorizontalOffset, scale), Pixels(v.VerticalOffset, scale)),
                new System.Drawing.Point(Pixels(v.ScrollableWidth, scale), Pixels(v.ScrollableHeight, scale)),
                flags,
                wheel,
                (float)v.PanningDeceleration,
                [.. Opaque]);
        }
    }

    private static int Pixels(double logical, double scale) => (int)Math.Round(Math.Max(0, logical) * scale);

    private static Rectangle Round(Rect r) => Rectangle.FromLTRB((int)Math.Round(r.Left), (int)Math.Round(r.Top), (int)Math.Round(r.Right), (int)Math.Round(r.Bottom));

    private static Rectangle Outward(Rect r) => Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));

    private static void Walk(DependencyObject d, Visual root, double scale, Rect clip, Region? region, List<Region> regions)
    {
        if (d is UIElement { IsVisible: false })
        {
            return;
        }

        switch (d)
        {
            case ScrollBar or Thumb or Slider:
                // Dragged with the finger: the server does not pan there.
                AddOpaque(region, d, root, scale);
                return;
            case ScrollViewer viewer:
                if (s_scrollInfo?.GetValue(viewer) is ScrollContentPresenter presenter && HasRange(viewer))
                {
                    Rect bounds = Bounds(presenter, root, scale);
                    bounds.Intersect(clip);
                    if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
                    {
                        return;
                    }

                    region = new Region(viewer, bounds);
                    regions.Add(region);
                    clip = bounds;
                }
                else if (HasRange(viewer))
                {
                    // Scrolls by items (a virtualizing list), or a text box: the server alone knows.
                    AddOpaque(region, d, root, scale);
                    return;
                }

                break;
            case IScrollChainElement chained when HasRange(chained, d):
                AddOpaque(region, d, root, scale);
                return;
            case UIElement element when TakesWheel(element.GetType()):
                AddOpaque(region, d, root, scale);
                return;
        }

        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            int count = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < count; i++)
            {
                Walk(VisualTreeHelper.GetChild(d, i), root, scale, clip, region, regions);
            }
        }
    }

    private static void AddOpaque(Region? region, DependencyObject d, Visual root, double scale)
    {
        if (region is null || d is not Visual visual)
        {
            return;
        }

        Rect bounds = Bounds(visual, root, scale);
        bounds.Intersect(region.Bounds);
        if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            region.Opaque.Add(Outward(bounds));
        }
    }

    // An element's bounds in device pixels of the root's surface (empty when it is not under the root).
    private static Rect Bounds(Visual visual, Visual root, double scale)
    {
        if (visual is not UIElement element || (visual != root && !root.IsAncestorOf(visual)))
        {
            return Rect.Empty;
        }

        Rect r = new(element.RenderSize);
        if (visual != root && visual.TransformToAncestor(root) is { } transform)
        {
            r = transform.TransformBounds(r);
        }

        return new Rect(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale);
    }

    private static bool HasRange(ScrollViewer viewer) => viewer.ScrollableWidth > Epsilon || viewer.ScrollableHeight > Epsilon;

    private static bool HasRange(IScrollChainElement element, DependencyObject d)
    {
        Point center = d is UIElement e ? new Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2) : default;
        return element.CanScroll(Orientation.Vertical, 1, center) || element.CanScroll(Orientation.Vertical, -1, center)
            || element.CanScroll(Orientation.Horizontal, 1, center) || element.CanScroll(Orientation.Horizontal, -1, center);
    }

    // Whether a pan at the end of a viewer goes on to the elements around it (ScrollChaining's attached properties,
    // followed up the templated parents).
    private static bool Chains(ScrollViewer viewer, Orientation axis)
    {
        for (DependencyObject? d = viewer; d is not null; d = (d as FrameworkElement)?.TemplatedParent)
        {
            bool chains = axis == Orientation.Vertical ? ScrollChaining.GetIsVerticalScrollChainingEnabled(d) : ScrollChaining.GetIsHorizontalScrollChainingEnabled(d);
            if (!chains)
            {
                return false;
            }
        }

        return true;
    }

    // A control that handles the wheel itself (its own OnMouseWheel or OnPreviewMouseWheel; a scroll viewer and a text
    // box scroll through their scroll viewer): the server alone knows what a wheel event does there.
    private static bool TakesWheel(Type type)
    {
        lock (s_takesWheel)
        {
            if (!s_takesWheel.TryGetValue(type, out bool takes))
            {
                takes = Overrides(type, "OnMouseWheel") || Overrides(type, "OnPreviewMouseWheel");
                s_takesWheel[type] = takes;
            }

            return takes;
        }

        static bool Overrides(Type type, string name)
        {
            MethodInfo? method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(MouseWheelEventArgs)], null);
            Type? declaring = method?.DeclaringType;
            return declaring is not null && declaring != typeof(UIElement) && declaring != typeof(ScrollViewer)
                && !typeof(TextBoxBase).IsAssignableFrom(declaring) && !typeof(IScrollChainElement).IsAssignableFrom(declaring);
        }
    }
}
