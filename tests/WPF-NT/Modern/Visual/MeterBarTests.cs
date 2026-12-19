// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class MeterBarTests : VisualTest
{
    [Test]
    public void ThresholdsAndText()
    {
        var meter = new MeterBar { Label = "Memory", Maximum = 200 };
        meter.Thresholds.Add(new MeterThreshold(150, MeterTone.Warning));
        meter.Thresholds.Add(new MeterThreshold(180, MeterTone.Danger));
        List<string> events = [];
        meter.ValueChanged += (_, _) => events.Add("value");
        meter.ThresholdCrossed += (_, e) => events.Add($"{e.From}:{e.Tone}:{e.IsIncreasing}");
        meter.Value = 190;
        Equal("value,150:Warning:True,180:Danger:True", string.Join(",", events));
        Equal(MeterTone.Danger, meter.CurrentTone);
        events.Clear();
        meter.Value = 100;
        Equal("value,180:Danger:False,150:Warning:False", string.Join(",", events));
        Equal(MeterTone.Primary, meter.CurrentTone);
        Equal(string.Format("{0:N0} / {1:N0}", 100d, 200d), meter.ValueText);
        meter.ValueText = "Custom";
        Equal("Custom", meter.ValueText);
        meter.ResetValueText();
        meter.Format = "{0:N1} GB";
        Equal(string.Format("{0:N1} GB", 100d), meter.ValueText);
        Throws<ArgumentException>(() => meter.Format = "{2}");
        Throws<ArgumentException>(() => meter.Value = -1);
        Throws<ArgumentException>(() => meter.Value = double.NaN);
        Throws<ArgumentException>(() => meter.Maximum = 0);
        Throws<ArgumentException>(() => meter.BarHeight = 0);
    }

    [Test]
    public void SegmentsAreClippedAndShowTips()
    {
        var meter = new MeterBar { Maximum = 100, Value = 80, Width = 200 };
        meter.Segments.Add(new MeterSegment("Apps", 50, MeterTone.Primary));
        meter.Segments.Add(new MeterSegment("Cache", 50, MeterTone.Success));
        var window = Host(new StackPanel { Children = { meter } }, 240, 60);
        var portions = meter.Portions(meter.Value).ToArray();
        Equal(3, portions.Length);
        Near(100, portions[0].Bounds.Width, 1);
        Near(60, portions[1].Bounds.Width, 1);
        Near(0, portions[2].Bounds.Width, 1);
        Throws<ArgumentException>(() => meter.Segments.Add(meter.Segments[0]));

        Rect track = meter.TrackBounds;
        MoveTo(window, meter, new Point(130, track.Top + 2));
        Equal("Cache", meter.ToolTip as string);
        MoveTo(window, meter, new Point(190, track.Top + 2));
        Equal<object>(null, meter.ToolTip);

        // Collection edits re-render: the second segment shrinks.
        meter.Segments[1].Value = 10;
        Near(20, meter.Portions(meter.Value).ToArray()[1].Bounds.Width, 1);
    }

    [Test]
    public void Snapshot()
    {
        Snap("MeterBar", 560, 240, () =>
        {
            var quarterly = new MeterBar { Label = "Quarterly target", Value = 72, ValueText = "72%", BarHeight = 10 };
            quarterly.Thresholds.Add(new MeterThreshold(0, MeterTone.Success));
            var storage = new MeterBar { Label = "Storage capacity", Value = 88, ValueText = "88 of 100 GB", BarHeight = 10 };
            storage.Thresholds.Add(new MeterThreshold(80, MeterTone.Warning));
            var team = new MeterBar { Label = "Team allocation", Value = 84, ValueText = "84% allocated", BarHeight = 10 };
            team.Segments.Add(new MeterSegment("Engineering", 40, MeterTone.Primary));
            team.Segments.Add(new MeterSegment("Design", 26, MeterTone.Success));
            team.Segments.Add(new MeterSegment("Operations", 18, MeterTone.Warning));
            var memory = new MeterBar { Label = "Memory", Maximum = 384, Value = 312.3, Format = "{0:N1} / {1:N0} GB" };
            memory.Thresholds.Add(new MeterThreshold(300, MeterTone.Danger));
            var disabled = new MeterBar { Label = "CPU", Value = 35, IsEnabled = false };
            return Column(18, quarterly, storage, team, memory, disabled);
        });
    }
}
