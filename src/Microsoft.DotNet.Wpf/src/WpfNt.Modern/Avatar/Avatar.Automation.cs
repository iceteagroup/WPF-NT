// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with an avatar (docs/MCP.md, "Actions"): an explicit implementation, no new public
    // members. Its text, label and presence are in its automation name (the snapshot); the action is a real click on the
    // portrait (Click, Command).
    public partial class Avatar : IAutomationActions
    {
        private static readonly AutomationActionTable s_avatarActions = new(
            AutomationActionTable.Action<Avatar>("click", "A real click on the portrait (Click, Command).", [], (a, _) =>
            {
                if (!a.IsEnabled)
                {
                    throw new AutomationException("the avatar is disabled");
                }

                Dictionary<string, object?> result = PlatformAutomation.ClickAt(a, a.PortraitBounds, what: $"the avatar '{(a.Label.Length > 0 ? a.Label : a.Text)}'");
                result["presence"] = a.Presence.ToString();
                return result;
            }));

        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_avatarActions.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_avatarActions.Invoke(this, action, arguments);
    }
}
