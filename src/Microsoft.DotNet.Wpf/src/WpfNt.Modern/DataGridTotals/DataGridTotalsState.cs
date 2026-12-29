// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Modern;

/// <summary>The totals of one grid: adds up its rows and puts the row of totals below them.</summary>
internal sealed class DataGridTotalsState
{
    // How long a step may keep the input waiting. Fewer rows than fit into one are added up before they are painted.
    private const double StepMilliseconds = 8;

    /// <summary>The rows call this one and not the grid's state: rows often live longer than windows.</summary>
    private sealed class Listener(DataGridTotalsState state)
    {
        private readonly WeakReference<DataGridTotalsState> _state = new(state);

        internal void OnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_state.TryGetTarget(out DataGridTotalsState state))
            {
                state.OnRowChanged(e.PropertyName);
            }
            else if (sender is INotifyPropertyChanged row)
            {
                row.PropertyChanged -= OnPropertyChanged;
            }
        }
    }

    /// <summary>One time through the rows, in steps.</summary>
    private sealed class Pass
    {
        internal object[] Rows, Before;
        internal (DataGridColumn Column, FilterReader Reader, DataGridTotalsAccumulator Sum)[] Columns;
        internal int Index;
        internal double Work;
    }

    private readonly DataGrid _grid;
    private readonly PropertyChangedEventHandler _onRowChanged;
    private readonly Dictionary<DataGridColumn, DataGridTotal> _totals = [];
    private DispatcherTimer _pause;
    private DataGridTotalsRow _row;
    private ScrollContentPresenter _presenter;
    // The rows whose changes are listened to: those of the last pass.
    private object[] _rows = [];
    private Pass _pass;
    private bool _active, _rowsChanged = true, _calculating;
    private double _lastWork;
    private int _requested;
    // The members that are totaled, read by rows that change on other threads; null: any member counts.
    private volatile HashSet<string> _members = [];

    private DataGridTotalsState(DataGrid grid)
    {
        _grid = grid;
        _onRowChanged = new Listener(this).OnPropertyChanged;
    }

    internal DataGrid Grid => _grid;

    internal CultureInfo Culture => _grid.Language.GetSpecificCulture();

    /// <summary>The row of totals, while the grid shows one.</summary>
    internal DataGridTotalsRow Row => _presenter is null ? null : _row;

    internal static DataGridTotalsState Of(DataGrid grid)
    {
        if (grid.GetValue(DataGridTotals.StateProperty) is not DataGridTotalsState state)
        {
            state = new DataGridTotalsState(grid);
            grid.SetValue(DataGridTotals.StateProperty, state);
        }

        return state;
    }

    /// <summary>A text of the row of totals: the application's resource, or the built-in one.</summary>
    internal string Text(string name) => ControlText.Get("DataGridTotals." + name, _grid.TryFindResource("DataGridTotals." + name) as string);

    /// <summary>The name of a function in a column.</summary>
    internal string FunctionText(DataGridTotalFunction function, FilterReader reader) =>
        Text(function == DataGridTotalFunction.CountFilled && FilterValues.KindOf(reader?.Type) == FilterKind.Boolean ? "CountChecked" : function.ToString());

    /// <summary>What was calculated last, for the row.</summary>
    internal DataGridTotal Shown(DataGridColumn column) => _totals.GetValueOrDefault(column);

    /// <summary>The total of a column as its rows are now.</summary>
    internal DataGridTotal Current(DataGridColumn column)
    {
        if (_calculating)
        {
            // A calculation that asks for another column's total.
            return Shown(column);
        }

        if (!_active)
        {
            object[] rows = Rows();
            DataGridTotalFunction function = DataGridTotals.GetFunction(column);
            FilterReader reader = Reader(column, rows);
            var sum = new DataGridTotalsAccumulator(function, reader);
            foreach (object row in rows)
            {
                sum.Add(row);
            }

            return Total(column, reader, sum, rows);
        }

        if (_pass is not null)
        {
            Continue(double.PositiveInfinity);
        }

        if (Volatile.Read(ref _requested) != 0)
        {
            Begin();
            Continue(double.PositiveInfinity);
        }

        return Shown(column);
    }

    /// <summary>The functions that fit the values of a column.</summary>
    internal List<DataGridTotalFunction> Functions(DataGridColumn column, FilterReader reader)
    {
        List<DataGridTotalFunction> functions = [DataGridTotalFunction.None];
        FilterKind kind = FilterValues.KindOf(reader?.Type);
        bool isDuration = (Nullable.GetUnderlyingType(reader?.Type ?? typeof(object)) ?? reader?.Type) == typeof(TimeSpan);
        if (kind == FilterKind.Number || isDuration)
        {
            functions.AddRange([DataGridTotalFunction.Sum, DataGridTotalFunction.Average]);
        }

        if (kind is FilterKind.Number or FilterKind.Date or FilterKind.Time)
        {
            functions.AddRange([DataGridTotalFunction.Min, DataGridTotalFunction.Max]);
        }

        functions.Add(DataGridTotalFunction.Count);
        if (reader is not null)
        {
            functions.Add(DataGridTotalFunction.CountFilled);
            if (kind != FilterKind.Boolean)
            {
                functions.Add(DataGridTotalFunction.CountDistinct);
            }
        }

        if (DataGridTotals.GetCalculation(column) is not null)
        {
            functions.Add(DataGridTotalFunction.Custom);
        }

        if (DataGridTotals.GetFunction(column) is var current && !functions.Contains(current))
        {
            functions.Add(current);
        }

        return functions;
    }

    internal FilterReader Reader(DataGridColumn column) => Reader(column, _rows);

    internal void OnIsEnabledChanged()
    {
        if (DataGridTotals.GetIsEnabled(_grid))
        {
            _grid.Loaded += OnLoaded;
            _grid.Unloaded += OnUnloaded;
            _grid.PreviewKeyDown += OnPreviewKeyDown;
            DataGridAdditions.Add(_grid, new DataGridTotalsAutomation(this));
            if (_grid.IsLoaded)
            {
                Start();
            }
        }
        else
        {
            _grid.Loaded -= OnLoaded;
            _grid.Unloaded -= OnUnloaded;
            _grid.PreviewKeyDown -= OnPreviewKeyDown;
            DataGridAdditions.Remove<DataGridTotalsAutomation>(_grid);
            Stop();
            Detach();
        }
    }

    internal void OnColumnsChanged() => Request();

    internal void OnCanUserChangeChanged()
    {
        _row?.CloseMenu();
        _row?.Update();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Start();

    private void OnUnloaded(object sender, RoutedEventArgs e) => Stop();

    private void Start()
    {
        if (_active)
        {
            return;
        }

        _active = true;
        ((INotifyCollectionChanged)_grid.Items).CollectionChanged += OnItemsChanged;
        _grid.Columns.CollectionChanged += OnColumnsCollectionChanged;
        _grid.CellEditEnding += OnCellEditEnding;
        _grid.RowEditEnding += OnRowEditEnding;
        _grid.LayoutUpdated += OnLayoutUpdated;
        _rowsChanged = true;
        Request();
        Attach();
    }

    private void Stop()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        ((INotifyCollectionChanged)_grid.Items).CollectionChanged -= OnItemsChanged;
        _grid.Columns.CollectionChanged -= OnColumnsCollectionChanged;
        _grid.CellEditEnding -= OnCellEditEnding;
        _grid.RowEditEnding -= OnRowEditEnding;
        _grid.LayoutUpdated -= OnLayoutUpdated;
        _pause?.Stop();
        _row?.CloseMenu();
        if (_pass is { } pass)
        {
            _pass = null;
            if (pass.Before != pass.Rows)
            {
                Listen(pass.Before, pass.Index, pass.Before.Length, false);
            }

            Listen(pass.Rows, 0, pass.Before == pass.Rows ? pass.Rows.Length : Math.Min(pass.Index, pass.Rows.Length), false);
        }
        else
        {
            Listen(_rows, 0, _rows.Length, false);
        }

        _rows = [];
        _rowsChanged = true;
        Volatile.Write(ref _requested, 0);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // When to calculate
    // -----------------------------------------------------------------------------------------------------------------

    private void OnItemsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        _rowsChanged = true;
        Request();
    }

    private void OnColumnsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => Request();

    // Rows that don't tell their changes. The value gets to the row after this event.
    private void OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e) => _grid.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Request));

    private void OnRowEditEnding(object sender, DataGridRowEditEndingEventArgs e) => _grid.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Request));

    // On any thread.
    private void OnRowChanged(string member)
    {
        if (Volatile.Read(ref _requested) != 0 || (!string.IsNullOrEmpty(member) && member != Binding.IndexerName && _members is { } members && !members.Contains(member)))
        {
            return;
        }

        Request();
    }

    /// <summary>Calculates again soon, once for all the changes until then.</summary>
    private void Request()
    {
        if (Interlocked.Exchange(ref _requested, 1) == 0)
        {
            _grid.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(OnRequested));
        }
    }

    private void OnRequested()
    {
        if (!_active)
        {
            Volatile.Write(ref _requested, 0);
            return;
        }

        // While many rows change all the time, their totals take a quarter of the thread's time at most.
        if (_pass is not null || Volatile.Read(ref _requested) == 0 || _pause is { IsEnabled: true })
        {
            return;
        }

        if (_lastWork > StepMilliseconds)
        {
            Pause(_lastWork * 3);
            _lastWork = 0;
            return;
        }

        Begin();
        Continue(StepMilliseconds);
    }

    private void Pause(double milliseconds)
    {
        if (_pause is null)
        {
            _pause = new DispatcherTimer(DispatcherPriority.Background, _grid.Dispatcher);
            _pause.Tick += (s, e) =>
            {
                _pause.Stop();
                OnRequested();
            };
        }

        _pause.Interval = TimeSpan.FromMilliseconds(Math.Min(milliseconds, 2000));
        _pause.Start();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Calculating
    // -----------------------------------------------------------------------------------------------------------------

    private object[] Rows()
    {
        var rows = new List<object>(_grid.Items.Count);
        foreach (object row in _grid.Items)
        {
            if (row is not null && row != CollectionView.NewItemPlaceholder)
            {
                rows.Add(row);
            }
        }

        return [.. rows];
    }

    private FilterReader Reader(DataGridColumn column, object[] rows)
    {
        string member = DataGridTotals.GetMember(column);
        member = string.IsNullOrEmpty(member) ? FilterReader.MemberOf(column) : member;
        // Without rows, those that a filter hides tell the type.
        return member is null ? null : FilterReader.Create(_grid, column, member, () => rows.Length > 0 ? rows : _grid.Items.SourceCollection ?? Array.Empty<object>());
    }

    private void Begin()
    {
        Volatile.Write(ref _requested, 0);
        _pause?.Stop();
        var watch = Stopwatch.StartNew();
        object[] rows = _rows;
        if (_rowsChanged)
        {
            _rowsChanged = false;
            rows = Rows();
        }

        var columns = _grid.Columns.Where(c => DataGridTotals.GetFunction(c) != DataGridTotalFunction.None)
            .Select(c => (Column: c, Reader: Reader(c, rows))).ToArray();
        _members = columns.Any(c => DataGridTotals.GetFunction(c.Column) == DataGridTotalFunction.Custom) ? null
            : [.. columns.Where(c => c.Reader is not null).Select(c => c.Reader.Member.Split('.')[0])];
        _pass = new Pass
        {
            Rows = rows,
            Before = _rows,
            Columns = [.. columns.Select(c => (c.Column, c.Reader, new DataGridTotalsAccumulator(DataGridTotals.GetFunction(c.Column), c.Reader)))],
            Work = watch.Elapsed.TotalMilliseconds,
        };
    }

    private void ContinueLater() => Continue(StepMilliseconds);

    private void Continue(double milliseconds)
    {
        if (_pass is not { } pass)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        bool listens = pass.Before != pass.Rows;
        int count = Math.Max(pass.Rows.Length, listens ? pass.Before.Length : 0);
        while (pass.Index < count)
        {
            int end = Math.Min(count, pass.Index + 128);
            int rows = Math.Min(end, pass.Rows.Length);
            if (listens)
            {
                // Listening first: a change on another thread is then never missed.
                Listen(pass.Rows, pass.Index, rows, true);
                Listen(pass.Before, pass.Index, Math.Min(end, pass.Before.Length), false);
            }

            foreach ((_, _, DataGridTotalsAccumulator sum) in pass.Columns)
            {
                for (int i = pass.Index; i < rows; i++)
                {
                    sum.Add(pass.Rows[i]);
                }
            }

            pass.Index = end;
            if (pass.Index < count && watch.Elapsed.TotalMilliseconds >= milliseconds)
            {
                pass.Work += watch.Elapsed.TotalMilliseconds;
                _grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ContinueLater));
                return;
            }
        }

        _pass = null;
        _rows = pass.Rows;
        _calculating = true;
        try
        {
            _totals.Clear();
            foreach ((DataGridColumn column, FilterReader reader, DataGridTotalsAccumulator sum) in pass.Columns)
            {
                if (Total(column, reader, sum, pass.Rows) is { } total)
                {
                    _totals[column] = total;
                }
            }
        }
        finally
        {
            _calculating = false;
        }

        _lastWork = pass.Work + watch.Elapsed.TotalMilliseconds;
        _row?.Update();
        if (Volatile.Read(ref _requested) != 0)
        {
            _grid.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(OnRequested));
        }
    }

    private void Listen(object[] rows, int start, int end, bool on)
    {
        for (int i = start; i < end; i++)
        {
            if (rows[i] is INotifyPropertyChanged row)
            {
                if (on)
                {
                    row.PropertyChanged += _onRowChanged;
                }
                else
                {
                    row.PropertyChanged -= _onRowChanged;
                }
            }
        }
    }

    private DataGridTotal Total(DataGridColumn column, FilterReader reader, DataGridTotalsAccumulator sum, object[] rows)
    {
        DataGridTotalFunction function = sum.Function;
        if (function == DataGridTotalFunction.None)
        {
            return null;
        }

        object value = function == DataGridTotalFunction.Custom ? DataGridTotals.GetCalculation(column)?.Invoke(rows) : sum.Result();
        CultureInfo culture = Culture;
        string text;
        if (value is null)
        {
            text = "";
        }
        else if (DataGridTotals.GetFormat(column) is { Length: > 0 } own && Formatted(value, own, culture) is { } formatted)
        {
            return new DataGridTotal(function, value, "", formatted);
        }
        else
        {
            text = function switch
            {
                DataGridTotalFunction.Count or DataGridTotalFunction.CountFilled or DataGridTotalFunction.CountDistinct => ((long)value).ToString("N0", culture),
                // One of the column's own values, as its cell shows it.
                DataGridTotalFunction.Min or DataGridTotalFunction.Max => reader.Display(value),
                _ => (reader is { IsPlain: true, Format.Length: > 0 } ? Formatted(value, reader.Format, culture) : null) ?? Plain(value, function, culture),
            };
        }

        return new DataGridTotal(function, value, FunctionText(function, reader), text);
    }

    private static string Plain(object value, DataGridTotalFunction function, CultureInfo culture) => value switch
    {
        double or decimal when function == DataGridTotalFunction.Average => ((IFormattable)value).ToString("0.##", culture),
        // Without the digits that no one typed: 0.1 + 0.2 is 0.3.
        double number => number.ToString("G15", culture),
        TimeSpan duration when function == DataGridTotalFunction.Average => TimeSpan.FromSeconds(Math.Round(duration.TotalSeconds)).ToString(null, culture),
        _ => Convert.ToString(value, culture) ?? "",
    };

    private static string Formatted(object value, string format, CultureInfo culture)
    {
        try
        {
            return format.Contains('{') ? string.Format(culture, format, value) : value is IFormattable f ? f.ToString(format, culture) : Convert.ToString(value, culture);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The row
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>Opens the menu of a column's total; false when there is none.</summary>
    internal bool OpenMenu(DataGridColumn column)
    {
        if (Row is not { } row || !DataGridTotals.GetCanUserChange(_grid) || column.Visibility != Visibility.Visible)
        {
            return false;
        }

        _grid.ScrollIntoView(null, column);
        _grid.UpdateLayout();
        return row.Cell(column)?.OpenMenu() == true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.T && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && (_grid.CurrentColumn ?? _grid.Columns.Where(c => c.Visibility == Visibility.Visible).MinBy(c => c.DisplayIndex)) is { } column)
        {
            e.Handled = OpenMenu(column);
        }
    }

    // A theme change gives the grid a new template, and columns are resized, moved and scrolled: all of it ends in a layout.
    private void OnLayoutUpdated(object sender, EventArgs e)
    {
        Attach();
        if (_presenter is null)
        {
            return;
        }

        _row.Follow();
        double height = _row.DesiredSize.Height;
        Thickness margin = _presenter.Margin;
        if (margin.Bottom != height)
        {
            margin.Bottom = height;
            _presenter.SetCurrentValue(FrameworkElement.MarginProperty, margin);
        }
    }

    private void Attach()
    {
        if (_presenter is not null && _presenter.IsDescendantOf(_grid))
        {
            return;
        }

        Detach();
        // Below the rows, above the horizontal scroll bar: the presenter of the rows gives up the space at its end.
        if (Presenter(_grid) is { } presenter && VisualTreeHelper.GetParent(presenter) is Grid panel)
        {
            _presenter = presenter;
            _row ??= new DataGridTotalsRow(this);
            Controls.Grid.SetRow(_row, Controls.Grid.GetRow(presenter));
            Controls.Grid.SetRowSpan(_row, Controls.Grid.GetRowSpan(presenter));
            Controls.Grid.SetColumn(_row, Controls.Grid.GetColumn(presenter));
            Controls.Grid.SetColumnSpan(_row, Controls.Grid.GetColumnSpan(presenter));
            panel.Children.Add(_row);
            _row.ForgetCells();
            _row.Update();
        }
    }

    private void Detach()
    {
        if (_presenter is null)
        {
            return;
        }

        _presenter.InvalidateProperty(FrameworkElement.MarginProperty);
        _presenter = null;
        _row.CloseMenu();
        (_row.Parent as Grid)?.Children.Remove(_row);
    }

    private static ScrollContentPresenter Presenter(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollContentPresenter ?? Presenter(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
