// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>The part of the grid that scrolls, with the scroll bars of the theme. The keys belong to the grid.</summary>
internal sealed class TreeDataGridScroller : ScrollViewer
{
    internal TreeDataGridScroller(TreeDataGrid grid)
    {
        Grid = grid;
        CanContentScroll = true;
        Focusable = false;
        IsTabStop = false;
        PanningMode = PanningMode.Both;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        SetResourceReference(StyleProperty, typeof(ScrollViewer));
    }

    internal TreeDataGrid Grid { get; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => new ScrollViewerAutomationPeer(this);
}

/// <summary>The rows in view. Those that leave it are used for the ones that come.</summary>
internal sealed class TreeDataGridBody : FrameworkElement, IScrollInfo
{
    private readonly TreeDataGrid _grid;
    private readonly List<TreeDataGridRowPresenter> _children = [];
    private readonly Dictionary<TreeDataGridRow, TreeDataGridRowPresenter> _shown = [];
    private readonly Stack<TreeDataGridRowPresenter> _spare = [];
    private readonly HashSet<TreeDataGridRow> _measured = [];
    private Size _extent;
    private Point _offset;
    private double _wrapWidths;
    private int _firstRow;
    private int _lastRow = -1;
    private bool _stale;

    internal TreeDataGridBody(TreeDataGrid grid)
    {
        _grid = grid;
        ClipToBounds = true;
        Focusable = false;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
    }

    internal TreeDataGridRowHeights Heights { get; } = new();

    internal Size ViewportSize { get; private set; }

    internal double FrozenWidth { get; private set; }

    /// <summary>The rows that have elements, from the top down.</summary>
    internal IEnumerable<TreeDataGridRow> ShownRows => _shown.Keys.Where(r => r.Index >= _firstRow && r.Index <= _lastRow).OrderBy(r => r.Index);

    internal TreeDataGridRowPresenter? ElementOf(TreeDataGridRow row) => _shown.GetValueOrDefault(row);

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    // ---- What has changed ----

    internal void OnRowsChanged()
    {
        _measured.Clear();
        _stale = true;
        InvalidateMeasure();
        _grid.Overlay.InvalidateVisual();
    }

    internal void OnRowChanged(TreeDataGridRow row)
    {
        _measured.Remove(row);
        if (_shown.TryGetValue(row, out TreeDataGridRowPresenter? element))
        {
            element.Update();
            InvalidateMeasure();
        }
    }

    internal void ForgetSizes()
    {
        _measured.Clear();
        Heights.Forget();
        _stale = true;
        InvalidateMeasure();
    }

    internal void Refresh()
    {
        foreach (TreeDataGridRowPresenter element in _shown.Values)
        {
            element.Refresh();
        }
    }

    internal void EndWatches()
    {
        foreach (TreeDataGridRow row in _shown.Keys.ToList())
        {
            Release(row);
        }
    }

    internal void DropRows()
    {
        EndWatches();
        _spare.Clear();
        foreach (TreeDataGridRowPresenter element in _children)
        {
            element.DropCells();
            RemoveVisualChild(element);
        }

        _children.Clear();
        InvalidateMeasure();
    }

    // ---- Places ----

    /// <summary>Where a column is now, from the side where text begins.</summary>
    internal (double From, double To) PlaceOf(ITreeDataGridViewColumn column)
    {
        double start = column.IsFrozen ? column.Offset : column.Offset - _offset.X;
        return (_grid.Snap(start), _grid.Snap(start + column.ActualWidth));
    }

    internal (double Top, double Bottom) PlaceOf(int row) => (_grid.Snap(Heights.TopOf(row) - _offset.Y), _grid.Snap(Heights.TopOf(row + 1) - _offset.Y));

    /// <summary>The columns of which something can be seen.</summary>
    internal List<TreeDataGridColumn> ColumnsInView => _grid.VisibleColumns.FindAll(c =>
    {
        ITreeDataGridViewColumn column = c;
        (double from, double to) = PlaceOf(column);
        return column.IsFrozen ? from < ViewportSize.Width : to > FrozenWidth && from < ViewportSize.Width;
    });

    // ---- Layout ----

    protected override Size MeasureOverride(Size availableSize)
    {
        IReadOnlyList<TreeDataGridRow> rows = _grid.ActualSource.Rows;
        List<TreeDataGridColumn> columns = _grid.VisibleColumns;
        bool uniform = _grid.RowHeight > 0 || !columns.Exists(c => c.Definition.WrapsText || c is TreeDataGridTemplateColumn { SizesRow: true });
        bool sameRows = rows.Count == Heights.Count;
        Heights.Update(rows, _grid.DefaultRowHeight, uniform);
        if (_stale)
        {
            _stale = false;
            foreach (TreeDataGridRowPresenter element in _shown.Values.Where(e => e.Row!.Index >= 0))
            {
                element.Update();
            }
        }

        foreach (ITreeDataGridViewColumn column in columns)
        {
            if (column.NaturalWidth == 0 && column.Definition.Width.IsAuto)
            {
                column.NaturalWidth = _grid.HeadersVisible ? _grid.HeaderRow.NaturalWidth((TreeDataGridColumn)column) : 0;
            }
        }

        double moved = 0, width = 0;
        for (int pass = 0; pass < 6; pass++)
        {
            width = TreeDataGridColumnLayout.Arrange(columns, double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, _grid.ColumnFitting, Math.Min(_grid.FrozenColumnCount, Math.Max(0, columns.Count - 1)));
            FrozenWidth = _grid.Snap(columns.Sum(c => ((ITreeDataGridViewColumn)c).IsFrozen ? ((ITreeDataGridViewColumn)c).ActualWidth : 0));

            // In a panel that gives any room, the grid doesn't make elements for all of its rows.
            ViewportSize = new Size(double.IsInfinity(availableSize.Width) ? width : availableSize.Width, double.IsInfinity(availableSize.Height) ? Math.Min(Heights.Total, 600) : availableSize.Height);
            _extent = new Size(width, Heights.Total);
            _offset = new Point(_grid.Snap(Clamp(_offset.X, _extent.Width - ViewportSize.Width)), _grid.Snap(Clamp(_offset.Y + moved, _extent.Height - ViewportSize.Height)));
            moved = 0;
            double wraps = uniform ? 0 : columns.Aggregate(0.0, (sum, c) => sum * 31 + (c.Definition.WrapsText || c is TreeDataGridTemplateColumn ? ((ITreeDataGridViewColumn)c).ActualWidth : 0));
            if (wraps != _wrapWidths)
            {
                _wrapWidths = wraps;
                _measured.Clear();
            }

            if (!MeasureRows(rows, columns, uniform, sameRows, ref moved))
            {
                break;
            }
        }

        Realize(rows);
        ScrollOwner?.InvalidateScrollInfo();
        _grid.HeaderRow.InvalidateMeasure();
        _grid.HeaderRow.InvalidateArrange();
        _grid.Overlay.InvalidateVisual();
        return new Size(Math.Min(availableSize.Width, width), Math.Min(availableSize.Height, Math.Min(Heights.Total, double.IsInfinity(availableSize.Height) ? 600 : double.PositiveInfinity)));
    }

    private static double Clamp(double value, double most) => Math.Max(0, Math.Min(value, most));

    /// <summary>Measures the rows in view that weren't yet. True when a size is another one now.</summary>
    private bool MeasureRows(IReadOnlyList<TreeDataGridRow> rows, List<TreeDataGridColumn> columns, bool uniform, bool sameRows, ref double moved)
    {
        int before = _firstRow;
        (_firstRow, _lastRow) = (Math.Max(0, Heights.RowAt(_offset.Y)), -1);
        bool changed = false;
        if (rows.Count == 0 || columns.Count == 0)
        {
            return false;
        }

        // The elements that aren't needed go first, so that they are used for the rows that come.
        _lastRow = Heights.RowAt(_offset.Y + ViewportSize.Height);
        ReleaseOthers();
        double y = Heights.TopOf(_firstRow) - _offset.Y;
        for (int i = _firstRow; i < rows.Count && y < ViewportSize.Height; i++)
        {
            _lastRow = i;
            if (_measured.Add(rows[i]))
            {
                foreach (ITreeDataGridViewColumn column in columns)
                {
                    if (column.Definition.Width.IsAuto && NaturalSize(rows[i], (TreeDataGridColumn)column, double.PositiveInfinity).Width is double width && width > column.NaturalWidth)
                    {
                        column.NaturalWidth = width;
                        changed = true;
                    }
                }

                if (!uniform)
                {
                    double height = _grid.DefaultRowHeight;
                    foreach (TreeDataGridColumn column in columns)
                    {
                        if (column.Definition.WrapsText || column is TreeDataGridTemplateColumn { SizesRow: true })
                        {
                            height = Math.Max(height, _grid.Snap(Math.Ceiling(NaturalSize(rows[i], column, ((ITreeDataGridViewColumn)column).ActualWidth).Height)));
                        }
                    }

                    double more = Heights.Set(i, height);
                    changed |= more != 0;
                    if (sameRows && i < before)
                    {
                        // Scrolling up: what is in view stays where it is.
                        moved += more;
                    }
                }
            }

            y += Heights.HeightOf(i);
        }

        return changed;
    }

    internal Size NaturalSize(TreeDataGridRow row, TreeDataGridColumn column, double width) => ((TreeDataGridCell)ElementFor(row).GetOrMake(column)).NaturalSize(width);

    private TreeDataGridRowPresenter ElementFor(TreeDataGridRow row)
    {
        if (_shown.TryGetValue(row, out TreeDataGridRowPresenter? element))
        {
            return element;
        }

        if (!_spare.TryPop(out element))
        {
            element = new TreeDataGridRowPresenter(_grid);
            _children.Add(element);
            AddVisualChild(element);
        }

        _shown[row] = element;
        element.Visibility = Visibility.Visible;
        element.Bind(row);
        return element;
    }

    /// <summary>A row in view, or one with the keyboard in it.</summary>
    private bool IsNeeded(TreeDataGridRow row)
        => (row.Index >= _firstRow && row.Index <= _lastRow) || (row.Index >= 0 && (_grid.Controller.Edited?.Row == row || _shown[row].IsKeyboardFocusWithin));

    private void Release(TreeDataGridRow row)
    {
        if (_shown.Remove(row, out TreeDataGridRowPresenter? element))
        {
            if (element.IsKeyboardFocusWithin)
            {
                _grid.Focus();
            }

            element.Unbind();
            element.Visibility = Visibility.Collapsed;
            _spare.Push(element);
        }
    }

    private void ReleaseOthers()
    {
        foreach (TreeDataGridRow row in _shown.Keys.Where(r => !IsNeeded(r)).ToList())
        {
            Release(row);
        }
    }

    private void Realize(IReadOnlyList<TreeDataGridRow> rows)
    {
        ReleaseOthers();
        for (int i = _firstRow; i <= _lastRow && i < rows.Count; i++)
        {
            ElementFor(rows[i]);
        }

        // (not without end after a large window)
        while (_spare.Count > 40 && _spare.TryPop(out TreeDataGridRowPresenter? element))
        {
            element.DropCells();
            _children.Remove(element);
            RemoveVisualChild(element);
        }

        List<TreeDataGridColumn> columns = ColumnsInView;
        foreach ((TreeDataGridRow row, TreeDataGridRowPresenter element) in _shown)
        {
            element.Update(columns);
            element.InvalidateMeasure();
            element.InvalidateArrange();
            (double top, double bottom) = PlaceOf(row.Index);
            element.Measure(new Size(ViewportSize.Width, bottom - top));
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach ((TreeDataGridRow row, TreeDataGridRowPresenter element) in _shown)
        {
            if (row.Index >= 0 && row.Index < Heights.Count)
            {
                (double top, double bottom) = PlaceOf(row.Index);
                element.Arrange(new Rect(0, top, ViewportSize.Width, bottom - top));
            }
        }

        return finalSize;
    }

    // ---- Scrolling ----

    public ScrollViewer? ScrollOwner { get; set; }

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; }

    public double ExtentWidth => _extent.Width;

    public double ExtentHeight => _extent.Height;

    public double ViewportWidth => ViewportSize.Width;

    public double ViewportHeight => ViewportSize.Height;

    public double HorizontalOffset => _offset.X;

    public double VerticalOffset => _offset.Y;

    public void SetHorizontalOffset(double offset) => ScrollBy(new Point(double.IsNaN(offset) ? 0 : offset, _offset.Y));

    public void SetVerticalOffset(double offset) => ScrollBy(new Point(_offset.X, double.IsNaN(offset) ? 0 : offset));

    private void ScrollBy(Point to)
    {
        to = new Point(_grid.Snap(Clamp(to.X, _extent.Width - ViewportSize.Width)), _grid.Snap(Clamp(to.Y, _extent.Height - ViewportSize.Height)));
        if (to != _offset)
        {
            _offset = to;
            InvalidateMeasure();
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    private const double WheelRows = 3;

    private double Line => Heights.Default;

    public void LineUp() => SetVerticalOffset(_offset.Y - Line);

    public void LineDown() => SetVerticalOffset(_offset.Y + Line);

    public void LineLeft() => SetHorizontalOffset(_offset.X - 40);

    public void LineRight() => SetHorizontalOffset(_offset.X + 40);

    public void PageUp() => SetVerticalOffset(_offset.Y - Math.Max(Line, ViewportSize.Height - Line));

    public void PageDown() => SetVerticalOffset(_offset.Y + Math.Max(Line, ViewportSize.Height - Line));

    public void PageLeft() => SetHorizontalOffset(_offset.X - Math.Max(40, ViewportSize.Width - FrozenWidth));

    public void PageRight() => SetHorizontalOffset(_offset.X + Math.Max(40, ViewportSize.Width - FrozenWidth));

    public void MouseWheelUp() => SetVerticalOffset(_offset.Y - Line * WheelRows);

    public void MouseWheelDown() => SetVerticalOffset(_offset.Y + Line * WheelRows);

    public void MouseWheelLeft() => SetHorizontalOffset(_offset.X - 120);

    public void MouseWheelRight() => SetHorizontalOffset(_offset.X + 120);

    /// <summary>A control in a cell got the keyboard: all of the cell comes into view.</summary>
    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        for (DependencyObject? up = visual; up is not null && up != this; up = VisualTreeHelper.GetParent(up))
        {
            if (up is TreeDataGridCell { Row: { } row, Column: { } column })
            {
                _grid.ScrollTo(row, column);
                break;
            }
        }

        return rectangle;
    }
}

/// <summary>What is drawn above the rows: where dragged rows go, the edge of frozen columns, what is wrong with a value.</summary>
internal sealed class TreeDataGridOverlay : FrameworkElement
{
    private readonly TreeDataGrid _grid;

    internal TreeDataGridOverlay(TreeDataGrid grid)
    {
        _grid = grid;
        IsHitTestVisible = false;
        Focusable = false;
        ClipToBounds = true;
    }

    protected override void OnRender(DrawingContext drawingContext) => _grid.PaintOverlay(drawingContext, new Vector(_grid.BorderThickness.Left, _grid.BorderThickness.Top));
}
