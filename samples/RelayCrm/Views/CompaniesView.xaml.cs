// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>
/// The companies list's view: binds to <see cref="CompaniesViewModel"/>. A header click sorts every matching company in the
/// view model (not only the page), so the grid's own sorting is replaced and only its glyph shown.
/// </summary>
public partial class CompaniesView : UserControl
{
    public CompaniesView()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (e.NewValue is CompaniesViewModel model)
            {
                ViewHelpers.BindQuickFilters(quickFilter, model.QuickFilters, model.QuickFilterCounts);
            }
        };
        Loaded += (s, e) => searchBox.Focus();
    }

    private CompaniesViewModel Model => DataContext as CompaniesViewModel;

    private void grid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (Model is null)
        {
            return;
        }

        Model.SortBy(e.Column.SortMemberPath);
        foreach (DataGridColumn column in grid.Columns)
        {
            column.SortDirection = column.SortMemberPath == Model.SortProperty ? Model.SortDirection : null;
        }
    }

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
