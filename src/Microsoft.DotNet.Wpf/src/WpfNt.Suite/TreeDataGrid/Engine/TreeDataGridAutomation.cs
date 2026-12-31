// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>What an agent (docs/MCP.md), a script or a UI test can do with a grid, and read from it.</summary>
internal sealed class TreeDataGridAutomation(ITreeDataGridView view, TreeDataGridController controller)
{
    private TreeDataGridSource Source => view.Source;

    internal IEnumerable<AutomationActionInfo> GetActions()
    {
        AutomationActionParameter[] row = [new("row", typeof(string), "The row: its path in the hierarchy (2.0.5, data gives it), or the text of its first cell.")];
        AutomationActionParameter column = new("column", typeof(string), "The column: its header.");
        if (Source.IsHierarchical)
        {
            yield return new("expand", "Shows the children of a row.", row);
            yield return new("collapse", "Hides the children of a row.", row);
            yield return new("expand_all", "Expands the whole hierarchy, or a number of levels of it.", [new("levels", typeof(int), "How many levels.", false)]);
            yield return new("collapse_all", "Collapses every row.", []);
        }

        yield return new("scroll_to", "Expands the rows above a row and scrolls to it.", row);
        if (Source.SelectionMode != TreeDataGridSelectionMode.None)
        {
            yield return new("select", "Selects a row, or a cell when the grid selects cells.",
                [.. row, column with { Required = false }, new("add", typeof(bool), "Keeps the others selected, when several can be.", false)]);
            yield return new("clear_selection", "Selects nothing.", []);
        }

        yield return new("activate", "Does what a double click on a row does (RowActivated).", row);
        if (!view.IsReadOnly)
        {
            yield return new("set_value", "Changes a cell as the user does.", [.. row, column, new("value", typeof(string), "The new value.")]);
        }

        if (view.CanUserSortColumns)
        {
            yield return new("sort", "Orders the rows by a column.", [column, new("descending", typeof(bool), "The other way round.", false), new("add", typeof(bool), "After the columns that they are ordered by already.", false)]);
            yield return new("clear_sort", "The rows go back to the order of the application.", []);
        }

        if (view.CanUserReorderRows)
        {
            yield return new("move", "Moves a row with everything below it.", [.. row, new("target", typeof(string), "The row that says where."), new("position", typeof(string), "before, inside or after.")]);
        }
    }

    internal object? Invoke(string action, IReadOnlyDictionary<string, object?> arguments)
    {
        switch (action)
        {
            case "expand" or "collapse" when Source.IsHierarchical:
                {
                    TreeDataGridRow row = Row(arguments);
                    if (action == "expand" && !row.HasChildren)
                    {
                        throw Error($"the row {row.Path} has no children");
                    }

                    if (row.Parent is { } above)
                    {
                        Source.Reveal(above);
                    }

                    Source.SetExpanded(row, action == "expand", byUser: true);
                    return Report(row, ("expanded", row.ShowsChildren), ("rows", Source.Rows.Count));
                }

            case "expand_all" when Source.IsHierarchical:
                Source.ExpandAll(null, arguments.GetValueOrDefault("levels") is { } levels ? Convert.ToInt32(levels, CultureInfo.InvariantCulture) : 20);
                return new Dictionary<string, object?> { ["rows"] = Source.Rows.Count };
            case "collapse_all" when Source.IsHierarchical:
                Source.CollapseAll();
                return new Dictionary<string, object?> { ["rows"] = Source.Rows.Count };
            case "scroll_to":
                {
                    TreeDataGridRow row = Shown(arguments);
                    view.ScrollTo(row, null);
                    return Report(row, ("index", row.Index));
                }

            case "select" when Source.SelectionMode != TreeDataGridSelectionMode.None:
                {
                    TreeDataGridRow row = Shown(arguments);
                    bool add = Flag(arguments, "add") && Source.SelectionMode == TreeDataGridSelectionMode.Multiple;
                    TreeDataGridColumnDefinition? column = arguments.GetValueOrDefault("column") is string { Length: > 0 } ? Column(arguments) : null;
                    if (!add || !(column is null ? row.IsSelected : Source.IsCellSelected(row, column)))
                    {
                        Source.UserSelect(row, column, toggle: add, extend: false, wholeRow: column is null);
                    }

                    view.ScrollTo(row, controller.ViewColumn(column));
                    return Report(row, ("selected", Source.SelectedRows.Select(r => r.Path.ToString()).ToList()));
                }

            case "clear_selection":
                Source.ClearSelection();
                return null;
            case "activate":
                {
                    TreeDataGridRow row = Shown(arguments);
                    controller.Activate(row);
                    return Report(row);
                }

            case "set_value" when !view.IsReadOnly:
                {
                    TreeDataGridCellInfo cell = new(Row(arguments), Column(arguments));
                    if (cell.Column.Kind is not (TreeDataGridColumnKind.Text or TreeDataGridColumnKind.CheckBox) || !cell.Column.CanEdit(cell.Row.Item))
                    {
                        throw Error($"the cell '{cell.Column.HeaderText}' of the row {cell.Row.Path} can't be changed");
                    }

                    TreeDataGridCellEditStartingEventArgs e = new(cell.Row, cell.Column);
                    view.OnCellEditStarting(e);
                    object? value = arguments.GetValueOrDefault("value");
                    if (e.Cancel || !controller.Write(cell, value is bool or null ? value : Convert.ToString(value, cell.Column.Culture ?? CultureInfo.CurrentCulture)))
                    {
                        throw Error($"the application doesn't take '{value}' for '{cell.Column.HeaderText}'");
                    }

                    return Report(cell.Row, ("value", cell.Column.GetText(cell.Row)));
                }

            case "sort" when view.CanUserSortColumns:
                {
                    TreeDataGridColumnDefinition column = Column(arguments);
                    if (!column.CanSort)
                    {
                        throw Error($"the rows can't be ordered by '{column.HeaderText}'");
                    }

                    TreeDataGridSortDescription by = new(column, Flag(arguments, "descending") ? ListSortDirection.Descending : ListSortDirection.Ascending);
                    if (!controller.Sort(column, Flag(arguments, "add") ? [.. Source.SortDescriptions.Where(d => !d.IsFor(column)), by] : [by]))
                    {
                        throw Error("the application keeps the order as it is");
                    }

                    return Orders();
                }

            case "clear_sort" when view.CanUserSortColumns:
                controller.Sort(null, []);
                return Orders();
            case "move" when view.CanUserReorderRows:
                {
                    TreeDataGridRow row = Row(arguments), target = Row(arguments, "target");
                    string where = Convert.ToString(arguments.GetValueOrDefault("position"), CultureInfo.InvariantCulture) ?? string.Empty;
                    if (!Enum.TryParse(where, ignoreCase: true, out TreeDataGridDropPosition position) || position == TreeDataGridDropPosition.None)
                    {
                        throw Error($"no position '{where}': before, inside or after");
                    }

                    TreeDataGridRowDropEventArgs e = new([row], target, position);
                    if (Source.CanMoveRows([row], target, position))
                    {
                        view.OnRowDragOver(e);
                    }

                    if (!Source.CanMoveRows([row], target, position) || e.Position == TreeDataGridDropPosition.None || !controller.Drop([row], target, e.Position))
                    {
                        throw Error($"the row {row.Path} can't go there");
                    }

                    return Report(row);
                }

            default:
                throw Error($"unknown action '{action}'");
        }
    }

    private static Exception Error(string message) => new InvalidOperationException(message);

    private static bool Flag(IReadOnlyDictionary<string, object?> arguments, string name) => arguments.GetValueOrDefault(name) is true or "true" or "True";

    private object Orders() => new Dictionary<string, object?>
    {
        ["sorted_by"] = Source.SortDescriptions.Select(d => (d.SortMemberPath ?? d.Column?.HeaderText) + (d.Direction == ListSortDirection.Descending ? " descending" : string.Empty)).ToList(),
    };

    private static Dictionary<string, object?> Report(TreeDataGridRow row, params (string Key, object? Value)[] fields)
    {
        Dictionary<string, object?> report = new() { ["row"] = row.Path.ToString() };
        foreach ((string key, object? value) in fields)
        {
            report[key] = value;
        }

        return report;
    }

    private TreeDataGridColumnDefinition Column(IReadOnlyDictionary<string, object?> arguments)
    {
        string name = Convert.ToString(arguments.GetValueOrDefault("column"), CultureInfo.InvariantCulture) ?? string.Empty;
        return view.VisibleColumns.FirstOrDefault(c => c.Definition.HeaderText.Equals(name, StringComparison.CurrentCultureIgnoreCase) || c.Definition.AutomationId == name)?.Definition
            ?? throw Error($"no column '{name}' ({string.Join(", ", view.VisibleColumns.Select(c => c.Definition.HeaderText))})");
    }

    private TreeDataGridRow Shown(IReadOnlyDictionary<string, object?> arguments)
    {
        TreeDataGridRow row = Row(arguments);
        return Source.Reveal(row) ? row : throw Error($"the row {row.Path} is filtered out");
    }

    private TreeDataGridRow Row(IReadOnlyDictionary<string, object?> arguments, string parameter = "row")
    {
        string text = Convert.ToString(arguments.GetValueOrDefault(parameter), CultureInfo.InvariantCulture) ?? string.Empty;
        if (text.Length > 0 && text.Split('.').All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)) && Source.RowAt(TreeDataGridPath.Parse(text)) is { } at)
        {
            return at;
        }

        TreeDataGridColumnDefinition? first = view.VisibleColumns.FirstOrDefault(c => c.Definition.Kind == TreeDataGridColumnKind.Text)?.Definition;
        List<TreeDataGridRow> found = first is null ? [] : [.. Source.Rows.Where(r => first.GetText(r).Equals(text, StringComparison.CurrentCultureIgnoreCase)).Take(2)];
        return found.Count switch
        {
            1 => found[0],
            0 => throw Error($"no row '{text}' shows"),
            _ => throw Error($"several rows are called '{text}': use the path, such as {found[0].Path}"),
        };
    }

    internal AutomationDataPage GetData(int offset, int limit)
    {
        List<TreeDataGridColumnDefinition> columns = [.. view.VisibleColumns.Select(c => c.Definition).Where(c => c.HasCells)];
        List<IReadOnlyList<object?>> rows = [];
        foreach (TreeDataGridRow row in Source.Rows.Skip(Math.Max(0, offset)).Take(Math.Max(0, limit)))
        {
            rows.Add([row.Path.ToString(), row.Level, row.HasChildren ? row.ShowsChildren : null, row.IsSelected,
                .. columns.Select(c => c.Kind == TreeDataGridColumnKind.CheckBox ? c.GetValue(row) : c.Kind == TreeDataGridColumnKind.Template && c.Accessor is null ? c.TextSearchSelector?.Invoke(row.Item) : c.GetText(row))]);
        }

        return new AutomationDataPage(["Path", "Level", "Expanded", "Selected", .. columns.Select(c => c.HeaderText)], rows, Source.Rows.Count)
        {
            Details = new Dictionary<string, object?>
            {
                ["kind"] = "TreeDataGrid",
                ["note"] = "The rows are those that show. Expand one to see its children.",
                ["selection_unit"] = Source.SelectionUnit.ToString(),
                ["selection_mode"] = Source.SelectionMode.ToString(),
                ["sorted_by"] = ((Dictionary<string, object?>)Orders())["sorted_by"],
            },
        };
    }
}
