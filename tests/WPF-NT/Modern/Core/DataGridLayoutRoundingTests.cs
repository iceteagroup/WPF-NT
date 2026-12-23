// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="DataGrid"/> with layout rounding on a scaled screen.</summary>
public sealed class DataGridLayoutRoundingTests : ModernTest
{
    [Test]
    public void MovingToACellAfterARefresh_Ends()
    {
        for (int width = 300; width < 306; width++)
        {
            var grid = new DataGrid { UseLayoutRounding = true, IsReadOnly = true, AutoGenerateColumns = false, ItemsSource = Enumerable.Range(0, 5).Select(i => new Row("Double click on me " + i, new string('w', 80))).ToList() };
            grid.Columns.Add(new DataGridTextColumn { Header = "A", Binding = new System.Windows.Data.Binding(nameof(Row.A)) });
            grid.Columns.Add(new DataGridTextColumn { Header = "B", Binding = new System.Windows.Data.Binding(nameof(Row.B)) });
            var window = Host(grid, width, 200);
            window.ChangeScale(1.25);
            DoEvents();
            int layouts = 0;
            EventHandler count = (_, _) => True(++layouts < 200, $"the layout doesn't end at a width of {width}");
            grid.LayoutUpdated += count;
            for (int column = 0; column < 2; column++)
            {
                for (int row = 0; row < 3; row++)
                {
                    layouts = 0;
                    grid.SelectedIndex = row;
                    grid.Items.Refresh();
                    grid.CurrentCell = new DataGridCellInfo(grid.Items[row], grid.Columns[column]);
                    grid.ScrollIntoView(grid.Items[row], grid.Columns[column]);
                    DoEvents();
                }
            }

            grid.LayoutUpdated -= count; // it is raised for the layout of any element of the thread
            CloseWindows();
        }
    }

    public sealed record Row(string A, string B);
}
