// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Countries shaded by revenue quintile, clustered customer markers, account details and the customer list.</summary>
public partial class CustomersView : DashboardView
{
    public CustomersView()
    {
        ViewModel = new CustomersViewModel();
        InitializeComponent();
        Model.PropertyChanged += Model_PropertyChanged;
        Model.RecentChanged += (s, e) => FillRecent();
        Model.PanRequested += (s, marker) =>
        {
            map.Zoom = Math.Max(map.Zoom, 6);
            map.PanTo(marker.Location);
        };
        Model.FitCountryRequested += (s, country) =>
        {
            var markers = map.Markers.Where(m => m.Tag is Data.Customer c && c.Country == country).ToArray();
            if (markers.Length > 0)
            {
                map.FitBounds(markers);
            }
        };
        if (App.OfflineMaps)
        {
            map.Provider = MapProvider.CustomTiles;
            map.TileUrlTemplate = "";
        }
    }

    private void FillRecent()
    {
        recentOrders.Items.Clear();
        foreach (TimelineEntry entry in Model.RecentOrders)
        {
            recentOrders.Items.Add(entry.ToItem());
        }
    }

    private void map_MarkerClick(object sender, MapMarkerEventArgs e)
    {
        if (e.Marker.Tag is Data.Customer customer)
        {
            Model.Select(customer);
        }
    }

    private void map_RegionClick(object sender, MapRegionEventArgs e) => Model.ShowTarget(e.FeatureId);

    private void mapCard_ToolClick(object sender, ToolClickEventArgs e) => map.FitBounds();

    private void recentOrders_ItemClick(object sender, TimelineItemEventArgs e)
    {
        if (e.Item.Tag is Data.Order order)
        {
            Model.OpenOrderCommand.Execute(order);
        }
    }

    private CustomersViewModel Model => (CustomersViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        map.Regions = Model.Regions;
        if (map.Markers.Count == 0)
        {
            foreach (MapMarker marker in Model.Markers)
            {
                map.Markers.Add(marker);
            }
        }

        SyncSelection();
        UpdateChangeColumn();
    }

    protected override void OnResponsiveProfileChanged(ResponsiveProfileChangedEventArgs e)
    {
        base.OnResponsiveProfileChanged(e);
        UpdateChangeColumn();
    }

    // The comparison column is hidden without a comparison period, and by the Phone profile.
    private void UpdateChangeColumn() =>
        colChange.Visibility = Model.ShowChange && !Responsive.ActiveProfile.Equals(Responsive.Phone) ? Visibility.Visible : Visibility.Collapsed;

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CustomersViewModel.Selected) or nameof(CustomersViewModel.Rows))
        {
            SyncSelection();
        }
    }

    private void SyncSelection()
    {
        CustomerRow row = Model.Rows.FirstOrDefault(r => r.Customer == Model.Selected);
        if (row is null)
        {
            customersGrid.UnselectAll();
            return;
        }

        if (customersGrid.SelectedItem != row)
        {
            customersGrid.SelectedItem = row;
            customersGrid.ScrollIntoView(row);
        }
    }

    private void customersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (customersGrid.SelectedItem is CustomerRow row && row.Customer != Model.Selected)
        {
            Model.SelectCommand.Execute(row);
        }
    }
}
