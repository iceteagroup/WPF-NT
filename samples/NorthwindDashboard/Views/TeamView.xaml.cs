// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>The organization chart, a profile with a radar against the team average, top customers and the leaderboard.</summary>
public partial class TeamView : DashboardView
{
    public TeamView()
    {
        ViewModel = new TeamViewModel();
        InitializeComponent();
        Model.PropertyChanged += Model_PropertyChanged;
    }

    private TeamViewModel Model => (TeamViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        if (orgChart.Nodes.Count == 0)
        {
            foreach (OrgNodeModel node in Model.Nodes)
            {
                orgChart.Nodes.Add(new OrgNode { Id = node.Id, ParentId = node.ParentId, Text = node.Text, SubText = node.SubText, Tone = node.Tone, Tag = node.Employee });
            }
        }
        else
        {
            foreach (OrgNode node in orgChart.Nodes)
            {
                node.Tone = Model.Nodes.First(n => n.Id == node.Id).Tone;
            }
        }

        colShare.Maximum = Math.Max(1, Math.Ceiling(Model.Rows.Max(r => r.Share) / 5) * 5);
        FillCustomers();
        SyncSelection();
        UpdateChangeColumn();
    }

    protected override void OnResponsiveProfileChanged(ResponsiveProfileChangedEventArgs e)
    {
        base.OnResponsiveProfileChanged(e);
        UpdateChangeColumn();
    }

    // The comparison column is hidden without a comparison period.
    private void UpdateChangeColumn() => colChange.Visibility = Model.ShowChange ? Visibility.Visible : Visibility.Collapsed;

    private void FillCustomers()
    {
        customersGroup.Items.Clear();
        foreach (AvatarItem item in Model.TopCustomers)
        {
            customersGroup.Items.Add(item);
        }

        radarChart.YAxis.Min = 0;
        radarChart.YAxis.Max = 100;
    }

    private void orgChart_NodeClick(object sender, OrgNodeEventArgs e) => Model.SelectCommand.Execute(e.Node.Tag);

    private void customersGroup_ItemClick(object sender, AvatarItemEventArgs e)
    {
        if (e.Item.Tag is Data.Customer customer)
        {
            Dashboard.Navigate(Data.DashboardArea.Customers, customer);
        }
    }

    private void customersGroup_OverflowClick(object sender, EventArgs e) => Model.ShowOrdersCommand.Execute(null);

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TeamViewModel.TopCustomers))
        {
            FillCustomers();
        }

        if (e.PropertyName is nameof(TeamViewModel.Selected) or nameof(TeamViewModel.Rows))
        {
            SyncSelection();
        }
    }

    private void SyncSelection()
    {
        EmployeeRow row = Model.Rows.FirstOrDefault(r => r.Employee == Model.Selected);
        if (row is not null && leaderboardGrid.SelectedItem != row)
        {
            leaderboardGrid.SelectedItem = row;
        }
    }

    private void leaderboardGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (leaderboardGrid.SelectedItem is EmployeeRow row && row.Employee != Model.Selected)
        {
            Model.SelectCommand.Execute(row);
        }
    }
}
