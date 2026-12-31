// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>The keys that a grid knows.</summary>
internal enum TreeDataGridKey
{
    None,
    Up,
    Down,

    /// <summary>To where the text goes: right, or left in a control from right to left.</summary>
    Forward,
    Backward,
    PageUp,
    PageDown,
    Home,
    End,
    Enter,
    Escape,
    Space,
    F2,
    F3,
    Tab,
    Plus,
    Minus,
    Multiply,
    A,
    C,
}

/// <summary>The keys that are held.</summary>
/// <param name="Shift">Shift.</param>
/// <param name="Command">Ctrl, on a Mac ⌘.</param>
/// <param name="Alt">Alt.</param>
internal readonly record struct TreeDataGridModifiers(bool Shift, bool Command, bool Alt);

/// <summary>What the controller asks a control for.</summary>
internal interface ITreeDataGridView
{
    TreeDataGridSource Source { get; }

    /// <summary>The columns that show, from the first to the last.</summary>
    IReadOnlyList<ITreeDataGridViewColumn> VisibleColumns { get; }

    /// <summary>How many rows a page has.</summary>
    int PageRows { get; }

    bool IsReadOnly { get; }

    bool CanUserReorderRows { get; }

    bool CanUserSortColumns { get; }

    bool CanUserResizeColumns { get; }

    bool AllowTriStateSorting { get; }

    bool CanUserResetSort { get; }

    bool IsTextSearchEnabled { get; }

    TreeDataGridActivationGestures RowActivationGestures { get; }

    void ScrollTo(TreeDataGridRow? row, ITreeDataGridViewColumn? column);

    /// <summary>Opens the editor of a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="text">What replaces the value, null to go on with it.</param>
    bool OpenEditor(TreeDataGridCellInfo cell, string? text);

    /// <summary>What the editor has: a text, or the value of a template that writes it itself.</summary>
    object? EditorValue { get; }

    void CloseEditor();

    void ShowEditorError(string message);

    void OnRowActivated(TreeDataGridRowEventArgs e);

    void OnColumnSorting(TreeDataGridSortingEventArgs e);

    void OnCellEditStarting(TreeDataGridCellEditStartingEventArgs e);

    void OnCellEditEnding(TreeDataGridCellEditEndingEventArgs e);

    void OnCellEditEnded(TreeDataGridCellEditStartingEventArgs e);

    void OnCellEditFailed(TreeDataGridCellEditFailedEventArgs e);

    void OnRowDragOver(TreeDataGridRowDropEventArgs e);

    void OnRowDrop(TreeDataGridRowDropEventArgs e);

    void SetClipboard(string text);

    /// <summary>Tells a screen reader something that can't be seen from the focus.</summary>
    void Announce(string text);

    /// <summary>Something looks different.</summary>
    void Redraw();
}

/// <summary>What a grid does when the user does something: the same in all stacks.</summary>
internal sealed class TreeDataGridController(ITreeDataGridView view)
{
    private string _typed = string.Empty;
    private long _typedAt;

    private TreeDataGridSource Source => view.Source;

    /// <summary>The cell that is being edited.</summary>
    internal TreeDataGridCellInfo? Edited { get; private set; }

    internal bool IsEditing => Edited is not null;

    internal ITreeDataGridViewColumn? ViewColumn(TreeDataGridColumnDefinition? definition) => view.VisibleColumns.FirstOrDefault(c => c.Definition == definition);

    /// <summary>The row that the keyboard is on, when it shows.</summary>
    internal TreeDataGridRow? Current => Source.CurrentRow is { Index: >= 0 } row ? row : Source.SelectedRows is [.., { Index: >= 0 } selected] ? selected : null;

    /// <summary>The column that the keyboard is on, when it shows.</summary>
    internal TreeDataGridColumnDefinition? CurrentColumn => ViewColumn(Source.CurrentColumn)?.Definition ?? view.VisibleColumns.FirstOrDefault(c => c.Definition.HasCells)?.Definition ?? (view.VisibleColumns.Count > 0 ? view.VisibleColumns[0].Definition : null);

    private bool SelectsCells => Source.SelectionUnit == TreeDataGridSelectionUnit.Cell;

    /// <summary>The column that has the arrows of the hierarchy.</summary>
    internal TreeDataGridColumnDefinition? ExpanderColumn => !Source.IsHierarchical ? null
        : view.VisibleColumns.FirstOrDefault(c => c.Definition.ShowsExpander)?.Definition ?? view.VisibleColumns.FirstOrDefault(c => c.Definition.HasCells)?.Definition;

    // ---- The pointer ----

    /// <summary>A click or tap on a cell.</summary>
    /// <param name="row">The row.</param>
    /// <param name="column">The column, null beside all.</param>
    /// <param name="keys">The keys that are held.</param>
    /// <param name="clicks">1, or 2 for the second one of a double click.</param>
    /// <param name="selected">Whether the row or cell was selected before the press.</param>
    /// <param name="onCheckBox">Whether it is on the box of a check box column.</param>
    internal void Click(TreeDataGridRow row, TreeDataGridColumnDefinition? column, TreeDataGridModifiers keys, int clicks, bool selected, bool onCheckBox)
    {
        if (keys != default)
        {
            return;
        }

        if (column is { Kind: TreeDataGridColumnKind.CheckBox } && onCheckBox)
        {
            ToggleCheck(new TreeDataGridCellInfo(row, column));
            return;
        }

        if (column is not null)
        {
            TreeDataGridEditGestures gestures = column.BeginEditGestures;
            bool tap = gestures.HasFlag(TreeDataGridEditGestures.Tap) && (selected || !gestures.HasFlag(TreeDataGridEditGestures.WhenSelected));
            if ((clicks == 2 ? gestures.HasFlag(TreeDataGridEditGestures.DoubleTap) || tap : tap) && column.Kind != TreeDataGridColumnKind.CheckBox && BeginEdit(new TreeDataGridCellInfo(row, column)))
            {
                return;
            }
        }

        if (view.RowActivationGestures.HasFlag(clicks == 2 ? TreeDataGridActivationGestures.DoubleTap : TreeDataGridActivationGestures.Tap))
        {
            Activate(row);
        }
    }

    internal void Activate(TreeDataGridRow row) => view.OnRowActivated(new TreeDataGridRowEventArgs(row));

    /// <summary>The user presses the arrow of a row.</summary>
    internal bool Toggle(TreeDataGridRow row) => Source.SetExpanded(row, !row.ShowsChildren, byUser: true);

    // ---- Headers ----

    /// <summary>The direction in which the rows are ordered by a column.</summary>
    internal ListSortDirection? DirectionOf(TreeDataGridColumnDefinition column) => Source.SortDescriptions.FirstOrDefault(d => d.IsFor(column))?.Direction;

    /// <summary>Which of several orders a column is, from 1; 0 when it is the only one or none.</summary>
    internal int OrderOf(TreeDataGridColumnDefinition column)
    {
        IReadOnlyList<TreeDataGridSortDescription> all = Source.SortDescriptions;
        for (int i = 0; i < all.Count && all.Count > 1; i++)
        {
            if (all[i].IsFor(column))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>A click on a header: orders by it, the other way round, and perhaps no more. Shift adds it to the others; Ctrl takes every order away.</summary>
    internal bool ClickHeader(TreeDataGridColumnDefinition column, TreeDataGridModifiers keys)
    {
        if (!view.CanUserSortColumns)
        {
            return false;
        }

        if (keys.Command)
        {
            if (!view.CanUserResetSort || !Source.IsSorted)
            {
                return false;
            }

            return Sort(null, []);
        }

        if (!column.CanSort)
        {
            return false;
        }

        List<TreeDataGridSortDescription> all = [.. Source.SortDescriptions];
        int index = all.FindIndex(d => d.IsFor(column));
        TreeDataGridSortDescription? next = index < 0 ? new(column)
            : all[index].Direction == ListSortDirection.Ascending ? new(column, ListSortDirection.Descending) { Comparer = all[index].Comparer }
            : column.AllowTriStateSorting ?? view.AllowTriStateSorting ? null
            : new(column) { Comparer = all[index].Comparer };
        if (!keys.Shift)
        {
            all = next is null ? [] : [next];
        }
        else if (index < 0)
        {
            all.Add(next!);
        }
        else if (next is null)
        {
            all.RemoveAt(index);
        }
        else
        {
            all[index] = next;
        }

        return Sort(column, all);
    }

    internal bool Sort(TreeDataGridColumnDefinition? column, IReadOnlyList<TreeDataGridSortDescription> descriptions)
    {
        EndEdit(cancel: false);
        TreeDataGridSortingEventArgs e = new(column, descriptions);
        view.OnColumnSorting(e);
        if (e.Cancel)
        {
            return false;
        }

        Source.SortBy(e.SortDescriptions);
        if (Current is { } current)
        {
            view.ScrollTo(current, null);
        }

        return true;
    }

    // ---- The keyboard ----

    /// <summary>A key. False when the grid has no use for it.</summary>
    internal bool KeyDown(TreeDataGridKey key, TreeDataGridModifiers keys)
    {
        if (key != TreeDataGridKey.Space || _typed.Length == 0)
        {
            _typed = string.Empty;
        }

        // The columns by keyboard: Ctrl with an arrow goes to another one, F3 orders by it, Ctrl with plus or minus changes its width.
        if (!keys.Alt)
        {
            switch (key)
            {
                case TreeDataGridKey.F3 when CurrentColumn is { } sorted:
                    return ClickHeader(sorted, keys);
                case TreeDataGridKey.Plus or TreeDataGridKey.Minus when keys.Command && ViewColumn(CurrentColumn) is { } resized:
                    return Resize(resized, resized.ActualWidth + (key == TreeDataGridKey.Plus ? 10 : -10));
                case TreeDataGridKey.Forward or TreeDataGridKey.Backward when keys.Command && !SelectsCells:
                    return GoToColumn(key == TreeDataGridKey.Forward ? 1 : -1);
            }
        }

        IReadOnlyList<TreeDataGridRow> rows = Source.Rows;
        if (rows.Count == 0)
        {
            return false;
        }

        TreeDataGridRow? current = Current;
        int row = current?.Index ?? -1;
        if (keys.Alt)
        {
            return current is not null && !keys.Command && !keys.Shift && MoveByKey(current, key);
        }

        switch (key)
        {
            case TreeDataGridKey.Down:
                return GoTo(keys.Command && SelectsCells ? rows.Count - 1 : Math.Min(rows.Count - 1, row + 1), 0, keys);
            case TreeDataGridKey.Up:
                return GoTo(keys.Command && SelectsCells ? 0 : row < 0 ? rows.Count - 1 : Math.Max(0, row - 1), 0, keys);
            case TreeDataGridKey.PageDown:
                return GoTo(Math.Min(rows.Count - 1, Math.Max(row, 0) + view.PageRows), 0, keys);
            case TreeDataGridKey.PageUp:
                return GoTo(Math.Max(0, row - view.PageRows), 0, keys);
            case TreeDataGridKey.Home when SelectsCells && !keys.Command:
                return GoTo(Math.Max(0, row), int.MinValue, keys);
            case TreeDataGridKey.End when SelectsCells && !keys.Command:
                return GoTo(Math.Max(0, row), int.MaxValue, keys);
            case TreeDataGridKey.Home:
                return GoTo(0, SelectsCells ? int.MinValue : 0, keys with { Command = false });
            case TreeDataGridKey.End:
                return GoTo(rows.Count - 1, SelectsCells ? int.MaxValue : 0, keys with { Command = false });
            case TreeDataGridKey.A when keys.Command && Source.SelectionMode == TreeDataGridSelectionMode.Multiple:
                Source.SelectAll();
                return true;
            case TreeDataGridKey.C when keys.Command:
                return Copy();
        }

        if (current is null)
        {
            return false;
        }

        TreeDataGridColumnDefinition? column = CurrentColumn;
        bool onExpander = !SelectsCells || column == ExpanderColumn;
        switch (key)
        {
            case TreeDataGridKey.Forward:
                if (onExpander && !keys.Shift && !current.ShowsChildren && current.HasChildren)
                {
                    return Toggle(current);
                }

                if (SelectsCells)
                {
                    return GoTo(row, keys.Command ? int.MaxValue : 1, keys with { Command = false });
                }

                return current.ShowsChildren && row + 1 < rows.Count && GoTo(row + 1, 0, keys);
            case TreeDataGridKey.Backward:
                if (onExpander && !keys.Shift && current.ShowsChildren)
                {
                    return Toggle(current);
                }

                if (SelectsCells)
                {
                    return GoTo(row, keys.Command ? int.MinValue : -1, keys with { Command = false });
                }

                return current.Parent is { Index: >= 0 } parent && GoTo(parent.Index, 0, keys);
            case TreeDataGridKey.Plus:
                return current.HasChildren && (current.ShowsChildren || Toggle(current));
            case TreeDataGridKey.Minus:
                return current.HasChildren && (!current.ShowsChildren || Toggle(current));
            case TreeDataGridKey.Multiply:
                if (!Source.IsHierarchical)
                {
                    return false;
                }

                foreach (TreeDataGridRow sibling in current.Owner.Rows.Where(r => r.Index >= 0 && r.HasChildren && !r.ShowsChildren).ToList())
                {
                    Toggle(sibling);
                }

                return true;
            case TreeDataGridKey.F2:
                return column is not null && EditFrom(current, column, TreeDataGridEditGestures.F2);
            case TreeDataGridKey.Enter:
                if (column is not null && column.BeginEditGestures.HasFlag(TreeDataGridEditGestures.Enter) && BeginEdit(new TreeDataGridCellInfo(current, column)))
                {
                    return true;
                }

                if (!view.RowActivationGestures.HasFlag(TreeDataGridActivationGestures.Enter))
                {
                    return false;
                }

                Activate(current);
                return true;
            case TreeDataGridKey.Space:
                if (_typed.Length > 0 && Environment.TickCount64 - _typedAt < 1000)
                {
                    // A text that is typed can have a space in it.
                    return Type(" ");
                }

                if (column is { Kind: TreeDataGridColumnKind.CheckBox } && ToggleCheck(new TreeDataGridCellInfo(current, column)))
                {
                    return true;
                }

                if (column is not null && column.BeginEditGestures.HasFlag(TreeDataGridEditGestures.Space) && BeginEdit(new TreeDataGridCellInfo(current, column)))
                {
                    return true;
                }

                Source.UserSelect(current, column, toggle: Source.SelectionMode == TreeDataGridSelectionMode.Multiple, extend: keys.Shift);
                view.Redraw();
                return true;
        }

        return false;
    }

    /// <summary>The user gives a column another width.</summary>
    internal bool Resize(ITreeDataGridViewColumn column, double width)
    {
        TreeDataGridColumnDefinition definition = column.Definition;
        if (!view.CanUserResizeColumns || !definition.CanUserResize)
        {
            return false;
        }

        definition.Width = Math.Round(TreeDataGridColumnLayout.Limit(definition, width));
        return true;
    }

    private bool GoToColumn(int step)
    {
        IReadOnlyList<ITreeDataGridViewColumn> columns = view.VisibleColumns;
        int index = 0;
        while (index < columns.Count && columns[index].Definition != CurrentColumn)
        {
            index++;
        }

        index += step;
        if (index < 0 || index >= columns.Count)
        {
            return true;
        }

        Source.CurrentColumn = columns[index].Definition;
        view.ScrollTo(Current, columns[index]);
        view.Announce(columns[index].Definition.HeaderText);
        view.Redraw();
        return true;
    }

    /// <summary>F2 with rows: the first cell that can be edited, when the one of the last click can't.</summary>
    private bool EditFrom(TreeDataGridRow row, TreeDataGridColumnDefinition column, TreeDataGridEditGestures gesture)
    {
        if (column.BeginEditGestures.HasFlag(gesture) && BeginEdit(new TreeDataGridCellInfo(row, column)))
        {
            return true;
        }

        return !SelectsCells && view.VisibleColumns.FirstOrDefault(c => c.Definition.BeginEditGestures.HasFlag(gesture) && c.Definition.Kind != TreeDataGridColumnKind.CheckBox && c.Definition.CanEdit(row.Item)) is { } first
            && first.Definition != column && BeginEdit(new TreeDataGridCellInfo(row, first.Definition));
    }

    private bool GoTo(int row, int step, TreeDataGridModifiers keys)
    {
        IReadOnlyList<ITreeDataGridViewColumn> columns = view.VisibleColumns;
        TreeDataGridColumnDefinition? column = CurrentColumn;
        if (step != 0 && columns.Count > 0)
        {
            int index = 0;
            while (index < columns.Count - 1 && columns[index].Definition != column)
            {
                index++;
            }

            column = columns[step == int.MinValue ? 0 : step == int.MaxValue ? columns.Count - 1 : Math.Clamp(index + step, 0, columns.Count - 1)].Definition;
        }

        TreeDataGridRow target = Source.Rows[row];
        if (keys.Command && !keys.Shift && !SelectsCells && Source.SelectionMode == TreeDataGridSelectionMode.Multiple)
        {
            // Ctrl moves without selecting.
            Source.CurrentRow = target;
        }
        else
        {
            Source.UserSelect(target, column, toggle: false, extend: keys.Shift && Source.SelectionMode == TreeDataGridSelectionMode.Multiple);
        }

        view.ScrollTo(target, SelectsCells ? ViewColumn(column) : null);
        view.Redraw();
        return true;
    }

    /// <summary>A character was typed: it replaces a value, or goes to the next row that begins with what was typed.</summary>
    internal bool Type(string text)
    {
        if (text.Length == 0 || char.IsControl(text[0]))
        {
            return false;
        }

        if (Current is { } current && CurrentColumn is { } column && column.BeginEditGestures.HasFlag(TreeDataGridEditGestures.Typing)
            && column.Kind == TreeDataGridColumnKind.Text && text != " " && BeginEdit(new TreeDataGridCellInfo(current, column), text))
        {
            return true;
        }

        if (!view.IsTextSearchEnabled)
        {
            return false;
        }

        long now = Environment.TickCount64;
        if (now - _typedAt >= 1000)
        {
            _typed = string.Empty;
        }

        if (text == " " && _typed.Length == 0)
        {
            return false;
        }

        _typedAt = now;

        // The same letter again: the next one with it.
        bool again = _typed.Length > 0 && _typed.Replace(text, string.Empty, StringComparison.CurrentCultureIgnoreCase).Length == 0;
        _typed += text;
        string wanted = again ? text : _typed;
        IReadOnlyList<TreeDataGridRow> rows = Source.Rows;
        if (SearchColumn(rows) is not { } searched)
        {
            return false;
        }

        int from = Current?.Index ?? -1;
        int start = Math.Max(0, from) + (wanted.Length == text.Length && from >= 0 ? 1 : 0);
        CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
        for (int i = 0; i < rows.Count; i++)
        {
            TreeDataGridRow row = rows[(start + i) % rows.Count];
            if (searched.GetSearchText(row) is { } found && compare.IsPrefix(found, wanted, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace))
            {
                Source.UserSelect(row, SelectsCells ? searched : Source.CurrentColumn, toggle: false, extend: false);
                view.ScrollTo(row, SelectsCells ? ViewColumn(searched) : null);
                view.Redraw();
                break;
            }
        }

        return true;
    }

    /// <summary>The column that the keyboard is on, or the first one with texts.</summary>
    private TreeDataGridColumnDefinition? SearchColumn(IReadOnlyList<TreeDataGridRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        return SelectsCells && CurrentColumn is { } current && current.GetSearchText(rows[0]) is not null ? current
            : view.VisibleColumns.FirstOrDefault(c => c.Definition.GetSearchText(rows[0]) is not null)?.Definition;
    }

    // ---- The clipboard ----

    /// <summary>The selected rows or cells as a table that a spreadsheet understands.</summary>
    internal string CopyText()
    {
        StringBuilder text = new();
        List<TreeDataGridRow> rows = [.. Source.SelectedRows.Where(r => r.Index >= 0).OrderBy(r => r.ShownIndex)];
        List<TreeDataGridColumnDefinition> columns = [.. view.VisibleColumns.Select(c => c.Definition)
            .Where(c => SelectsCells ? rows.Exists(r => r.Cells!.Contains(c)) : c.HasCells)];
        foreach (TreeDataGridRow row in rows)
        {
            for (int i = 0; i < columns.Count; i++)
            {
                if (i > 0)
                {
                    text.Append('\t');
                }

                if (!SelectsCells || row.Cells!.Contains(columns[i]))
                {
                    string cell = columns[i].Kind == TreeDataGridColumnKind.Template && columns[i].Accessor is null ? columns[i].TextSearchSelector?.Invoke(row.Item) ?? string.Empty : columns[i].GetText(row);
                    text.Append(cell.AsSpan().IndexOfAny("\t\r\n\"") >= 0 ? $"\"{cell.Replace("\"", "\"\"")}\"" : cell);
                }
            }

            text.Append(Environment.NewLine);
        }

        return text.ToString();
    }

    internal bool Copy()
    {
        if (CopyText() is not { Length: > 0 } text)
        {
            return false;
        }

        view.SetClipboard(text);
        return true;
    }

    // ---- Editing ----

    internal bool ToggleCheck(TreeDataGridCellInfo cell)
    {
        if (view.IsReadOnly || !cell.Column.CanEdit(cell.Row.Item) || !EndEdit(cancel: false))
        {
            return false;
        }

        bool? now = cell.Value as bool?;
        object? next = now switch
        {
            false => true,
            true => cell.Column.IsThreeState ? null : false,
            null => false,
        };
        return Starts(cell) && Write(cell, next);
    }

    private bool Starts(TreeDataGridCellInfo cell)
    {
        TreeDataGridCellEditStartingEventArgs e = new(cell.Row, cell.Column);
        view.OnCellEditStarting(e);
        return !e.Cancel;
    }

    /// <summary>Lets the user change a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="text">What replaces the value, null to go on with it.</param>
    internal bool BeginEdit(TreeDataGridCellInfo cell, string? text = null)
    {
        if (Edited == cell)
        {
            return true;
        }

        if (view.IsReadOnly || cell.Column.Kind == TreeDataGridColumnKind.CheckBox || !cell.Column.CanEdit(cell.Row.Item) || !EndEdit(cancel: false) || cell.Row.Index < 0 || !Starts(cell))
        {
            return false;
        }

        view.ScrollTo(cell.Row, ViewColumn(cell.Column));
        Source.CurrentRow = cell.Row;
        Source.CurrentColumn = cell.Column;
        Edited = cell;
        (cell.Row.Item as IEditableObject)?.BeginEdit();
        if (view.OpenEditor(cell, text))
        {
            return true;
        }

        (cell.Row.Item as IEditableObject)?.CancelEdit();
        Edited = null;
        return false;
    }

    /// <summary>Ends the editing.</summary>
    /// <returns>False when the item didn't take the value: the editor stays open.</returns>
    internal bool EndEdit(bool cancel)
    {
        if (Edited is not { } cell)
        {
            return true;
        }

        if (!cancel && cell.Row.IsInSource && cell.Column.IsEnabledFor(cell.Row.Item))
        {
            bool template = cell.Column.Kind == TreeDataGridColumnKind.Template;
            object? value = view.EditorValue;
            if (template)
            {
                // The template writes the item itself.
                TreeDataGridCellEditEndingEventArgs e = new(cell.Row, cell.Column, value);
                view.OnCellEditEnding(e);
                cancel = e.Cancel;
            }
            else if (value as string != cell.Column.GetEditText(cell.Row) && !Write(cell, value))
            {
                return Edited is null;
            }
        }

        if (Edited != cell)
        {
            // What the application did in between has ended it.
            return true;
        }

        Edited = null;
        if (cancel)
        {
            (cell.Row.Item as IEditableObject)?.CancelEdit();
        }
        else
        {
            (cell.Row.Item as IEditableObject)?.EndEdit();
        }

        view.CloseEditor();
        view.OnCellEditEnded(new TreeDataGridCellEditStartingEventArgs(cell.Row, cell.Column) { Cancel = cancel });
        view.Redraw();
        return true;
    }

    /// <summary>Gives an item a new value.</summary>
    internal bool Write(TreeDataGridCellInfo cell, object? value)
    {
        TreeDataGridCellEditEndingEventArgs e = new(cell.Row, cell.Column, value);
        view.OnCellEditEnding(e);
        if (e.Cancel)
        {
            if (Edited == cell)
            {
                EndEdit(cancel: true);
            }

            return false;
        }

        try
        {
            cell.Column.SetValue(cell.Row.Item, e.NewValue);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            TreeDataGridCellEditFailedEventArgs failed = new(cell.Row, cell.Column, e.NewValue, exception)
            {
                // The messages of converters are for programmers.
                Message = exception is FormatException or OverflowException ? SuiteText.Format("Grid_BadValue", e.NewValue ?? string.Empty) : exception.Message,
            };
            view.OnCellEditFailed(failed);
            if (Edited == cell)
            {
                view.ShowEditorError(failed.Message);
            }

            view.Announce(failed.Message);
            return false;
        }

        if (cell.Row.Item is not INotifyPropertyChanged)
        {
            Source.RowContentChanged(cell.Row, cell.Column.Accessor?.Path);
        }

        view.Redraw();
        return true;
    }

    /// <summary>A key in the editor. Enter and Escape end it, Tab goes on in the next cell.</summary>
    internal bool EditorKey(TreeDataGridKey key, TreeDataGridModifiers keys)
    {
        if (Edited is not { } cell || keys.Command || keys.Alt)
        {
            return false;
        }

        switch (key)
        {
            case TreeDataGridKey.Escape:
                EndEdit(cancel: true);
                return true;
            case TreeDataGridKey.Enter:
                EndEdit(cancel: false);
                return true;
            case TreeDataGridKey.Tab:
                if (EndEdit(cancel: false))
                {
                    EditNext(cell, keys.Shift ? -1 : 1);
                }

                return true;
            default:
                return false;
        }
    }

    private void EditNext(TreeDataGridCellInfo cell, int step)
    {
        IReadOnlyList<ITreeDataGridViewColumn> columns = view.VisibleColumns;
        int index = 0;
        while (index < columns.Count && columns[index].Definition != cell.Column)
        {
            index++;
        }

        // To the end of the row and on in the next one.
        int row = cell.Row.Index;
        for (int tries = 0; tries < columns.Count * 2 && row >= 0; tries++)
        {
            index += step;
            if (index < 0 || index >= columns.Count)
            {
                row += step;
                index = step > 0 ? 0 : columns.Count - 1;
            }

            if (row < 0 || row >= Source.Rows.Count)
            {
                return;
            }

            TreeDataGridCellInfo next = new(Source.Rows[row], columns[index].Definition);
            if (next.Column.Kind != TreeDataGridColumnKind.CheckBox && next.Column.CanEdit(next.Row.Item))
            {
                Source.UserSelect(next.Row, next.Column, toggle: false, extend: false);
                BeginEdit(next);
                return;
            }
        }
    }

    /// <summary>Something has changed around the cell that is edited: it may be gone, or no longer be usable.</summary>
    internal void CheckEdit()
    {
        if (Edited is { } cell && (cell.Row.Index < 0 || !cell.Row.IsInSource || ViewColumn(cell.Column) is null || !cell.Column.CanEdit(cell.Row.Item) || view.IsReadOnly))
        {
            EndEdit(cancel: true);
        }
    }

    // ---- Moving rows ----

    /// <summary>The rows that a drag from a row takes: all that are selected when it is one of them.</summary>
    internal List<TreeDataGridRow> RowsToDrag(TreeDataGridRow row) => row.Selected && !SelectsCells ? Source.WithoutDescendants(Source.SelectedRows) : [row];

    /// <summary>Where dragged rows would go.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="target">The row under the pointer, null below the last one.</param>
    /// <param name="part">How far down in it the pointer is, from 0 to 1.</param>
    internal TreeDataGridRowDropEventArgs PlaceAt(IReadOnlyList<TreeDataGridRow> rows, TreeDataGridRow? target, double part)
    {
        TreeDataGridDropPosition position = target is null ? TreeDataGridDropPosition.After
            : Source.IsHierarchical && (Source.IsSorted || (part >= 0.25 && part <= 0.75)) && Source.CanMoveRows(rows, target, TreeDataGridDropPosition.Inside) ? TreeDataGridDropPosition.Inside
            : part < 0.5 ? TreeDataGridDropPosition.Before : TreeDataGridDropPosition.After;
        if (!Source.CanMoveRows(rows, target, position))
        {
            position = TreeDataGridDropPosition.None;
        }

        TreeDataGridRowDropEventArgs e = new(rows, target, position);
        view.OnRowDragOver(e);
        return e;
    }

    /// <summary>The user drops rows at a place that <see cref="PlaceAt"/> gave.</summary>
    internal bool Drop(IReadOnlyList<TreeDataGridRow> rows, TreeDataGridRow? target, TreeDataGridDropPosition position)
    {
        if (position == TreeDataGridDropPosition.None)
        {
            return false;
        }

        EndEdit(cancel: false);
        TreeDataGridRowDropEventArgs e = new(rows, target, position);
        view.OnRowDrop(e);
        return e.Handled || (e.Position != TreeDataGridDropPosition.None && Source.MoveRows(rows, target, e.Position));
    }

    /// <summary>Alt and an arrow: up and down among the siblings, in and out of the row above.</summary>
    private bool MoveByKey(TreeDataGridRow row, TreeDataGridKey key)
    {
        if (!view.CanUserReorderRows || key is not (TreeDataGridKey.Up or TreeDataGridKey.Down or TreeDataGridKey.Forward or TreeDataGridKey.Backward))
        {
            return false;
        }

        List<TreeDataGridRow> siblings = [.. row.Owner.Rows.Where(r => r.PassesFilter || !Source.IsFiltering)];
        int index = siblings.IndexOf(row);
        (TreeDataGridRow? Target, TreeDataGridDropPosition Position) place = key switch
        {
            TreeDataGridKey.Up when index > 0 => (siblings[index - 1], TreeDataGridDropPosition.Before),
            TreeDataGridKey.Down when index < siblings.Count - 1 => (siblings[index + 1], TreeDataGridDropPosition.After),
            TreeDataGridKey.Backward when row.Parent is { } parent => (parent, TreeDataGridDropPosition.After),
            TreeDataGridKey.Forward when index > 0 => (siblings[index - 1], TreeDataGridDropPosition.Inside),
            _ => default,
        };
        if (place.Target is null || !Source.CanMoveRows([row], place.Target, place.Position))
        {
            return true;
        }

        TreeDataGridRowDropEventArgs e = new([row], place.Target, place.Position);
        view.OnRowDragOver(e);
        if (Drop([row], place.Target, e.Position))
        {
            Source.CurrentRow = row;
            if (row.IsInSource)
            {
                view.ScrollTo(row, null);
                view.Announce(SuiteText.Format("Grid_Moved", row.Index + 1));
            }
        }

        return true;
    }
}
