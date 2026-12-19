// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;

namespace System.Windows.Controls.Modern;

// WPF NT: what automation reads from a progress ring (docs/MCP.md, "Reading data"): an explicit implementation, no new
// public members. It takes no actions.
public partial class ProgressRing : IAutomationData
{
    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => ModernInputsAutomation.One(options, ["Value", "Minimum", "Maximum", "Active", "Indeterminate"], [Value, Minimum, Maximum, IsActive, IsIndeterminate],
            details: new Dictionary<string, object?> { ["kind"] = "progress", ["fraction"] = IsIndeterminate ? null : Math.Round(Fraction, 4) });
}
