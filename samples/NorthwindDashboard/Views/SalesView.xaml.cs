// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using NorthwindDashboard.Data;
using System.Windows.Input;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Category revenue over time with its table, the revenue bridge, top countries, the product mix and revenue per bucket.</summary>
public partial class SalesView : DashboardView
{
    public SalesView()
    {
        ViewModel = new SalesViewModel();
        InitializeComponent();
    }

    private SalesViewModel Model => (SalesViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        // The comparison columns are hidden when the period has no comparison (and by the Tablet / Phone profiles).
        Visibility compare = Model.HasComparison ? Visibility.Visible : Visibility.Collapsed;
        colCategoryChange.Visibility = compare;
        colPeriodChange.Visibility = compare;
        if (Controls.Responsive.ActiveProfile == Controls.Responsive.Default)
        {
            colPeriodPrevious.Visibility = compare;
        }

        FillCharts();
        categoryGrid.UnselectAll();
        periodGrid.UnselectAll();
    }

    /// <summary>The stacked category series (one per category, fixed palette slots), the bridge and the axes.</summary>
    private void FillCharts()
    {
        var period = Dashboard.Period;
        categoryTrendChart.Series.Clear();
        int slot = 0;
        foreach (var category in Model.CategoryTrend)
        {
            var series = new ChartSeries
            {
                Name = category.Name,
                ChartType = ChartType.StackedColumn,
                Color = DashboardStyle.CategoryColor(category.Category),
                LabelFormat = "{0:C0}",
                Visible = !Model.IsHidden(category.Name)
            };
            for (int i = 0; i < period.Buckets.Count; i++)
            {
                series.Points.Add(new ChartPoint { Category = period.Buckets[i].Label, Value = category.Trend[i], Tag = category });
            }

            categoryTrendChart.Series.Add(series);
            slot++;
        }

        Rescale();
        bridgeChart.YAxis.Format = "N0";
        bridgeChart.YAxis.Min = 0;
        bridgeChart.YAxis.Max = Model.BridgeMaximum > 0 ? Model.BridgeMaximum : null;
        ChartSeries bridge = bridgeChart.Series[0];
        bridge.Points.Clear();
        foreach (BridgeStep step in Model.Bridge)
        {
            bridge.Points.Add(new ChartPoint { Category = step.Category, Value = step.Value, IsTotal = step.IsTotal, Tag = step.Tag });
        }

        countriesChart.DataSource = Model.Countries;
        mixChart.DataSource = Model.Mix;
        countriesChart.YAxis.Format = "N0";
        countriesChart.YAxis.Min = 0;
        countriesChart.YAxis.Max = SalesAnalytics.NiceMaximum(Model.Countries.Count == 0 ? 0 : (double)Model.Countries.Max(c => c.Revenue));
    }

    // The axis fits the visible categories.
    private void Rescale()
    {
        var visible = categoryTrendChart.Series.Where(s => s.Visible).ToArray();
        int buckets = visible.Length == 0 ? 0 : visible.Max(s => s.Points.Count);
        double max = Enumerable.Range(0, buckets).Select(i => visible.Sum(s => i < s.Points.Count ? s.Points[i].Value : 0)).DefaultIfEmpty(0).Max();
        categoryTrendChart.YAxis.Format = "N0";
        categoryTrendChart.YAxis.Min = 0;
        categoryTrendChart.YAxis.Max = SalesAnalytics.NiceMaximum(max);
    }

    private void categoryTrendChart_LegendItemClick(object sender, SeriesPointEventArgs e)
    {
        Model.ToggleCategory(e.Series.Name);
        e.Series.Visible = !Model.IsHidden(e.Series.Name);
        Rescale();
    }

    private void categoryTrendCard_ToolClick(object sender, Controls.ToolClickEventArgs e)
    {
        if (e.Tool.Key == "export")
        {
            categoryTrendChart.ExportImage(ChartImageFormat.Png, "northwind-category-revenue");
        }
    }

    private void countriesChart_PointClick(object sender, SeriesPointEventArgs e)
    {
        if (e.Point.Tag is CountrySales country)
        {
            Dashboard?.Navigate(DashboardArea.Customers, country.Country);
        }
    }

    private void mixChart_PointClick(object sender, SeriesPointEventArgs e)
    {
        if (e.Point.Tag is MixItem item)
        {
            Dashboard?.Navigate(DashboardArea.Products, item.Product);
        }
    }

    private void categoryGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (categoryGrid.SelectedItem is CategoryRow row)
        {
            Model.OpenCategoryCommand.Execute(row);
        }
    }
}
