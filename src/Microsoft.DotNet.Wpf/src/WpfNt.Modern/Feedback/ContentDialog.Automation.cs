// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with a content dialog and read from it (docs/MCP.md, "Actions", "Reading data",
// "Modal dialogs"): explicit implementations, no new public members. Its buttons take real clicks, so the button click
// events (with their deferrals), the commands and Closing run as for the user.
public partial class ContentDialog : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_dialogActions = new(
        AutomationActionTable.Action<ContentDialog>("primary", "A real click on the primary button (PrimaryButtonClick, then the dialog closes with Primary unless cancelled).", [],
            (d, _) => d.ClickDialogButton(d._primary, d.PrimaryButtonText, "primary")),
        AutomationActionTable.Action<ContentDialog>("secondary", "A real click on the secondary button (SecondaryButtonClick; Secondary).", [],
            (d, _) => d.ClickDialogButton(d._secondary, d.SecondaryButtonText, "secondary")),
        AutomationActionTable.Action<ContentDialog>("close", "A real click on the close button (CloseButtonClick; None); without one, Escape.", [], (d, _) =>
        {
            if (string.IsNullOrEmpty(d.CloseButtonText))
            {
                d.CheckOpen();
                ModernInputsAutomation.Press(d.IsKeyboardFocusWithin ? null : d._card, System.Windows.Input.Key.Escape);
                return ModernInputsAutomation.Result(("open", d.IsOpen));
            }

            return d.ClickDialogButton(d._close, d.CloseButtonText, "close");
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_dialogActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_dialogActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Title", "Content", "PrimaryButton", "SecondaryButton", "CloseButton", "DefaultButton"],
            [ModernInputsAutomation.ShownText(Title), ModernInputsAutomation.ShownText(Content), NullIfEmpty(PrimaryButtonText), NullIfEmpty(SecondaryButtonText), NullIfEmpty(CloseButtonText), DefaultButton.ToString()],
            details: new Dictionary<string, object?>
            {
                ["kind"] = "dialog",
                ["open"] = IsOpen,
                ["primary_enabled"] = !string.IsNullOrEmpty(PrimaryButtonText) && _primary.IsEnabled,
                ["secondary_enabled"] = !string.IsNullOrEmpty(SecondaryButtonText) && _secondary.IsEnabled,
            });

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private void CheckOpen()
    {
        if (!IsOpen)
        {
            throw new AutomationException("the dialog is not shown");
        }
    }

    private Dictionary<string, object?> ClickDialogButton(ButtonBase button, string? text, string which)
    {
        CheckOpen();
        if (string.IsNullOrEmpty(text))
        {
            throw new AutomationException($"the dialog has no {which} button");
        }

        if (_busy)
        {
            throw new AutomationException("the dialog is waiting for a button's deferral");
        }

        UpdateLayout();
        Dictionary<string, object?> clicked = ModernInputsAutomation.ClickButton(button, $"the {which} button '{text}'");
        clicked["open"] = IsOpen;
        return clicked;
    }
}
