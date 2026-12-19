// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>
/// The dashboard's view: binds to <see cref="DashboardViewModel"/>; the code-behind does what is the view's own: the
/// charts' series names and value axes after a reload, the click events of the modern controls (to the view model's
/// commands), and the reflow of the cards by width (the Wisej Reflow: 4/2/1 KPI tiles, 3/1 charts, 2/1 lists).
/// </summary>
public partial class DashboardView : UserControl
{
    private DashboardViewModel _model;

    public DashboardView()
    {
        InitializeComponent();
        tasksList.DisplayMembers.Title = "Title";
        tasksList.DisplayMembers.Description = "Description";
        tasksList.DisplayMembers.Meta = "Meta";
        tasksList.DisplayMembers.Icon = "Icon";
        tasksList.DisplayMembers.IconTone = "IconTone";
        tasksList.DisplayMembers.Badge = "Badge";
        tasksList.DisplayMembers.BadgeTone = "BadgeTone";
        foreach (ChartView chart in new[] { pipelineChart, wonChart, ownersChart })
        {
            chart.YAxis.Format = "C0";
            chart.YAxis.Min = 0;
            chart.YAxis.Gridlines = true;
        }

        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.Refreshed -= Model_Refreshed;
            }

            _model = e.NewValue as DashboardViewModel;
            if (_model is not null)
            {
                _model.Refreshed += Model_Refreshed;
                Model_Refreshed(this, EventArgs.Empty);
            }
        };
        SizeChanged += (s, e) => Reflow(e.NewSize.Width);
    }

    private void Model_Refreshed(object sender, EventArgs e)
    {
        wonChart.Series[0].Name = _model.CurrentSeriesName;
        wonChart.Series[1].Name = _model.PreviousSeriesName;
        pipelineChart.YAxis.Max = Nice(_model.Stages.Select(r => r.Value));
        wonChart.YAxis.Max = Nice(_model.Revenue.SelectMany(r => new[] { r.Value, r.Previous }));
        ownersChart.YAxis.Max = Nice(_model.Owners.Select(r => r.Value));
    }

    private static double? Nice(IEnumerable<double> values) => ChartColors.NiceMax(values);

    // Four KPI tiles and three charts in a row on a desktop, two by two and one chart per row on a tablet, one card per
    // row on a phone.
    private void Reflow(double width)
    {
        bool phone = width < 700, tablet = width < 1100;
        kpis.Columns = phone ? 1 : tablet ? 2 : 4;
        kpis.Height = 164 * (4 / kpis.Columns);
        charts.Columns = tablet ? 1 : 3;
        charts.Height = 360 * (3 / charts.Columns);
        lists.Columns = grids.Columns = phone ? 1 : 2;
        lists.Height = grids.Height = 340 * (2 / lists.Columns);
        periodLabel.Visibility = phone ? Visibility.Collapsed : Visibility.Visible;

        // On a phone the period selector goes under the greeting.
        DockPanel.SetDock(periodSelector, phone ? Dock.Bottom : Dock.Right);
        periodSelector.HorizontalAlignment = phone ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        headerPanel.Height = phone ? 84 : 40;
    }

    private void chart_PointClick(object sender, SeriesPointEventArgs e) => _model?.DrillDown(e.Point?.Tag, e.SeriesIndex);

    private void tasksList_ItemClick(object sender, ActionCardListItemEventArgs e) => _model?.OpenTaskCommand.Execute(e.DataItem);

    private void activityTimeline_ItemClick(object sender, TimelineItemEventArgs e) => _model?.OpenActivityCommand.Execute((e.DataItem as TimelineEntry)?.Tag);

    private void closingGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _model?.OpenClosingDealCommand.Execute(closingGrid.SelectedItem);

    private void accountsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => _model?.OpenAccountCommand.Execute(accountsGrid.SelectedItem);
}
