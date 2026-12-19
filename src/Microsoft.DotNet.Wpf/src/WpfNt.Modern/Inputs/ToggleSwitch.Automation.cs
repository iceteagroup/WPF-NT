// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with a toggle switch and read from it (docs/MCP.md): explicit implementations, no new
// public members. The switch flips with a real click (Toggled).
public partial class ToggleSwitch : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_toggleSwitchActions = new(
        AutomationActionTable.Action<ToggleSwitch>("toggle", "A real click on the switch: flips it (Toggled).", [], (t, _) =>
        {
            t.ClickSwitch();
            return ModernInputsAutomation.Result(("on", t.IsOn));
        }),
        AutomationActionTable.Action<ToggleSwitch>("check", "Turns the switch on or off with a real click (nothing when it already is).",
            [PlatformAutomation.Parameter("checked", typeof(bool), "On (true, the default) or off.", required: false)], (t, a) =>
        {
            if (t.IsOn != PlatformAutomation.Bool(a, "checked", true))
            {
                t.ClickSwitch();
            }

            return ModernInputsAutomation.Result(("on", t.IsOn));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_toggleSwitchActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_toggleSwitchActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["On", "Header", "Text"],
            [IsOn, PlatformAutomation.Text(Header), PlatformAutomation.Text(IsOn ? OnContent : OffContent)],
            details: new Dictionary<string, object?> { ["kind"] = "toggle", ["enabled"] = IsEnabled });

    private void ClickSwitch()
    {
        if (!IsEnabled || !_track.IsVisible)
        {
            throw new AutomationException("the switch is not shown or not enabled");
        }

        PlatformAutomation.Click(_track, twice: false);
    }
}
