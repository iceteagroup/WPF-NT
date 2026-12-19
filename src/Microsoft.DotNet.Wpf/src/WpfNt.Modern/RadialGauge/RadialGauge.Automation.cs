// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a gauge (docs/MCP.md, "Reading data"): an explicit implementation, no new
// public members. The gauge has no actions (the user only reads it). One row: the value, its text as drawn, the range
// and the current tone; the thresholds are in the details.
public partial class RadialGauge : IAutomationData
{
    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        var details = new Dictionary<string, object>
        {
            ["kind"] = "gauge",
            ["shape"] = Shape.ToString(),
            ["fraction"] = Fraction,
            ["start_angle"] = StartAngle,
            ["sweep_angle"] = SweepAngle,
            ["show_value"] = ShowValue,
            ["value_format"] = ValueFormat,
            ["thresholds"] = Thresholds.OrderBy(t => t.From).Select(t => (object)new Dictionary<string, object> { ["from"] = t.From, ["tone"] = t.Tone.ToString() }).ToArray(),
        };

        RadialGauge[] one = [this];
        return DrawnControlAutomation.Page(one, offset, limit, options, ["Label", "Value", "Text", "Minimum", "Maximum", "Tone"],
            g => [g.Label, g.Value, g.ValueText, g.Minimum, g.Maximum, g.CurrentTone.ToString()], null, details);
    }
}
