// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;

namespace ScrollProbe;

/// <summary>
/// The application of tests/remote/lists.js: three columns and two rows of elements that scroll, in the order the test names
/// them. SCROLL_PROBE_SET: text (text boxes, lists with groups, trees) or modern (the WpfNt.Modern controls that scroll
/// themselves) instead of the pages, lists and grids.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var grid = new UniformGrid { Columns = 3, Rows = 2 };
        UIElement[] elements = Environment.GetEnvironmentVariable("SCROLL_PROBE_SET") switch
        {
            "text" => [CreateTextBox(), CreateRichTextBox(), CreateTextBox(), CreateGroups(ScrollUnit.Item), CreateTree(ScrollUnit.Item), CreateGroups(ScrollUnit.Pixel)],
            "modern" => [CreateTimeline(), CreateScheduler(), CreateGantt(), CreateChart(), CreateHeatmap(), CreateBoard()],
            _ => [CreatePage(), CreateList(ScrollUnit.Item, false), CreateList(ScrollUnit.Pixel, false), CreateListView(), CreateGrid(), CreateList(ScrollUnit.Item, true)],
        };
        foreach (UIElement element in elements)
        {
            grid.Children.Add(new Border { Child = element, Padding = new Thickness(4) });
        }

        app.MainWindow = new Window { Title = "Scroll Probe", Width = 1080, Height = 680, Background = Brushes.White, Content = grid };
        app.MainWindow.Show();
        return app.Run();
    }

    private static string Name(int i) => $"Item {i} {new string('=', i % 19)}";

    private static ScrollViewer CreatePage()
    {
        var rows = new StackPanel();
        for (int i = 0; i < 100; i++)
        {
            rows.Children.Add(new Border { Height = 28, Margin = new Thickness(4, 0, 4, 4), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = new TextBlock { Text = Name(i) } });
        }

        return new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // Items of different heights: variable.
    private static ListBox CreateList(ScrollUnit unit, bool variable)
    {
        var list = new ListBox();
        VirtualizingPanel.SetScrollUnit(list, unit);
        for (int i = 0; i < 300; i++)
        {
            list.Items.Add(new ListBoxItem { Content = Name(i), Height = variable ? 20 + (i % 4 * 9) : double.NaN });
        }

        return list;
    }

    private static ListView CreateListView()
    {
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Name", Width = 180, DisplayMemberBinding = new Binding("Name") });
        view.Columns.Add(new GridViewColumn { Header = "Value", Width = 120, DisplayMemberBinding = new Binding("Value") });
        view.Columns.Add(new GridViewColumn { Header = "Other", Width = 220, DisplayMemberBinding = new Binding("Other") });
        return new ListView { View = view, ItemsSource = Enumerable.Range(0, 300).Select(i => new Row(Name(i), i * 37, $"Other {i}")).ToList() };
    }

    private static DataGrid CreateGrid()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, FrozenColumnCount = 1, CanUserAddRows = false, RowHeaderWidth = 24 };
        foreach (string path in new[] { "Name", "Value", "Other", "Name", "Value", "Other" })
        {
            grid.Columns.Add(new DataGridTextColumn { Header = path, Width = 110, Binding = new Binding(path) });
        }

        grid.ItemsSource = Enumerable.Range(0, 500).Select(i => new Row(Name(i), i * 37, $"Other {i}")).ToList();
        return grid;
    }

    private static string Lines() => string.Join("\n", Enumerable.Range(0, 200).Select(Name));

    private static TextBox CreateTextBox()
        => new() { AcceptsReturn = true, Text = Lines(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private static RichTextBox CreateRichTextBox()
    {
        var document = new FlowDocument();
        for (int i = 0; i < 100; i++)
        {
            document.Blocks.Add(new Paragraph(new Run(Name(i))) { FontSize = 12 + (i % 3 * 3) });
        }

        return new RichTextBox { Document = document, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static ListBox CreateGroups(ScrollUnit unit)
    {
        var view = new ListCollectionView(Enumerable.Range(0, 300).Select(i => new Row(Name(i), i / 7, "")).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription("Value"));
        var list = new ListBox { ItemsSource = view, DisplayMemberPath = "Name" };
        VirtualizingPanel.SetIsVirtualizingWhenGrouping(list, true);
        VirtualizingPanel.SetScrollUnit(list, unit);
        ScrollViewer.SetCanContentScroll(list, true);
        var header = new FrameworkElementFactory(typeof(TextBlock));
        header.SetBinding(TextBlock.TextProperty, new Binding("Name") { StringFormat = "Group {0}" });
        header.SetValue(TextBlock.FontSizeProperty, 18.0);
        list.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = header } });
        return list;
    }

    private static TreeView CreateTree(ScrollUnit unit)
    {
        var tree = new TreeView();
        VirtualizingPanel.SetIsVirtualizing(tree, true);
        VirtualizingPanel.SetScrollUnit(tree, unit);
        for (int i = 0; i < 40; i++)
        {
            var parent = new TreeViewItem { Header = $"Parent {i}", IsExpanded = true };
            for (int j = 0; j < 6; j++)
            {
                parent.Items.Add(new TreeViewItem { Header = Name(j) });
            }

            tree.Items.Add(parent);
        }

        return tree;
    }

    private static readonly DateTime s_monday = new(2026, 11, 9);

    private static ActivityTimeline CreateTimeline()
    {
        var timeline = new ActivityTimeline { HasMoreItems = false };
        for (int i = 0; i < 100; i++)
        {
            timeline.Items.Add(new TimelineItem(s_monday.AddMinutes(i * 7), Name(i)));
        }

        return timeline;
    }

    private static SchedulerView CreateScheduler()
    {
        var scheduler = new SchedulerView { Date = s_monday, ShowCurrentTime = false };
        for (int i = 0; i < 40; i++)
        {
            DateTime start = s_monday.AddDays(i % 7).AddHours(8 + (i * 5 % 11));
            scheduler.Appointments.Add(new SchedulerAppointment { Id = $"a{i}", Text = Name(i), Start = start, End = start.AddHours(1) });
        }

        return scheduler;
    }

    private static GanttView CreateGantt()
    {
        var gantt = new GanttView { TimeScale = GanttTimeScale.Days, ShowToday = false, TaskListWidth = 120, AllowDrag = false };
        for (int i = 0; i < 60; i++)
        {
            gantt.Tasks.Add(new GanttTask { Id = $"t{i}", Text = Name(i), Start = s_monday.AddDays(i), End = s_monday.AddDays(i + 5), Progress = i });
        }

        return gantt;
    }

    private static OrgChart CreateChart()
    {
        var chart = new OrgChart();
        for (int i = 0; i < 85; i++)
        {
            chart.Nodes.Add(new OrgNode { Id = $"n{i}", ParentId = i == 0 ? null : $"n{(i - 1) / 2}", Text = $"Person {i}", SubText = "Role" });
        }

        return chart;
    }

    private static KanbanBoard CreateBoard()
    {
        var board = new KanbanBoard { StatusMember = "Status", TitleMember = "Title", ColumnWidth = 260 };
        for (int i = 0; i < 4; i++)
        {
            board.Columns.Add(new KanbanColumn { Text = $"Column {i}", Value = $"c{i}" });
        }

        board.DataSource = Enumerable.Range(0, 80).Select(i => new Job($"c{i % 4}", Name(i))).ToList();
        return board;
    }

    private static HeatmapCalendar CreateHeatmap()
    {
        var calendar = new HeatmapCalendar { CellSize = 30 };
        calendar.SetDateRange(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        calendar.DataSource = Enumerable.Range(0, 365).Select(i => new { Date = new DateTime(2026, 1, 1).AddDays(i), Value = (double)(i * 7 % 23) }).ToArray();
        return calendar;
    }
}

public sealed record Row(string Name, int Value, string Other);

public sealed record Job(string Status, string Title);
