// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics;
using System.Threading;

namespace WpfNt.Platform.Diagnostics;

/// <summary>
/// Process-wide counters of WPF NT's renderer, for benchmarks and diagnostics (tests/WPF-NT/Perf, docs/PERFORMANCE.md):
/// frames rendered into windows, the time the composition thread spent rendering and presenting them, the pixels it
/// redrew, and the glyph cache. The renderer updates them; reading them is cheap and allowed from any thread.
/// </summary>
/// <remarks>
/// With the environment variable <c>WPFNT_PERF_FIRST_FRAME</c> set to a file path, the renderer writes the time from
/// the start of the process to the first frame presented in a window (milliseconds, invariant culture) to that file;
/// with <c>WPFNT_PERF_EXIT_AFTER_FIRST_FRAME=1</c> as well, the process then exits with code 0 (startup benchmarks of
/// unmodified applications).
/// </remarks>
public static partial class RenderStatistics
{
    private static long s_frames;
    private static long s_renderTicks;
    private static long s_presentTicks;
    private static long s_pixelsRendered;
    private static long s_pixelsPresented;
    private static long s_lastPresentTimestamp;
    private static long s_fullFrames;
    private static long s_glyphHits;
    private static long s_glyphMisses;
    private static long s_glyphBytes;
    private static int s_firstFrame;

    /// <summary>Gets the number of frames rendered into windows.</summary>
    public static long Frames => Interlocked.Read(ref s_frames);

    /// <summary>Gets the number of those frames that redrew the whole window (no dirty-region rendering).</summary>
    public static long FullFrames => Interlocked.Read(ref s_fullFrames);

    /// <summary>Gets the total time spent rendering window frames (the render walk), in <see cref="Stopwatch"/> ticks.</summary>
    public static long RenderTicks => Interlocked.Read(ref s_renderTicks);

    /// <summary>Gets the total time spent presenting window frames to the platform, in <see cref="Stopwatch"/> ticks.</summary>
    public static long PresentTicks => Interlocked.Read(ref s_presentTicks);

    /// <summary>Gets the number of pixels redrawn in window frames (the dirty area).</summary>
    public static long PixelsRendered => Interlocked.Read(ref s_pixelsRendered);

    /// <summary>Gets the number of pixels of the windows' frames (the whole client areas).</summary>
    public static long PixelsPresented => Interlocked.Read(ref s_pixelsPresented);

    /// <summary>Gets the <see cref="Stopwatch"/> timestamp of the last frame presented, or 0.</summary>
    public static long LastPresentTimestamp => Interlocked.Read(ref s_lastPresentTimestamp);

    private static readonly long[] s_presents = new long[256];
    private static int s_presentIndex;

    /// <summary>
    /// Gets the <see cref="Stopwatch"/> timestamp of the first frame presented after <paramref name="timestamp"/> (among
    /// the last 256), or 0: the latency from an input to the frame that shows it.
    /// </summary>
    public static long FirstPresentAfter(long timestamp)
    {
        lock (s_presents)
        {
            long first = 0;
            foreach (long present in s_presents)
            {
                if (present > timestamp && (first == 0 || present < first))
                {
                    first = present;
                }
            }

            return first;
        }
    }

    /// <summary>Gets the number of glyph masks drawn from the glyph cache.</summary>
    public static long GlyphCacheHits => Interlocked.Read(ref s_glyphHits);

    /// <summary>Gets the number of glyph masks rasterized because the glyph cache did not hold them.</summary>
    public static long GlyphCacheMisses => Interlocked.Read(ref s_glyphMisses);

    /// <summary>Gets the bytes of glyph masks the glyph cache holds.</summary>
    public static long GlyphCacheBytes => Interlocked.Read(ref s_glyphBytes);

    /// <summary>Records a frame rendered into a window (renderer).</summary>
    /// <param name="renderTicks">The time of the render walk.</param>
    /// <param name="presentTicks">The time of the presentation.</param>
    /// <param name="pixelsRendered">The pixels redrawn.</param>
    /// <param name="pixelsPresented">The pixels of the frame.</param>
    /// <param name="full">Whether the whole frame was redrawn.</param>
    public static void RecordFrame(long renderTicks, long presentTicks, long pixelsRendered, long pixelsPresented, bool full)
    {
        Interlocked.Increment(ref s_frames);
        if (full)
        {
            Interlocked.Increment(ref s_fullFrames);
        }

        PlatformTelemetry.OnFrame(renderTicks, presentTicks, full);
        Interlocked.Add(ref s_renderTicks, renderTicks);
        Interlocked.Add(ref s_presentTicks, presentTicks);
        Interlocked.Add(ref s_pixelsRendered, pixelsRendered);
        Interlocked.Add(ref s_pixelsPresented, pixelsPresented);
        long now = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref s_lastPresentTimestamp, now);
        lock (s_presents)
        {
            s_presents[s_presentIndex++ % s_presents.Length] = now;
        }

        if (Interlocked.Exchange(ref s_firstFrame, 1) == 0)
        {
            StartupTrace.Complete(renderTicks + presentTicks);
            ReportFirstFrame();
        }
    }

    /// <summary>Gets the bytes the composition thread allocated while rendering window frames (GC pressure per frame).</summary>
    public static long RenderAllocatedBytes => Interlocked.Read(ref s_renderAllocated);

    private static long s_renderAllocated;

    /// <summary>Records the bytes a frame's rendering allocated (renderer, <see cref="GC.GetAllocatedBytesForCurrentThread"/>).</summary>
    public static void RecordRenderAllocations(long bytes) => Interlocked.Add(ref s_renderAllocated, bytes);

    private static readonly long[] s_fullFrameReasons = new long[Enum.GetValues<FullFrameReason>().Length];

    /// <summary>Gets the number of window frames drawn whole for a reason (the dirty regions of the others are drawn).</summary>
    /// <param name="reason">Why the frames were drawn whole.</param>
    public static long FullFramesFor(FullFrameReason reason) => Interlocked.Read(ref s_fullFrameReasons[(int)reason]);

    /// <summary>Records why a window frame is drawn whole (renderer).</summary>
    /// <param name="reason">The reason.</param>
    public static void RecordFullFrame(FullFrameReason reason) => Interlocked.Increment(ref s_fullFrameReasons[(int)reason]);

    private static long s_layerFrames;
    private static long s_layerPixels;
    private static long s_layerBands;
    private static long s_layerBandTicks;
    private static long s_layerBandPixels;

    /// <summary>Gets the number of window frames that copied pixels from a pre-painted scroll layer instead of drawing them.</summary>
    public static long ScrollLayerFrames => Interlocked.Read(ref s_layerFrames);

    /// <summary>Gets the number of pixels copied from scroll layers into window frames.</summary>
    public static long ScrollLayerPixels => Interlocked.Read(ref s_layerPixels);

    /// <summary>Gets the number of scroll layer bands painted while the composition thread was idle.</summary>
    public static long ScrollLayerBands => Interlocked.Read(ref s_layerBands);

    /// <summary>Gets the time spent painting scroll layer bands, in <see cref="Stopwatch"/> ticks.</summary>
    public static long ScrollLayerBandTicks => Interlocked.Read(ref s_layerBandTicks);

    /// <summary>Gets the pixels of the scroll layer bands painted.</summary>
    public static long ScrollLayerBandPixels => Interlocked.Read(ref s_layerBandPixels);

    /// <summary>Records a frame that copied pixels from a scroll layer (renderer).</summary>
    /// <param name="pixels">The pixels copied.</param>
    public static void RecordScrollLayerCopy(long pixels)
    {
        Interlocked.Increment(ref s_layerFrames);
        Interlocked.Add(ref s_layerPixels, pixels);
    }

    /// <summary>Records a scroll layer band painted at idle (renderer).</summary>
    /// <param name="ticks">The time it took.</param>
    /// <param name="pixels">Its pixels.</param>
    public static void RecordScrollLayerBand(long ticks, long pixels)
    {
        Interlocked.Increment(ref s_layerBands);
        Interlocked.Add(ref s_layerBandTicks, ticks);
        Interlocked.Add(ref s_layerBandPixels, pixels);
    }

    /// <summary>Records glyph cache lookups (renderer).</summary>
    /// <param name="hits">Masks found in the cache.</param>
    /// <param name="misses">Masks rasterized.</param>
    public static void RecordGlyphCache(int hits, int misses)
    {
        if (hits != 0)
        {
            Interlocked.Add(ref s_glyphHits, hits);
        }

        if (misses != 0)
        {
            Interlocked.Add(ref s_glyphMisses, misses);
        }
    }

    /// <summary>Sets the bytes the glyph cache holds (renderer).</summary>
    /// <param name="bytes">The size of the cached masks.</param>
    public static void SetGlyphCacheBytes(long bytes) => Interlocked.Exchange(ref s_glyphBytes, bytes);

    private static long s_cacheRenders;
    private static long s_cacheComposites;
    private static long s_cacheEvictions;
    private static long s_cacheBytes;

    /// <summary>Gets the number of times a visual's bitmap cache (<c>UIElement.CacheMode</c>) was rendered.</summary>
    public static long BitmapCacheRenders => Interlocked.Read(ref s_cacheRenders);

    /// <summary>Gets the number of times a bitmap cache was composited into a frame instead of drawing the visual.</summary>
    public static long BitmapCacheComposites => Interlocked.Read(ref s_cacheComposites);

    /// <summary>Gets the number of bitmap caches dropped to stay within the memory budget.</summary>
    public static long BitmapCacheEvictions => Interlocked.Read(ref s_cacheEvictions);

    /// <summary>Gets the bytes the bitmap caches of the last window that changed them hold.</summary>
    public static long BitmapCacheBytes => Interlocked.Read(ref s_cacheBytes);

    /// <summary>Records a bitmap cache rendered (renderer).</summary>
    public static void RecordBitmapCacheRender() => Interlocked.Increment(ref s_cacheRenders);

    /// <summary>Records a bitmap cache composited (renderer).</summary>
    public static void RecordBitmapCacheComposite() => Interlocked.Increment(ref s_cacheComposites);

    /// <summary>Records a bitmap cache dropped for memory (renderer).</summary>
    public static void RecordBitmapCacheEviction() => Interlocked.Increment(ref s_cacheEvictions);

    /// <summary>Sets the bytes the bitmap caches hold (renderer).</summary>
    /// <param name="bytes">The size of the cache bitmaps.</param>
    public static void SetBitmapCacheBytes(long bytes) => Interlocked.Exchange(ref s_cacheBytes, bytes);

    private static void ReportFirstFrame()
    {
        string? path = Environment.GetEnvironmentVariable("WPFNT_PERF_FIRST_FRAME");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        double ms;
        using (var process = Process.GetCurrentProcess())
        {
            ms = (DateTime.Now - process.StartTime).TotalMilliseconds;
        }

        try
        {
            System.IO.File.WriteAllText(path, ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT: cannot write {path}: {e.Message}");
        }

        if (Environment.GetEnvironmentVariable("WPFNT_PERF_EXIT_AFTER_FIRST_FRAME") == "1")
        {
            Environment.Exit(0);
        }
    }
}

/// <summary>Why a window frame was drawn whole (<see cref="RenderStatistics.FullFramesFor(FullFrameReason)"/>).</summary>
public enum FullFrameReason
{
    /// <summary>The changes since the last frame are not known: a new root or clear color, a frame that failed, or dirty
    /// regions turned off (a frame after one not rendered is <see cref="Skipped"/>, a request for a whole redraw
    /// <see cref="Requested"/>).</summary>
    Untracked,

    /// <summary>The window's size changed.</summary>
    Resized,

    /// <summary>The dirty area exceeded half of the window.</summary>
    Large,

    /// <summary>The window's last frame was not rendered (hidden or minimized): the changes meanwhile are not known.</summary>
    Skipped,

    /// <summary>A render request named no resource (a whole redraw asked for).</summary>
    Requested,

    /// <summary>The window's first frame (a new window, a popup each time it opens).</summary>
    First,

    /// <summary>The target has no root visual (a window whose content was released, such as a closed popup's).</summary>
    NoRoot,
}
