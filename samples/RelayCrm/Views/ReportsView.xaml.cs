// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>The reports view: binds to <see cref="ReportsViewModel"/>; sets the charts' value axes and sends their clicks to the drill-down.</summary>
public partial class ReportsView : UserControl
{
    private ReportsViewModel _model;

    public ReportsView()
    {
        InitializeComponent();
        foreach (ChartView chart in new[] { forecastChart, winLossChart, reasonsChart, activityChart, sourcesChart })
        {
            chart.YAxis.Min = 0;
            chart.YAxis.Gridlines = true;
            chart.YAxis.Format = chart == forecastChart ? "C0" : "N0";
        }

        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= Model_PropertyChanged;
            }

            _model = e.NewValue as ReportsViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += Model_PropertyChanged;
                FitAxes();
            }
        };
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e) => FitAxes();

    // Round maximums on the value axes (ChartColors.NiceMax; whole numbers for counts).
    private void FitAxes()
    {
        forecastChart.YAxis.Max = ChartColors.NiceMax(_model.ForecastChart.Select(r => r.Value));
        winLossChart.YAxis.Max = ChartColors.NiceMax(_model.WinLossChart.SelectMany(r => new[] { r.Value, r.Previous }), true);
        reasonsChart.YAxis.Max = ChartColors.NiceMax(_model.ReasonsChart.Select(r => r.Value), true);
        activityChart.YAxis.Max = ChartColors.NiceMax(_model.Activity.Select(r => (double)r.Total), true);
        sourcesChart.YAxis.Max = ChartColors.NiceMax(_model.SourcesChart.Select(r => r.Value), true);
    }

    private void chart_PointClick(object sender, SeriesPointEventArgs e) => _model?.DrillDown(e.Point?.Tag, e.SeriesIndex);
}
