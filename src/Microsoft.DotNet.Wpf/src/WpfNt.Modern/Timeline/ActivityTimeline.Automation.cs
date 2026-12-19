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
    // WPF NT: what automation can do with an activity timeline and read from it (docs/MCP.md, "Actions", "Reading data"):
    // an explicit implementation, no new public members. The rows are the entries shown (at most MaxItems); an entry and
    // the "Load more" button are clicked for real, at the centre of the rectangles the timeline lays them out in.
    public partial class ActivityTimeline : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionTable s_timelineActions = new(
            AutomationActionTable.Action<ActivityTimeline>("click_item", "A real click on an entry's header, scrolled into view first (ItemClick).", [CardsAutomation.Item], (t, a) =>
            {
                TimelineItem item = t.AutomationItem(PlatformAutomation.Required(a, "item"));
                return CardsAutomation.ClickPart(t, item, $"the entry '{item.Title}'");
            }),
            AutomationActionTable.Action<ActivityTimeline>("load_more", "A real click on the \"Load more\" button (LoadMore).", [], (t, _) =>
            {
                if (!t.HasMoreItems)
                {
                    throw new AutomationException("the timeline has no \"Load more\" button (HasMoreItems is false)");
                }

                return CardsAutomation.ClickPart(t, s_loadMoreKey, "the \"Load more\" button");
            }),
            AutomationActionTable.Action<ActivityTimeline>("scroll_to", "Scrolls an entry into view.", [CardsAutomation.Item], (t, a) =>
            {
                TimelineItem item = t.AutomationItem(PlatformAutomation.Required(a, "item"));
                if (t.FindPart(item) is { } part)
                {
                    t.EnsureVisible(part.Bounds);
                }

                return new Dictionary<string, object?> { ["scroll"] = t.ScrollValue };
            }));

        private static readonly string[] s_timelineColumns = ["Time", "Title", "Description", "Group", "Tone", "Tag"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_timelineActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_timelineActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            EnsureLayout();
            var rows = new List<(RowView Row, string Group)>();
            string group = "";
            foreach (RowView row in _rows)
            {
                if (!string.IsNullOrEmpty(row.Heading))
                {
                    group = row.Heading;
                }

                rows.Add((row, group));
            }

            return PlatformAutomation.RowsPage(rows, offset, limit, options, s_timelineColumns,
                r => [r.Row.Time, r.Row.Item.Title, r.Row.Item.Description, r.Group, r.Row.Item.Tone.ToString(), PlatformAutomation.Text(r.Row.Item.Tag)],
                r => [r.Row.Item.Time, r.Row.Item.Title, r.Row.Item.Description, r.Group, r.Row.Item.Tone.ToString(), r.Row.Item.Tag],
                new Dictionary<string, object?>
                {
                    ["kind"] = "timeline",
                    ["columns"] = CardsAutomation.Columns(
                        ("Time", "the time as shown (TimeFormat; the date and time among the underlying values)"),
                        ("Title", "the entry's title"), ("Description", "its description"),
                        ("Group", "the day heading it is under (Grouping)"), ("Tone", "its tone"), ("Tag", "its tag")),
                    ["items"] = Items.Count,
                    ["shown"] = _rows.Count,
                    ["has_more"] = HasMoreItems,
                    ["note"] = HasMoreItems ? "load_more asks the application for more entries (LoadMore)" : null,
                });
        }

        private TimelineItem AutomationItem(object what)
        {
            EnsureLayout();
            List<TimelineItem> shown = [.. _rows.Select(r => r.Item)];
            return shown[PlatformAutomation.IndexIn(shown, what, i => i.Title, "entry")];
        }
    }
}
