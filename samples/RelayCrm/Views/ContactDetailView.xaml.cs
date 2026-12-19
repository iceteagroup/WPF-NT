// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>A contact's page: binds to <see cref="ContactDetailViewModel"/>; the card and row clicks go to its commands.</summary>
public partial class ContactDetailView : UserControl
{
    public ContactDetailView()
    {
        InitializeComponent();
        Tones.AddTaskStatusTones(colTaskStatus.ToneMap);
        dealsList.DisplayMembers.Title = "Title";
        dealsList.DisplayMembers.Description = "Description";
        dealsList.DisplayMembers.Meta = "Meta";
        dealsList.DisplayMembers.Icon = "Icon";
        dealsList.DisplayMembers.IconTone = "IconTone";
        dealsList.DisplayMembers.Badge = "Badge";
        dealsList.DisplayMembers.BadgeTone = "BadgeTone";
    }

    private ContactDetailViewModel Model => DataContext as ContactDetailViewModel;

    private void dealsList_ItemClick(object sender, ActionCardListItemEventArgs e) => Model?.OpenDealCommand.Execute(e.DataItem);

    private void tasksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Model?.OpenTaskCommand.Execute(tasksGrid.SelectedItem);
}
