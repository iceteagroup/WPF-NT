// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

public sealed class SparklineTests : VisualTest
{
    [Test]
    public void RollingWindowAndValidation()
    {
        var spark = new Sparkline { MaxPoints = 3 };
        Equal(0, spark.Values.Length);
        Equal("No samples.", AutomationProperties.GetHelpText(spark));
        spark.Values = [1, 2, 3, 4, 5];
        Equal("3,4,5", string.Join(",", spark.Values));
        spark.Push(6);
        Equal("4,5,6", string.Join(",", spark.Values));
        Equal("3 samples. Latest value: 6.", AutomationProperties.GetHelpText(spark));
        spark.MaxPoints = 2;
        Equal("5,6", string.Join(",", spark.Values));
        double[] copy = spark.Values;
        copy[0] = 99;
        Equal(5.0, spark.Values[0]);
        Throws<ArgumentException>(() => spark.Values = [1, double.NaN]);
        Throws<ArgumentOutOfRangeException>(() => spark.Push(double.PositiveInfinity));
        Throws<ArgumentException>(() => spark.MaxPoints = 0);
        spark.Minimum = 0;
        Throws<ArgumentOutOfRangeException>(() => spark.Maximum = -1);
        spark.Maximum = 10;
        Throws<ArgumentOutOfRangeException>(() => spark.Minimum = 10);
        spark.Clear();
        Equal(0, spark.Values.Length);
    }

    [Test]
    public void HoverRaisesPointHover()
    {
        var spark = new Sparkline { Values = [10, 20, 30, 40, 50], Width = 200, Height = 48 };
        var window = Host(new StackPanel { Children = { spark } }, 240, 80);
        List<(int, double)> hovers = [];
        spark.PointHover += (_, e) => hovers.Add((e.Index, e.Value));
        MoveTo(window, spark, new Point(5, 20));
        MoveTo(window, spark, new Point(8, 20));
        MoveTo(window, spark, new Point(100, 20));
        MoveTo(window, spark, new Point(196, 20));
        Equal("(0, 10),(2, 30),(4, 50)", string.Join(",", hovers));
        spark.ChartType = SparklineChartType.Bar;
        DoEvents();
        Equal(0, spark.HitIndex(10));
        Equal(4, spark.HitIndex(195));
    }

    [Test]
    public void Snapshot()
    {
        Snap("Sparkline", 560, 400, () =>
        {
            (string Title, SparklineChartType Type, SparklineTone Tone, double[] Values)[] examples =
            [
                ("Line · Revenue trend", SparklineChartType.Line, SparklineTone.Primary, [15, 21, 18, 28, 25, 31, 35, 29, 38, 44, 41, 52]),
                ("Area · Active sessions", SparklineChartType.Area, SparklineTone.Success, [22, 28, 35, 31, 43, 49, 46, 58, 55, 65, 69, 74]),
                ("Bar · Weekly output", SparklineChartType.Bar, SparklineTone.Warning, [16, 24, 19, 32, 28, 38, 30, 42, 36, 47, 44, 52]),
            ];
            var panel = new StackPanel();
            foreach ((string title, SparklineChartType type, SparklineTone tone, double[] values) in examples)
            {
                panel.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x65, 0x73, 0x8A)), Margin = new Thickness(0, 0, 0, 8) });
                panel.Children.Add(new Sparkline { Values = values, ChartType = type, Tone = tone, ShowLastPoint = type != SparklineChartType.Bar, Height = 70, Margin = new Thickness(0, 0, 0, 16) });
            }

            panel.Children.Add(Row(16,
                new Sparkline { Values = [3, 8, 4, 9, 6, 12, 7], Smooth = true, Threshold = 8, Width = 160, Height = 40 },
                new Sparkline { Values = [5, -3, 4, -6, 2, 7], ChartType = SparklineChartType.Area, Tone = SparklineTone.Danger, Width = 160, Height = 40 },
                new Sparkline { Values = [5], LineColor = Colors.DeepPink, Width = 160, Height = 40 }));
            return panel;
        });
    }
}
