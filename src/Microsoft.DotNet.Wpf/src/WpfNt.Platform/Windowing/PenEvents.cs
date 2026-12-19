// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform.Windowing;

/// <summary>The kind of a pen event.</summary>
public enum PenEventKind
{
    /// <summary>The pen came in range above the window (hovering).</summary>
    Enter,

    /// <summary>The pen touched the surface.</summary>
    Down,

    /// <summary>The pen moved (touching or hovering).</summary>
    Move,

    /// <summary>The pen left the surface.</summary>
    Up,

    /// <summary>The pen went out of range.</summary>
    Leave,
}

/// <summary>
/// A pen (stylus) event: WPF's stylus events (<c>StylusDown</c>, <c>StylusMove</c>, <c>StylusUp</c>,
/// <c>StylusInAirMove</c>, <c>StylusInRange</c>/<c>OutOfRange</c>) with pressure, the eraser end (<c>Inverted</c>) and
/// the barrel button, promoted to the mouse as Windows does. Positions are in device pixels relative to the client
/// area.
/// </summary>
/// <param name="Kind">The kind of event.</param>
/// <param name="X">The horizontal position.</param>
/// <param name="Y">The vertical position.</param>
/// <param name="Pressure">The tip pressure from 0 to 1 (0.5 when the pen reports none).</param>
/// <param name="Eraser">Whether the eraser end is used (WPF's <c>StylusDevice.Inverted</c>).</param>
/// <param name="Barrel">Whether the barrel button is pressed.</param>
/// <param name="TiltX">The tilt along X in degrees (-90 to 90).</param>
/// <param name="TiltY">The tilt along Y in degrees (-90 to 90).</param>
/// <param name="Timestamp">The time in milliseconds (<c>Environment.TickCount</c> clock).</param>
public readonly record struct PenEvent(PenEventKind Kind, double X, double Y, double Pressure, bool Eraser, bool Barrel, double TiltX, double TiltY, int Timestamp);
