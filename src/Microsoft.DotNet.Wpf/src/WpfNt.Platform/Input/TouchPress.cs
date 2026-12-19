// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace WpfNt.Platform.Input;

/// <summary>
/// The timing rules of the mobile backends' first finger (Android and iOS <c>TouchInput</c>), decided from the touch
/// events' own times so that a slow UI thread does not turn a quick swipe into a long press: whether a press held back
/// over a scrollable area pans or drags when it moves, when a press held still opens a context menu, and the release
/// velocity of a fling. Positions in any unit (the backends use device pixels), times in milliseconds.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TouchPress
{
    /// <summary>A press held still this long before it moves drags (thumbs, cards, splitters) instead of panning.</summary>
    public const int LongPressMs = 450;

    /// <summary>
    /// A press held still this long over an element with a context menu opens it (as a right click): the long press of
    /// every target, WinForms NT's too (docs/TOUCH.md).
    /// </summary>
    public const int ContextMenuMs = LongPressMs;

    /// <summary>The release velocity is measured over the moves of about this long before the lift.</summary>
    public const int VelocityWindowMs = 100;

    /// <summary>A finger that rested longer than this before the lift does not fling.</summary>
    public const int MaxRestBeforeFlingMs = 100;

    private readonly Queue<(long Time, double X, double Y)> _samples = new();
    private long _lastMoveTime;

    /// <summary>Gets the time the finger went down.</summary>
    public long DownTime { get; private set; }

    /// <summary>Gets where the finger went down.</summary>
    public double DownX { get; private set; }

    /// <summary>Gets where the finger went down.</summary>
    public double DownY { get; private set; }

    /// <summary>Gets whether the finger has moved past the touch slop since it went down (a long press is then over).</summary>
    public bool Moved { get; private set; }

    /// <summary>The finger went down.</summary>
    public void Down(long time, double x, double y)
    {
        DownTime = _lastMoveTime = time;
        DownX = x;
        DownY = y;
        Moved = false;
        _samples.Clear();
        _samples.Enqueue((time, x, y));
    }

    /// <summary>The finger moved; returns whether it is now past the slop (from where it went down), for the first time or again.</summary>
    public bool Move(long time, double x, double y, double slop)
    {
        _samples.Enqueue((time, x, y));
        _lastMoveTime = time;
        while (_samples.Count > 2 && time - _samples.Peek().Time > VelocityWindowMs)
        {
            _samples.Dequeue();
        }

        if (Math.Abs(x - DownX) + Math.Abs(y - DownY) > slop)
        {
            Moved = true;
        }

        return Moved;
    }

    /// <summary>Whether a press that starts moving at a time was held still long enough to drag instead of pan.</summary>
    public bool IsHeld(long time) => time - DownTime >= LongPressMs;

    /// <summary>Whether a context menu opens now: the press was held for <see cref="ContextMenuMs"/> without moving past the slop.</summary>
    public bool IsContextMenuDue(long time) => !Moved && time - DownTime >= ContextMenuMs;

    /// <summary>
    /// The release velocity (units per millisecond) of a finger lifted at a time and place, over its last moves; false
    /// when it does not fling: no move, a finger that rested more than <see cref="MaxRestBeforeFlingMs"/> before the
    /// lift (a long press, a drag that stopped), or slower than <paramref name="minimumSpeed"/> (the sum of both axes).
    /// </summary>
    public bool TryGetFlingVelocity(long time, double x, double y, double minimumSpeed, out double velocityX, out double velocityY)
    {
        velocityX = velocityY = 0;
        if (_samples.Count < 2 || time - _lastMoveTime > MaxRestBeforeFlingMs)
        {
            return false;
        }

        (long t0, double x0, double y0) = _samples.Peek();
        double ms = Math.Max(1, time - t0);
        double vx = (x - x0) / ms;
        double vy = (y - y0) / ms;
        if (Math.Abs(vx) + Math.Abs(vy) < minimumSpeed)
        {
            return false;
        }

        velocityX = vx;
        velocityY = vy;
        return true;
    }
}
