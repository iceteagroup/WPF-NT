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
    // WPF NT: what automation can do with a virtual list of cards and read from it (docs/MCP.md, "Actions", "Reading
    // data"): an explicit implementation, no new public members. Every record is a row (not only the window of cards that
    // exists); clicking a record scrolls it into view, which materializes its card, then clicks the card for real (ItemClick).
    public partial class ActionCardList : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionTable s_cardListActions = new(
            AutomationActionTable.Action<ActionCardList>("click_item", "A real click on a card's header (scrolled into view first; ItemClick, the card's Click).", [CardsAutomation.Item],
                (l, a) => l.AutomationCard(PlatformAutomation.Required(a, "item")).AutomationClickHeader()),
            AutomationActionTable.Action<ActionCardList>("click_action", "A real click on a command button of a card (scrolled into view first; the card's ActionClick).",
                [CardsAutomation.Item, PlatformAutomation.Parameter("action", typeof(object), "The command: its index, its name or its text.")],
                (l, a) => l.AutomationCard(PlatformAutomation.Required(a, "item")).AutomationClickAction(PlatformAutomation.Required(a, "action"))),
            AutomationActionTable.Action<ActionCardList>("scroll_to", "Scrolls a card into view.", [CardsAutomation.Item], (l, a) =>
            {
                l.AutomationCard(PlatformAutomation.Required(a, "item"));
                return new Dictionary<string, object?> { ["scroll"] = l.ScrollValue };
            }));

        private static readonly string[] s_cardListColumns = ["Title", "Description", "Meta", "Badge"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_cardListActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_cardListActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            List<object> records = Records();
            return PlatformAutomation.RowsPage(records, offset, limit, options, s_cardListColumns, RecordRow,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = "cards",
                    ["columns"] = CardsAutomation.Columns(
                        ("Title", "the card's title (DisplayMembers.Title)"),
                        ("Description", "its description"),
                        ("Meta", "its metadata line"),
                        ("Badge", "its badge")),
                    ["materialized"] = cards.Count == 0 ? null : new Dictionary<string, object?> { ["first"] = windowStart, ["count"] = cards.Count },
                    ["note"] = "the list is virtual: click_item and click_action scroll a record into view, which creates its card",
                });
        }

        private List<object> Records() => boundList is null ? [] : [.. boundList.Cast<object>()];

        // The texts a record's card shows (MapCard's members).
        private object?[] RecordRow(object record)
        {
            System.ComponentModel.PropertyDescriptorCollection properties = System.Windows.Controls.Modern.DataMembers.Of(record);
            string Read(string member, string conventional)
            {
                object? value = properties.Find(string.IsNullOrEmpty(member) ? conventional : member, true)?.GetValue(record);
                return value is null || value == DBNull.Value ? "" : Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
            }

            return [Read(DisplayMembers.Title, "Title"), Read(DisplayMembers.Description, "Description"), Read(DisplayMembers.Meta, "Meta"), Read(DisplayMembers.Badge, "Badge")];
        }

        /// <summary>The card of a record (by index or title), scrolled into view and materialized.</summary>
        private ActionCard AutomationCard(object what)
        {
            List<object> records = Records();
            int index = PlatformAutomation.IndexIn(records, what, r => (string?)RecordRow(r)[0], "card");
            if (!IsEnabled)
            {
                throw new AutomationException("the list is disabled");
            }

            UpdateLayout();
            EnsureLayout();
            EnsureVisible(new Rect(0, index * Stride, 1, ItemHeight));
            RequestRange();
            UpdateLayout();
            if (GetCard(index) is null)
            {
                // The viewport is larger than the window: start the window at the record.
                ProcessRange(index);
                UpdateLayout();
            }

            return GetCard(index) ?? throw new AutomationException($"the card {index} could not be shown (is the list shown?)");
        }
    }
}
