// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>What several features (filters, totals) add to the automation of one grid, which knows a single addition.</summary>
internal sealed class DataGridAdditions : DataGridAutomationAddition
{
    private readonly List<DataGridAutomationAddition> _all = [];
    private AutomationActionTable.Entry[]? _actions;

    internal static void Add(DataGrid grid, DataGridAutomationAddition addition)
    {
        // The grid makes a table of the actions once per addition: a new one each time.
        var additions = new DataGridAdditions();
        if (grid.GetValue(AdditionProperty) is DataGridAdditions before)
        {
            additions._all.AddRange(before._all);
        }

        additions._all.Add(addition);
        grid.SetValue(AdditionProperty, additions);
    }

    internal static void Remove<T>(DataGrid grid) where T : DataGridAutomationAddition
    {
        if (grid.GetValue(AdditionProperty) is DataGridAdditions before)
        {
            var additions = new DataGridAdditions();
            additions._all.AddRange(before._all.Where(a => a is not T));
            grid.SetValue(AdditionProperty, additions);
        }
    }

    internal override AutomationActionTable.Entry[] Actions => _actions ??= [.. _all.SelectMany(a => a.Actions)];

    internal override void AddDetails(Dictionary<string, object?> details) => _all.ForEach(a => a.AddDetails(details));

    internal override FrameworkElement? SortTarget(DataGridColumn column) => _all.Select(a => a.SortTarget(column)).FirstOrDefault(t => t is not null);

    internal override UIElement? Part => _all.Select(a => a.Part).FirstOrDefault(p => p is not null);
}
