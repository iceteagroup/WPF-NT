// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Windows;
using WpfNt.Windows.Input;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// The pinch of two fingers for the backends that keep their own recognizer (Android and iOS <c>TouchInput</c>, which
/// cannot be built in every development environment): when no element manipulates the fingers (WPF's
/// <c>ManipulationDelta.Scale</c> then), each <see cref="TouchGestures.PinchStep"/> of zoom is a Ctrl+wheel notch at
/// their midpoint, routed as the core recognizer routes it (<see cref="TouchGestures.PinchNotch"/>: only to an element
/// that zooms with the wheel, never to one that would scroll). Positions in logical units of the window's client area.
/// </summary>
internal sealed class TouchPinch
{
    private int _a = -1;
    private int _b = -1;
    private double _start;
    private double _distance;
    private double _rest;
    private bool _started;

    /// <summary>Forgets the fingers (a finger was lifted, the touches ended).</summary>
    internal void Reset() => _a = _b = -1;

    /// <summary>
    /// Two fingers (ids, positions) of a window moved; <paramref name="manipulated"/>: an element manipulates one of them
    /// (no notches). Returns the notches sent.
    /// </summary>
    internal int Move(PresentationSource? source, int a, Point pa, int b, Point pb, bool manipulated, int time)
    {
        double distance = (pb - pa).Length;
        if (a != _a || b != _b)
        {
            _a = a;
            _b = b;
            _start = _distance = distance;
            _rest = 0;
            _started = false;
            return 0;
        }

        if (manipulated || source is null)
        {
            _distance = distance;
            return 0;
        }

        if (!_started)
        {
            if (Math.Abs(distance - _start) < TouchGestures.PinchSlop)
            {
                return 0;
            }

            _started = true;
        }

        if (distance < 1 || _distance < 1)
        {
            _distance = distance;
            return 0;
        }

        _rest += Math.Log(distance / _distance);
        _distance = distance;
        var mid = new Point((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2);
        int sent = 0;
        while (Math.Abs(_rest) >= TouchGestures.PinchStep)
        {
            int notch = _rest > 0 ? 120 : -120;
            _rest -= Math.Sign(_rest) * TouchGestures.PinchStep;
            TouchGestures.PinchNotch(source, mid, notch, time);
            sent++;
        }

        return sent;
    }
}
