// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>
/// What automation can do with the filters of a grid and read from them (docs/MCP.md, "Actions", "Reading data"): added to
/// the grid's own actions and data as soon as the grid uses <see cref="DataGridFilter"/>.
/// </summary>
internal sealed class DataGridFilterAutomation(DataGridFilterState state) : DataGridAutomationAddition
{
    private static readonly AutomationActionParameter s_column = PlatformAutomation.Parameter("column", typeof(string), "The column: its header text, its bound property, or its index among the visible columns.");

    private AutomationActionTable.Entry[]? _actions;

    internal override AutomationActionTable.Entry[] Actions => _actions ??=
    [
        AutomationActionTable.Action<DataGrid>("filter", "Filters a column by a condition, by a list of values, or by both; replaces the filter it has.",
            [
                s_column,
                PlatformAutomation.Parameter("condition", typeof(string), "As typed into the filter row: berlin (contains), =x, <>x, !x (does not contain), a*, *z, >10, <=10, 10..20, = (blank), <> (not blank).", required: false),
                PlatformAutomation.Parameter("values", typeof(object[]), "The values to show, as displayed (filter_values lists them).", required: false),
            ], (g, a) =>
            {
                (DataGridColumn column, FilterReader reader) = Column(g, PlatformAutomation.RequiredText(a, "column"));
                string condition = PlatformAutomation.TextArgument(a, "condition") ?? "";
                IReadOnlyList<object>? values = a.TryGetValue("values", out object? given) && given is not null ? Values(column, reader, PlatformAutomation.List(a, "values")) : null;
                if (condition.Length == 0 && values is null)
                {
                    throw new AutomationException("give a condition or values (clear_filter removes a filter)");
                }

                state.Filters.Set(reader.Member, condition, values);
                return Shown(g);
            }),
        AutomationActionTable.Action<DataGrid>("clear_filter", "Removes the filter of a column, or all the filters and the search.",
            [s_column with { Required = false }], (g, a) =>
            {
                if (PlatformAutomation.TextArgument(a, "column") is { } name)
                {
                    state.Filters.Set(Column(g, name).Reader.Member, "");
                }
                else
                {
                    DataGridFilter.Clear(g);
                }

                return Shown(g);
            }),
        AutomationActionTable.Action<DataGrid>("search", "Shows only the rows that contain each of the words, in any column (an empty text: all rows).",
            [PlatformAutomation.Parameter("text", typeof(string), "The words; \"quoted words\" belong together.")], (g, a) =>
            {
                g.SetCurrentValue(DataGridFilter.SearchTextProperty, PlatformAutomation.RequiredText(a, "text"));
                return Shown(g);
            }),
        AutomationActionTable.Action<DataGrid>("filter_values", "Lists the values of a column that its filter menu offers, with the number of rows of each.", [s_column], (g, a) =>
            {
                (DataGridColumn column, FilterReader reader) = Column(g, PlatformAutomation.RequiredText(a, "column"));
                return state.Values(column, reader).Select(v => (object)new Dictionary<string, object?> { ["value"] = v.Text, ["count"] = v.Count, ["checked"] = v.IsChecked }).ToArray();
            }),
        AutomationActionTable.Action<DataGrid>("open_filter", "Opens the filter menu of a column with a real click on its button.", [s_column], (g, a) =>
            {
                (DataGridColumn column, _) = Column(g, PlatformAutomation.RequiredText(a, "column"));
                g.ScrollIntoView(null, column);
                g.UpdateLayout();
                FrameworkElement button = state.HeaderOf(column)?.MenuButton ?? throw new AutomationException("the grid shows no filter menus (DataGridFilter.IsEnabled)");
                return PlatformAutomation.Click(button, twice: false);
            }),
    ];

    internal override void AddDetails(Dictionary<string, object?> details)
    {
        details["search"] = DataGridFilter.GetSearchText(state.Grid) is { Length: > 0 } search ? search : null;
        details["filters"] = state.Filters.Where(f => !f.IsEmpty).Select(f => (object)new Dictionary<string, object?>
        {
            ["property"] = f.Member,
            ["condition"] = f.Condition,
            ["values"] = f.Values?.Select(v => PlatformAutomation.Cell(v)).ToArray(),
        }).ToArray();
    }

    internal override FrameworkElement? SortTarget(DataGridColumn column) => state.HeaderOf(column)?.TitlePart;

    private (DataGridColumn Column, FilterReader Reader) Column(DataGrid grid, string name)
    {
        DataGridColumn column = ItemsAutomation.Column(grid, name);
        return state.CanFilter(column) ? (column, state.Reader(column)) : throw new AutomationException($"the column '{name}' can't be filtered");
    }

    // The values behind the displayed texts.
    private List<object> Values(DataGridColumn column, FilterReader reader, List<object> texts)
    {
        List<FilterValue> offered = state.Values(column, reader);
        var values = new List<object>();
        foreach (string text in texts.Select(PlatformAutomation.Text))
        {
            FilterValue found = offered.FirstOrDefault(v => string.Equals(v.Text, text, StringComparison.CurrentCultureIgnoreCase))
                ?? throw new AutomationException($"the column has no value '{text}' ({string.Join(", ", offered.Take(20).Select(v => v.Text))}{(offered.Count > 20 ? ", ..." : "")})");
            values.Add(found.Value);
        }

        return values;
    }

    private static Dictionary<string, object?> Shown(DataGrid grid)
        => new() { ["rows"] = grid.Items.Cast<object>().Count(i => i != Data.CollectionView.NewItemPlaceholder) };
}
