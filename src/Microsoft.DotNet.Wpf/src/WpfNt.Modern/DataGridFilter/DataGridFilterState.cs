// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Data;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>One line of the list of values in a filter menu.</summary>
internal sealed class FilterValue(object key, object value, string text) : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs s_isChecked = new(nameof(IsChecked));
    private bool _isChecked = true;

    public event PropertyChangedEventHandler PropertyChanged;

    public object Key { get; } = key;

    public object Value { get; } = value;

    public string Text { get; } = text;

    public int Count { get; set; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked != value)
            {
                _isChecked = value;
                PropertyChanged?.Invoke(this, s_isChecked);
            }
        }
    }

    public override string ToString() => Text;
}

/// <summary>The filters of one grid: applies them to its collection view and puts the filter parts into its headers.</summary>
internal sealed class DataGridFilterState
{
    /// <summary>What a view was given, by which grid, and what it had before.</summary>
    private sealed class Applied
    {
        public WeakReference<DataGrid> Owner;
        public Predicate<object> Base, Ours;
        public string BaseExpression, OurExpression;
        // Whether the application filters with the view's CustomFilter, which wins over the DataView's RowFilter.
        public bool IsCustom;
    }

    private static readonly ConditionalWeakTable<ICollectionView, Applied> s_applied = new();

    // Follows the grid's ItemsSource without an event handler that would hold the grid.
    private static readonly DependencyProperty s_sourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(IEnumerable), typeof(DataGridFilterState), new PropertyMetadata(null, (d, e) => ((d as DataGrid)?.GetValue(DataGridFilter.StateProperty) as DataGridFilterState)?.OnSourceChanged()));

    // The theme's styles set the height of the headers, when the grid gets into a window and when the theme changes.
    private static readonly DependencyProperty s_headerHeightProperty = DependencyProperty.RegisterAttached(
        "HeaderHeight", typeof(double), typeof(DataGridFilterState), new PropertyMetadata(double.NaN, (d, e) => ((d as DataGrid)?.GetValue(DataGridFilter.StateProperty) as DataGridFilterState)?.OnHeaderHeightChanged()));

    private readonly DataGrid _grid;
    private readonly Dictionary<DataGridColumn, (object Before, DataTemplate Ours)> _templates = [];
    private ICollectionView _view;
    private bool _waitsForEdit;

    private DataGridFilterState(DataGrid grid)
    {
        _grid = grid;
        Filters = new DataGridColumnFilterCollection { Apply = Apply };
    }

    /// <summary>Raised when the filters changed or the columns can be filtered differently: the headers update.</summary>
    internal event Action Updated;

    internal DataGrid Grid => _grid;

    /// <summary>The menu that is open; a grid has one at a time.</summary>
    internal DataGridFilterMenu Menu { get; set; }

    internal DataGridColumnFilterCollection Filters { get; }

    internal bool ShowsMenus => DataGridFilter.GetIsEnabled(_grid);

    internal bool ShowsRow => DataGridFilter.GetShowFilterRow(_grid);

    /// <summary>The fixed height that the theme or the application gives the headers, for the line of their texts; 0: none.</summary>
    internal double HeaderHeight { get; private set; }

    internal static DataGridFilterState Of(DataGrid grid)
    {
        if (grid.GetValue(DataGridFilter.StateProperty) is DataGridFilterState state)
        {
            return state;
        }

        state = new DataGridFilterState(grid);
        grid.SetValue(DataGridFilter.StateProperty, state);
        BindingOperations.SetBinding(grid, s_sourceProperty, new Binding(nameof(DataGrid.ItemsSource)) { Source = grid });
        grid.SetValue(DataGridAutomationAddition.AdditionProperty, new DataGridFilterAutomation(state));
        state.OnSourceChanged();
        grid.Columns.CollectionChanged += state.OnColumnsChanged;
        grid.PreviewKeyDown += state.OnPreviewKeyDown;
        BindingOperations.SetBinding(grid, s_headerHeightProperty, new Binding(nameof(DataGrid.ColumnHeaderHeight)) { Source = grid });
        return state;
    }

    /// <summary>A text of the filter parts: the application's resource, or the built-in one.</summary>
    internal string Text(string name) => ControlText.Get("DataGridFilter." + name, _grid.TryFindResource("DataGridFilter." + name) as string);

    /// <summary>Whether a column shows a filter menu and a filter box.</summary>
    internal bool CanFilter(DataGridColumn column) =>
        DataGridFilter.GetCanUserFilter(column) && FilterReader.MemberOf(column) is not null && CanFilterView && Reader(column) is not null;

    internal FilterReader Reader(DataGridColumn column) => FilterReader.Create(_grid, column, () => Source);

    private bool CanFilterView => _view is { CanFilter: true } || DataView is not null;

    private DataView DataView => (_view as BindingListCollectionView)?.SourceCollection as DataView;

    /// <summary>All the items, filtered or not.</summary>
    private IEnumerable Source => DataView is { Table: { } table } ? table.DefaultView.Count > 0 ? table.DefaultView : DataViewFilter.Rows(DataView, null)
        : _view?.SourceCollection ?? Array.Empty<object>();

    /// <summary>Filters the rows. Waits when a row that is being edited can't be committed.</summary>
    internal void Apply()
    {
        if (_view is null || !CanFilterView)
        {
            Updated?.Invoke();
            return;
        }

        if (_view is IEditableCollectionView editable && (editable.IsAddingNew || editable.IsEditingItem))
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
            if (editable.IsAddingNew || editable.IsEditingItem)
            {
                if (!_waitsForEdit)
                {
                    _waitsForEdit = true;
                    _grid.RowEditEnding += OnRowEditEnding;
                }

                return;
            }
        }

        if (_view is BindingListCollectionView list)
        {
            ApplyExpression(list);
        }
        else
        {
            ApplyPredicate();
        }

        Updated?.Invoke();
    }

    /// <summary>The values of a column in the rows that the other columns' filters let through, sorted.</summary>
    internal List<FilterValue> Values(DataGridColumn column, FilterReader reader)
    {
        string member = reader.Member;
        IEnumerable rows;
        Predicate<object> matches = null;
        Applied applied = Current();
        if (DataView is { } dataView)
        {
            DataView all = DataViewFilter.Rows(dataView, applied is null ? dataView.RowFilter : applied.BaseExpression);
            all.RowFilter = DataViewFilter.Combine(all.RowFilter, DataViewFilter.Expression(Pairs(member), Searched(), DataGridFilter.GetSearchText(_grid), all));
            rows = all;
        }
        else
        {
            rows = _view?.SourceCollection ?? Array.Empty<object>();
            Predicate<object> before = applied is not null ? applied.Base : _view?.Filter;
            var snapshot = new FilterSnapshot(Pairs(member), Searched(), DataGridFilter.GetSearchText(_grid), before);
            matches = snapshot.IsEmpty ? before : snapshot.Matches;
        }

        var values = new Dictionary<object, FilterValue>();
        FilterValue blank = null;
        foreach (object item in rows)
        {
            if (item == CollectionView.NewItemPlaceholder || (matches is not null && !matches(item)))
            {
                continue;
            }

            object value = reader.Value(item);
            object key = FilterValues.Key(value);
            FilterValue entry;
            if (key is null)
            {
                entry = blank ??= new FilterValue(null, null, Text("BlanksText"));
            }
            else if (!values.TryGetValue(key, out entry))
            {
                object shown = value switch { DateTime date => date.Date, DateTimeOffset date => date.Date, _ => value };
                values.Add(key, entry = new FilterValue(key, shown, reader.DisplayKey(key, value)));
            }

            entry.Count++;
        }

        List<FilterValue> result = [.. values.Values];
        result.Sort((a, b) => reader.IsPlain ? FilterValues.CompareKeys(a.Key, b.Key, a.Text, b.Text) : string.Compare(a.Text, b.Text, StringComparison.CurrentCultureIgnoreCase));
        if (blank is not null)
        {
            result.Add(blank);
        }

        if (Filters[member]?.Values is { } chosen)
        {
            var keys = new HashSet<object>(chosen.Select(FilterValues.Key).Where(k => k is not null));
            bool blanks = chosen.Any(v => FilterValues.Key(v) is null);
            foreach (FilterValue value in result)
            {
                value.IsChecked = value.Key is null ? blanks : keys.Contains(value.Key);
            }
        }

        return result;
    }

    internal bool OpenMenu(DataGridColumn column)
    {
        if (!ShowsMenus || column.Visibility != Visibility.Visible || !_grid.Columns.Contains(column) || !CanFilter(column))
        {
            return false;
        }

        if (Header(_grid, column) is null)
        {
            _grid.ScrollIntoView(null, column);
            _grid.UpdateLayout();
        }

        return Header(_grid, column)?.OpenMenu() ?? false;
    }

    /// <summary>The filter parts in the header of a column, when it is shown.</summary>
    internal DataGridFilterHeader HeaderOf(DataGridColumn column) => Header(_grid, column);

    /// <summary>Puts the filter parts into the headers, or takes them out again.</summary>
    internal void UpdateHeaders()
    {
        UpdateHeaderHeight();
        bool shows = ShowsMenus || ShowsRow;
        foreach (DataGridColumn column in _templates.Keys.Where(c => !shows || !_grid.Columns.Contains(c)).ToList())
        {
            (object before, DataTemplate ours) = _templates[column];
            _templates.Remove(column);
            // Unless the application set another template in the meantime.
            if (column.HeaderTemplate == ours)
            {
                if (before == DependencyProperty.UnsetValue)
                {
                    column.ClearValue(DataGridColumn.HeaderTemplateProperty);
                }
                else if (before is BindingExpressionBase binding)
                {
                    BindingOperations.SetBinding(column, DataGridColumn.HeaderTemplateProperty, binding.ParentBindingBase);
                }
                else
                {
                    column.HeaderTemplate = (DataTemplate)before;
                }
            }
        }

        if (shows)
        {
            foreach (DataGridColumn column in _grid.Columns.Where(c => !_templates.ContainsKey(c)))
            {
                DataTemplate shown = column.HeaderTemplate ?? StyleTemplate(column);
                DataTemplate ours = DataGridFilterHeader.CreateTemplate(this, column, shown);
                _templates.Add(column, (column.ReadLocalValue(DataGridColumn.HeaderTemplateProperty), ours));
                column.HeaderTemplate = ours;
            }
        }

        Updated?.Invoke();
    }

    // Some themes give the headers a fixed height, which has no room for the filter row.
    private void UpdateHeaderHeight()
    {
        if (ShowsRow && double.IsFinite(_grid.ColumnHeaderHeight))
        {
            HeaderHeight = _grid.ColumnHeaderHeight;
            _grid.SetCurrentValue(DataGrid.ColumnHeaderHeightProperty, double.NaN);
        }
        else if (!ShowsRow && HeaderHeight > 0)
        {
            HeaderHeight = 0;
            _grid.InvalidateProperty(DataGrid.ColumnHeaderHeightProperty);
        }
    }

    private static DataGridFilterHeader Header(DependencyObject parent, DataGridColumn column)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is DataGridFilterHeader header && header.Column == column)
            {
                return header;
            }

            // The rows have no headers in them.
            if (child is not DataGridRow && Header(child, column) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The template that a header style sets: the one of the column would hide it.</summary>
    private DataTemplate StyleTemplate(DataGridColumn column)
    {
        for (Style style = column.HeaderStyle ?? _grid.ColumnHeaderStyle; style is not null; style = style.BasedOn)
        {
            if (style.Setters.OfType<Setter>().LastOrDefault(s => s.Property == ContentControl.ContentTemplateProperty) is { Value: DataTemplate template })
            {
                return template;
            }
        }

        return null;
    }

    private void OnSourceChanged()
    {
        ICollectionView view = _grid.ItemsSource is { } source ? CollectionViewSource.GetDefaultView(source) : _grid.Items;
        if (view == _view)
        {
            return;
        }

        Restore(_view, onlyOwn: true);
        _view = view;

        // A closed window's grid left its filter in the view of data that lives longer, and there is no one to clear it.
        if (view is not null && s_applied.TryGetValue(view, out Applied applied) && (!applied.Owner.TryGetTarget(out DataGrid owner) || !owner.IsLoaded))
        {
            Restore(view, onlyOwn: false);
        }

        if (Filters.Count > 0 || !string.IsNullOrWhiteSpace(DataGridFilter.GetSearchText(_grid)))
        {
            Apply();
        }
        else
        {
            Updated?.Invoke();
        }
    }

    private void OnHeaderHeightChanged()
    {
        if (ShowsRow && double.IsFinite(_grid.ColumnHeaderHeight))
        {
            UpdateHeaders();
        }
    }

    private void OnColumnsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateHeaders();
        // Filters and a search that were set before the columns were there.
        if (e.Action != NotifyCollectionChangedAction.Move && (Filters.Count > 0 || !string.IsNullOrWhiteSpace(DataGridFilter.GetSearchText(_grid))))
        {
            Apply();
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.L && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && ShowsMenus
            && (DataGridFilterHeader.ColumnOf(e.OriginalSource as DependencyObject, _grid) ?? _grid.CurrentColumn ?? _grid.Columns.OrderBy(c => c.DisplayIndex).FirstOrDefault(CanFilter)) is { } column)
        {
            e.Handled = OpenMenu(column);
        }
    }

    private void OnRowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        _grid.RowEditEnding -= OnRowEditEnding;
        _waitsForEdit = false;
        _grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Apply));
    }

    private void ApplyPredicate()
    {
        Applied applied = Current();
        Predicate<object> before = applied is not null ? applied.Base : _view.Filter;
        var snapshot = new FilterSnapshot(Pairs(), Searched(), DataGridFilter.GetSearchText(_grid), before);
        if (snapshot.IsEmpty)
        {
            if (applied is not null)
            {
                Restore(_view, onlyOwn: false);
            }

            return;
        }

        Predicate<object> ours = snapshot.Matches;
        _view.Filter = ours;
        s_applied.AddOrUpdate(_view, new Applied { Owner = new(_grid), Base = before, Ours = ours });
    }

    private void ApplyExpression(BindingListCollectionView view)
    {
        if (DataView is not { } dataView)
        {
            return;
        }

        Applied applied = Current();
        string before = applied is not null ? applied.BaseExpression : dataView.RowFilter;
        bool custom = !string.IsNullOrEmpty(view.CustomFilter);
        string expression = DataViewFilter.Expression(Pairs(), Searched(), DataGridFilter.GetSearchText(_grid), DataViewFilter.Rows(dataView, before));
        if (expression.Length == 0)
        {
            if (applied is not null)
            {
                Restore(view, onlyOwn: false);
            }

            return;
        }

        string ours = DataViewFilter.Combine(before, expression);
        SetExpression(view, custom, ours);
        s_applied.AddOrUpdate(view, new Applied { Owner = new(_grid), BaseExpression = before, OurExpression = ours, IsCustom = custom });
    }

    /// <summary>What the view has from a grid's filters, or null: also when the application replaced it since.</summary>
    private Applied Current()
    {
        if (_view is null || !s_applied.TryGetValue(_view, out Applied applied))
        {
            return null;
        }

        return IsShown(_view, applied) ? applied : null;
    }

    private static bool IsShown(ICollectionView view, Applied applied) => view is BindingListCollectionView list
        ? (list.SourceCollection as DataView)?.RowFilter == applied.OurExpression
        : view.Filter == applied.Ours;

    private void Restore(ICollectionView view, bool onlyOwn)
    {
        if (view is null || !s_applied.TryGetValue(view, out Applied applied)
            || (onlyOwn && !(applied.Owner.TryGetTarget(out DataGrid owner) && owner == _grid)))
        {
            return;
        }

        if (view is IEditableCollectionView { IsAddingNew: true } or IEditableCollectionView { IsEditingItem: true })
        {
            return;
        }

        s_applied.Remove(view);
        if (!IsShown(view, applied))
        {
            return;
        }

        if (view is not BindingListCollectionView list)
        {
            view.Filter = applied.Base;
        }
        else
        {
            SetExpression(list, applied.IsCustom, applied.BaseExpression);
        }
    }

    // Not through CustomFilter unless the application uses it: the view would undo each RowFilter that the application sets.
    private static void SetExpression(BindingListCollectionView view, bool custom, string expression)
    {
        if (custom)
        {
            view.CustomFilter = expression;
        }
        else
        {
            ((DataView)view.SourceCollection).RowFilter = expression;
        }
    }

    private IEnumerable<(FilterReader Reader, DataGridColumnFilter Filter)> Pairs(string except = null)
    {
        foreach (DataGridColumnFilter filter in Filters)
        {
            if (!filter.IsEmpty && filter.Member.Length > 0 && filter.Member != except
                && FilterReader.Create(_grid, _grid.Columns.FirstOrDefault(c => FilterReader.MemberOf(c) == filter.Member), filter.Member, () => Source) is { } reader)
            {
                yield return (reader, filter);
            }
        }
    }

    private IEnumerable<FilterReader> Searched() => _grid.Columns
        .Where(c => c.Visibility == Visibility.Visible && DataGridFilter.GetCanUserFilter(c)).Select(Reader).Where(r => r is not null);
}
