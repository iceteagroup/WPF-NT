// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with an info bar and read from it (docs/MCP.md): explicit implementations, no new public
// members. Its close and action buttons take real clicks (CloseButtonClick, Closing, Closed; the action's Click).
public partial class InfoBar : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_infoBarActions = new(
        AutomationActionTable.Action<InfoBar>("close", "A real click on the close button (CloseButtonClick, Closing with CloseButton, Closed).", [], (b, _) =>
        {
            b.CheckShown();
            if (!b.IsClosable)
            {
                throw new AutomationException("the info bar has no close button (IsClosable is off)");
            }

            Dictionary<string, object?> clicked = ModernInputsAutomation.ClickButton(b._closeButton, "the close button");
            clicked["open"] = b.IsOpen;
            return clicked;
        }),
        AutomationActionTable.Action<InfoBar>("click_action", "A real click on the info bar's action button.", [], (b, _) =>
        {
            b.CheckShown();
            if (b.ActionButton is not { } button)
            {
                throw new AutomationException("the info bar has no action button");
            }

            return ModernInputsAutomation.ClickButton(button, "the action button");
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_infoBarActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_infoBarActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Severity", "Title", "Message", "Open"], [Severity.ToString(), Title, Message, IsOpen],
            details: new Dictionary<string, object?>
            {
                ["kind"] = "info_bar",
                ["closable"] = IsClosable,
                ["action"] = ActionButton is { } action ? PlatformAutomation.TextOf(action) : null,
                ["content"] = ModernInputsAutomation.ShownText(Content),
            });

    private void CheckShown()
    {
        if (!IsOpen || !IsVisible)
        {
            throw new AutomationException("the info bar is not shown");
        }
    }
}
