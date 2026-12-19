// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class RadialGaugeTests : VisualTest
{
    [Test]
    public void ValueTextAnglesAndThresholds()
    {
        var gauge = new RadialGauge();
        Equal(-90, gauge.StartAngle);
        Equal(360, gauge.SweepAngle);
        gauge.Shape = RadialGaugeShape.Arc;
        Equal(180, gauge.StartAngle);
        Equal(180, gauge.SweepAngle);
        gauge.StartAngle = 135;
        Equal(135, gauge.StartAngle);
        List<string> events = [];
        gauge.ValueChanged += (_, _) => events.Add("value");
        gauge.ThresholdCrossed += (_, e) => events.Add($"{e.From}:{e.Tone}");
        gauge.Thresholds.Add(new MeterThreshold(75, MeterTone.Warning));
        gauge.Value = 81;
        Equal("value,75:Warning", string.Join(",", events));
        Equal(string.Format("{0:P0}", 0.81), gauge.ValueText);
        Equal(MeterTone.Warning, gauge.CurrentTone);
        gauge.ValueFormat = "{0:N1} GB";
        Equal(string.Format("{0:N1} GB", 81d), gauge.ValueText);
        gauge.ValueFormat = null;
        Equal("{3:P0}", gauge.ValueFormat);
        Near(0.5, RadialGauge.FractionOf(0, -50, 50), 1e-6);
        Near(1, RadialGauge.FractionOf(500, 0, 100), 1e-6);
        Throws<ArgumentOutOfRangeException>(() => gauge.Minimum = 100);
        Throws<ArgumentException>(() => gauge.SweepAngle = 0);
        Throws<ArgumentException>(() => gauge.Value = double.NaN);
        Throws<ArgumentException>(() => gauge.ValueFormat = "{7}");
    }

    [Test]
    public void Snapshot()
    {
        Snap("RadialGauge", 640, 360, () =>
        {
            var completion = new RadialGauge { Value = 72, Label = "Completion", Tone = MeterTone.Primary, Thickness = 10, Width = 170, Height = 170 };
            var quality = new RadialGauge { Value = 96, Label = "Quality", Tone = MeterTone.Success, Shape = RadialGaugeShape.Arc, StartAngle = 135, SweepAngle = 270, Thickness = 10, Width = 170, Height = 170 };
            var capacity = new RadialGauge { Value = 48, Label = "Capacity", Tone = MeterTone.Warning, Shape = RadialGaugeShape.Arc, Thickness = 10, Width = 170, Height = 170 };
            var memory = new RadialGauge { Value = 81, Shape = RadialGaugeShape.Arc, Label = "MEMORY", Width = 160, Height = 120 };
            memory.Thresholds.Add(new MeterThreshold(75, MeterTone.Warning));
            memory.Thresholds.Add(new MeterThreshold(90, MeterTone.Danger));
            var small = new RadialGauge { Value = 30, Tone = MeterTone.Success, Width = 64, Height = 64 };
            var disabled = new RadialGauge { Value = 50, Label = "OFF", IsEnabled = false, Width = 120, Height = 120 };
            return Column(10, Row(24, completion, quality, capacity), Row(24, memory, small, disabled));
        });
    }
}
