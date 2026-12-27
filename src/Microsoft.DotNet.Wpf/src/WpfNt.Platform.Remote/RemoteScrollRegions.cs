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
/// A region is a visible <see cref="ScrollViewer"/> that has something to scroll and scrolls by pixels (its
/// <see cref="ScrollContentPresenter"/> scrolls the content: a page, a panel; or a virtualizing list that scrolls by
/// pixels) or by items (a virtualizing list or grid: <see cref="VirtualizingStackPanel"/>): its viewport, its offsets and
/// their largest values, the axes a finger pans it on and whether a pan at its end goes on to the region around it
/// (<see cref="ScrollChaining"/>), what a wheel notch scrolls, the heights of the rows around the first one, the headers
/// and frozen columns that move on one axis, its fling's deceleration, and the parts of it where something else takes the
/// wheel or the finger: a list that scrolls by items sideways, a control that scrolls itself without saying how
/// (<see cref="IScrollAreaElement"/>: timelines and boards do) or handles the wheel itself, scroll bars, thumbs and sliders. The page predicts nothing there: the server's answer comes with the next frame.
/// </remarks>
internal static class RemoteScrollRegions
{
    // WPF's wheel step (ScrollViewer._mouseWheelDelta): what MouseWheelUp/Down of a ScrollContentPresenter scrolls.
    internal const double WheelStep = 48;

    // ScrollViewer._scrollLineDelta: what VirtualizingStackPanel scrolls by pixels for each of the wheel's lines.
    private const double LineStep = 16;

    private const double Epsilon = 1e-6;

    // The most rows on each side of the first one whose distances a region gives (when their heights differ).
    private const int KnownRows = 64;

    private static readonly ConditionalWeakTable<object, object> s_ids = new();
    private static readonly Dictionary<Type, bool> s_takesWheel = new();
    private static int s_nextId;

    // ScrollViewer's ScrollInfo and HandlesMouseWheelScrolling (protected): what scrolls its content, whether it takes the wheel.
    private static readonly PropertyInfo? s_scrollInfo = typeof(ScrollViewer).GetProperty("ScrollInfo", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly PropertyInfo? s_handlesWheel = typeof(ScrollViewer).GetProperty("HandlesMouseWheelScrolling", BindingFlags.Instance | BindingFlags.NonPublic);

    // Control's HandlesScrolling (internal): whether it takes the scroll keys from the viewer in its template.
    private static readonly PropertyInfo? s_handlesScrolling = typeof(Control).GetProperty("HandlesScrolling", BindingFlags.Instance | BindingFlags.NonPublic);

    // VirtualizingStackPanel's IsPixelBased (internal): whether it scrolls by pixels or by items.
    private static readonly PropertyInfo? s_pixelBased = typeof(VirtualizingStackPanel).GetProperty("IsPixelBased", BindingFlags.Instance | BindingFlags.NonPublic);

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

    private abstract class Region(Rect bounds)
    {
        internal Rect Bounds { get; } = bounds;

        /// <summary>The region around this one.</summary>
        internal Region? Outer { get; set; }

        internal List<Rectangle> Opaque { get; } = [];

        /// <summary>The thumbs of scroll bars over the content (overlay scroll bars).</summary>
        internal List<Rectangle> Fixed { get; } = [];

        /// <summary>The scroll bars whose thumb the page drags.</summary>
        internal List<RemoteFrames.ScrollBarPart> Bars { get; } = [];

        internal abstract RemoteFrames.ScrollRegion ToScrollRegion(double scale);
    }

    // An area of a control that scrolls itself.
    private sealed class AreaRegion(DependencyObject element, ScrollArea area, Rect bounds, RemoteFrames.ScrollPart[] parts) : Region(bounds)
    {
        internal override RemoteFrames.ScrollRegion ToScrollRegion(double scale)
        {
            RemoteFrames.RegionFlags flags = (area.Maximum.X > Epsilon ? RemoteFrames.RegionFlags.Horizontal : 0)
                | (area.Maximum.Y > Epsilon ? RemoteFrames.RegionFlags.Vertical : 0)
                | (area.WheelTurns ? RemoteFrames.RegionFlags.TurnsWheel : 0)
                | (ScrollChaining.GetIsHorizontalScrollChainingEnabled(element) ? RemoteFrames.RegionFlags.ChainsHorizontally : 0)
                | (ScrollChaining.GetIsVerticalScrollChainingEnabled(element) ? RemoteFrames.RegionFlags.ChainsVertically : 0);
            return new RemoteFrames.ScrollRegion(
                IdOf(area.Key),
                Round(Bounds),
                new System.Drawing.Point(Pixels(area.Position.X, scale), Pixels(area.Position.Y, scale)),
                new System.Drawing.Point(Pixels(area.Maximum.X, scale), Pixels(area.Maximum.Y, scale)),
                flags)
            {
                Wheel = (float)(area.Wheel * scale),
                WheelX = (float)(area.WheelSideways * scale),
                Parts = parts,
                Opaque = [.. Opaque],
                Fixed = [.. Fixed],
                Bars = [.. Bars],
            };
        }
    }

    // rows: the list that scrolls the content, unless it scrolls by pixels as a page or a text box does. bounds: the
    // viewport and the headers.
    private sealed class ViewerRegion(ScrollViewer viewer, VirtualizingStackPanel? rows, Rect bounds, RemoteFrames.ScrollPart[] parts) : Region(bounds)
    {
        internal ScrollViewer Viewer => viewer;

        internal override RemoteFrames.ScrollRegion ToScrollRegion(double scale)
        {
            ScrollViewer v = viewer;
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

            bool byItems = rows is not null && !IsPixelBased(rows);
            double notch = rows is null ? WheelStep : byItems ? SystemParameters.WheelScrollLines : SystemParameters.WheelScrollLines * LineStep;
            bool text = v.TemplatedParent is TextBoxBase;   // it takes the wheel itself, as a page does
            if ((!text && s_handlesWheel?.GetValue(v) is false) || !(v.ScrollableHeight > Epsilon))
            {
                notch = 0;
            }

            var region = new RemoteFrames.ScrollRegion(
                IdOf(v),
                Round(Bounds),
                new System.Drawing.Point(Pixels(v.HorizontalOffset, scale), Pixels(v.VerticalOffset, scale)),
                new System.Drawing.Point(Pixels(v.ScrollableWidth, scale), Pixels(v.ScrollableHeight, scale)),
                flags)
            {
                Wheel = (float)(byItems ? notch : notch * scale),
                Deceleration = (float)v.PanningDeceleration,
                Parts = parts,
                Opaque = [.. Opaque],
                Fixed = [.. Fixed],
                Bars = [.. Bars],
            };
            if (byItems)
            {
                region = ByItems(region, v, rows!, scale);
            }

            return region with { Keys = KeysOf(v, byItems, region.Position.Y, scale) };
        }
    }

    // How the arrow and page keys scroll a viewer that has the keyboard: a list or a grid moves its selection, and scrolls
    // when it leaves the rows in view; a viewer scrolls by lines and pages (ScrollViewer.ScrollInDirection).
    private static RemoteFrames.ScrollKeys? KeysOf(ScrollViewer viewer, bool byItems, int first, double scale)
    {
        if (Keyboard.FocusedElement is not Visual focused || focused is TextBoxBase || NearestViewer(focused) != viewer)
        {
            return null;
        }

        if (viewer.TemplatedParent is Control { } owner && (owner is ListBox or DataGrid))
        {
            var items = (ItemsControl)owner;
            if (!byItems || items.IsGrouping || ItemsControl.ContainerFromElement(items, focused) is not { } container)
            {
                return null;
            }

            int index = items.ItemContainerGenerator.IndexFromContainer(container);
            int visible = Math.Max(1, (int)Math.Floor(viewer.ViewportHeight + Epsilon));
            if (index < first || index >= first + visible)
            {
                return null;
            }

            // A grid's Home and End alone go to the first and the last column.
            return new RemoteFrames.ScrollKeys(index - first, first + visible - 1 - index, 1, Math.Max(1, visible - 1), (byte)(owner is DataGrid ? 2 : 1));
        }

        if (viewer.TemplatedParent is Control { } parent && s_handlesScrolling?.GetValue(parent) is true)
        {
            return null;
        }

        // With the focus on an element in it, the arrows move the focus first: the page predicts the other keys.
        double line = focused != viewer ? 0 : byItems ? 1 : LineStep * scale;
        double page = byItems ? Math.Floor(viewer.ViewportHeight + Epsilon) : viewer.ViewportHeight * scale;
        return new RemoteFrames.ScrollKeys(0, 0, (int)Math.Round(line), (int)Math.Round(page), 2);
    }

    private static ScrollViewer? NearestViewer(DependencyObject d)
    {
        for (DependencyObject? at = d; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : null)
        {
            if (at is ScrollViewer viewer)
            {
                return viewer;
            }
        }

        // A list that has the focus itself: the viewer in its template.
        return d is ItemsControl list ? TemplateViewer(list) : null;
    }

    private static ScrollViewer? TemplateViewer(DependencyObject d)
    {
        for (int i = 0, count = VisualTreeHelper.GetChildrenCount(d); i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(d, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            if (TemplateViewer(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // The region of a list that scrolls by items: its position counts them (the first one shown is the one at the offset).
    private static RemoteFrames.ScrollRegion ByItems(RemoteFrames.ScrollRegion region, ScrollViewer viewer, VirtualizingStackPanel rows, double scale)
    {
        ItemsControl owner = ItemsControl.GetItemsOwner(rows);
        int first = (int)Math.Floor(viewer.VerticalOffset + Epsilon);
        Func<int, double?> Height = index => index >= 0 && index < owner.Items.Count && owner.ItemContainerGenerator.ContainerFromIndex(index) is UIElement container
            ? container.DesiredSize.Height * scale : null;
        int? HeightOf(int index) => Height(index) is { } height ? (int)Math.Round(height) : null;
        if (IsHierarchical(rows) && RowTops(rows) is var (tops, top))
        {
            Height = index => index - first + top is >= 0 and var at && at + 1 < tops.Count ? (tops[at + 1] - tops[at]) * scale : null;
        }

        double line = Height(first) ?? 0;
        List<int> before = [];
        List<int> after = [];
        bool differ = false;
        for (int n = 1, distance = 0; n <= KnownRows && HeightOf(first - n) is { } height; n++)
        {
            differ |= Math.Abs(height - line) > 1;
            before.Add(distance += height);
        }

        for (int n = 0, distance = 0; n < KnownRows && HeightOf(first + n) is { } height; n++)
        {
            differ |= Math.Abs(height - line) > 1;
            after.Add(distance += height);
        }

        if (!(line >= 1))
        {
            line = Math.Max(1, after.Count > 0 ? (double)after[^1] / after.Count : 20 * scale);
        }

        // Past the rows that exist now, their average height.
        return region with
        {
            Position = new System.Drawing.Point(region.Position.X, first),
            Max = new System.Drawing.Point(region.Max.X, Math.Max(first, (int)Math.Floor(viewer.ScrollableHeight + Epsilon))),
            Flags = region.Flags | RemoteFrames.RegionFlags.Lines | RemoteFrames.RegionFlags.FloorsLines,
            WheelRule = RemoteFrames.WheelRule.WholeNotches,
            Line = (float)(differ && after.Count > 0 ? (double)after[^1] / after.Count : line),
            // ScrollChaining: a finger scrolls the viewport's items over the panel's height.
            FingerLine = viewer.ViewportHeight > 0 && rows.ActualHeight > 0 ? (float)(rows.ActualHeight / viewer.ViewportHeight * scale) : 0,
            Before = differ ? [.. before] : [],
            After = differ ? [.. after] : [],
        };
    }

    private static int IdOf(object scrolls) => (int)s_ids.GetValue(scrolls, static _ => System.Threading.Interlocked.Increment(ref s_nextId));

    private static bool IsPixelBased(VirtualizingStackPanel panel) => s_pixelBased?.GetValue(panel) is true;

    // Whether the page knows how a list scrolls: by pixels, or up and down by items (of groups and trees: their rows, one
    // of which is at the top).
    private static bool IsPredictable(VirtualizingStackPanel panel)
        => SystemParameters.WheelScrollLines > 0
            && (IsPixelBased(panel) || (panel.Orientation == Orientation.Vertical && (!IsHierarchical(panel) || RowTops(panel) is not null)));

    private static bool IsHierarchical(VirtualizingStackPanel panel) => ItemsControl.GetItemsOwner(panel) is { IsGrouping: true } or TreeView or TreeViewItem;

    // The rows of a list with groups or of a tree that exist now, each group's and item's header and each item: how far
    // they are below the viewport's top (logical units), and which is the first one shown; null when none is at the top.
    private static (List<double> Tops, int First)? RowTops(VirtualizingStackPanel panel)
    {
        if (PresenterOf(panel) is not { } presenter)
        {
            return null;
        }

        var tops = new List<double>();
        Add(panel);
        int first = tops.FindIndex(static top => Math.Abs(top) <= 1);
        return first >= 0 ? (tops, first) : null;

        void Add(Panel rows)
        {
            // In the order of the items, not of the visual children (the generator recycles containers).
            var found = new List<(double Top, Panel? Inner)>();
            foreach (UIElement row in rows.Children)
            {
                if (row.IsVisible && row.RenderSize.Height > 0)
                {
                    found.Add((row.TransformToAncestor(presenter).Transform(default).Y, row is GroupItem or TreeViewItem ? InnerRows(row) : null));
                }
            }

            found.Sort(static (a, b) => a.Top.CompareTo(b.Top));
            foreach ((double top, Panel? inner) in found)
            {
                tops.Add(top);
                if (inner is not null)
                {
                    Add(inner);
                }
            }
        }

        static Panel? InnerRows(DependencyObject d)
        {
            for (int i = 0, count = VisualTreeHelper.GetChildrenCount(d); i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(d, i);
                if (child is UIElement { IsVisible: false })
                {
                    continue;
                }

                if (child is Panel { IsItemsHost: true } panel)
                {
                    return panel;
                }

                if (InnerRows(child) is { } inner)
                {
                    return inner;
                }
            }

            return null;
        }
    }

    // The headers of a grid or a list with columns: beside the presenter, in the template of its scroll viewer.
    private static UIElement? Headers(DependencyObject parent, ScrollContentPresenter presenter)
    {
        int count = parent == presenter ? 0 : VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is DataGridColumnHeadersPresenter { IsVisible: true } or ScrollViewer { IsVisible: true, Content: GridViewHeaderRowPresenter })
            {
                return (UIElement)child;
            }

            if (Headers(child, presenter) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // The region of a viewer, its viewport and headers clipped to what is around it; null when nothing of it shows.
    private static Region? RegionOf(ScrollViewer viewer, ScrollContentPresenter presenter, VirtualizingStackPanel? rows, Visual root, double scale, Rect clip)
    {
        Rect bounds = Bounds(presenter, root, scale);
        bounds.Intersect(clip);
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            return null;
        }

        double frozen = viewer.TemplatedParent is DataGrid grid ? grid.NonFrozenColumnsViewportHorizontalOffset * scale : 0;
        Rect headers = Headers(viewer, presenter) is { } element ? Bounds(element, root, scale) : Rect.Empty;
        headers.Intersect(clip);
        if (headers.IsEmpty && !(frozen > 0))
        {
            return new ViewerRegion(viewer, rows, bounds, []);
        }

        // The headers move sideways with the cells; the row headers and the frozen columns up and down with the rows.
        double cells = Math.Clamp(bounds.Left + frozen, bounds.Left, bounds.Right);
        List<RemoteFrames.ScrollPart> parts = [new(Round(new Rect(cells, bounds.Top, bounds.Right - cells, bounds.Height)), true, true)];
        if (cells > bounds.Left)
        {
            parts.Add(new(Round(new Rect(bounds.Left, bounds.Top, cells - bounds.Left, bounds.Height)), false, true));
        }

        if (!headers.IsEmpty)
        {
            double left = Math.Max(headers.Left, cells);
            if (headers.Right > left)
            {
                parts.Add(new(Round(new Rect(left, headers.Top, headers.Right - left, headers.Height)), true, false));
            }

            bounds.Union(headers);
        }

        return new ViewerRegion(viewer, rows, bounds, [.. parts]);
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
            case ScrollBar { Track.Thumb: { IsVisible: true } thumb } when region is not null:
                Rect over = Rect.Intersect(Bounds(thumb, root, scale), region.Bounds);
                if (!over.IsEmpty && over.Width >= 1 && over.Height >= 1)
                {
                    region.Fixed.Add(Rectangle.Intersect(Outward(over), Round(region.Bounds)));
                }
                else
                {
                    AddBar((ScrollBar)d, thumb, root, scale, region);
                }

                AddOpaque(region, d, root, scale);
                return;
            case ScrollBar or Thumb or Slider:
                // Dragged with the finger: the server does not pan there.
                AddOpaque(region, d, root, scale);
                return;
            case ScrollViewer { Content: GridViewHeaderRowPresenter }:
                // The headers of a list with columns: they scroll with it (RegionOf), dragged or scrolled by the server alone.
                AddOpaque(region, d, root, scale);
                return;
            case ScrollViewer viewer when HasRange(viewer):
                object? info = s_scrollInfo?.GetValue(viewer);
                var rows = info as VirtualizingStackPanel;
                DependencyObject? scrolls = rows is not null ? (IsPredictable(rows) ? rows : null)
                    : info is ScrollContentPresenter || viewer.TemplatedParent is TextBoxBase ? info as DependencyObject : null;
                if (scrolls is null || PresenterOf(scrolls) is not { } presenter)
                {
                    // A list that scrolls by items another way: the server alone knows.
                    AddOpaque(region, d, root, scale);
                    return;
                }

                if (RegionOf(viewer, presenter, rows, root, scale, clip) is not { } inner)
                {
                    return;
                }

                inner.Outer = region;
                region = inner;
                regions.Add(region);
                clip = region.Bounds;
                break;
            case IScrollAreaElement areas when d is Visual visual && HasRange(areas, d):
                region = AddAreas(areas, visual, root, scale, clip, region, regions);
                if (region is not null)
                {
                    clip.Intersect(region.Bounds);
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

    // A viewer's own scroll bar beside its content: the page drags its thumb ahead of the server.
    private static void AddBar(ScrollBar bar, Thumb thumb, Visual root, double scale, Region region)
    {
        if (region is ViewerRegion { Viewer: var viewer } && bar.TemplatedParent == viewer && bar.IsEnabled && bar.Track is { } track)
        {
            Rect along = Bounds(track, root, scale);
            Rect at = Bounds(thumb, root, scale);
            if (!along.IsEmpty && !at.IsEmpty)
            {
                region.Bars.Add(new(bar.Orientation == Orientation.Vertical, Round(along), Round(at)));
            }
        }
    }

    // The regions of a control that scrolls itself; the one its elements are in (the outermost).
    private static Region? AddAreas(IScrollAreaElement element, Visual visual, Visual root, double scale, Rect clip, Region? around, List<Region> regions)
    {
        var areas = new List<ScrollArea>();
        element.GetScrollAreas(areas);
        Rect whole = Rect.Intersect(Bounds(visual, root, scale), clip);
        if (areas.Count == 0 || whole.IsEmpty)
        {
            AddOpaque(around, visual, root, scale);
            return around;
        }

        Region? outer = null;
        foreach (ScrollArea area in areas)
        {
            Rect bounds = Rect.Intersect(OnRoot(area.Bounds), whole);
            if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
            {
                continue;
            }

            var parts = new List<RemoteFrames.ScrollPart>();
            foreach ((Rect part, bool horizontal, bool vertical) in area.Parts)
            {
                Rect shown = Rect.Intersect(OnRoot(part), bounds);
                if (!shown.IsEmpty && shown.Width >= 1 && shown.Height >= 1)
                {
                    parts.Add(new(Round(shown), horizontal, vertical));
                }
            }

            var region = new AreaRegion((DependencyObject)element, area, bounds, [.. parts]) { Outer = outer ?? around };
            foreach (Rect thumb in area.Thumbs)
            {
                Rect shown = thumb.IsEmpty ? thumb : Rect.Intersect(OnRoot(thumb), bounds);
                if (!shown.IsEmpty && shown.Width >= 1 && shown.Height >= 1)
                {
                    region.Fixed.Add(Rectangle.Intersect(Outward(shown), Round(bounds)));
                }
            }

            foreach ((bool vertical, Rect track, Rect thumb) in area.Bars)
            {
                // The bars whose whole track shows, with the soft edges of the thumb.
                if (!thumb.IsEmpty && whole.Contains(OnRoot(track)))
                {
                    region.Bars.Add(new(vertical, Outward(OnRoot(track)), Outward(OnRoot(thumb))));
                }
            }

            regions.Add(region);
            outer ??= region;
        }

        if (around is not null && outer is not null)
        {
            // What is beside its areas (a toolbar, its scroll bars) pans the control too: the server's.
            Rect b = outer.Bounds;
            foreach (Rect beside in new[]
            {
                new Rect(whole.Left, whole.Top, whole.Width, Math.Max(0, b.Top - whole.Top)),
                new Rect(whole.Left, Math.Min(b.Bottom, whole.Bottom), whole.Width, Math.Max(0, whole.Bottom - b.Bottom)),
                new Rect(whole.Left, whole.Top, Math.Max(0, b.Left - whole.Left), whole.Height),
                new Rect(Math.Min(b.Right, whole.Right), whole.Top, Math.Max(0, whole.Right - b.Right), whole.Height),
            })
            {
                if (beside.Width > 0 && beside.Height > 0)
                {
                    around.Opaque.Add(Outward(beside));
                }
            }
        }

        return outer ?? around;

        Rect OnRoot(Rect r)
        {
            if (visual != root && visual.TransformToAncestor(root) is { } transform)
            {
                r = transform.TransformBounds(r);
            }

            return new Rect(r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale);
        }
    }

    private static ScrollContentPresenter? PresenterOf(DependencyObject scrolls)
    {
        DependencyObject? d = scrolls;
        while (d is not null and not ScrollContentPresenter)
        {
            d = d is ScrollViewer ? null : VisualTreeHelper.GetParent(d);
        }

        return d as ScrollContentPresenter;
    }

    private static void AddOpaque(Region? region, DependencyObject d, Visual root, double scale)
    {
        if (region is null || d is not Visual visual)
        {
            return;
        }

        // What is beside a region (its scroll bars) is in the one around it.
        Rect whole = Bounds(visual, root, scale);
        for (Region? r = region; r is not null; r = r.Outer)
        {
            Rect bounds = Rect.Intersect(whole, r.Bounds);
            if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                r.Opaque.Add(Outward(bounds));
                return;
            }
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
