// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>
///  A row of a <see cref="TreeDataGridSource"/>: an item, where it is in the hierarchy, and whether it is open and selected.
///  The same item keeps its row for as long as it is in the source.
/// </summary>
public sealed class TreeDataGridRow
{
    internal int ShownIndex = -1;
    internal int PlaceInLevel;
    internal bool Expanded;
    internal bool FilterExpanded;
    internal bool PassesFilter = true;
    internal bool MatchesFilter;
    internal bool Selected;
    internal TreeDataGridLevel? Children;

    /// <summary>The children of a row that was never opened: only followed, so that its arrow comes and goes with them.</summary>
    internal TreeDataGridLevel? UnreadChildren;
    internal TreeDataGridItemWatch? ExpansionWatch;

    /// <summary>The columns of its selected cells, when cells are selected. A set is shared by rows and never changes.</summary>
    internal IReadOnlySet<TreeDataGridColumnDefinition>? Cells;

    private bool? _hasChildren;

    internal TreeDataGridRow(TreeDataGridLevel level, object item) => (Owner, Item) = (level, item);

    internal TreeDataGridLevel Owner { get; set; }

    /// <summary>The source that the row is in.</summary>
    public TreeDataGridSource Source => Owner.Source;

    /// <summary>The item that the row shows.</summary>
    public object Item { get; }

    /// <summary>The row above it in the hierarchy, null at the top.</summary>
    public TreeDataGridRow? Parent => Owner.Parent;

    /// <summary>How deep it is; 0 at the top.</summary>
    public int Level
    {
        get
        {
            int level = 0;
            for (TreeDataGridRow? row = Parent; row is not null; row = row.Parent)
            {
                level++;
            }

            return level;
        }
    }

    /// <summary>Its place among the rows that show, -1 when it doesn't: a row above is closed, or it was filtered out.</summary>
    public int Index
    {
        get
        {
            _ = Source.ShownRows;
            return ShownIndex;
        }
    }

    /// <summary>Its place among its siblings in the collection of the application.</summary>
    public int SourceIndex
    {
        get
        {
            Owner.NumberRows();
            return PlaceInLevel;
        }
    }

    /// <summary>Where the item is in the hierarchy of the application.</summary>
    public TreeDataGridPath Path
    {
        get
        {
            List<int> indexes = [];
            for (TreeDataGridRow? row = this; row is not null; row = row.Parent)
            {
                indexes.Add(row.SourceIndex);
            }

            indexes.Reverse();
            return new TreeDataGridPath([.. indexes]);
        }
    }

    /// <summary>Whether its children show. While the rows are filtered it says what the row has without the filter.</summary>
    public bool IsExpanded
    {
        get => Expanded;
        set => Source.SetExpanded(this, value, byUser: false);
    }

    /// <summary>Whether it can be expanded.</summary>
    public bool HasChildren
    {
        get
        {
            if (Source.IsFiltering && Children is not null)
            {
                return Children.Rows.Exists(r => r.PassesFilter);
            }

            return _hasChildren ??= Source.AsksForChildren(this);
        }
    }

    /// <summary>Whether it is selected; when cells are selected, whether one of its cells is.</summary>
    public bool IsSelected
    {
        get => Selected;
        set => Source.SetSelected(this, value);
    }

    /// <summary>The rows of its children, in the order of the application. Reading them makes them.</summary>
    public IReadOnlyList<TreeDataGridRow> GetChildren() => Source.MakeChildren(this)?.Rows.ToArray() ?? [];

    /// <summary>Whether another row is above it.</summary>
    public bool IsDescendantOf(TreeDataGridRow other)
    {
        for (TreeDataGridRow? row = Parent; row is not null; row = row.Parent)
        {
            if (row == other)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether its children are among the rows that show.</summary>
    internal bool ShowsChildren => Children is not null && (Source.IsFiltering ? FilterExpanded : Expanded);

    internal bool IsInSource => Owner.IsAlive && Owner.Contains(this);

    internal void ForgetChildCount() => _hasChildren = null;

    /// <inheritdoc/>
    public override string ToString() => $"{Path}: {Item}";
}

/// <summary>The rows of one collection: the items at the top, or the children of one of them.</summary>
internal sealed class TreeDataGridLevel
{
    private TreeDataGridCollectionWatch? _watch;
    private bool _numbered = true;

    internal TreeDataGridLevel(TreeDataGridSource source, TreeDataGridRow? parent) => (Source, Parent) = (source, parent);

    internal TreeDataGridSource Source { get; }

    internal TreeDataGridRow? Parent { get; }

    internal IEnumerable? Items { get; private set; }

    internal bool IsAlive { get; private set; } = true;

    /// <summary>Whether there was no item the last time.</summary>
    internal bool WasEmpty { get; set; }

    private bool IsUnread => Parent is not null && Parent.UnreadChildren == this;

    /// <summary>All rows, in the order of the application.</summary>
    internal List<TreeDataGridRow> Rows { get; } = [];

    /// <summary>All rows, in the order in which they show; null for the order of the application.</summary>
    internal List<TreeDataGridRow>? Sorted { get; private set; }

    internal bool Contains(TreeDataGridRow row)
    {
        NumberRows();
        return row.PlaceInLevel < Rows.Count && Rows[row.PlaceInLevel] == row;
    }

    internal void NumberRows()
    {
        if (!_numbered)
        {
            _numbered = true;
            for (int i = 0; i < Rows.Count; i++)
            {
                Rows[i].PlaceInLevel = i;
            }
        }
    }

    internal void SetItems(IEnumerable? items)
    {
        _watch?.End();
        Items = items;
        _watch = TreeDataGridCollectionWatch.Follow(items, this);
        Sync();
    }

    /// <summary>Follows a collection without making rows for it.</summary>
    internal bool FollowOnly(IEnumerable items)
    {
        Items = items;
        _watch = TreeDataGridCollectionWatch.Follow(items, this);
        return _watch is not null;
    }

    /// <summary>The rows go: they are no longer in the source, and nothing of them follows an item.</summary>
    internal void Leave()
    {
        IsAlive = false;
        _watch?.End();
        _watch = null;
        foreach (TreeDataGridRow row in Rows)
        {
            Leave(row);
        }
    }

    private void Leave(TreeDataGridRow row)
    {
        row.ExpansionWatch?.End();
        row.ExpansionWatch = null;
        row.Children?.Leave();
        row.UnreadChildren?.Leave();
        row.UnreadChildren = null;
        Source.RowLeft(row);
    }

    /// <summary>Reads the collection again. An item that was there before keeps its row, with everything below it.</summary>
    internal void Sync()
    {
        if (IsUnread)
        {
            Source.UnreadChildrenChanged(Parent!);
            return;
        }

        Dictionary<object, Queue<TreeDataGridRow>> old = new(TreeDataGridItemComparer.Instance);
        foreach (TreeDataGridRow row in Rows)
        {
            if (!old.TryGetValue(row.Item, out Queue<TreeDataGridRow>? same))
            {
                old[row.Item] = same = new Queue<TreeDataGridRow>(1);
            }

            same.Enqueue(row);
        }

        Rows.Clear();
        List<TreeDataGridRow> added = [];
        foreach (object? item in Items ?? Array.Empty<object>())
        {
            if (item is null)
            {
                // (there is nothing to show for it, but the places have to be right)
                TreeDataGridRow empty = new(this, TreeDataGridSource.NullItem);
                Rows.Add(empty);
            }
            else if (old.TryGetValue(item, out Queue<TreeDataGridRow>? same) && same.TryDequeue(out TreeDataGridRow? row))
            {
                Rows.Add(row);
            }
            else
            {
                TreeDataGridRow made = Make(item);
                Rows.Add(made);
                added.Add(made);
            }
        }

        _numbered = false;
        foreach (Queue<TreeDataGridRow> left in old.Values)
        {
            foreach (TreeDataGridRow row in left)
            {
                Leave(row);
            }
        }

        Sort();
        foreach (TreeDataGridRow row in added)
        {
            Source.RowCame(row);
        }

        Source.LevelChanged(this);
    }

    /// <summary>The row of an item: the one it had when it is only on its way to another place.</summary>
    private TreeDataGridRow Make(object item)
    {
        if (Source.TakeMoving(item) is { } moving)
        {
            moving.Owner = this;
            return moving;
        }

        return new TreeDataGridRow(this, item);
    }

    internal void OnItemsChanged(NotifyCollectionChangedEventArgs? e)
    {
        if (!IsAlive)
        {
            return;
        }

        if (IsUnread)
        {
            Sync();
            return;
        }

        // Only when the event says exactly what is there now: some collections raise one after further changes.
        int count = (Items as ICollection)?.Count ?? -1;
        switch (e?.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewStartingIndex >= 0 && e.NewStartingIndex <= Rows.Count && count == Rows.Count + e.NewItems!.Count && !e.NewItems.Contains(null):
                Insert(e.NewStartingIndex, e.NewItems);
                break;
            case NotifyCollectionChangedAction.Remove when e.OldStartingIndex >= 0 && e.OldStartingIndex + e.OldItems!.Count <= Rows.Count && count == Rows.Count - e.OldItems.Count:
                Remove(e.OldStartingIndex, e.OldItems.Count);
                break;
            default:
                if (e is null or { Action: NotifyCollectionChangedAction.Reset } && !Source.PreserveSelectionOnSourceReset)
                {
                    Source.ClearSelection();
                }

                Sync();
                break;
        }
    }

    internal void Insert(int index, IList items)
    {
        List<TreeDataGridRow> added = new(items.Count);
        foreach (object? item in items)
        {
            added.Add(Make(item!));
        }

        Rows.InsertRange(index, added);
        _numbered = false;
        if (Sorted is not null)
        {
            if (added.Count > 16)
            {
                Sort();
            }
            else
            {
                added.ForEach(InsertSorted);
            }
        }

        foreach (TreeDataGridRow row in added)
        {
            Source.RowCame(row);
        }

        Source.LevelChanged(this);
    }

    internal void Remove(int index, int count)
    {
        List<TreeDataGridRow> removed = Rows.GetRange(index, count);
        Rows.RemoveRange(index, count);
        _numbered = false;
        if (Sorted is not null)
        {
            HashSet<TreeDataGridRow> gone = [.. removed];
            Sorted.RemoveAll(gone.Contains);
        }

        foreach (TreeDataGridRow row in removed)
        {
            if (!Source.IsMoving(row))
            {
                Leave(row);
            }
        }

        Source.LevelChanged(this);
    }

    // ---- The order ----

    internal void Sort()
    {
        (TreeDataGridAccessor Accessor, IComparer Comparer, int Sign)[] keys = Source.SortKeys;
        if (keys.Length == 0 || Rows.Count == 0)
        {
            Sorted = keys.Length == 0 ? null : [];
            return;
        }

        // The values are read once; equal rows stay in the order of the application.
        TreeDataGridRow[] rows = [.. Rows];
        object?[][] values = new object?[keys.Length][];
        for (int k = 0; k < keys.Length; k++)
        {
            object?[] column = new object?[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                column[i] = Value(keys[k].Accessor, rows[i]);
            }

            values[k] = column;
        }

        int[] order = new int[rows.Length];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) =>
        {
            for (int k = 0; k < keys.Length; k++)
            {
                int result = keys[k].Comparer.Compare(values[k][a], values[k][b]);
                if (result != 0)
                {
                    return result < 0 ? -keys[k].Sign : keys[k].Sign;
                }
            }

            return a.CompareTo(b);
        });
        Sorted = new List<TreeDataGridRow>(rows.Length);
        foreach (int i in order)
        {
            Sorted.Add(rows[i]);
        }
    }

    private static object? Value(TreeDataGridAccessor accessor, TreeDataGridRow row) => row.Item == TreeDataGridSource.NullItem ? null : accessor.GetValue(row.Item);

    private void InsertSorted(TreeDataGridRow row)
    {
        (TreeDataGridAccessor Accessor, IComparer Comparer, int Sign)[] keys = Source.SortKeys;
        object?[] own = [.. keys.Select(k => Value(k.Accessor, row))];
        NumberRows();
        int low = 0, high = Sorted!.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Compare(Sorted[middle]) <= 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        Sorted.Insert(low, row);

        int Compare(TreeDataGridRow other)
        {
            for (int k = 0; k < keys.Length; k++)
            {
                int result = keys[k].Comparer.Compare(Value(keys[k].Accessor, other), own[k]);
                if (result != 0)
                {
                    return result < 0 ? -keys[k].Sign : keys[k].Sign;
                }
            }

            return other.PlaceInLevel.CompareTo(row.PlaceInLevel);
        }
    }

    internal void SortAll()
    {
        Sort();
        foreach (TreeDataGridRow row in Rows)
        {
            row.Children?.SortAll();
        }
    }
}

/// <summary>Whether two items are the same one: the same object, or equal when they are values or texts.</summary>
internal sealed class TreeDataGridItemComparer : IEqualityComparer<object>
{
    internal static readonly TreeDataGridItemComparer Instance = new();

    private static bool IsValue(object item) => item is string || item.GetType().IsValueType;

    // Some collections make a new view of the same record each time (a DataView does): those say themselves that they are equal.
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y) || (x is not null && y is not null && (IsValue(x) || x is ICustomTypeDescriptor) && x.Equals(y));

    public int GetHashCode(object item) => IsValue(item) || item is ICustomTypeDescriptor ? item.GetHashCode() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item);
}

/// <summary>The order of values: null first, texts by the culture, others by their own order.</summary>
internal sealed class TreeDataGridValueComparer : IComparer
{
    internal static readonly TreeDataGridValueComparer Instance = new();

    public int Compare(object? x, object? y)
    {
        if (x is null || y is null)
        {
            return x is null ? y is null ? 0 : -1 : 1;
        }

        if (x is string a && y is string b)
        {
            return string.Compare(a, b, StringComparison.CurrentCulture);
        }

        if (x is IComparable comparable && x.GetType() == y.GetType())
        {
            return comparable.CompareTo(y);
        }

        if (x is IConvertible && y is IConvertible && x is not string && y is not string)
        {
            try
            {
                return Convert.ToDouble(x).CompareTo(Convert.ToDouble(y));
            }
            catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
            {
            }
        }

        return string.Compare(x.ToString(), y.ToString(), StringComparison.CurrentCulture);
    }
}

/// <summary>Follows a collection of the application without keeping the source in memory.</summary>
internal sealed class TreeDataGridCollectionWatch
{
    private readonly object _items;
    private readonly WeakReference<TreeDataGridLevel> _level;

    private TreeDataGridCollectionWatch(object items, TreeDataGridLevel level)
    {
        _items = items;
        _level = new WeakReference<TreeDataGridLevel>(level);
        if (items is INotifyCollectionChanged changes)
        {
            changes.CollectionChanged += OnCollectionChanged;
        }
        else
        {
            ((IBindingList)items).ListChanged += OnListChanged;
        }
    }

    internal static TreeDataGridCollectionWatch? Follow(object? items, TreeDataGridLevel level)
        => items is INotifyCollectionChanged or IBindingList { SupportsChangeNotification: true } ? new TreeDataGridCollectionWatch(items, level) : null;

    internal void End()
    {
        if (_items is INotifyCollectionChanged changes)
        {
            changes.CollectionChanged -= OnCollectionChanged;
        }
        else
        {
            ((IBindingList)_items).ListChanged -= OnListChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Tell(level => level.OnItemsChanged(e), level => level.OnItemsChanged(null));

    private void OnListChanged(object? sender, ListChangedEventArgs e)
    {
        switch (e.ListChangedType)
        {
            case ListChangedType.ItemAdded when Item(e.NewIndex) is { } added:
                // (a DataView tells of a new record twice: when it is made and when it is finished)
                Tell(level => level.OnItemsChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, e.NewIndex)), level => level.Sync());
                break;
            case ListChangedType.ItemDeleted:
                Tell(level =>
                {
                    if (e.NewIndex >= 0 && e.NewIndex < level.Rows.Count && ((IList)_items).Count == level.Rows.Count - 1)
                    {
                        level.Remove(e.NewIndex, 1);
                    }
                    else
                    {
                        level.Sync();
                    }
                }, level => level.Sync());
                break;
            case ListChangedType.ItemChanged:
                Tell(level =>
                {
                    if (e.NewIndex >= 0 && e.NewIndex < level.Rows.Count)
                    {
                        level.Source.RowContentChanged(level.Rows[e.NewIndex], null);
                    }
                }, level => level.Sync());
                break;
            case ListChangedType.PropertyDescriptorAdded or ListChangedType.PropertyDescriptorChanged or ListChangedType.PropertyDescriptorDeleted:
                break;
            default:
                Tell(level => level.OnItemsChanged(e.ListChangedType == ListChangedType.ItemMoved ? new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, (object?)null, 0, 0) : null), level => level.OnItemsChanged(null));
                break;
        }

        object? Item(int index) => index >= 0 && index < ((IList)_items).Count ? ((IList)_items)[index] : null;
    }

    private void Tell(Action<TreeDataGridLevel> tell, Action<TreeDataGridLevel> late)
    {
        if (!_level.TryGetTarget(out TreeDataGridLevel? level) || !level.IsAlive)
        {
            End();
            return;
        }

        // From another thread the collection has changed further by the time that this is done: then it is read again.
        if (level.Source.MustSwitchThread)
        {
            level.Source.OnOwnThread(() => late(level));
        }
        else
        {
            tell(level);
        }
    }
}

/// <summary>Follows the properties of an item, also those of objects in it, for one that is only held weakly.</summary>
internal sealed class TreeDataGridItemWatch
{
    private readonly WeakReference<TreeDataGridSource> _source;
    private readonly WeakReference<TreeDataGridRow> _row;
    private readonly string[][] _paths;
    private readonly Action<TreeDataGridSource, TreeDataGridRow, string?> _changed;
    private readonly List<INotifyPropertyChanged> _followed = [];
    private readonly bool _all;

    /// <param name="row">The row.</param>
    /// <param name="paths">The property paths that matter.</param>
    /// <param name="all">Whether every change of the item itself matters, not only those of the paths.</param>
    /// <param name="changed">What is told.</param>
    internal TreeDataGridItemWatch(TreeDataGridRow row, IEnumerable<string[]> paths, bool all, Action<TreeDataGridSource, TreeDataGridRow, string?> changed)
    {
        (_source, _row, _paths, _all, _changed) = (new(row.Source), new(row), [.. paths], all, changed);
        Follow(row.Item);
    }

    private void Follow(object item)
    {
        Add(item);
        foreach (string[] path in _paths)
        {
            object? value = item;
            for (int i = 0; i < path.Length - 1 && value is not null; i++)
            {
                value = TreeDataGridAccessor.Read(value, path[i]);
                Add(value);
            }
        }

        void Add(object? value)
        {
            if (value is INotifyPropertyChanged changes && !_followed.Contains(changes))
            {
                _followed.Add(changes);
                changes.PropertyChanged += OnChanged;
            }
        }
    }

    internal void End()
    {
        foreach (INotifyPropertyChanged followed in _followed)
        {
            followed.PropertyChanged -= OnChanged;
        }

        _followed.Clear();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_source.TryGetTarget(out TreeDataGridSource? source) || !_row.TryGetTarget(out TreeDataGridRow? row))
        {
            End();
            return;
        }

        bool own = ReferenceEquals(sender, row.Item);
        if (!(_all && own) && !string.IsNullOrEmpty(e.PropertyName) && !Array.Exists(_paths, p => Array.IndexOf(p, e.PropertyName) >= 0))
        {
            return;
        }

        if (source.MustSwitchThread)
        {
            source.OnOwnThread(Tell);
        }
        else
        {
            Tell();
        }

        void Tell()
        {
            if (_followed.Count == 0)
            {
                return;
            }

            // Another object may be in its place now.
            if (Array.Exists(_paths, p => p.Length > 1 && (string.IsNullOrEmpty(e.PropertyName) || Array.IndexOf(p, e.PropertyName, 0, p.Length - 1) >= 0)))
            {
                End();
                Follow(row.Item);
            }

            _changed(source, row, own ? e.PropertyName : null);
        }
    }
}
