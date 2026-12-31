// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;

namespace System.Windows.Controls.Suite;

// The engine of the grid is the same in the WinForms and MAUI stacks: a change here belongs there too.

/// <summary>What the user selects in a <see cref="TreeDataGrid"/>.</summary>
public enum TreeDataGridSelectionUnit
{
    /// <summary>Whole rows.</summary>
    Row,

    /// <summary>Single cells, and rectangles of them.</summary>
    Cell,
}

/// <summary>How much the user can select in a <see cref="TreeDataGrid"/>.</summary>
public enum TreeDataGridSelectionMode
{
    /// <summary>Nothing. The keyboard still moves through the rows.</summary>
    None,

    /// <summary>One row or cell.</summary>
    Single,

    /// <summary>Any number, with Shift and Ctrl (⌘ on a Mac).</summary>
    Multiple,
}

/// <summary>Which lines a <see cref="TreeDataGrid"/> draws between its cells.</summary>
[Flags]
public enum TreeDataGridLines
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Between the rows.</summary>
    Horizontal = 1,

    /// <summary>Between the columns.</summary>
    Vertical = 2,

    /// <summary>Both.</summary>
    All = Horizontal | Vertical,
}

/// <summary>How the columns of a <see cref="TreeDataGrid"/> share the width.</summary>
public enum TreeDataGridColumnFitting
{
    /// <summary>Each has its width; when they are wider than the control, it scrolls.</summary>
    Standard,

    /// <summary>They are made narrower or wider so that all are in view, down to their minimum.</summary>
    FitToViewport,
}

/// <summary>What starts the editing of a cell. Several can be combined.</summary>
[Flags]
public enum TreeDataGridEditGestures
{
    /// <summary>Nothing: only <c>BeginEdit</c> in code.</summary>
    None = 0,

    /// <summary>The key F2.</summary>
    F2 = 1,

    /// <summary>A double click or double tap.</summary>
    DoubleTap = 2,

    /// <summary>One click or tap.</summary>
    Tap = 4,

    /// <summary>The Enter key.</summary>
    Enter = 8,

    /// <summary>The space bar.</summary>
    Space = 16,

    /// <summary>Typing a character, which replaces the value.</summary>
    Typing = 32,

    /// <summary>With <see cref="Tap"/>: only when the row or cell was selected before.</summary>
    WhenSelected = 64,

    /// <summary>F2 and a double click.</summary>
    Default = F2 | DoubleTap,
}

/// <summary>What starts <c>RowActivated</c>. Several can be combined.</summary>
[Flags]
public enum TreeDataGridActivationGestures
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>A double click or double tap on a cell that isn't edited by it.</summary>
    DoubleTap = 1,

    /// <summary>The Enter key on a cell that isn't edited by it.</summary>
    Enter = 2,

    /// <summary>One click or tap.</summary>
    Tap = 4,

    /// <summary>A double click and Enter.</summary>
    Default = DoubleTap | Enter,
}

/// <summary>Where rows are dropped, seen from the row under the pointer.</summary>
public enum TreeDataGridDropPosition
{
    /// <summary>Nowhere: they can't go there.</summary>
    None,

    /// <summary>Before it, as its siblings.</summary>
    Before,

    /// <summary>Into it, as its last children.</summary>
    Inside,

    /// <summary>After it, as its siblings.</summary>
    After,
}

/// <summary>What a column shows.</summary>
public enum TreeDataGridColumnKind
{
    /// <summary>A text.</summary>
    Text,

    /// <summary>A check box.</summary>
    CheckBox,

    /// <summary>What the application gives.</summary>
    Template,

    /// <summary>The number of the row, as it is shown.</summary>
    RowNumber,

    /// <summary>A header of the row, which selects all of it.</summary>
    RowHeader,
}

/// <summary>Where the texts of a column are, seen in the direction in which they are read.</summary>
public enum TreeDataGridTextAlignment
{
    /// <summary>Where a text begins.</summary>
    Start,

    /// <summary>In the middle.</summary>
    Center,

    /// <summary>Where a text ends, as numbers usually are.</summary>
    End,
}

/// <summary>What a <see cref="TreeDataGridLength"/> counts.</summary>
public enum TreeDataGridLengthUnit
{
    /// <summary>As wide as the widest cell that was shown.</summary>
    Auto,

    /// <summary>Units of the screen.</summary>
    Pixel,

    /// <summary>A share of the room that the others leave.</summary>
    Star,
}

/// <summary>The width of a column: <c>Auto</c>, <c>120</c> or <c>2*</c>.</summary>
/// <param name="Value">The number.</param>
/// <param name="Unit">What it counts.</param>
[TypeConverter(typeof(TreeDataGridLengthConverter))]
public readonly record struct TreeDataGridLength(double Value, TreeDataGridLengthUnit Unit)
{
    /// <summary>As wide as the widest cell that was shown.</summary>
    public static TreeDataGridLength Auto => new(0, TreeDataGridLengthUnit.Auto);

    /// <summary>A share of the room that the others leave.</summary>
    public static TreeDataGridLength Star(double share = 1) => new(share, TreeDataGridLengthUnit.Star);

    /// <summary>A width in units of the screen.</summary>
    public static implicit operator TreeDataGridLength(double pixels) => new(pixels, TreeDataGridLengthUnit.Pixel);

    /// <summary>Whether it is a share.</summary>
    public bool IsStar => Unit == TreeDataGridLengthUnit.Star;

    /// <summary>Whether the cells say it.</summary>
    public bool IsAuto => Unit == TreeDataGridLengthUnit.Auto;

    /// <summary>Reads a width: <c>Auto</c>, <c>120</c>, <c>*</c> or <c>2*</c>.</summary>
    public static TreeDataGridLength Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.Trim();
        if (text.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return Auto;
        }

        bool star = text.EndsWith('*');
        string number = star ? text[..^1].TrimEnd() : text;
        double value = 1;
        if ((!star || number.Length > 0) && !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value) || value < 0)
        {
            throw new FormatException($"'{text}' is no width of a column: Auto, 120, * or 2*.");
        }

        return star ? Star(value) : value;
    }

    /// <inheritdoc/>
    public override string ToString() => Unit switch
    {
        TreeDataGridLengthUnit.Auto => "Auto",
        TreeDataGridLengthUnit.Star => Value == 1 ? "*" : Value.ToString(CultureInfo.InvariantCulture) + "*",
        _ => Value.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>Reads and writes a <see cref="TreeDataGridLength"/> as text.</summary>
public sealed class TreeDataGridLengthConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => value is string text ? TreeDataGridLength.Parse(text) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc/>
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
        => destinationType == typeof(string) && value is TreeDataGridLength length ? length.ToString() : base.ConvertTo(context, culture, value, destinationType);
}

/// <summary>Where an item is in the hierarchy of the application: its place at the top, the place among the children there, and so on.</summary>
public readonly struct TreeDataGridPath : IEquatable<TreeDataGridPath>, IComparable<TreeDataGridPath>
{
    private readonly int[]? _indexes;

    /// <summary>Creates a path.</summary>
    public TreeDataGridPath(params ReadOnlySpan<int> indexes) => _indexes = indexes.Length == 0 ? null : indexes.ToArray();

    /// <summary>How many steps it has; 0 for none.</summary>
    public int Count => _indexes?.Length ?? 0;

    /// <summary>One of its steps.</summary>
    public int this[int step] => (_indexes ?? [])[step];

    /// <summary>The path of the row above.</summary>
    public TreeDataGridPath Parent => Count <= 1 ? default : new(_indexes.AsSpan(0, Count - 1));

    /// <summary>The path of a child.</summary>
    public TreeDataGridPath Child(int index) => new([.. _indexes ?? [], index]);

    /// <summary>Whether another path is below this one.</summary>
    public bool IsAncestorOf(TreeDataGridPath other) => Count < other.Count && other._indexes.AsSpan(0, Count).SequenceEqual(_indexes);

    /// <summary>Reads a path such as <c>2.0.5</c>.</summary>
    public static TreeDataGridPath Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? default : new([.. text.Split('.').Select(p => int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture))]);
    }

    /// <inheritdoc/>
    public bool Equals(TreeDataGridPath other) => _indexes.AsSpan().SequenceEqual(other._indexes);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is TreeDataGridPath other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (int index in _indexes ?? [])
        {
            hash.Add(index);
        }

        return hash.ToHashCode();
    }

    /// <summary>The order from the top down, a row before its children.</summary>
    public int CompareTo(TreeDataGridPath other) => _indexes.AsSpan().SequenceCompareTo(other._indexes);

    /// <summary>Whether two paths are the same.</summary>
    public static bool operator ==(TreeDataGridPath left, TreeDataGridPath right) => left.Equals(right);

    /// <summary>Whether two paths differ.</summary>
    public static bool operator !=(TreeDataGridPath left, TreeDataGridPath right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString() => string.Join('.', _indexes ?? []);
}

/// <summary>One thing the rows are ordered by.</summary>
public sealed class TreeDataGridSortDescription
{
    /// <summary>Creates an empty description, for XAML.</summary>
    public TreeDataGridSortDescription()
    {
    }

    /// <summary>Orders by a property of the items.</summary>
    /// <param name="sortMemberPath">The property, also of an object in the item: <c>Category.Name</c>.</param>
    /// <param name="direction">The direction.</param>
    /// <param name="comparer">Compares the values, null for their own order.</param>
    public TreeDataGridSortDescription(string sortMemberPath, ListSortDirection direction = ListSortDirection.Ascending, IComparer? comparer = null)
        => (SortMemberPath, Direction, Comparer) = (sortMemberPath, direction, comparer);

    /// <summary>Orders by the values of a column.</summary>
    public TreeDataGridSortDescription(TreeDataGridColumnDefinition column, ListSortDirection direction = ListSortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(column);
        Column = column;
        SortMemberPath = column.EffectiveSortPath;
        Direction = direction;
    }

    /// <summary>The property of the items, also of an object in the item: <c>Category.Name</c>.</summary>
    public string? SortMemberPath { get; set; }

    /// <summary>The direction.</summary>
    public ListSortDirection Direction { get; set; }

    /// <summary>Compares the values, null for their own order.</summary>
    public IComparer? Comparer { get; set; }

    /// <summary>The column that it came from, if any.</summary>
    public TreeDataGridColumnDefinition? Column { get; }

    internal TreeDataGridAccessor? Accessor => string.IsNullOrEmpty(SortMemberPath) ? Column?.Accessor : TreeDataGridAccessor.FromPath(SortMemberPath);

    internal IComparer? EffectiveComparer => Comparer ?? Column?.SortComparer;

    /// <summary>Whether a column is ordered by it: its own, or one that shows the same property.</summary>
    internal bool IsFor(TreeDataGridColumnDefinition column)
        => string.IsNullOrEmpty(SortMemberPath) ? Column == column : column.EffectiveSortPath == SortMemberPath;
}

/// <summary>An event of a row.</summary>
public class TreeDataGridRowEventArgs(TreeDataGridRow row) : EventArgs
{
    /// <summary>The row.</summary>
    public TreeDataGridRow Row { get; } = row;

    /// <summary>The item that the row shows.</summary>
    public object Item => Row.Item;
}

/// <summary>An event that comes before something happens to a row.</summary>
public class TreeDataGridRowCancelEventArgs(TreeDataGridRow row) : TreeDataGridRowEventArgs(row)
{
    /// <summary>Whether it doesn't happen.</summary>
    public bool Cancel { get; set; }
}

/// <summary>A cell: a row and a column.</summary>
/// <param name="Row">The row.</param>
/// <param name="Column">The column.</param>
public readonly record struct TreeDataGridCellInfo(TreeDataGridRow Row, TreeDataGridColumnDefinition Column)
{
    /// <summary>The value in the item.</summary>
    public object? Value => Column.GetValue(Row);
}

/// <summary>Other rows or cells are selected.</summary>
public class TreeDataGridSelectionChangedEventArgs(IReadOnlyList<TreeDataGridRow> addedRows, IReadOnlyList<TreeDataGridRow> removedRows,
    IReadOnlyList<TreeDataGridCellInfo> addedCells, IReadOnlyList<TreeDataGridCellInfo> removedCells) : EventArgs
{
    /// <summary>The rows that are selected now and weren't before.</summary>
    public IReadOnlyList<TreeDataGridRow> AddedRows { get; } = addedRows;

    /// <summary>The rows that were selected before and aren't now.</summary>
    public IReadOnlyList<TreeDataGridRow> RemovedRows { get; } = removedRows;

    /// <summary>The cells that are selected now and weren't before, when cells are selected.</summary>
    public IReadOnlyList<TreeDataGridCellInfo> AddedCells { get; } = addedCells;

    /// <summary>The cells that were selected before and aren't now, when cells are selected.</summary>
    public IReadOnlyList<TreeDataGridCellInfo> RemovedCells { get; } = removedCells;

    /// <summary>The items of <see cref="AddedRows"/>.</summary>
    public IEnumerable<object> AddedItems => AddedRows.Select(r => r.Item);

    /// <summary>The items of <see cref="RemovedRows"/>.</summary>
    public IEnumerable<object> RemovedItems => RemovedRows.Select(r => r.Item);
}

/// <summary>The user starts to drag rows.</summary>
public class TreeDataGridRowDragStartingEventArgs(IReadOnlyList<TreeDataGridRow> rows) : EventArgs
{
    /// <summary>The rows, without those that come along with one above them.</summary>
    public IReadOnlyList<TreeDataGridRow> Rows { get; } = rows;

    /// <summary>The items of the rows.</summary>
    public IEnumerable<object> Items => Rows.Select(r => r.Item);

    /// <summary>Whether they stay where they are.</summary>
    public bool Cancel { get; set; }

    /// <summary>Data for other controls and applications. With it the rows are dragged there, and not inside the grid.</summary>
    public object? Data { get; set; }
}

/// <summary>The user drags rows over a place, or drops them there.</summary>
public class TreeDataGridRowDropEventArgs(IReadOnlyList<TreeDataGridRow> rows, TreeDataGridRow? target, TreeDataGridDropPosition position) : EventArgs
{
    /// <summary>The rows, without those that come along with one above them.</summary>
    public IReadOnlyList<TreeDataGridRow> Rows { get; } = rows;

    /// <summary>The items of the rows.</summary>
    public IEnumerable<object> Items => Rows.Select(r => r.Item);

    /// <summary>The row under the pointer, null when there is none.</summary>
    public TreeDataGridRow? TargetRow { get; } = target;

    /// <summary>Where they go, seen from <see cref="TargetRow"/>. Set <see cref="TreeDataGridDropPosition.None"/> to say no, or another place.</summary>
    public TreeDataGridDropPosition Position { get; set; } = position;

    /// <summary>While dropping: the application has moved them itself.</summary>
    public bool Handled { get; set; }
}

/// <summary>The user clicked a header to order the rows.</summary>
public class TreeDataGridSortingEventArgs(TreeDataGridColumnDefinition? column, IReadOnlyList<TreeDataGridSortDescription> descriptions) : EventArgs
{
    /// <summary>The column, null when the order is taken away.</summary>
    public TreeDataGridColumnDefinition? Column { get; } = column;

    /// <summary>The order that the rows get.</summary>
    public IReadOnlyList<TreeDataGridSortDescription> SortDescriptions { get; set; } = descriptions;

    /// <summary>Whether the order stays as it is; the application may order the items itself.</summary>
    public bool Cancel { get; set; }
}

/// <summary>The editing of a cell begins.</summary>
public class TreeDataGridCellEditStartingEventArgs(TreeDataGridRow row, TreeDataGridColumnDefinition column) : TreeDataGridRowCancelEventArgs(row)
{
    /// <summary>The column.</summary>
    public TreeDataGridColumnDefinition Column { get; } = column;
}

/// <summary>The editing of a cell ends.</summary>
public class TreeDataGridCellEditEndingEventArgs(TreeDataGridRow row, TreeDataGridColumnDefinition column, object? value) : TreeDataGridCellEditStartingEventArgs(row, column)
{
    /// <summary>The value that the item gets. <see cref="TreeDataGridRowCancelEventArgs.Cancel"/> leaves the item as it was.</summary>
    public object? NewValue { get; set; } = value;
}

/// <summary>The item didn't take a value that the user wrote. The editor stays open.</summary>
public class TreeDataGridCellEditFailedEventArgs(TreeDataGridRow row, TreeDataGridColumnDefinition column, object? value, Exception exception) : TreeDataGridRowEventArgs(row)
{
    /// <summary>The column.</summary>
    public TreeDataGridColumnDefinition Column { get; } = column;

    /// <summary>The value.</summary>
    public object? Value { get; } = value;

    /// <summary>Why not.</summary>
    public Exception Exception { get; } = exception;

    /// <summary>What the user is told.</summary>
    public string Message { get; set; } = exception.Message;
}
