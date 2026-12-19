// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The modern DataGrid columns: subtitle, chip, avatar, meter, sparkline and actions (WpfNt.Modern/DataGridViewColumns),
/// translated from the WinForms port's tests, plus the gallery snapshot and row virtualization.
/// </summary>
public sealed class DataGridViewColumnsTests : GridTest
{
    private const int VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_DELETE = 0x2E, VK_DOWN = 0x28;

    public DataGridViewColumnsTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
    }

    public sealed class Order : INotifyPropertyChanged
    {
        private string _status = "";
        private ChipTone _statusTone;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Number { get; set; } = "";
        public string Customer { get; set; } = "";
        public string City { get; set; } = "";

        public string Status
        {
            get => _status;
            set => Set(ref _status, value);
        }

        public ChipTone StatusTone
        {
            get => _statusTone;
            set => Set(ref _statusTone, value);
        }

        public double Share { get; set; }
        public string ShareText { get; set; } = "";
        public double[] Trend { get; set; } = [];

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    private static List<Order> Orders() =>
    [
        new() { Number = "#11077", Customer = "Rattlesnake Canyon Grocery", City = "Albuquerque", Status = "Open", StatusTone = ChipTone.Primary, Share = 15.3, ShareText = "15.3%", Trend = [1, 4, 2, 6, 3, 8] },
        new() { Number = "#11076", Customer = "Bon app'", City = "Marseille", Status = "Shipped", StatusTone = ChipTone.Success, Share = 7.6, ShareText = "7.6%", Trend = [5, 3, 4, 2, 6, 1] },
        new() { Number = "#11075", Customer = "Richter Supermarkt", City = "Genève", Status = "Overdue", StatusTone = ChipTone.Danger, Share = 30, ShareText = "30%", Trend = [2, 2, 3, 3, 4, 4] },
    ];

    private sealed class Grid
    {
        public DataGrid View;
        public HeadlessWindow Window;
        public DataGridViewSubtitleColumn Subtitle;
        public DataGridViewAvatarColumn Avatar;
        public DataGridViewChipColumn Chip;
        public DataGridViewMeterColumn Meter;
        public DataGridViewSparklineColumn Sparkline;
        public DataGridViewActionsColumn Actions;
        public IList<Order> Rows;
    }

    /// <summary>A DataGrid with a light look (horizontal lines, no row headers, light selection).</summary>
    internal static DataGrid StyledGrid(bool dark, double rowHeight)
    {
        Color line = dark ? Hex("#2E3340") : Hex("#E9EDF5");
        Color header = dark ? Hex("#252935") : Hex("#F5F7FB");
        Color text = dark ? Hex("#E6E9F0") : Hex("#14213A");
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserAddRows = false,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = new SolidColorBrush(line),
            RowHeight = rowHeight,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            Background = new SolidColorBrush(dark ? ModernTest.DarkBackground : Colors.White),
            RowBackground = Brushes.Transparent,
            Foreground = new SolidColorBrush(text),
            BorderBrush = new SolidColorBrush(dark ? Hex("#3A3F4E") : Hex("#DFE4EF")),
            BorderThickness = new Thickness(1),
        };

        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(header)));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(text)));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 12, 12, 12)));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(dark ? Hex("#3A3F4E") : Hex("#DFE4EF"))));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        grid.ColumnHeaderStyle = headerStyle;

        var cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cellStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(dark ? Hex("#2A2F45") : Hex("#F1F3FF"))));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(text)));
        cellStyle.Triggers.Add(selected);
        grid.CellStyle = cellStyle;
        return grid;
    }

    private static object Header(string text, string detail, bool dark) => new StackPanel
    {
        Children =
        {
            new TextBlock { Text = text },
            new TextBlock { Text = detail, FontSize = 11, FontWeight = FontWeights.Normal, Margin = new Thickness(0, 5, 0, 0), Foreground = new SolidColorBrush(dark ? Hex("#9AA4B5") : Hex("#73829A")) },
        },
    };

    private Grid Create(Action<Grid> configure = null, bool dark = false, int rows = 0)
    {
        DataGrid view = StyledGrid(dark, 52);
        var grid = new Grid
        {
            View = view,
            Subtitle = new() { Header = "Number", Name = "Number", DataPropertyName = "Number", SubtitleMember = "City", Width = 120 },
            Avatar = new() { Header = "Customer", Name = "Customer", DataPropertyName = "Customer", SubTextMember = "City", Width = 220 },
            Chip = new() { Header = "Status", Name = "Status", DataPropertyName = "Status", ToneMember = "StatusTone", ShowDot = true, Width = 120 },
            Meter = new() { Header = "Share", Name = "Share", DataPropertyName = "Share", TextMember = "ShareText", Maximum = 30, Width = 130 },
            Sparkline = new() { Header = "Trend", Name = "Trend", DataPropertyName = "Trend", ChartType = SparklineChartType.Area, Width = 130 },
            Actions = new() { Header = "Actions", Name = "Actions", Width = new DataGridLength(1, DataGridLengthUnitType.Star) },
            Rows = rows == 0 ? Orders() : new ObservableCollection<Order>(Enumerable.Range(0, rows).Select(i => Orders()[i % 3]).Select((o, i) => new Order { Number = "#" + (10000 + i), Customer = o.Customer, City = o.City, Status = o.Status, StatusTone = o.StatusTone, Share = o.Share, ShareText = o.ShareText, Trend = o.Trend })),
        };

        grid.Actions.Actions.Add(new CardAction { Name = "view", Text = "View" });
        grid.Actions.Actions.Add(new CardAction { Name = "ship", Text = "Ship", Primary = true });
        foreach (DataGridColumn column in new DataGridColumn[] { grid.Subtitle, grid.Avatar, grid.Chip, grid.Meter, grid.Sparkline, grid.Actions })
        {
            view.Columns.Add(column);
        }

        configure?.Invoke(grid);
        view.ItemsSource = grid.Rows;
        grid.Window = HostGrid(view, 900, 220, dark);
        return grid;
    }

    /// <summary>The cell element of a column and row (the row must be realized).</summary>
    private static DataGridViewVisualCell Cell(Grid grid, DataGridColumn column, int row)
    {
        var container = (DataGridRow)grid.View.ItemContainerGenerator.ContainerFromIndex(row);
        True(container is not null, $"row {row} realized");
        var element = column.GetCellContent(container) as DataGridViewVisualCell;
        True(element is not null, "visual cell");
        return element;
    }

    private static Rect CellRect(Grid grid, DataGridColumn column, int row) => BoundsOf(Cell(grid, column, row));

    /// <summary>A point of a cell element (cell coordinates) in window coordinates.</summary>
    private static Point At(Grid grid, DataGridColumn column, int row, double x, double y) => PointIn(Cell(grid, column, row), new Point(x, y));

    private static void Click(Grid grid, Point p)
    {
        grid.Window.Click(p.X, p.Y);
        DoEvents();
    }

    /// <summary>The x positions of a cell where the hit test returns a part, at mid height.</summary>
    private static object[] Parts(DataGridViewVisualCell cell) =>
        Enumerable.Range(0, (int)cell.ActualWidth).Select(x => cell.PartAt(new Point(x + 0.5, cell.ActualHeight / 2))).ToArray();

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void Columns_Paint_TheirParts()
    {
        Grid grid = Create();
        Snapshot(grid.Window, "Grid", "DataGridViewColumns.parts");

        // Chips: soft backgrounds of the row tones (primary, success, danger).
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 0), Hex("#EEEDFF"), 6) > 40, "soft primary chip");
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 1), Hex("#E0F5EB"), 6) > 40, "soft success chip");
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 2), Hex("#FFE6EA"), 6) > 40, "soft danger chip");

        // Meter: the track and a primary fill proportional to the value (15.3 / 30 ≈ half of the track).
        Rect meter = CellRect(grid, grid.Meter, 0);
        int fill = CountNear(grid.Window, meter, Hex("#4F46E5"), 10);
        int track = CountNear(grid.Window, meter, Hex("#E3E7EF"), 4);
        True(fill > 100 && track > 100, $"meter fill {fill}, track {track}");
        True(CountNear(grid.Window, CellRect(grid, grid.Meter, 2), Hex("#4F46E5"), 10) > fill * 1.6, "a full meter has a longer fill");

        // Sparkline: an area chart in the primary color.
        True(CountNear(grid.Window, CellRect(grid, grid.Sparkline, 0), Hex("#4F46E5"), 40) > 40, "sparkline line");

        // Avatar: the auto color circle of the initials.
        Rect avatar = CellRect(grid, grid.Avatar, 0);
        avatar.Width = 50;
        (_, int color) = DataGridViewAvatarColumn.Portrait("Rattlesnake Canyon Grocery");
        string[] backs = ["#DCE3FF", "#D6F3EF", "#FFF0D9", "#F6DEF1", "#E8ECF4"];
        True(CountNear(grid.Window, avatar, Hex(backs[color]), 4) > 200, "avatar circle");

        // Actions: the primary "Ship" button is filled with the primary color.
        True(CountNear(grid.Window, CellRect(grid, grid.Actions, 0), Hex("#4F46E5"), 10) > 300, "primary action button");
    }

    [Test]
    public void Columns_Paint_InDark()
    {
        Grid grid = Create(dark: true);
        Snapshot(grid.Window, "Grid", "DataGridViewColumns.parts.dark");
        True(CountNear(grid.Window, CellRect(grid, grid.Meter, 2), Hex("#8B85FF"), 12) > 100, "dark primary meter");
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 1), Hex("#163D2D"), 6) > 40, "dark soft success chip");
    }

    [Test]
    public void Palette_Resources_Restyle_Cells()
    {
        Grid grid = Create(g => g.View.Resources["DataGridViewVisualCell.SoftSuccess"] = Hex("#00FF00"));
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 1), Hex("#00FF00"), 4) > 40, "resource color");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Interaction
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void ChipColumn_Click_And_Close()
    {
        List<(string Kind, object Item)> events = [];
        Grid grid = Create(g =>
        {
            g.Chip.Closable = true;
            g.Chip.ChipClick += (s, e) => events.Add(("click", e.DataBoundItem));
            g.Chip.ChipClosed += (s, e) => events.Add(("close", e.DataBoundItem));
        });

        DataGridViewVisualCell cell = Cell(grid, grid.Chip, 1);
        double mid = cell.ActualHeight / 2;

        // The chip is left aligned and vertically centered: its start is the dot.
        Click(grid, At(grid, grid.Chip, 1, 8 + 12, mid));
        Equal(1, events.Count);
        Equal(("click", (object)grid.Rows[1]), events[0]);
        True(ReferenceEquals(grid.View.SelectedItem, grid.Rows[1]), "the click also selects the row");

        // The close button is the last part of the chip; find it by hit testing along the cell.
        object[] parts = Parts(cell);
        int closeX = Array.FindLastIndex(parts, p => Equals(p, "close"));
        True(closeX > 0, "close part");
        Equal("Remove Shipped", cell.ToolTipFor("close"));
        Click(grid, At(grid, grid.Chip, 1, closeX - 2, mid));
        Equal(("close", (object)grid.Rows[1]), events[^1]);

        // Outside the chip: nothing.
        int count = events.Count;
        Click(grid, At(grid, grid.Chip, 1, cell.ActualWidth - 3, 4));
        Equal(count, events.Count);

        // Keyboard on the focused cell: Enter/Space click, Delete closes.
        grid.Window.Key(VK_RETURN);
        DoEvents();
        Equal(("click", (object)grid.Rows[1]), events[^1]);
        grid.Window.Key(VK_DELETE);
        DoEvents();
        Equal(("close", (object)grid.Rows[1]), events[^1]);
        grid.Window.Key(VK_SPACE);
        DoEvents();
        Equal(count + 3, events.Count);
    }

    [Test]
    public void AvatarColumn_Click_RaisesAvatarClick()
    {
        object clicked = null;
        DataGridViewVisualCellEventArgs args = null;
        Grid grid = Create(g => g.Avatar.AvatarClick += (s, e) => (clicked, args) = (e.DataBoundItem, e));
        DataGridViewVisualCell cell = Cell(grid, grid.Avatar, 2);
        double mid = cell.ActualHeight / 2;
        Click(grid, At(grid, grid.Avatar, 2, 8 + 100, mid));
        True(clicked is null, "the name is not the avatar");

        Click(grid, At(grid, grid.Avatar, 2, 8 + 16, mid));
        True(ReferenceEquals(grid.Rows[2], clicked), "avatar click");
        Equal(2, args.RowIndex);
        Equal(1, args.ColumnIndex);
        Equal("Richter Supermarkt", args.Value);
        Equal(Cursors.Hand, cell.Cursor);
    }

    [Test]
    public void ActionsColumn_Buttons_Keyboard_And_Overflow()
    {
        List<(string Action, object Item)> events = [];
        Grid grid = Create(g => g.Actions.ActionClick += (s, e) => events.Add((e.Action.Name, e.DataBoundItem)));
        DataGridViewVisualCell cell = Cell(grid, grid.Actions, 0);
        double mid = cell.ActualHeight / 2;
        object[] parts = Parts(cell);
        int first = Array.FindIndex(parts, p => p is not null);
        int second = Array.FindIndex(parts, first, p => p is not null && !Equals(p, parts[first]));
        True(first >= 0 && second > first, "two buttons");
        Equal("View", cell.ToolTipFor(parts[first]));

        Click(grid, At(grid, grid.Actions, 0, first + 3, mid));
        Click(grid, At(grid, grid.Actions, 0, second + 3, mid));
        Equal(2, events.Count);
        Equal(("view", (object)grid.Rows[0]), events[0]);
        Equal(("ship", (object)grid.Rows[0]), events[1]);

        // Enter on the cell runs the first enabled action.
        grid.Actions.Actions[0].Enabled = false;
        DoEvents();
        DataGridViewVisualCell row2 = Cell(grid, grid.Actions, 2);
        Click(grid, At(grid, grid.Actions, 2, row2.ActualWidth - 4, 4));
        grid.Window.Key(VK_RETURN);
        DoEvents();
        Equal(("ship", (object)grid.Rows[2]), events[^1]);

        // A disabled action does not hit.
        True(cell.PartAt(new Point(first + 3, mid)) is null, "disabled action");

        // Overflow: with one button, the second action goes to the "…" menu.
        grid.Actions.Actions[0].Enabled = true;
        grid.Actions.Overflow = 1;
        DoEvents();
        object[] withMenu = Parts(cell);
        int more = Array.FindIndex(withMenu, p => Equals(p, "overflow"));
        True(more > 0, "overflow button");
        Equal("More actions", cell.ToolTipFor("overflow"));

        int popups = Windowing.Windows.Count;
        Click(grid, At(grid, grid.Actions, 0, more + 3, mid));
        Wait(100);
        ContextMenu menu = grid.Actions.OverflowMenu;
        True(menu is not null && menu.IsOpen, "menu open");
        var entry = (MenuItem)menu.Items[0];
        Equal("Ship", entry.Header);
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind != PlatformWindowKind.TopLevel);
        WaitForFrame(popup, 0);
        Snapshot(popup, "Grid", "DataGridViewColumns.overflow");
        Point p = CenterOf(entry);
        popup.Click(p.X, p.Y);
        DoEvents();
        Equal(("ship", (object)grid.Rows[0]), events[^1]);
        True(grid.Actions.OverflowMenu is null, "menu closed");

        // Alt+Down on the focused actions cell opens the menu.
        Click(grid, At(grid, grid.Actions, 2, row2.ActualWidth - 4, 4));
        grid.Window.Key(VK_DOWN, KeyModifiers.Alt);
        Wait(100);
        True(grid.Actions.OverflowMenu is not null, "Alt+Down opens the menu");
        ContextMenu closing = grid.Actions.OverflowMenu;
        closing.IsOpen = false;
        Wait(300);

        // The closed menu does not keep the mouse (see WpfNtIssuesTests.ClosedContextMenu_KeepsMouseCapture).
        True(Mouse.Captured is null, "capture released");
        int count = events.Count;
        Click(grid, At(grid, grid.Actions, 1, first + 3, mid));
        Equal(count + 1, events.Count);
    }

    [Test]
    public void ActionsColumn_ShowOnHover_HidesButtons()
    {
        Grid grid = Create(g => g.Actions.ShowOnHover = true);
        DataGridViewVisualCell first = Cell(grid, grid.Subtitle, 0);
        Click(grid, CenterOf(first));
        DataGridViewVisualCell cell = Cell(grid, grid.Actions, 2);
        True(Parts(cell).All(p => p is null), "hidden on other rows");
        NextFrame(grid.Window);
        True(CountNear(grid.Window, CellRect(grid, grid.Actions, 2), Hex("#4F46E5"), 10) == 0, "no buttons painted");
        True(CountNear(grid.Window, CellRect(grid, grid.Actions, 0), Hex("#4F46E5"), 10) > 300, "the current row shows its actions");

        // Hover shows them.
        Point p = At(grid, grid.Subtitle, 2, 10, 10);
        grid.Window.MouseMove(p.X, p.Y);
        DoEvents();
        True(Parts(cell).Any(x => x is not null), "shown on the hovered row");
        NextFrame(grid.Window);
        True(CountNear(grid.Window, CellRect(grid, grid.Actions, 2), Hex("#4F46E5"), 10) > 300, "hover shows the buttons");
    }

    [Test]
    public void Command_And_ItemChanges()
    {
        var command = new TestCommand();
        Grid grid = Create(g => g.Chip.Command = command);
        DataGridViewVisualCell cell = Cell(grid, grid.Chip, 0);
        Click(grid, At(grid, grid.Chip, 0, 8 + 12, cell.ActualHeight / 2));
        True(command.Parameter is DataGridViewVisualCellEventArgs { DataBoundItem: Order }, "command executed");

        // A change of a member of the row item re-renders the cell (INotifyPropertyChanged).
        grid.Rows[0].StatusTone = ChipTone.Warning;
        grid.Rows[0].Status = "Late";
        NextFrame(grid.Window);
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 0), Hex("#FFF1DF"), 6) > 40, "warning chip after the change");

        // A change of a column setting re-renders the column.
        grid.Chip.Variant = ChipVariant.Filled;
        NextFrame(grid.Window);
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 0), Hex("#F48B22"), 10) > 100, "filled chip");
    }

    private sealed class TestCommand : ICommand
    {
        public object Parameter;

        public event EventHandler CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object parameter) => true;

        public void Execute(object parameter) => Parameter = parameter;
    }

    [Test]
    public void Virtualization_5000Rows_ScrollsFast()
    {
        Grid grid = Create(rows: 5000);
        int realized = FindAll<DataGridRow>(grid.View).Count;
        True(realized < 20, $"virtualized: {realized} rows");
        var viewer = Find<ScrollViewer>(grid.View);
        Point p = CenterOf(grid.View);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 30; i++)
        {
            grid.Window.Wheel(p.X, p.Y, -3);
            DoEvents();
        }

        long wheel = watch.ElapsedMilliseconds;
        watch.Restart();
        grid.View.ScrollIntoView(grid.Rows[4990]);
        DoEvents();
        long jump = watch.ElapsedMilliseconds;
        Console.WriteLine($"  30 wheel steps: {wheel} ms, jump to row 4990: {jump} ms, offset {viewer.VerticalOffset}");
        True(viewer.VerticalOffset > 4900, "scrolled to the end");
        True(FindAll<DataGridViewVisualCell>(grid.View).Count < 6 * 20, "cells stay virtualized");
        True(wheel < Budget(6000) && jump < Budget(2000), "scrolling stays fast");

        // Recycled cells paint their new rows.
        var shown = FindAll<DataGridViewVisualCell>(grid.View).Where(c => c is DataGridViewSubtitleCell && c.IsVisible).Select(c => (string)c.Value).ToList();
        True(shown.Contains("#14990"), "row 4990 shown: " + string.Join(",", shown.Take(5)));
        NextFrame(grid.Window);
        Snapshot(grid.Window, "Grid", "DataGridViewColumns.scrolled");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Model
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void ChipColumn_Tones_FromMemberOrMap()
    {
        var column = new DataGridViewChipColumn { DataPropertyName = "Status" };
        column.ToneMap["shipped"] = ChipTone.Success;
        Equal(ChipTone.Success, column.ToneMap["SHIPPED"]);
        Throws<InvalidEnumArgumentException>(() => column.ToneMap["x"] = (ChipTone)99);
        Equal(ChipTone.Success, column.ToneOf("Shipped", null));
        var byMember = new DataGridViewChipColumn { ToneMember = "Tone" };
        Equal(ChipTone.Danger, byMember.ToneOf("x", new System.Collections.Hashtable { ["Tone"] = "danger" }));
        Equal(ChipTone.Warning, byMember.ToneOf("x", new System.Collections.Hashtable { ["Tone"] = MeterTone.Warning }));

        // The tone member wins over the map (Create binds StatusTone).
        Grid grid = Create(g => g.Chip.ToneMap["Shipped"] = ChipTone.Warning);
        True(CountNear(grid.Window, CellRect(grid, grid.Chip, 1), Hex("#E0F5EB"), 6) > 40, "member tone");
        Equal(0, CountNear(grid.Window, CellRect(grid, grid.Chip, 1), Hex("#FFF1DF"), 3));
    }

    [Test]
    public void MeterColumn_Thresholds_SelectTheTone()
    {
        var column = new DataGridViewMeterColumn();
        Equal(MeterTone.Primary, column.ToneOf(5));
        column.Thresholds.Add(new MeterThreshold(0, MeterTone.Danger));
        column.Thresholds.Add(new MeterThreshold(10, MeterTone.Success));
        column.Thresholds.Add(new MeterThreshold(5, MeterTone.Warning));
        Equal(MeterTone.Danger, column.ToneOf(2));
        Equal(MeterTone.Warning, column.ToneOf(5));
        Equal(MeterTone.Success, column.ToneOf(50));
        Equal(MeterTone.Primary, column.ToneOf(-1));
    }

    [Test]
    public void SparklineColumn_Geometry_MatchesTheWebRenderer()
    {
        (Point[] line, double baseline) = DataGridViewSparklineColumn.Geometry([0, 5, 10], null, null, 92, 30, "line", rtl: false);
        Equal(new Point(0, 30), line[0]);
        Equal(new Point(46, 15), line[1]);
        Equal(new Point(92, 0), line[2]);
        Equal(30d, baseline);

        // Bars include zero and are centered in their slots.
        (Point[] bars, double zero) = DataGridViewSparklineColumn.Geometry([5, 10], null, null, 92, 30, "bar", rtl: false);
        Equal(23d, bars[0].X);
        Equal(69d, bars[1].X);
        Equal(30d, zero);

        // A flat series gets a ±5% (at least ±1) range; right to left mirrors x.
        (Point[] flat, _) = DataGridViewSparklineColumn.Geometry([4, 4], null, null, 92, 30, "line", rtl: true);
        Near(15, flat[0].Y, 0.001);
        Equal(92d, flat[0].X);

        Equal(0, DataGridViewSparklineColumn.Geometry([], null, null, 92, 30, "line", false).Points.Length);
        Equal(3, DataGridViewSparklineColumn.Values(new List<int> { 1, 2, 3 }).Length);
        Equal(2, DataGridViewSparklineColumn.Values(new[] { 1d, double.NaN, 3d }).Length);
    }

    [Test]
    public void AvatarColumn_Portrait()
    {
        Equal("NK", DataGridViewAvatarColumn.Portrait("Nancy King").Initials);
        Equal("B", DataGridViewAvatarColumn.Portrait("bon").Initials);
        Equal("?", DataGridViewAvatarColumn.Portrait("  ").Initials);
        int color = DataGridViewAvatarColumn.Portrait("Nancy King").Color;
        True(color >= 0 && color <= 4, "color index");
    }

    [Test]
    public void Columns_Validate_And_Clone()
    {
        var avatar = new DataGridViewAvatarColumn { Size = 40, Shape = AvatarShape.Rounded, TextMember = "Name", SubTextMember = "Title", ImageMember = "Photo", AutoColor = false, Header = "Who", Width = 90 };
        Throws<ArgumentOutOfRangeException>(() => avatar.Size = 8);
        Throws<InvalidEnumArgumentException>(() => avatar.Shape = (AvatarShape)9);
        Throws<InvalidCastException>(() => avatar.CellTemplate = new DataGridViewChipCell());
        avatar.CellTemplate = new DataGridViewAvatarCell();
        var avatarClone = (DataGridViewAvatarColumn)avatar.Clone();
        Equal((40, AvatarShape.Rounded, "Name", "Title", "Photo", false, "Who", 90d), (avatarClone.Size, avatarClone.Shape, avatarClone.TextMember, avatarClone.SubTextMember, avatarClone.ImageMember, avatarClone.AutoColor, (string)avatarClone.Header, avatarClone.Width.Value));

        var meter = new DataGridViewMeterColumn { Maximum = 5, BarHeight = 8, ShowText = false };
        meter.Thresholds.Add(new MeterThreshold(1, MeterTone.Success));
        Throws<ArgumentOutOfRangeException>(() => meter.Maximum = 0);
        Throws<ArgumentOutOfRangeException>(() => meter.BarHeight = 65);
        Throws<ArgumentException>(() => meter.SetValue(DataGridViewMeterColumn.BarHeightProperty, 0));
        var meterClone = (DataGridViewMeterColumn)meter.Clone();
        Equal(5d, meterClone.Maximum);
        Equal(8, meterClone.BarHeight);
        True(!meterClone.ShowText, "ShowText");
        Equal(1, meterClone.Thresholds.Count);

        var sparkline = new DataGridViewSparklineColumn { Minimum = 0, Maximum = 10, ShowValue = true, ValueFormat = "{0:C0}", Tone = SparklineTone.Success };
        Throws<ArgumentOutOfRangeException>(() => sparkline.Minimum = 10);
        Throws<FormatException>(() => sparkline.ValueFormat = "{1}");
        var sparklineClone = (DataGridViewSparklineColumn)sparkline.Clone();
        Equal((0d, 10d, true, "{0:C0}", SparklineTone.Success), (sparklineClone.Minimum.Value, sparklineClone.Maximum.Value, sparklineClone.ShowValue, sparklineClone.ValueFormat, sparklineClone.Tone));

        var chip = new DataGridViewChipColumn { Variant = ChipVariant.Outline, Closable = true, ShowDot = true, ToneMember = "Tone", DataPropertyName = "Status" };
        chip.ToneMap["a"] = ChipTone.Danger;
        var chipClone = (DataGridViewChipColumn)chip.Clone();
        Equal((ChipVariant.Outline, true, true, "Tone", ChipTone.Danger, "Status"), (chipClone.Variant, chipClone.Closable, chipClone.ShowDot, chipClone.ToneMember, chipClone.ToneMap["a"], chipClone.DataPropertyName));
        Throws<InvalidEnumArgumentException>(() => chip.Variant = (ChipVariant)7);

        var actions = new DataGridViewActionsColumn { Overflow = 1, IconOnly = false, ShowOnHover = true, ButtonHeight = 40 };
        actions.ActionTones["a"] = ChipTone.Success;
        actions.Actions.Add(new CardAction { Name = "a", Text = "A" });
        Throws<ArgumentOutOfRangeException>(() => actions.Overflow = -1);
        var actionsClone = (DataGridViewActionsColumn)actions.Clone();
        Equal((1, false, true, "a", 40d, ChipTone.Success), (actionsClone.Overflow, actionsClone.IconOnly, actionsClone.ShowOnHover, actionsClone.Actions[0].Name, actionsClone.ButtonHeight, actionsClone.ActionTones["A"]));
        True(!ReferenceEquals(actions.Actions[0], actionsClone.Actions[0]), "actions copied");

        var subtitle = new DataGridViewSubtitleColumn { SubtitleMember = "Detail", Monospace = true };
        var subtitleClone = (DataGridViewSubtitleColumn)subtitle.Clone();
        Equal(("Detail", true), (subtitleClone.SubtitleMember, subtitleClone.Monospace));
        True(subtitle.IsReadOnly, "read-only");
        subtitle.SubtitleMember = null;
        Equal("", subtitle.SubtitleMember);
    }

    [Test]
    public void Xaml_DeclaresColumns()
    {
        const string xaml = """
            <DataGrid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:m="urn:wpf-nt:modern" AutoGenerateColumns="False" CanUserAddRows="False">
              <DataGrid.Columns>
                <m:DataGridViewSubtitleColumn Header="Number" Binding="{Binding Number}" SubtitleMember="City" Width="120" />
                <m:DataGridViewChipColumn Header="Status" DataPropertyName="Status" ToneMember="StatusTone" ShowDot="True" Variant="Outline" />
                <m:DataGridViewMeterColumn Header="Share" Binding="{Binding Share}" Maximum="30" BarHeight="6">
                  <m:DataGridViewMeterColumn.Thresholds>
                    <m:MeterThreshold From="0" Tone="Danger" />
                    <m:MeterThreshold From="10" Tone="Success" />
                  </m:DataGridViewMeterColumn.Thresholds>
                </m:DataGridViewMeterColumn>
                <m:DataGridViewActionsColumn Header="Actions" Overflow="1" Width="*">
                  <m:DataGridViewActionsColumn.Actions>
                    <m:CardAction Name="view" Text="View" />
                    <m:CardAction Name="ship" Text="Ship" Primary="True" />
                  </m:DataGridViewActionsColumn.Actions>
                </m:DataGridViewActionsColumn>
              </DataGrid.Columns>
            </DataGrid>
            """;
        var grid = (DataGrid)System.Windows.Markup.XamlReader.Parse(xaml);
        Equal(4, grid.Columns.Count);
        var chip = (DataGridViewChipColumn)grid.Columns[1];
        Equal((ChipVariant.Outline, true, "StatusTone"), (chip.Variant, chip.ShowDot, chip.ToneMember));
        Equal(2, ((DataGridViewMeterColumn)grid.Columns[2]).Thresholds.Count);
        Equal(2, ((DataGridViewActionsColumn)grid.Columns[3]).Actions.Count);
        grid.ItemsSource = Orders();
        var window = HostGrid(grid, 700, 220);
        Equal(120d, grid.Columns[0].ActualWidth);
        Near(698 - 6 - 120 - grid.Columns[1].ActualWidth - grid.Columns[2].ActualWidth, grid.Columns[3].ActualWidth, 2);
        Snapshot(window, "Grid", "DataGridViewColumns.xaml");
        True(FindAll<DataGridViewVisualCell>(grid).Count >= 12, "cells generated");
        True(CountNear(window, new Rect(0, 0, 700, 220), Hex("#EF3340"), 10) > 20, "danger meter / outline chip");
    }

    [Test]
    public void Hover_Highlights_Parts()
    {
        Grid grid = Create(g => g.Actions.Actions.Add(new CardAction { Name = "more", Text = "More" }));
        grid.Actions.Overflow = 2;
        DoEvents();
        DataGridViewVisualCell actions = Cell(grid, grid.Actions, 1);
        object[] parts = Parts(actions);
        int first = Array.FindIndex(parts, p => p is not null);
        Point p = At(grid, grid.Actions, 1, first + 4, actions.ActualHeight / 2);
        grid.Window.MouseMove(p.X, p.Y);
        DoEvents();
        Equal(parts[first], actions.HotPartInternal);
        Equal("View", ((CardAction)actions.HotPartInternal).Text);
        Equal("View", actions.ToolTip);
        NextFrame(grid.Window);
        Snapshot(grid.Window, "Grid", "DataGridViewColumns.hover");

        // Leaving the cell clears the hot part.
        Point away = At(grid, grid.Subtitle, 1, 10, 10);
        grid.Window.MouseMove(away.X, away.Y);
        DoEvents();
        True(actions.HotPartInternal is null, "hot part cleared");
        True(actions.Cursor is null, "default cursor");
    }

    [Test]
    public void Format_UsesStringFormat()
    {
        Equal("1,234.50", GridVisualData.Format(1234.5, "N2"));
        Equal("Total: 3", GridVisualData.Format(3, "Total: {0}"));
        Equal("", GridVisualData.Format(new[] { 1, 2 }, null));
        Equal("x", GridVisualData.Format("x", null));
        Equal("Paris", GridVisualData.Member(new { Address = new { City = "Paris" } }, "Address.City"));
        True(GridVisualData.Member(new { A = 1 }, "Missing") is null, "missing member");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Gallery
    // ---------------------------------------------------------------------------------------------------------

    public sealed class Account
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Owner { get; set; }
        public string Role { get; set; }
        public string Status { get; set; }
        public string StatusTone { get; set; }
        public double[] Values { get; set; }
        public string Trend { get; set; }
        public string TrendTone { get; set; }
        public double Capacity { get; set; }
        public string CapacityText => Capacity + "% used";
        public string CapacityTone { get; set; }
    }

    private const string OpenIcon = "M14 3h7v7M21 3l-9 9M10 5H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-5";
    private const string EditIcon = "M16 3a2.8 2.8 0 0 1 4 4L9 18l-6 3 3-6L16 3ZM14 5l4 4";
    private const string ArchiveIcon = "M4.5 3h15a1.5 1.5 0 0 1 1.5 1.5v2a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 6.5v-2A1.5 1.5 0 0 1 4.5 3ZM5 8v11a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8M10 12h4";

    /// <summary>The account grid of the Wisej gallery (refs/screens/gallery/DataGridViewColumns.*.png).</summary>
    internal static DataGrid Gallery(bool dark)
    {
        // The optional look of GridStyles.DataGridStyleKey, with the gallery's 84 px rows and 12 px paddings.
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Style = (Style)grid.FindResource(GridStyles.DataGridStyleKey);
        grid.RowHeight = 84;
        grid.FontFamily = new FontFamily("Segoe UI");
        var header = new Style(typeof(DataGridColumnHeader), grid.ColumnHeaderStyle);
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 16, 12, 17)));
        grid.ColumnHeaderStyle = header;
        var padding = new Style(typeof(DataGridViewVisualCell));
        padding.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 6, 12, 6)));
        var meter = new DataGridViewMeterColumn { Header = Header("Capacity", "Meter", dark), DataPropertyName = "Capacity", TextMember = "CapacityText", ToneMember = "CapacityTone", BarHeight = 7, Width = 160, ElementStyle = padding };
        var actions = new DataGridViewActionsColumn { Header = Header("Actions", "Commands", dark), IconOnly = false, ButtonHeight = 44, ButtonPadding = 12, ButtonSpacing = 8, ButtonCornerRadius = 10, IconSize = 19, ButtonFontWeight = FontWeights.SemiBold, Width = new DataGridLength(1, DataGridLengthUnitType.Star), ElementStyle = padding };
        actions.Actions.Add(new CardAction { Name = "open", Text = "Open", Icon = OpenIcon });
        actions.Actions.Add(new CardAction { Name = "edit", Icon = EditIcon });
        actions.Actions.Add(new CardAction { Name = "archive", Icon = ArchiveIcon });
        actions.ActionTones["open"] = ChipTone.Primary;
        actions.ActionTones["edit"] = ChipTone.Success;
        actions.ActionTones["archive"] = ChipTone.Warning;
        DataGridColumn[] columns =
        [
            new DataGridViewSubtitleColumn { Header = Header("Account", "Subtitle", dark), DataPropertyName = "Name", SubtitleMember = "Detail", Width = 235, ElementStyle = padding },
            new DataGridViewAvatarColumn { Header = Header("Owner", "Avatar", dark), DataPropertyName = "Owner", SubTextMember = "Role", Size = 36, Width = 185, ElementStyle = padding },
            new DataGridViewChipColumn { Header = Header("Status", "Chips", dark), DataPropertyName = "Status", ToneMember = "StatusTone", ShowDot = true, Width = 260, ElementStyle = padding },
            new DataGridViewSparklineColumn { Header = Header("Trend", "Sparkline", dark), DataPropertyName = "Values", ChartType = SparklineChartType.Area, ToneMember = "TrendTone", ShowValue = true, ValueMember = "Trend", Width = 160, ElementStyle = padding },
            meter,
            actions,
        ];
        foreach (DataGridColumn column in columns)
        {
            grid.Columns.Add(column);
        }

        grid.ItemsSource = new List<Account>
        {
            new() { Name = "Acme Corporation", Detail = "Enterprise · New York", Owner = "Maya Chen", Role = "Account lead", Status = "Active", StatusTone = "success", Values = [14, 18, 16, 23, 21, 29, 27, 36], Trend = "+14%", TrendTone = "success", Capacity = 72, CapacityTone = "primary" },
            new() { Name = "Northwind Labs", Detail = "Growth · Seattle", Owner = "Eli Morgan", Role = "Solutions lead", Status = "Pilot", StatusTone = "primary", Values = [8, 12, 10, 19, 24, 22, 33, 41], Trend = "+22%", TrendTone = "success", Capacity = 48, CapacityTone = "success" },
            new() { Name = "Contoso Health", Detail = "Enterprise · Chicago", Owner = "Ava Brooks", Role = "Project lead", Status = "Live", StatusTone = "success", Values = [24, 26, 30, 27, 34, 32, 35, 39], Trend = "+9%", TrendTone = "success", Capacity = 86, CapacityTone = "warning" },
            new() { Name = "Bluebird Retail", Detail = "Growth · Austin", Owner = "Noah Patel", Role = "Customer success", Status = "Active", StatusTone = "success", Values = [36, 39, 34, 37, 32, 35, 31, 30], Trend = "−4%", TrendTone = "warning", Capacity = 64, CapacityTone = "primary" },
        };
        return grid;
    }

    [Test]
    public void Gallery_Snapshot()
    {
        foreach (bool dark in new[] { false, true })
        {
            DataGrid grid = Gallery(dark);
            HeadlessWindow window = HostGrid(grid, 1280, 520, dark, new Thickness(16));
            NextFrame(window);
            Snapshot(window, "Grid", $"DataGridViewColumns.{(dark ? "dark" : "light")}");
            if (!dark)
            {
                var rows = FindAll<DataGridRow>(grid).OrderBy(r => r.GetIndex()).ToList();
                Near(84, rows[0].ActualHeight, 1);

                // The Northwind Labs meter follows its row tone (success), not the thresholds.
                Rect meter = BoundsOf((FrameworkElement)grid.Columns[4].GetCellContent(rows[1]));
                True(CountNear(window, meter, Hex("#00AD62"), 10) > 100, "green meter");

                // Tinted actions: soft primary / success / warning backgrounds, 44 px buttons.
                Rect actions = BoundsOf((FrameworkElement)grid.Columns[5].GetCellContent(rows[0]));
                True(CountNear(window, actions, Hex("#EEEDFF"), 4) > 1000, "open: soft primary");
                True(CountNear(window, actions, Hex("#E0F5EB"), 4) > 600, "edit: soft success");
                True(CountNear(window, actions, Hex("#FFF1DF"), 4) > 600, "archive: soft warning");
            }

            CloseWindows();
        }
    }

    [Test]
    public void Gallery_Compact_Snapshot()
    {
        // An app setting a compact RowHeight: the 44 px buttons shrink to fit, the sparkline and avatar too.
        foreach (bool dark in new[] { false, true })
        {
            DataGrid grid = Gallery(dark);
            grid.RowHeight = 52;
            HeadlessWindow window = HostGrid(grid, 1280, 400, dark, new Thickness(16));
            NextFrame(window);
            Snapshot(window, "Grid", $"DataGridViewColumns.compact.{(dark ? "dark" : "light")}");
            var row = FindAll<DataGridRow>(grid).OrderBy(r => r.GetIndex()).First();
            Near(52, row.ActualHeight, 1);
            var actions = (DataGridViewVisualCell)grid.Columns[5].GetCellContent(row);
            True(actions.ActualHeight <= row.ActualHeight, $"cell {actions.ActualHeight} within the row");
            double inner = actions.ActualHeight - actions.Padding.Top - actions.Padding.Bottom;
            var hits = Enumerable.Range(0, (int)actions.ActualHeight).Where(y => actions.PartAt(new Point(actions.Padding.Left + 10, y + 0.5)) is not null).ToList();
            True(hits.Count > 0 && hits.Count <= inner + 1, $"button height {hits.Count} fits {inner}");
            True(hits.First() >= actions.Padding.Top - 1, "not clipped at the top");
            CloseWindows();
        }
    }
}
