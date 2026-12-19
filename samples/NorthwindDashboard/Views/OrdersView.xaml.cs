// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NorthwindDashboard.Controls;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Status filters with counts, search, the advanced rule builder and drill-down from other views.</summary>
public partial class OrdersView : DashboardView
{
    public OrdersView()
    {
        ViewModel = new OrdersViewModel();
        InitializeComponent();
        Model.PropertyChanged += Model_PropertyChanged;
        emptyState.TargetControl = ordersGrid;
        colActions.Actions.Add(new CardAction { Name = "view", Text = "View order", Icon = DashboardStyle.IconSvg("eye") });
        colActions.Actions.Add(new CardAction { Name = "ship", Text = "Mark as shipped", Icon = DashboardStyle.IconSvg("ship") });
        foreach (FilterChip chip in Model.Statuses)
        {
            statusFilter.Items.Add(new Segment { Text = chip.Text, Value = chip.Value });
        }

        statusFilter.SelectedIndex = 0;
        Model.Query = queryBuilder.Root;
    }

    private OrdersViewModel Model => (OrdersViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        if (queryBuilder.Fields.Count == 0)
        {
            Model.CreateQueryFields(queryBuilder.Fields);
        }

        ordersGrid.UnselectAll();
        SyncStatus();
    }

    // The chip counts and selection follow the view model.
    private void SyncStatus()
    {
        for (int i = 0; i < Model.Statuses.Count && i < statusFilter.Items.Count; i++)
        {
            statusFilter.Items[i].Count = Model.Statuses[i].Count;
        }

        int selected = Model.Statuses.ToList().IndexOf(Model.SelectedStatus);
        if (statusFilter.SelectedIndex != selected)
        {
            statusFilter.SelectedIndex = selected;
        }
    }

    private void statusFilter_SelectionChanged(object sender, EventArgs e)
    {
        if (statusFilter.SelectedIndex >= 0 && statusFilter.SelectedIndex < Model.Statuses.Count)
        {
            Model.SelectedStatus = Model.Statuses[statusFilter.SelectedIndex];
        }
    }

    private void queryBuilder_QueryChanged(object sender, EventArgs e) => Model.ApplyQuery();

    private void queryCard_ToolClick(object sender, ToolClickEventArgs e)
    {
        if (e.Tool.Key == "reset")
        {
            queryBuilder.Root.Rules.Clear();
            queryBuilder.Root.Groups.Clear();
            Model.ApplyQuery();
        }
    }

    private void emptyState_ActionClick(object sender, EventArgs e)
    {
        queryBuilder.Root.Rules.Clear();
        queryBuilder.Root.Groups.Clear();
        Model.ClearFiltersCommand.Execute(null);
    }

    private void colCustomer_AvatarClick(object sender, DataGridViewVisualCellEventArgs e) => Model.OpenCustomerCommand.Execute(e.DataBoundItem);

    private void colSalesRep_AvatarClick(object sender, DataGridViewVisualCellEventArgs e) => Model.OpenSalesRepCommand.Execute(e.DataBoundItem);

    private void colActions_ActionClick(object sender, DataGridViewVisualCellEventArgs e)
    {
        if (e.Action?.Name == "view")
        {
            Model.OpenOrderCommand.Execute(e.DataBoundItem);
        }
        else
        {
            Model.ShipCommand.Execute(e.DataBoundItem);
        }
    }

    /// <summary>
    /// The responsive properties dock the status chips on top on Tablet and Phone, and make the search box fill the row
    /// (Dock = Fill); the toolbar row grows to make room (the Wisej OrdersView handler).
    /// </summary>
    protected override void OnResponsiveProfileChanged(ResponsiveProfileChangedEventArgs e)
    {
        base.OnResponsiveProfileChanged(e);
        toolbarRow.Height = new GridLength(e.CurrentProfile switch { Responsive.Phone => 124, Responsive.Tablet => 92, _ => 60 });
        bool fill = !e.IsDefault;
        searchBox.Width = fill ? double.NaN : 272;
        searchBox.HorizontalAlignment = fill ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        searchBox.Margin = new Thickness(0, 0, fill ? 8 : 12, 0);
        statusFilter.VerticalAlignment = fill ? VerticalAlignment.Top : VerticalAlignment.Center;
        statusFilter.Margin = new Thickness(0, 0, 0, fill ? 4 : 0);
        toolbar.Margin = fill ? new Thickness(8, 4, 8, 4) : new Thickness(8);
        advancedButton.VerticalAlignment = searchBox.VerticalAlignment = fill ? VerticalAlignment.Bottom : VerticalAlignment.Center;
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OrdersViewModel.Rows) or nameof(OrdersViewModel.SelectedStatus))
        {
            SyncStatus();
        }

        if (e.PropertyName == nameof(OrdersViewModel.ShowQuery))
        {
            queryRow.Height = new GridLength(Model.ShowQuery ? 300 : 0);
        }
    }

    private void ordersGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ordersGrid.SelectedItem is OrderRow row)
        {
            Model.OpenOrderCommand.Execute(row);
        }
    }
}
