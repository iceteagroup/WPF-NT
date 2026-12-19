// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class KpiPanelTests : VisualTest
{
    [Test]
    public void PropertiesAndActivation()
    {
        var card = new KpiPanel { Title = "REVENUE", Value = "$284k", Trend = 12.8m, Icon = "missing-icon", Width = 270, Height = 160 };
        var window = Host(new StackPanel { Children = { card } }, 300, 180);
        Equal("▲ 12.8", card.TrendText);
        Equal("REVENUE. $284k. 12.8", AutomationProperties.GetName(card));
        card.Trend = -2.4m;
        card.TrendFormat = "0.0;0.0;0";
        Equal("▼ 2.4", card.TrendText);
        Throws<ArgumentException>(() => card.ProgressValue = -1);
        Throws<ArgumentException>(() => card.Maximum = 0);

        int values = 0, clicks = 0, icons = 0;
        card.ValueChanged += (_, _) => values++;
        card.Click += (_, _) => clicks++;
        card.IconClick += (_, _) => icons++;
        card.Value = "$290k";
        card.Value = "$290k";
        Equal(1, values);

        ClickAt(window, card, new Point(50, 130));
        Equal(0, clicks);
        card.Clickable = true;
        True(card.Focusable);
        ClickAt(window, card, new Point(50, 130));
        Equal(1, clicks);
        True(card.IsKeyboardFocused);
        Press(window, Key.Enter);
        Equal(2, clicks);

        Rect icon = card.IconBounds;
        False(icon.IsEmpty);
        ClickAt(window, card, new Point(icon.X + (icon.Width / 2), icon.Y + (icon.Height / 2)));
        Equal(1, icons);
        Equal(2, clicks);
    }

    [Test]
    public void ChartSeriesFeedsSparkline()
    {
        var card = new KpiPanel { Visual = KpiVisual.Sparkline, SparklineValues = [1, 2] };
        var series = new ChartSeries { ChartType = ChartType.Bar };
        series.Points.Add(new ChartPoint { Value = 3 });
        card.ChartSeries = series;
        Equal("1 sample. Latest value: 3.", AutomationProperties.GetHelpText(card));
        series.Points.Add(new ChartPoint { Value = 5 });
        Equal("2 samples. Latest value: 5.", AutomationProperties.GetHelpText(card));
        card.ChartSeries = null;
        Equal("1,2", string.Join(",", card.SparklineValues));
        card.ResetSparklineValues();
        Equal(0, card.SparklineValues.Length);
    }

    [Test]
    public void Snapshot()
    {
        Snap("KpiPanel", 600, 400, () =>
        {
            var line = new ChartSeries { ChartType = ChartType.Line };
            foreach (double v in new double[] { 24, 29, 27, 38, 36, 42, 47, 45, 58, 62 })
            {
                line.Points.Add(new ChartPoint { Value = v });
            }

            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            grid.Children.Add(new KpiPanel
            {
                Title = "REVENUE", Value = "$284k", Caption = "Year to date", Trend = 12.8m, TrendFormat = "+0.0'%'", AccentPosition = KpiAccentPosition.Top,
                Visual = KpiVisual.Sparkline, ChartSeries = line, Margin = new Thickness(0, 0, 18, 18), Height = 160,
            });
            grid.Children.Add(new KpiPanel
            {
                Title = "SERVICE UPTIME", Value = "99.9%", Caption = "Last 30 days", Trend = 0.3m, TrendFormat = "+0.0'%'", Tone = KpiTone.Success, AccentPosition = KpiAccentPosition.Top,
                Visual = KpiVisual.Sparkline, SparklineValues = [86, 90, 89, 92, 96, 95, 97, 98, 97, 99], Margin = new Thickness(0, 0, 0, 18), Height = 160,
            });
            grid.Children.Add(new KpiPanel
            {
                Title = "OPEN INCIDENTS", Value = "7", Caption = "2 critical", Trend = -3m, Tone = KpiTone.Danger, AccentPosition = KpiAccentPosition.Left, Icon = "chart",
                Visual = KpiVisual.ProgressBar, ProgressValue = 35, Margin = new Thickness(0, 0, 18, 0), Height = 160,
            });
            grid.Children.Add(new KpiPanel
            {
                Title = "CAPACITY", Value = "72%", Trend = 0m, Tone = KpiTone.Warning, Visual = KpiVisual.Gauge, ProgressValue = 72, Height = 160,
            });
            return grid;
        });
    }
}
