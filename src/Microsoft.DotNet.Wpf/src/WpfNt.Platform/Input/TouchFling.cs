// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;

namespace WpfNt.Platform.Input;

/// <summary>
/// The motion of a touch fling after the finger is lifted, as WPF's inertia moves a panned <c>ScrollViewer</c>
/// (<c>InertiaProcessor2D</c> with <c>ScrollViewer.PanningDeceleration</c>): the release velocity slows down at a
/// constant deceleration along its direction until it stops, after <c>speed / deceleration</c> milliseconds and
/// <c>speed² / (2 · deceleration)</c> units. The position is a function of the time since the release, so the distance
/// does not depend on how often it is stepped (the frame rate) or on late steps (a busy UI thread): a step moves by
/// where the motion is now minus where the previous step left it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TouchFling
{
    /// <summary>WPF's default deceleration of a panned scroll viewer (<c>ScrollViewer.PanningDeceleration</c>), in logical units per square millisecond.</summary>
    public const double DefaultDeceleration = 0.001;

    private readonly double _directionX;
    private readonly double _directionY;
    private readonly double _speed;
    private readonly double _deceleration;
    private readonly double _start;
    private double _lastDistance;

    /// <summary>Starts a fling.</summary>
    /// <param name="velocityX">The horizontal release velocity, in units per millisecond.</param>
    /// <param name="velocityY">The vertical release velocity, in units per millisecond.</param>
    /// <param name="deceleration">The deceleration in units per square millisecond (0: no slowing down, as in WPF).</param>
    /// <param name="startTime">The time of the release, in milliseconds (any clock the steps use too).</param>
    public TouchFling(double velocityX, double velocityY, double deceleration, double startTime)
    {
        _speed = Math.Sqrt((velocityX * velocityX) + (velocityY * velocityY));
        _directionX = _speed > 0 ? velocityX / _speed : 0;
        _directionY = _speed > 0 ? velocityY / _speed : 0;
        _deceleration = double.IsFinite(deceleration) && deceleration > 0 ? deceleration : 0;
        _start = startTime;
        Duration = _speed <= 0 ? 0 : _deceleration > 0 ? _speed / _deceleration : double.PositiveInfinity;
    }

    /// <summary>Gets how long the fling moves, in milliseconds (infinite without deceleration).</summary>
    public double Duration { get; }

    /// <summary>Gets the whole distance the fling moves, in units (infinite without deceleration).</summary>
    public double TotalDistance => DistanceAt(Duration);

    /// <summary>Gets whether the fling has come to rest (the last step reached its end).</summary>
    public bool IsFinished { get; private set; }

    /// <summary>Gets the distance moved along the fling's direction after a time since the release (milliseconds).</summary>
    public double DistanceAt(double elapsed)
    {
        double t = Math.Clamp(elapsed, 0, Duration);
        return double.IsInfinity(t) ? double.PositiveInfinity : (_speed * t) - (0.5 * _deceleration * t * t);
    }

    /// <summary>
    /// Advances the fling to a time (the clock of the start time) and gives the movement since the previous step.
    /// Returns false once the fling has come to rest (this step's movement still applies).
    /// </summary>
    public bool Step(double time, out double dx, out double dy)
    {
        double elapsed = time - _start;
        double distance = DistanceAt(elapsed);
        double step = distance - _lastDistance;
        _lastDistance = distance;
        dx = step * _directionX;
        dy = step * _directionY;
        IsFinished = elapsed >= Duration;
        return !IsFinished;
    }
}
