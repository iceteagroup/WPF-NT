// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace WpfNt.Platform.Diagnostics;

/// <summary>
/// Where the time from the start of the process to the first frame goes (docs/PERFORMANCE.md, "Startup"): WPF NT marks
/// the steps of its startup (the platform, the application, the theme, the window, its first layout, render and frame)
/// and times the work inside them (the font index, theme dictionaries); applications can add marks of their own.
/// </summary>
/// <remarks>
/// Marks are recorded until the first frame is presented, a few dozen in all (a timestamp each). With the environment
/// variable <c>WPFNT_TRACE_STARTUP=1</c> each is printed to standard error as it happens, with the first frame a summary.
/// <c>NorthwindDashboard --perf</c> writes them as <c>startup_*</c> metrics.
/// </remarks>
public static class StartupTrace
{
    private static readonly long s_origin = ComputeOrigin();
    private static readonly bool s_print = TraceOutput.IsOn("WPFNT_TRACE_STARTUP");
    private static readonly List<(string Name, double Ms)> s_marks = new();
    private static readonly Dictionary<string, double> s_durations = new(StringComparer.Ordinal);
    private static readonly List<string> s_durationOrder = new();
    private static int s_done;

    /// <summary>Gets whether marks are printed (<c>WPFNT_TRACE_STARTUP=1</c>).</summary>
    public static bool IsPrinting => s_print;

    /// <summary>Gets whether the first frame was presented (no more marks are recorded).</summary>
    public static bool IsComplete => Volatile.Read(ref s_done) != 0;

    /// <summary>Gets the milliseconds from the start of the process to now.</summary>
    public static double Now => (Stopwatch.GetTimestamp() - s_origin) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Gets the <see cref="Stopwatch"/> timestamp of the start of the process.</summary>
    public static long ProcessStartTimestamp => s_origin;

    /// <summary>Records that a step of the startup ended now (the first time only for each name).</summary>
    /// <param name="name">The step, lower case with underscores (a metric name: <c>startup_&lt;name&gt;_ms</c>).</param>
    public static void Mark(string name)
    {
        if (IsComplete)
        {
            return;
        }

        double ms = Now;
        lock (s_marks)
        {
            foreach ((string Name, double Ms) mark in s_marks)
            {
                if (mark.Name == name)
                {
                    return;
                }
            }

            s_marks.Add((name, ms));
        }

        if (s_print)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine(FormattableString.Invariant($"[startup] {ms,8:0.0} ms  {name}"));
        }
    }

    /// <summary>Gets the garbage collections (all generations) until the first frame, or 0 before it.</summary>
    public static int GcCollections { get; private set; }

    /// <summary>Gets whether a step was recorded.</summary>
    /// <param name="name">The step.</param>
    public static bool HasMark(string name)
    {
        lock (s_marks)
        {
            foreach ((string Name, double Ms) mark in s_marks)
            {
                if (mark.Name == name)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Adds the time of work inside the startup (summed over repeated calls with the same name).</summary>
    /// <param name="name">The work, lower case with underscores.</param>
    /// <param name="startTimestamp">The <see cref="Stopwatch"/> timestamp the work started at.</param>
    public static void AddDuration(string name, long startTimestamp)
    {
        if (IsComplete)
        {
            return;
        }

        double ms = (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
        lock (s_marks)
        {
            if (!s_durations.TryGetValue(name, out double total))
            {
                s_durationOrder.Add(name);
            }

            s_durations[name] = total + ms;
        }

        if (s_print)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine(FormattableString.Invariant($"[startup] {Now,8:0.0} ms  {name}: {ms:0.0} ms"));
        }
    }

    /// <summary>Gets the steps recorded: their names and the milliseconds from the start of the process.</summary>
    public static IReadOnlyList<(string Name, double Ms)> Marks
    {
        get
        {
            lock (s_marks)
            {
                return s_marks.ToArray();
            }
        }
    }

    /// <summary>Gets the work timed inside the startup: names and total milliseconds.</summary>
    public static IReadOnlyList<(string Name, double Ms)> Durations
    {
        get
        {
            lock (s_marks)
            {
                var result = new List<(string, double)>(s_durationOrder.Count);
                foreach (string name in s_durationOrder)
                {
                    result.Add((name, s_durations[name]));
                }

                return result;
            }
        }
    }

    /// <summary>Records the first frame presented and ends the trace (renderer).</summary>
    /// <param name="frameTicks">The composition thread's time drawing and presenting the frame (<see cref="Stopwatch"/> ticks).</param>
    internal static void Complete(long frameTicks)
    {
        AddDuration("first_frame_render", Stopwatch.GetTimestamp() - frameTicks);

        // The garbage collector's pauses until now (every thread stops for them).
        lock (s_marks)
        {
            if (!IsComplete && !s_durations.ContainsKey("gc_pause"))
            {
                s_durationOrder.Add("gc_pause");
                s_durations["gc_pause"] = GC.GetTotalPauseDuration().TotalMilliseconds;
                GcCollections = GC.CollectionCount(0);
            }
        }

        Mark("first_frame");
        PlatformTelemetry.OnStartupComplete();
        if (Interlocked.Exchange(ref s_done, 1) != 0 || !s_print)
        {
            return;
        }

        var text = new System.Text.StringBuilder("[startup] summary (ms from the process start; step = since the previous mark):\n");
        double previous = 0;
        foreach ((string name, double ms) in Marks)
        {
            text.Append(CultureInfo.InvariantCulture, $"[startup]   {name,-28} {ms,8:0.0} {ms - previous,8:0.0}\n");
            previous = ms;
        }

        foreach ((string name, double ms) in Durations)
        {
            text.Append(CultureInfo.InvariantCulture, $"[startup]   (inside) {name,-19} {ms,8:0.0}\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"[startup]   (gc) collections {GcCollections}\n");

        global::WpfNt.Platform.Diagnostics.TraceOutput.Write(text.ToString());
    }

    // The process start as a Stopwatch timestamp: now minus the time since the process started.
    private static long ComputeOrigin()
    {
        long now = Stopwatch.GetTimestamp();
        try
        {
            using Process process = Process.GetCurrentProcess();
            double sinceStart = (DateTime.Now - process.StartTime).TotalMilliseconds;
            return now - (long)(sinceStart * Stopwatch.Frequency / 1000.0);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            return now;
        }
    }
}
