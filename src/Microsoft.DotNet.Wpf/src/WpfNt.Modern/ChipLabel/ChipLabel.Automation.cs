// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with a chip (docs/MCP.md, "Actions"): an explicit implementation, no new public
    // members. Its text and state are in its automation name and toggle state (the snapshot). click and close are real
    // clicks on the chip's body and on its close button (Click and the Selectable toggle; CloseClick).
    public partial class ChipLabel : IAutomationActions
    {
        private static readonly AutomationActionTable s_chipActions = new(
            AutomationActionTable.Action<ChipLabel>("click", "A real click on the chip (Click; toggles Selected when the chip is Selectable).", [], (c, _) =>
            {
                Dictionary<string, object?> result = c.AutomationClickBody($"the chip '{c.Text}'");
                result["selected"] = c.Selected;
                return result;
            }),
            AutomationActionTable.Action<ChipLabel>("close", "A real click on the chip's close button (CloseClick; needs Closable).", [], (c, _) => c.AutomationClickClose($"the close button of '{c.Text}'")),
            AutomationActionTable.Action<ChipLabel>("select", "Selects or deselects a Selectable chip (Selected, SelectedChanged).",
                [PlatformAutomation.Parameter("selected", typeof(bool), "Selected (default true).", required: false)], (c, a) =>
            {
                if (!c.Selectable)
                {
                    throw new AutomationException("the chip is not selectable (Selectable is false)");
                }

                c.Selected = PlatformAutomation.Bool(a, "selected", true);
                return new Dictionary<string, object?> { ["selected"] = c.Selected };
            }));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_chipActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_chipActions.Invoke(this, action, arguments);

        /// <summary>A real click on the chip, away from its close button (ChipGroup's click_item too).</summary>
        internal Dictionary<string, object?> AutomationClickBody(string what)
        {
            if (!IsEnabled)
            {
                throw new AutomationException($"{what} is disabled");
            }

            UpdateLayout();
            Rect close = CloseBounds;
            Rect body = close.IsEmpty ? new Rect(RenderSize) : new Rect(0, 0, Math.Max(0, close.X), ActualHeight);
            return PlatformAutomation.ClickAt(this, body, what: what);
        }

        /// <summary>A real click on the close button (ChipGroup's remove too).</summary>
        internal Dictionary<string, object?> AutomationClickClose(string what)
        {
            if (!Closable)
            {
                throw new AutomationException($"the chip '{Text}' has no close button (Closable is false)");
            }

            if (!IsEnabled)
            {
                throw new AutomationException($"the chip '{Text}' is disabled");
            }

            UpdateLayout();
            return PlatformAutomation.ClickAt(this, CloseBounds, what: what);
        }
    }
}
