// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// What the UI thread knew when it handed a frame's changes to the composition, given back to the surfaces when they
/// present the pixels those changes made. The composition renders on its own thread, so the state of the elements on the
/// UI thread (a scroll viewer's offset, say) can be ahead of the pixels being presented; a backend that sends both
/// together (the remote backend: the scroll regions and the input applied, with each frame) captures that state when the
/// changes are committed (<see cref="Committing"/>, UI thread) and reads it back while the pixels are presented
/// (<see cref="Presenting"/>, the composition thread).
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CompositionFrames
{
    [ThreadStatic]
    private static object? t_presenting;

    /// <summary>
    /// Gets or sets what captures the UI thread's state when the composition commits a batch of changes (on the thread
    /// that commits; null: nothing is captured). Its result travels with the batch.
    /// </summary>
    public static Func<object?>? Committing { get; set; }

    /// <summary>
    /// Gets what <see cref="Committing"/> returned for the last batch the composition applied on this thread, so that a
    /// surface's <c>Present</c> (called on that thread) knows the state its pixels show; null when nothing was captured.
    /// </summary>
    public static object? Presenting => t_presenting;

    /// <summary>Captures the state for a batch being committed (the composition's channel; any thread).</summary>
    public static object? Capture()
    {
        Func<object?>? capture = Committing;
        if (capture is null)
        {
            return null;
        }

        try
        {
            return capture();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A failing capture costs the prediction, never the frame.
            Diagnostics.TraceOutput.WriteLine($"WPF NT: capturing the frame state failed: {e.Message}");
            return null;
        }
    }

    /// <summary>The composition applied a batch with this state (the composition thread).</summary>
    public static void Applied(object? state)
    {
        if (state is not null)
        {
            t_presenting = state;
        }
    }
}
