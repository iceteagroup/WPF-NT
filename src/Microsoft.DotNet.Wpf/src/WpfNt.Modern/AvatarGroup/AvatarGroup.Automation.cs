// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a group of avatars and read from it (docs/MCP.md, "Actions", "Reading data"): an
    // explicit implementation, no new public members. The rows are every item (those behind the "+N" portrait too); a
    // portrait is clicked for real on the part of it the next one does not cover (ItemClick), the "+N" portrait too
    // (OverflowClick).
    public partial class AvatarGroup : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionTable s_avatarGroupActions = new(
            AutomationActionTable.Action<AvatarGroup>("click_item", "A real click on a visible portrait (ItemClick).", [CardsAutomation.Item], (g, a) =>
            {
                List<AvatarItem> items = [.. g.Items];
                int index = PlatformAutomation.IndexIn(items, PlatformAutomation.Required(a, "item"), ItemText, "avatar");
                if (index >= g.MaxVisible || !g._portraits.TryGetValue(items[index], out Avatar? portrait))
                {
                    throw new AutomationException($"the avatar '{ItemText(items[index])}' is behind the \"+{items.Count - g.MaxVisible}\" portrait (click_overflow)");
                }

                Dictionary<string, object?> result = g.ClickPortrait(portrait, $"the avatar '{ItemText(items[index])}'");
                result["index"] = index;
                return result;
            }),
            AutomationActionTable.Action<AvatarGroup>("click_overflow", "A real click on the \"+N\" portrait of the hidden avatars (OverflowClick).", [], (g, _) =>
                g._overflow is { } overflow
                    ? g.ClickPortrait(overflow, $"the \"{overflow.Text}\" portrait")
                    : throw new AutomationException("every avatar is shown (no \"+N\" portrait)")));

        private static readonly string[] s_avatarGroupColumns = ["Text", "Label", "SubLabel", "Presence", "Shown"];

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_avatarGroupActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_avatarGroupActions.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            List<AvatarItem> items = [.. Items];
            return PlatformAutomation.RowsPage(items, offset, limit, options, s_avatarGroupColumns,
                i => [i.Text, i.Label, i.SubLabel, i.Presence.ToString(), items.IndexOf(i) < MaxVisible],
                details: new Dictionary<string, object?>
                {
                    ["kind"] = "avatars",
                    ["max_visible"] = MaxVisible,
                    ["hidden"] = Math.Max(0, items.Count - MaxVisible),
                });
        }

        private static string ItemText(AvatarItem item) => item.Label.Length > 0 ? item.Label : item.Text;

        // The part of a portrait the next one (drawn above it) does not cover.
        private Dictionary<string, object?> ClickPortrait(Avatar portrait, string what)
        {
            if (!IsEnabled)
            {
                throw new AutomationException("the avatar group is disabled");
            }

            UpdateLayout();
            bool last = ReferenceEquals(Portraits.LastOrDefault(), portrait);
            double width = last ? portrait.ActualWidth : Math.Min(portrait.ActualWidth, Stride(AvatarSize, Overlap));
            // Local coordinates are logical: in right-to-left the covered part is mirrored with the portrait.
            return PlatformAutomation.ClickAt(portrait, new Rect(0, 0, width, portrait.ActualHeight), what: what);
        }
    }
}
