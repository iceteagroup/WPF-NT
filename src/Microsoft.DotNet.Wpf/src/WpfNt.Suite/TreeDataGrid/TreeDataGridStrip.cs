// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>A row of a <see cref="TreeDataGrid"/> or its headers: an element for each column in view.</summary>
public abstract class TreeDataGridStrip : Control
{
    /// <summary>The columns that scroll, cut off where the frozen ones are.</summary>
    private sealed class Part : FrameworkElement
    {
        internal readonly List<FrameworkElement> Children = [];

        internal Part()
        {
            ClipToBounds = true;
            Focusable = false;
        }

        internal void Add(FrameworkElement child)
        {
            Children.Add(child);
            AddVisualChild(child);
        }

        internal void Remove(FrameworkElement child)
        {
            if (Children.Remove(child))
            {
                RemoveVisualChild(child);
            }
        }

        protected override int VisualChildrenCount => Children.Count;

        protected override Visual GetVisualChild(int index) => Children[index];
    }

    private readonly Part _part = new();
    private readonly List<FrameworkElement> _frozen = [];
    private readonly Dictionary<TreeDataGridColumn, FrameworkElement> _cells = [];
    private readonly Dictionary<TreeDataGridColumn, FrameworkElement> _spare = [];

    private protected TreeDataGridStrip(TreeDataGrid grid)
    {
        Owner = grid;
        Focusable = false;
        IsTabStop = false;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        AddVisualChild(_part);
    }

    /// <summary>The grid.</summary>
    [Browsable(false)]
    public TreeDataGrid Owner { get; }

    private protected IReadOnlyDictionary<TreeDataGridColumn, FrameworkElement> Cells => _cells;

    internal FrameworkElement? CellOf(TreeDataGridColumn column) => _cells.GetValueOrDefault(column);

    private protected abstract FrameworkElement Make(TreeDataGridColumn column);

    /// <summary>An element begins to show the column of this row.</summary>
    private protected abstract void Prepare(FrameworkElement element, TreeDataGridColumn column);

    private protected abstract void Clear(FrameworkElement element);

    internal FrameworkElement GetOrMake(TreeDataGridColumn column)
    {
        if (_cells.TryGetValue(column, out FrameworkElement? element))
        {
            return element;
        }

        if (_spare.Remove(column, out element))
        {
            element.Visibility = Visibility.Visible;
        }
        else
        {
            element = Make(column);
            Place(element, column);
        }

        _cells[column] = element;
        Prepare(element, column);
        return element;
    }

    private void Place(FrameworkElement element, TreeDataGridColumn column)
    {
        if (((ITreeDataGridViewColumn)column).IsFrozen)
        {
            _frozen.Add(element);
            AddVisualChild(element);
        }
        else
        {
            _part.Add(element);
        }
    }

    private void Unplace(FrameworkElement element)
    {
        if (_frozen.Remove(element))
        {
            RemoveVisualChild(element);
        }

        _part.Remove(element);
    }

    /// <summary>Only the columns in view have elements.</summary>
    internal void Update(List<TreeDataGridColumn> columns)
    {
        foreach (TreeDataGridColumn column in _cells.Keys.Where(c => !columns.Contains(c) && !_cells[c].IsKeyboardFocusWithin).ToList())
        {
            Release(column);
        }

        foreach (TreeDataGridColumn column in _spare.Keys.Where(c => c.Grid is null).ToList())
        {
            Unplace(_spare[column]);
            _spare.Remove(column);
        }

        foreach (TreeDataGridColumn column in columns)
        {
            FrameworkElement element = GetOrMake(column);
            if (_frozen.Contains(element) != ((ITreeDataGridViewColumn)column).IsFrozen)
            {
                Unplace(element);
                Place(element, column);
            }

            int tab = Owner.VisibleColumns.IndexOf(column);
            if (KeyboardNavigation.GetTabIndex(element) != tab)
            {
                KeyboardNavigation.SetTabIndex(element, tab);
            }
        }
    }

    private void Release(TreeDataGridColumn column)
    {
        if (_cells.Remove(column, out FrameworkElement? element))
        {
            Clear(element);
            element.Visibility = Visibility.Collapsed;
            _spare[column] = element;
        }
    }

    private protected void ReleaseAll()
    {
        // The elements stay with their columns, so that another row only gives them its values.
        foreach (FrameworkElement element in _cells.Values)
        {
            Clear(element);
        }
    }

    private protected void PrepareAll()
    {
        foreach ((TreeDataGridColumn column, FrameworkElement element) in _cells)
        {
            Prepare(element, column);
        }
    }

    internal void DropCells()
    {
        foreach (TreeDataGridColumn column in _cells.Keys.ToList())
        {
            Release(column);
        }

        foreach (FrameworkElement element in _spare.Values)
        {
            Unplace(element);
        }

        _spare.Clear();
    }

    /// <summary>What is seen is drawn again.</summary>
    internal virtual void Refresh() => InvalidateVisual();

    /// <inheritdoc/>
    protected override void OnTemplateChanged(ControlTemplate oldTemplate, ControlTemplate newTemplate)
    {
        // (the cells are its look)
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _part is null ? 0 : 1 + _frozen.Count;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? _part : _frozen[index - 1];

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        foreach ((TreeDataGridColumn column, FrameworkElement element) in _cells)
        {
            (double from, double to) = Owner.Body.PlaceOf(column);
            element.Measure(new Size(to - from, constraint.Height));
        }

        _part.Measure(constraint);
        return new Size(double.IsInfinity(constraint.Width) ? 0 : constraint.Width, double.IsInfinity(constraint.Height) ? 0 : constraint.Height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        double frozen = Math.Min(Owner.Body.FrozenWidth, arrangeBounds.Width);
        _part.Arrange(new Rect(frozen, 0, arrangeBounds.Width - frozen, arrangeBounds.Height));
        foreach ((TreeDataGridColumn column, FrameworkElement element) in _cells)
        {
            (double from, double to) = Owner.Body.PlaceOf(column);
            element.Arrange(new Rect(((ITreeDataGridViewColumn)column).IsFrozen ? from : from - frozen, 0, to - from, arrangeBounds.Height));
        }

        return arrangeBounds;
    }
}

/// <summary>The element that shows a row. Its DataContext is the item, so a <see cref="TreeDataGrid.RowStyle"/> can depend on it.</summary>
public class TreeDataGridRowPresenter : TreeDataGridStrip
{
    private static readonly DependencyPropertyKey s_isSelectedKey = DependencyProperty.RegisterReadOnly(nameof(IsSelected), typeof(bool), typeof(TreeDataGridRowPresenter), new FrameworkPropertyMetadata(false));
    private static readonly DependencyPropertyKey s_isExpandedKey = DependencyProperty.RegisterReadOnly(nameof(IsExpanded), typeof(bool), typeof(TreeDataGridRowPresenter), new FrameworkPropertyMetadata(false));
    private static readonly DependencyPropertyKey s_levelKey = DependencyProperty.RegisterReadOnly(nameof(Level), typeof(int), typeof(TreeDataGridRowPresenter), new FrameworkPropertyMetadata(0));

    /// <summary>Identifies the <see cref="IsSelected"/> property.</summary>
    public static readonly DependencyProperty IsSelectedProperty = s_isSelectedKey.DependencyProperty;

    /// <summary>Identifies the <see cref="IsExpanded"/> property.</summary>
    public static readonly DependencyProperty IsExpandedProperty = s_isExpandedKey.DependencyProperty;

    /// <summary>Identifies the <see cref="Level"/> property.</summary>
    public static readonly DependencyProperty LevelProperty = s_levelKey.DependencyProperty;

    private TreeDataGridItemWatch? _watch;

    internal TreeDataGridRowPresenter(TreeDataGrid grid) : base(grid)
    {
        if (grid.RowStyle is { } style)
        {
            Style = style;
        }
    }

    /// <summary>The row.</summary>
    [Browsable(false)]
    public TreeDataGridRow? Row { get; private set; }

    /// <summary>Whether the row is selected.</summary>
    [Browsable(false)]
    public bool IsSelected => (bool)GetValue(IsSelectedProperty);

    /// <summary>Whether the children of the row show.</summary>
    [Browsable(false)]
    public bool IsExpanded => (bool)GetValue(IsExpandedProperty);

    /// <summary>How many rows are above it in the hierarchy.</summary>
    [Browsable(false)]
    public int Level => (int)GetValue(LevelProperty);

    /// <summary>The background of the cells that have none.</summary>
    internal Brush Fill { get; private set; } = Brushes.Transparent;

    /// <summary>Whether <see cref="Fill"/> shows that the row is selected.</summary>
    internal bool ShowsSelected { get; private set; }

    internal void Bind(TreeDataGridRow row)
    {
        Row = row;
        DataContext = row.Item;
        List<string[]> paths = [.. Owner.VisibleColumns.Select(c => c.Definition.Accessor?.Segments ?? []).Where(p => p.Length > 0)];
        _watch = new TreeDataGridItemWatch(row, paths, all: true, static (source, changed, property) => source.RowContentChanged(changed, property));
        SetState();
        PrepareAll();
        Owner.OnRowPrepared(row);
        InvalidateVisual();
    }

    internal void Unbind()
    {
        if (Row is { } row)
        {
            _watch?.End();
            _watch = null;
            ReleaseAll();
            Owner.OnRowClearing(row);
            Row = null;
        }
    }

    /// <summary>The item or its place has changed.</summary>
    internal void Update()
    {
        foreach (FrameworkElement cell in Cells.Values)
        {
            ((TreeDataGridCell)cell).Update();
        }

        Refresh();
    }

    private void SetState()
    {
        if (Row is not { } row)
        {
            return;
        }

        if (row.Index >= 0 && KeyboardNavigation.GetTabIndex(this) != row.Index)
        {
            KeyboardNavigation.SetTabIndex(this, row.Index);
        }

        SetValue(s_isSelectedKey, row.IsSelected);
        SetValue(s_isExpandedKey, row.ShowsChildren);
        SetValue(s_levelKey, row.Level);
        bool active = Owner.IsKeyboardFocusWithin;
        TreeDataGridPalette colors = Owner.Palette;
        Brush own = Background ?? (Owner.AlternatingRows && row.Index % 2 == 1 ? Owner.AlternatingRowBackground ?? colors.Alternating : Brushes.Transparent);
        ShowsSelected = row.IsSelected && Owner.ShowSelectionHighlight && Owner.ActualSource.SelectionUnit == TreeDataGridSelectionUnit.Row;
        Brush selected = active ? colors.Selected : colors.SelectedInactive;

        // A trigger of a style for selected rows says what they look like.
        Fill = ShowsSelected
            ? DependencyPropertyHelper.GetValueSource(this, BackgroundProperty).BaseValueSource == BaseValueSource.StyleTrigger ? own : Background is null ? selected : TreeDataGridPalette.Mix(selected, own, 0.6)
            : Owner.HotRow == row && Owner.IsEnabled ? TreeDataGridPalette.Mix(colors.Text, own == Brushes.Transparent ? colors.Back : own, 0.05)
            : own;
    }

    internal override void Refresh()
    {
        SetState();
        foreach (FrameworkElement cell in Cells.Values)
        {
            ((TreeDataGridCell)cell).Refresh();
        }

        base.Refresh();
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty && Row is not null)
        {
            SetState();
            foreach (FrameworkElement cell in Cells.Values)
            {
                cell.InvalidateVisual();
            }

            InvalidateVisual();
        }
    }

    private protected override FrameworkElement Make(TreeDataGridColumn column)
    {
        TreeDataGridCell cell = Owner.CellFactory?.Invoke(column) ?? new TreeDataGridCell();
        cell.Attach(this, column);
        return cell;
    }

    private protected override void Prepare(FrameworkElement element, TreeDataGridColumn column)
    {
        if (Row is { } row)
        {
            ((TreeDataGridCell)element).Bind(row);
        }
    }

    private protected override void Clear(FrameworkElement element) => ((TreeDataGridCell)element).Unbind();

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Row is not { } row)
        {
            return;
        }

        Rect all = new(RenderSize);
        TreeDataGridPalette colors = Owner.Palette;
        drawingContext.DrawRectangle(Fill, null, all);
        if (Owner.GridLines.HasFlag(TreeDataGridLines.Horizontal) && all.Height > 1)
        {
            drawingContext.DrawRectangle(colors.Line, null, new Rect(0, all.Height - 1, all.Width, 1));
        }

        if (Owner.ShowsFocus && row == Owner.Controller.Current && Owner.ActualSource.SelectionUnit == TreeDataGridSelectionUnit.Row && all.Width > 3 && all.Height > 3)
        {
            drawingContext.DrawRoundedRectangle(null, TreeDataGridPalette.Pen(colors.Accent, 1), new Rect(1.5, 0.5, all.Width - 3, all.Height - 2), 2, 2);
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

/// <summary>The headers of a <see cref="TreeDataGrid"/>.</summary>
internal sealed class TreeDataGridHeaderRow : TreeDataGridStrip
{
    internal TreeDataGridHeaderRow(TreeDataGrid grid) : base(grid) => KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);

    internal double NaturalHeight { get; private set; }

    /// <summary>Headers with templates of the application can be higher than a line.</summary>
    internal void MeasureNatural()
    {
        NaturalHeight = 0;
        foreach (TreeDataGridColumn column in Owner.VisibleColumns)
        {
            if (column.HeaderTemplate is not null || column.Header is UIElement)
            {
                NaturalHeight = Math.Max(NaturalHeight, ((TreeDataGridColumnHeader)GetOrMake(column)).NaturalSize(column.Width.IsAuto ? double.PositiveInfinity : ((ITreeDataGridViewColumn)column).ActualWidth).Height);
            }
        }
    }

    internal double NaturalWidth(TreeDataGridColumn column) => ((TreeDataGridColumnHeader)GetOrMake(column)).NaturalSize(double.PositiveInfinity).Width;

    private protected override FrameworkElement Make(TreeDataGridColumn column) => new TreeDataGridColumnHeader(Owner, column);

    private protected override void Prepare(FrameworkElement element, TreeDataGridColumn column) => ((TreeDataGridColumnHeader)element).Update();

    private protected override void Clear(FrameworkElement element)
    {
    }

    internal override void Refresh()
    {
        foreach (FrameworkElement cell in Cells.Values)
        {
            ((TreeDataGridColumnHeader)cell).Update();
        }

        base.Refresh();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        Update(Owner.Body.ColumnsInView);
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        // Above the scroll bar there is only the background.
        base.ArrangeOverride(new Size(Math.Min(arrangeBounds.Width, Owner.Body.ViewportSize.Width), arrangeBounds.Height));
        return arrangeBounds;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        Rect all = new(RenderSize);
        drawingContext.DrawRectangle(Owner.Palette.Header, null, all);
        drawingContext.DrawRectangle(Owner.Palette.Line, null, new Rect(0, Math.Max(0, all.Height - 1), all.Width, Math.Min(1, all.Height)));
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
