// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;

namespace WpfNt.Platform.Input;

/// <summary>
/// The touch-first backends' double tap (Android, iOS, the browser): a second press close in time and place to the
/// first is a double click (a word selected in a text box, a row opened). Counted from when each finger went down, as a
/// mouse counts its button presses, also for a press the backend held back until the finger was lifted (over a text
/// box or a scrollable area, where the press may still become a pan or a long press): the release of the second tap
/// can arrive late (iOS delivers it after a main thread busy with the soft keyboard the first tap opened), and counted
/// from the releases the two taps were then too far apart. The press sent to WPF for such a tap carries the same down
/// time (WPF's <c>MouseDevice</c> counts clicks from its events' timestamps). Times in milliseconds.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TouchTaps
{
    /// <summary>The longest time from one press to the next of a double tap (the platforms' double click time).</summary>
    public const int DoubleTapMs = 400;

    private long _lastTime = long.MinValue;
    private double _lastX;
    private double _lastY;

    /// <summary>
    /// A press that goes to WPF as the left button: returns 2 when it is the second of a double tap (the count then
    /// starts again), else 1.
    /// </summary>
    /// <param name="downTime">When the finger went down.</param>
    /// <param name="x">Where it went down.</param>
    /// <param name="y">Where it went down.</param>
    /// <param name="distance">How far apart the two presses may be (sum of both axes, the units of the positions).</param>
    public int Press(long downTime, double x, double y, double distance)
    {
        bool second = _lastTime != long.MinValue && downTime - _lastTime < DoubleTapMs && downTime >= _lastTime
            && Math.Abs(x - _lastX) + Math.Abs(y - _lastY) < distance;
        _lastTime = second ? long.MinValue : downTime;
        _lastX = x;
        _lastY = y;
        return second ? 2 : 1;
    }
}
