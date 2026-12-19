// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>A company's page: binds to <see cref="CompanyDetailViewModel"/>; the rows' double-clicks go to its commands.</summary>
public partial class CompanyDetailView : UserControl
{
    public CompanyDetailView()
    {
        InitializeComponent();
        Tones.AddStageTones(colContactStage.ToneMap);
        Tones.AddDealStageTones(colDealStage.ToneMap);
        Tones.AddTaskStatusTones(colTaskStatus.ToneMap);
        SizeChanged += (s, e) => kpis.Columns = e.NewSize.Width < 700 ? 2 : 4;
        SizeChanged += (s, e) => kpis.Height = kpis.Columns == 2 ? 240 : 132;
    }

    private CompanyDetailViewModel Model => DataContext as CompanyDetailViewModel;

    private void contactsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Model?.OpenContactCommand.Execute(contactsGrid.SelectedItem);

    private void dealsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Model?.OpenDealCommand.Execute(dealsGrid.SelectedItem);

    private void tasksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Model?.OpenTaskCommand.Execute(tasksGrid.SelectedItem);
}
