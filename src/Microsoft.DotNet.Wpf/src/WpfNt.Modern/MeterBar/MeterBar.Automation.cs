// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a meter (docs/MCP.md, "Reading data"): an explicit implementation, no new
// public members. The meter has no actions of its own (the user only reads it). The rows are its segments (in order,
// with the amount each fills) and its thresholds; the value, its text and the current tone are in the details.
public partial class MeterBar : IAutomationData
{
    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        var rows = new List<(string Kind, string Label, double Value, double Shown, MeterTone Tone)>();
        double remaining = Math.Min(Math.Max(0, Value), Maximum);
        foreach (MeterSegment segment in Segments)
        {
            double amount = Math.Min(Math.Max(0, segment.Value), remaining);
            remaining -= amount;
            rows.Add(("segment", segment.Label, segment.Value, amount, segment.Tone));
        }

        foreach (MeterThreshold threshold in Thresholds.OrderBy(t => t.From))
        {
            rows.Add(("threshold", threshold.ToString(), threshold.From, threshold.From <= Value ? 1 : 0, threshold.Tone));
        }

        var details = new Dictionary<string, object>
        {
            ["kind"] = "meter",
            ["label"] = Label,
            ["value"] = Value,
            ["maximum"] = Maximum,
            ["value_text"] = ValueText,
            ["format"] = Format,
            ["current_tone"] = CurrentTone.ToString(),
            ["rest"] = remaining,
            ["columns"] = new object[]
            {
                Column("Kind", "segment or threshold"),
                Column("Label", "the segment's label (its tooltip), or the threshold as 'from: tone'"),
                Column("Value", "the segment's amount, or the value the threshold starts at"),
                Column("Shown", "the amount of the segment the value fills; for a threshold, 1 when the value reached it"),
                Column("Tone", "the colour tone"),
            },
        };

        return DrawnControlAutomation.Page(rows, offset, limit, options, ["Kind", "Label", "Value", "Shown", "Tone"],
            r => [r.Kind, r.Label, r.Value, r.Shown, r.Tone.ToString()], null, details);

        static object Column(string name, string description) => new Dictionary<string, object> { ["name"] = name, ["description"] = description };
    }
}
