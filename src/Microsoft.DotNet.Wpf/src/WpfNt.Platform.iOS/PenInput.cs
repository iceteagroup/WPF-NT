// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using CoreGraphics;
using UIKit;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The Apple Pencil as WPF pen input (<see cref="IPlatformWindowClient.OnPen"/>): its touches
/// (<c>UITouchType.Stylus</c>) with their coalesced samples (the pencil reports up to 240 per second, faster than
/// frames), pressure (<c>force</c> / <c>maximumPossibleForce</c>) and tilt (altitude and azimuth), so WPF raises
/// StylusDown/Move/Up and an <c>InkCanvas</c> draws with pressure. The pencil has no eraser end and no barrel button
/// (the double tap of the second generation is an interaction, not a button). Hover (Apple Pencil hover on M2 iPads) is
/// not reported.
/// </summary>
internal sealed class PenInput
{
    private readonly IosPlatform _platform;
    private IosWindow? _window;
    private bool _down;

    internal PenInput(IosPlatform platform) => _platform = platform;

    /// <summary>A pencil touch (main thread; the view's points are converted with <paramref name="scale"/>).</summary>
    internal void OnTouch(UIView view, UITouch touch, PenEventKind kind, UIEvent? evt, double scale)
    {
        UITouch[] touches = kind == PenEventKind.Move && evt?.GetCoalescedTouches(touch) is { Length: > 0 } coalesced ? coalesced : [touch];
        var samples = new (double X, double Y, double Pressure, double TiltX, double TiltY)[touches.Length];
        for (int i = 0; i < touches.Length; i++)
        {
            UITouch t = touches[i];
            CGPoint p = t.GetPreciseLocation(view);
            double max = (double)t.MaximumPossibleForce;
            double pressure = max > 0 ? Math.Clamp((double)t.Force / max, 0, 1) : 0.5;
            double tilt = 90 - ((double)t.AltitudeAngle * 180 / Math.PI);
            double azimuth = (double)t.GetAzimuthAngle(view);
            samples[i] = (p.X * scale, p.Y * scale, kind == PenEventKind.Up ? 0 : pressure, tilt * Math.Cos(azimuth), tilt * Math.Sin(azimuth));
        }

        int time = Environment.TickCount;
        _platform.PostInput(() =>
        {
            foreach ((double x, double y, double pressure, double tiltX, double tiltY) in samples)
            {
                Deliver(kind, x, y, pressure, tiltX, tiltY, time);
            }

            if (kind == PenEventKind.Up)
            {
                // No hover: the pen leaves when it is lifted.
                (double x, double y, _, _, _) = samples[^1];
                Deliver(PenEventKind.Leave, x, y, 0, 0, 0, time);
            }
        });
    }

    // UI thread.
    private void Deliver(PenEventKind kind, double x, double y, double pressure, double tiltX, double tiltY, int time)
    {
        if (!_down || _window is null)
        {
            IosWindow? at = _platform.WindowAt(x, y, out bool blocked);
            if (blocked)
            {
                at = null;
            }

            if (at != _window && _window is not null)
            {
                Send(_window, PenEventKind.Leave, x, y, 0, tiltX, tiltY, time);
            }

            if (at != _window && at is not null && kind == PenEventKind.Down)
            {
                Send(at, PenEventKind.Enter, x, y, 0, tiltX, tiltY, time);
            }

            _window = at;
        }

        if (_window is not { } window)
        {
            return;
        }

        if (kind == PenEventKind.Down)
        {
            _down = true;
        }

        Send(window, kind, x, y, pressure, tiltX, tiltY, time);
        if (kind == PenEventKind.Up)
        {
            _down = false;
        }
        else if (kind == PenEventKind.Leave)
        {
            _down = false;
            _window = null;
        }
    }

    private static void Send(IosWindow window, PenEventKind kind, double x, double y, double pressure, double tiltX, double tiltY, int time)
    {
        // Screen (view) pixels to the window's client pixels.
        double cx = x - window.ScreenPosition.X;
        double cy = y - window.ScreenPosition.Y;
        if (kind != PenEventKind.Move)
        {
            IosLog.Debug($"pen {kind} {cx:0},{cy:0} pressure {pressure:0.00}");
        }

        window.Client.OnPen(new PenEvent(kind, cx, cy, pressure, false, false, tiltX, tiltY, time));
    }
}
