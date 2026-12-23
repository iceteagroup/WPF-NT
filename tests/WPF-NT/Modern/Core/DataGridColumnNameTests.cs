// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Data;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>Generated <see cref="DataGrid"/> columns for data columns whose names have a meaning in a property path.</summary>
public sealed class DataGridColumnNameTests : ModernTest
{
    [Test]
    public void NamesWithBracketsDotsAndSlashes_ShowEditAndSort()
    {
        string[] names = { "Loc (X,Y) in um", "Loc [X,Y] in um", "km/h", "a.b", "open (", "Size [mm] (net)", "plain" };
        var table = new DataTable();
        foreach (string name in names)
        {
            table.Columns.Add(name, typeof(string));
        }

        table.Rows.Add(names.Select(n => (object)("2" + n)).ToArray());
        table.Rows.Add(names.Select(n => (object)("1" + n)).ToArray());
        var grid = new DataGrid { ItemsSource = table.DefaultView, CanUserAddRows = false };
        Host(grid, 1200, 200);
        DoEvents();
        Equal(names.Length, grid.Columns.Count);
        string Cell(int row, int column) => ((TextBlock)grid.Columns[column].GetCellContent(grid.Items[row])).Text;
        for (int i = 0; i < names.Length; i++)
        {
            Equal(names[i], grid.Columns[i].Header);
            Equal(names[i], grid.Columns[i].SortMemberPath);
            Equal("2" + names[i], Cell(0, i));

            // A change of the data shows up.
            table.Rows[0][i] = "3" + names[i];
            DoEvents();
            Equal("3" + names[i], Cell(0, i));

            // An edit reaches the data.
            grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[i]);
            True(grid.BeginEdit(), "no edit of " + names[i]);
            ((TextBox)grid.Columns[i].GetCellContent(grid.Items[0])).Text = "4" + names[i];
            True(grid.CommitEdit(DataGridEditingUnit.Row, true), "no commit of " + names[i]);
            Equal("4" + names[i], table.Rows[0][i]);
        }

        for (int i = 0; i < names.Length; i++)
        {
            // A view can sort by a name only when it is a valid path and has no comma.
            Equal(names[i] is "km/h" or "a.b" or "plain", grid.Columns[i].CanUserSort);
            if (grid.Columns[i].CanUserSort)
            {
                grid.PerformSort(grid.Columns[i]);
                DoEvents();
                Equal("1" + names[i], Cell(0, i));
                grid.PerformSort(grid.Columns[i]);
                DoEvents();
                Equal("4" + names[i], Cell(0, i));
            }
        }
    }
}
