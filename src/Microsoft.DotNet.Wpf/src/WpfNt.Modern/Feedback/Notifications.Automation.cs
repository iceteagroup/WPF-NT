// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with notifications and snackbars and read from them (docs/MCP.md): explicit
// implementations, no new public members. A notification's card and its close button, and a snackbar's action button,
// take real clicks (the notification's onClick and onClose, the snackbar's Action and Closed).
public sealed partial class NotificationHost : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_notification = PlatformAutomation.Parameter("item", typeof(object), "The notification: its index among those shown, or its title or message.");

    private static readonly AutomationActionTable s_notificationActions = new(
        AutomationActionTable.Action<NotificationHost>("click_item", "A real click on a shown notification (its onClick runs and it closes).", [s_notification], (h, a) =>
        {
            Notification notification = h.ShownAt(PlatformAutomation.Required(a, "item"));
            return PlatformAutomation.Click(notification.Card, twice: false);
        }),
        AutomationActionTable.Action<NotificationHost>("close", "A real click on a shown notification's close button (its onClose runs; a queued one shows).", [s_notification], (h, a) =>
        {
            Notification notification = h.ShownAt(PlatformAutomation.Required(a, "item"));
            return ((IAutomationActions)notification.Card!).Invoke("close", new Dictionary<string, object?>());
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_notificationActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_notificationActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => PlatformAutomation.RowsPage(_shown.Concat(_queue).ToList(), offset, limit, options, ["Title", "Message", "Severity", "Shown"],
            n => [n.Title, n.Message, n.Severity.ToString(), n.IsShown],
            details: new Dictionary<string, object?> { ["kind"] = "notifications", ["shown"] = _shown.Count, ["queued"] = _queue.Count, ["position"] = Position.ToString() });

    private Notification ShownAt(object what)
    {
        if (_shown.Count == 0)
        {
            throw new AutomationException("no notification is shown");
        }

        Notification notification = _shown[PlatformAutomation.IndexIn(_shown, what, n => string.IsNullOrEmpty(n.Title) ? n.Message : n.Title + " " + n.Message, "notification")];
        if (notification.Card is not { IsVisible: true })
        {
            throw new AutomationException("the notification is not on screen");
        }

        return notification;
    }
}

public partial class Snackbar : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_snackbarActions = new(
        AutomationActionTable.Action<Snackbar>("click_action", "A real click on the snackbar's action button (its Action runs and it closes).", [], (s, _) =>
        {
            if (!s.IsOpen)
            {
                throw new AutomationException("the snackbar is not shown");
            }

            if (s.ActionText is null)
            {
                throw new AutomationException("the snackbar has no action");
            }

            Dictionary<string, object?> clicked = ModernInputsAutomation.ClickButton(s._action, "the action button");
            clicked["open"] = s.IsOpen;
            return clicked;
        }),
        AutomationActionTable.Action<Snackbar>("close", "Hides the snackbar (the next queued one shows).", [], (s, _) =>
        {
            s.Hide();
            return ModernInputsAutomation.Result(("open", s.IsOpen));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_snackbarActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_snackbarActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Message", "Action", "Open"], [Message, ActionText, IsOpen],
            details: new Dictionary<string, object?> { ["kind"] = "snackbar", ["duration_ms"] = Duration?.TotalMilliseconds });
}
