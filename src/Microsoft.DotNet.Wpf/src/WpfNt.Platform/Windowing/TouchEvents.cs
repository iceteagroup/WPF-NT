// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform.Windowing;

/// <summary>The kind of a touch event.</summary>
public enum TouchEventKind
{
    /// <summary>A finger touched the screen.</summary>
    Down,

    /// <summary>A finger moved.</summary>
    Move,

    /// <summary>A finger was lifted.</summary>
    Up,

    /// <summary>The system canceled the touch (its input went elsewhere): it ends without a click.</summary>
    Cancel,
}

/// <summary>
/// A touch event: one finger of a touch screen, as WPF's touch events (<c>TouchDown</c>, <c>TouchMove</c>,
/// <c>TouchUp</c>, manipulations), the primary finger promoted to the mouse when WPF does not handle its touch.
/// Positions are in device pixels relative to the client area.
/// </summary>
/// <param name="Kind">The kind of event.</param>
/// <param name="Id">The finger's identifier, unique while it touches.</param>
/// <param name="X">The horizontal position.</param>
/// <param name="Y">The vertical position.</param>
/// <param name="Primary">Whether it is the first finger of the touches (the one promoted to the mouse).</param>
/// <param name="Timestamp">The time in milliseconds (<c>Environment.TickCount</c> clock).</param>
public readonly record struct TouchEvent(TouchEventKind Kind, int Id, double X, double Y, bool Primary, int Timestamp);
