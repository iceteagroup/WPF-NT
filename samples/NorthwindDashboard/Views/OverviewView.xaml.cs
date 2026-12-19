// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Headline metrics, revenue trend, category mix, top products, recent orders and order activity.</summary>
public partial class OverviewView : DashboardView, IAutomationData
{
    /// <summary>The headline metrics, for an agent (the MCP tool <c>data</c>): one row per KPI tile.</summary>
    AutomationDataPage IAutomationData.GetData(int offset, int limit)
    {
        KpiModel[] kpis = [Model.RevenueKpi, Model.OrdersKpi, Model.AverageKpi, Model.OnTimeKpi];
        var rows = kpis.Skip(offset).Take(limit)
            .Select(k => (IReadOnlyList<object>)new object[] { k.Title, k.Value, k.TrendText, k.Caption })
            .ToList();
        return new AutomationDataPage(["Kpi", "Value", "Trend", "Caption"], rows, kpis.Length)
        {
            Details = new Dictionary<string, object> { ["kind"] = "kpis", ["period"] = Dashboard?.Period?.Name, ["range"] = Dashboard?.Period?.RangeText },
        };
    }

    private readonly ChartSeries _comparison;

    public OverviewView()
    {
        ViewModel = new OverviewViewModel();
        InitializeComponent();
        _comparison = revenueChart.Series[1];
    }

    private OverviewViewModel Model => (OverviewViewModel)ViewModel;

    /// <summary>Fills what the controls take as collections: the chart series and axes, the feed, the meters.</summary>
    protected override void OnRefreshed()
    {
        var period = Dashboard.Period;

        // A single series needs no legend; the comparison is removed, not hidden, when no earlier data exists.
        bool compare = period.HasComparison;
        if (compare && !revenueChart.Series.Contains(_comparison))
        {
            revenueChart.Series.Add(_comparison);
        }
        else if (!compare)
        {
            revenueChart.Series.Remove(_comparison);
        }

        revenueChart.Legend = compare ? ChartLegend.Top : ChartLegend.Hidden;
        revenueChart.YAxis.Format = "N0";
        revenueChart.YAxis.Min = 0;
        revenueChart.YAxis.Max = SalesAnalytics.NiceMaximum(Model.RevenueTrend.Max(t => Math.Max(t.Revenue, compare ? t.PreviousRevenue : 0)));
        revenueChart.DataSource = Model.RevenueTrend;

        categoryChart.DataSource = Model.Categories;
        categoryChart.YAxis.Format = "N0";
        categoryChart.YAxis.Min = 0;
        categoryChart.YAxis.Max = SalesAnalytics.NiceMaximum((double)Model.Categories.Max(c => c.Revenue));

        colShare.Maximum = Math.Max(1, Math.Ceiling(Model.Products.Max(r => r.Share) / 5) * 5);
        colChange.Visibility = Model.ShowChange ? Visibility.Visible : Visibility.Collapsed;
        productsGrid.UnselectAll();

        FillActivity();

        if (ordersHeatmap.DataSource != Model.DailyOrders)
        {
            ordersHeatmap.SetDateRange(Dashboard.AsOf.AddDays(-364), Dashboard.AsOf);
            ordersHeatmap.DataSource = Model.DailyOrders;
        }

        stagesMeter.Maximum = Math.Max(1, Model.OpenCount);
        stagesMeter.Value = Model.OpenCount;
        stagesMeter.Segments.Clear();
        stagesMeter.Segments.Add(new MeterSegment("New", Model.StageNew, MeterTone.Neutral));
        stagesMeter.Segments.Add(new MeterSegment("Picking", Model.StagePicking, MeterTone.Primary));
        stagesMeter.Segments.Add(new MeterSegment("Packed", Model.StagePacked, MeterTone.Success));
        stagesMeter.ValueText = Model.StageNew + " new · " + Model.StagePicking + " picking · " + Model.StagePacked + " packed";

        dueMeter.Maximum = Math.Max(1, Model.OpenCount);
        dueMeter.Value = Model.DueSoon;
    }

    private void FillActivity()
    {
        activityTimeline.Items.Clear();
        foreach (TimelineEntry entry in Model.Activity)
        {
            activityTimeline.Items.Add(entry.ToItem());
        }

        activityTimeline.HasMoreItems = Model.HasMoreActivity;
    }

    private void Kpi_Click(object sender, EventArgs e)
    {
        if (sender is FrameworkElement { Tag: KpiModel kpi } && kpi.Command?.CanExecute(null) == true)
        {
            kpi.Command.Execute(null);
        }
    }

    private void revenueCard_ToolClick(object sender, ToolClickEventArgs e)
    {
        if (e.Tool.Key == "export")
        {
            revenueChart.ExportImage(ChartImageFormat.Png, "northwind-revenue");
        }
    }

    private void categoryChart_PointClick(object sender, SeriesPointEventArgs e)
    {
        if (e.Point.Tag is CategorySales sales)
        {
            Dashboard?.Navigate(DashboardArea.Products, sales.Category);
        }
    }

    private void productsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (productsGrid.SelectedItem is ProductRow row)
        {
            Model.OpenProductCommand.Execute(row);
        }
    }

    private void activityTimeline_ItemClick(object sender, TimelineItemEventArgs e)
    {
        switch (e.Item.Tag)
        {
            case Order order:
                Model.OpenOrderCommand.Execute(order);
                break;
            case Product product:
                Dashboard?.Navigate(DashboardArea.Products, product);
                break;
        }
    }

    private void activityTimeline_LoadMore(object sender, EventArgs e)
    {
        Model.LoadMoreCommand.Execute(null);
        FillActivity();
    }

    private void ordersHeatmap_CellClick(object sender, HeatmapCellEventArgs e) => Dashboard?.Navigate(DashboardArea.Orders, e.Date);
}
