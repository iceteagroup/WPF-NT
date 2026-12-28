// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MS.Internal.WpfNt.Automation;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>Filtering and searching a DataGrid (WpfNt.Modern/DataGridFilter): filter menu, filter row, search, API.</summary>
public sealed class DataGridFilterTests : GridTest
{
    private const int VK_TAB = 0x09, VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_DOWN = 0x28;

    public enum Status
    {
        Open,
        Shipped,
        Late,
    }

    public sealed class Place
    {
        public string City { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }
        public string Customer { get; set; }
        public Place Place { get; set; }
        public decimal Total { get; set; }
        public DateTime? Date { get; set; }
        public bool Paid { get; set; }
        public Status Status { get; set; }
        public double[] Trend { get; set; } = [1, 2];
    }

    internal static ObservableCollection<Order> Orders() =>
    [
        new() { Id = 1, Customer = "Alfreds", Place = new() { City = "Berlin" }, Total = 12.348m, Date = new(2026, 3, 1, 23, 59, 59, 999), Paid = true, Status = Status.Open },
        new() { Id = 2, Customer = "Bon app'", Place = new() { City = "Genève" }, Total = 100, Date = new(2026, 3, 31), Status = Status.Shipped },
        new() { Id = 3, Customer = "Chop-suey", Place = new() { City = "Bern" }, Total = 1250.5m, Date = new(2025, 12, 24), Paid = true, Status = Status.Late },
        new() { Id = 4, Customer = "", Place = null, Total = -5, Date = null, Status = Status.Open },
        new() { Id = 5, Customer = "Berglunds", Place = new() { City = "Luleå" }, Total = 100, Date = new(2026, 3, 1), Status = Status.Shipped },
    ];

    internal static DataGrid Grid(System.Collections.IEnumerable source, bool menus = true, bool row = false)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column, CanUserAddRows = false };
        grid.Columns.Add(new DataGridTextColumn { Header = "Id", Binding = new Binding("Id"), Width = 70 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new Binding("Customer"), Width = 150 });
        grid.Columns.Add(new DataGridTextColumn { Header = "City", Binding = new Binding("Place.City"), Width = 120 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Total", Binding = new Binding("Total") { StringFormat = "N2" }, Width = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Date", Binding = new Binding("Date") { StringFormat = "yyyy-MM-dd" }, Width = 120 });
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Paid", Binding = new Binding("Paid"), Width = 80 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding("Status"), Width = 100 });
        DataGridFilter.SetIsEnabled(grid, menus);
        DataGridFilter.SetShowFilterRow(grid, row);
        grid.ItemsSource = source;
        return grid;
    }

    private static void False(bool condition, string message = "") => True(!condition, message);

    private static string Ids(DataGrid grid) => string.Join(",", grid.Items.OfType<Order>().Select(o => o.Id));

    private static string With(DataGrid grid, string member, string condition)
    {
        DataGridColumnFilterCollection filters = DataGridFilter.GetFilters(grid);
        filters.Set(member, condition);
        string ids = Ids(grid);
        filters.Clear();
        return ids;
    }

    private static FrameworkElement Named(DependencyObject root, string name) => Find<FrameworkElement>(root, e => AutomationProperties.GetName(e) == name && e.IsVisible);

    private static Border Menu(DataGrid grid) => PresentationSource.CurrentSources.OfType<PresentationSource>()
        .Select(s => s.RootVisual).Where(r => r is not null and not Window)
        .Select(r => Find<Border>(r, b => AutomationProperties.GetName(b).StartsWith("Filter ", StringComparison.Ordinal))).FirstOrDefault(b => b is not null);

    [Test]
    public void Conditions_Text()
    {
        DataGrid grid = Grid(Orders());
        Equal("1,2,3,4,5", Ids(grid));
        Equal("5", With(grid, "Customer", "berg"));
        Equal("2", With(grid, "Place.City", "geneve"), "without accents");
        Equal("5", With(grid, "Place.City", "lulea"));
        Equal("1,3", With(grid, "Place.City", "ber*"));
        Equal("1", With(grid, "Place.City", "*lin"));
        Equal("1", With(grid, "Place.City", "b*r*l?n"));
        Equal("3", With(grid, "Place.City", "=bern"));
        Equal("1,2,4,5", With(grid, "Place.City", "<>bern"));
        Equal("2,4,5", With(grid, "Place.City", "!ber"));
        Equal("4", With(grid, "Place.City", "="));
        Equal("1,2,3,5", With(grid, "Customer", "<>"), "an empty text is blank");
        Equal("2,5", With(grid, "Status", "ship"));
        Equal("2", With(grid, "Customer", "\"app'\""));
        Equal("1,2,3,4,5", With(grid, "Customer", "  "));
    }

    [Test]
    public void Conditions_NumbersAndDates()
    {
        DataGrid grid = Grid(Orders());
        Equal("2,5", With(grid, "Total", "100"));
        Equal("1", With(grid, "Total", "12.35"), "as shown");
        Equal("3", With(grid, "Total", ">1,000"));
        Equal("2,3,5", With(grid, "Total", ">=100"));
        Equal("4", With(grid, "Total", "<0"));
        Equal("1,2,5", With(grid, "Total", "10..100"));
        Equal("1,3,4", With(grid, "Total", "<>100"));
        Equal("1,2,3,4,5", With(grid, "Total", ">"), "unfinished");
        Equal("1,2,3,4,5", With(grid, "Total", ">x"), "not a number");
        Equal("", With(grid, "Total", "250"), "a number is meant exactly");
        Equal("1,5", With(grid, "Date", "3/1/2026"), "the whole day");
        Equal("1,2,5", With(grid, "Date", "2026"));
        Equal("1,2,5", With(grid, "Date", "2026-03"));
        Equal("2", With(grid, "Date", ">2026-03-01"));
        Equal("1,3,5", With(grid, "Date", "<=2026-03-01"));
        Equal("3", With(grid, "Date", "2025-01-01..2025-12-31"));
        Equal("4", With(grid, "Date", "="));
        Equal("1,3", With(grid, "Paid", "=True"));
    }

    [Test]
    public void ConditionTexts_RoundTrip()
    {
        foreach (string text in new[] { "abc", "=x", "<>x", "!x", "x*", "*x", "=", "<>", "\"a*b\"", "\">5\"", "a*b?c" })
        {
            FilterCondition c = FilterCondition.Parse(text, FilterKind.Text, CultureInfo.InvariantCulture);
            Equal(text, FilterCondition.Format(c.Operator, c.Text, c.To));
        }

        foreach (string text in new[] { "=5", "<>5", ">5", ">=5", "<5", "<=5", "1..5" })
        {
            FilterCondition c = FilterCondition.Parse(text, FilterKind.Number, CultureInfo.InvariantCulture);
            Equal(text, FilterCondition.Format(c.Operator, c.Text, c.To));
        }

        FilterCondition odd = FilterCondition.Parse(FilterCondition.Format(FilterOperator.Greater, "=x"), FilterKind.Text, CultureInfo.InvariantCulture);
        Equal(FilterOperator.Greater, odd.Operator);
        Equal("=x", odd.Text);
    }

    [Test]
    public void ConditionsReadTheGridsLanguage()
    {
        DataGrid grid = Grid(Orders());
        grid.Language = System.Windows.Markup.XmlLanguage.GetLanguage("de-DE");
        Equal("3", With(grid, "Total", "1.250,50"));
        Equal("1,5", With(grid, "Date", "1.3.2026"));
    }

    [Test]
    public void ValuesAndConditionsCombine()
    {
        DataGrid grid = Grid(Orders());
        DataGridColumnFilterCollection filters = DataGridFilter.GetFilters(grid);
        int changes = 0;
        filters.Changed += (s, e) => changes++;
        filters.Add(new DataGridColumnFilter("Place.City") { Values = ["Berlin", "Bern", null] });
        Equal("1,3,4", Ids(grid));
        filters.Add(new DataGridColumnFilter("Total", ">0"));
        Equal("1,3", Ids(grid));
        filters["Total"].Condition = "<0";
        Equal("4", Ids(grid));
        filters.Remove(filters["Total"]);
        filters["Place.City"].Values = [];
        Equal("", Ids(grid));
        Equal(5, changes);
        filters.Update(() =>
        {
            filters.Clear();
            filters.Set("Id", "2..4");
            filters.Set("Date", "", [new DateTime(2026, 3, 31)]);
            filters.Set("Id", "", [2L, 3]);
        });
        Equal("2", Ids(grid));
        Equal(6, changes);
        DataGridFilter.Clear(grid);
        Equal("1,2,3,4,5", Ids(grid));
        True(CollectionViewSource.GetDefaultView(grid.ItemsSource).Filter is null, "nothing is left in the view");
    }

    [Test]
    public void SearchFindsEachWordInAnyColumn()
    {
        DataGrid grid = Grid(Orders(), menus: false);
        DataGridFilter.SetSearchText(grid, "ber");
        Equal("1,3,5", Ids(grid));
        DataGridFilter.SetSearchText(grid, "ber 100.00");
        Equal("5", Ids(grid));
        DataGridFilter.SetSearchText(grid, "\"bon app\"");
        Equal("2", Ids(grid));
        DataGridFilter.SetSearchText(grid, "2026-03-31");
        Equal("2", Ids(grid), "as shown");
        grid.Columns[2].Visibility = Visibility.Collapsed;
        DataGridFilter.SetSearchText(grid, "berlin");
        Equal("", Ids(grid), "hidden columns are not searched");
        DataGridFilter.SetSearchText(grid, "");
        Equal("1,2,3,4,5", Ids(grid));
    }

    [Test]
    public void KeepsTheApplicationsFilter()
    {
        ObservableCollection<Order> orders = Orders();
        ICollectionView view = CollectionViewSource.GetDefaultView(orders);
        Predicate<object> own = o => ((Order)o).Id != 1;
        view.Filter = own;
        DataGrid grid = Grid(orders);
        DataGridFilter.GetFilters(grid).Set("Place.City", "ber");
        Equal("3", Ids(grid));
        view.Filter = o => ((Order)o).Id != 3;
        Equal("1,2,4,5", Ids(grid), "the application's filter replaced ours");
        DataGridFilter.GetFilters(grid).Set("Place.City", "be");
        Equal("1", Ids(grid));
        view.Filter = own;
        DataGridFilter.GetFilters(grid).Set("Place.City", "b");
        DataGridFilter.GetFilters(grid).Clear();
        True(view.Filter == own, "given back");
    }

    [Test]
    public void NewSource_KeepsTheFilters()
    {
        ObservableCollection<Order> first = Orders(), second = Orders();
        second.RemoveAt(0);
        DataGrid grid = Grid(first);
        DataGridFilter.GetFilters(grid).Set("Place.City", "ber");
        grid.ItemsSource = second;
        Equal("3", Ids(grid));
        True(CollectionViewSource.GetDefaultView(first).Filter is null, "the old source is not filtered");
        second.Add(new Order { Id = 9, Place = new() { City = "Bergen" } });
        second.Add(new Order { Id = 10, Place = new() { City = "Oslo" } });
        Equal("3,9", Ids(grid), "new rows are filtered");
        grid.ItemsSource = null;
        Equal("", Ids(grid));
    }

    [Test]
    public void ClosedWindow_LeavesTheDataUnfilteredForTheNextOne()
    {
        ObservableCollection<Order> orders = Orders();
        DataGrid grid = Grid(orders);
        HostGrid(grid, 700, 300);
        DataGridFilter.GetFilters(grid).Set("Id", "3");
        CloseWindows();
        DataGrid next = Grid(orders);
        HostGrid(next, 700, 300);
        Equal("1,2,3,4,5", Ids(next));
    }

    [Test]
    public void ClosedWindows_AreCollected()
    {
        // The data lives longer than the windows, and its view keeps the filter.
        ObservableCollection<Order> orders = Orders();
        List<WeakReference> grids = [.. Enumerable.Range(0, 5).Select(_ => Use(orders))];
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
        WeakReference Use(ObservableCollection<Order> data)
        {
            DataGrid used = Grid(data, row: true);
            HostGrid(used, 700, 300);
            True(DataGridFilter.OpenMenu(used, used.Columns[2]));
            DoEvents(50);
            DataGridFilter.GetFilters(used).Set("Id", ">2");
            // With the menu still open, which closes with its window (the harness would destroy its window at once).
            Window.GetWindow(used).Close();
            DoEvents();
            CloseWindows();
            return new WeakReference(used);
        }
    }

    private static DataTable Table()
    {
        var table = new DataTable("Orders");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Customer", typeof(string));
        table.Columns.Add("Unit price", typeof(decimal));
        table.Columns.Add("Date", typeof(DateTime));
        table.Columns.Add("Paid", typeof(bool));
        table.Rows.Add(1, "O'Hara [x]", 12.348m, new DateTime(2026, 3, 1, 14, 0, 0), true);
        table.Rows.Add(2, "50% off", 100m, new DateTime(2026, 3, 31), false);
        table.Rows.Add(3, "Genève", 1250.5m, new DateTime(2025, 12, 24), true);
        table.Rows.Add(4, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value);
        return table;
    }

    [Test]
    public void DataTables()
    {
        DataTable table = Table();
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Columns.Add(new DataGridTextColumn { Header = "Id", Binding = new Binding("Id") });
        grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new Binding("Customer") });
        grid.Columns.Add(new DataGridTextColumn { Header = "Price", Binding = new Binding("[Unit price]") { StringFormat = "N2" } });
        grid.Columns.Add(new DataGridTextColumn { Header = "Date", Binding = new Binding("Date") });
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Paid", Binding = new Binding("Paid") });
        DataGridFilter.SetIsEnabled(grid, true);
        grid.ItemsSource = table.DefaultView;
        HostGrid(grid, 700, 300);

        Equal("1", Rows("Customer", "o'h"));
        Equal("1", Rows("Customer", "[x"));
        Equal("2", Rows("Customer", "%"));
        Equal("1,3,4", Rows("Customer", "!50%"));
        Equal("4", Rows("Customer", "="));
        Equal("1,2,3", Rows("Customer", "<>"));
        Equal("2", Rows("Customer", "50*f"));
        Equal("2,3", Rows("Unit price", ">=100"));
        Equal("1", Rows("Unit price", "1..50"));
        Equal("1", Rows("Date", "2026-03-01"));
        Equal("1,2", Rows("Date", "2026"));
        Equal("1,3", Rows("Paid", "=True"));
        Equal("2,3", Rows("Id", "", 2, 3L));
        Equal("1,4", Rows("Date", "", new DateTime(2026, 3, 1), null));
        Equal("1,2,3,4", Rows("Id", ""));
        Equal("", table.DefaultView.RowFilter);

        table.DefaultView.RowFilter = "Id > 1";
        Equal("3", Rows("Paid", "=True"));
        Equal("Id > 1", table.DefaultView.RowFilter, "the application's own filter is given back");
        table.DefaultView.RowFilter = "";
        Equal("1,3", Rows("Paid", "=True"));
        DataGridFilter.GetFilters(grid).Set("Id", ">1");
        table.DefaultView.RowFilter = "Id < 4";
        Equal("1,2,3", Shown(), "the application's filter replaced ours");
        DataGridFilter.GetFilters(grid).Set("Id", ">2");
        Equal("3", Shown());
        DataGridFilter.GetFilters(grid).Clear();
        Equal("1,2,3", Shown());
        table.DefaultView.RowFilter = "";
        DataGridFilter.SetSearchText(grid, "1,250");
        Equal("3", Shown());
        DataGridFilter.SetSearchText(grid, "off 100");
        Equal("2", Shown());
        DataGridFilter.SetSearchText(grid, "");

        string Rows(string member, string condition, params object[] values)
        {
            DataGridFilter.GetFilters(grid).Set(member, condition, values.Length == 0 ? null : values);
            string ids = Shown();
            DataGridFilter.GetFilters(grid).Clear();
            return ids;
        }

        string Shown() => string.Join(",", grid.Items.OfType<DataRowView>().Select(r => r["Id"]));
    }

    [Test]
    public void FilterMenu_ChoosesValues()
    {
        DataGrid grid = Grid(Orders());
        HeadlessWindow window = HostGrid(grid, 800, 500);
        DataGridFilter.GetFilters(grid).Set("Total", ">0");
        DoEvents();
        Point button = CenterOf(Named(grid, "Filter City"));
        window.Click(button.X, button.Y);
        DoEvents(100);
        Border menu = Menu(grid);
        True(menu is not null, "the menu opened");
        True(grid.Columns[2].SortDirection is null, "the click did not sort");
        ListBox list = Find<ListBox>(menu);
        Equal("Berlin,Bern,Genève,Luleå", string.Join(",", list.Items.OfType<FilterValue>().Select(v => v.Text)), "without the city of the row that Total hides");
        True(list.Items.OfType<FilterValue>().All(v => v.Count == 1 && v.IsChecked), "all checked");

        // Real clicks: "Select all" off, then the line of Bern.
        HeadlessWindow popup = Windowing.Windows.Last();
        Click(popup, Find<CheckBox>(menu, c => c.Content as string == "Select all"));
        True(list.Items.OfType<FilterValue>().All(v => !v.IsChecked), "none checked");
        Click(popup, Find<CheckBox>(list, c => c.Content as string == "Bern"));
        Click(popup, Find<Button>(menu, b => b.Content as string == "OK"));
        True(Menu(grid) is null, "closed");
        Equal("3", Ids(grid));
        Equal(1, DataGridFilter.GetFilters(grid)["Place.City"].Values.Count);

        // Open again: the state is there, Clear takes the filter away.
        True(DataGridFilter.OpenMenu(grid, grid.Columns[2]));
        DoEvents(100);
        menu = Menu(grid);
        Equal("Bern", string.Join(",", Find<ListBox>(menu).Items.OfType<FilterValue>().Where(v => v.IsChecked).Select(v => v.Text)));
        Click(Windowing.Windows.Last(), Find<Button>(menu, b => b.Content as string == "Clear filter"));
        Equal("1,2,3,5", Ids(grid));
    }

    private static void Click(HeadlessWindow window, FrameworkElement element)
    {
        Point p = CenterOf(element);
        window.Click(p.X, p.Y);
        DoEvents(50);
    }

    [Test]
    public void FilterMenu_WithTheKeyboard()
    {
        var orders = new ObservableCollection<Order>(Enumerable.Range(1, 40).Select(i => new Order { Id = i, Customer = "Customer " + i, Place = new() { City = "City " + (i % 20) } }));
        DataGrid grid = Grid(orders);
        HeadlessWindow window = HostGrid(grid, 800, 500);
        grid.CurrentCell = new DataGridCellInfo(orders[0], grid.Columns[2]);
        grid.Focus();
        DoEvents();
        window.Key('L', KeyModifiers.Control | KeyModifiers.Shift);
        DoEvents(100);
        Border menu = Menu(grid);
        True(menu is not null, "Ctrl+Shift+L opens the menu of the current column");
        True(Keyboard.FocusedElement is TextBox, $"the search has the focus: {Keyboard.FocusedElement}");
        HeadlessWindow popup = Windowing.Windows.Last();
        popup.Type("city 7");
        popup.Key(VK_RETURN);
        DoEvents(50);
        True(Menu(grid) is null, "Enter accepts");
        Equal("7,27", Ids(grid), "what was searched for");
        True(Keyboard.FocusedElement is Button, $"the focus is back at the header: {Keyboard.FocusedElement}");

        // Down goes to the list, Space unchecks, Escape leaves everything as it was.
        True(DataGridFilter.OpenMenu(grid, grid.Columns[2]));
        DoEvents(100);
        popup = Windowing.Windows.Last();
        popup.Key(VK_DOWN);
        popup.Key(VK_DOWN);
        popup.Key(VK_SPACE);
        DoEvents(50);
        var line = (Keyboard.FocusedElement as ListBoxItem)?.DataContext as FilterValue;
        True(line is not null, $"in the list: {Keyboard.FocusedElement}");
        Equal("City 1", line.Text);
        True(line.IsChecked, "Space checked it");
        popup.Key(VK_ESCAPE);
        DoEvents(50);
        True(Menu(grid) is null, "Escape closes");
        Equal("7,27", Ids(grid));
    }

    [Test]
    public void FilterMenu_Conditions()
    {
        DataGrid grid = Grid(Orders());
        HostGrid(grid, 800, 500);
        DataGridFilter.GetFilters(grid).Set("Total", "10..100");
        True(DataGridFilter.OpenMenu(grid, grid.Columns[3]));
        DoEvents(100);
        Border menu = Menu(grid);
        ComboBox operators = Find<ComboBox>(menu);
        Equal("is between", operators.SelectedItem.ToString());
        List<TextBox> boxes = FindAll<TextBox>(menu).Where(b => b.IsVisible).ToList();
        Equal("10|100", string.Join("|", boxes.Select(b => b.Text)));
        operators.SelectedIndex = operators.Items.Cast<object>().ToList().FindIndex(o => o.ToString() == "is greater than");
        boxes[0].Text = "50";
        DoEvents(50);
        False(boxes[1].IsVisible, "one operand");
        Click(Windowing.Windows.Last(), Find<Button>(menu, b => b.Content as string == "OK"));
        Equal(">50", DataGridFilter.GetFilters(grid)["Total"].Condition);
        Equal("2,3,5", Ids(grid));
    }

    [Test]
    public void FilterRow_Types()
    {
        DataGrid grid = Grid(Orders(), menus: false, row: true);
        HeadlessWindow window = HostGrid(grid, 800, 400);
        var box = (TextBox)Named(grid, "Filter City");
        True(box.ActualWidth > 80, $"as wide as the column: {box.ActualWidth}");
        Click(window, box);
        window.Type("ber");
        Equal("1,2,3,4,5", Ids(grid), "not at every letter");
        DoEvents(400);
        Equal("1,3", Ids(grid));
        True(grid.Columns[2].SortDirection is null, "the click did not sort");
        True(box.IsKeyboardFocused, "still typing");

        window.Key(VK_TAB);
        DoEvents();
        True(ReferenceEquals(Keyboard.FocusedElement, Named(grid, "Filter Total")), $"Tab: {Keyboard.FocusedElement}");
        window.Type(">100");
        window.Key(VK_RETURN);
        DoEvents();
        Equal("3", Ids(grid), "Enter filters at once");
        window.Key(VK_ESCAPE);
        DoEvents();
        Equal("1,3", Ids(grid), "Escape clears the box");
        window.Key(VK_DOWN);
        DoEvents();
        True(Keyboard.FocusedElement is DataGridCell, $"Down goes to the cells: {Keyboard.FocusedElement}");

        var paid = (CheckBox)Named(grid, "Filter Paid");
        DataGridFilter.GetFilters(grid).Clear();
        True(((TextBox)Named(grid, "Filter City")).Text.Length == 0, "the box follows the filters");
        Click(window, paid);
        Equal("1,3", Ids(grid));
        Click(window, paid);
        Equal("2,4,5", Ids(grid));
        Click(window, paid);
        Equal("1,2,3,4,5", Ids(grid));
    }

    [Test]
    public void Headers_KeepTheirTemplatesAndComeBack()
    {
        ObservableCollection<Order> orders = Orders();
        DataGrid grid = Grid(orders, menus: false);
        DataTemplate mine = FuncDataTemplate.Create(o => new TextBlock { Text = "* " + o });
        grid.Columns[1].HeaderTemplate = mine;
        grid.Columns[2].HeaderStyle = new Style(typeof(DataGridColumnHeader)) { Setters = { new Setter(ContentControl.ContentTemplateProperty, mine) } };
        grid.Columns[0].HeaderStyle = new Style(typeof(DataGridColumnHeader)) { Setters = { new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right) } };
        grid.Columns.Add(new DataGridTextColumn { Header = "Trend", Binding = new Binding("Trend") });
        grid.Columns.Add(new DataGridTemplateColumn { Header = "Template" });
        HostGrid(grid, 1000, 300);
        DataGridColumnHeader id = FindAll<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns[0]);

        DataGridFilter.SetIsEnabled(grid, true);
        DoEvents();
        True(Find<TextBlock>(grid, t => t.Text == "* Customer") is not null && Find<TextBlock>(grid, t => t.Text == "* City") is not null, "templates");
        True(Named(grid, "Filter Trend") is null && Named(grid, "Filter Template") is null, "a list and a template have no value to filter");
        TextBlock text = Find<TextBlock>(id, t => t.Text == "Id");
        FrameworkElement button = Named(id, "Filter Id");
        True(PointIn(text, new Point(text.ActualWidth, 0)).X <= PointIn(button, default).X, "the button is at the end");
        True(PointIn(button, default).X - PointIn(text, new Point(text.ActualWidth, 0)).X < 10, "the text stays at the right");

        DataGridFilter.SetIsEnabled(grid, false);
        DoEvents();
        True(ReferenceEquals(mine, grid.Columns[1].HeaderTemplate) && grid.Columns[0].ReadLocalValue(DataGridColumn.HeaderTemplateProperty) == DependencyProperty.UnsetValue, "as before");
        Equal(HorizontalAlignment.Right, id.HorizontalContentAlignment);
        True(Named(grid, "Filter Id") is null, "no buttons");
    }

    [Test]
    public void GeneratedColumnsAndMovedColumns()
    {
        var grid = new DataGrid { ItemsSource = PlainDataGridTests.Rows(20) };
        DataGridFilter.SetIsEnabled(grid, true);
        DataGridFilter.GetFilters(grid).Set("City", "Berlin");
        HostGrid(grid, 700, 300);
        True(grid.Items.OfType<PlainDataGridTests.Row>().All(r => r.City == "Berlin"), "filters before the columns");
        grid.Columns[2].DisplayIndex = 0;
        DoEvents();
        DataGridColumnHeader first = FindAll<DataGridColumnHeader>(grid).Where(h => h.Column is not null).OrderBy(h => PointIn(h, default).X).First();
        True(Named(first, "Filter City") is not null, "the button moved with its column");
        Equal("Berlin", AutomationProperties.GetItemStatus(Named(first, "Filter City")));
    }

    [Test]
    public void EditedRow_IsCommittedFirst()
    {
        ObservableCollection<Order> orders = Orders();
        DataGrid grid = Grid(orders);
        HostGrid(grid, 800, 300);
        grid.CurrentCell = new DataGridCellInfo(orders[1], grid.Columns[1]);
        grid.Focus();
        True(grid.BeginEdit(), "editing");
        DoEvents();
        Find<TextBox>(grid).Text = "Changed";
        DataGridFilter.GetFilters(grid).Set("Customer", "chan");
        Equal("Changed", orders[1].Customer);
        Equal("2", Ids(grid));
    }

    [Test]
    public void ComboBoxColumn_FiltersTheTextsShown()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Name",
            SelectedValueBinding = new Binding("Id"),
            SelectedValuePath = "Key",
            DisplayMemberPath = "Value",
            ItemsSource = new Dictionary<int, string> { [1] = "One", [2] = "Two", [3] = "Three", [4] = "Four", [5] = "Five" },
        });
        grid.ItemsSource = Orders();
        DataGridFilter.SetSearchText(grid, "t");
        Equal("2,3", Ids(grid));
        DataGridFilter.SetSearchText(grid, "");
        Equal("4,5", With(grid, "Id", "f*"));
    }

    [Test]
    public void SourceThatCannotBeFiltered_HasNoButtons()
    {
        DataGrid grid = Grid(new BindingList<Order>(Orders()), row: true);
        HostGrid(grid, 800, 300);
        True(Named(grid, "Filter City") is null, "no buttons");
        DataGridFilter.SetSearchText(grid, "berlin");
        Equal("1,2,3,4,5", Ids(grid));
        False(DataGridFilter.OpenMenu(grid, grid.Columns[1]));
    }

    [Test]
    public void Automation_NamesTheParts()
    {
        DataGrid grid = Grid(Orders(), row: true);
        HostGrid(grid, 800, 300);
        DataGridFilter.GetFilters(grid).Set("Place.City", "ber");
        DoEvents();
        var found = new List<string>();
        Walk(UIElementAutomationPeer.CreatePeerForElement(grid));
        True(found.Contains("Button:Filter City:ber"), string.Join("; ", found));
        True(found.Contains("Edit:Filter City:"), string.Join("; ", found));
        True(found.Contains("CheckBox:Filter Paid:"), string.Join("; ", found));

        void Walk(AutomationPeer peer)
        {
            if (peer.GetName()?.StartsWith("Filter ", StringComparison.Ordinal) == true)
            {
                found.Add($"{peer.GetAutomationControlType()}:{peer.GetName()}:{peer.GetItemStatus()}");
            }

            foreach (AutomationPeer child in peer.GetChildren() ?? [])
            {
                Walk(child);
            }
        }
    }

    [Test]
    public void HundredThousandRows()
    {
        string[] cities = ["Berlin", "Genève", "Seattle", "Oslo", "Lima"];
        var orders = new ObservableCollection<Order>(Enumerable.Range(0, 100_000).Select(i =>
            new Order { Id = i, Customer = "Customer " + i, Place = new() { City = cities[i % 5] }, Total = i * 0.37m, Date = new DateTime(2020, 1, 1).AddHours(i), Paid = i % 2 == 0 }));
        DataGrid grid = Grid(orders);
        HostGrid(grid, 900, 500);
        DataGridColumnFilterCollection filters = DataGridFilter.GetFilters(grid);
        filters.Set("Id", ">1");
        DataGridFilter.Clear(grid);
        DoEvents();

        Measure("condition on text", 500, () => filters.Set("Customer", "99"));
        Measure("condition on numbers", 500, () => filters.Set("Total", ">=20000"));
        filters.Clear();
        Measure("one value of five", 500, () => filters.Set("Place.City", "", ["Oslo"]));
        Equal(20_000, grid.Items.Count);
        filters.Clear();
        Measure("search in seven columns", 1500, () => DataGridFilter.SetSearchText(grid, "berlin 99"));
        DataGridFilter.Clear(grid);
        Measure("menu with 5 values", 700, () => DataGridFilter.OpenMenu(grid, grid.Columns[2]));
        Measure("menu with 100,000 values", 1500, () => DataGridFilter.OpenMenu(grid, grid.Columns[1]));
        DoEvents(100);
        Equal(100_000, Find<ListBox>(Menu(grid)).Items.Count);
        Windowing.Windows.Last().Key(VK_ESCAPE);
        DoEvents();

        void Measure(string what, double limit, Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            action();
            long work = watch.ElapsedMilliseconds;
            grid.UpdateLayout();
            Console.WriteLine($"  100,000 rows, {what}: {work} ms, with layout {watch.ElapsedMilliseconds} ms");
            True(work < Budget(limit), $"{what}: {work} ms");
        }
    }

    /// <summary>The filter row and the menu in every theme, light and dark, one of them at 150% and one right to left.</summary>
    [Test]
    public void Automation_FiltersAndReads()
    {
        True(!((IAutomationActions)new DataGrid()).GetActions().Any(a => a.Name == "filter"), "a grid without filters has no filter actions");

        DataGrid grid = Grid(Orders(), row: true);
        Host(grid, 800, 400);
        var actions = (IAutomationActions)grid;
        int all = grid.Items.Count;
        object Act(string action, params (string Name, object Value)[] arguments) => actions.Invoke(action, arguments.ToDictionary(a => a.Name, a => a.Value));

        // A click on the middle of the header would be one into the filter box.
        Act("sort", ("column", "Total"), ("direction", "descending"));
        Equal(ListSortDirection.Descending, grid.Columns.First(c => (string)c.Header == "Total").SortDirection);

        var values = (object[])Act("filter_values", ("column", "City"));
        string first = (string)((Dictionary<string, object>)values[0])["value"];
        int count = (int)((Dictionary<string, object>)values[0])["count"];
        var result = (Dictionary<string, object>)Act("filter", ("column", "City"), ("values", new object[] { first }));
        Equal(count, result["rows"]);
        Equal(count, grid.Items.Count);

        Act("filter", ("column", "Id"), ("condition", ">0"));
        IDictionary<string, object> details = (IDictionary<string, object>)((IAutomationData)grid).GetData(0, 10).Details;
        Equal(2, ((object[])details["filters"]).Length);
        Act("clear_filter", ("column", "City"));
        Equal(1, DataGridFilter.GetFilters(grid).Count);
        Act("search", ("text", "no such text"));
        Equal(0, grid.Items.Count);
        Act("clear_filter");
        Equal(all, grid.Items.Count);
        string error = null;
        try
        {
            Act("filter", ("column", "City"), ("values", new object[] { "Nowhere" }));
        }
        catch (AutomationException ex)
        {
            error = ex.Message;
        }

        True(error?.Contains("Nowhere") == true, "a value the column does not have is an error");

        Act("open_filter", ("column", "City"));
        DoEvents();
        True(Menu(grid) is not null, "a real click opened the menu");
    }

    [Test]
    public void HeaderHeight_MakesRoomAndComesBack()
    {
        DataGrid grid = Grid(Orders());
        grid.ColumnHeaderHeight = 30;
        Host(grid, 800, 400);
        Equal(30.0, FindAll<DataGridColumnHeader>(grid).First(h => h.Column is not null).ActualHeight);
        DataGridFilter.SetShowFilterRow(grid, true);
        DoEvents();
        DataGridColumnHeader header = FindAll<DataGridColumnHeader>(grid).First(h => h.Column is not null);
        True(header.ActualHeight >= 45, $"room for the filter boxes: {header.ActualHeight}");
        DataGridFilter.SetShowFilterRow(grid, false);
        DoEvents();
        Equal(30.0, FindAll<DataGridColumnHeader>(grid).First(h => h.Column is not null).ActualHeight);
    }

    [Test]
    public void ThemeChange_KeepsTheHeaders()
    {
        DataGrid grid = Grid(Orders(), row: true);
        var right = new Style(typeof(DataGridColumnHeader));
        right.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        grid.Columns[3].HeaderStyle = right;
        var window = new Window { Width = 800, Height = 400, Content = grid, ThemeMode = ThemeMode.Light };
        window.Show();
        DoEvents();
        foreach (string theme in new[] { "Light", "Bootstrap.Light", "None", "Breeze.Dark", "Light" })
        {
            window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
            DoEvents(100);
            DataGridColumnHeader header = FindAll<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns[3]);
            var title = Find<TextBlock>(header, t => t.Text == "Total");
            var box = Find<TextBox>(header, t => t.IsVisible);
            Equal(HorizontalAlignment.Right, ((FrameworkElement)VisualTreeHelper.GetParent(title)).HorizontalAlignment, theme);
            double bottom = box.TransformToAncestor(header).Transform(new Point(0, box.ActualHeight)).Y;
            True(bottom <= header.ActualHeight, $"{theme}: the box ends at {bottom} in a header of {header.ActualHeight}");
            double text = title.TransformToAncestor(header).Transform(new Point(0, title.ActualHeight)).Y;
            True(text <= bottom - box.ActualHeight + 1 && text > 5, $"{theme}: the text ends at {text}, above the box");
        }

        window.Close();
        DoEvents();
    }

    [Test]
    public void Snapshots()
    {
        foreach (string theme in new[] { "None", "Light", "Dark", "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Breeze.Dark", "Neumorphic.Light", "Neumorphic.Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark" })
        {
            double scale = Windowing.Scale;
            try
            {
                Windowing.Scale = theme == "Dark" ? 1.5 : 1;
                Snapshot(theme);
            }
            finally
            {
                Windowing.Scale = scale;
            }
        }
    }

    private void Snapshot(string theme)
    {
        string[] cities = ["Berlin", "Bern", "Genève", "Lima", "London", "Luleå", "Madrid", "Oslo", "Seattle", "Torino", "Warszawa"];
        var orders = new ObservableCollection<Order>(Enumerable.Range(0, 200).Select(i => new Order
        {
            Id = 11000 + i, Customer = "Customer " + (i % 17), Place = i % 23 == 0 ? null : new() { City = cities[i * 7 % 11] }, Total = i * 13.37m % 900,
            Date = new DateTime(2026, 1, 1).AddDays(i), Paid = i % 3 == 0, Status = (Status)(i % 3),
        }));
        DataGrid grid = Grid(orders, row: true);
        grid.Margin = new Thickness(12);
        grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        foreach (DataGridColumn column in grid.Columns)
        {
            column.Width = new DataGridLength(column.Width.Value * 1.15);
        }

        var window = new Window { Width = 960, Height = 560, WindowStyle = WindowStyle.None, Content = grid, FlowDirection = theme == "Breeze.Light" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
        window.Show();
        DataGridFilter.GetFilters(grid).Set("Total", ">=100");
        HeadlessWindow main = Windowing.Windows.Last();
        WaitForFrame(main, 0);
        DoEvents(200);
        True(DataGridFilter.OpenMenu(grid, grid.Columns[2]));
        DoEvents(400);
        Border menu = Menu(grid);
        True(menu is not null, $"{theme}: the menu opened");
        FindAll<ListBox>(menu)[0].Items.OfType<FilterValue>().ElementAt(1).IsChecked = false;
        DoEvents(100);
        HeadlessWindow popup = Windowing.Windows.Last();
        (byte[] pixels, int width, int height) = main.GetFrame().Value;
        (byte[] over, int w, int h) = popup.GetFrame().Value;
        Compose((byte[])pixels.Clone(), width, height, over, w, h, popup.ScreenPosition.X - main.ScreenPosition.X, popup.ScreenPosition.Y - main.ScreenPosition.Y, theme);
        window.Close();
        DoEvents();
    }

    private static void Compose(byte[] pixels, int width, int height, byte[] over, int w, int h, int left, int top, string name)
    {
        for (int y = Math.Max(0, -top); y < Math.Min(h, height - top); y++)
        {
            for (int x = Math.Max(0, -left); x < Math.Min(w, width - left); x++)
            {
                int s = ((y * w) + x) * 4, d = (((y + top) * width) + x + left) * 4;
                int rest = 255 - over[s + 3];
                for (int c = 0; c < 4; c++)
                {
                    pixels[d + c] = (byte)Math.Min(255, over[s + c] + (pixels[d + c] * rest / 255));
                }
            }
        }

        string path = Path.Combine(SnapshotDirectory, "Grid", $"DataGridFilter.{name}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Png.Write(path, pixels, width, height);
    }
}
