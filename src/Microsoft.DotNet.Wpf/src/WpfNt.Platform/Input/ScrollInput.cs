// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Threading;

namespace WpfNt.Platform.Input;

/// <summary>
/// What scrolls the content: the mouse wheel (or a touchpad) or a finger. Backends note it as the input arrives (UI
/// thread); the renderer reads it when a viewport scrolls (composition thread) to size the pre-painted scroll layer
/// (docs/PERFORMANCE.md "Scroll layers"): a finger's fling covers a viewport in a few frames and gets one viewport
/// above and below; a wheel step uncovers a few lines and, on the backends that note it (the remote and browser
/// backends, where every session or tab pays for the layer's memory), gets a quarter of a viewport. A finger on a
/// layer made for the wheel widens it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ScrollInput
{
    // How long after a wheel step a scroll still counts as the wheel's.
    private static readonly long s_window = Stopwatch.Frequency;

    private static long s_wheel;
    private static long s_touch;

    /// <summary>A mouse wheel or touchpad step is being delivered (the remote and browser backends).</summary>
    public static void NoteWheel() => Volatile.Write(ref s_wheel, Stopwatch.GetTimestamp());

    /// <summary>A finger pans or flings the content.</summary>
    public static void NoteTouchPan() => Volatile.Write(ref s_touch, Stopwatch.GetTimestamp());

    /// <summary>Gets the <see cref="Stopwatch"/> timestamp of the last finger pan noted (0: none).</summary>
    public static long LastTouchPan => Volatile.Read(ref s_touch);

    /// <summary>
    /// Gets whether the scroll happening now comes from the wheel: a wheel step was noted within the last second, after
    /// the last finger pan.
    /// </summary>
    public static bool IsWheel
    {
        get
        {
            long wheel = Volatile.Read(ref s_wheel);
            return wheel != 0 && wheel > Volatile.Read(ref s_touch) && Stopwatch.GetTimestamp() - wheel < s_window;
        }
    }

    /// <summary>Forgets what was noted (tests).</summary>
    public static void Reset()
    {
        Volatile.Write(ref s_wheel, 0);
        Volatile.Write(ref s_touch, 0);
    }
}
