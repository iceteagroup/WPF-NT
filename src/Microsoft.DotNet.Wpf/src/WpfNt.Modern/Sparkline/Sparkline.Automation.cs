// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a sparkline and do with it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. The rows are the samples; hover_point moves the real pointer over a sample,
// so PointHover runs as for the user.
public partial class Sparkline : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionTable s_sparklineActions = new(
        AutomationActionTable.Action<Sparkline>("hover_point", "Moves the pointer over a sample (its index; -1 the last): raises PointHover.",
            [PlatformAutomation.Parameter("index", typeof(int), "The sample's index (negative: from the end).")], (s, a) =>
            {
                double[] values = s.Samples;
                int index = PlatformAutomation.Int(a, "index");
                if (index < 0)
                {
                    index += values.Length;
                }

                if (index < 0 || index >= values.Length)
                {
                    throw new AutomationException($"the sample {PlatformAutomation.Int(a, "index")} is out of range ({values.Length} samples)");
                }

                s.UpdateLayout();
                SparkGeometry geo = LayoutSamples(values, new Rect(0, 0, s.ActualWidth, s.ActualHeight), s.ChartType, s.Minimum, s.Maximum, s.LineWidth);
                Point point = geo.Points[index];
                PlatformAutomationInput.Move(PlatformAutomationInput.At(s, point.X, s.ActualHeight / 2));
                return DrawnControlAutomation.Result(("index", index), ("value", values[index]));
            }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_sparklineActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_sparklineActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        double[] values = Samples;
        int[] indexes = [.. Enumerable.Range(0, values.Length)];
        var details = new Dictionary<string, object>
        {
            ["kind"] = "sparkline",
            ["chart_type"] = ChartType.ToString(),
            ["tone"] = Tone.ToString(),
            ["minimum"] = Minimum,
            ["maximum"] = Maximum,
            ["threshold"] = Threshold,
            ["max_points"] = MaxPoints,
            ["last"] = values.Length > 0 ? values[^1] : null,
            ["low"] = values.Length > 0 ? values.Min() : null,
            ["high"] = values.Length > 0 ? values.Max() : null,
            ["summary"] = AutomationProperties.GetHelpText(this),
        };

        return DrawnControlAutomation.Page(indexes, offset, limit, options, ["Index", "Value", "Text"],
            i => [i, values[i], values[i].ToString(CultureInfo.CurrentCulture)], i => [i, values[i], values[i].ToString(CultureInfo.CurrentCulture)], details);
    }
}
