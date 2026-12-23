// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>Changes of a <see cref="DataGridColumn"/> while some rows wait to be used again.</summary>
public sealed class DataGridRecycledCellTests : ModernTest
{
    [Test]
    public void ColumnChanges_ReachRowsThatAreUsedAgain()
    {
        var column = new DataGridTextColumn { Header = "A", Binding = new Binding("Length"), FontSize = 20 };
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = Enumerable.Range(0, 200).Select(i => new string('x', i)).ToList() };
        VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
        grid.Columns.Add(column);
        Host(grid, 300, 300);
        ScrollViewer viewer = Descendants<ScrollViewer>(grid).First();
        var random = new Random(1);
        for (int step = 0; step < 30; step++)
        {
            viewer.ScrollToVerticalOffset(random.Next(200));
            if (step % 3 == 0)
            {
                DoEvents();
            }

            // Large text leaves rows over, which are used again when the text gets smaller or the grid scrolls.
            column.FontSize = step % 2 == 0 ? 40 : 8 + step % 5;
            column.Foreground = step % 2 == 0 ? Brushes.Red : Brushes.Blue;
            viewer.ScrollToVerticalOffset(random.Next(200));
            DoEvents();
            foreach (DataGridCell cell in Descendants<DataGridCell>(grid).Where(c => c.IsVisible))
            {
                TextBlock text = Descendants<TextBlock>(cell).Single();
                Equal(column.FontSize, text.FontSize);
                Equal(column.Foreground, text.Foreground);
                Equal(((string)DataGridRow.GetRowContainingElement(cell).Item).Length.ToString(), text.Text);
            }
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
