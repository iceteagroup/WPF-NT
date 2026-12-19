// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Android.Views;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>
/// Touch input on WPF's UI thread. Every finger is a WPF touch device (<see cref="AndroidTouchDevice"/>: touch events,
/// and manipulations with pinch and rotation on elements with <c>IsManipulationEnabled</c>). The first finger is also
/// the left mouse button, unless its touch was handled or is being manipulated: a tap is a click (two quick taps a
/// double click), a drag moves with the button down (WPF captures as for a mouse), except on a scrollable area, where
/// the press is held back: lifting the finger is a tap, moving it past the touch slop pans the area (with a fling when
/// the finger is lifted while moving), and holding it still for a moment before moving starts a normal drag. Holding
/// still on an element with a context menu (a text box) opens it, as a right click. There is no hover: the pointer
/// leaves the window when the finger is lifted.
/// </summary>
internal sealed class TouchInput
{
    private const double TouchSlopDp = 8;

    private readonly AndroidPlatform _platform;
    // The first finger's timing: pan or drag, long press, fling velocity (shared with the other mobile backend).
    private readonly TouchPress _press = new();
    // Double taps, counted from when each finger went down (shared with the other touch-first backends).
    private readonly TouchTaps _taps = new();
    private readonly Dictionary<int, AndroidTouchDevice> _devices = new();
    private Mode _mode;
    private AndroidWindow? _window;
    private ITouchScrollTarget? _scrollTarget;
    private int _primaryId = -1;
    private double _downX;
    private double _downY;
    private double _lastX;
    private double _lastY;
    private EventHandler? _fling;
    private object? _contextMenuTimer;

    internal TouchInput(AndroidPlatform platform)
    {
        _platform = platform;

        // A finger dragged past the end of the content pulls it (a rubber band, TouchOverscroll): this input ends the pull
        // when the finger is lifted (ITouchScrollTarget.End), starts no fling from a pull (it springs back) and stops its
        // fling when a step is not taken (the bounce takes over).
        WpfNt.Platform.Mobile.TouchOverscroll.Supported = true;
    }

    private enum Mode
    {
        None,
        Mouse,
        Pending,
        Panning,
        Touch,
    }

    /// <summary>
    /// Gets or sets the finder of a context menu under a point (window, logical point), for a long press. Set by
    /// <see cref="WpfNtActivity"/>.
    /// </summary>
    internal Func<AndroidWindow, double, double, bool>? ContextMenuFinder { get; set; }

    /// <summary>
    /// Gets or sets the handler of a long press (window, logical point) that comes before the context menu: true when it
    /// handled it (Android's text selection in a text box). Set by <see cref="WpfNtActivity"/>.
    /// </summary>
    internal Func<AndroidWindow, double, double, bool>? LongPressHandler { get; set; }

    /// <summary>A touch event from the view (positions in view pixels, which are screen device pixels).</summary>
    internal void OnTouch(MotionEventActions action, int actionId, TouchPointer[] pointers, long time)
    {
        // WPF counts clicks from the event times: the touch's own (uptime) clock, not the time it is handled.
        s_eventTime = (int)time;
        TouchPointer actionPointer = Find(pointers, actionId);
        switch (action)
        {
            case MotionEventActions.Down:
                EndAll();
                _primaryId = actionId;
                TouchDown(actionPointer);
                Down(actionPointer.X, actionPointer.Y, time);
                break;
            case MotionEventActions.PointerDown:
                TouchDown(actionPointer);

                // A second finger ends a pending tap: the fingers pan or manipulate.
                if (_mode == Mode.Pending)
                {
                    _mode = Mode.Panning;
                }

                CancelContextMenu();
                break;
            case MotionEventActions.Move:
                foreach (TouchPointer pointer in pointers)
                {
                    TouchMove(pointer);
                }

                // Two fingers that no element manipulates pinch: Ctrl+wheel notches to an element that zooms (the core's
                // routing, TouchGestures.PinchNotch; docs/TOUCH.md).
                Pinch(pointers, (int)time);

                if (Find(pointers, _primaryId) is { Id: >= 0 } primary)
                {
                    Move(primary.X, primary.Y, time);
                }

                break;
            case MotionEventActions.PointerUp:
                TouchUp(actionPointer);
                if (actionId == _primaryId)
                {
                    // The first finger lifted while others stay: its mouse press ends (no tap, no fling).
                    Up(actionPointer.X, actionPointer.Y, time, cancelled: _mode != Mode.Mouse);
                    _primaryId = -1;
                }

                break;
            case MotionEventActions.Up:
                TouchUp(actionPointer);
                if (actionId == _primaryId)
                {
                    Up(actionPointer.X, actionPointer.Y, time, cancelled: false);
                }

                _primaryId = -1;
                EndAll();
                break;
            case MotionEventActions.Cancel:
                if (Find(pointers, _primaryId) is { Id: >= 0 } p)
                {
                    Up(p.X, p.Y, time, cancelled: true);
                }

                _primaryId = -1;
                EndAll();
                break;
        }
    }

    private static TouchPointer Find(TouchPointer[] pointers, int id)
    {
        foreach (TouchPointer pointer in pointers)
        {
            if (pointer.Id == id)
            {
                return pointer;
            }
        }

        return new TouchPointer(-1, 0, 0);
    }

    // WPF touch devices: one per finger, on the window the first finger went down on.

    private void TouchDown(TouchPointer pointer)
    {
        AndroidWindow? window = _devices.Count > 0 ? First()?.Window : _platform.WindowAt(pointer.X, pointer.Y, out _);
        if (window is null || pointer.Id < 0)
        {
            return;
        }

        var device = new AndroidTouchDevice(pointer.Id, window);
        _devices[pointer.Id] = device;
        bool handled = device.Down(ToClient(window, pointer));
        if (device.Captured is System.Windows.Controls.ScrollViewer)
        {
            // A scroll viewer with a panning mode manipulates the touch: the platform pans scroll viewers itself (with
            // the tap, long press and fling rules above) and the touch stays a mouse.
            device.Capture(null);
        }

        if (pointer.Id == _primaryId && (handled || device.IsManipulating))
        {
            _touchClaimed = true;
        }
    }

    private bool _touchClaimed;

    private AndroidTouchDevice? First()
    {
        foreach (AndroidTouchDevice device in _devices.Values)
        {
            return device;
        }

        return null;
    }

    private void TouchMove(TouchPointer pointer)
    {
        if (_devices.TryGetValue(pointer.Id, out AndroidTouchDevice? device))
        {
            device.Move(ToClient(device.Window, pointer));
        }
    }

    private void TouchUp(TouchPointer pointer)
    {
        if (_devices.Remove(pointer.Id, out AndroidTouchDevice? device))
        {
            device.Up(ToClient(device.Window, pointer));
        }
    }

    private readonly WpfNt.Platform.Mobile.TouchPinch _pinch = new();

    private void Pinch(TouchPointer[] pointers, int time)
    {
        AndroidTouchDevice? a = null;
        AndroidTouchDevice? b = null;
        foreach (AndroidTouchDevice device in _devices.Values)
        {
            if (a is null)
            {
                a = device;
            }
            else
            {
                b = device;
                break;
            }
        }

        if (a is null || b is null || Find(pointers, a.Id) is not { Id: >= 0 } pa || Find(pointers, b.Id) is not { Id: >= 0 } pb)
        {
            _pinch.Reset();
            return;
        }

        AndroidTouchDevice first = a;
        AndroidTouchDevice second = b;
        AndroidDispatcherLoop.Guard(() => _pinch.Move(first.Window.Client as System.Windows.PresentationSource, first.Id, ToClient(first.Window, pa), second.Id, ToClient(first.Window, pb), first.IsManipulating || second.IsManipulating, time));
    }

    private void EndAll()
    {
        _pinch.Reset();
        foreach (AndroidTouchDevice device in _devices.Values)
        {
            AndroidDispatcherLoop.Guard(() => device.Up(device.GetTouchPoint(null!).Position));
        }

        _devices.Clear();
    }

    private static System.Windows.Point ToClient(AndroidWindow window, TouchPointer pointer)
    {
        double scale = window.Scale;
        return new System.Windows.Point((pointer.X - window.ScreenPosition.X) / scale, (pointer.Y - window.ScreenPosition.Y) / scale);
    }

    // The first finger as the mouse.

    private double Slop => TouchSlopDp * _platform.Density;

    private static readonly bool Trace = global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug);

    private static int s_eventTime;

    private void Down(double x, double y, long time)
    {
        StopFling();
        CancelContextMenu();
        bool claimed = _touchClaimed;
        _touchClaimed = false;
        _window = _platform.WindowAt(x, y, out _);
        _scrollTarget = null;
        if (_window is null)
        {
            _mode = Mode.None;
            return;
        }

        _downX = _lastX = x;
        _downY = _lastY = y;
        _press.Down(time, x, y);
        if (claimed)
        {
            // Handled as touch (a TouchDown handler, or a manipulation): no mouse.
            _mode = Mode.Touch;
            return;
        }

        double scale = _window.Scale;
        double cx = (x - _window.ScreenPosition.X) / scale;
        double cy = (y - _window.ScreenPosition.Y) / scale;
        _scrollTarget = _platform.ScrollTargetFinder?.Invoke(_window, cx, cy);
        bool contextMenu = ContextMenuFinder?.Invoke(_window, cx, cy) == true;
        if (_scrollTarget is not null || contextMenu)
        {
            // Tap, pan, drag or long press: decided by the next events (by their times, not by a timer, so that a slow
            // UI thread does not turn a quick swipe into a long press). Over a context menu the press is held back so
            // that a long press keeps the selection the menu acts on.
            _mode = Mode.Pending;
        }
        else
        {
            Press();
        }

        if (contextMenu)
        {
            AndroidWindow window = _window;
            _contextMenuTimer = _platform.PostDelayed(() => OpenContextMenu(window), TouchPress.ContextMenuMs);
        }

        if (Trace)
        {
            global::Android.Util.Log.Debug("WpfNt", $"touch down {x},{y} t={time} window={_window.Handle} scroll={_scrollTarget?.GetType().Name ?? "none"}");
        }
    }

    // Held still: the press becomes a right click (a context menu opens on its release).
    private void OpenContextMenu(AndroidWindow window)
    {
        _contextMenuTimer = null;
        if (_window != window || _mode is not (Mode.Mouse or Mode.Pending) || _press.Moved)
        {
            return;
        }

        if (Trace)
        {
            global::Android.Util.Log.Debug("WpfNt", $"long press {_downX},{_downY}: context menu");
        }

        if (_mode == Mode.Mouse)
        {
            SendScreen(window, PointerEventKind.ButtonUp, _downX, _downY, PointerButton.Left, 1);
        }

        // A text box selects the word with Android's handles and toolbar instead.
        double scale = window.Scale;
        if (LongPressHandler?.Invoke(window, (_downX - window.ScreenPosition.X) / scale, (_downY - window.ScreenPosition.Y) / scale) == true)
        {
            _mode = Mode.Touch;
            return;
        }

        SendScreen(window, PointerEventKind.ButtonDown, _downX, _downY, PointerButton.Right, 1);
        SendScreen(window, PointerEventKind.ButtonUp, _downX, _downY, PointerButton.Right, 1);
        _mode = Mode.Touch;
    }

    private void CancelContextMenu()
    {
        _platform.CancelDelayed(_contextMenuTimer);
        _contextMenuTimer = null;
    }

    private void Move(double x, double y, long time)
    {
        if (_window is null || _mode is Mode.None or Mode.Touch)
        {
            return;
        }

        bool moved = _press.Move(time, x, y, Slop);
        if (moved)
        {
            CancelContextMenu();
        }

        if (_mode == Mode.Pending && moved)
        {
            if (_press.IsHeld(time) || _scrollTarget is null)
            {
                // Held still, then moved: a drag with the button down (thumbs, cards, splitters).
                PressHeldBack(time);
            }
            else
            {
                _mode = Mode.Panning;
                _scrollTarget?.Begin((x - _downX) / _window.Scale, (y - _downY) / _window.Scale);

                // Pan from where the finger is now (the slop is not scrolled).
                _lastX = x;
                _lastY = y;
            }
        }

        if (_mode == Mode.Mouse)
        {
            SendScreen(_window, PointerEventKind.Move, x, y, PointerButton.None, 0);
        }
        else if (_mode == Mode.Panning && _devices.Count <= 1)
        {
            double scale = _window.Scale;
            _scrollTarget?.ScrollBy((_lastX - x) / scale, (_lastY - y) / scale);
        }

        _lastX = x;
        _lastY = y;
    }

    private void Up(double x, double y, long time, bool cancelled)
    {
        CancelContextMenu();
        AndroidWindow? window = _window;
        Mode mode = _mode;
        _mode = Mode.None;
        if (window is null)
        {
            return;
        }

        if (mode == Mode.Pending && !cancelled)
        {
            // A tap on a scrollable area or a text box: the press that was held back, then its release.
            PressHeldBack(time);
            mode = Mode.Mouse;
            x = _downX;
            y = _downY;
        }

        if (mode == Mode.Mouse)
        {
            SendScreen(window, PointerEventKind.ButtonUp, x, y, PointerButton.Left, 1);
        }
        else if (mode == Mode.Panning)
        {
            _scrollTarget?.End();
        }

        // Content pulled past its end springs back instead of flinging (TouchOverscroll).
        if (mode == Mode.Panning && !cancelled && _scrollTarget is { SpringsBack: false } target
            && _press.TryGetFlingVelocity(time, x, y, 0.3 * window.Scale, out double vx, out double vy))
        {
            // The release velocity over the last 100 ms or so of moves. A finger that rested longer before it was lifted
            // (a long press, a drag that stopped) does not fling.
            StartFling(target, window.Scale, vx, vy);
        }

        // No hover on a touch screen: the pointer leaves when the finger is lifted.
        Send(window, PointerEventKind.Leave, 0, 0, PointerButton.None, 0);
        _window = null;
    }

    // The left button goes down where the finger went down. A second tap close in time and place is a double click
    // (24 dp), counted from the times the fingers went down (TouchTaps).
    private void Press()
    {
        if (_window is null)
        {
            return;
        }

        int clicks = _taps.Press(_press.DownTime, _downX, _downY, 24 * _platform.Density);
        _mode = Mode.Mouse;
        SendScreen(_window, PointerEventKind.Move, _downX, _downY, PointerButton.None, 0);
        SendScreen(_window, PointerEventKind.ButtonDown, _downX, _downY, PointerButton.Left, clicks);
    }

    // A press held back until a later event (the release of a tap, the move of a drag): it is sent with the time the
    // finger went down, as WPF counts double clicks from its events' timestamps (from the releases, a double tap
    // whose second tap was held a little longer was two single clicks); the event that decided it keeps its own time.
    private void PressHeldBack(long time)
    {
        s_eventTime = (int)_press.DownTime;
        Press();
        s_eventTime = (int)time;
    }

    private void SendScreen(AndroidWindow window, PointerEventKind kind, double x, double y, PointerButton button, int clicks)
    {
        InputState.SetCursorPosition((int)Math.Round(x), (int)Math.Round(y));
        Send(window, kind, x - window.ScreenPosition.X, y - window.ScreenPosition.Y, button, clicks);
    }

    private static void Send(AndroidWindow window, PointerEventKind kind, double x, double y, PointerButton button, int clicks) =>
        window.Client.OnPointer(new PointerEvent(kind, x, y, button, clicks, 0, 0, KeyModifiers.None, s_eventTime) { Source = PointerSource.Touch });

    // Keeps scrolling after the finger was lifted, slowing down as WPF's inertia slows a panned ScrollViewer (its
    // PanningDeceleration, constant along the release direction). The position follows the time since the release
    // (TouchFling), stepped once per frame from the frame callback, so the distance is the same at any frame rate and
    // a late frame catches up instead of losing distance. Velocities in device pixels per millisecond.
    private void StartFling(ITouchScrollTarget target, double scale, double vx, double vy)
    {
        var fling = new TouchFling(vx / scale, vy / scale, target.Deceleration, Now);
        EventHandler? step = null;
        step = (_, _) =>
        {
            bool moving = fling.Step(Now, out double dx, out double dy);
            bool moved = (dx == 0 && dy == 0) || target.ScrollBy(-dx, -dy);
            if (!moving || !moved)
            {
                System.Windows.Media.CompositionTarget.Rendering -= step;
                if (_fling == step)
                {
                    _fling = null;
                }
            }
        };

        _fling = step;
        System.Windows.Media.CompositionTarget.Rendering += step;
        if (Trace)
        {
            global::Android.Util.Log.Debug("WpfNt", $"fling {vx / scale:0.00},{vy / scale:0.00} dp/ms: {fling.TotalDistance:0} dp in {fling.Duration:0} ms");
        }
    }

    // The fling's clock: milliseconds (fractional) of the monotonic high-resolution clock.
    private static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    private void StopFling()
    {
        if (_fling is { } step)
        {
            System.Windows.Media.CompositionTarget.Rendering -= step;
        }

        _fling = null;
    }
}
