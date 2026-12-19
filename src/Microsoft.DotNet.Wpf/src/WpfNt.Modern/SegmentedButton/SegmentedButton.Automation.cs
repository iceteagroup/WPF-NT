// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a segmented button and read from it (docs/MCP.md, "Actions", "Reading data"):
    // an explicit implementation, no new public members, that ChipGroup extends (AutomationTable, AutomationKind). select,
    // select_items and check change the selection as SetSelected does (SelectionChanged, SelectedIndexChanged);
    // click_item is a real click on the segment (the user's toggle rules, ItemClick).
    public partial class SegmentedButton : IAutomationActions, IAutomationData
    {
        private static readonly AutomationActionParameter s_segmentItem = PlatformAutomation.Parameter("item", typeof(object), "The segment: its index, or its text.");

        private protected static readonly AutomationActionTable s_segmentActions = new(
            AutomationActionTable.Action<SegmentedButton>("select", "Selects a segment (in One mode the others are deselected).", [s_segmentItem], (s, a) =>
            {
                int index = s.AutomationIndex(PlatformAutomation.Required(a, "item"));
                s.SetSelected(index, true);
                return s.AutomationSelection();
            }),
            AutomationActionTable.Action<SegmentedButton>("select_items", "Selects several segments, the others deselected (SelectionMode Multiple).",
                [PlatformAutomation.Parameter("items", typeof(object[]), "The segments: indexes or texts.")], (s, a) =>
            {
                List<int> indexes = [.. PlatformAutomation.List(a, "items").Select(s.AutomationIndex).Distinct()];
                if (s.SelectionMode == SegmentSelectionMode.One && indexes.Count > 1)
                {
                    throw new AutomationException("one segment is selected at a time (SelectionMode One)");
                }

                s.ReplaceSelection(indexes.Select(i => s.Items[i]));
                return s.AutomationSelection();
            }),
            AutomationActionTable.Action<SegmentedButton>("check", "Selects or deselects one segment, leaving the others (SetSelected).",
                [s_segmentItem, PlatformAutomation.Parameter("checked", typeof(bool), "Selected (default true).", required: false)], (s, a) =>
            {
                int index = s.AutomationIndex(PlatformAutomation.Required(a, "item"));
                s.SetSelected(index, PlatformAutomation.Bool(a, "checked", true));
                return s.AutomationSelection();
            }),
            AutomationActionTable.Action<SegmentedButton>("click_item", "A real click on a segment (toggles it as the user's click does; ItemClick).", [s_segmentItem], (s, a) =>
            {
                Segment segment = s.Items[s.AutomationIndex(PlatformAutomation.Required(a, "item"))];
                if (!segment.Enabled)
                {
                    throw new AutomationException($"the segment '{segment.Text}' is disabled");
                }

                s.UpdateLayout();
                FrameworkElement option = s.GetOptionControl(segment) ?? throw new AutomationException($"the segment '{segment.Text}' is not shown");
                Dictionary<string, object?> result = option is ChipLabel chip ? chip.AutomationClickBody($"the chip '{segment.Text}'") : CardsAutomation.Click(option, $"the segment '{segment.Text}'");
                foreach (KeyValuePair<string, object?> pair in s.AutomationSelection())
                {
                    result[pair.Key] = pair.Value;
                }

                return result;
            }));

        private static readonly string[] s_segmentColumns = ["Text", "Value", "Count", "Enabled", "Selected"];

        /// <summary>The actions of this kind of control.</summary>
        internal virtual AutomationActionTable AutomationTable => s_segmentActions;

        /// <summary>The kind in a page's details.</summary>
        internal virtual string AutomationKind => "segments";

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => AutomationTable.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => AutomationTable.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        {
            var details = new Dictionary<string, object?>
            {
                ["kind"] = AutomationKind,
                ["selection_mode"] = SelectionMode.ToString(),
                ["selected_index"] = SelectedIndex,
                ["selected_indices"] = SelectedIndices,
                ["allow_deselect"] = AllowDeselect,
            };
            AddAutomationDetails(details);
            return PlatformAutomation.RowsPage(Items.ToList(), offset, limit, options, s_segmentColumns,
                s => [s.Text, PlatformAutomation.Text(s.Value), s.Count, s.Enabled, IsSelected(s)],
                s => [s.Text, s.Value, s.Count, s.Enabled, IsSelected(s)],
                details);
        }

        /// <summary>More details of a derived kind.</summary>
        internal virtual void AddAutomationDetails(Dictionary<string, object?> details)
        {
        }

        internal int AutomationIndex(object what)
        {
            List<Segment> items = [.. Items];
            return PlatformAutomation.IndexIn(items, what, s => s.Text, AutomationKind == "chips" ? "chip" : "segment");
        }

        internal Dictionary<string, object?> AutomationSelection() => new()
        {
            ["selected_index"] = SelectedIndex,
            ["selected"] = SelectedItems.Select(s => s.Text).ToArray(),
        };
    }
}
