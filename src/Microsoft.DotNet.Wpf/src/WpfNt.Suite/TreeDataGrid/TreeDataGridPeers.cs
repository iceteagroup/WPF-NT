// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace System.Windows.Controls.Suite;

// What a screen reader and an agent see: a table with a row of headers, and rows that can be opened.
public partial class TreeDataGrid : IAutomationActions, IAutomationData
{
    private readonly TreeDataGridAutomation _automation;
    private (TreeDataGridRow?, TreeDataGridColumnDefinition?) _notified;

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => _automation.GetActions();

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => _automation.Invoke(action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => _automation.GetData(offset, limit);

    /// <inheritdoc/>
    protected override AutomationPeer? OnCreateAutomationPeer() => new TreeDataGridAutomationPeer(this);

    private TreeDataGridAutomationPeer? Peer => UIElementAutomationPeer.FromElement(this) as TreeDataGridAutomationPeer;

    /// <summary>Another row or cell has the keyboard.</summary>
    private void NotifyFocus()
    {
        (TreeDataGridRow?, TreeDataGridColumnDefinition?) now = (_controller.Current, SelectionUnit == TreeDataGridSelectionUnit.Cell ? _controller.CurrentColumn : null);
        if (IsKeyboardFocused && now != _notified && now.Item1 is { } row)
        {
            _notified = now;
            if (AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged) && UIElementAutomationPeer.CreatePeerForElement(this) is TreeDataGridAutomationPeer peer)
            {
                (peer.FocusedItem ?? peer.PeerOf(row)).RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
            }
        }
    }

    private void NotifySelection(TreeDataGridSelectionChangedEventArgs e)
    {
        if (Peer is not { } peer)
        {
            return;
        }

        if (e.AddedRows.Count == 1 && AutomationPeer.ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected))
        {
            peer.PeerOf(e.AddedRows[0]).RaiseAutomationEvent(SelectedRows.Count > 1 ? AutomationEvents.SelectionItemPatternOnElementAddedToSelection : AutomationEvents.SelectionItemPatternOnElementSelected);
        }
        else if (AutomationPeer.ListenerExists(AutomationEvents.SelectionPatternOnInvalidated))
        {
            peer.RaiseAutomationEvent(AutomationEvents.SelectionPatternOnInvalidated);
        }
    }

    private void NotifyExpanded(TreeDataGridRow row)
    {
        if (Peer is { } peer && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
        {
            (ExpandCollapseState old, ExpandCollapseState now) = row.ShowsChildren ? (ExpandCollapseState.Collapsed, ExpandCollapseState.Expanded) : (ExpandCollapseState.Expanded, ExpandCollapseState.Collapsed);
            peer.PeerOf(row).RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, old, now);
        }
    }

    private void NotifyRows() => Peer?.InvalidatePeer();
}

/// <summary>Exposes a <see cref="TreeDataGrid"/> to UI automation: as a table whose rows can be opened.</summary>
public class TreeDataGridAutomationPeer(TreeDataGrid owner) : FrameworkElementAutomationPeer(owner), IGridProvider, ITableProvider, ISelectionProvider, IItemContainerProvider
{
    private readonly ConditionalWeakTable<TreeDataGridRow, TreeDataGridRowAutomationPeer> _rows = [];

    private TreeDataGrid Grid => (TreeDataGrid)Owner;

    internal TreeDataGridRowAutomationPeer PeerOf(TreeDataGridRow row) => _rows.GetValue(row, r => new TreeDataGridRowAutomationPeer(this, (TreeDataGrid)Owner, r));

    internal AutomationPeer? FocusedItem
        => Grid.Controller.Current is not { } row ? null : Grid.SelectionUnit == TreeDataGridSelectionUnit.Cell && Grid.Controller.ViewColumn(Grid.Controller.CurrentColumn) is TreeDataGridColumn column ? PeerOf(row).PeerOf(column) : PeerOf(row);

    internal IRawElementProviderSimple Provide(AutomationPeer peer) => ProviderFromPeer(peer);

    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(TreeDataGrid);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Grid or PatternInterface.Table or PatternInterface.Selection or PatternInterface.ItemContainer => this,
        PatternInterface.Scroll => CreatePeerForElement(Grid.Scroller)?.GetPattern(PatternInterface.Scroll),
        _ => base.GetPattern(patternInterface),
    };

    /// <summary>The headers, and the rows in view with the one that has the keyboard: not a hundred thousand.</summary>
    protected override List<AutomationPeer> GetChildrenCore()
    {
        List<AutomationPeer> children = [];
        if (Grid.HeadersVisible)
        {
            children.AddRange(Headers());
        }

        List<TreeDataGridRow> rows = [.. Grid.Body.ShownRows];
        if (Grid.Controller.Current is { } current && !rows.Contains(current))
        {
            rows.Insert(rows.Count > 0 && rows[0].Index > current.Index ? 0 : rows.Count, current);
        }

        children.AddRange(rows.Select(PeerOf));
        foreach (Primitives.ScrollBar bar in ScrollBars(Grid.Scroller))
        {
            if (bar.IsVisible && CreatePeerForElement(bar) is { } peer)
            {
                children.Add(peer);
            }
        }

        return children;
    }

    private static IEnumerable<Primitives.ScrollBar> ScrollBars(DependencyObject parent)
    {
        for (int i = 0; i < Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Primitives.ScrollBar bar)
            {
                yield return bar;
            }
            else if (child is not ScrollContentPresenter)
            {
                foreach (Primitives.ScrollBar found in ScrollBars(child))
                {
                    yield return found;
                }
            }
        }
    }

    private IEnumerable<AutomationPeer> Headers()
        => Grid.VisibleColumns.Select(c => Grid.HeaderRow.CellOf(c)).OfType<TreeDataGridColumnHeader>().Select(h => CreatePeerForElement(h)).Where(p => p is not null);

    /// <inheritdoc/>
    protected override AutomationPeer? GetPeerFromPointCore(Point point)
    {
        if (!Grid.IsVisible || PresentationSource.FromVisual(Grid) is null)
        {
            return null;
        }

        TreeDataGridHitTestInfo hit = Grid.HitTest(Grid.PointFromScreen(point));
        return hit switch
        {
            { Row: { } row, Column: { } column } => PeerOf(row).PeerOf(column),
            { Row: { } row } => PeerOf(row),
            { Column: { } column } when Grid.HeaderRow.CellOf(column) is { } header => CreatePeerForElement(header),
            _ => base.GetPeerFromPointCore(point),
        };
    }

    int IGridProvider.RowCount => Grid.Rows.Count;

    int IGridProvider.ColumnCount => Grid.VisibleColumns.Count;

    IRawElementProviderSimple? IGridProvider.GetItem(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Grid.Rows.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Grid.VisibleColumns.Count);
        return ProviderFromPeer(PeerOf(Grid.Rows[row]).PeerOf(Grid.VisibleColumns[column]));
    }

    RowOrColumnMajor ITableProvider.RowOrColumnMajor => RowOrColumnMajor.RowMajor;

    IRawElementProviderSimple[] ITableProvider.GetColumnHeaders() => [.. Headers().Select(ProviderFromPeer)];

    IRawElementProviderSimple[] ITableProvider.GetRowHeaders() => [];

    bool ISelectionProvider.CanSelectMultiple => Grid.SelectionMode == TreeDataGridSelectionMode.Multiple;

    bool ISelectionProvider.IsSelectionRequired => false;

    IRawElementProviderSimple[] ISelectionProvider.GetSelection()
        => Grid.SelectionUnit == TreeDataGridSelectionUnit.Cell
            ? [.. Grid.SelectedCells.Where(c => Grid.Controller.ViewColumn(c.Column) is not null).Take(1000).Select(c => ProviderFromPeer(PeerOf(c.Row).PeerOf((TreeDataGridColumn)Grid.Controller.ViewColumn(c.Column)!)))]
            : [.. Grid.SelectedRows.Take(1000).Select(r => ProviderFromPeer(PeerOf(r)))];

    IRawElementProviderSimple? IItemContainerProvider.FindItemByProperty(IRawElementProviderSimple startAfter, int propertyId, object value)
    {
        int from = startAfter is not null && PeerFromProvider(startAfter) is TreeDataGridRowAutomationPeer after ? after.Row.Index + 1 : 0;
        for (int i = Math.Max(0, from); i < Grid.Rows.Count; i++)
        {
            TreeDataGridRow row = Grid.Rows[i];
            if (propertyId == 0 || (propertyId == AutomationElementIdentifiers.NameProperty.Id && PeerOf(row).GetName() == value as string)
                || (propertyId == SelectionItemPatternIdentifiers.IsSelectedProperty.Id && Equals(value, row.IsSelected)))
            {
                return ProviderFromPeer(PeerOf(row));
            }

            if (propertyId != 0 && propertyId != AutomationElementIdentifiers.NameProperty.Id && propertyId != SelectionItemPatternIdentifiers.IsSelectedProperty.Id)
            {
                throw new ArgumentException("Rows are found by their name or selection.", nameof(propertyId));
            }
        }

        return null;
    }
}

/// <summary>Something in the grid that needs no element of its own: it stays the same when the elements show other rows.</summary>
public abstract class TreeDataGridItemAutomationPeer : AutomationPeer
{
    private protected TreeDataGridItemAutomationPeer(TreeDataGridAutomationPeer parent, TreeDataGrid grid) => (ParentPeer, Grid) = (parent, grid);

    private protected TreeDataGridAutomationPeer ParentPeer { get; }

    private protected TreeDataGrid Grid { get; }

    private protected abstract Rect Bounds { get; }

    /// <inheritdoc/>
    protected override string GetAcceleratorKeyCore() => string.Empty;

    /// <inheritdoc/>
    protected override string GetAccessKeyCore() => string.Empty;

    /// <inheritdoc/>
    protected override string GetAutomationIdCore() => string.Empty;

    /// <inheritdoc/>
    protected override Rect GetBoundingRectangleCore()
    {
        if (!Grid.IsVisible || PresentationSource.FromVisual(Grid) is null || Bounds is not { IsEmpty: false } bounds)
        {
            return Rect.Empty;
        }

        return new Rect(Grid.PointToScreen(bounds.TopLeft), Grid.PointToScreen(bounds.BottomRight));
    }

    /// <inheritdoc/>
    protected override Point GetClickablePointCore() => GetBoundingRectangleCore() is { IsEmpty: false } r ? new Point(r.X + r.Width / 2, r.Y + r.Height / 2) : new Point(double.NaN, double.NaN);

    /// <inheritdoc/>
    protected override string GetHelpTextCore() => string.Empty;

    /// <inheritdoc/>
    protected override string GetItemStatusCore() => string.Empty;

    /// <inheritdoc/>
    protected override string GetItemTypeCore() => string.Empty;

    /// <inheritdoc/>
    protected override AutomationPeer? GetLabeledByCore() => null;

    /// <inheritdoc/>
    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

    /// <inheritdoc/>
    protected override bool IsContentElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsControlElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsEnabledCore() => Grid.IsEnabled;

    /// <inheritdoc/>
    protected override bool IsKeyboardFocusableCore() => Grid.IsEnabled && Grid.Focusable;

    /// <inheritdoc/>
    protected override bool IsOffscreenCore() => !Grid.IsVisible || Bounds.IsEmpty;

    /// <inheritdoc/>
    protected override bool IsPasswordCore() => false;

    /// <inheritdoc/>
    protected override bool IsRequiredForFormCore() => false;
}

/// <summary>Exposes a row.</summary>
public class TreeDataGridRowAutomationPeer : TreeDataGridItemAutomationPeer, ISelectionItemProvider, IExpandCollapseProvider, IScrollItemProvider, IInvokeProvider, IVirtualizedItemProvider
{
    private readonly ConditionalWeakTable<TreeDataGridColumn, TreeDataGridCellAutomationPeer> _cells = [];

    internal TreeDataGridRowAutomationPeer(TreeDataGridAutomationPeer parent, TreeDataGrid grid, TreeDataGridRow row) : base(parent, grid) => Row = row;

    internal TreeDataGridRow Row { get; }

    internal TreeDataGridCellAutomationPeer PeerOf(TreeDataGridColumn column) => _cells.GetValue(column, c => new TreeDataGridCellAutomationPeer(ParentPeer, Grid, this, c));

    private protected override Rect Bounds => Grid.GetRowBounds(Row);

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.SelectionItem when Grid.SelectionMode != TreeDataGridSelectionMode.None => this,
        PatternInterface.ExpandCollapse when Grid.ActualSource.IsHierarchical => this,
        PatternInterface.ScrollItem or PatternInterface.Invoke or PatternInterface.VirtualizedItem => this,
        _ => null,
    };

    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(TreeDataGridRow);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;

    /// <summary>The first text, by which a row is recognized.</summary>
    protected override string GetNameCore()
        => Grid.VisibleColumns.FirstOrDefault(c => c is TreeDataGridTextColumn) is { } first ? Grid.Format(Row, first).Text
            : Grid.VisibleColumns.FirstOrDefault(c => c.Definition.TextSearchSelector is not null)?.Definition.TextSearchSelector!(Row.Item) ?? Row.Item.ToString() ?? string.Empty;

    /// <inheritdoc/>
    protected override string GetItemStatusCore() => Grid.ActualSource.IsHierarchical ? SuiteText.Format("Grid_Level", Row.Level + 1) : string.Empty;

    /// <inheritdoc/>
    protected override bool IsEnabledCore() => base.IsEnabledCore() && Grid.IsRowUsable(Row);

    /// <inheritdoc/>
    protected override int GetPositionInSetCore() => Row.SourceIndex + 1;

    /// <inheritdoc/>
    protected override int GetSizeOfSetCore() => Row.Owner.Rows.Count;

    /// <inheritdoc/>
    protected override List<AutomationPeer> GetChildrenCore() => [.. Grid.VisibleColumns.Select(PeerOf)];

    /// <inheritdoc/>
    protected override bool HasKeyboardFocusCore() => Grid.IsKeyboardFocused && Grid.Controller.Current == Row && Grid.SelectionUnit == TreeDataGridSelectionUnit.Row;

    /// <inheritdoc/>
    protected override void SetFocusCore()
    {
        Grid.ScrollIntoView(Row);
        Grid.Focus();
        if (Grid.Controller.Current != Row)
        {
            Grid.ActualSource.UserSelect(Row, null, toggle: false, extend: false);
        }
    }

    bool ISelectionItemProvider.IsSelected => Grid.LeavesFocus ? Grid.IsRowChecked(Row) : Row.IsSelected;

    IRawElementProviderSimple ISelectionItemProvider.SelectionContainer => ParentPeer.Provide(ParentPeer);

    void ISelectionItemProvider.Select()
    {
        if (!Grid.TakeRow(Row, true))
        {
            Grid.ActualSource.SelectRows([Row]);
        }
    }

    void ISelectionItemProvider.AddToSelection()
    {
        if (!Grid.TakeRow(Row, true))
        {
            Row.IsSelected = true;
        }
    }

    void ISelectionItemProvider.RemoveFromSelection()
    {
        if (!Grid.TakeRow(Row, false))
        {
            Row.IsSelected = false;
        }
    }

    ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState => !Row.HasChildren ? ExpandCollapseState.LeafNode : Row.ShowsChildren ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    void IExpandCollapseProvider.Expand()
    {
        if (Row.HasChildren && !Row.ShowsChildren)
        {
            Grid.Controller.Toggle(Row);
        }
    }

    void IExpandCollapseProvider.Collapse()
    {
        if (Row.ShowsChildren)
        {
            Grid.Controller.Toggle(Row);
        }
    }

    void IScrollItemProvider.ScrollIntoView() => Grid.ScrollIntoView(Row);

    void IVirtualizedItemProvider.Realize() => Grid.ScrollIntoView(Row);

    void IInvokeProvider.Invoke()
    {
        if (!Grid.TakeRow(Row, null))
        {
            Grid.Controller.Activate(Row);
        }
    }
}

/// <summary>Exposes a cell.</summary>
public class TreeDataGridCellAutomationPeer : TreeDataGridItemAutomationPeer, IValueProvider, IToggleProvider, IGridItemProvider, ITableItemProvider, ISelectionItemProvider, IScrollItemProvider, IInvokeProvider
{
    private readonly TreeDataGridRowAutomationPeer _row;
    private readonly TreeDataGridColumn _column;

    internal TreeDataGridCellAutomationPeer(TreeDataGridAutomationPeer parent, TreeDataGrid grid, TreeDataGridRowAutomationPeer row, TreeDataGridColumn column) : base(parent, grid) => (_row, _column) = (row, column);

    private TreeDataGridRow Row => _row.Row;

    private bool IsCheckBox => _column is TreeDataGridCheckBoxColumn;

    private bool CanEdit => !Grid.IsReadOnly && _column.Definition.CanEdit(Row.Item);

    private TreeDataGridCell? Element => Grid.GetCell(Row, _column);

    private protected override Rect Bounds => Grid.GetCellBounds(Row, _column);

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Toggle when IsCheckBox => this,
        PatternInterface.Value when !IsCheckBox => this,
        PatternInterface.Invoke when !IsCheckBox && CanEdit => this,
        PatternInterface.SelectionItem when Grid.SelectionUnit == TreeDataGridSelectionUnit.Cell && Grid.SelectionMode != TreeDataGridSelectionMode.None => this,
        PatternInterface.GridItem or PatternInterface.TableItem or PatternInterface.ScrollItem => this,
        _ => null,
    };

    /// <inheritdoc/>
    protected override string GetClassNameCore() => nameof(TreeDataGridCell);

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => IsCheckBox ? AutomationControlType.CheckBox : _column is TreeDataGridRowHeaderColumn ? AutomationControlType.HeaderItem : AutomationControlType.Custom;

    /// <inheritdoc/>
    protected override string GetLocalizedControlTypeCore() => GetAutomationControlTypeCore() == AutomationControlType.Custom ? "cell" : base.GetLocalizedControlTypeCore();

    /// <inheritdoc/>
    protected override string GetAutomationIdCore() => _column.AutomationId ?? string.Empty;

    /// <inheritdoc/>
    protected override string GetNameCore() => _column.Definition.HeaderText;

    /// <inheritdoc/>
    protected override bool IsEnabledCore() => Grid.IsEnabled && _column.Definition.IsEnabledFor(Row.Item);

    /// <inheritdoc/>
    protected override bool HasKeyboardFocusCore() => Grid.IsKeyboardFocused && Grid.SelectionUnit == TreeDataGridSelectionUnit.Cell && Grid.Controller.Current == Row && Grid.Controller.CurrentColumn == _column.Definition;

    /// <summary>What is in the template of the column, or the editor.</summary>
    protected override List<AutomationPeer>? GetChildrenCore()
    {
        if (Element is not { } cell || (cell.Editor is null && _column is not TreeDataGridTemplateColumn) || UIElementAutomationPeer.CreatePeerForElement(cell) is not { } wrapper)
        {
            return null;
        }

        wrapper.EventsSource = this;
        wrapper.ResetChildrenCache();
        return wrapper.GetChildren();
    }

    /// <inheritdoc/>
    protected override void SetFocusCore()
    {
        Grid.ScrollIntoView(Row);
        Grid.Focus();
        Grid.ActualSource.UserSelect(Row, _column.Definition, toggle: false, extend: false);
    }

    bool IValueProvider.IsReadOnly => !CanEdit || _column is not TreeDataGridTextColumn;

    string IValueProvider.Value => Grid.Format(Row, _column).Text;

    void IValueProvider.SetValue(string value)
    {
        if (!CanEdit || _column is not TreeDataGridTextColumn)
        {
            throw new InvalidOperationException("The cell is read-only.");
        }

        Grid.Controller.Write(new TreeDataGridCellInfo(Row, _column.Definition), value);
    }

    ToggleState IToggleProvider.ToggleState => (_column.Definition.GetValue(Row) as bool?) switch { true => ToggleState.On, false => ToggleState.Off, _ => ToggleState.Indeterminate };

    void IToggleProvider.Toggle()
    {
        if (!Grid.Controller.ToggleCheck(new TreeDataGridCellInfo(Row, _column.Definition)))
        {
            throw new ElementNotEnabledException();
        }
    }

    void IInvokeProvider.Invoke() => Grid.BeginEdit(Row, _column);

    int IGridItemProvider.Row => Row.Index;

    int IGridItemProvider.Column => Grid.VisibleColumns.IndexOf(_column);

    int IGridItemProvider.RowSpan => 1;

    int IGridItemProvider.ColumnSpan => 1;

    IRawElementProviderSimple IGridItemProvider.ContainingGrid => ParentPeer.Provide(ParentPeer);

    IRawElementProviderSimple[] ITableItemProvider.GetColumnHeaderItems()
        => Grid.HeaderRow.CellOf(_column) is { } header && UIElementAutomationPeer.CreatePeerForElement(header) is { } peer ? [ParentPeer.Provide(peer)] : [];

    IRawElementProviderSimple[] ITableItemProvider.GetRowHeaderItems() => [];

    bool ISelectionItemProvider.IsSelected => Grid.ActualSource.IsCellSelected(Row, _column.Definition);

    IRawElementProviderSimple ISelectionItemProvider.SelectionContainer => ParentPeer.Provide(ParentPeer);

    void ISelectionItemProvider.Select() => Grid.ActualSource.UserSelect(Row, _column.Definition, toggle: false, extend: false);

    void ISelectionItemProvider.AddToSelection()
    {
        if (!Grid.ActualSource.IsCellSelected(Row, _column.Definition))
        {
            Grid.ActualSource.UserSelect(Row, _column.Definition, toggle: true, extend: false);
        }
    }

    void ISelectionItemProvider.RemoveFromSelection()
    {
        if (Grid.ActualSource.IsCellSelected(Row, _column.Definition))
        {
            Grid.ActualSource.UserSelect(Row, _column.Definition, toggle: true, extend: false);
        }
    }

    void IScrollItemProvider.ScrollIntoView()
    {
        if (Grid.ScrollIntoView(Row))
        {
            Grid.ScrollTo(Row, _column);
        }
    }
}

/// <summary>Finds what an application has put into a cell.</summary>
internal sealed class TreeDataGridPartAutomationPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
{
    protected override string GetClassNameCore() => Owner.GetType().Name;
}

/// <summary>Exposes the header of a column.</summary>
internal sealed class TreeDataGridHeaderAutomationPeer(TreeDataGridColumnHeader owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
{
    private TreeDataGridColumnHeader Header => (TreeDataGridColumnHeader)Owner;

    private TreeDataGrid Grid => Header.Owner;

    protected override string GetClassNameCore() => nameof(TreeDataGridColumnHeader);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.HeaderItem;

    protected override string GetNameCore() => Header.Column.Definition.HeaderText;

    protected override string GetAutomationIdCore() => Header.Column.AutomationId ?? base.GetAutomationIdCore();

    protected override string GetItemStatusCore() => Header.SortDirection switch
    {
        ListSortDirection.Ascending => SuiteText.Get("Grid_Ascending"),
        ListSortDirection.Descending => SuiteText.Get("Grid_Descending"),
        _ => string.Empty,
    };

    public override object? GetPattern(PatternInterface patternInterface)
        => patternInterface == PatternInterface.Invoke && Grid.CanUserSortColumns && Header.Column.Definition.CanSort ? this : base.GetPattern(patternInterface);

    void IInvokeProvider.Invoke() => Grid.Controller.ClickHeader(Header.Column.Definition, default);
}
