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
    // WPF NT: what automation can do with a kanban board and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The rows are the cards, lane by lane in display order. A card is
    // clicked for real at the centre of the rectangle the board lays it out in (CardClick, CardDoubleClick); a move is the
    // drop of a drag (and of the keyboard's Ctrl+arrows): MoveCard with CardMoving, WipLimitExceeded and CardMoved.
    public partial class KanbanBoard : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_kanbanCard = PlatformAutomation.Parameter("card", typeof(object), "The card: its row index in the data, or its title.");
        private static readonly AutomationActionParameter s_kanbanColumn = PlatformAutomation.Parameter("column", typeof(object), "The column: its index, its text or its value.");

        private static readonly AutomationActionTable s_kanbanActions = new(
            AutomationActionTable.Action<KanbanBoard>("click_card", "A real click (or double click) on a card, scrolled into view first (CardClick, CardDoubleClick).",
                [s_kanbanCard, CardsAutomation.Double], (b, a) => b.AutomationClickCard(PlatformAutomation.Required(a, "card"), PlatformAutomation.Bool(a, "double", false))),
            AutomationActionTable.Action<KanbanBoard>("move_card", "Moves a card to a column (at a position), as a drag and drop does (CardMoving, WipLimitExceeded, CardMoved).",
                [s_kanbanCard, s_kanbanColumn, PlatformAutomation.Parameter("index", typeof(int), "The position in the column (default: the end).", required: false)],
                (b, a) => b.AutomationMove(a)),
            AutomationActionTable.Action<KanbanBoard>("show_more", "A real click on a column's \"+ N more\" button, which shows all its cards.", [s_kanbanColumn],
                (b, a) => b.AutomationShowMore(PlatformAutomation.Required(a, "column"))),
            AutomationActionTable.Action<KanbanBoard>("scroll_to", "Scrolls a card into view (its lane and the board).", [s_kanbanCard], (b, a) =>
            {
                (object record, KanbanColumn column) = b.AutomationReveal(PlatformAutomation.Required(a, "card"));
                return new Dictionary<string, object?> { ["card"] = b.TitleOf(record), ["column"] = column.Text };
            }));

        private static readonly string[] s_kanbanColumns = ["Column", "Position", "Title", "Tag", "Meta", "Avatar", "Progress", "Shown"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_kanbanActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_kanbanActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            EnsureLayout();
            List<(KanbanColumn Column, int Position, object Record)> cards = AutomationCards();
            Dictionary<KanbanColumn, List<object>> groups = SafeGroups();
            return PlatformAutomation.RowsPage(cards, offset, limit, options, s_kanbanColumns,
                c => [c.Column.Text, c.Position, TitleOf(c.Record), Text(c.Record, TagMember), Text(c.Record, MetaMember), Text(c.Record, AvatarMember), Progress(c.Record), IsShown(c.Record)],
                c => [c.Column.Value, c.Position, Value(c.Record, TitleMember), Value(c.Record, TagMember), Value(c.Record, MetaMember), Value(c.Record, AvatarMember), Value(c.Record, ProgressMember), IsShown(c.Record)],
                new Dictionary<string, object?>
                {
                    ["kind"] = "kanban",
                    ["columns"] = CardsAutomation.Columns(
                        ("Column", "the text of the card's column (its value among the underlying values)"),
                        ("Position", "the card's position in its column, from 0"),
                        ("Title", "TitleMember"), ("Tag", "TagMember"), ("Meta", "MetaMember"), ("Avatar", "AvatarMember (shown as initials)"),
                        ("Progress", "ProgressMember, 0 to 100"),
                        ("Shown", "false for a card behind its column's \"+ N more\" button (show_more)")),
                    ["lanes"] = Columns.Select((c, i) => (object)new Dictionary<string, object?>
                    {
                        ["index"] = i,
                        ["text"] = c.Text,
                        ["value"] = c.Value,
                        ["count"] = groups.TryGetValue(c, out List<object>? list) ? list.Count : 0,
                        ["wip_limit"] = c.WipLimit > 0 ? c.WipLimit : null,
                        ["allow_drop"] = c.AllowDrop,
                        ["hidden"] = _lanes.FirstOrDefault(l => l.Column == c)?.More ?? 0,
                    }).ToArray(),
                    ["focused"] = _focusRecord is null ? null : TitleOf(_focusRecord),
                    ["allow_drag"] = AllowDrag,
                    ["allow_reorder"] = AllowReorder,
                });
        }

        // ---------------------------------------------------------------------------------------------------------
        // Cards
        // ---------------------------------------------------------------------------------------------------------

        private Dictionary<KanbanColumn, List<object>> SafeGroups()
        {
            try
            {
                return GroupRecords();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or InvalidCastException)
            {
                throw new AutomationException("the board cannot show its data: " + ex.Message);
            }
        }

        /// <summary>The cards in display order: the columns in order, each column's cards in order.</summary>
        private List<(KanbanColumn Column, int Position, object Record)> AutomationCards()
        {
            Dictionary<KanbanColumn, List<object>> groups = SafeGroups();
            var cards = new List<(KanbanColumn, int, object)>();
            foreach (KanbanColumn column in Columns)
            {
                if (groups.TryGetValue(column, out List<object>? records))
                {
                    cards.AddRange(records.Select((r, i) => (column, i, r)));
                }
            }

            return cards;
        }

        private string TitleOf(object record) => Text(record, TitleMember);

        private string Text(object record, string member) => Convert.ToString(Value(record, member), CultureInfo.CurrentCulture) ?? "";

        private object? Value(object record, string member)
        {
            try
            {
                return Read(record, member);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private double? Progress(object record) => Value(record, ProgressMember) is { } value && double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && double.IsFinite(p)
            ? Math.Clamp(p, 0, 100)
            : null;

        private bool IsShown(object record) => FindCard(record).Card is not null;

        private (object Record, KanbanColumn Column) AutomationFind(object what)
        {
            List<(KanbanColumn Column, int Position, object Record)> cards = AutomationCards();
            int index = PlatformAutomation.IndexIn(cards, what, c => TitleOf(c.Record), "card");
            return (cards[index].Record, cards[index].Column);
        }

        private KanbanColumn AutomationColumn(object what)
        {
            List<KanbanColumn> columns = [.. Columns];
            int byValue = columns.FindIndex(c => c.Value is { Length: > 0 } v && v.Equals(PlatformAutomation.Text(what), StringComparison.OrdinalIgnoreCase));
            return columns[byValue >= 0 ? byValue : PlatformAutomation.IndexIn(columns, what, c => c.Text, "column")];
        }

        /// <summary>Shows a card (its column expanded when it is behind "+ N more") and scrolls it into view.</summary>
        private (object Record, KanbanColumn Column) AutomationReveal(object what)
        {
            (object record, KanbanColumn column) = AutomationFind(what);
            UpdateLayout();
            EnsureLayout();
            if (FindCard(record).Card is null)
            {
                // Behind the "+ N more" button: show the whole column, as that button does.
                expanded.Add(column);
                InvalidateBoard();
                UpdateLayout();
                EnsureLayout();
            }

            EnsureCardVisible(record);
            ArrangeLanes(RenderSize);
            InvalidateVisual();
            UpdateLayout();
            return (record, column);
        }

        private Dictionary<string, object?> AutomationClickCard(object what, bool twice)
        {
            if (!IsEnabled)
            {
                throw new AutomationException("the board is disabled");
            }

            (object record, KanbanColumn column) = AutomationReveal(what);
            string title = TitleOf(record);
            Rect bounds = GetCardBounds(record);
            (Lane? lane, _) = FindCard(record);
            if (lane is not null)
            {
                bounds.Intersect(lane.Body);
            }

            if (bounds.IsEmpty)
            {
                throw new AutomationException($"the card '{title}' is not on screen (is the board shown?)");
            }

            Dictionary<string, object?> result = PlatformAutomation.ClickAt(this, bounds, twice, $"the card '{title}'");
            result["column"] = column.Text;
            return result;
        }

        private Dictionary<string, object?> AutomationMove(IReadOnlyDictionary<string, object?> arguments)
        {
            if (!AllowDrag)
            {
                throw new AutomationException("the board does not let the user move cards (AllowDrag is false)");
            }

            (object record, KanbanColumn from) = AutomationFind(PlatformAutomation.Required(arguments, "card"));
            KanbanColumn to = AutomationColumn(PlatformAutomation.Required(arguments, "column"));
            int index = arguments.TryGetValue("index", out object? given) && given is not null ? PlatformAutomation.Int(arguments, "index") : -1;
            int count = SafeGroups().TryGetValue(to, out List<object>? lane) ? lane.Count(r => !ReferenceEquals(r, record)) : 0;
            if (index < -1 || index > count)
            {
                throw new AutomationException($"the position {index} is out of range (0..{count} in '{to.Text}')");
            }

            bool moved = MoveCard(record, to, index);
            EnsureLayout();
            if (moved)
            {
                EnsureCardVisible(record);
                InvalidateVisual();
            }

            int position = SafeGroups().TryGetValue(FindColumn(record) ?? to, out List<object>? now) ? now.IndexOf(record) : -1;
            return new Dictionary<string, object?>
            {
                ["moved"] = moved,
                ["card"] = TitleOf(record),
                ["from"] = from.Text,
                ["column"] = (FindColumn(record) ?? from).Text,
                ["position"] = position,
                ["reason"] = moved ? null : "refused: the column does not accept drops, its WIP limit is reached, reordering is off, or a CardMoving handler cancelled it",
            };
        }

        private Dictionary<string, object?> AutomationShowMore(object what)
        {
            KanbanColumn column = AutomationColumn(what);
            UpdateLayout();
            Rect more = GetMoreButtonBounds(column);
            if (more.IsEmpty)
            {
                throw new AutomationException($"the column '{column.Text}' shows all its cards (no \"+ N more\" button)");
            }

            Dictionary<string, object?> result = PlatformAutomation.ClickAt(this, more, what: $"the \"more\" button of '{column.Text}'");
            result["column"] = column.Text;
            return result;
        }
    }
}
