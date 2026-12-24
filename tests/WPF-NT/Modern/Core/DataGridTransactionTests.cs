// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="DataGrid"/> whose items or state change while a row is added or edited.</summary>
public sealed class DataGridTransactionTests : ModernTest
{
    public sealed class Person
    {
        public string Name { get; set; } = "";
    }

    private static ObservableCollection<Person> People(params string[] names) => new(names.Select(n => new Person { Name = n }));

    private (DataGrid Grid, HeadlessWindow Window) Show(ObservableCollection<Person> people)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            Columns = { new DataGridTextColumn { Header = "Name", Width = 150, Binding = new Binding("Name") } },
            ItemsSource = people,
        };
        return (grid, Host(grid, 300, 200));
    }

    private static void Edit(DataGrid grid, HeadlessWindow window, object item, string text)
    {
        grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[0]);
        grid.Focus();
        DoEvents();
        True(grid.BeginEdit(), "the cell is not in edit mode");
        DoEvents();
        window.Type(text);
        DoEvents();
    }

    private static IEditableCollectionView View(DataGrid grid) => grid.Items;

    [Test]
    public void NewItemsWhileASortedRowIsEdited_CancelTheEdit()
    {
        ObservableCollection<Person> people = People("b", "a"), others = People("c");
        (DataGrid grid, HeadlessWindow window) = Show(people);
        grid.Items.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
        DoEvents();
        Edit(grid, window, people[0], "typed");
        True(View(grid).IsEditingItem, "no edit in progress");

        grid.ItemsSource = others;
        DoEvents();

        Equal(0, grid.Items.SortDescriptions.Count);
        True(!View(grid).IsEditingItem, "still editing");
        True(grid.Items.Contains(others[0]), "the new item is not shown");
        Equal("b", people[0].Name);

        // The previous items can be shown, sorted and edited again.
        grid.ItemsSource = people;
        grid.Items.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
        DoEvents();
        Edit(grid, window, people[1], "typed");
        True(grid.CommitEdit(DataGridEditingUnit.Row, true), "not committed");
        Equal("typed", people[1].Name);
    }

    [Test]
    public void NewItemsWhileARowRefusesToEnd_AreShown()
    {
        ObservableCollection<Person> people = People("b", "a");
        (DataGrid grid, HeadlessWindow window) = Show(people);
        grid.Items.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
        DoEvents();
        grid.RowEditEnding += (_, e) => e.Cancel = true;
        Edit(grid, window, people[0], "typed");

        grid.ItemsSource = People("c");
        DoEvents();

        Equal("c", ((Person)grid.Items[0]).Name);
    }

    [Test]
    public void NewItemsFromTheEditEvents_AreShown()
    {
        foreach (bool rowEvent in new[] { true, false })
        foreach (bool onlyOnCommit in new[] { true, false })
        foreach (bool sorted in new[] { false, true })
        {
            string name = $"rowEvent {rowEvent}, onlyOnCommit {onlyOnCommit}, sorted {sorted}";
            ObservableCollection<Person> people = People("b", "a");
            (DataGrid grid, HeadlessWindow window) = Show(people);
            if (sorted)
            {
                grid.Items.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
                DoEvents();
            }

            int calls = 0;
            void Load(DataGridEditAction action)
            {
                True(++calls < 10, $"{name}: the event is raised again for the edit it ends");
                if (!onlyOnCommit || action == DataGridEditAction.Commit)
                {
                    grid.ItemsSource = People("c");
                }
            }

            if (rowEvent)
            {
                grid.RowEditEnding += (_, e) => Load(e.EditAction);
            }
            else
            {
                grid.CellEditEnding += (_, e) => Load(e.EditAction);
            }

            Edit(grid, window, people[0], "typed");
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            DoEvents();

            Equal("c", ((Person)grid.Items[0]).Name);
            True(ReferenceEquals(grid.Items[0], ((ObservableCollection<Person>)grid.ItemsSource)[0]), $"{name}: the items are not the ItemsSource's");
            Equal(0, grid.Items.SortDescriptions.Count);
            if (!sorted)
            {
                // In the event of the cell, its value is not in the item yet, and the cell is gone with the old items.
                Equal(1, calls);
                Equal(rowEvent ? "typed" : "b", people[0].Name);
            }
        }
    }

    [Test]
    public void DisabledWhileARowIsAdded_CancelsTheNewRow()
    {
        ObservableCollection<Person> people = People("a", "b");
        (DataGrid grid, HeadlessWindow window) = Show(people);
        Edit(grid, window, CollectionView.NewItemPlaceholder, "typed");
        True(View(grid).IsAddingNew, "no row is being added");

        grid.IsEnabled = false;
        DoEvents();
        True(!View(grid).IsAddingNew, "still adding");
        Equal(2, people.Count);
        Equal(NewItemPlaceholderPosition.None, View(grid).NewItemPlaceholderPosition);

        grid.IsEnabled = true;
        DoEvents();
        Equal(NewItemPlaceholderPosition.AtEnd, View(grid).NewItemPlaceholderPosition);
        Edit(grid, window, CollectionView.NewItemPlaceholder, "typed");
        True(grid.CommitEdit(DataGridEditingUnit.Row, true), "not committed");
        Equal("typed", people[2].Name);
    }

    [Test]
    public void CanUserAddRowsTurnedOffWhileARowIsAdded_CancelsTheNewRow()
    {
        ObservableCollection<Person> people = People("a");
        (DataGrid grid, HeadlessWindow window) = Show(people);
        Edit(grid, window, CollectionView.NewItemPlaceholder, "typed");

        grid.CanUserAddRows = false;
        DoEvents();

        Equal(1, people.Count);
        Equal(1, grid.Items.Count);
    }

    [Test]
    public void DisabledWhileARowIsEdited_KeepsTheEdit()
    {
        ObservableCollection<Person> people = People("a", "b");
        (DataGrid grid, HeadlessWindow window) = Show(people);
        Edit(grid, window, people[0], "typed");

        grid.IsEnabled = false;
        DoEvents();

        True(View(grid).IsEditingItem, "the edit ended");
    }
}
