// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Android.Views;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>
/// A pen's motion events (<c>TOOL_TYPE_STYLUS</c>, <c>TOOL_TYPE_ERASER</c>) as WPF pen input
/// (<see cref="IPlatformWindowClient.OnPen"/>, on WPF's UI thread): touching, moving and lifting with the tip
/// pressure, hovering (in range), the eraser end (WPF's <c>StylusDevice.Inverted</c>) and the barrel button
/// (<c>BUTTON_STYLUS_PRIMARY</c>). WPF NT runs WPF's stylus stack for it (stylus events, plug-ins, ink) and promotes
/// the pen to the mouse. A stroke stays with the window it started in.
/// </summary>
internal sealed class PenInput
{
    private readonly AndroidPlatform _platform;
    private AndroidWindow? _window;
    private bool _down;

    internal PenInput(AndroidPlatform platform) => _platform = platform;

    /// <summary>Whether a motion event's pointer is a pen.</summary>
    internal static bool IsPen(MotionEvent e) => e.GetToolType(0) is MotionEventToolType.Stylus or MotionEventToolType.Eraser;

    /// <summary>A pen's motion event (main thread): copied and queued to WPF's UI thread.</summary>
    internal void OnMotion(MotionEvent e)
    {
        PenEventKind? kind = e.ActionMasked switch
        {
            MotionEventActions.Down => PenEventKind.Down,
            MotionEventActions.Move => PenEventKind.Move,
            MotionEventActions.Up => PenEventKind.Up,
            MotionEventActions.Cancel => PenEventKind.Up,
            MotionEventActions.HoverEnter => PenEventKind.Enter,
            MotionEventActions.HoverMove => PenEventKind.Move,
            MotionEventActions.HoverExit => PenEventKind.Leave,
            _ => null,
        };
        if (kind is not { } k)
        {
            return;
        }

        bool eraser = e.GetToolType(0) == MotionEventToolType.Eraser;
        bool barrel = (e.ButtonState & MotionEventButtonState.StylusPrimary) != 0;
        float tilt = e.GetAxisValue(Axis.Tilt);
        float orientation = e.GetAxisValue(Axis.Orientation);
        double tiltDegrees = tilt * 180 / System.Math.PI;
        double tiltX = tiltDegrees * System.Math.Sin(orientation);
        double tiltY = -tiltDegrees * System.Math.Cos(orientation);
        int time = (int)e.EventTime;

        // The batched samples of a move first (the pen moves faster than frames).
        int history = k == PenEventKind.Move ? e.HistorySize : 0;
        var samples = new (float X, float Y, float Pressure)[history + 1];
        for (int h = 0; h < history; h++)
        {
            samples[h] = (e.GetHistoricalX(h), e.GetHistoricalY(h), e.GetHistoricalPressure(h));
        }

        samples[history] = (e.GetX(), e.GetY(), e.GetPressure(0));
        bool hovering = e.ActionMasked is MotionEventActions.HoverEnter or MotionEventActions.HoverMove or MotionEventActions.HoverExit;
        _platform.PostInput(() =>
        {
            foreach ((float x, float y, float pressure) in samples)
            {
                Deliver(k, x, y, hovering ? 0 : pressure, eraser, barrel, tiltX, tiltY, time);
            }
        });
    }

    // UI thread.
    private void Deliver(PenEventKind kind, double x, double y, double pressure, bool eraser, bool barrel, double tiltX, double tiltY, int time)
    {
        if (!_down || _window is null)
        {
            AndroidWindow? at = _platform.WindowAt(x, y, out bool blocked);
            if (blocked)
            {
                at = null;
            }

            if (at != _window && _window is not null)
            {
                Send(_window, PenEventKind.Leave, x, y, 0, eraser, barrel, tiltX, tiltY, time);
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

        Send(window, kind, x, y, pressure, eraser, barrel, tiltX, tiltY, time);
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

    private static void Send(AndroidWindow window, PenEventKind kind, double x, double y, double pressure, bool eraser, bool barrel, double tiltX, double tiltY, int time)
    {
        // Screen (view) pixels to the window's client pixels.
        double cx = x - window.ScreenPosition.X;
        double cy = y - window.ScreenPosition.Y;
        if (global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug) && kind != PenEventKind.Move)
        {
            global::Android.Util.Log.Debug("WpfNt", $"pen {kind} {cx:0},{cy:0} pressure {pressure:0.00}{(eraser ? " eraser" : string.Empty)}{(barrel ? " barrel" : string.Empty)}");
        }

        window.Client.OnPen(new PenEvent(kind, cx, cy, pressure, eraser, barrel, tiltX, tiltY, time));
    }
}
