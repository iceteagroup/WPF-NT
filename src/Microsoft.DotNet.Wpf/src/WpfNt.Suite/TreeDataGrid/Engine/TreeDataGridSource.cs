// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq.Expressions;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>
///  The rows of a <see cref="TreeDataGrid"/>: the items of the application, flat or as a hierarchy, with their order, filter,
///  open rows and selection. It needs no control, so that a view model can own one and several controls can show it; a control
///  with items of its own makes one itself. Collections and items that tell of their changes are followed, also from other
///  threads once a control shows the source.
/// </summary>
public class TreeDataGridSource : IDisposable
{
    /// <summary>Stands for a null in a collection.</summary>
    internal static readonly object NullItem = new EmptyItem();

    private sealed class EmptyItem
    {
        public override string ToString() => string.Empty;
    }

    private readonly TreeDataGridLevel _top;
    private readonly List<(Func<bool> MustSwitch, Action<Action> Run)> _threads = [];
    private List<TreeDataGridRow> _shown = [];
    private bool _shownIsOld;
    private Func<object, IEnumerable?>? _children;
    private Func<object, bool>? _hasChildren;
    private TreeDataGridAccessor? _expanded;
    private Func<object, bool>? _filter;
    private List<TreeDataGridSortDescription> _sort = [];
    private Dictionary<object, Queue<TreeDataGridRow>>? _moving;

    /// <summary>Creates a source.</summary>
    /// <param name="items">The items at the top.</param>
    /// <param name="children">Finds the children of an item; null for rows without a hierarchy.</param>
    public TreeDataGridSource(IEnumerable? items = null, Func<object, IEnumerable?>? children = null)
    {
        _children = children;
        _top = new TreeDataGridLevel(this, null);
        Columns = new ObservableCollection<TreeDataGridColumnDefinition>();
        if (items is not null)
        {
            Items = items;
        }
    }

    /// <summary>The columns, for a control that has none of its own.</summary>
    public ObservableCollection<TreeDataGridColumnDefinition> Columns { get; }

    /// <summary>Rows came, went, moved, opened or closed.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>A value of a row has changed.</summary>
    public event EventHandler<TreeDataGridRowEventArgs>? RowChanged;

    /// <summary>The order of the rows is another one.</summary>
    public event EventHandler? SortChanged;

    /// <summary>Other rows or cells are selected.</summary>
    public event EventHandler<TreeDataGridSelectionChangedEventArgs>? SelectionChanged;

    /// <summary>The user expands a row.</summary>
    public event EventHandler<TreeDataGridRowCancelEventArgs>? RowExpanding;

    /// <summary>A row was expanded.</summary>
    public event EventHandler<TreeDataGridRowEventArgs>? RowExpanded;

    /// <summary>The user collapses a row.</summary>
    public event EventHandler<TreeDataGridRowCancelEventArgs>? RowCollapsing;

    /// <summary>A row was collapsed.</summary>
    public event EventHandler<TreeDataGridRowEventArgs>? RowCollapsed;

    // ---- Items ----

    /// <summary>The items at the top.</summary>
    public IEnumerable? Items
    {
        get => _top.Items;
        set
        {
            if (value is IListSource { ContainsListCollection: false } list and not IList)
            {
                // (a DataTable)
                value = list.GetList();
            }

            if (ReferenceEquals(value, _top.Items))
            {
                return;
            }

            if (!PreserveSelectionOnSourceReset)
            {
                ClearSelection();
            }

            _top.SetItems(value);
        }
    }

    /// <summary>Finds the children of an item; null for rows without a hierarchy. They are asked for when a row is opened.</summary>
    public Func<object, IEnumerable?>? ChildrenSelector
    {
        get => _children;
        set
        {
            _children = value;
            Rebuild();
        }
    }

    /// <summary>
    ///  Says whether an item has children without reading them, null to look at the children. For hierarchies where reading
    ///  them is slow, such as folders on a disk.
    /// </summary>
    public Func<object, bool>? HasChildrenSelector
    {
        get => _hasChildren;
        set
        {
            _hasChildren = value;
            ForEachRow(r => r.ForgetChildCount());
            NoteRowsChanged();
        }
    }

    /// <summary>Reads and writes in the items whether they are expanded, null when the rows alone know it.</summary>
    public TreeDataGridAccessor? ExpandedAccessor
    {
        get => _expanded;
        set
        {
            _expanded = value;
            foreach (TreeDataGridRow row in MadeRows().ToList())
            {
                row.ExpansionWatch?.End();
                row.ExpansionWatch = null;
                FollowExpansion(row);
            }
        }
    }

    /// <summary>Whether rows can have children.</summary>
    public bool IsHierarchical => _children is not null;

    /// <summary>The rows that show, from the top down.</summary>
    public IReadOnlyList<TreeDataGridRow> Rows => ShownRows;

    internal List<TreeDataGridRow> ShownRows
    {
        get
        {
            if (_shownIsOld)
            {
                _shownIsOld = false;
                foreach (TreeDataGridRow row in _shown)
                {
                    row.ShownIndex = -1;
                }

                // A new list: who goes through the old one isn't disturbed.
                _shown = new List<TreeDataGridRow>(_shown.Count + 16);
                Show(_top);
            }

            return _shown;
        }
    }

    private void Show(TreeDataGridLevel level)
    {
        foreach (TreeDataGridRow row in level.Sorted ?? level.Rows)
        {
            if (row.Item == NullItem || (IsFiltering && !row.PassesFilter))
            {
                continue;
            }

            row.ShownIndex = _shown.Count;
            _shown.Add(row);
            if (row.ShowsChildren)
            {
                Show(row.Children!);
            }
        }
    }

    private void NoteRowsChanged()
    {
        _shownIsOld = true;
        if (_moving is null)
        {
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Rebuild()
    {
        IEnumerable? items = _top.Items;
        _top.SetItems(null);
        _top.SetItems(items);
    }

    /// <summary>The rows that exist: those of rows that were never opened don't.</summary>
    private IEnumerable<TreeDataGridRow> MadeRows()
    {
        Stack<TreeDataGridRow> open = new(Enumerable.Reverse(_top.Rows));
        while (open.TryPop(out TreeDataGridRow? row))
        {
            if (row.Item == NullItem)
            {
                continue;
            }

            yield return row;
            for (int i = (row.Children?.Rows.Count ?? 0) - 1; i >= 0; i--)
            {
                open.Push(row.Children!.Rows[i]);
            }
        }
    }

    private void ForEachRow(Action<TreeDataGridRow> action)
    {
        foreach (TreeDataGridRow row in MadeRows())
        {
            action(row);
        }
    }

    internal bool AsksForChildren(TreeDataGridRow row)
    {
        if (_children is null || row.Item == NullItem)
        {
            return false;
        }

        if (row.Children is not null)
        {
            return row.Children.Rows.Count > 0;
        }

        if (_hasChildren is not null)
        {
            return _hasChildren(row.Item);
        }

        IEnumerable? children = row.UnreadChildren is { } unread ? unread.Items : _children(row.Item);
        if (children is not null && row.UnreadChildren is null)
        {
            TreeDataGridLevel level = new(this, row);
            row.UnreadChildren = level.FollowOnly(children) ? level : null;
        }

        return children switch
        {
            null => false,
            ICollection collection => collection.Count > 0,
            _ => children.Cast<object?>().Any(),
        };
    }

    internal TreeDataGridLevel? MakeChildren(TreeDataGridRow row)
    {
        if (row.Children is null && _children is not null && row.Item != NullItem && _children(row.Item) is { } items)
        {
            row.UnreadChildren?.Leave();
            row.UnreadChildren = null;
            row.Children = new TreeDataGridLevel(this, row);
            row.Children.SetItems(items);
            row.ForgetChildCount();
        }

        return row.Children;
    }

    // ---- What the levels tell ----

    /// <summary>The first child of a row that was never opened came, or the last one went.</summary>
    internal void UnreadChildrenChanged(TreeDataGridRow row)
    {
        bool had = row.HasChildren;
        row.ForgetChildCount();
        if (row.HasChildren != had)
        {
            ReadExpansion(row);
            RowChanged?.Invoke(this, new TreeDataGridRowEventArgs(row));
        }
    }

    internal void LevelChanged(TreeDataGridLevel level)
    {
        level.Parent?.ForgetChildCount();
        if (IsFiltering)
        {
            FilterLevel(level);
            for (TreeDataGridRow? above = level.Parent; above is not null; above = above.Parent)
            {
                above.PassesFilter = above.MatchesFilter || above.Children!.Rows.Exists(r => r.PassesFilter);
            }
        }

        if (level.Parent is { Children.Rows.Count: 0 } closed && closed.Children == level)
        {
            // Without children it isn't open, and a first one doesn't open it.
            closed.Expanded = false;
            level.WasEmpty = true;
        }
        else if (level.WasEmpty && level.Parent is { } parent)
        {
            // Unless its item says that it is open.
            level.WasEmpty = false;
            ReadExpansion(parent);
        }

        NoteRowsChanged();
        DropLostSelection();
    }

    internal void RowCame(TreeDataGridRow row) => FollowExpansion(row);

    internal void RowLeft(TreeDataGridRow row)
    {
        row.ShownIndex = -1;
        _lost |= row.Selected;
        if (CurrentRow == row)
        {
            CurrentRow = null;
        }

        if (AnchorRow == row)
        {
            AnchorRow = null;
        }
    }

    private void FollowExpansion(TreeDataGridRow row)
    {
        if (_expanded is null || _children is null || row.ExpansionWatch is not null || row.Item == NullItem)
        {
            return;
        }

        row.ExpansionWatch = new TreeDataGridItemWatch(row, [_expanded.Segments], all: false, static (source, row, _) => source.ReadExpansion(row));
        ReadExpansion(row);
    }

    private void ReadExpansion(TreeDataGridRow row)
    {
        if (_expanded?.GetValue(row.Item) is bool expanded && expanded != row.Expanded)
        {
            SetExpanded(row, expanded, byUser: false);
        }
    }

    /// <summary>An item has changed: its values, perhaps also its children.</summary>
    internal void RowContentChanged(TreeDataGridRow row, string? property)
    {
        if (row.Children is { } children && _children is not null)
        {
            IEnumerable? now = _children(row.Item);
            if (now is ICollection && !ReferenceEquals(now, children.Items))
            {
                children.SetItems(now);
            }
            else if (now is null)
            {
                children.SetItems(null);
            }
        }
        else if (_children is not null)
        {
            row.UnreadChildren?.Leave();
            row.UnreadChildren = null;
            row.ForgetChildCount();
        }

        RowChanged?.Invoke(this, new TreeDataGridRowEventArgs(row));
    }

    // ---- Threads ----

    /// <summary>A control that shows the source says how to come to its thread.</summary>
    internal void Attach(Func<bool> mustSwitch, Action<Action> run) => _threads.Add((mustSwitch, run));

    internal void Detach(Func<bool> mustSwitch) => _threads.RemoveAll(t => t.MustSwitch == mustSwitch);

    internal bool MustSwitchThread => _threads.Count > 0 && _threads[0].MustSwitch();

    internal void OnOwnThread(Action action) => _threads[0].Run(action);

    // ---- Opening and closing ----

    internal bool SetExpanded(TreeDataGridRow row, bool expanded, bool byUser)
    {
        bool shows = IsFiltering ? row.FilterExpanded : row.Expanded;
        if (expanded == shows && (!IsFiltering || expanded == row.Expanded))
        {
            return false;
        }

        // (code also opens one whose children are filtered out)
        if (expanded && !(byUser ? row.HasChildren : AsksForChildren(row)))
        {
            return false;
        }

        if (byUser)
        {
            TreeDataGridRowCancelEventArgs e = new(row);
            (expanded ? RowExpanding : RowCollapsing)?.Invoke(this, e);
            if (e.Cancel)
            {
                return false;
            }
        }

        if (expanded && MakeChildren(row) is not { Rows.Count: > 0 })
        {
            // HasChildrenSelector said yes, but there are none.
            row.ForgetChildCount();
            NoteRowsChanged();
            return false;
        }

        row.FilterExpanded = expanded;
        row.Expanded = expanded;
        if (_expanded is not null && _expanded.CanWrite(row.Item) && !Equals(_expanded.GetValue(row.Item), expanded))
        {
            _expanded.SetValue(row.Item, expanded);
        }

        NoteRowsChanged();
        if (!expanded && CurrentRow is { } current && current.IsDescendantOf(row))
        {
            // The keyboard doesn't stay in what is closed.
            CurrentRow = row;
            if (byUser && SelectionMode != TreeDataGridSelectionMode.None && _selected.Exists(r => r.IsDescendantOf(row)))
            {
                UserSelect(row, CurrentColumn, toggle: false, extend: false);
            }
        }

        (expanded ? RowExpanded : RowCollapsed)?.Invoke(this, new TreeDataGridRowEventArgs(row));
        return true;
    }

    /// <summary>Opens a row.</summary>
    public bool Expand(TreeDataGridRow row) => SetExpanded(Check(row), true, byUser: false);

    /// <summary>Closes a row.</summary>
    public bool Collapse(TreeDataGridRow row) => SetExpanded(Check(row), false, byUser: false);

    /// <summary>Opens a row and everything below it, or all rows.</summary>
    /// <param name="row">The row, null for all.</param>
    /// <param name="levels">How many levels, to stay away from the end of a hierarchy without one.</param>
    public void ExpandAll(TreeDataGridRow? row = null, int levels = int.MaxValue)
    {
        Many(() =>
        {
            Open(row is null ? _top.Rows : [Check(row)], levels);

            void Open(IEnumerable<TreeDataGridRow> rows, int left)
            {
                if (left <= 0)
                {
                    return;
                }

                foreach (TreeDataGridRow r in rows.ToList())
                {
                    if (r.Item != NullItem && r.HasChildren)
                    {
                        SetExpanded(r, true, byUser: false);
                        Open(r.Children?.Rows ?? [], left - 1);
                    }
                }
            }
        });
    }

    /// <summary>Closes a row and everything below it, or all rows.</summary>
    public void CollapseAll(TreeDataGridRow? row = null) => Many(() =>
    {
        foreach (TreeDataGridRow r in MadeRows().Where(r => r.Expanded && (row is null || r == row || r.IsDescendantOf(row))).Reverse().ToList())
        {
            SetExpanded(r, false, byUser: false);
        }
    });

    /// <summary>Several changes, told once.</summary>
    private void Many(Action change)
    {
        bool outer = _moving is null;
        _moving ??= new(TreeDataGridItemComparer.Instance);
        try
        {
            change();
        }
        finally
        {
            if (outer)
            {
                _moving = null;
                NoteRowsChanged();
                DropLostSelection();
            }
        }
    }

    /// <summary>Opens the rows above a row, so that it shows. It can't when it was filtered out.</summary>
    public bool Reveal(TreeDataGridRow row)
    {
        Check(row);
        for (TreeDataGridRow? above = row.Parent; above is not null; above = above.Parent)
        {
            SetExpanded(above, true, byUser: false);
        }

        return row.Index >= 0;
    }

    private TreeDataGridRow Check(TreeDataGridRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Source == this ? row : throw new ArgumentException("The row is in another source.", nameof(row));
    }

    // ---- Finding ----

    /// <summary>The row of an item, also when it doesn't show; null when it isn't in the source.</summary>
    public TreeDataGridRow? FindRow(object? item)
    {
        if (item is null)
        {
            return null;
        }

        // First among the rows that exist, then in the whole hierarchy.
        TreeDataGridItemComparer same = TreeDataGridItemComparer.Instance;
        return MadeRows().FirstOrDefault(r => same.Equals(r.Item, item)) ?? (_children is null ? null : FindBelow(_top.Rows));

        TreeDataGridRow? FindBelow(List<TreeDataGridRow> rows)
        {
            // Without making rows of all the others: only those on the way are made.
            foreach (TreeDataGridRow row in rows)
            {
                if (row.Item != NullItem && Indexes(row.Item, 0) is { } path)
                {
                    TreeDataGridRow? found = row;
                    foreach (int index in path)
                    {
                        found = found is null ? null : MakeChildren(found)?.Rows.ElementAtOrDefault(index);
                    }

                    return found;
                }
            }

            return null;
        }

        List<int>? Indexes(object at, int depth)
        {
            if (depth > 200 || _children!(at) is not { } children)
            {
                return null;
            }

            int index = 0;
            foreach (object? child in children)
            {
                if (child is not null)
                {
                    if (same.Equals(child, item))
                    {
                        return [index];
                    }

                    if (Indexes(child, depth + 1) is { } below)
                    {
                        below.Insert(0, index);
                        return below;
                    }
                }

                index++;
            }

            return null;
        }
    }

    /// <summary>Where an item is in the hierarchy of the application, also below closed rows; empty when it isn't in the source.</summary>
    public TreeDataGridPath FindPath(object? item) => FindRow(item)?.Path ?? default;

    /// <summary>The row at a place of the hierarchy, null when there is none.</summary>
    public TreeDataGridRow? RowAt(TreeDataGridPath path)
    {
        TreeDataGridRow? row = null;
        for (int i = 0; i < path.Count; i++)
        {
            List<TreeDataGridRow>? rows = i == 0 ? _top.Rows : MakeChildren(row!)?.Rows;
            row = rows is not null && path[i] >= 0 && path[i] < rows.Count ? rows[path[i]] : null;
            if (row is null || row.Item == NullItem)
            {
                return null;
            }
        }

        return row;
    }

    // ---- The order ----

    /// <summary>What the rows are ordered by, the most important first. Siblings are ordered among themselves.</summary>
    public IReadOnlyList<TreeDataGridSortDescription> SortDescriptions => _sort;

    /// <summary>Whether the rows are in another order than the items of the application.</summary>
    public bool IsSorted => _sort.Count > 0;

    internal (TreeDataGridAccessor Accessor, IComparer Comparer, int Sign)[] SortKeys { get; private set; } = [];

    /// <summary>Orders the rows. The collections of the application stay as they are.</summary>
    public void SortBy(params IReadOnlyList<TreeDataGridSortDescription> descriptions)
    {
        ArgumentNullException.ThrowIfNull(descriptions);
        _sort = [.. descriptions];
        SortKeys = [.. _sort.Where(d => d.Accessor is not null).Select(d => (d.Accessor!, d.EffectiveComparer ?? TreeDataGridValueComparer.Instance, d.Direction == ListSortDirection.Ascending ? 1 : -1))];
        _top.SortAll();
        NoteRowsChanged();
        SortChanged?.Invoke(this, EventArgs.Empty);
        (_resetSortCommand as TreeDataGridCommand)?.NoteChanged();
    }

    /// <summary>The rows go back to the order of the application.</summary>
    public void ClearSort()
    {
        if (_sort.Count > 0)
        {
            SortBy();
        }
    }

    /// <summary>Orders the rows again, after values have changed. Changed values don't move a row by themselves.</summary>
    public void RefreshSort()
    {
        if (_sort.Count > 0)
        {
            SortBy(_sort);
        }
    }

    private System.Windows.Input.ICommand? _sortCommand, _resetSortCommand;

    /// <summary>
    ///  Orders the rows, for a button or a menu: its parameter is a property path, a column or a
    ///  <see cref="TreeDataGridSortDescription"/>. The first two order the other way round when it is run again.
    /// </summary>
    public System.Windows.Input.ICommand SortCommand => _sortCommand ??= new TreeDataGridCommand(parameter =>
    {
        TreeDataGridSortDescription by = parameter switch
        {
            TreeDataGridSortDescription description => description,
            TreeDataGridColumnDefinition column => new(column),
            _ => new((string)parameter!),
        };
        if (parameter is not TreeDataGridSortDescription && _sort is [{ Direction: ListSortDirection.Ascending } now] && now.SortMemberPath == by.SortMemberPath && now.Column == by.Column)
        {
            by.Direction = ListSortDirection.Descending;
        }

        SortBy(by);
    }, parameter => parameter is TreeDataGridSortDescription or TreeDataGridColumnDefinition or string { Length: > 0 });

    /// <summary>The rows go back to the order of the application, for a button or a menu.</summary>
    public System.Windows.Input.ICommand ResetSortCommand => _resetSortCommand ??= new TreeDataGridCommand(_ => ClearSort(), _ => IsSorted);

    // ---- The filter ----

    /// <summary>
    ///  Which items show, null for all. Those above one that shows do too, and are opened; what the user had opened comes back
    ///  afterwards. The whole hierarchy is read for it.
    /// </summary>
    public Func<object, bool>? Filter
    {
        get => _filter;
        set
        {
            if (_filter == value)
            {
                return;
            }

            _filter = value;
            RefreshFilter();
        }
    }

    internal bool IsFiltering => _filter is not null;

    /// <summary>Asks <see cref="Filter"/> again, after values have changed.</summary>
    public void RefreshFilter()
    {
        if (_filter is not null)
        {
            Many(() => FilterLevel(_top));
        }
        else
        {
            NoteRowsChanged();
        }

        if (CurrentRow is { Index: < 0 })
        {
            CurrentRow = null;
        }
    }

    private bool FilterLevel(TreeDataGridLevel level)
    {
        bool any = false;
        for (int i = 0; i < level.Rows.Count; i++)
        {
            TreeDataGridRow row = level.Rows[i];
            if (row.Item == NullItem)
            {
                continue;
            }

            row.MatchesFilter = _filter!(row.Item);
            bool below = MakeChildren(row) is { } children && FilterLevel(children);
            row.FilterExpanded = below;
            row.PassesFilter = row.MatchesFilter || below;
            any |= row.PassesFilter;
        }

        return any;
    }

    // ---- Selection ----

    private List<TreeDataGridRow> _selected = [];
    private TreeDataGridSelectionMode _mode = TreeDataGridSelectionMode.Single;
    private TreeDataGridSelectionUnit _unit;
    private bool _lost;

    /// <summary>The row that the keyboard is on.</summary>
    internal TreeDataGridRow? CurrentRow { get; set; }

    /// <summary>The column that the keyboard is on.</summary>
    internal TreeDataGridColumnDefinition? CurrentColumn { get; set; }

    internal TreeDataGridRow? AnchorRow { get; set; }

    internal TreeDataGridColumnDefinition? AnchorColumn { get; set; }

    /// <summary>The columns of the control that is being used, from the first to the last that shows.</summary>
    internal Func<IReadOnlyList<TreeDataGridColumnDefinition>>? ColumnOrder { get; set; }

    /// <summary>Whether a selected item stays selected when its collection was filled again, or replaced by one that has it too.</summary>
    public bool PreserveSelectionOnSourceReset { get; set; } = true;

    /// <summary>How much can be selected.</summary>
    public TreeDataGridSelectionMode SelectionMode
    {
        get => _mode;
        set
        {
            _mode = value;
            if (value == TreeDataGridSelectionMode.None)
            {
                Select([]);
            }
            else if (value == TreeDataGridSelectionMode.Single && (_selected.Count > 1 || _selected is [{ Cells.Count: > 1 }]))
            {
                TreeDataGridRow last = _selected[^1];
                Select([(last, last.Cells is null ? null : One(last.Cells.Last()))]);
            }
        }
    }

    /// <summary>Whether rows or cells are selected.</summary>
    public TreeDataGridSelectionUnit SelectionUnit
    {
        get => _unit;
        set
        {
            if (_unit != value)
            {
                Select([]);
                _unit = value;
            }
        }
    }

    /// <summary>The selected rows, in the order in which they were selected. When cells are selected: the rows of those.</summary>
    public IReadOnlyList<TreeDataGridRow> SelectedRows => _selected;

    /// <summary>The items of <see cref="SelectedRows"/>.</summary>
    public IReadOnlyList<object> SelectedItems => _selected.ConvertAll(r => r.Item);

    /// <summary>The item that was selected last, null for none. Setting it selects only this item, also below a closed row.</summary>
    public object? SelectedItem
    {
        get => _selected.Count > 0 ? _selected[^1].Item : null;
        set
        {
            if (value is null)
            {
                ClearSelection();
            }
            else if (FindRow(value) is { } row)
            {
                SelectRows([row]);
            }
        }
    }

    /// <summary>The selected cells, row by row.</summary>
    public IReadOnlyList<TreeDataGridCellInfo> SelectedCells => CellsOf(_selected.Select(r => (r, r.Cells)));

    private static List<TreeDataGridCellInfo> CellsOf(IEnumerable<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> rows)
        => [.. rows.SelectMany(r => (r.Cells ?? (IEnumerable<TreeDataGridColumnDefinition>)[]).Select(c => new TreeDataGridCellInfo(r.Row, c)))];

    /// <summary>Whether a cell is selected: itself, or with its row.</summary>
    public bool IsCellSelected(TreeDataGridRow row, TreeDataGridColumnDefinition column)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Selected && (_unit == TreeDataGridSelectionUnit.Row || row.Cells?.Contains(column) == true);
    }

    private static IReadOnlySet<TreeDataGridColumnDefinition> One(TreeDataGridColumnDefinition column) => new HashSet<TreeDataGridColumnDefinition> { column };

    private IReadOnlyList<TreeDataGridColumnDefinition> OrderedColumns => ColumnOrder?.Invoke() ?? [.. Columns.Where(c => c.IsVisible)];

    /// <summary>Selects these rows and no others. When cells are selected: all their cells.</summary>
    public void SelectRows(IEnumerable<TreeDataGridRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<TreeDataGridRow> list = [.. rows.Distinct().Select(Check).Where(r => r.IsInSource)];
        if (_mode == TreeDataGridSelectionMode.None)
        {
            return;
        }

        if (_mode == TreeDataGridSelectionMode.Single && list.Count > 1)
        {
            list.RemoveRange(1, list.Count - 1);
        }

        IReadOnlySet<TreeDataGridColumnDefinition>? cells = null;
        if (_unit == TreeDataGridSelectionUnit.Cell)
        {
            IReadOnlyList<TreeDataGridColumnDefinition> columns = OrderedColumns;
            if (columns.Count == 0)
            {
                return;
            }

            cells = _mode == TreeDataGridSelectionMode.Single ? One(CurrentColumn ?? columns[0]) : new HashSet<TreeDataGridColumnDefinition>(columns);
        }

        if (list.Count > 0)
        {
            CurrentRow = AnchorRow = list[^1];
        }

        Select(list.ConvertAll(r => (r, cells)));
    }

    /// <summary>Selects the rows of these items and no others.</summary>
    public void SelectItems(IEnumerable<object> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        List<object> wanted = [.. items];
        if (wanted.Count <= 4)
        {
            SelectRows(wanted.Select(FindRow).OfType<TreeDataGridRow>());
            return;
        }

        // Many are found in one go.
        Dictionary<object, TreeDataGridRow> made = new(TreeDataGridItemComparer.Instance);
        ForEachRow(r => made.TryAdd(r.Item, r));
        SelectRows(wanted.Select(i => made.GetValueOrDefault(i) ?? (_children is null ? null : FindRow(i))).OfType<TreeDataGridRow>());
    }

    /// <summary>Selects the cells between two corners, in the order in which rows and columns show.</summary>
    /// <param name="first">One corner.</param>
    /// <param name="last">The other corner.</param>
    /// <param name="add">Whether the others stay selected.</param>
    public void SelectCells(TreeDataGridCellInfo first, TreeDataGridCellInfo last, bool add = false)
    {
        if (_unit != TreeDataGridSelectionUnit.Cell || _mode == TreeDataGridSelectionMode.None)
        {
            throw new InvalidOperationException("Cells can't be selected: see SelectionUnit and SelectionMode.");
        }

        if (_mode == TreeDataGridSelectionMode.Single)
        {
            last = first;
        }

        IReadOnlyList<TreeDataGridColumnDefinition> columns = OrderedColumns;
        int a = IndexOf(columns, first.Column), b = IndexOf(columns, last.Column);
        int from = Check(first.Row).Index, to = Check(last.Row).Index;
        if (a < 0 || b < 0 || from < 0 || to < 0)
        {
            throw new ArgumentException("A cell that doesn't show can't be a corner.");
        }

        HashSet<TreeDataGridColumnDefinition> cells = [.. columns.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1)];
        List<TreeDataGridRow> rows = ShownRows.GetRange(Math.Min(from, to), Math.Abs(from - to) + 1);
        (CurrentRow, CurrentColumn, AnchorRow, AnchorColumn) = (last.Row, last.Column, first.Row, first.Column);
        Select(Union(add ? _selected.ConvertAll(r => (r, r.Cells)) : [], rows, cells));
    }

    private static int IndexOf(IReadOnlyList<TreeDataGridColumnDefinition> columns, TreeDataGridColumnDefinition? column)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i] == column)
            {
                return i;
            }
        }

        return -1;
    }

    private static List<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> Union(List<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> old, List<TreeDataGridRow> rows, IReadOnlySet<TreeDataGridColumnDefinition>? cells)
    {
        HashSet<TreeDataGridRow> among = [.. rows];
        Dictionary<TreeDataGridRow, IReadOnlySet<TreeDataGridColumnDefinition>?> before = old.Where(o => among.Contains(o.Row)).ToDictionary(o => o.Row, o => o.Cells);
        List<(TreeDataGridRow, IReadOnlySet<TreeDataGridColumnDefinition>?)> all = [.. old.Where(o => !among.Contains(o.Row))];
        foreach (TreeDataGridRow row in rows)
        {
            all.Add((row, cells is not null && before.TryGetValue(row, out IReadOnlySet<TreeDataGridColumnDefinition>? had) && had is not null && !cells.IsSupersetOf(had)
                ? new HashSet<TreeDataGridColumnDefinition>(had.Concat(cells)) : cells));
        }

        return all;
    }

    /// <summary>Selects all rows that show, or all their cells.</summary>
    public void SelectAll()
    {
        if (_mode == TreeDataGridSelectionMode.Multiple)
        {
            (TreeDataGridRow? row, TreeDataGridRow? anchor) = (CurrentRow, AnchorRow);
            SelectRows(ShownRows);
            (CurrentRow, AnchorRow) = (row ?? CurrentRow, anchor ?? AnchorRow);
        }
    }

    /// <summary>Selects nothing.</summary>
    public void ClearSelection() => Select([]);

    internal void SetSelected(TreeDataGridRow row, bool selected)
    {
        if (selected == row.Selected || _mode == TreeDataGridSelectionMode.None)
        {
            return;
        }

        if (!selected)
        {
            Select([.. _selected.Where(r => r != row).Select(r => (r, r.Cells))]);
        }
        else if (_mode == TreeDataGridSelectionMode.Single || _unit == TreeDataGridSelectionUnit.Cell)
        {
            SelectRows(_mode == TreeDataGridSelectionMode.Single ? [row] : [.. _selected, row]);
        }
        else
        {
            Select([.. _selected.Select(r => (r, r.Cells)), (row, null)]);
        }
    }

    private void Select(List<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> next)
    {
        List<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> old = _selected.ConvertAll(r => (r, r.Cells));
        HashSet<TreeDataGridRow> before = [.. _selected];
        foreach (TreeDataGridRow row in _selected)
        {
            (row.Selected, row.Cells) = (false, null);
        }

        foreach ((TreeDataGridRow row, IReadOnlySet<TreeDataGridColumnDefinition>? cells) in next)
        {
            (row.Selected, row.Cells) = (true, cells);
        }

        _selected = next.ConvertAll(n => n.Row);
        List<TreeDataGridRow> added = [.. _selected.Where(r => !before.Contains(r))];
        List<TreeDataGridRow> removed = [.. old.Select(o => o.Row).Where(r => !r.Selected)];
        List<TreeDataGridCellInfo> addedCells = [], removedCells = [];
        if (_unit == TreeDataGridSelectionUnit.Cell)
        {
            Dictionary<TreeDataGridRow, IReadOnlySet<TreeDataGridColumnDefinition>?> had = old.ToDictionary(o => o.Row, o => o.Cells);
            addedCells = CellsOf(next.Where(n => !ReferenceEquals(n.Cells, had.GetValueOrDefault(n.Row)))
                .Select(n => (n.Row, had.GetValueOrDefault(n.Row) is { } was ? Without(n.Cells!, was) : n.Cells)));
            removedCells = CellsOf(old.Where(o => !ReferenceEquals(o.Cells, o.Row.Cells)).Select(o => (o.Row, o.Row.Cells is { } now ? Without(o.Cells!, now) : o.Cells)));
        }

        if (added.Count + removed.Count + addedCells.Count + removedCells.Count > 0)
        {
            SelectionChanged?.Invoke(this, new TreeDataGridSelectionChangedEventArgs(added, removed, addedCells, removedCells));
        }

        static IReadOnlySet<TreeDataGridColumnDefinition> Without(IReadOnlySet<TreeDataGridColumnDefinition> cells, IReadOnlySet<TreeDataGridColumnDefinition> others) => cells.Where(c => !others.Contains(c)).ToHashSet();
    }

    /// <summary>Rows that are no longer in the source aren't selected.</summary>
    private void DropLostSelection()
    {
        if (_lost && _moving is null)
        {
            _lost = false;
            Select([.. _selected.Where(r => r.IsInSource && Above(r)).Select(r => (r, r.Cells))]);
        }

        static bool Above(TreeDataGridRow row)
        {
            for (TreeDataGridRow? r = row.Parent; r is not null; r = r.Parent)
            {
                if (!r.IsInSource)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>The user picks a row or a cell: alone, in addition (Ctrl), or up to it (Shift).</summary>
    internal void UserSelect(TreeDataGridRow row, TreeDataGridColumnDefinition? column, bool toggle, bool extend, bool wholeRow = false)
    {
        if (extend)
        {
            AnchorRow ??= CurrentRow ?? row;
            AnchorColumn ??= CurrentColumn ?? column;
        }

        CurrentRow = row;
        CurrentColumn = column ?? CurrentColumn;
        if (_mode == TreeDataGridSelectionMode.None)
        {
            return;
        }

        bool cellsAre = _unit == TreeDataGridSelectionUnit.Cell;
        IReadOnlyList<TreeDataGridColumnDefinition> columns = cellsAre ? OrderedColumns : [];
        if (cellsAre && (columns.Count == 0 || (column is null && !wholeRow)))
        {
            return;
        }

        if (_mode == TreeDataGridSelectionMode.Single)
        {
            (AnchorRow, AnchorColumn) = (row, column);
            Select([(row, cellsAre ? One(column ?? columns[0]) : null)]);
            return;
        }

        IReadOnlySet<TreeDataGridColumnDefinition>? cells = !cellsAre ? null : wholeRow ? new HashSet<TreeDataGridColumnDefinition>(columns) : One(column!);
        if (extend)
        {
            int from = AnchorRow is { Index: >= 0 } anchor ? anchor.Index : row.Index;
            List<TreeDataGridRow> rows = ShownRows.GetRange(Math.Min(from, row.Index), Math.Abs(from - row.Index) + 1);
            if (row.Index < from)
            {
                rows.Reverse();
            }

            if (cellsAre && !wholeRow)
            {
                int a = Math.Max(0, IndexOf(columns, AnchorColumn)), b = Math.Max(0, IndexOf(columns, column));
                cells = new HashSet<TreeDataGridColumnDefinition>(columns.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1));
            }

            Select(Union(toggle ? _selected.ConvertAll(r => (r, r.Cells)) : [], rows, cells));
            return;
        }

        (AnchorRow, AnchorColumn) = (row, column);
        if (!toggle)
        {
            Select([(row, cells)]);
        }
        else if (!cellsAre)
        {
            SetSelected(row, !row.Selected);
        }
        else
        {
            List<(TreeDataGridRow Row, IReadOnlySet<TreeDataGridColumnDefinition>? Cells)> all = _selected.ConvertAll(r => (r, r.Cells));
            if (row.Cells is { } had && cells!.IsSubsetOf(had))
            {
                HashSet<TreeDataGridColumnDefinition> left = [.. had.Except(cells!)];
                int at = all.FindIndex(o => o.Row == row);
                all.RemoveAt(at);
                if (left.Count > 0)
                {
                    all.Insert(at, (row, left));
                }

                Select(all);
            }
            else
            {
                Select(Union(all, [row], cells));
            }
        }
    }

    // ---- Moving ----

    internal bool IsMoving(TreeDataGridRow row) => _moving?.TryGetValue(row.Item, out Queue<TreeDataGridRow>? rows) == true && rows.Contains(row);

    internal TreeDataGridRow? TakeMoving(object item) => _moving?.TryGetValue(item, out Queue<TreeDataGridRow>? rows) == true && rows.TryDequeue(out TreeDataGridRow? row) ? row : null;

    /// <summary>The rows without those that come along with one above them, in the order in which they show.</summary>
    internal List<TreeDataGridRow> WithoutDescendants(IEnumerable<TreeDataGridRow> rows)
    {
        HashSet<TreeDataGridRow> all = [.. rows];
        return [.. all.Where(r =>
        {
            for (TreeDataGridRow? above = r.Parent; above is not null; above = above.Parent)
            {
                if (all.Contains(above))
                {
                    return false;
                }
            }

            return true;
        }).OrderBy(r => r.Index < 0 ? int.MaxValue : r.Index).ThenBy(r => r.Path)];
    }

    private static bool Takes(object? items) => items is IList { IsReadOnly: false, IsFixedSize: false };

    /// <summary>
    ///  Whether rows can move to a place in the collections of the application. They can't while the rows are ordered by a column,
    ///  except into another one, nor into themselves, nor in collections that can't change.
    /// </summary>
    /// <param name="rows">The rows.</param>
    /// <param name="target">The row that says where; null for the end at the top.</param>
    /// <param name="position">Where, seen from it.</param>
    public bool CanMoveRows(IReadOnlyList<TreeDataGridRow> rows, TreeDataGridRow? target, TreeDataGridDropPosition position)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0 || position == TreeDataGridDropPosition.None || rows.Any(r => r.Source != this || !Takes(r.Owner.Items)))
        {
            return false;
        }

        if (target is null)
        {
            return !IsSorted && Takes(_top.Items);
        }

        if (target.Source != this || rows.Any(r => r == target || target.IsDescendantOf(r)))
        {
            return false;
        }

        return position == TreeDataGridDropPosition.Inside ? _children is not null && Takes(_children(target.Item)) : !IsSorted && Takes(target.Owner.Items);
    }

    /// <summary>Moves rows, with everything below them, in the collections of the application. They stay open and selected.</summary>
    /// <returns>False when they can't go there.</returns>
    public bool MoveRows(IReadOnlyList<TreeDataGridRow> rows, TreeDataGridRow? target, TreeDataGridDropPosition position)
    {
        ArgumentNullException.ThrowIfNull(rows);
        rows = WithoutDescendants(rows);
        if (!CanMoveRows(rows, target, position))
        {
            return false;
        }

        List<(IList List, int Index, object Item)> undo = [];
        bool done = true;
        Many(() =>
        {
            TreeDataGridLevel to = target is null ? _top : position == TreeDataGridDropPosition.Inside ? MakeChildren(target)! : target.Owner;
            IList list = (IList)to.Items!;

            // The one that they go before stays the same while they leave their places.
            int at = target is null || position == TreeDataGridDropPosition.Inside ? to.Rows.Count : target.SourceIndex + (position == TreeDataGridDropPosition.After ? 1 : 0);
            TreeDataGridRow? before = to.Rows.Skip(at).FirstOrDefault(r => !rows.Contains(r));
            foreach (TreeDataGridRow row in rows)
            {
                if (!_moving!.TryGetValue(row.Item, out Queue<TreeDataGridRow>? queue))
                {
                    _moving[row.Item] = queue = new Queue<TreeDataGridRow>(1);
                }

                TreeDataGridLevel from = row.Owner;
                int index = row.SourceIndex;
                queue.Enqueue(row);
                Remove(from, index);
                int place = before is null ? to.Rows.Count : before.SourceIndex;
                try
                {
                    Insert(to, list, place, row.Item);
                }
                catch (Exception e) when (e is ArgumentException or InvalidCastException or NotSupportedException)
                {
                    // A list of another type: back where it was.
                    Insert(from, (IList)from.Items!, index, row.Item);
                    done = false;
                    break;
                }
            }

            if (done && position == TreeDataGridDropPosition.Inside)
            {
                SetExpanded(target!, true, byUser: false);
            }
        });
        _lost = true;
        DropLostSelection();
        return done;

        static void Remove(TreeDataGridLevel level, int index)
        {
            IList items = (IList)level.Items!;
            items.RemoveAt(index);
            if (level.Rows.Count != items.Count)
            {
                level.Remove(index, 1);
            }
        }

        static void Insert(TreeDataGridLevel level, IList items, int index, object item)
        {
            items.Insert(index, item);
            if (level.Rows.Count != items.Count)
            {
                level.Insert(index, new[] { item });
            }
        }
    }

    /// <summary>Lets go of the collections and items of the application.</summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Lets go of the collections and items of the application.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _top.SetItems(null);
        }
    }

    internal bool IsEmpty => ShownRows.Count == 0;
}

/// <summary>A command of a source.</summary>
internal sealed class TreeDataGridCommand(Action<object?> run, Func<object?, bool> can) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => can(parameter);

    public void Execute(object? parameter)
    {
        if (can(parameter))
        {
            run(parameter);
        }
    }

    internal void NoteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>A <see cref="TreeDataGridSource"/> of items of one type, with columns in code.</summary>
/// <typeparam name="T">The type of the items, at all levels.</typeparam>
/// <example>
/// <code>
/// Files = new TreeDataGridSource&lt;FileNode>(roots, f => f.Children)
///     .WithTextColumn("Name", f => f.Name, (f, v) => f.Name = v, c => c.Width = TreeDataGridLength.Star())
///     .WithTextColumn("Size", f => f.Size, configure: c => c.StringFormat = "N0")
///     .WithCheckBoxColumn("Hidden", f => f.IsHidden, (f, v) => f.IsHidden = v);
/// </code>
/// </example>
public class TreeDataGridSource<T> : TreeDataGridSource
    where T : class
{
    /// <summary>Creates a source.</summary>
    /// <param name="items">The items at the top.</param>
    /// <param name="children">Finds the children of an item; null for rows without a hierarchy.</param>
    /// <param name="hasChildren">Says whether an item has children without reading them; null to look at the children.</param>
    /// <param name="isExpanded">A property of the items that says whether they are expanded, and gets it; null for none.</param>
    public TreeDataGridSource(IEnumerable<T>? items, Func<T, IEnumerable<T>?>? children = null, Func<T, bool>? hasChildren = null, Expression<Func<T, bool>>? isExpanded = null)
        : base(null, children is null ? null : i => children((T)i))
    {
        if (hasChildren is not null)
        {
            HasChildrenSelector = i => hasChildren((T)i);
        }

        if (isExpanded is not null)
        {
            string? path = TreeDataGridAccessor.FromExpression(isExpanded).Path;
            ExpandedAccessor = TreeDataGridAccessor.FromPath(path ?? throw new ArgumentException("Not a property.", nameof(isExpanded)));
        }

        Items = items;
    }

    /// <summary>The items of the selected rows.</summary>
    public new IReadOnlyList<T> SelectedItems => [.. base.SelectedItems.Cast<T>()];

    /// <summary>The item that was selected last, null for none.</summary>
    public new T? SelectedItem { get => (T?)base.SelectedItem; set => base.SelectedItem = value; }

    private TreeDataGridSource<T> With(TreeDataGridColumnDefinition column, Action<TreeDataGridColumnDefinition>? configure)
    {
        configure?.Invoke(column);
        Columns.Add(column);
        return this;
    }

    /// <summary>Adds a column of texts.</summary>
    /// <param name="header">Its header.</param>
    /// <param name="value">Reads the value.</param>
    /// <param name="setter">Writes what the user has changed; without it the column can only be read.</param>
    /// <param name="configure">Sets anything else.</param>
    public TreeDataGridSource<T> WithTextColumn<TValue>(object? header, Expression<Func<T, TValue>> value, Action<T, TValue>? setter = null, Action<TreeDataGridColumnDefinition>? configure = null)
        => With(new(TreeDataGridColumnKind.Text, header, TreeDataGridAccessor.FromExpression(value, setter)), configure);

    /// <summary>Adds a column of check boxes. With a <c>bool?</c> they have a third state.</summary>
    public TreeDataGridSource<T> WithCheckBoxColumn<TValue>(object? header, Expression<Func<T, TValue>> value, Action<T, TValue>? setter = null, Action<TreeDataGridColumnDefinition>? configure = null)
        => With(new(TreeDataGridColumnKind.CheckBox, header, TreeDataGridAccessor.FromExpression(value, setter)) { IsThreeState = typeof(TValue) == typeof(bool?) }, configure);

    /// <summary>Adds a column that the view shows with a template of its own.</summary>
    /// <param name="header">Its header.</param>
    /// <param name="templateKey">The name of the template in the view.</param>
    /// <param name="editingTemplateKey">The name of the one for editing, null for none.</param>
    /// <param name="value">What the rows are ordered by and the search looks at, null for nothing.</param>
    /// <param name="configure">Sets anything else.</param>
    public TreeDataGridSource<T> WithTemplateColumn(object? header, string templateKey, string? editingTemplateKey = null, Expression<Func<T, object?>>? value = null, Action<TreeDataGridColumnDefinition>? configure = null)
        => With(new(TreeDataGridColumnKind.Template, header, value is null ? null : TreeDataGridAccessor.FromExpression(value))
        {
            TemplateKey = templateKey,
            EditingTemplateKey = editingTemplateKey,
            TextSearchSelector = value?.Compile() is { } read ? i => read((T)i)?.ToString() : null,
        }, configure);

    /// <summary>Adds a column with the numbers of the rows.</summary>
    public TreeDataGridSource<T> WithRowNumberColumn(object? header = null, Action<TreeDataGridColumnDefinition>? configure = null)
        => With(new(TreeDataGridColumnKind.RowNumber, header ?? "#"), configure);

    /// <summary>Adds a column with a header for each row, which selects all of it.</summary>
    public TreeDataGridSource<T> WithRowHeaderColumn(Expression<Func<T, object?>>? value = null, Action<TreeDataGridColumnDefinition>? configure = null)
        => With(new(TreeDataGridColumnKind.RowHeader, string.Empty, value is null ? null : TreeDataGridAccessor.FromExpression(value)), configure);
}
