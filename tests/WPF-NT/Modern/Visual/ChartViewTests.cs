// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

public sealed class ChartViewTests : VisualTest
{
    private static ChartView CreateChart(ChartType type, double width = 520, double height = 300)
    {
        var chart = new ChartView
        {
            Title = type + " chart",
            Width = width,
            Height = height,
            DataSource = new[]
            {
                new { Month = "Apr", Current = 52d, Target = 57d },
                new { Month = "May", Current = 68d, Target = 62d },
                new { Month = "Jun", Current = 63d, Target = 72d },
                new { Month = "Jul", Current = 81d, Target = 77d },
                new { Month = "Aug", Current = 93d, Target = 85d },
            },
        };

        chart.Series.Add(new ChartSeries { Name = "Current", ChartType = type, ValueMember = "Current", CategoryMember = "Month" });
        if (!new[] { ChartType.Pie, ChartType.Donut, ChartType.Funnel, ChartType.Treemap, ChartType.PolarArea }.Contains(type))
        {
            chart.Series.Add(new ChartSeries { Name = "Target", ChartType = type, ValueMember = "Target", CategoryMember = "Month", Tone = ChartTone.Success });
        }

        return chart;
    }

    /// <summary>The series of the Wisej gallery sample for a chart type (gallery.js chartSeries).</summary>
    private static ChartView GalleryChart(ChartType type, string title)
    {
        static ChartSeries Series(string name, ChartType type, double[] values, ChartTone tone = ChartTone.Primary, string[] categories = null)
        {
            categories ??= ["Apr", "May", "Jun", "Jul", "Aug"];
            var series = new ChartSeries { Name = name, ChartType = type, Tone = tone, FillOpacity = 0.18 };
            for (int i = 0; i < values.Length; i++)
            {
                series.Points.Add(new ChartPoint { Category = categories[i], Value = values[i] });
            }

            return series;
        }

        var chart = new ChartView { Title = title + " chart", Animated = false };
        List<ChartSeries> result = [Series("Current", type, [52, 68, 63, 81, 93])];
        if (type is ChartType.Line or ChartType.Area or ChartType.Column or ChartType.StackedColumn or ChartType.Stacked100)
        {
            result.Add(Series("Target", type, [58, 62, 72, 77, 85], ChartTone.Success));
        }

        if (type is ChartType.Pie or ChartType.Donut or ChartType.PolarArea or ChartType.Treemap)
        {
            result = [Series("Revenue mix", type, [48, 28, 16, 8], ChartTone.Primary, ["Product", "Cloud", "Support", "Services"])];
        }

        if (type == ChartType.Donut)
        {
            result[0].CenterText = "100%";
        }

        if (type == ChartType.Radar)
        {
            string[] spokes = ["Quality", "Speed", "Cost", "Scale", "Support"];
            result = [Series("Current", type, [92, 78, 72, 86, 95], ChartTone.Primary, spokes), Series("Target", type, [85, 90, 85, 80, 88], ChartTone.Success, spokes)];
            chart.YAxis.Min = 0;
            chart.YAxis.Max = 100;
        }

        if (type is ChartType.Scatter or ChartType.Bubble)
        {
            result[0].Points.Clear();
            double[] values = [18, 42, 35, 64, 56, 84, 72];
            for (int i = 0; i < values.Length; i++)
            {
                result[0].Points.Add(new ChartPoint { Category = "Team " + (i + 1), Value = values[i], X = 10 + (i * 13), Y = values[i], Size = 5 + (i * 5) });
            }
        }

        if (type == ChartType.Waterfall)
        {
            result = [Series("Operating result", type, [100, 30, -18, -9, 103], ChartTone.Primary, ["Opening", "Revenue", "Costs", "Tax", "Closing"])];
            result[0].Points[0].IsTotal = result[0].Points[4].IsTotal = true;
        }

        if (type is ChartType.Candlestick or ChartType.RangeArea)
        {
            for (int i = 0; i < result[0].Points.Count; i++)
            {
                ChartPoint point = result[0].Points[i];
                point.Low = point.Value - 12;
                point.High = point.Value + 14;
                point.Open = point.Value + (i % 2 == 1 ? 7 : -5);
                point.Close = point.Value + (i % 2 == 1 ? -4 : 8);
            }
        }

        if (type == ChartType.Funnel)
        {
            result = [Series("Sales pipeline", type, [1200, 850, 520, 280], ChartTone.Primary, ["Visitors", "Leads", "Qualified", "Customers"])];
        }

        if (type == ChartType.Heatmap)
        {
            var activity = new ChartSeries { Name = "Activity", ChartType = type };
            for (int day = 1; day <= 5; day++)
            {
                for (int hour = 6; hour <= 18; hour++)
                {
                    activity.Points.Add(new ChartPoint { X = hour, Y = day, Value = ((hour * 3) + (day * 7)) % 29, Category = $"Day {day} · {hour}:00" });
                }
            }

            result = [activity];
        }

        foreach (ChartSeries series in result)
        {
            chart.Series.Add(series);
        }

        return chart;
    }

    [Test]
    public void DataBindingAndFormatting()
    {
        ChartView chart = CreateChart(ChartType.Line);
        ChartPoint[][] points = chart.RenderedPoints;
        Equal(2, points.Length);
        Equal(5, points[0].Length);
        Equal("May", points[0][1].Category);
        Equal(68.0, points[0][1].Value);
        Equal(string.Format("{0:N2}", 1234.5), ChartView.FormatValue(1234.5, new ChartAxis { Format = "N" }));
        Equal(string.Format("{0:N0}", 25d) + "%", ChartView.FormatValue(0.25, new ChartAxis { Format = "P0" }));
        Throws<ArgumentOutOfRangeException>(() => new ChartAxis { Max = 1 }.Min = 2);
        Throws<ArgumentOutOfRangeException>(() => new ChartSeries().InnerRadius = 1);
        Throws<FormatException>(() => new ChartSeries().LabelFormat = "{5}");
        Throws<ArgumentException>(() => chart.Legend = (ChartLegend)17);

        // Observable sources and model edits refresh the points.
        var rows = new ObservableCollection<object> { new { Month = "Jan", Current = 1d, Target = 2d } };
        chart.DataSource = rows;
        Equal(1, chart.RenderedPoints[0].Length);
        rows.Add(new { Month = "Feb", Current = 3d, Target = 4d });
        Equal(2, chart.RenderedPoints[0].Length);
        chart.Series[0].ValueMember = "Missing";
        Equal(0.0, chart.RenderedPoints[0][0].Value);
        chart.DataSource = new[] { new { Month = "Jan", Current = "x" } };
        chart.Series[0].ValueMember = "Current";
        True(chart.DataError is not null);
    }

    [Test]
    public void PointClickTooltipAndLegend()
    {
        ChartView chart = CreateChart(ChartType.Column);
        var window = Host(new StackPanel { Children = { chart } }, 520, 300);
        SeriesPointEventArgs clicked = null, legend = null;
        ChartTooltipEventArgs tooltip = null;
        chart.PointClick += (_, e) => clicked = e;
        chart.LegendItemClick += (_, e) => legend = e;
        chart.TooltipShowing += (_, e) =>
        {
            tooltip = e;
            e.Text = "Custom\nline";
        };

        var column = chart.HitRegions.First(h => h.Kind == "point" && h.Series == 0 && h.Index == 3);
        Point at = new(column.Center.X, column.Center.Y + 10);
        MoveTo(window, chart, at);
        True(tooltip is not null);
        Equal(3, tooltip.PointIndex);
        Equal("Custom|line", string.Join("|", chart.TooltipLines));
        ClickAt(window, chart, at);
        True(clicked is not null);
        Equal("Jul", clicked.Point.Category);
        Equal(0, clicked.SeriesIndex);

        var entry = chart.HitRegions.First(h => h.Kind == "legend" && h.Series == 1);
        ClickAt(window, chart, entry.Center);
        True(legend is not null);
        Equal(-1, legend.PointIndex);
        False(chart.Series[1].Visible);
    }

    [Test]
    public void ZoomAndReset()
    {
        ChartView chart = CreateChart(ChartType.Line);
        chart.ZoomMode = ChartZoomMode.X;
        var window = Host(new StackPanel { Children = { chart } }, 520, 300);
        List<ChartZoomEventArgs> zooms = [];
        chart.ZoomChanged += (_, e) => zooms.Add(e);
        window.Drag(120, 150, 320, 170);
        DoEvents();
        Equal(1, zooms.Count);
        True(zooms[0].XMin is not null);
        True(zooms[0].XMin < zooms[0].XMax);
        True(zooms[0].YMin is null);
        True(chart.IsZoomed);
        Press(window, Key.Escape);
        False(chart.IsZoomed);
        Equal(2, zooms.Count);
        True(zooms[1].XMin is null);
    }

    [Test]
    public void SliceClickExplodes_KeyboardInspects()
    {
        ChartView chart = CreateChart(ChartType.Donut, 400, 300);
        var window = Host(new StackPanel { Children = { chart } }, 400, 300);
        SeriesPointEventArgs slice = null;
        chart.SliceClick += (_, e) => slice = e;
        var hit = chart.HitRegions.First(h => h.Kind == "slice" && h.Index == 2);
        ClickAt(window, chart, hit.Center);
        True(slice is not null);
        Equal("Jun", slice.Point.Category);

        int count = 0;
        chart.TooltipShowing += (_, _) => count++;
        Press(window, Key.Right);
        Press(window, Key.Right);
        True(count >= 1);
        True(chart.TooltipLines is not null || count >= 1);

        // A categorical legend entry hides its slice.
        var legend = chart.HitRegions.First(h => h.Kind == "sliceLegend" && h.Index == 0);
        int slices = chart.HitRegions.Count(h => h.Kind == "slice");
        ClickAt(window, chart, legend.Center);
        Equal(slices - 1, chart.HitRegions.Count(h => h.Kind == "slice"));
    }

    [Test]
    public void EmptyStateAndExport()
    {
        var chart = new ChartView { Width = 300, Height = 200 };
        Host(new StackPanel { Children = { chart } }, 300, 200);
        string directory = Path.Combine(SnapshotDirectory, Group);
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "ChartView.Export");
        chart.Series.Add(new ChartSeries());
        chart.ExportImage(ChartImageFormat.Svg, file);
        string svg = File.ReadAllText(file + ".svg");
        True(svg.StartsWith("<svg", StringComparison.Ordinal));
        True(svg.Contains("No data", StringComparison.Ordinal), "the empty state text is exported");

        ChartView line = CreateChart(ChartType.Line);
        Host(new StackPanel { Children = { line } }, 520, 300);
        line.ExportImage(ChartImageFormat.Svg, file + "Line");
        svg = File.ReadAllText(file + "Line.svg");
        True(svg.Contains("<path", StringComparison.Ordinal) && svg.Contains(">Aug<", StringComparison.Ordinal));
        line.ExportImage(ChartImageFormat.Png, file + "Line");
        using (FileStream stream = File.OpenRead(file + "Line.png"))
        {
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            Equal(520, frame.PixelWidth);
            Equal(300, frame.PixelHeight);
        }
    }

    [Test]
    public void Snapshot()
    {
        Snap("ChartView", 1060, 770, () =>
        {
            var grid = new UniformGrid { Columns = 2, Rows = 2 };
            grid.Children.Add(GalleryChart(ChartType.Line, "Line"));
            ChartView column = CreateChart(ChartType.Column);
            column.Annotations.Add(new ChartAnnotation { Value = 75, Text = "Goal" });
            grid.Children.Add(column);
            ChartView area = CreateChart(ChartType.Area);
            area.Series[0].Smooth = true;
            area.Series[1].LineStyle = ChartLineStyle.Dashed;
            area.Legend = ChartLegend.Bottom;
            grid.Children.Add(area);
            ChartView donut = CreateChart(ChartType.Donut);
            donut.Legend = ChartLegend.Right;
            donut.Series[0].CenterText = "357";
            grid.Children.Add(donut);
            foreach (ChartView chart in grid.Children)
            {
                chart.Width = double.NaN;
                chart.Height = double.NaN;
                chart.Animated = false;
            }

            return grid;
        });
    }

    private static readonly (ChartType Type, string Title)[] s_galleryTypes =
    [
        (ChartType.Line, "Line"), (ChartType.Area, "Area"), (ChartType.Column, "Column"), (ChartType.Bar, "Bar"),
        (ChartType.StackedColumn, "Stacked column"), (ChartType.Stacked100, "100% stacked"), (ChartType.Pie, "Pie"), (ChartType.Donut, "Donut"),
        (ChartType.Scatter, "Scatter"), (ChartType.Bubble, "Bubble"), (ChartType.Radar, "Radar"), (ChartType.PolarArea, "Polar area"),
        (ChartType.Waterfall, "Waterfall"), (ChartType.Funnel, "Funnel"), (ChartType.Candlestick, "Candlestick"), (ChartType.RangeArea, "Range area"),
        (ChartType.Treemap, "Treemap"), (ChartType.Heatmap, "Heatmap"),
    ];

    private void SnapshotTypes(string name, int from)
    {
        Snap(name, 1060, 780, () =>
        {
            var grid = new UniformGrid { Columns = 3, Rows = 3 };
            foreach ((ChartType type, string title) in s_galleryTypes.Skip(from).Take(9))
            {
                ChartView chart = GalleryChart(type, title);
                chart.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(chart);
            }

            return grid;
        });
    }

    [Test]
    public void AllTypes1_Snapshot() => SnapshotTypes("ChartView.Types1", 0);

    [Test]
    public void AllTypes2_Snapshot() => SnapshotTypes("ChartView.Types2", 9);
}
