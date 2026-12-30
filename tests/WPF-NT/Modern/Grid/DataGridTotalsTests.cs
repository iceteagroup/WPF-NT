// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using MS.Internal.WpfNt.Automation;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>The row of totals of a DataGrid (WpfNt.Modern/DataGridTotals).</summary>
public sealed class DataGridTotalsTests : GridTest
{
    private const int VK_TAB = 0x09, VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;

    /// <summary>A row that tells its changes.</summary>
    public sealed class Live : INotifyPropertyChanged
    {
        private int _amount;

        public event PropertyChangedEventHandler PropertyChanged;

        public int Amount
        {
            get => _amount;
            set
            {
                _amount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Amount)));
            }
        }

        public string Name { get; set; }

        /// <summary>How often the totals listen; the bindings of the cells do too.</summary>
        public int Listeners => PropertyChanged?.GetInvocationList().Count(d => d.Method.DeclaringType.DeclaringType == typeof(DataGridTotalsState)) ?? 0;
    }

    public sealed class Mixed
    {
        public double Double { get; set; }
        public float Single { get; set; }
        public TimeSpan? Time { get; set; }
        public long Long { get; set; }
        public decimal? Money { get; set; }
        public int Broken => throw new InvalidOperationException();
    }

    private static DataGrid Grid(System.Collections.IEnumerable source)
    {
        DataGrid grid = DataGridFilterTests.Grid(source, menus: false);
        DataGridTotals.SetIsEnabled(grid, true);
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Count);
        DataGridTotals.SetFunction(grid.Columns[3], DataGridTotalFunction.Sum);
        return grid;
    }

    private static DataGrid Plain(System.Collections.IEnumerable source, params string[] members)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        foreach (string member in members)
        {
            grid.Columns.Add(new DataGridTextColumn { Header = member, Binding = new Binding(member), Width = 120 });
        }

        DataGridTotals.SetIsEnabled(grid, true);
        grid.ItemsSource = source;
        return grid;
    }

    private static object Total(DataGrid grid, int column, DataGridTotalFunction function)
    {
        DataGridTotals.SetFunction(grid.Columns[column], function);
        return DataGridTotals.GetValue(grid, grid.Columns[column]);
    }

    private static string Text(DataGrid grid, int column) => DataGridTotals.GetText(grid, grid.Columns[column]);

    private static DataGridTotalCell Cell(DataGrid grid, int column) => Find<DataGridTotalCell>(grid, c => c.Column == grid.Columns[column]);

    /// <summary>What is on the screen, and not what the API says.</summary>
    private static string Shown(DataGrid grid, int column)
    {
        (string label, string value) = Cell(grid, column).Texts;
        return label.Length == 0 ? value : $"{label} {value}";
    }

    private static MenuItem Item(string header) => PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).Where(r => r is not null and not Window)
        .Select(r => Find<MenuItem>(r, m => m.Header as string == header)).FirstOrDefault(m => m is not null);

    /// <summary>Many changes are added up a little later, and on a slow machine a few are many.</summary>
    private static void Soon(string text, DataGrid grid, int column, string message = "")
    {
        WaitFor(() => Shown(grid, column) == text, null);
        Equal(text, Shown(grid, column), message);
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < Budget(3000))
        {
            DoEvents(20);
        }

        True(message is null || condition(), $"{message}: the focus is in {Keyboard.FocusedElement}");
    }

    private static void Click(HeadlessWindow window, FrameworkElement element, bool right = false)
    {
        Point p = CenterOf(element);
        if (right)
        {
            window.Click(p.X, p.Y, PointerButton.Right);
        }
        else
        {
            window.Click(p.X, p.Y);
        }

        DoEvents(100);
    }

    [Test]
    public void Functions()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        Equal<object>(5L, Total(grid, 0, DataGridTotalFunction.Count));
        Equal<object>(15L, Total(grid, 0, DataGridTotalFunction.Sum));
        Equal<object>(3m, Total(grid, 0, DataGridTotalFunction.Average));
        Equal<object>(1457.848m, Total(grid, 3, DataGridTotalFunction.Sum));
        Equal<object>(-5m, Total(grid, 3, DataGridTotalFunction.Min));
        Equal<object>(1250.5m, Total(grid, 3, DataGridTotalFunction.Max));
        Equal<object>(4L, Total(grid, 3, DataGridTotalFunction.CountDistinct));
        Equal<object>(4L, Total(grid, 2, DataGridTotalFunction.CountFilled));
        Equal<object>(4L, Total(grid, 1, DataGridTotalFunction.CountFilled), "an empty text is blank");
        Equal<object>(new DateTime(2025, 12, 24), Total(grid, 4, DataGridTotalFunction.Min));
        Equal<object>(2L, Total(grid, 5, DataGridTotalFunction.CountFilled), "checked");
        Equal<object>(null, Total(grid, 1, DataGridTotalFunction.Sum), "texts have no sum");
        Equal<object>(null, Total(grid, 6, DataGridTotalFunction.Sum), "nor have enumerations");
        Equal<object>(null, Total(grid, 0, DataGridTotalFunction.None));
    }

    [Test]
    public void NumbersKeepTheirPrecision()
    {
        List<Mixed> rows = [.. Enumerable.Range(0, 10).Select(i => new Mixed { Double = 0.1, Single = 0.1f, Time = i == 0 ? null : TimeSpan.FromMinutes(i), Long = long.MaxValue, Money = i == 0 ? null : 0.01m })];
        DataGrid grid = Plain(rows, "Double", "Single", "Time", "Long", "Money", "Broken");
        Equal<object>(1.0, Total(grid, 0, DataGridTotalFunction.Sum));
        Equal<object>(1.0, Total(grid, 1, DataGridTotalFunction.Sum), "a float counts as shown");
        Equal<object>(TimeSpan.FromMinutes(45), Total(grid, 2, DataGridTotalFunction.Sum));
        Equal<object>(TimeSpan.FromMinutes(5), Total(grid, 2, DataGridTotalFunction.Average), "blank ones don't count");
        Equal<object>(long.MaxValue * 10m, Total(grid, 3, DataGridTotalFunction.Sum), "more than the type holds");
        Equal<object>(0.09m, Total(grid, 4, DataGridTotalFunction.Sum));
        Equal<object>(0L, Total(grid, 5, DataGridTotalFunction.Sum), "a property that throws");
        rows.Add(new Mixed { Double = 1e100 });
        rows.Add(new Mixed { Double = -1e100 });
        Equal<object>(1.0, Total(grid, 0, DataGridTotalFunction.Sum), "nothing is lost next to a large number");
        rows.Add(new Mixed { Double = double.PositiveInfinity });
        Equal<object>(double.PositiveInfinity, Total(grid, 0, DataGridTotalFunction.Sum));
    }

    [Test]
    public void Texts()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        Equal("Rows 5", Text(grid, 0));
        Equal("Sum 1,457.85", Text(grid, 3), "in the format of the column");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Average);
        Equal("Average 3", Text(grid, 0));
        DataGridTotals.SetFunction(grid.Columns[4], DataGridTotalFunction.Max);
        Equal("Largest 2026-03-31", Text(grid, 4));
        DataGridTotals.SetFunction(grid.Columns[5], DataGridTotalFunction.CountFilled);
        Equal("Checked 2", Text(grid, 5));
        DataGridTotals.SetFormat(grid.Columns[3], "C0");
        Equal("$1,458", Text(grid, 3));
        DataGridTotals.SetFormat(grid.Columns[3], "{0:N0} in all");
        Equal("1,458 in all", Text(grid, 3));
        DataGridTotals.SetFormat(grid.Columns[3], "{0");
        Equal("Sum 1,457.85", Text(grid, 3), "a format with a mistake");
        DataGridTotals.SetFormat(grid.Columns[3], null);
        grid.Language = System.Windows.Markup.XmlLanguage.GetLanguage("de-DE");
        Equal("Sum 1.457,85", Text(grid, 3));
        grid.Resources["DataGridTotals.Sum"] = "Summe";
        Equal("Summe 1.457,85", Text(grid, 3));
        ((DataGridTextColumn)grid.Columns[0]).Binding = new Binding("Id") { StringFormat = "D4" };
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Sum);
        Equal("Summe 0015", Text(grid, 0), "a format for whole numbers");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Average);
        Equal("Average 3", Text(grid, 0), "which an average isn't");
    }

    [Test]
    public void OwnCalculationAndMember()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        DataGridTotals.SetCalculation(grid.Columns[3], rows => rows.Cast<DataGridFilterTests.Order>().Where(o => o.Paid).Sum(o => o.Total));
        Equal<object>(1262.848m, Total(grid, 3, DataGridTotalFunction.Custom));
        Equal("Calculated 1,262.85", Text(grid, 3));
        grid.Columns.Add(new DataGridTemplateColumn { Header = "Template" });
        DataGridTotals.SetMember(grid.Columns[7], "Total");
        Equal<object>(1457.848m, Total(grid, 7, DataGridTotalFunction.Sum));
        DataGridTotals.SetMember(grid.Columns[7], null);
        DataGridFilter.SetFilterMember(grid.Columns[7], "Id");
        Equal<object>(15L, Total(grid, 7, DataGridTotalFunction.Sum), "the member that it filters");
    }

    [Test]
    public void FollowsTheRows()
    {
        ObservableCollection<DataGridFilterTests.Order> orders = DataGridFilterTests.Orders();
        DataGrid grid = Grid(orders);
        HostGrid(grid, 800, 300);
        Soon("Rows 5", grid, 0);
        Soon("Sum 1,457.85", grid, 3);
        DataGridFilter.GetFilters(grid).Set("Place.City", "ber");
        DoEvents();
        Soon("Rows 2", grid, 0, "only the rows shown count");
        DataGridFilter.Clear(grid);
        orders.Add(new DataGridFilterTests.Order { Id = 6, Total = 1000 });
        DoEvents();
        Soon("Sum 2,457.85", grid, 3);
        orders.RemoveAt(0);
        DoEvents();
        Soon("Rows 5", grid, 0);
        grid.ItemsSource = DataGridFilterTests.Orders().Take(1).ToList();
        DoEvents();
        Soon("Sum 12.35", grid, 3);
        grid.ItemsSource = null;
        DoEvents();
        Soon("Rows 0", grid, 0);
    }

    [Test]
    public void FollowsEdits()
    {
        ObservableCollection<DataGridFilterTests.Order> orders = DataGridFilterTests.Orders();
        DataGrid grid = Grid(orders);
        HostGrid(grid, 800, 300);
        grid.CurrentCell = new DataGridCellInfo(orders[1], grid.Columns[3]);
        grid.Focus();
        True(grid.BeginEdit(), "editing");
        DoEvents();
        Find<TextBox>(grid).Text = "200";
        True(grid.CommitEdit(DataGridEditingUnit.Row, true));
        DoEvents();
        Equal(200m, orders[1].Total);
        Soon("Sum 1,557.85", grid, 3, "rows that don't tell their changes");
    }

    [Test]
    public void FollowsChangedRows_AndLetsThemGo()
    {
        List<Live> rows = [.. Enumerable.Range(1, 300).Select(i => new Live { Amount = i })];
        DataGrid grid = Plain(rows, "Amount");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Sum);
        HeadlessWindow window = HostGrid(grid, 400, 300);
        Soon("Sum 45150", grid, 0);
        rows[299].Amount = 1300;
        DoEvents();
        Soon("Sum 46150", grid, 0, "a row outside the window");
        Task.Run(() => rows[0].Amount = 101).Wait();
        DoEvents();
        Soon("Sum 46250", grid, 0, "changed on another thread");

        List<Live> next = [.. rows.Take(100), new Live { Amount = 1 }];
        grid.ItemsSource = next;
        DoEvents();
        int kept = rows[250].Listeners, listened = next[100].Listeners;
        Equal(0, kept, "a row that is gone");
        True(listened > 0, "a new row");
        DataGridTotals.SetIsEnabled(grid, false);
        DoEvents();
        Equal(0, next[100].Listeners, "switched off");
        DataGridTotals.SetIsEnabled(grid, true);
        DoEvents();
        Equal(1, next[100].Listeners);
        Window.GetWindow(grid).Close();
        DoEvents();
        Equal(0, next[100].Listeners, "the window closed");
    }

    [Test]
    public void GroupsAndNewRows()
    {
        ObservableCollection<DataGridFilterTests.Order> orders = DataGridFilterTests.Orders();
        CollectionViewSource.GetDefaultView(orders).GroupDescriptions.Add(new PropertyGroupDescription("Status"));
        DataGrid grid = Grid(orders);
        grid.GroupStyle.Add(new GroupStyle());
        grid.CanUserAddRows = true;
        HostGrid(grid, 800, 400);
        Soon("Rows 5", grid, 0, "without the line for a new row");
        Soon("Sum 1,457.85", grid, 3);
        ((IEditableCollectionView)grid.Items).AddNew();
        Soon("Rows 6", grid, 0);
        ((IEditableCollectionView)grid.Items).CancelNew();
        Soon("Rows 5", grid, 0);
    }

    [Test]
    public void HiddenTab_LetsTheRowsGoAndComesBack()
    {
        List<Live> rows = [.. Enumerable.Range(1, 100).Select(i => new Live { Amount = i })];
        DataGrid grid = Plain(rows, "Amount");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Sum);
        var tabs = new TabControl { Items = { new TabItem { Header = "1", Content = grid }, new TabItem { Header = "2" } } };
        HostGrid(tabs, 400, 300);
        Soon("Sum 5050", grid, 0);
        tabs.SelectedIndex = 1;
        WaitFor(() => rows.All(r => r.Listeners == 0), "no one looks");
        rows[99].Amount = 1100;
        tabs.SelectedIndex = 0;
        DoEvents(50);
        Soon("Sum 6050", grid, 0);
        rows[99].Amount = 100;
        Soon("Sum 5050", grid, 0);
        Equal(1, FindAll<DataGridTotalsRow>(grid).Count);
    }

    [Test]
    public void DataTables()
    {
        var table = new DataTable();
        table.Columns.Add("Unit price", typeof(decimal));
        table.Rows.Add(10.5m);
        table.Rows.Add(DBNull.Value);
        table.Rows.Add(20m);
        DataGrid grid = Plain(table.DefaultView, "[Unit price]");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Average);
        HostGrid(grid, 400, 300);
        Soon("Average 15.25", grid, 0);
        table.Rows[1][0] = 5.5m;
        DoEvents();
        Soon("Average 12", grid, 0);
        table.DefaultView.RowFilter = "[Unit price] > 8";
        DoEvents();
        Soon("Average 15.25", grid, 0);
    }

    [Test]
    public void CellsStayBelowTheirColumns()
    {
        DataGrid grid = Grid(new ObservableCollection<DataGridFilterTests.Order>(Enumerable.Range(0, 100).Select(i => new DataGridFilterTests.Order { Id = i, Total = i })));
        grid.HeadersVisibility = DataGridHeadersVisibility.All;
        grid.FrozenColumnCount = 1;
        HeadlessWindow window = HostGrid(grid, 500, 300);
        Aligned("at first");
        ScrollViewer viewer = Find<ScrollViewer>(grid);
        viewer.ScrollToHorizontalOffset(100);
        DoEvents(50);
        Aligned("scrolled");
        True(Cell(grid, 1).Clip is not null, "behind the frozen column");
        Equal(0.0, PointIn(Cell(grid, 0), default).X - PointIn(Header(0), default).X);
        viewer.ScrollToHorizontalOffset(0);
        grid.Columns[1].Width = 60;
        grid.Columns[2].Visibility = Visibility.Collapsed;
        grid.Columns[3].DisplayIndex = 1;
        DoEvents(50);
        Aligned("resized, hidden and moved");
        True(Cell(grid, 2) is null, "a hidden column has no total");

        // The last row ends above the totals.
        grid.ScrollIntoView(grid.Items[99]);
        DoEvents(50);
        DataGridRow last = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(99);
        DataGridTotalsRow totals = Find<DataGridTotalsRow>(grid);
        double end = PointIn(last, new Point(0, last.ActualHeight)).Y, top = PointIn(totals, default).Y;
        True(end <= top + 0.5 && end > top - last.ActualHeight, $"the last row ends at {end}, the totals start at {top}");

        DataGridTotals.SetIsEnabled(grid, false);
        DoEvents(50);
        True(Find<DataGridTotalsRow>(grid) is null, "switched off");
        Equal(0.0, Find<ScrollContentPresenter>(grid).Margin.Bottom);

        DataGridColumnHeader Header(int column) => FindAll<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns[column]);

        void Aligned(string when)
        {
            foreach (int column in Enumerable.Range(0, grid.Columns.Count).Where(c => grid.Columns[c].Visibility == Visibility.Visible))
            {
                Near(PointIn(Header(column), default).X, PointIn(Cell(grid, column), default).X, 0.6, $"{when}: column {column}");
                Near(grid.Columns[column].ActualWidth, Cell(grid, column).ActualWidth, 0.6, $"{when}: width of column {column}");
            }
        }
    }

    [Test]
    public void AlignsAsTheCells()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        ((DataGridTextColumn)grid.Columns[3]).ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right) } };
        HostGrid(grid, 800, 300);
        TextBlock value = Find<TextBlock>(Cell(grid, 3), t => t.Text == "1,457.85");
        var above = (TextBlock)grid.Columns[3].GetCellContent(grid.Items[0]);
        Near(PointIn(above, new Point(above.ActualWidth, 0)).X, PointIn(value, new Point(value.ActualWidth, 0)).X, 3, "the ends of the numbers");
        grid.Columns[3].Width = 75;
        DoEvents(50);
        Soon("1,457.85", grid, 3, "no room for the name of the function");
        Equal("Sum 1,457.85", (string)Cell(grid, 3).ToolTip);
    }

    [Test]
    public void AlignsAsTheCells_OfAColumnThatWasNarrow()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        ((DataGridTextColumn)grid.Columns[3]).ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right), new Setter(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0)) } };
        grid.Columns[3].Width = 22;
        HostGrid(grid, 800, 300);
        grid.Columns[3].Width = 140;
        DoEvents(50);
        TextBlock value = Find<TextBlock>(Cell(grid, 3), t => t.Text == "1,457.85");
        var above = (TextBlock)grid.Columns[3].GetCellContent(grid.Items[2]);
        Near(PointIn(above, new Point(above.ActualWidth, 0)).X, PointIn(value, new Point(value.ActualWidth, 0)).X, 1, "the ends of the numbers");
    }

    [Test]
    public void Menu_WithTheMouse()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        HeadlessWindow window = HostGrid(grid, 800, 400);
        Click(window, Cell(grid, 3));
        True(Item("Average") is not null && Item("Sum").IsChecked, "the menu with the function in use");
        Click(Windowing.Windows.Last(), Item("Average"));
        Equal(DataGridTotalFunction.Average, DataGridTotals.GetFunction(grid.Columns[3]));
        Soon("Average 291.57", grid, 3);

        Click(window, Cell(grid, 1), right: true);
        True(Item("Filled") is not null, "a click with the right button, on a column without a total");
        True(Item("Sum") is null, "texts have no sum");
        Windowing.Windows.Last().Key(VK_ESCAPE);
        DoEvents(100);

        DataGridTotals.SetCanUserChange(grid, false);
        Click(window, Cell(grid, 3));
        True(Item("Average") is null, "not allowed");
        True(!Cell(grid, 3).Focusable, "nor a stop for the keyboard");
    }

    [Test]
    public void Menu_WithTheKeyboard()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        HeadlessWindow window = HostGrid(grid, 800, 400);
        grid.CurrentCell = new DataGridCellInfo(grid.Items[1], grid.Columns[3]);
        grid.Focus();
        DoEvents();
        window.Key('T', KeyModifiers.Control | KeyModifiers.Shift);
        DoEvents(100);
        WaitFor(() => Keyboard.FocusedElement is ContextMenu, "Ctrl+Shift+T");
        True(Item("Sum") is not null, "Ctrl+Shift+T opens the menu of the current column");
        HeadlessWindow popup = Windowing.Windows.Last();
        popup.Key(VK_ESCAPE);
        // Until it faded out: that would close the next menu.
        WaitFor(() => Item("Sum") is null, "Escape");
        WaitFor(() => ReferenceEquals(Keyboard.FocusedElement, Cell(grid, 3)), "back at the total");
        window.Key(VK_RIGHT);
        DoEvents();
        True(ReferenceEquals(Keyboard.FocusedElement, Cell(grid, 4)), "Right");
        window.Key(VK_HOME);
        DoEvents();
        True(ReferenceEquals(Keyboard.FocusedElement, Cell(grid, 0)), "Home");
        window.Key(VK_SPACE);
        DoEvents(100);
        WaitFor(() => Keyboard.FocusedElement is ContextMenu, "Space");
        True(Item("Sum") is not null, "Space");
        popup = Windowing.Windows.Last();
        popup.Key(VK_DOWN);
        popup.Key(VK_DOWN);
        DoEvents();
        Equal("Sum", (Keyboard.FocusedElement as MenuItem)?.Header as string, "the second line");
        popup.Key(VK_RETURN);
        DoEvents(100);
        Equal(DataGridTotalFunction.Sum, DataGridTotals.GetFunction(grid.Columns[0]));
        window.Key(VK_UP);
        DoEvents();
        True(Keyboard.FocusedElement is DataGridCell { Column: var column } && column == grid.Columns[0], $"Up goes to the rows: {Keyboard.FocusedElement}");
    }

    [Test]
    public void TabGoesOnFromTheTotals()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        var before = new TextBox();
        var after = new TextBox();
        var panel = new StackPanel { Children = { before, grid, after } };
        HeadlessWindow window = HostGrid(panel, 800, 400);
        Cell(grid, 6).Focus();
        window.Key(VK_TAB);
        DoEvents();
        True(ReferenceEquals(Keyboard.FocusedElement, after), $"Tab: {Keyboard.FocusedElement}");
    }

    [Test]
    public void ThemeChange_KeepsTheRow()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        var window = new Window { Width = 800, Height = 400, Content = grid, ThemeMode = ThemeMode.Light };
        window.Show();
        DoEvents(200);
        foreach (string theme in new[] { "Light", "Bootstrap.Light", "None", "Breeze.Dark", "Neumorphic.Light", "Android.Dark", "iOS.Light", "Light" })
        {
            window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
            DoEvents(100);
            Equal(1, FindAll<DataGridTotalsRow>(grid).Count, theme);
            True(Shown(grid, 3).EndsWith("1,457.85", StringComparison.Ordinal), theme);
            DataGridTotalsRow row = Find<DataGridTotalsRow>(grid);
            Near(row.ActualHeight, Find<ScrollContentPresenter>(grid).Margin.Bottom, 0.6, theme);
            True(row.ActualHeight is > 20 and < 60, $"{theme}: {row.ActualHeight}");
            TextBlock value = Find<TextBlock>(Cell(grid, 0), t => t.Text is "5"), above = (TextBlock)grid.Columns[0].GetCellContent(grid.Items[0]);
            Near(PointIn(above, new Point(above.Padding.Left, 0)).X, PointIn(value, default).X - (Shown(grid, 0) == "5" ? 0 : LabelWidth()), 1, $"{theme}: starts below the texts of the cells");

            double LabelWidth() => Find<TextBlock>(Cell(grid, 0), t => t.Text == "Rows").ActualWidth + 5;
        }

        window.Close();
        DoEvents();
    }

    [Test]
    public void ClosedWindows_AreCollected()
    {
        List<Live> rows = [.. Enumerable.Range(1, 50).Select(i => new Live { Amount = i })];
        List<WeakReference> grids = [.. Enumerable.Range(0, 5).Select(_ => Use(rows))];
        for (int i = 0; i < 20 && grids.Count(g => g.IsAlive) > 1; i++)
        {
            DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        // The last one may stay: the focus and the mouse remember the last element.
        True(grids.Count(g => g.IsAlive) <= 1, $"{grids.Count(g => g.IsAlive)} of 5 closed grids are still in memory");

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Use(List<Live> data)
        {
            DataGrid used = Plain(data, "Amount", "Name");
            DataGridTotals.SetFunction(used.Columns[0], DataGridTotalFunction.Sum);
            HostGrid(used, 400, 300);
            True(DataGridTotalsState.Of(used).OpenMenu(used.Columns[0]));
            DoEvents(50);
            Window.GetWindow(used).Close();
            DoEvents();
            CloseWindows();
            return new WeakReference(used);
        }
    }

    [Test]
    public void Automation_ReadsAndChooses()
    {
        DataGrid grid = Grid(DataGridFilterTests.Orders());
        DataGridFilter.SetIsEnabled(grid, true);
        HostGrid(grid, 800, 400);
        var actions = (IAutomationActions)grid;
        True(actions.GetActions().Any(a => a.Name == "set_total") && actions.GetActions().Any(a => a.Name == "filter"), "next to the actions of the filters");
        var result = (Dictionary<string, object>)actions.Invoke("set_total", new Dictionary<string, object> { ["column"] = "Total", ["function"] = "max" });
        Equal("Largest 1,250.50", result["text"]);
        IDictionary<string, object> details = (IDictionary<string, object>)((IAutomationData)grid).GetData(0, 10).Details;
        Equal(2, ((object[])details["totals"]).Length);
        Throws<AutomationException>(() => actions.Invoke("set_total", new Dictionary<string, object> { ["column"] = "Customer", ["function"] = "Sum" }));

        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(Cell(grid, 3));
        Equal("Total of Total", peer.GetName());
        Equal("Largest 1,250.50", ((IValueProvider)peer.GetPattern(PatternInterface.Value)).Value);
        var names = new List<string>();
        Walk(UIElementAutomationPeer.CreatePeerForElement(grid));
        True(names.Contains("Totals") && names.Contains("Total of Customer"), string.Join("; ", names));
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        DoEvents(100);
        True(Item("Largest") is { IsChecked: true }, "Invoke opens the menu");
        DataGridTotals.SetIsEnabled(grid, false);
        True(!actions.GetActions().Any(a => a.Name == "set_total") && actions.GetActions().Any(a => a.Name == "filter"), "switched off");

        void Walk(AutomationPeer parent)
        {
            names.Add(parent.GetName());
            foreach (AutomationPeer child in parent.GetChildren() ?? [])
            {
                Walk(child);
            }
        }
    }

    /// <summary>Random changes against the totals calculated the simple way.</summary>
    [Test]
    public void RandomChanges_AgreeWithASimpleModel()
    {
        for (int seed = 1; seed <= 8; seed++)
        {
            var random = new Random(seed);
            ObservableCollection<Live> rows = [.. Enumerable.Range(0, 500).Select(i => new Live { Amount = i, Name = "N" + (i % 7) })];
            DataGrid grid = Plain(rows, "Amount", "Name");
            DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Sum);
            HostGrid(grid, 400, 300);
            for (int step = 0; step < 60; step++)
            {
                switch (random.Next(7))
                {
                    case 0: rows.Add(new Live { Amount = random.Next(1000) }); break;
                    case 1 when rows.Count > 0: rows.RemoveAt(random.Next(rows.Count)); break;
                    case 2 when rows.Count > 0: rows[random.Next(rows.Count)].Amount = random.Next(1000); break;
                    case 3: DataGridFilter.GetFilters(grid).Set("Amount", ">" + random.Next(500)); break;
                    case 4: DataGridFilter.Clear(grid); break;
                    case 5 when rows.Count > 1: rows.Move(random.Next(rows.Count), random.Next(rows.Count)); break;
                    case 6: DataGridTotals.SetFunction(grid.Columns[0], (DataGridTotalFunction)random.Next(1, 6)); break;
                }

                List<int> shown = [.. grid.Items.Cast<Live>().Select(r => r.Amount)];
                object expected = DataGridTotals.GetFunction(grid.Columns[0]) switch
                {
                    DataGridTotalFunction.Sum => shown.Sum(v => (long)v),
                    DataGridTotalFunction.Average => shown.Count == 0 ? null : (object)(shown.Sum(v => (decimal)v) / shown.Count),
                    DataGridTotalFunction.Min => shown.Count == 0 ? null : shown.Min(),
                    DataGridTotalFunction.Max => shown.Count == 0 ? null : shown.Max(),
                    _ => (long)shown.Count,
                };
                if (random.Next(2) == 0)
                {
                    DoEvents();
                    Equal(DataGridTotals.GetText(grid, grid.Columns[0]), Shown(grid, 0), $"seed {seed}, step {step}: on the screen");
                }

                Equal(expected, DataGridTotals.GetValue(grid, grid.Columns[0]), $"seed {seed}, step {step}");
            }

            True(rows.All(r => r.Listeners <= 1), "each row is listened to once");
            Window.GetWindow(grid).Close();
            DoEvents();
            True(rows.All(r => r.Listeners == 0), "and let go");
        }
    }

    [Test]
    public void AMillionRows_DontStopTheWindow()
    {
        var rows = new ObservableCollection<Live>(Enumerable.Range(0, 1_000_000).Select(i => new Live { Amount = i % 1000, Name = "" }));
        DataGrid grid = Plain(rows, "Amount", "Name");
        DataGridTotals.SetFunction(grid.Columns[0], DataGridTotalFunction.Sum);
        HostGrid(grid, 400, 300);
        WaitFor(() => Shown(grid, 0) == "Sum 499500000", "added up");

        // The longest time that something else has to wait, while one row changes again and again. Not the pauses of the
        // garbage collector, which are those of a million objects of the test's own.
        double longest = 0, last = 0;
        TimeSpan paused = GC.GetTotalPauseDuration();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(1) };
        timer.Tick += (s, e) =>
        {
            double now = watch.Elapsed.TotalMilliseconds - (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
            longest = Math.Max(longest, now - last);
            last = now;
            rows[5].Amount++;
        };
        timer.Start();
        Wait(1500);
        timer.Stop();
        long expected = rows.Sum(r => (long)r.Amount);
        var whole = Stopwatch.StartNew();
        Equal<object>(expected, DataGridTotals.GetValue(grid, grid.Columns[0]));
        Console.WriteLine($"  1,000,000 rows: added up in {whole.ElapsedMilliseconds} ms, the input waited {longest:0} ms at most");
        True(longest < Budget(150), $"the input waited {longest:0} ms");
        Window.GetWindow(grid).Close();
        DoEvents();
    }

    [Test]
    public void Snapshots()
    {
        try
        {
            foreach (string theme in new[] { "None", "Light", "Dark", "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Breeze.Dark", "Neumorphic.Light", "Neumorphic.Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark" })
            {
                Windowing.Scale = theme == "Dark" ? 1.5 : 1;
                DataGrid grid = Grid(DataGridFilterTests.Orders());
                grid.Margin = new Thickness(12);
                ((DataGridTextColumn)grid.Columns[3]).ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right), new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center) } };
                DataGridTotals.SetFunction(grid.Columns[4], DataGridTotalFunction.Max);
                DataGridTotals.SetFunction(grid.Columns[5], DataGridTotalFunction.CountFilled);
                var window = new Window { Width = 820, Height = 340, WindowStyle = WindowStyle.None, Content = grid, FlowDirection = theme == "Breeze.Light" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
                window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
                window.Show();
                HeadlessWindow main = Windowing.Windows.Last();
                WaitForFrame(main, 0);
                Cell(grid, 3).Focus();
                DoEvents(300);
                Snapshot(main, "Totals", theme);
                True(Shown(grid, 3).EndsWith("1,457.85", StringComparison.Ordinal), theme);
                window.Close();
                DoEvents();
            }
        }
        finally
        {
            Windowing.Scale = 1;
        }
    }
}
