// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with an org chart and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The chart is a tree read as flat rows, as a TreeView's (Path, Text,
    // Level, Children, Expanded, Selected); nodes by the path of child indexes from the roots (0/1/2), by texts
    // (Maya Chen/Eli Morgan), or by Id. select and the expand actions do what Enter and +/- do; click_node is a real click
    // on the node's card (NodeClick, NodeDoubleClick), its branch expanded and scrolled into view first.
    public partial class OrgChart : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_orgPath = PlatformAutomation.Parameter("path", typeof(string), "The node: the path of child indexes from the roots (0/1), texts (Maya Chen/Eli Morgan), or its Id.");
        private static readonly AutomationActionParameter s_orgOptionalPath = PlatformAutomation.Parameter("path", typeof(string), "The node (none: every node).", required: false);

        private static readonly AutomationActionTable s_orgActions = new(
            AutomationActionTable.Action<OrgChart>("select", "Selects a node, as Enter does (its branch expanded, scrolled into view; NodeClick).", [s_orgPath], (c, a) =>
            {
                OrgNode node = c.AutomationReveal(PlatformAutomation.RequiredText(a, "path"));
                c._selected = node;
                c._focus = node;
                c.InvalidateVisual();
                c.OnNodeClick(new OrgNodeEventArgs(node));
                return new Dictionary<string, object?> { ["selected"] = c.PathOf(node), ["text"] = node.Text };
            }),
            AutomationActionTable.Action<OrgChart>("click_node", "A real click (or double click) on a node's card, its branch expanded and scrolled into view first (NodeClick, NodeDoubleClick).",
                [s_orgPath, CardsAutomation.Double], (c, a) =>
            {
                if (!c.IsEnabled)
                {
                    throw new AutomationException("the chart is disabled");
                }

                OrgNode node = c.AutomationReveal(PlatformAutomation.RequiredText(a, "path"));
                Rect bounds = c.GetNodeBounds(node);
                bounds.Intersect(new Rect(c.RenderSize));
                return bounds.IsEmpty
                    ? throw new AutomationException($"the node '{node.Text}' is not on screen (is the chart shown?)")
                    : PlatformAutomation.ClickAt(c, bounds, PlatformAutomation.Bool(a, "double", false), $"the node '{node.Text}'");
            }),
            AutomationActionTable.Action<OrgChart>("expand", "Expands a node's branch (none: every branch; ExpandChanged).", [s_orgOptionalPath], (c, a) => c.AutomationExpand(PlatformAutomation.TextArgument(a, "path"), true)),
            AutomationActionTable.Action<OrgChart>("collapse", "Collapses a node's branch (none: every branch; ExpandChanged).", [s_orgOptionalPath], (c, a) => c.AutomationExpand(PlatformAutomation.TextArgument(a, "path"), false)),
            AutomationActionTable.Action<OrgChart>("ensure_visible", "Expands a node's parents and scrolls it into view.", [s_orgPath], (c, a) =>
            {
                OrgNode node = c.AutomationReveal(PlatformAutomation.RequiredText(a, "path"));
                return new Dictionary<string, object?> { ["node"] = c.PathOf(node) };
            }),
            AutomationActionTable.Action<OrgChart>("move_node", "Gives a node a new parent, as dragging it onto that node does (NodeMoving, NodeMoved; needs AllowDragReparent).",
                [s_orgPath, PlatformAutomation.Parameter("parent", typeof(string), "The new parent (a path, texts or an Id); empty or none: make it a root.", required: false)], (c, a) =>
            {
                if (!c.AllowDragReparent)
                {
                    throw new AutomationException("the chart does not let the user move nodes (AllowDragReparent is false)");
                }

                OrgNode node = c.AutomationFind(PlatformAutomation.RequiredText(a, "path"));
                string? target = PlatformAutomation.TextArgument(a, "parent");
                OrgNode? parent = string.IsNullOrEmpty(target) ? null : c.AutomationFind(target);
                bool moved;
                try
                {
                    c.userMove = true;
                    moved = c.MoveNode(node, parent);
                }
                finally
                {
                    c.userMove = false;
                }

                return new Dictionary<string, object?>
                {
                    ["moved"] = moved,
                    ["node"] = c.PathOf(node),
                    ["parent"] = c.ParentOf(node)?.Text,
                    ["reason"] = moved ? null : "refused: the node already has that parent, the move would make a cycle, or a NodeMoving handler cancelled it",
                };
            }));

        private static readonly string[] s_orgColumns = ["Path", "Text", "SubText", "Id", "Level", "Children", "Expanded", "Shown", "Selected"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_orgActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_orgActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            EnsureLayout();
            var rows = new List<(OrgNode Node, string Path, int Level, int Children)>();
            Flatten(null, "", 0, rows, new HashSet<OrgNode>());
            return PlatformAutomation.RowsPage(rows, offset, limit, options, s_orgColumns,
                r => [r.Path, r.Node.Text, r.Node.SubText, r.Node.Id, r.Level, r.Children, r.Children > 0 && IsExpanded(r.Node), _boxByNode.ContainsKey(r.Node), ReferenceEquals(r.Node, _selected)],
                details: new Dictionary<string, object?>
                {
                    ["kind"] = "org_chart",
                    ["columns"] = CardsAutomation.Columns(
                        ("Path", "the child indexes from the roots (what the actions take)"), ("Text", "the person"), ("SubText", "their role"),
                        ("Id", "the node's Id (ParentId links it to its parent)"), ("Level", "the depth, roots 0"), ("Children", "how many reports"),
                        ("Expanded", "whether its reports are shown"), ("Shown", "whether its card is shown (its parents are expanded)"),
                        ("Selected", "the selected node")),
                    ["selected_path"] = _selected is null ? null : PathOf(_selected),
                    ["layout"] = ChartLayout.ToString(),
                    ["allow_drag_reparent"] = AllowDragReparent,
                });
        }

        // ---------------------------------------------------------------------------------------------------------
        // The tree
        // ---------------------------------------------------------------------------------------------------------

        private List<OrgNode> ChildrenOf(OrgNode? parent) => [.. Nodes.Where(n => ReferenceEquals(ParentOf(n), parent))];

        private void Flatten(OrgNode? parent, string prefix, int level, List<(OrgNode, string, int, int)> rows, HashSet<OrgNode> seen)
        {
            List<OrgNode> children = ChildrenOf(parent);
            for (int i = 0; i < children.Count; i++)
            {
                OrgNode node = children[i];
                if (!seen.Add(node))
                {
                    continue;
                }

                string path = prefix + i.ToString(CultureInfo.InvariantCulture);
                List<OrgNode> below = ChildrenOf(node);
                rows.Add((node, path, level, below.Count));
                Flatten(node, path + "/", level + 1, rows, seen);
            }
        }

        private string PathOf(OrgNode node)
        {
            var parts = new List<string>();
            var seen = new HashSet<OrgNode>();
            for (OrgNode? current = node; current is not null && seen.Add(current); current = ParentOf(current))
            {
                parts.Insert(0, ChildrenOf(ParentOf(current)).IndexOf(current).ToString(CultureInfo.InvariantCulture));
            }

            return string.Join("/", parts);
        }

        /// <summary>A node by path of indexes, path of texts, or Id.</summary>
        private OrgNode AutomationFind(string what)
        {
            if (!what.Contains('/') && Nodes.FirstOrDefault(n => n.Id == what) is { } byId)
            {
                return byId;
            }

            OrgNode? node = null;
            foreach (string part in what.Split('/'))
            {
                List<OrgNode> level = ChildrenOf(node);
                if (level.Count == 0)
                {
                    throw new AutomationException(node is null ? "the chart has no nodes" : $"the node '{node.Text}' has no reports (no '{part}' below it)");
                }

                node = level[PlatformAutomation.IndexIn(level, part, n => n.Text, "node")];
            }

            return node ?? throw new AutomationException("no node was named");
        }

        /// <summary>A node with its parents expanded (as the user expands them), scrolled into view.</summary>
        private OrgNode AutomationReveal(string what)
        {
            OrgNode node = AutomationFind(what);
            var parents = new List<OrgNode>();
            for (OrgNode? parent = ParentOf(node); parent is not null && !parents.Contains(parent); parent = ParentOf(parent))
            {
                parents.Insert(0, parent);
            }

            foreach (OrgNode parent in parents)
            {
                SetExpanded(parent, true);
            }

            UpdateLayout();
            EnsureLayout();
            if (_boxByNode.TryGetValue(node, out Box? box))
            {
                FocusNode(box);
            }

            UpdateLayout();
            return node;
        }

        private Dictionary<string, object?> AutomationExpand(string? what, bool expand)
        {
            if (what is null)
            {
                foreach (OrgNode node in Nodes.Where(n => ChildrenOf(n).Count > 0).ToList())
                {
                    SetExpanded(node, expand);
                }

                return new Dictionary<string, object?> { ["expanded"] = expand, ["nodes"] = "all" };
            }

            OrgNode target = AutomationFind(what);
            if (ChildrenOf(target).Count == 0)
            {
                throw new AutomationException($"the node '{target.Text}' has no reports to {(expand ? "expand" : "collapse")}");
            }

            SetExpanded(target, expand);
            return new Dictionary<string, object?> { ["node"] = PathOf(target), ["expanded"] = IsExpanded(target) };
        }
    }
}
