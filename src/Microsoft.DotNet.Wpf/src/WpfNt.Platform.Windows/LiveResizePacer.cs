// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics;

namespace WpfNt.Platform.Windows;

/// <summary>
/// Decides, for each <c>WM_SIZE</c> of Windows' modal sizing loop (a border drag), whether the frame of the new size is
/// rendered synchronously (layout, render and present before <c>WM_SIZE</c> returns, as <c>HwndTarget</c> does: no
/// stretched or cut frame) or asynchronously (the render the resize posted runs from the dispatcher after
/// <c>WM_SIZE</c> returned, and the sizing loop takes the next mouse move at once).
/// </summary>
/// <remarks>
/// A synchronous step blocks the window's thread, and so the sizing loop, for the whole layout and frame: cheap on a
/// small window, but a window of 1920x1080 or more drawn whole on every mouse move kept the border from following the
/// pointer ("a simple resize almost locks the app"). A step is synchronous only while its predicted cost (the last
/// synchronous step's, per pixel, times the window's pixels now) fits one frame (<see cref="Budget"/>); otherwise the
/// steps coalesce into the asynchronous renders (as before 92bd8d5). When the loop ends on a size not rendered
/// synchronously, that size is rendered at once (<see cref="End"/>). The cost carries over to the next sizing loop
/// (decaying, <see cref="Begin"/>).
/// </remarks>
internal sealed class LiveResizePacer
{
    /// <summary>The longest a synchronous step may be expected to block the sizing loop: one frame at 60 Hz.</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(16);

    private readonly Func<long> _clock;
    private readonly long _frequency;
    private readonly long _budgetTicks;

    // The last synchronous step's cost per pixel (Stopwatch ticks), or 0 before the first one.
    private double _costPerPixel;
    private bool _pending;

    internal LiveResizePacer()
        : this(Stopwatch.GetTimestamp, Stopwatch.Frequency)
    {
    }

    /// <param name="clock">The time in ticks of <paramref name="frequency"/> per second (tests pass their own).</param>
    /// <param name="frequency">Ticks per second of <paramref name="clock"/>.</param>
    internal LiveResizePacer(Func<long> clock, long frequency)
    {
        _clock = clock;
        _frequency = frequency;
        _budgetTicks = (long)(Budget.TotalSeconds * frequency);
    }

    /// <summary>Gets the number of steps rendered synchronously (tests, tracing).</summary>
    internal int SynchronousSteps { get; private set; }

    /// <summary>Gets the number of steps left to the asynchronous render (tests, tracing).</summary>
    internal int CoalescedSteps { get; private set; }

    /// <summary>Gets the predicted cost of a synchronous step for a window of <paramref name="pixels"/> pixels, in ms (0: not known).</summary>
    internal double PredictedMilliseconds(long pixels) => _costPerPixel * pixels * 1000.0 / _frequency;

    /// <summary>
    /// <c>WM_ENTERSIZEMOVE</c>: a sizing loop starts. The cost known decays a little with each loop, so that a step
    /// measured on a busy moment (code compiled for the first time, a collection) does not keep the window from
    /// synchronous steps for good: a window whose steps cost more than the budget probes again after some loops.
    /// </summary>
    internal void Begin()
    {
        _pending = false;
        _costPerPixel *= 0.9;
    }

    /// <summary>
    /// A size step of the sizing loop (<c>WM_SIZE</c>, the window's new client area of <paramref name="pixels"/> pixels):
    /// calls <paramref name="render"/> (a synchronous render and present) when it is predicted to fit the budget, and
    /// times it. Returns whether it rendered.
    /// </summary>
    internal bool Step(long pixels, Action render)
    {
        pixels = Math.Max(1, pixels);
        if (_costPerPixel > 0 && _costPerPixel * pixels > _budgetTicks)
        {
            // Too slow to block the sizing loop for: the render the resize posted draws it (and the steps after it
            // that come before it runs) from the dispatcher.
            _pending = true;
            CoalescedSteps++;
            return false;
        }

        Render(pixels, render);
        return true;
    }

    /// <summary>
    /// <c>WM_EXITSIZEMOVE</c>: the sizing loop ends. A last size not rendered synchronously is rendered now (the user let go;
    /// the window shows its final size with its frame at once). Returns whether it rendered.
    /// </summary>
    internal bool End(Action render)
    {
        if (!_pending)
        {
            return false;
        }

        _pending = false;
        render();
        return true;
    }

    private void Render(long pixels, Action render)
    {
        long start = _clock();
        try
        {
            render();
        }
        finally
        {
            long elapsed = Math.Max(1, _clock() - start);
            _costPerPixel = (double)elapsed / pixels;
            _pending = false;
            SynchronousSteps++;
        }
    }
}
