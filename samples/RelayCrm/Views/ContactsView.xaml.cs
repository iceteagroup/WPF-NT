// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>The contacts list's view: binds to <see cref="ContactsViewModel"/>; the keys, double-click and the column chooser are its own.</summary>
public partial class ContactsView : UserControl
{
    public ContactsView()
    {
        InitializeComponent();
        Tones.AddStageTones(colStage.ToneMap);
        DataContextChanged += (s, e) =>
        {
            if (e.NewValue is ContactsViewModel model)
            {
                ViewHelpers.BindQuickFilters(quickFilter, model.QuickFilters, model.QuickFilterCounts);
            }
        };
        Loaded += (s, e) => searchBox.Focus();
    }

    private ContactsViewModel Model => DataContext as ContactsViewModel;

    private void grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (grid.SelectedItem is not null && e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow)
        {
            Model?.OpenCommand.Execute(grid.SelectedItem);
        }
    }

    private void grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (grid.SelectedItem is null || Model is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Model.OpenCommand.Execute(grid.SelectedItem);
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            Model.DeleteCommand.Execute(grid.SelectedItem);
        }
    }

    private void columnsButton_Click(object sender, RoutedEventArgs e) => ViewHelpers.ShowColumnMenu(columnsButton, grid, colName);

    private void emptyState_ActionClick(object sender, EventArgs e) => Model?.ClearFiltersCommand.Execute(null);
}
