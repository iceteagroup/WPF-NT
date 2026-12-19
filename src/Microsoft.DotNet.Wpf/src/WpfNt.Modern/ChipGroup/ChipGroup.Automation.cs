// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a group of chips (docs/MCP.md, "Actions", "Reading data"): SegmentedButton's
    // actions and data (kind "chips"), and remove, a real click on a chip's close button (ChipClosed).
    public partial class ChipGroup
    {
        private static readonly AutomationActionTable s_chipGroupActions = s_segmentActions.With(
            AutomationActionTable.Action<ChipGroup>("remove", "A real click on a chip's close button, which removes it (ChipClosed; needs Closable).",
                [PlatformAutomation.Parameter("item", typeof(object), "The chip: its index, or its text.")], (g, a) =>
            {
                Segment segment = g.Items[g.AutomationIndex(PlatformAutomation.Required(a, "item"))];
                if (!g.Closable)
                {
                    throw new AutomationException("the chips cannot be removed (Closable is false)");
                }

                if (!segment.Enabled)
                {
                    throw new AutomationException($"the chip '{segment.Text}' is disabled");
                }

                g.UpdateLayout();
                if (g.GetOptionControl(segment) is not ChipLabel chip)
                {
                    throw new AutomationException($"the chip '{segment.Text}' is not shown");
                }

                Dictionary<string, object?> result = chip.AutomationClickClose($"the close button of '{segment.Text}'");
                result["removed"] = !g.Items.Contains(segment);
                result["count"] = g.Items.Count;
                return result;
            }));

        internal override AutomationActionTable AutomationTable => s_chipGroupActions;

        internal override string AutomationKind => "chips";

        internal override void AddAutomationDetails(Dictionary<string, object?> details)
        {
            details["closable"] = Closable;
            details["show_counts"] = ShowCounts;
        }
    }
}
