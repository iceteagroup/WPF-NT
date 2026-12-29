// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>What automation can do with the totals of a grid and read from them (docs/MCP.md).</summary>
internal sealed class DataGridTotalsAutomation(DataGridTotalsState state) : DataGridAutomationAddition
{
    private AutomationActionTable.Entry[]? _actions;

    internal override AutomationActionTable.Entry[] Actions => _actions ??=
    [
        AutomationActionTable.Action<DataGrid>("set_total", "Chooses what a column shows in the row of totals, and returns the total.",
            [
                PlatformAutomation.Parameter("column", typeof(string), "The column: its header text, its bound property, or its index among the visible columns."),
                PlatformAutomation.Parameter("function", typeof(string), "None, Sum, Average, Min, Max, Count (rows), CountFilled (rows with a value), CountDistinct (different values) or Custom."),
            ], (g, a) =>
            {
                DataGridColumn column = ItemsAutomation.Column(g, PlatformAutomation.RequiredText(a, "column"));
                string name = PlatformAutomation.RequiredText(a, "function");
                List<DataGridTotalFunction> functions = state.Functions(column, state.Reader(column));
                if (!Enum.TryParse(name, ignoreCase: true, out DataGridTotalFunction function) || !functions.Contains(function))
                {
                    throw new AutomationException($"the column has no total '{name}' ({string.Join(", ", functions)})");
                }

                column.SetCurrentValue(DataGridTotals.FunctionProperty, function);
                return Describe(column);
            }),
    ];

    internal override void AddDetails(Dictionary<string, object?> details)
        => details["totals"] = state.Grid.Columns.Where(c => DataGridTotals.GetFunction(c) != DataGridTotalFunction.None).Select(c => (object)Describe(c)).ToArray();

    internal override FrameworkElement? SortTarget(DataGridColumn column) => null;

    internal override UIElement? Part => state.Row;

    private Dictionary<string, object?> Describe(DataGridColumn column) => new()
    {
        ["column"] = DataGridFilterHeader.HeaderText(column),
        ["function"] = DataGridTotals.GetFunction(column).ToString(),
        ["value"] = PlatformAutomation.Cell(DataGridTotals.GetValue(state.Grid, column)),
        ["text"] = DataGridTotals.GetText(state.Grid, column),
    };
}

internal sealed class DataGridTotalsRowAutomationPeer(DataGridTotalsRow owner) : FrameworkElementAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override string GetClassNameCore() => nameof(DataGridTotalsRow);

    protected override string GetNameCore() => ((DataGridTotalsRow)Owner).State.Text("RowText");
}

/// <summary>A total: named after its column, with the text shown as its value; Invoke opens the menu.</summary>
internal sealed class DataGridTotalCellAutomationPeer(DataGridTotalCell owner) : FrameworkElementAutomationPeer(owner), IValueProvider, IInvokeProvider
{
    private DataGridTotalCell Cell => (DataGridTotalCell)Owner;

    public string Value => Cell.Total?.FullText ?? "";

    public bool IsReadOnly => true;

    public void SetValue(string value) => throw new InvalidOperationException();

    public void Invoke()
    {
        if (!IsEnabled())
        {
            throw new ElementNotEnabledException();
        }

        Cell.Dispatcher.BeginInvoke(new Action(() => Cell.OpenMenu()));
    }

    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Value => this,
        PatternInterface.Invoke when Cell.CanChange => this,
        _ => base.GetPattern(patternInterface),
    };

    protected override AutomationControlType GetAutomationControlTypeCore() => Cell.CanChange ? AutomationControlType.Button : AutomationControlType.Text;

    protected override string GetClassNameCore() => nameof(DataGridTotalCell);

    protected override string GetNameCore() => Cell.PartName;

    // The texts inside say the same again.
    protected override List<AutomationPeer>? GetChildrenCore() => null;
}
