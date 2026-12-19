// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Input;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation can do with a number box and read from it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. The number is typed as keys into the box and committed with Enter; the spin
// buttons get real clicks (with hidden spin buttons, the Up and Down keys step as they would).
public partial class NumericUpDown : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_times = PlatformAutomation.Parameter("times", typeof(int), "How many times (default 1).", required: false);

    private static readonly AutomationActionTable s_numericActions = new(
        AutomationActionTable.Action<NumericUpDown>("type", "Types a number into the box as keys and commits it with Enter (checked and clamped as the user's).",
            [PlatformAutomation.Parameter("text", typeof(string), "The number, as typed.")], (n, a) =>
        {
            string text = PlatformAutomation.RequiredText(a, "text");
            if (n.IsReadOnly || !n.IsEnabled)
            {
                throw new AutomationException("the number box is read-only or not enabled");
            }

            if (n.Parse(text) is null)
            {
                throw new AutomationException($"'{text}' is not a number");
            }

            ModernInputsAutomation.TypeReplacing(n._text, text, enter: true);
            return ModernInputsAutomation.Result(("value", n.Value), ("text", n._text.Text));
        }),
        AutomationActionTable.Action<NumericUpDown>("up", "Clicks the up button (Increment), a number of times.", [s_times], (n, a) => n.Spin(up: true, a)),
        AutomationActionTable.Action<NumericUpDown>("down", "Clicks the down button (Increment), a number of times.", [s_times], (n, a) => n.Spin(up: false, a)));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_numericActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_numericActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Value", "Minimum", "Maximum", "Text"],
            [double.IsNaN(Value) ? null : Value, Minimum, Maximum, _text.Text],
            details: new Dictionary<string, object?> { ["kind"] = "number", ["increment"] = Increment, ["read_only"] = IsReadOnly, ["format"] = FormatString });

    private Dictionary<string, object?> Spin(bool up, IReadOnlyDictionary<string, object?> arguments)
    {
        int times = Math.Clamp(ModernInputsAutomation.Int(arguments, "times", 1), 1, 1000);
        Primitives.RepeatButton button = up ? _up : _down;
        for (int i = 0; i < times; i++)
        {
            if (button.IsVisible)
            {
                if (!button.IsEnabled)
                {
                    break; // at the end of the range
                }

                PlatformAutomation.Click(button, twice: false);
            }
            else
            {
                // No spin buttons (SpinButtonPlacement.Hidden): the keys step as the buttons would.
                ModernInputsAutomation.Press(_text, up ? Key.Up : Key.Down);
            }
        }

        return ModernInputsAutomation.Result(("value", Value));
    }
}
