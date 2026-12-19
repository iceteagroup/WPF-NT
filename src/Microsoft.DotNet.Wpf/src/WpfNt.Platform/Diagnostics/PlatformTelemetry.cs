// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace WpfNt.Platform.Diagnostics;

/// <summary>
/// WPF NT's telemetry for OpenTelemetry and <c>dotnet-counters</c>: a <see cref="Meter"/> and an
/// <see cref="ActivitySource"/> named <c>WpfNt</c>. The meter has the renderer's counters (<see cref="RenderStatistics"/>)
/// and a histogram of frame times; the activity source has the application's startup, from the process start to the
/// first frame on the screen, with the startup marks as events. Nothing is measured until a listener subscribes.
/// </summary>
/// <example>
/// <code>
/// // dotnet-counters monitor -n MyApp --counters WpfNt
/// builder.Services.AddOpenTelemetry()
///     .WithMetrics(m =&gt; m.AddMeter(PlatformTelemetry.Name))
///     .WithTracing(t =&gt; t.AddSource(PlatformTelemetry.Name));
/// </code>
/// </example>
public static class PlatformTelemetry
{
    /// <summary>The name of the meter and the activity source: <c>WpfNt</c>.</summary>
    public const string Name = "WpfNt";

    private static readonly string s_version = typeof(PlatformTelemetry).Assembly.GetName().Version?.ToString() ?? "1.0.0";

    /// <summary>The activity source: <c>startup</c> (process start to first frame).</summary>
    public static ActivitySource ActivitySource { get; } = new(Name, s_version);

    /// <summary>The meter: <c>ui.frame.duration</c>, <c>ui.frames</c>, <c>ui.frames.full</c>, <c>ui.pixels.rendered</c>, <c>ui.glyph_cache.hits</c>/<c>misses</c>, <c>ui.startup.duration</c>.</summary>
    public static Meter Meter { get; } = new(Name, s_version);

    private static readonly Histogram<double> s_frameDuration = Meter.CreateHistogram<double>(
        "ui.frame.duration", "ms", "The time to render and present a window frame.");

    private static readonly Histogram<double> s_startupDuration = Meter.CreateHistogram<double>(
        "ui.startup.duration", "ms", "The time from the process start to the first frame presented.");

    static PlatformTelemetry()
    {
        Meter.CreateObservableCounter("ui.frames", () => RenderStatistics.Frames, "{frame}", "Window frames presented.");
        Meter.CreateObservableCounter("ui.frames.full", () => RenderStatistics.FullFrames, "{frame}", "Frames that redrew the whole window.");
        Meter.CreateObservableCounter("ui.pixels.rendered", () => RenderStatistics.PixelsRendered, "{pixel}", "Pixels redrawn (the dirty areas).");
        Meter.CreateObservableCounter("ui.glyph_cache.hits", () => RenderStatistics.GlyphCacheHits, "{glyph}", "Glyphs drawn from the glyph cache.");
        Meter.CreateObservableCounter("ui.glyph_cache.misses", () => RenderStatistics.GlyphCacheMisses, "{glyph}", "Glyphs rasterized.");
        Meter.CreateObservableUpDownCounter("ui.bitmap_cache.size", () => RenderStatistics.BitmapCacheBytes, "By", "Bytes held by bitmap caches.");
    }

    /// <summary>A frame presented (renderer).</summary>
    internal static void OnFrame(long renderTicks, long presentTicks, bool full)
    {
        if (s_frameDuration.Enabled)
        {
            s_frameDuration.Record((renderTicks + presentTicks) * 1000.0 / Stopwatch.Frequency, new KeyValuePair<string, object?>("full", full));
        }
    }

    /// <summary>The first frame presented: the startup activity and duration.</summary>
    internal static void OnStartupComplete()
    {
        double ms = StartupTrace.Now;
        if (s_startupDuration.Enabled)
        {
            s_startupDuration.Record(ms);
        }

        if (!ActivitySource.HasListeners())
        {
            return;
        }

        DateTimeOffset end = DateTimeOffset.UtcNow;
        DateTimeOffset start = end - TimeSpan.FromMilliseconds(ms);
        using Activity? activity = ActivitySource.StartActivity("startup", ActivityKind.Internal, parentContext: default, startTime: start);
        if (activity is null)
        {
            return;
        }

        foreach ((string name, double at) in StartupTrace.Marks)
        {
            activity.AddEvent(new ActivityEvent(name, start + TimeSpan.FromMilliseconds(at)));
        }

        foreach ((string name, double duration) in StartupTrace.Durations)
        {
            activity.SetTag("startup." + name + ".ms", Math.Round(duration, 1));
        }

        activity.SetEndTime(end.UtcDateTime);
    }
}
