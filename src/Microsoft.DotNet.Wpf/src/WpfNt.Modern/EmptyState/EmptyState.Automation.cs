// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with an empty state (docs/MCP.md, "Actions"): an explicit implementation, no new
    // public members. Its two buttons are clicked for real (ActionClick and Click; SecondaryActionClick).
    public partial class EmptyState : IAutomationActions
    {
        private static readonly AutomationActionTable s_emptyStateActions = new(
            AutomationActionTable.Action<EmptyState>("click_action", "A real click on the main action button (ActionClick, Click).", [],
                (s, _) => s.AutomationClick(s.ActionButton, s.ActionText, "main")),
            AutomationActionTable.Action<EmptyState>("click_secondary_action", "A real click on the secondary action button (SecondaryActionClick).", [],
                (s, _) => s.AutomationClick(s.SecondaryActionButton, s.SecondaryActionText, "secondary")));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_emptyStateActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_emptyStateActions.Invoke(this, action, arguments);

        private Dictionary<string, object?> AutomationClick(Button? button, string? text, string which)
        {
            UpdateLayout();
            if (button is null || string.IsNullOrEmpty(text) || !button.IsVisible)
            {
                throw new AutomationException($"the empty state has no {which} action (its text is empty)");
            }

            return CardsAutomation.Click(button, $"the {which} action '{text}'");
        }
    }
}
