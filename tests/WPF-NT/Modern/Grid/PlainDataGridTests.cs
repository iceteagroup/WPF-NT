// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The stock WPF DataGrid on WPF NT (text columns, scrolling, selection, row virtualization): the base the modern
/// grid columns build on.
/// </summary>
public sealed class PlainDataGridTests : GridTest
{
    internal const int VK_DOWN = 0x28, VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_DELETE = 0x2E, VK_ESCAPE = 0x1B;

    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string City { get; set; }
        public double Amount { get; set; }
    }

    internal static ObservableCollection<Row> Rows(int count) =>
        new(Enumerable.Range(0, count).Select(i => new Row { Id = i, Name = "Customer " + i, City = (i % 3) switch { 0 => "Seattle", 1 => "Berlin", _ => "Genève" }, Amount = i * 1.5 }));

    internal static DataGrid Plain(int count)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            ItemsSource = Rows(count),
            HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserAddRows = false,
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "Id", Binding = new Binding("Id"), Width = 60 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding("Name"), Width = 160 });
        grid.Columns.Add(new DataGridTextColumn { Header = "City", Binding = new Binding("City"), Width = 120 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Amount", Binding = new Binding("Amount") { StringFormat = "N2" }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        return grid;
    }

    [Test]
    public void RendersTextColumns()
    {
        DataGrid grid = Plain(20);
        var window = HostGrid(grid, 500, 300);
        Snapshot(window, "Grid", "PlainDataGrid");
        int rows = FindAll<DataGridRow>(grid).Count;

        // The viewport's rows and, with scroll layers (WPF NT), up to a page of rows after it (docs/PERFORMANCE.md);
        // ScrollsAndSelects checks that a long list stays virtualized.
        True(rows > 5 && rows <= 20, $"rows: {rows}");
        var cell = Find<TextBlock>(grid, t => t.Text == "Customer 3");
        True(cell is not null, "cell text");
        True(cell.ActualWidth > 0 && cell.ActualHeight > 0, "cell laid out");
        True(Find<DataGridColumnHeader>(grid, h => h.Content as string == "Amount") is not null, "header");
    }

    [Test]
    public void ScrollsAndSelects()
    {
        DataGrid grid = Plain(5000);
        var window = HostGrid(grid, 500, 300);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        grid.ScrollIntoView(((IList<Row>)grid.ItemsSource)[2500]);
        DoEvents();
        True(Find<TextBlock>(grid, t => t.Text == "Customer 2500") is not null, "scrolled into view");
        True(FindAll<DataGridRow>(grid).Count < 60, "still virtualized (a page before and after the viewport)");
        Console.WriteLine($"  scroll into view: {watch.ElapsedMilliseconds} ms");

        // Wheel scrolling.
        var sv = Find<ScrollViewer>(grid);
        double before = sv.VerticalOffset;
        Point p = CenterOf(grid);
        watch.Restart();
        for (int i = 0; i < 10; i++)
        {
            window.Wheel(p.X, p.Y, -1);
            DoEvents();
        }

        Console.WriteLine($"  10 wheel notches: {watch.ElapsedMilliseconds} ms");
        True(sv.VerticalOffset > before, $"wheel scrolled {before} -> {sv.VerticalOffset}");

        // Click selects a row: the row in the middle of the viewport.
        Point middle = CenterOf(grid);
        var row = FindAll<DataGridRow>(grid).Single(r =>
        {
            Point top = PointIn(r, default);
            return r.IsVisible && top.Y <= middle.Y && top.Y + r.ActualHeight > middle.Y;
        });
        Point cellCenter = CenterOf(Find<DataGridCell>(row));
        window.Click(cellCenter.X, cellCenter.Y);
        DoEvents();
        True(grid.SelectedItem is Row s && ReferenceEquals(s, row.Item), $"selected by click: {(grid.SelectedItem as Row)?.Id} vs {(row.Item as Row)?.Id}");
        Snapshot(window, "Grid", "PlainDataGrid.scrolled");

        // Keyboard: Down moves the selection.
        var selected = (Row)grid.SelectedItem;
        window.Key(VK_DOWN);
        DoEvents();
        Equal(selected.Id + 1, ((Row)grid.SelectedItem).Id);
    }

    [Test]
    public void StarColumnWidths()
    {
        // WPF NT: the star column widths are computed before the new window's ScrollViewer reports its viewport (see
        // GridLayoutFix); without the fix the columns keep their minimum width (20).
        DataGrid grid = Plain(20);
        HostGrid(grid, 500, 300);
        bool broken = grid.Columns[1].ActualWidth < 100;
        Console.WriteLine($"  plain DataGrid star columns after Show: {(broken ? "minimum widths (WPF NT layout ordering bug)" : "ok")}");
        if (broken)
        {
            True(GridLayoutFix.Fix(grid), "fix applied");
            DoEvents();
        }

        Equal(60d, grid.Columns[0].ActualWidth);
        Equal(160d, grid.Columns[1].ActualWidth);
        Equal(120d, grid.Columns[2].ActualWidth);
        Near(500 - 19 - 340, grid.Columns[3].ActualWidth, 2);
    }
}
