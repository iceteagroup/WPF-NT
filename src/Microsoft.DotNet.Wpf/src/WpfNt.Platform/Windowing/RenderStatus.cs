// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// Whether WPF's renderer has shown everything: no render due on the calling thread's dispatcher, nothing left to
/// commit, and every committed frame presented to its window. Tests wait for it before reading frames.
/// </summary>
public static class RenderStatus
{
    /// <summary>Gets whether the renderer is idle for the calling (dispatcher) thread.</summary>
    public static bool IsIdle => IdleProbe?.Invoke() ?? true;

    /// <summary>Gets or sets the probe (set by WPF NT's PresentationCore).</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Func<bool>? IdleProbe { get; set; }

    /// <summary>
    /// Gets the number of frames of the calling (dispatcher) thread that were presented one after the other while
    /// something animated (animations, storyboards, <c>CompositionTarget.Rendering</c>): the renderer is then idle only
    /// between two frames, for a moment a slow machine never sees. A change made before a frame was rendered is shown
    /// once three more frames were presented (the one committed and the one rendered ahead when the change was made,
    /// then the one with the change): tests that wait for <see cref="IsIdle"/> wait for that as well.
    /// </summary>
    public static long PresentedFrames => PresentedFramesProbe?.Invoke() ?? 0;

    /// <summary>Gets or sets the probe of <see cref="PresentedFrames"/> (set by WPF NT's PresentationCore).</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Func<long>? PresentedFramesProbe { get; set; }
}
