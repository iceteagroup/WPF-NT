// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  Shows a layout tree: the middle of the workspace, or the content of a floating window. The groups are its children;
///  the splitters are the gaps between them, handled here.
/// </summary>
internal sealed class DockSurface : DockPart
{
    internal const double SplitterSize = 5;
    internal const double MinimumGroupSize = 48;
    internal const double KeyboardStep = 16;

    internal sealed record Splitter(DockSplitNode Split, DockNode Before, DockNode After, Rect Bounds);

    private readonly List<Splitter> _splitters = [];
    private Splitter? _dragged;
    private Splitter? _hot;
    private double _dragStart;
    private (double Before, double After) _dragLengths;
    private Size _size;

    internal DockSurface(DockWorkspace workspace, DockFloatingWindow? window)
    {
        Workspace = workspace;
        FloatingWindow = window;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        // The edges are physical.
        FlowDirection = FlowDirection.LeftToRight;
    }

    internal DockWorkspace Workspace { get; }

    /// <summary>The window it is in, or null for the workspace itself.</summary>
    internal DockFloatingWindow? FloatingWindow { get; }

    internal DockNode? Root { get; set; }

    internal IReadOnlyList<Splitter> Splitters => _splitters;

    internal IEnumerable<DockGroupNode> Groups => Root?.Groups ?? [];

    /// <summary>The size of the last layout.</summary>
    internal Size SurfaceSize => _size;

    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = new(double.IsFinite(availableSize.Width) ? availableSize.Width : 600, double.IsFinite(availableSize.Height) ? availableSize.Height : 400);
        PlaceNodes(size);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(child is DockGroupView view ? view.Node.Bounds.Size : size);
        }

        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize != _size)
        {
            PlaceNodes(finalSize);
        }

        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(child is DockGroupView view ? view.Node.Bounds : new Rect(finalSize));
        }

        return finalSize;
    }

    /// <summary>Calculates the places at the size of the last layout; called after every change of the tree.</summary>
    internal void Update()
    {
        PlaceNodes(_size);
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    internal void PlaceNodes(Size size)
    {
        _size = size;
        _splitters.Clear();
        if (Root is { IsShown: true } root)
        {
            Place(root, new Rect(size));
        }
    }

    private void Place(DockNode node, Rect bounds)
    {
        node.Bounds = bounds;
        if (node is DockGroupNode)
        {
            return;
        }

        DockSplitNode split = (DockSplitNode)node;
        List<DockNode> shown = split.Children.FindAll(c => c.IsShown);
        if (shown.Count == 1)
        {
            Place(shown[0], bounds);
            return;
        }

        double extent = Math.Max(0, (split.SideBySide ? bounds.Width : bounds.Height) - SplitterSize * (shown.Count - 1));
        double[] sizes = Distribute(shown, split.SideBySide, extent);
        double at = split.SideBySide ? bounds.X : bounds.Y;
        for (int i = 0; i < shown.Count; i++)
        {
            // In a space smaller than the splitters alone nothing leaves it.
            at = Math.Min(at, split.SideBySide ? bounds.Right : bounds.Bottom);
            Place(shown[i], split.SideBySide ? new Rect(at, bounds.Y, sizes[i], bounds.Height) : new Rect(bounds.X, at, bounds.Width, sizes[i]));
            at += sizes[i];
            if (i + 1 < shown.Count)
            {
                _splitters.Add(new Splitter(split, shown[i], shown[i + 1],
                    split.SideBySide ? new Rect(at, bounds.Y, SplitterSize, bounds.Height) : new Rect(bounds.X, at, bounds.Width, SplitterSize)));
                at += SplitterSize;
            }
        }
    }

    /// <summary>
    ///  The sizes of the nodes of a split. With documents among them, the others keep their size and the documents take
    ///  the rest; without, all share the space in proportion. In a space that is too small everything shrinks, and comes
    ///  back to its size when there is room again.
    /// </summary>
    internal static double[] Distribute(IReadOnlyList<DockNode> nodes, bool sideBySide, double extent)
    {
        double fixedSum = 0, fillSum = 0, fillMinimum = 0;
        bool anyFill = nodes.Any(n => n.Fills);
        foreach (DockNode node in nodes)
        {
            double length = Math.Max(1, node.Length);
            if (anyFill && !node.Fills)
            {
                fixedSum += length;
            }
            else
            {
                fillSum += length;
                fillMinimum += sideBySide ? node.MinimumExtent.Width : node.MinimumExtent.Height;
            }
        }

        double shrink = 1;
        if (anyFill && fixedSum > 0)
        {
            double room = Math.Max(extent - fillMinimum, extent / 2 * fixedSum / (fixedSum + fillMinimum));
            shrink = Math.Min(1, room / fixedSum);
        }

        // Whole units that add up: round the edges, not the sizes.
        double rest = extent - (anyFill ? fixedSum * shrink : 0), edge = 0, last = 0;
        double[] result = new double[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            double length = Math.Max(1, nodes[i].Length);
            edge += anyFill && !nodes[i].Fills ? length * shrink : rest * length / fillSum;
            double next = i == nodes.Count - 1 ? extent : Math.Min(extent, Math.Round(edge));
            result[i] = Math.Max(0, next - last);
            last = next;
        }

        return result;
    }

    internal Splitter? SplitterAt(Point p) => _splitters.Find(s => s.Bounds.Contains(p));

    /// <summary>Moves a splitter, within the minimum sizes on both sides.</summary>
    internal bool MoveSplitter(Splitter splitter, double delta)
    {
        FixLengths(splitter.Split);
        return MoveSplitter(splitter, delta, splitter.Before.Length, splitter.After.Length);
    }

    private bool MoveSplitter(Splitter splitter, double delta, double before, double after)
    {
        bool sideBySide = splitter.Split.SideBySide;
        double minimumBefore = sideBySide ? splitter.Before.MinimumExtent.Width : splitter.Before.MinimumExtent.Height;
        double minimumAfter = sideBySide ? splitter.After.MinimumExtent.Width : splitter.After.MinimumExtent.Height;
        double low = Math.Min(0, minimumBefore - before), high = Math.Max(0, after - minimumAfter);
        double moved = Math.Clamp(Math.Round(delta), low, high);
        if (splitter.Before.Length == before + moved && splitter.After.Length == after - moved)
        {
            return false;
        }

        splitter.Before.Length = before + moved;
        splitter.After.Length = after - moved;
        Update();
        Workspace.NoteLayoutChanged();
        return true;
    }

    /// <summary>The lengths of the nodes of a split become what they have on the screen now.</summary>
    private static void FixLengths(DockSplitNode split)
    {
        foreach (DockNode child in split.Children)
        {
            if (child.IsShown)
            {
                child.Length = Math.Max(1, split.SideBySide ? child.Bounds.Width : child.Bounds.Height);
            }
        }
    }

    /// <summary>Moves the nearest splitter of a group in a direction (the keyboard).</summary>
    internal bool ResizeGroup(DockGroupNode group, DockEdge direction)
    {
        bool sideBySide = DockTree.IsSideBySide(direction);
        double delta = direction is DockEdge.Left or DockEdge.Top ? -KeyboardStep : KeyboardStep;
        for (DockNode node = group; node.Parent is { } parent; node = parent)
        {
            if (parent.SideBySide != sideBySide)
            {
                continue;
            }

            Splitter? splitter = _splitters.Find(s => s.Before == node) ?? _splitters.Find(s => s.After == node);
            if (splitter is not null)
            {
                return MoveSplitter(splitter, delta);
            }
        }

        return false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_dragged is { } dragged)
        {
            MoveSplitter(dragged, (dragged.Split.SideBySide ? p.X : p.Y) - _dragStart, _dragLengths.Before, _dragLengths.After);
            return;
        }

        SetHot(e.OriginalSource == this ? SplitterAt(p) : null);
    }

    private void SetHot(Splitter? splitter)
    {
        if (_hot?.Bounds != splitter?.Bounds)
        {
            _hot = splitter;
            InvalidateVisual();
        }
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        if (!e.Handled && (_dragged ?? (e.OriginalSource == this ? SplitterAt(e.GetPosition(this)) : null)) is { } splitter)
        {
            e.Cursor = splitter.Split.SideBySide ? Cursors.SizeWE : Cursors.SizeNS;
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragged is null)
        {
            SetHot(null);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(this);
        if (e.OriginalSource == this && SplitterAt(p) is { } splitter && CaptureMouse())
        {
            FixLengths(splitter.Split);
            _dragged = splitter;
            _dragStart = splitter.Split.SideBySide ? p.X : p.Y;
            _dragLengths = (splitter.Before.Length, splitter.After.Length);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragged is not null)
        {
            _dragged = null;
            ReleaseMouseCapture();
            SetHot(SplitterAt(e.GetPosition(this)));
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragged is not null && !IsMouseCaptured)
        {
            _dragged = null;
            InvalidateVisual();
        }
    }

    /// <summary>Escape while a splitter is dragged: it goes back.</summary>
    internal bool CancelDrag()
    {
        if (_dragged is not { } dragged)
        {
            return false;
        }

        dragged.Before.Length = _dragLengths.Before;
        dragged.After.Length = _dragLengths.After;
        _dragged = null;
        ReleaseMouseCapture();
        Update();
        Workspace.NoteLayoutChanged();
        return true;
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        g.DrawRectangle(Brush(Palette.Back), null, new Rect(RenderSize));
        if ((_dragged ?? _hot) is { } hot && _splitters.Find(s => s.Before == hot.Before && s.After == hot.After) is { } current)
        {
            Rect line = current.Bounds;
            line.Inflate(current.Split.SideBySide ? -1 : 0, current.Split.SideBySide ? 0 : -1);
            g.DrawRectangle(Brush(Palette.Accent), null, line);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer()
        => new DockPartAutomationPeer(this, AutomationControlType.Pane, () => FloatingWindow?.Title ?? AutomationProperties.GetName(Workspace));
}
