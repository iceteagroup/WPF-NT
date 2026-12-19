// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MS.Internal.WpfNt.Hosting;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Windows.Input
{
    /// <summary>
    /// What scrolls under a finger for <see cref="TouchGestures"/>: a backend's pan target (the touch-first backends: the
    /// scroll chain under the finger with overscroll). Distances in logical units, positive: the content moves up/left.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITouchPanTarget
    {
        /// <summary>Gets how quickly a fling slows down (logical units per square millisecond).</summary>
        double Deceleration { get; }

        /// <summary>Gets whether the pan ended with the content pulled past its end: it springs back, no fling.</summary>
        bool SpringsBack { get; }

        /// <summary>The pan starts: the finger moved this far from where it went down (the direction may lock an axis).</summary>
        void Begin(double dx, double dy);

        /// <summary>Scrolls; false when nothing was taken (a fling step at the end stops the fling).</summary>
        bool ScrollBy(double dx, double dy);

        /// <summary>The finger was lifted: what follows is a fling.</summary>
        void End();

        /// <summary>A short description for traces.</summary>
        string Describe();
    }

    /// <summary>
    /// A backend's side of <see cref="TouchGestures"/>: its windows, its pointer routing, its pan targets, its fling
    /// clock and its small hooks. Positions are in the backend's units (its device pixels, the page's for the web backends).
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITouchGestureHost
    {
        /// <summary>Gets the backend's units per logical unit (the touch slop and the double tap distance are logical).</summary>
        double Scale { get; }

        /// <summary>The backend's window under a point, or null.</summary>
        object? WindowAt(double x, double y);

        /// <summary>The window's presentation source while it takes input (null: disabled under a modal dialog, closed).</summary>
        PresentationSource? SourceOf(object window);

        /// <summary>A point of the backend in a window's client area (logical units).</summary>
        Point ToClient(object window, double x, double y);

        /// <summary>The window's units per logical unit.</summary>
        double WindowScale(object window);

        /// <summary>
        /// Delivers the primary finger as the mouse through the backend's pointer routing (activation, capture, the
        /// window under the point), marked as touch input: kind 0 move, 1 down, 2 up, 3 cancel; button 0 left, 2 right;
        /// clicks: the click count counted here (0: let the backend count).
        /// </summary>
        void SendPointer(int kind, double x, double y, int button, int time, int clicks);

        /// <summary>The finger was lifted without being the mouse (a pan, a handled touch): no hover, the pointer leaves.</summary>
        void Leave();

        /// <summary>
        /// The pan target at a point of a window (null: nothing the backend pans; WPF's own manipulation of a scroll
        /// viewer with a panning mode still pans it). <paramref name="wheel"/> sends wheel notches at the point.
        /// </summary>
        ITouchPanTarget? FindPan(object window, Visual root, Point client, Action<int> wheel);

        /// <summary>The first finger went down (window null: outside the windows, or a disabled one): the backend arms its on-screen keyboard.</summary>
        void FingerDown(int id, object? window, Visual? root, Point client)
        {
        }

        /// <summary>
        /// Gets whether the fling after a lift runs elsewhere (the remote page runs it and sends its steps:
        /// <see cref="TouchGestures.FlingStep"/>); else it runs on WPF's frame clock (<c>CompositionTarget.Rendering</c>,
        /// which the backend's own frame clock drives).
        /// </summary>
        bool ExternalFling => false;

        /// <summary>
        /// Gets whether the backend pans scroll viewers itself (the touch-first backends: every scroll viewer pans, as on
        /// a phone): WPF's manipulation of a scroll viewer is then not used. False on the desktop backends, where a
        /// scroll viewer pans through WPF's manipulation when its <c>PanningMode</c> says so, as on Windows.
        /// </summary>
        bool PansScrollViewers => true;

        /// <summary>Reports an exception of a handler; true when it was reported (the input goes on).</summary>
        bool ReportUnhandled(Exception e) => false;

        /// <summary>Gets whether <see cref="Trace"/> writes.</summary>
        bool TraceEnabled => false;

        /// <summary>Writes a trace line.</summary>
        void Trace(string text)
        {
        }
    }

    /// <summary>
    /// Fingers turned into WPF's input, the same on every touch target (docs/TOUCH.md): the backends give the raw fingers
    /// (<see cref="Down"/>, <see cref="Move"/>, <see cref="Up"/>, <see cref="Cancel"/>: id, position, time) and keep only
    /// their frame clock and small hooks (<see cref="ITouchGestureHost"/>). For each finger:
    /// <list type="bullet">
    ///  <item>a WPF touch device (TouchDown, TouchMove, TouchUp with their preview events), so that elements with
    ///  <c>IsManipulationEnabled</c> get WPF's manipulations (translation, scale and rotation from two fingers, inertia);</item>
    ///  <item>for the first finger, WPF's stylus events on the touch stylus device (StylusDown/Move/Up and the system
    ///  gestures Tap, RightTap, Drag, HoldEnter, HoldLeave) and the mouse, as WPF promotes touch on Windows, unless a
    ///  Stylus or Touch handler handled the press or an element manipulates the finger: the mouse events carry the touch
    ///  stylus device (<c>MouseEventArgs.StylusDevice</c>).</item>
    /// </list>
    /// The first finger as the mouse: on something the backend pans (<see cref="ITouchGestureHost.FindPan"/>) or that
    /// has a context menu, the press is held back: a tap is a click (two quick taps a double click), a move past
    /// <see cref="TouchSlop"/> pans it (a fling after a lift while moving), holding still for <see cref="LongPressMs"/>
    /// opens the context menu (a right click) or, then moved, drags. Elsewhere the finger is the left button at once.
    /// Two fingers pinch: with no manipulation and no handled touch, each <see cref="PinchStep"/> of zoom is a Ctrl+wheel
    /// notch to the nearest element under the fingers that zooms with the wheel (<see cref="TakesPinch"/>), never to one
    /// that would only scroll. Times are milliseconds of the events' clock.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class TouchGestures
    {
        /// <summary>Distance in logical units a finger may move before a press becomes a pan or a drag (WinForms NT's and Android's 8).</summary>
        public const double TouchSlop = 8;

        /// <summary>A finger held still this long is a long press: the context menu (a right click), HoldEnter, or then moved a drag.</summary>
        public const int LongPressMs = TouchPress.LongPressMs;

        /// <summary>The change of the fingers' distance (its logarithm) that makes one Ctrl+wheel notch: a factor of 1.2.</summary>
        public const double PinchStep = 0.18;

        /// <summary>A pinch starts when the fingers' distance changed this much (logical units), not for two resting fingers.</summary>
        public const double PinchSlop = 8;

        private readonly ITouchGestureHost _host;
        private readonly TouchPress _press = new();
        private readonly TouchTaps _taps = new();
        private readonly Dictionary<int, GestureTouchDevice> _devices = new();
        private Mode _mode;
        private object? _window;
        private PresentationSource? _source;
        private ITouchPanTarget? _panTarget;
        private int _primaryId = -1;
        private double _downX;
        private double _downY;
        private double _lastX;
        private double _lastY;
        private int _downTime;
        private Fling? _fling;
        private EventHandler? _flingFrame;
        private DispatcherTimer? _holdTimer;
        private bool _touchClaimed;
        private bool _contextMenuAtDown;
        private bool _holding;
        private bool _dragged;
        private int _secondId = -1;
        private double _pinchDistance;
        private double _pinchRest;
        private double _pinchStartDistance;
        private bool _pinchStarted;
        private Mode _beforePinch;

        /// <summary>Creates the recognizer of a backend.</summary>
        public TouchGestures(ITouchGestureHost host)
        {
            _host = host;
        }

        private enum Mode
        {
            None,
            Mouse,      // the finger is the left mouse button
            Pending,    // held back: a tap, a pan or a long press?
            Panning,
            Touch,      // handled as touch (a Touch or Stylus handler, a manipulation, a context menu opened): no mouse
            Pinching,   // two fingers
            Ignore,     // a finger of a pinch is still down: nothing until all are lifted
        }

        // The fling after a lift: run here on WPF's frame clock, or elsewhere (the steps come through FlingStep).
        private sealed record Fling(int Pointer, object Window, ITouchPanTarget Target);

        /// <summary>Gets whether a finger is down.</summary>
        public bool IsActive => _devices.Count > 0 || _mode != Mode.None;

        /// <summary>Gets whether a fling runs (or, run elsewhere, its steps are taken).</summary>
        public bool IsFlinging => _fling is not null;

        /// <summary>Gets the fingers down.</summary>
        public int FingerCount => _devices.Count;

        /// <summary>A finger went down at a point of the backend at a time; the first one is the primary finger.</summary>
        public void Down(int id, double x, double y, int time)
        {
            if (_devices.Count == 0 || _primaryId < 0)
            {
                EndAll();
                _primaryId = id;
                TouchDown(id, x, y, _host.WindowAt(x, y));
                PrimaryDown(id, x, y, time);
                return;
            }

            TouchDown(id, x, y, First()?.Window);
            if (_secondId < 0 && _mode is not (Mode.Ignore or Mode.Pinching or Mode.None))
            {
                StartPinch(id, time);
            }
        }

        /// <summary>A finger moved.</summary>
        public void Move(int id, double x, double y, int time)
        {
            if (_devices.TryGetValue(id, out GestureTouchDevice? device))
            {
                Guard(() => device.Move(ToClient(device.Window, x, y)));
                device.HostX = x;
                device.HostY = y;
            }

            if (_mode == Mode.Pinching)
            {
                if (id == _primaryId || id == _secondId)
                {
                    Pinch(time);
                }

                return;
            }

            if (id == _primaryId)
            {
                PrimaryMove(x, y, time);
            }
        }

        /// <summary>A finger was lifted.</summary>
        public void Up(int id, double x, double y, int time) => End(id, x, y, time, cancelled: false);

        /// <summary>The platform canceled a finger (its input went elsewhere): it ends without a click.</summary>
        public void Cancel(int id, double x, double y, int time) => End(id, x, y, time, cancelled: true);

        private void End(int id, double x, double y, int time, bool cancelled)
        {
            if (_devices.Remove(id, out GestureTouchDevice? device))
            {
                Guard(() => device.Up(ToClient(device.Window, x, y)));
            }

            if (_mode == Mode.Pinching && !_pinchStarted && (id == _secondId || id == _primaryId))
            {
                // Two fingers that never pinched: the first finger's gesture goes on (or ends as it would have).
                _secondId = -1;
                _mode = _beforePinch;
            }

            if (_mode is Mode.Pinching or Mode.Ignore)
            {
                if (id == _secondId)
                {
                    _secondId = -1;
                }

                if (id == _primaryId)
                {
                    _primaryId = -1;
                    if (device is not null)
                    {
                        PlatformStylusDevices.Touch.Report(device.Source, device.Position, inAir: true);
                    }
                }

                _mode = Mode.Ignore;
                if (_devices.Count == 0)
                {
                    _mode = Mode.None;
                    _window = null;
                    _source = null;
                    _host.Leave();
                    EndAll();
                }

                return;
            }

            if (id == _primaryId)
            {
                // The first finger lifted while others stay: its press ends (no tap, no fling); a cancel never taps.
                PrimaryUp(id, x, y, time, cancelled || (_devices.Count > 0 && _mode != Mode.Mouse));
                _primaryId = -1;
            }

            if (_devices.Count == 0)
            {
                EndAll();
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // WPF touch devices: one per finger, on the window the first finger went down on.
        // -------------------------------------------------------------------------------------------------------------

        private void TouchDown(int id, double x, double y, object? window)
        {
            if (window is null || _host.SourceOf(window) is not { RootVisual: not null } source)
            {
                return;
            }

            var device = new GestureTouchDevice(id, window, source) { HostX = x, HostY = y };
            _devices[id] = device;
            Point client = ToClient(window, x, y);
            if (id == _primaryId)
            {
                // WPF's order: the stylus events, then the touch events promoted from them, then the mouse.
                PlatformStylusDevice stylus = PlatformStylusDevices.Touch;
                stylus.TapCount = 1;
                stylus.Report(source, client, inAir: false);
                Guard(() => device.StylusHandled = stylus.Raise(Stylus.PreviewStylusDownEvent, Stylus.StylusDownEvent, Environment.TickCount));
            }

            bool handled = false;
            Guard(() => handled = device.Down(client));
            device.Handled = handled || device.StylusHandled;
            if (_host.PansScrollViewers && device.Captured is ScrollViewer)
            {
                // A scroll viewer with a panning mode manipulates the touch: the backend pans scroll viewers itself (with
                // the tap, long press and fling rules here) and the touch stays a mouse.
                device.Capture(null);
            }

            if (id == _primaryId && (device.Handled || device.IsManipulating))
            {
                _touchClaimed = true;
            }
        }

        private GestureTouchDevice? First()
        {
            foreach (GestureTouchDevice device in _devices.Values)
            {
                return device;
            }

            return null;
        }

        private void EndAll()
        {
            foreach (GestureTouchDevice device in _devices.Values)
            {
                Guard(() => device.Up(device.Position));
            }

            _devices.Clear();
            _secondId = -1;
        }

        private Point ToClient(object window, double x, double y) => _host.ToClient(window, x, y);

        private void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (_host.ReportUnhandled(e))
            {
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // The first finger as the mouse
        // -------------------------------------------------------------------------------------------------------------

        private double Slop => TouchSlop * _host.Scale;

        private void PrimaryDown(int id, double x, double y, int time)
        {
            StopFling();
            CancelHold();
            bool claimed = _touchClaimed;
            _touchClaimed = false;
            _window = _host.WindowAt(x, y);
            _source = _window is null ? null : _host.SourceOf(_window);
            _panTarget = null;
            _holding = false;
            _dragged = false;
            _downX = _lastX = x;
            _downY = _lastY = y;
            _downTime = time;
            _press.Down(time, x, y);
            if (_window is null || _source is null)
            {
                // Outside the windows, or a window under a modal dialog: the platform's own rules (the dialog comes forward).
                _mode = Mode.Mouse;
                _window = null;
                Send(1, x, y, 0, time);
                _host.FingerDown(id, null, null, default);
                return;
            }

            Point client = ToClient(_window, x, y);
            Visual? root = _source.RootVisual;

            // The soft keyboard: the backend arms it for this finger, if it is on something that takes text.
            _host.FingerDown(id, _window, root, client);
            if (claimed)
            {
                // Handled as touch (a Touch or Stylus handler, or a manipulation): no mouse.
                _mode = Mode.Touch;
                StartHold(time, contextMenu: false);
                return;
            }

            bool contextMenu = false;
            _contextMenuAtDown = false;
            if (root is not null)
            {
                object window = _window;
                PresentationSource source = _source;
                Guard(() => _panTarget = _host.FindPan(window, root, client, notches => Wheel(source, window, client, notches)));
                contextMenu = HasContextMenu(root, client);
                _contextMenuAtDown = contextMenu;
            }

            if (_panTarget is not null || contextMenu)
            {
                // Tap, pan, drag or long press: decided by the next events (by their times, not by a timer, so that a slow
                // loop does not turn a quick swipe into a long press). Over a context menu the press is held back so that a
                // long press keeps the selection the menu acts on.
                _mode = Mode.Pending;
            }
            else
            {
                Press(time);
            }

            StartHold(time, contextMenu);
            if (_host.TraceEnabled)
            {
                _host.Trace($"touch down {x:0},{y:0} t={time} pan={_panTarget?.Describe() ?? "none"} menu={contextMenu}");
            }
        }

        // The wheel notches of a control that scrolls itself on the wheel, at the finger.
        private static void Wheel(PresentationSource source, object window, Point client, int notches)
        {
            if (source is PlatformPresentationSource platform && !platform.IsDisposed)
            {
                double scale = platform.Window?.Scale ?? 1;
                platform.MouseProvider.Report(new PointerEvent(PointerEventKind.Wheel, client.X * scale, client.Y * scale, PointerButton.None, 0, 0, notches, KeyModifiers.None, Environment.TickCount) { Source = PointerSource.Touch });
            }
        }

        // A finger held still: HoldEnter after LongPressMs, and over a context menu the menu (a right click).
        private void StartHold(int time, bool contextMenu)
        {
            object? window = _window;
            _holdTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(LongPressMs) };
            _holdTimer.Tick += (_, _) =>
            {
                CancelHold();
                if (_window != window || _press.Moved || _mode is Mode.None or Mode.Pinching or Mode.Ignore or Mode.Panning)
                {
                    return;
                }

                Hold(time + LongPressMs, contextMenu);
            };
            _holdTimer.Start();
        }

        private void Hold(int time, bool contextMenu)
        {
            if (!_holding)
            {
                _holding = true;
                Gesture(SystemGesture.HoldEnter, time);
            }

            if (contextMenu && _mode is Mode.Mouse or Mode.Pending)
            {
                OpenContextMenu(time);
            }
        }

        // Held still: the press becomes a right click (a context menu opens on its release).
        private void OpenContextMenu(int time)
        {
            if (_host.TraceEnabled)
            {
                _host.Trace($"touch long press: mode={_mode} moved={_press.Moved}");
            }

            if (_mode == Mode.Mouse)
            {
                Send(2, _downX, _downY, 0, time);
            }

            Gesture(SystemGesture.RightTap, time);
            Send(1, _downX, _downY, 2, time, clicks: 1);
            Send(2, _downX, _downY, 2, time);
            _mode = Mode.Touch;
        }

        private void CancelHold()
        {
            _holdTimer?.Stop();
            _holdTimer = null;
        }

        private void PrimaryMove(double x, double y, int time)
        {
            if (_window is null || _mode is Mode.None)
            {
                return;
            }

            bool moved = _press.Move(time, x, y, Slop);
            if (moved)
            {
                CancelHold();
            }

            StylusMove(x, y);
            if (_mode == Mode.Touch)
            {
                return;
            }

            if (moved && !_dragged && _mode is Mode.Mouse or Mode.Pending)
            {
                if (_holding)
                {
                    _holding = false;
                    Gesture(SystemGesture.HoldLeave, time);
                }

                if (_mode == Mode.Mouse || _press.IsHeld(time) || _panTarget is null)
                {
                    _dragged = true;
                    Gesture(SystemGesture.Drag, time);
                }
            }

            if (_mode == Mode.Pending && moved)
            {
                if (_press.IsHeld(time) || _panTarget is null)
                {
                    // Held still, then moved: a drag with the button down (thumbs, cards, splitters).
                    Press(_downTime);
                }
                else
                {
                    _mode = Mode.Panning;
                    double s = _host.WindowScale(_window);
                    ITouchPanTarget? started = _panTarget;
                    Guard(() => started?.Begin((x - _downX) / s, (y - _downY) / s));

                    // Pan from where the finger is now (the slop is not scrolled).
                    _lastX = x;
                    _lastY = y;
                }
            }

            if (_mode == Mode.Mouse)
            {
                Send(0, x, y, -1, time);
            }
            else if (_mode == Mode.Panning && _devices.Count <= 1)
            {
                // A finger's scroll: the scroll layer gets a finger's margin (ScrollInput).
                ScrollInput.NoteTouchPan();
                double scale = _host.WindowScale(_window);
                ITouchPanTarget? target = _panTarget;
                double dx = (_lastX - x) / scale;
                double dy = (_lastY - y) / scale;
                Guard(() => target?.ScrollBy(dx, dy));
            }

            _lastX = x;
            _lastY = y;
        }

        private void StylusMove(double x, double y)
        {
            if (_source is null || _window is null || !_devices.ContainsKey(_primaryId))
            {
                return;
            }

            PlatformStylusDevice stylus = PlatformStylusDevices.Touch;
            stylus.Report(_source, ToClient(_window, x, y), inAir: false);
            Guard(() => stylus.Raise(Stylus.PreviewStylusMoveEvent, Stylus.StylusMoveEvent, Environment.TickCount));
        }

        private void PrimaryUp(int id, double x, double y, int time, bool cancelled)
        {
            CancelHold();
            object? window = _window;
            Mode mode = _mode;
            if (_host.TraceEnabled)
            {
                _host.Trace($"touch up {x:0},{y:0} t={time} mode={mode} cancelled={cancelled}");
            }

            // The stylus events of the lift, before the mouse's (WPF's order); a tap that moved less than the slop is a
            // Tap gesture.
            if (_source is not null && window is not null)
            {
                PlatformStylusDevice stylus = PlatformStylusDevices.Touch;
                stylus.Report(_source, ToClient(window, x, y), inAir: false);
                if (!cancelled && !_press.Moved && !_holding && mode is Mode.Mouse or Mode.Pending or Mode.Touch)
                {
                    Gesture(SystemGesture.Tap, time);
                }

                Guard(() => stylus.Raise(Stylus.PreviewStylusUpEvent, Stylus.StylusUpEvent, Environment.TickCount));
                if (_holding)
                {
                    Gesture(SystemGesture.HoldLeave, time);
                }

                stylus.Report(_source, ToClient(window, x, y), inAir: true);
            }

            _holding = false;
            _mode = Mode.None;
            _window = null;
            _source = null;
            if (window is null)
            {
                if (mode == Mode.Mouse)
                {
                    Send(cancelled ? 3 : 2, x, y, 0, time);
                }

                return;
            }

            if (mode == Mode.Pending && !cancelled && _contextMenuAtDown && _press.IsContextMenuDue(time))
            {
                // Held still past the long press and the timer has not run yet (a busy loop): the long press is decided by
                // the events' times, as the pans are.
                _window = window;
                _source = _host.SourceOf(window);
                _mode = Mode.Pending;
                OpenContextMenu(time);
                _window = null;
                _source = null;
                _mode = Mode.None;
                _host.Leave();
                return;
            }

            if (mode == Mode.Pending && !cancelled)
            {
                // A tap on a scrollable area or a text box: the press that was held back, then its release. The press is
                // sent with the time the finger went down, as WPF counts double clicks from its events' timestamps.
                _window = window;
                Press(_downTime);
                _window = null;
                mode = Mode.Mouse;
                x = _downX;
                y = _downY;
            }

            if (mode == Mode.Mouse)
            {
                Send(cancelled ? 3 : 2, x, y, 0, time);
            }
            else
            {
                _panTarget?.End();
                if (_host.TraceEnabled && mode == Mode.Panning)
                {
                    _host.Trace($"touch pan ended: {_panTarget?.Describe() ?? "none"}");
                }

                // Content pulled past its end springs back instead of flinging.
                if (mode == Mode.Panning && !cancelled && _panTarget is { SpringsBack: false } target)
                {
                    StartFling(id, window, target, x, y, time);
                }

                // No hover on a touch screen: the pointer leaves when the finger is lifted.
                _host.Leave();
            }
        }

        // The left button goes down where the finger went down, at a time (when it went down). A second tap close in time
        // and place is a double click (24 logical units), counted from the times the fingers went down (TouchTaps).
        private void Press(int time)
        {
            if (_window is null)
            {
                return;
            }

            int clicks = _taps.Press(_press.DownTime, _downX, _downY, 24 * _host.Scale);
            _mode = Mode.Mouse;
            Send(0, _downX, _downY, -1, time);
            Send(1, _downX, _downY, 0, time, clicks);
        }

        private void Send(int kind, double x, double y, int button, int time, int clicks = 0) =>
            Guard(() => _host.SendPointer(kind, x, y, button, time, clicks));

        private void Gesture(SystemGesture gesture, int time)
        {
            if (_source is null)
            {
                return;
            }

            Guard(() => PlatformStylusDevices.Touch.RaiseSystemGesture(gesture, time));
        }

        /// <summary>Whether a long press at a point (the root's coordinates) opens a context menu: a text box, or an element with one.</summary>
        public static bool HasContextMenu(Visual root, Point point)
        {
            for (DependencyObject? d = HitTest(root, point); d is not null; d = Parent(d))
            {
                switch (d)
                {
                    case TextBoxBase or PasswordBox:
                        return true;
                    case FrameworkElement { ContextMenu: not null }:
                        return true;
                }
            }

            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The fling
        // -------------------------------------------------------------------------------------------------------------

        private void StartFling(int pointer, object window, ITouchPanTarget target, double x, double y, int time)
        {
            if (_host.ExternalFling)
            {
                // The steps come from where the fling runs (FlingStep).
                _fling = new Fling(pointer, window, target);
                return;
            }

            // The release velocity over the last 100 ms or so of moves; a finger that rested longer before it was lifted
            // (a long press, a drag that stopped) does not fling.
            double scale = _host.WindowScale(window);
            if (!_press.TryGetFlingVelocity(time, x, y, 0.3 * scale, out double vx, out double vy))
            {
                return;
            }

            // Keeps scrolling after the lift, slowing down as WPF's inertia slows a panned ScrollViewer (its
            // PanningDeceleration). The position follows the time since the release (TouchFling), stepped each frame of
            // WPF's frame clock (CompositionTarget.Rendering, driven by the backend's: requestAnimationFrame, Choreographer,
            // CADisplayLink, Wayland frame callbacks), so the distance is the same at any frame rate.
            var fling = new TouchFling(vx / scale, vy / scale, target.Deceleration, Now);
            var running = new Fling(pointer, window, target);
            _fling = running;
            EventHandler? step = null;
            step = (_, _) =>
            {
                bool moving = fling.Step(Now, out double dx, out double dy);
                bool moved = true;
                ScrollInput.NoteTouchPan();
                Guard(() => moved = (dx == 0 && dy == 0) || target.ScrollBy(-dx, -dy));
                if (!moving || !moved || _fling != running)
                {
                    CompositionTarget.Rendering -= step;
                    if (_flingFrame == step)
                    {
                        _flingFrame = null;
                    }

                    if (_fling == running)
                    {
                        _fling = null;
                    }
                }
            };
            _flingFrame = step;
            CompositionTarget.Rendering += step;
            if (_host.TraceEnabled)
            {
                _host.Trace($"fling {vx / scale:0.00},{vy / scale:0.00} px/ms: {fling.TotalDistance:0} px in {fling.Duration:0} ms");
            }
        }

        // The fling's clock: milliseconds (fractional) of the monotonic high-resolution clock.
        private static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        /// <summary>Stops a fling (a finger went down).</summary>
        public void StopFling()
        {
            if (_flingFrame is { } step)
            {
                CompositionTarget.Rendering -= step;
                _flingFrame = null;
            }

            _fling = null;
        }

        /// <summary>
        /// A step of a fling run elsewhere (<see cref="ITouchGestureHost.ExternalFling"/>: the remote page), (dx, dy) in the
        /// backend's units in the finger's direction. Applied to what the finger panned, as its moves were; a step that is
        /// not taken (the end: the content bounces) ends the fling, and so does a new touch.
        /// </summary>
        public void FlingStep(int pointer, double dx, double dy)
        {
            if (_fling is not { } fling || fling.Pointer != pointer)
            {
                return;
            }

            if (_host.SourceOf(fling.Window) is null)
            {
                _fling = null;
                return;
            }

            double scale = _host.WindowScale(fling.Window);
            bool moved = true;
            ScrollInput.NoteTouchPan();
            Guard(() => moved = (dx == 0 && dy == 0) || fling.Target.ScrollBy(-dx / scale, -dy / scale));
            if (!moved && _fling == fling)
            {
                _fling = null;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Two fingers
        // -------------------------------------------------------------------------------------------------------------

        private void StartPinch(int id, int time)
        {
            if (!_devices.TryGetValue(id, out GestureTouchDevice? second) || !_devices.TryGetValue(_primaryId, out GestureTouchDevice? first))
            {
                return;
            }

            // Two fingers: a pinch once their distance changes (Pinch). Until then the first finger's press stays (a
            // second finger resting is touch only, as on Windows); its pan pauses.
            CancelHold();
            StopFling();
            _beforePinch = _mode;
            _mode = Mode.Pinching;
            _secondId = id;
            _pinchDistance = _pinchStartDistance = Distance(first, second);
            _pinchRest = 0;
            _pinchStarted = false;
        }

        // The pinch starts: whatever the first finger started is abandoned: its press (the capture goes, so no click
        // follows), its pan (no fling), its long press.
        private void Abandon(int time)
        {
            if (_holding)
            {
                _holding = false;
                Gesture(SystemGesture.HoldLeave, time);
            }

            if (_beforePinch == Mode.Mouse)
            {
                Guard(() => Mouse.Capture(null));
                Send(2, _lastX, _lastY, 0, time);
            }
            else if (_beforePinch == Mode.Panning)
            {
                ITouchPanTarget? target = _panTarget;
                Guard(() => target?.End());
            }

            if (_beforePinch != Mode.Touch)
            {
                _host.Leave();
            }

            _beforePinch = Mode.Ignore;
        }

        private static double Distance(GestureTouchDevice a, GestureTouchDevice b)
        {
            double dx = b.HostX - a.HostX;
            double dy = b.HostY - a.HostY;
            return Math.Sqrt((dx * dx) + (dy * dy));
        }

        // Two fingers moved: an element under them manipulates them (WPF's ManipulationDelta.Scale), or each PinchStep of
        // zoom is a Ctrl+wheel notch at their midpoint to the element that zooms with it.
        private void Pinch(int time)
        {
            if (!_devices.TryGetValue(_primaryId, out GestureTouchDevice? first) || !_devices.TryGetValue(_secondId, out GestureTouchDevice? second))
            {
                return;
            }

            if (first.IsManipulating || second.IsManipulating || first.Handled || second.Handled)
            {
                return;
            }

            double distance = Distance(first, second);
            if (!_pinchStarted)
            {
                if (Math.Abs(distance - _pinchStartDistance) < PinchSlop * _host.Scale)
                {
                    return;
                }

                _pinchStarted = true;
                Abandon(time);
            }

            if (distance < 1 || _pinchDistance < 1)
            {
                _pinchDistance = distance;
                return;
            }

            _pinchRest += Math.Log(distance / _pinchDistance);
            _pinchDistance = distance;
            Point mid = ToClient(first.Window, (first.HostX + second.HostX) / 2, (first.HostY + second.HostY) / 2);
            while (Math.Abs(_pinchRest) >= PinchStep)
            {
                int notch = _pinchRest > 0 ? 120 : -120;
                _pinchRest -= Math.Sign(_pinchRest) * PinchStep;
                PresentationSource source = first.Source;
                Guard(() => PinchNotch(source, mid, notch, time));
            }
        }

        [ThreadStatic]
        private static bool t_pinchNotch;

        /// <summary>
        /// Gets whether the wheel event being raised is a notch of a pinch: it goes only to an element that zooms with
        /// it (<see cref="TakesPinch"/>), and scroll viewers do not scroll with it.
        /// </summary>
        public static bool IsPinchNotch => t_pinchNotch;

        /// <summary>
        /// One Ctrl+wheel notch of a pinch at a point of a window (logical units of its client area): to the nearest
        /// element under the point that zooms with the wheel (<see cref="TakesPinch"/>), nowhere else. Returns whether one
        /// took it. Used by every backend (those that keep their own recognizer too).
        /// </summary>
        public static bool PinchNotch(PresentationSource source, Point point, int delta, int timestamp)
        {
            if (source?.RootVisual is not Visual root || source.IsDisposed)
            {
                return false;
            }

            UIElement? target = null;
            for (DependencyObject? d = HitTest(root, point); d is not null && target is null; d = Parent(d))
            {
                if (d is UIElement element && TakesPinch(element))
                {
                    target = element;
                }
            }

            if (target is null)
            {
                return false;
            }

            // The mouse is where the fingers are (zoom handlers zoom around e.GetPosition).
            if (source is PlatformPresentationSource platform && platform.Window is { } window)
            {
                platform.MouseProvider.Report(new PointerEvent(PointerEventKind.Move, point.X * window.Scale, point.Y * window.Scale, PointerButton.None, 0, 0, 0, KeyModifiers.None, timestamp) { Source = PointerSource.Touch });
            }

            // Ctrl is down for the notch (Keyboard.Modifiers), as for a touchpad's pinch on Windows.
            bool ctrl = InputState.IsDown(0x11);
            bool leftCtrl = InputState.IsDown(0xA2);
            InputState.SetKey(0x11, true);
            InputState.SetKey(0xA2, true);
            t_pinchNotch = true;
            try
            {
                var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, timestamp, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
                target.RaiseEvent(preview);
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, timestamp, delta) { RoutedEvent = Mouse.MouseWheelEvent, Handled = preview.Handled };
                target.RaiseEvent(wheel);
                return true;
            }
            finally
            {
                t_pinchNotch = false;
                InputState.SetKey(0x11, ctrl);
                InputState.SetKey(0xA2, leftCtrl);
            }
        }

        private static readonly MethodInfo? s_onMouseWheel = typeof(UIElement).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(MouseWheelEventArgs)], null);
        private static readonly MethodInfo? s_onPreviewMouseWheel = typeof(UIElement).GetMethod("OnPreviewMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(MouseWheelEventArgs)], null);

        /// <summary>
        /// Whether an element zooms with Ctrl+wheel, so that a pinch's notches go to it: WPF's document viewers
        /// (DocumentViewer, FlowDocumentScrollViewer, FlowDocumentPageViewer, FlowDocumentReader), an element marked
        /// with <see cref="ZoomsWithWheelProperty"/> (the modern zooming controls), one with a MouseWheel or
        /// PreviewMouseWheel handler of the application, or an application's element that overrides OnMouseWheel or
        /// OnPreviewMouseWheel. Never a scroll viewer, a list or a text box that only scroll.
        /// </summary>
        public static bool TakesPinch(UIElement element)
        {
            if (element.ReadLocalValue(ZoomsWithWheelProperty) is bool marked)
            {
                return marked;
            }

            if (element is DocumentViewer or FlowDocumentScrollViewer or FlowDocumentPageViewer or FlowDocumentReader)
            {
                return true;
            }

            if (GetZoomsWithWheel(element))
            {
                return true;
            }

            if (element is ScrollViewer or ItemsControl or TextBoxBase or ScrollBar)
            {
                return false;
            }

            if (element.EventHandlersStore is { } handlers && (handlers.Contains(Mouse.MouseWheelEvent) || handlers.Contains(Mouse.PreviewMouseWheelEvent)))
            {
                return true;
            }

            return Overrides(element, s_onMouseWheel) || Overrides(element, s_onPreviewMouseWheel);
        }

        // An override of the application (not of WPF, nor of WPF NT's assemblies).
        private static bool Overrides(UIElement element, MethodInfo? method)
        {
            if (method is null)
            {
                return false;
            }

            MethodInfo? found = element.GetType().GetMethod(method.Name, BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(MouseWheelEventArgs)], null);
            Assembly? assembly = found?.DeclaringType?.Assembly;
            return found is not null && found.GetBaseDefinition() == method.GetBaseDefinition() && assembly != typeof(UIElement).Assembly
                && assembly != typeof(FrameworkElement).Assembly && assembly?.GetName().Name?.StartsWith("WpfNt.", StringComparison.Ordinal) != true;
        }

        /// <summary>
        /// Marks an element that zooms with Ctrl+wheel (true) or not (false), for a pinch's notches; unset: decided by
        /// <see cref="TakesPinch"/>'s rules.
        /// </summary>
        public static readonly DependencyProperty ZoomsWithWheelProperty = DependencyProperty.RegisterAttached(
            "ZoomsWithWheel", typeof(bool), typeof(TouchGestures), new PropertyMetadata(false));

        /// <summary>Gets whether an element is marked as zooming with Ctrl+wheel.</summary>
        public static bool GetZoomsWithWheel(DependencyObject element) => (bool)element.GetValue(ZoomsWithWheelProperty);

        /// <summary>Marks an element as zooming with Ctrl+wheel (a pinch's notches go to it).</summary>
        public static void SetZoomsWithWheel(DependencyObject element, bool value) => element.SetValue(ZoomsWithWheelProperty, value);

        // -------------------------------------------------------------------------------------------------------------
        // Hit testing, as the mouse finds elements (invisible and not hit test visible elements skipped)
        // -------------------------------------------------------------------------------------------------------------

        private static DependencyObject? HitTest(Visual root, Point point)
        {
            DependencyObject? hit = null;
            VisualTreeHelper.HitTest(
                root,
                d => d switch
                {
                    UIElement { IsVisible: false } or UIElement { IsHitTestVisible: false } => HitTestFilterBehavior.ContinueSkipSelfAndChildren,
                    UIElement3D { IsVisible: false } or UIElement3D { IsHitTestVisible: false } => HitTestFilterBehavior.ContinueSkipSelfAndChildren,
                    _ => HitTestFilterBehavior.Continue,
                },
                result =>
                {
                    hit = result.VisualHit;
                    return HitTestResultBehavior.Stop;
                },
                new PointHitTestParameters(point));
            return hit;
        }

        private static DependencyObject? Parent(DependencyObject d) =>
            d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
    }

    /// <summary>
    /// A finger as a WPF touch device (one per finger, while it is down): WPF's touch events (TouchDown, TouchMove, TouchUp
    /// with their preview events and capture) and manipulations on elements with <c>IsManipulationEnabled</c>. Positions
    /// are in the logical coordinates of the window's root.
    /// </summary>
    internal sealed class GestureTouchDevice : TouchDevice
    {
        private Point _position;
        private TouchAction _action;

        internal GestureTouchDevice(int id, object window, PresentationSource source)
            : base(id)
        {
            Window = window;
            Source = source;
        }

        /// <summary>Gets the backend's window the finger went down on (its events stay with it).</summary>
        internal object Window { get; }

        /// <summary>Gets the window's presentation source.</summary>
        internal PresentationSource Source { get; }

        internal Point Position => _position;

        /// <summary>Gets or sets where the finger is, in the backend's units.</summary>
        internal double HostX { get; set; }

        /// <summary>Gets or sets where the finger is, in the backend's units.</summary>
        internal double HostY { get; set; }

        /// <summary>Gets or sets whether a Touch or Stylus handler handled the finger's press (it is not a mouse, nor a pinch's notches).</summary>
        internal bool Handled { get; set; }

        /// <summary>Gets or sets whether a Stylus handler handled the finger's press.</summary>
        internal bool StylusHandled { get; set; }

        /// <summary>Gets whether the touch is captured by an element that manipulates it (the touch is not a mouse then).</summary>
        internal bool IsManipulating => Captured is UIElement { IsManipulationEnabled: true };

        /// <summary>The finger went down at a point of the window's client area (logical units); returns whether a TouchDown handler handled it.</summary>
        internal bool Down(Point position)
        {
            if (Source.IsDisposed || Source.RootVisual is null)
            {
                return false;
            }

            _position = position;
            _action = TouchAction.Down;
            SetActiveSource(Source);
            Activate();
            return ReportDown();
        }

        internal bool Move(Point position)
        {
            if (!IsActive || position == _position)
            {
                return false;
            }

            _position = position;
            _action = TouchAction.Move;
            return ReportMove();
        }

        internal bool Up(Point position)
        {
            if (!IsActive)
            {
                return false;
            }

            _position = position;
            _action = TouchAction.Up;
            bool handled = ReportUp();
            if (IsActive)
            {
                Deactivate();
            }

            return handled;
        }

        public override TouchPoint GetTouchPoint(IInputElement relativeTo)
        {
            Point point = _position;
            if (relativeTo is not null && ActiveSource?.RootVisual is Visual root)
            {
                Visual? target = relativeTo as Visual;
                if (target is null && relativeTo is DependencyObject d)
                {
                    // A content element: the visual that contains it.
                    for (DependencyObject? parent = d; parent is not null && target is null; parent = LogicalTreeHelper.GetParent(parent))
                    {
                        target = parent as Visual;
                    }
                }

                if (target is not null && target != root && root.IsAncestorOf(target) && root.TransformToDescendant(target) is { } transform)
                {
                    point = transform.Transform(point);
                }
            }

            return new TouchPoint(this, point, new Rect(point, new Size(1, 1)), _action);
        }

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) => new();
    }
}
