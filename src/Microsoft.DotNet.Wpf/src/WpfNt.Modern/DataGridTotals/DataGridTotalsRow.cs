// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>The row of totals: a cell below each visible column, which moves with it.</summary>
internal sealed class DataGridTotalsRow : Panel
{
    private readonly Dictionary<DataGridColumn, DataGridTotalCell> _cells = [];
    private readonly List<DataGridTotalCell> _order = [];
    // Where the columns were at the last layout: the first one, the scroll offset, and the width of each.
    private readonly List<double> _places = [];
    private int _frozen;

    public DataGridTotalsRow(DataGridTotalsState state)
    {
        State = state;
        VerticalAlignment = VerticalAlignment.Bottom;
        ClipToBounds = true;
        // One tab stop after the cells; the arrow keys go from total to total.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
    }

    internal DataGridTotalsState State { get; }

    internal DataGridTotalCell Cell(DataGridColumn column) => _cells.GetValueOrDefault(column);

    internal void CloseMenu()
    {
        foreach (DataGridTotalCell cell in _order)
        {
            cell.CloseMenu();
        }
    }

    /// <summary>Shows the totals that were calculated.</summary>
    internal void Update()
    {
        Follow();
        foreach (DataGridTotalCell cell in _order)
        {
            cell.Update();
        }
    }

    /// <summary>Looks at the cells again: another theme has other distances.</summary>
    internal void ForgetCells()
    {
        foreach (DataGridTotalCell cell in _order)
        {
            cell.IsFollowing = false;
        }
    }

    /// <summary>Goes where the columns are now.</summary>
    internal void Follow()
    {
        DataGrid grid = State.Grid;
        List<DataGridColumn> columns = [.. grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex)];
        if (!columns.SequenceEqual(_order.Select(c => c.Column)))
        {
            foreach (DataGridColumn gone in _cells.Keys.Except(columns).ToList())
            {
                _cells[gone].CloseMenu();
                _cells.Remove(gone);
            }

            DataGridTotalCell focused = _order.FirstOrDefault(c => c.IsKeyboardFocused);
            _order.Clear();
            foreach (DataGridColumn column in columns)
            {
                if (!_cells.TryGetValue(column, out DataGridTotalCell cell))
                {
                    _cells.Add(column, cell = new DataGridTotalCell(this, column));
                    cell.Update();
                }

                _order.Add(cell);
            }

            Children.Clear();
            foreach (DataGridTotalCell cell in _order)
            {
                Children.Add(cell);
            }

            focused?.Focus();
            _places.Clear();
        }

        double[] places = [grid.CellsPanelHorizontalOffset, grid.HorizontalScrollOffset, .. columns.Select(c => c.ActualWidth)];
        if (_frozen != grid.FrozenColumnCount || !_places.SequenceEqual(places))
        {
            _frozen = grid.FrozenColumnCount;
            _places.Clear();
            _places.AddRange(places);
            // In a column that was too narrow for its texts, these were not at their place.
            ForgetCells();
            InvalidateMeasure();
            InvalidateArrange();
        }

        foreach (DataGridTotalCell cell in _order)
        {
            cell.FollowCells();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DataGridTotalsRowAutomationPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (DataGridTotalCell cell in _order)
        {
            cell.Measure(new Size(cell.Column.ActualWidth, double.PositiveInfinity));
            height = Math.Max(height, cell.DesiredSize.Height);
        }

        // As high as the rows, unless these are made for pictures and several lines.
        double rows = State.Grid.RowHeight;
        return new Size(0, Math.Ceiling(double.IsFinite(rows) ? Math.Max(height, Math.Min(rows, height * 1.4)) : height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        DataGrid grid = State.Grid;
        double frozen = grid.CellsPanelHorizontalOffset, x = frozen;
        for (int i = 0; i < _order.Count; i++)
        {
            DataGridTotalCell cell = _order[i];
            double width = cell.Column.ActualWidth, left = x;
            if (i < _frozen)
            {
                frozen = x + width;
            }
            else
            {
                left -= grid.HorizontalScrollOffset;
            }

            // Columns that scroll go behind the frozen ones and the row headers.
            double hidden = Math.Clamp(frozen - left, 0, width);
            cell.Clip = i < _frozen || hidden == 0 ? null : new RectangleGeometry(new Rect(hidden, 0, width - hidden, finalSize.Height));
            cell.Arrange(new Rect(left, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(ModernTheme.Brush(ModernTheme.WithOpacity(GridVisualPaint.Neutral(this), 0.08)), null, new Rect(RenderSize));
        Brush line = State.Grid.HorizontalGridLinesBrush is { } own && State.Grid.GridLinesVisibility is DataGridGridLinesVisibility.All or DataGridGridLinesVisibility.Horizontal
            ? own : ModernTheme.Brush(GridVisualPaint.Border(this));
        drawingContext.DrawRectangle(line, null, new Rect(0, 0, RenderSize.Width, 1));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.OriginalSource is not DataGridTotalCell cell)
        {
            return;
        }

        // The grid takes these keys for its cells.
        int index = _order.IndexOf(cell);
        switch (e.Key)
        {
            case Key.Left or Key.Right:
                // In a grid from right to left the next column is at the left.
                Go(index + ((e.Key == Key.Right) == (FlowDirection == FlowDirection.LeftToRight) ? 1 : -1));
                break;
            case Key.Home:
                Go(0);
                break;
            case Key.End:
                Go(_order.Count - 1);
                break;
            case Key.Up:
                FocusRows(cell.Column);
                break;
            case Key.Tab when (Keyboard.Modifiers & ~ModifierKeys.Shift) == 0:
                e.Handled = cell.MoveFocus(new TraversalRequest(Keyboard.Modifiers == ModifierKeys.Shift ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                return;
            case Key.Down or Key.PageUp or Key.PageDown or Key.F2 or Key.Delete:
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Go(int index)
    {
        if (index >= 0 && index < _order.Count)
        {
            State.Grid.ScrollIntoView(null, _order[index].Column);
            _order[index].Focus();
        }
    }

    private void FocusRows(DataGridColumn column)
    {
        DataGrid grid = State.Grid;
        object item = grid.CurrentItem is { } current && current != DependencyProperty.UnsetValue && grid.Items.Contains(current) ? current
            : grid.Items.Count > 0 ? grid.Items[^1] : null;
        if (item is null)
        {
            return;
        }

        grid.ScrollIntoView(item, column);
        grid.UpdateLayout();
        grid.CurrentCell = new DataGridCellInfo(item, column);
        for (DependencyObject node = column.GetCellContent(item); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is DataGridCell cell)
            {
                cell.Focus();
                break;
            }
        }
    }
}

/// <summary>The total of one column: the name of the function and the value, or only the value where there is no room.</summary>
internal sealed class DataGridTotalCell : Panel
{
    private readonly DataGridTotalsRow _row;
    private readonly TextBlock _label, _value;
    private ContextMenu _menu;
    private Thickness _padding = new(8, 6, 8, 6);
    private HorizontalAlignment _alignment = HorizontalAlignment.Left;

    public DataGridTotalCell(DataGridTotalsRow row, DataGridColumn column)
    {
        (_row, Column) = (row, column);
        _label = new TextBlock { Opacity = 0.7 };
        _value = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        Children.Add(_label);
        Children.Add(_value);
        Background = Brushes.Transparent;
        FocusVisualStyle = null;
    }

    internal DataGridColumn Column { get; }

    internal DataGridTotal Total { get; private set; }

    /// <summary>Whether the alignment and the distances are those of the column's cells.</summary>
    internal bool IsFollowing { get; set; }

    internal bool CanChange => DataGridTotals.GetCanUserChange(_row.State.Grid);

    internal string PartName => string.Format(CultureInfo.CurrentCulture, _row.State.Text("CellText"), DataGridFilterHeader.HeaderText(Column));

    /// <summary>The texts shown, for the tests.</summary>
    internal (string Label, string Value) Texts => (_label.Opacity > 0 ? _label.Text : "", _value.Text);

    internal void Update()
    {
        Total = _row.State.Shown(Column);
        bool canChange = CanChange;
        Focusable = canChange;
        _label.Text = Total?.Label ?? "";
        _value.Text = Total?.Text ?? "";
        ToolTip = Total?.FullText is { Length: > 0 } text ? text : canChange ? PartName : null;
        InvalidateMeasure();
    }

    /// <summary>Takes the alignment and the distance to the borders from a cell of the column, once one is there.</summary>
    internal void FollowCells()
    {
        if (IsFollowing)
        {
            return;
        }

        foreach (DataGridRow row in RealizedRows())
        {
            if (Column.GetCellContent(row) is not { ActualWidth: > 0 } content || content is not (TextBlock or ButtonBase))
            {
                continue;
            }

            DependencyObject node = content;
            while (node is not null and not DataGridCell)
            {
                node = VisualTreeHelper.GetParent(node);
            }

            if (node is not DataGridCell cell)
            {
                continue;
            }

            HorizontalAlignment alignment = Has(HorizontalAlignment.Right, TextAlignment.Right) ? HorizontalAlignment.Right
                : Has(HorizontalAlignment.Center, TextAlignment.Center) ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            Rect bounds = content.TransformToAncestor(cell).TransformBounds(new Rect(content.RenderSize));
            Thickness inner = content is TextBlock text ? text.Padding : default;
            double left = bounds.Left + inner.Left, right = cell.ActualWidth - bounds.Right + inner.Right;
            if ((alignment == HorizontalAlignment.Right ? right : left) < 0)
            {
                // A column that is still narrow, as at the first layout: the text goes over the border.
                continue;
            }

            IsFollowing = true;
            _alignment = alignment;
            // The other side has the same distance; a narrower content tells nothing about it.
            double side = _alignment == HorizontalAlignment.Center ? 4 : Math.Clamp(_alignment == HorizontalAlignment.Right ? right : left, 2, 24);
            _padding = new Thickness(side, 6, side, 6);
            InvalidateMeasure();
            break;

            bool Has(HorizontalAlignment alignment, TextAlignment texts) =>
                cell.HorizontalContentAlignment == alignment || content.HorizontalAlignment == alignment || (content as TextBlock)?.TextAlignment == texts;
        }
    }

    internal bool OpenMenu()
    {
        if (!CanChange)
        {
            return false;
        }

        CloseMenu();
        DataGridTotalsState state = _row.State;
        FilterReader reader = state.Reader(Column);
        DataGridTotalFunction current = DataGridTotals.GetFunction(Column);
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Top };
        AutomationProperties.SetName(menu, PartName);
        foreach (DataGridTotalFunction function in state.Functions(Column, reader))
        {
            var item = new MenuItem { Header = state.FunctionText(function, reader), IsCheckable = true, IsChecked = function == current, Tag = function };
            item.Click += (s, e) => Column.SetCurrentValue(DataGridTotals.FunctionProperty, function);
            menu.Items.Add(item);
        }

        menu.Closed += (s, e) =>
        {
            if (_menu == menu)
            {
                _menu = null;
                InvalidateVisual();
                // The window of the menu had the focus.
                if (Keyboard.FocusedElement is null && IsVisible)
                {
                    Focus();
                }
            }
        };
        _menu = menu;
        Focus();
        menu.IsOpen = true;
        InvalidateVisual();
        return true;
    }

    internal void CloseMenu()
    {
        if (_menu is { } menu)
        {
            _menu = null;
            menu.IsOpen = false;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DataGridTotalCellAutomationPeer(this);

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = Math.Max(0, availableSize.Width - _padding.Left - _padding.Right);
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _value.Measure(new Size(width, double.PositiveInfinity));
        // An empty text has a line's height too: the row is as high without totals.
        return new Size(0, Math.Max(_label.DesiredSize.Height, _value.DesiredSize.Height) + _padding.Top + _padding.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double width = Math.Max(0, finalSize.Width - _padding.Left - _padding.Right);
        double value = Math.Min(width, _value.DesiredSize.Width), label = _label.Text.Length == 0 ? 0 : _label.DesiredSize.Width + 5;
        bool fits = label + value <= width;
        _label.Opacity = fits ? 0.7 : 0;
        label = fits ? label : 0;
        double left = _padding.Left + _alignment switch
        {
            HorizontalAlignment.Right => width - value - label,
            HorizontalAlignment.Center => (width - value - label) / 2,
            _ => 0,
        };
        double height = Math.Max(_label.DesiredSize.Height, _value.DesiredSize.Height), top = Math.Round((finalSize.Height - height) / 2);
        _label.Arrange(new Rect(left, top, _label.DesiredSize.Width, height));
        _value.Arrange(new Rect(left + label, top, value, height));
        return finalSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (!Focusable)
        {
            return;
        }

        var bounds = new Rect(0, 2, RenderSize.Width, Math.Max(0, RenderSize.Height - 3));
        if (IsMouseOver || _menu is not null)
        {
            drawingContext.DrawRoundedRectangle(ModernTheme.Brush(ModernTheme.WithOpacity(GridVisualPaint.Neutral(this), 0.18)), null, bounds, 4, 4);
        }

        if (IsKeyboardFocused)
        {
            Color accent = NavigationTheme.Accent(this, "DataGridTotals.Focus", "#4F46E5", "#A5A0FF");
            bounds = new Rect(0.75, bounds.Y + 0.75, Math.Max(0, bounds.Width - 1.5), Math.Max(0, bounds.Height - 1.5));
            drawingContext.DrawRoundedRectangle(null, ModernDraw.Pen(ModernTheme.Brush(accent), 1.5), bounds, 4, 4);
        }
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty || e.Property == IsKeyboardFocusedProperty)
        {
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Opens on the release, or the menu would close at once.
        e.Handled = CanChange;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!e.Handled)
        {
            e.Handled = OpenMenu();
        }
    }

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);
        if (!e.Handled)
        {
            // Otherwise the grid's own context menu.
            e.Handled = OpenMenu();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == 0 && e.Key is (Key.Space or Key.Enter or Key.F4))
        {
            e.Handled = OpenMenu();
        }
    }

    private IEnumerable<DataGridRow> RealizedRows()
    {
        DataGrid grid = _row.State.Grid;
        // The rows from the first one shown, a few of them.
        if (grid.InternalItemsHost is Panel host)
        {
            foreach (DataGridRow row in host.Children.OfType<DataGridRow>().Take(3))
            {
                yield return row;
            }
        }
    }
}
