// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="VisualTreeHelper.GetDescendantBounds"/>.</summary>
public sealed class DescendantBoundsTests : ModernTest
{
    [Test]
    public void ACollapsedElement_NoLongerCounts()
    {
        var details = new Border { Height = 80, Background = Brushes.Blue, Child = new TextBlock { Text = "details" } };
        var panel = new StackPanel { Children = { new Border { Height = 20, Background = Brushes.Red }, details } };
        Host(new Grid { Children = { panel } }, 200, 200);
        Near(100, VisualTreeHelper.GetDescendantBounds(panel).Height, 0.01);

        details.Visibility = Visibility.Collapsed;
        DoEvents();
        Near(20, VisualTreeHelper.GetDescendantBounds(panel).Height, 0.01);

        details.Visibility = Visibility.Hidden;
        DoEvents();
        Near(100, VisualTreeHelper.GetDescendantBounds(panel).Height, 0.01);
    }

    [Test]
    public void CollapsedRowDetails_NoLongerCount()
    {
        var grid = new DataGrid
        {
            ItemsSource = new[] { new { Name = "one" }, new { Name = "two" } },
            RowDetailsVisibilityMode = DataGridRowDetailsVisibilityMode.VisibleWhenSelected,
            RowDetailsTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border Height='60' Background='Blue'/></DataTemplate>"),
        };
        Host(grid, 300, 300);
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
        double height = VisualTreeHelper.GetDescendantBounds(row).Height;

        grid.SelectedIndex = 0;
        DoEvents();
        Near(height + 60, VisualTreeHelper.GetDescendantBounds(row).Height, 2);

        grid.SelectedIndex = -1;
        DoEvents();
        Near(height, VisualTreeHelper.GetDescendantBounds(row).Height, 0.01);
    }
}
