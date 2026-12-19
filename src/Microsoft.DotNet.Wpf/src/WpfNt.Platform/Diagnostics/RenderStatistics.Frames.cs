// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;

namespace WpfNt.Platform.Diagnostics;

/// <summary>
/// The last frames in detail (which window, why it was drawn whole, whether it scrolled), why scroll layers were
/// released, and the window events that make frames (resizes, exposes, visibility): what the performance harness
/// reports per interaction (NorthwindDashboard --perf, docs/PERFORMANCE.md) to tell where extra or whole frames come from.
/// </summary>
public static partial class RenderStatistics
{
    private static readonly FrameRecord[] s_frameLog = new FrameRecord[4096];
    private static long s_frameLogCount;

    /// <summary>Records a frame's details (renderer, after <see cref="RecordFrame"/>).</summary>
    /// <param name="frame">The frame.</param>
    public static void RecordFrameDetail(in FrameRecord frame)
    {
        lock (s_frameLog)
        {
            s_frameLog[s_frameLogCount++ % s_frameLog.Length] = frame;
        }
    }

    /// <summary>
    /// Gets the frames presented after <paramref name="timestamp"/> (a <see cref="System.Diagnostics.Stopwatch"/>
    /// timestamp), oldest first, among the last 4096.
    /// </summary>
    /// <param name="timestamp">The time after which the frames were presented.</param>
    public static IReadOnlyList<FrameRecord> FramesSince(long timestamp)
    {
        var frames = new List<FrameRecord>();
        lock (s_frameLog)
        {
            long first = Math.Max(0, s_frameLogCount - s_frameLog.Length);
            for (long i = first; i < s_frameLogCount; i++)
            {
                FrameRecord frame = s_frameLog[i % s_frameLog.Length];
                if (frame.Timestamp > timestamp)
                {
                    frames.Add(frame);
                }
            }
        }

        return frames;
    }

    private static long s_scrollCandidates;
    private static long s_scrolledFrames;
    private static long s_layerInvalidations;
    private static readonly long[] s_layerReleases = new long[Enum.GetValues<ScrollLayerRelease>().Length];
    private static readonly long[] s_windowEvents = new long[Enum.GetValues<WindowEvent>().Length];

    /// <summary>Gets the number of frames in which a viewport's content moved by whole pixels (a scroll that may shift pixels).</summary>
    public static long ScrollCandidateFrames => Interlocked.Read(ref s_scrollCandidates);

    /// <summary>Gets the number of frames that shifted pixels instead of redrawing a scrolled viewport.</summary>
    public static long ScrolledFrames => Interlocked.Read(ref s_scrolledFrames);

    /// <summary>
    /// Gets the number of times a scroll layer forgot everything it held because something behind the scrolled content
    /// changed inside the viewport (a background, a child of the panel that does not scroll).
    /// </summary>
    public static long ScrollLayerInvalidations => Interlocked.Read(ref s_layerInvalidations);

    /// <summary>Gets the number of scroll layers released for a reason.</summary>
    /// <param name="reason">Why the layers were released.</param>
    public static long ScrollLayerReleasesFor(ScrollLayerRelease reason) => Interlocked.Read(ref s_layerReleases[(int)reason]);

    /// <summary>Gets the number of window events of a kind (the windows' presentation sources report them).</summary>
    /// <param name="kind">The kind of event.</param>
    public static long WindowEventsFor(WindowEvent kind) => Interlocked.Read(ref s_windowEvents[(int)kind]);

    /// <summary>Records a frame whose damage pass found a scroll candidate, and whether the frame shifted pixels (renderer).</summary>
    /// <param name="shifted">Whether the frame shifted the viewport's pixels.</param>
    public static void RecordScrollCandidate(bool shifted)
    {
        Interlocked.Increment(ref s_scrollCandidates);
        if (shifted)
        {
            Interlocked.Increment(ref s_scrolledFrames);
        }
    }

    /// <summary>Records a scroll layer that forgot what it held (renderer).</summary>
    public static void RecordScrollLayerInvalidation() => Interlocked.Increment(ref s_layerInvalidations);

    /// <summary>Records a scroll layer released (renderer).</summary>
    /// <param name="reason">Why.</param>
    public static void RecordScrollLayerRelease(ScrollLayerRelease reason) => Interlocked.Increment(ref s_layerReleases[(int)reason]);

    /// <summary>Records a window event (presentation sources).</summary>
    /// <param name="kind">The kind of event.</param>
    public static void RecordWindowEvent(WindowEvent kind)
    {
        Interlocked.Increment(ref s_windowEvents[(int)kind]);
        if (TraceRender)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT window event: {kind}");
        }
    }

    /// <summary>Gets whether <c>WPFNT_TRACE_RENDER</c> is set: every frame, and why it was drawn whole, is printed to standard error.</summary>
    public static bool TraceRender { get; } = TraceOutput.IsOn("WPFNT_TRACE_RENDER");
}

/// <summary>A frame presented in a window (<see cref="RenderStatistics.FramesSince"/>).</summary>
public readonly struct FrameRecord
{
    /// <summary>Initializes a frame record.</summary>
    /// <param name="timestamp">When it was presented (<see cref="System.Diagnostics.Stopwatch"/> timestamp).</param>
    /// <param name="window">The window's composition target (a number unique in the process).</param>
    /// <param name="width">The window's width in device pixels.</param>
    /// <param name="height">The window's height in device pixels.</param>
    /// <param name="redrawn">The pixels redrawn.</param>
    /// <param name="full">Why the frame was drawn whole, or null for a partial frame.</param>
    /// <param name="scrolled">Whether the frame shifted pixels of a scrolled viewport.</param>
    /// <param name="layerPixels">The pixels copied from a scroll layer.</param>
    /// <param name="renderTicks">The time the frame took to render (<see cref="System.Diagnostics.Stopwatch"/> ticks).</param>
    public FrameRecord(long timestamp, int window, int width, int height, long redrawn, FullFrameReason? full, bool scrolled, long layerPixels, long renderTicks)
    {
        Timestamp = timestamp;
        Window = window;
        Width = width;
        Height = height;
        Redrawn = redrawn;
        Full = full;
        Scrolled = scrolled;
        LayerPixels = layerPixels;
        RenderTicks = renderTicks;
    }

    /// <summary>Gets when the frame was presented (<see cref="System.Diagnostics.Stopwatch"/> timestamp).</summary>
    public long Timestamp { get; }

    /// <summary>Gets the window's composition target (a number unique in the process).</summary>
    public int Window { get; }

    /// <summary>Gets the window's width in device pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the window's height in device pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the pixels redrawn.</summary>
    public long Redrawn { get; }

    /// <summary>Gets why the frame was drawn whole, or null for a partial frame.</summary>
    public FullFrameReason? Full { get; }

    /// <summary>Gets whether the frame shifted pixels of a scrolled viewport.</summary>
    public bool Scrolled { get; }

    /// <summary>Gets the pixels copied from a scroll layer.</summary>
    public long LayerPixels { get; }

    /// <summary>Gets the time the frame took to render (<see cref="System.Diagnostics.Stopwatch"/> ticks).</summary>
    public long RenderTicks { get; }
}

/// <summary>Why a scroll layer was released (<see cref="RenderStatistics.ScrollLayerReleasesFor"/>).</summary>
public enum ScrollLayerRelease
{
    /// <summary>A frame's changes were not tracked (a whole redraw), or scroll layers are turned off.</summary>
    ChangesNotTracked,

    /// <summary>The scrolled content is drawn through a bitmap cache (<c>UIElement.CacheMode</c>).</summary>
    BitmapCache,

    /// <summary>The viewport moved, was resized, hidden or removed.</summary>
    ViewportChanged,

    /// <summary>The layer was not scrolled for its lifetime.</summary>
    Expired,

    /// <summary>A frame of the window was not rendered (hidden or minimized).</summary>
    WindowNotRendered,

    /// <summary>A finger pans a viewport whose layer was made for the wheel (a smaller margin): a layer of a finger's margin replaces it.</summary>
    Widened,
}

/// <summary>Window events that make frames (<see cref="RenderStatistics.WindowEventsFor"/>).</summary>
public enum WindowEvent
{
    /// <summary>The platform reported a new client size or scale.</summary>
    Resized,

    /// <summary>The platform asked for the window to be painted again (it has no frame to show).</summary>
    Exposed,

    /// <summary>The window was shown or restored.</summary>
    Shown,

    /// <summary>The window was hidden or minimized.</summary>
    Hidden,
}
