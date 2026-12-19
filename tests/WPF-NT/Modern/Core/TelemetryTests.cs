// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics.Metrics;
using System.Windows.Controls;
using WpfNt.Platform.Diagnostics;

namespace WpfNt.Modern.Tests;

/// <summary>The WpfNt meter (PlatformTelemetry).</summary>
public sealed class TelemetryTests : ModernTest
{
    [Test]
    public void TheMeterRecordsFramesForListeners()
    {
        var durations = new List<double>();
        long frames = -1;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == PlatformTelemetry.Name && instrument.Name is "ui.frame.duration" or "ui.frames")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, state) => durations.Add(value));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, state) => frames = value);
        listener.Start();

        Host(new TextBlock { Text = "Telemetry" }, 200, 80);
        listener.RecordObservableInstruments();

        True(durations.Count > 0 && durations.All(d => d >= 0), "frame durations recorded");
        True(frames > 0, "the frame counter is observed");
        Equal("WpfNt", PlatformTelemetry.ActivitySource.Name);
        CloseWindows();
    }
}
