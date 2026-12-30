// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Suite;

// The layout of a surface (the workspace or a floating window) is a tree: splits hold groups and splits, groups hold
// panes as tabs. A group also stays in the tree, without being shown, while a pane that is hidden, floating or
// auto-hidden still has its place there (DockPane.HomeGroup): that is how each pane comes back exactly where it was.
internal abstract class DockNode
{
    internal DockSplitNode? Parent;

    /// <summary>The wanted extent along the parent split, in device-independent pixels; the nodes that fill share what is left in proportion.</summary>
    internal double Length = 200;

    /// <summary>Where the last layout placed it, in the coordinates of its surface.</summary>
    internal Rect Bounds;

    /// <summary>Whether anything of it is on the screen.</summary>
    internal abstract bool IsShown { get; }

    /// <summary>Whether it holds documents and so takes the space that the tool panes leave.</summary>
    internal abstract bool Fills { get; }

    internal abstract IEnumerable<DockGroupNode> Groups { get; }

    internal abstract Size MinimumExtent { get; }
}

internal sealed class DockSplitNode : DockNode
{
    /// <summary>Whether the children are side by side (else one above the other).</summary>
    internal bool SideBySide;

    internal readonly List<DockNode> Children = [];

    internal override bool IsShown => Children.Exists(c => c.IsShown);

    internal override bool Fills => Children.Exists(c => c.Fills);

    internal override IEnumerable<DockGroupNode> Groups => Children.SelectMany(c => c.Groups);

    internal override Size MinimumExtent
    {
        get
        {
            double along = 0, across = 0;
            foreach (DockNode child in Children)
            {
                if (!child.IsShown)
                {
                    continue;
                }

                Size size = child.MinimumExtent;
                along += (along > 0 ? DockSurface.SplitterSize : 0) + (SideBySide ? size.Width : size.Height);
                across = Math.Max(across, SideBySide ? size.Height : size.Width);
            }

            return SideBySide ? new Size(along, across) : new Size(across, along);
        }
    }

    internal void Insert(int index, DockNode node)
    {
        node.Parent = this;
        Children.Insert(index, node);
    }
}

internal sealed class DockGroupNode : DockNode
{
    /// <summary>The panes shown as tabs of the group.</summary>
    internal readonly List<DockPane> Panes = [];

    /// <summary>The panes that are elsewhere now and have their place here (<see cref="DockPane.HomeIndex"/>).</summary>
    internal readonly List<DockPane> Absent = [];

    internal DockPane? Selected;

    /// <summary>A group of documents: tabs at the top and no caption.</summary>
    internal bool IsDocuments;

    /// <summary>The document group that stays when it is empty (the last one of the workspace).</summary>
    internal bool IsPermanent;

    /// <summary>The edge it was made for by a pane that was added; later panes for the edge join it as tabs.</summary>
    internal DockEdge? StartEdge;

    internal DockGroupView? View;

    internal override bool IsShown => Panes.Count > 0 || IsPermanent;

    internal override bool Fills => IsDocuments && IsShown;

    internal override IEnumerable<DockGroupNode> Groups => [this];

    internal override Size MinimumExtent
    {
        get
        {
            return new Size(Math.Max(Selected?.MinWidth ?? 0, DockSurface.MinimumGroupSize), Math.Max(Selected?.MinHeight ?? 0, DockSurface.MinimumGroupSize));
        }
    }
}

internal static class DockTree
{
    internal static bool IsSideBySide(DockEdge edge) => edge is DockEdge.Left or DockEdge.Right;

    /// <summary>Puts <paramref name="node"/> at an edge of <paramref name="target"/>; returns the root, which may be new.</summary>
    internal static DockNode Insert(DockNode root, DockNode target, DockNode node, DockEdge edge, double size)
    {
        bool sideBySide = IsSideBySide(edge);
        bool before = edge is DockEdge.Left or DockEdge.Top;
        double extent = sideBySide ? target.Bounds.Width : target.Bounds.Height;
        bool shared = !target.Fills || node.Fills;
        if (extent <= 0)
        {
            extent = Math.Max(target.Length, size * 2);
        }

        // Beside documents a tool pane takes its own size; two nodes of the same kind share the space of the first one.
        double limit = Math.Max(DockSurface.MinimumGroupSize, (extent - DockSurface.SplitterSize) / 2);
        double length = shared || size <= 0 ? limit : Math.Min(size, Math.Max(limit, extent - 2 * DockSurface.MinimumGroupSize));
        node.Length = length;

        if (target.Parent is { } parent && parent.SideBySide == sideBySide)
        {
            if (shared)
            {
                target.Length = Math.Max(DockSurface.MinimumGroupSize, extent - length);
            }

            parent.Insert(parent.Children.IndexOf(target) + (before ? 0 : 1), node);
            return root;
        }

        if (target is DockSplitNode own && own.SideBySide == sideBySide)
        {
            own.Insert(before ? 0 : own.Children.Count, node);
            return root;
        }

        DockSplitNode split = new() { SideBySide = sideBySide, Length = target.Length, Bounds = target.Bounds };
        if (target.Parent is { } outer)
        {
            outer.Children[outer.Children.IndexOf(target)] = split;
            split.Parent = outer;
        }
        else
        {
            root = split;
        }

        target.Length = Math.Max(DockSurface.MinimumGroupSize, extent - length);
        split.Insert(0, target);
        split.Insert(before ? 0 : 1, node);
        return root;
    }

    /// <summary>Removes the groups that nothing needs any more, and the splits with one child. Null: nothing is left.</summary>
    internal static DockNode? Prune(DockNode node, Action<DockGroupNode> removed)
    {
        if (node is DockGroupNode group)
        {
            if (group.Panes.Count > 0 || group.Absent.Count > 0 || group.IsPermanent)
            {
                return group;
            }

            removed(group);
            return null;
        }

        DockSplitNode split = (DockSplitNode)node;
        for (int i = split.Children.Count - 1; i >= 0; i--)
        {
            DockNode child = split.Children[i];
            DockNode? kept = Prune(child, removed);
            if (kept is null)
            {
                split.Children.RemoveAt(i);
                continue;
            }

            kept.Parent = split;
            split.Children[i] = kept;
            if (kept is DockSplitNode inner && inner.SideBySide == split.SideBySide)
            {
                // Its children take its space, in their proportions.
                double sum = Math.Max(1, inner.Children.Sum(c => c.Length));
                split.Children.RemoveAt(i);
                for (int j = inner.Children.Count - 1; j >= 0; j--)
                {
                    inner.Children[j].Length = inner.Fills == split.Fills && inner.Fills ? inner.Children[j].Length : inner.Children[j].Length * inner.Length / sum;
                    split.Insert(i, inner.Children[j]);
                }
            }
        }

        if (split.Children.Count == 0)
        {
            return null;
        }

        if (split.Children.Count == 1)
        {
            DockNode only = split.Children[0];
            only.Length = split.Length;
            only.Parent = split.Parent;
            return only;
        }

        return split;
    }
}
