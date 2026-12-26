// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace ScrollProbe;

/// <summary>The application of tests/remote/lists.js: three columns and two rows of elements that scroll, in the order the test names them.</summary>
public static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var grid = new UniformGrid { Columns = 3, Rows = 2 };
        foreach (UIElement element in new UIElement[] { CreatePage(), CreateList(ScrollUnit.Item, false), CreateList(ScrollUnit.Pixel, false), CreateListView(), CreateGrid(), CreateList(ScrollUnit.Item, true) })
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
}

public sealed record Row(string Name, int Value, string Other);
