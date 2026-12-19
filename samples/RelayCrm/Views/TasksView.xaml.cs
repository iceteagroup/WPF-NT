// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>The tasks view: binds to <see cref="TasksViewModel"/>; double-click or Enter edits a task, Delete deletes it.</summary>
public partial class TasksView : UserControl
{
    public TasksView()
    {
        InitializeComponent();
    }

    private TasksViewModel Model => DataContext as TasksViewModel;

    private void list_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (list.SelectedItem is not null && e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(list, d) is ListViewItem
            && e.OriginalSource is not CheckBox)
        {
            Model?.EditCommand.Execute(list.SelectedItem);
        }
    }

    private void list_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (list.SelectedItem is null || Model is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Model.EditCommand.Execute(list.SelectedItem);
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            Model.DeleteCommand.Execute(list.SelectedItem);
        }
    }
}
