// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls
{
    // UI Automation of the Planning views: their drawn items as ModernPartAutomationPeer children.

    public partial class KanbanBoard
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new PlanningAutomationPeer(this, AutomationControlType.Group, AutomationParts, () => (_hScroll, null));

        // Columns are lists of cards (invoked: CardClick); a "+ N more" button shows the hidden cards.
        private IEnumerable<AutomationPart> AutomationParts(AutomationPeer peer)
        {
            EnsureLayout();
            foreach (Lane lane in _lanes)
            {
                Lane l = lane;
                var cards = new List<AutomationPart>();
                foreach (Card card in lane.Cards)
                {
                    Card c = card;
                    cards.Add(new AutomationPart(card.Record, AutomationControlType.ListItem, card.Title)
                    {
                        HelpText = string.Join(" · ", new[] { card.Tag, card.Meta }.Where(s => !string.IsNullOrEmpty(s))),
                        ItemStatus = card.Avatar,
                        Bounds = CardBounds(l, c),
                        Enabled = IsEnabled,
                        Invoke = () => OnCardClick(new KanbanCardEventArgs(c.Record, l.Column)),
                        Range = card.Progress is double progress ? (0, 100, progress) : null,
                    });
                }

                if (!lane.MoreButton.IsEmpty)
                {
                    cards.Add(new AutomationPart((lane.Column, "more"), AutomationControlType.Button, "+" + lane.More.ToString(CultureInfo.CurrentCulture))
                    {
                        Bounds = lane.MoreButton,
                        Enabled = IsEnabled,
                        Invoke = () =>
                        {
                            expanded.Add(l.Column);
                            InvalidateBoard();
                        },
                    });
                }

                string limit = lane.Column.WipLimit > 0 ? "/" + lane.Column.WipLimit.ToString(CultureInfo.CurrentCulture) : string.Empty;
                yield return new AutomationPart(lane.Column, AutomationControlType.List, lane.Column.Text)
                {
                    ItemStatus = lane.Count.ToString(CultureInfo.CurrentCulture) + limit,
                    Bounds = lane.Bounds,
                    Children = cards,
                };
            }
        }
    }

    public partial class OrgChart
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new PlanningAutomationPeer(this, AutomationControlType.Tree, AutomationParts, () => (_hScroll, _vScroll));

        // A tree of nodes: expandable branches (ExpandCollapse), invoked nodes raise NodeClick.
        private IEnumerable<AutomationPart> AutomationParts(AutomationPeer peer)
        {
            EnsureLayout();
            return _boxes.Where(b => b.Parent is null).Select(Describe).ToList();
        }

        private AutomationPart Describe(Box box)
        {
            OrgNode node = box.Node;
            return new AutomationPart(node, AutomationControlType.TreeItem, node.Text)
            {
                HelpText = node.SubText,
                Bounds = ToClient(box.Bounds),
                Enabled = IsEnabled,
                Invoke = () => OnNodeClick(new OrgNodeEventArgs(node)),
                ExpandState = () => box.ChildCount == 0 ? ExpandCollapseState.LeafNode : IsExpanded(node) ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
                SetExpanded = expanded => SetExpanded(node, expanded),
                Focus = () =>
                {
                    Focus();
                    _focus = node;
                    _focusOnExpand = false;
                    InvalidateVisual();
                },
                HasKeyboardFocus = IsKeyboardFocused && ReferenceEquals(_focus, node) && !_focusOnExpand,
                Children = box.Children.Select(Describe).ToList(),
            };
        }
    }

    public partial class GanttView
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new PlanningAutomationPeer(this, AutomationControlType.Tree, AutomationParts, () => (_hScroll, _vScroll), selection: true);

        // A tree of tasks (summary tasks expand and collapse); the active task is selected; invoked tasks raise TaskClick.
        private IEnumerable<AutomationPart> AutomationParts(AutomationPeer peer)
        {
            EnsureRows();
            var roots = new List<AutomationPart>();
            int i = 0;
            List<AutomationPart> Level(int depth)
            {
                var children = new List<AutomationPart>();
                while (i < _rows.Count && _rows[i].Depth >= depth)
                {
                    Row row = _rows[i++];
                    List<AutomationPart> sub = i < _rows.Count && _rows[i].Depth > row.Depth ? Level(row.Depth + 1) : null;
                    children.Add(Describe(row, sub, peer));
                }

                return children;
            }

            roots.AddRange(Level(0));
            return roots;
        }

        private AutomationPart Describe(Row row, List<AutomationPart> children, AutomationPeer peer)
        {
            GanttTask task = row.Task;
            Rect label = new(0, RowTop(row.Index), ListWidth, RowHeight);
            string dates = task.Milestone
                ? task.Start.ToString("d", CultureInfo.CurrentCulture)
                : task.Start.ToString("d", CultureInfo.CurrentCulture) + " – " + task.End.ToString("d", CultureInfo.CurrentCulture);
            return new AutomationPart(task, AutomationControlType.TreeItem, task.Text)
            {
                Value = dates,
                Range = task.Milestone ? null : (0, 100, task.Progress),
                Bounds = Rect.Union(label, BarBounds(row)),
                Enabled = IsEnabled,
                Invoke = () => OnTaskClick(new GanttTaskEventArgs(task)),
                IsSelected = () => task.Id == _activeId,
                Select = selected =>
                {
                    if (selected)
                    {
                        _activeId = task.Id;
                        InvalidateVisual();
                    }
                },
                SelectionContainer = peer,
                ExpandState = () => !row.HasChildren ? ExpandCollapseState.LeafNode : row.Expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
                SetExpanded = expanded => SetExpanded(task, expanded),
                Children = children,
            };
        }
    }

    public partial class SchedulerView
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new PlanningAutomationPeer(this, AutomationControlType.Calendar, AutomationParts, () => (null, null));

        // The toolbar (previous, today, next, the view modes) and the drawn appointments (invoked: AppointmentClick).
        private IEnumerable<AutomationPart> AutomationParts(AutomationPeer peer)
        {
            EnsureLayout();
            var parts = new List<AutomationPart>();
            foreach (ToolButton button in _buttons)
            {
                string action = button.Action;
                bool isMode = Enum.TryParse(action, out SchedulerViewMode mode);
                string name = action switch { "previous" => "Previous", "next" => "Next", _ => button.Text };
                parts.Add(new AutomationPart(action, AutomationControlType.Button, name)
                {
                    Bounds = button.Bounds,
                    Enabled = IsEnabled,
                    Invoke = () => ProcessNavigate(action),
                    ToggleState = isMode ? () => View == mode ? ToggleState.On : ToggleState.Off : null,
                    Toggle = isMode ? () => ProcessNavigate(action) : null,
                });
            }

            var seen = new HashSet<SchedulerAppointmentEventArgs>();
            foreach (Box box in _boxes)
            {
                SchedulerAppointmentEventArgs item = box.Occurrence;
                if (!seen.Add(item))
                {
                    continue;
                }

                string when = item.Start.ToString("g", CultureInfo.CurrentCulture) + " – " + item.End.ToString("t", CultureInfo.CurrentCulture);
                parts.Add(new AutomationPart((item.Appointment, item.Start), AutomationControlType.ListItem, item.Appointment.Text)
                {
                    HelpText = when,
                    Bounds = ToClient(box.Bounds),
                    Enabled = IsEnabled,
                    Invoke = () => OnAppointmentClick(item),
                });
            }

            return parts;
        }
    }

    public partial class MapView
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new PlanningAutomationPeer(this, AutomationControlType.Pane, AutomationParts, () => (null, null));

        // Markers and clusters (a cluster zooms in when invoked).
        private IEnumerable<AutomationPart> AutomationParts(AutomationPeer peer)
        {
            _groups = BuildGroups();
            foreach (Group group in _groups)
            {
                Group g = group;
                string name = group.Markers.Count == 1
                    ? group.Markers[0].Text
                    : string.Format(CultureInfo.CurrentCulture, ControlText.Get("MapViewDefaultClusterText", null), group.Markers.Count);
                yield return new AutomationPart(group.Markers[0], AutomationControlType.Button, name)
                {
                    Bounds = group.Bounds,
                    Enabled = IsEnabled,
                    Invoke = () => ActivateGroup(g),
                };
            }
        }
    }
}

namespace System.Windows.Automation.Peers
{
    /// <summary>
    /// The peer of the Planning views (KanbanBoard, OrgChart, GanttView, SchedulerView, MapView): their drawn items
    /// as parts and the Scroll pattern over their scroll bars.
    /// </summary>
    public sealed class PlanningAutomationPeer : ModernAutomationPeer
    {
        private readonly Func<AutomationPeer, IEnumerable<AutomationPart>> _parts;
        private readonly Func<(PlanningScrollBar Horizontal, PlanningScrollBar Vertical)> _scrollBars;
        private readonly bool _selection;

        internal PlanningAutomationPeer(FrameworkElement owner, AutomationControlType type, Func<AutomationPeer, IEnumerable<AutomationPart>> parts, Func<(PlanningScrollBar, PlanningScrollBar)> scrollBars, bool selection = false)
            : base(owner, type)
        {
            _parts = parts;
            _scrollBars = scrollBars;
            _selection = selection;
        }

        internal override string DefaultName => Owner switch
        {
            MapView map => ControlText.Get("MapViewDefaultMapAccessibleText", map.MapAccessibleText),
            _ => null,
        };

        internal override (bool Multiple, bool Required)? Selection => _selection ? (false, false) : null;

        internal override IEnumerable<AutomationPart> GetParts() => _parts(this);

        internal override IScrollProvider ScrollProvider
        {
            get
            {
                (PlanningScrollBar h, PlanningScrollBar v) = _scrollBars();
                return h is null && v is null ? null : new PlanningScroll(h, v);
            }
        }

        private sealed class PlanningScroll : IScrollProvider
        {
            private readonly PlanningScrollBar _h;
            private readonly PlanningScrollBar _v;

            internal PlanningScroll(PlanningScrollBar h, PlanningScrollBar v)
            {
                _h = h;
                _v = v;
            }

            private static double Percent(PlanningScrollBar bar) => bar is { MaxValue: > 0 } ? Math.Clamp(bar.Value / bar.MaxValue * 100, 0, 100) : ScrollPatternIdentifiers.NoScroll;

            private static double ViewSize(PlanningScrollBar bar) => bar is { MaxValue: > 0, Content: > 0 } ? Math.Clamp(bar.Viewport / bar.Content * 100, 0, 100) : 100;

            public double HorizontalScrollPercent => Percent(_h);

            public double VerticalScrollPercent => Percent(_v);

            public double HorizontalViewSize => ViewSize(_h);

            public double VerticalViewSize => ViewSize(_v);

            public bool HorizontallyScrollable => _h is { MaxValue: > 0 };

            public bool VerticallyScrollable => _v is { MaxValue: > 0 };

            private static void Step(PlanningScrollBar bar, ScrollAmount amount)
            {
                if (amount == ScrollAmount.NoAmount)
                {
                    return;
                }

                if (bar is not { MaxValue: > 0 })
                {
                    throw new InvalidOperationException("The control does not scroll in that direction.");
                }

                bar.Value = Math.Clamp(bar.Value + amount switch
                {
                    ScrollAmount.LargeDecrement => -bar.Viewport,
                    ScrollAmount.LargeIncrement => bar.Viewport,
                    ScrollAmount.SmallDecrement => -bar.SmallChange,
                    ScrollAmount.SmallIncrement => bar.SmallChange,
                    _ => 0,
                }, 0, bar.MaxValue);
            }

            public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
            {
                Step(_h, horizontalAmount);
                Step(_v, verticalAmount);
            }

            private static void Set(PlanningScrollBar bar, double percent)
            {
                if (percent == ScrollPatternIdentifiers.NoScroll)
                {
                    return;
                }

                if (percent is < 0 or > 100)
                {
                    throw new ArgumentOutOfRangeException(nameof(percent));
                }

                if (bar is not { MaxValue: > 0 })
                {
                    throw new InvalidOperationException("The control does not scroll in that direction.");
                }

                bar.Value = bar.MaxValue * percent / 100;
            }

            public void SetScrollPercent(double horizontalPercent, double verticalPercent)
            {
                Set(_h, horizontalPercent);
                Set(_v, verticalPercent);
            }
        }
    }
}
