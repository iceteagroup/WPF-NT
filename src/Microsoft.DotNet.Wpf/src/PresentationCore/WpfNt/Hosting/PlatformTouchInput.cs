// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using TouchEvent = global::WpfNt.Platform.Windowing.TouchEvent;
using TouchEventKind = global::WpfNt.Platform.Windowing.TouchEventKind;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// A platform window's touch screen input as WPF touch input: every finger is a <see cref="PlatformTouchDevice"/>
    /// (TouchDown, TouchMove, TouchUp with their preview events and capture; manipulations with pinch, rotation and
    /// inertia on elements with <c>IsManipulationEnabled</c>). The primary finger is promoted to the left mouse button,
    /// as WPF's stylus stack promotes touch on Win32, unless its TouchDown was handled or an element manipulates it: a tap
    /// is a click (two quick taps a double click), a drag moves with the button down. The pointer leaves the window when
    /// the finger is lifted (a touch screen has no hover).
    /// </summary>
    internal sealed class PlatformTouchInput
    {
        /// <summary>
        /// Creates the touch recognizer of a window: PresentationFramework's (<c>WpfNt.Windows.Input.TouchGestures</c>,
        /// docs/TOUCH.md: stylus events and system gestures, long presses, pinches), which every window that gets
        /// <c>IPlatformWindowClient.OnTouch</c> uses. Without it (PresentationCore alone), the rules below.
        /// </summary>
        internal static Func<PlatformPresentationSource, IPlatformTouchRecognizer> RecognizerFactory { get; set; }

        private IPlatformTouchRecognizer _recognizer;
        private bool _recognizerChecked;

        private const int DoubleTapTime = 500;
        private const double DoubleTapDistance = 20;

        private readonly PlatformPresentationSource _source;
        private readonly Dictionary<int, PlatformTouchDevice> _devices = new();
        private int _promotedId = -1;
        private int _lastTapTime;
        private Point _lastTap;
        private bool _hasLastTap;

        internal PlatformTouchInput(PlatformPresentationSource source) => _source = source;

        /// <summary>Gets the fingers down on the window (for tests).</summary>
        internal int ActiveCount => _recognizer?.ActiveCount ?? _devices.Count;

        /// <summary>Reports a touch event (device pixels, client area).</summary>
        internal void Report(in TouchEvent e)
        {
            if (!_recognizerChecked)
            {
                _recognizerChecked = true;
                _recognizer = RecognizerFactory?.Invoke(_source);
            }

            if (_recognizer is { } recognizer)
            {
                recognizer.Report(e);
                return;
            }

            double scale = _source.Window?.Scale ?? 1.0;
            var position = new Point(e.X / scale, e.Y / scale);
            switch (e.Kind)
            {
                case TouchEventKind.Down:
                {
                    if (_devices.Remove(e.Id, out PlatformTouchDevice stale))
                    {
                        stale.Up(position);
                    }

                    var device = new PlatformTouchDevice(e.Id, _source);
                    _devices[e.Id] = device;
                    bool handled = device.Down(position);
                    if (e.Primary && _promotedId < 0 && !handled && !device.IsManipulating)
                    {
                        _promotedId = e.Id;
                        Mouse(PointerEventKind.Move, e, PointerButton.None, 0);
                        Mouse(PointerEventKind.ButtonDown, e, PointerButton.Left, Clicks(position, e.Timestamp));
                    }

                    break;
                }

                case TouchEventKind.Move:
                    if (_devices.TryGetValue(e.Id, out PlatformTouchDevice moved))
                    {
                        moved.Move(position);
                    }

                    if (e.Id == _promotedId)
                    {
                        Mouse(PointerEventKind.Move, e, PointerButton.None, 0);
                    }

                    break;

                default:
                    if (_devices.Remove(e.Id, out PlatformTouchDevice lifted))
                    {
                        lifted.Up(position);
                    }

                    if (e.Id == _promotedId)
                    {
                        _promotedId = -1;
                        Mouse(PointerEventKind.ButtonUp, e, PointerButton.Left, 1);
                        Mouse(PointerEventKind.Leave, e, PointerButton.None, 0);
                    }

                    break;
            }
        }

        /// <summary>Ends every touch (the window closed or was disabled).</summary>
        internal void CancelAll()
        {
            _recognizer?.CancelAll();
            foreach (PlatformTouchDevice device in _devices.Values)
            {
                device.Up(device.Position);
            }

            _devices.Clear();
            _promotedId = -1;
        }

        // A second tap close in time and place is a double click.
        private int Clicks(Point position, int time)
        {
            bool second = _hasLastTap && unchecked(time - _lastTapTime) is >= 0 and <= DoubleTapTime
                && Math.Abs(position.X - _lastTap.X) <= DoubleTapDistance && Math.Abs(position.Y - _lastTap.Y) <= DoubleTapDistance;
            _hasLastTap = !second;
            _lastTapTime = time;
            _lastTap = position;
            return second ? 2 : 1;
        }

        private void Mouse(PointerEventKind kind, in TouchEvent e, PointerButton button, int clicks)
        {
            if (_source.IsDisposed || !_source.IsInputEnabled && kind != PointerEventKind.Leave && kind != PointerEventKind.ButtonUp)
            {
                return;
            }

            _source.MouseProvider.Report(new PointerEvent(kind, e.X, e.Y, button, clicks, 0, 0, KeyModifiers.None, e.Timestamp) { Source = global::WpfNt.Platform.Windowing.PointerSource.Touch });
            if (kind == PointerEventKind.Move)
            {
                // The mouse that appears where the finger went down has not hit-tested yet.
                System.Windows.Input.Mouse.PrimaryDevice.Synchronize();
            }
        }
    }

    /// <summary>A window's touch recognizer (<see cref="PlatformTouchInput.RecognizerFactory"/>).</summary>
    internal interface IPlatformTouchRecognizer
    {
        /// <summary>Gets the fingers down.</summary>
        int ActiveCount { get; }

        /// <summary>A touch event of the window (device pixels, client area).</summary>
        void Report(in TouchEvent e);

        /// <summary>Ends every touch (the window closed or was disabled).</summary>
        void CancelAll();
    }

    /// <summary>
    /// A finger as a WPF touch device (one per touch, while it is down): WPF's touch events and, on elements with
    /// <c>IsManipulationEnabled</c>, manipulations. Positions are in the logical coordinates of the window's root.
    /// </summary>
    internal sealed class PlatformTouchDevice : TouchDevice
    {
        private Point _position;
        private TouchAction _action;

        internal PlatformTouchDevice(int id, PlatformPresentationSource source)
            : base(id)
        {
            Source = source;
        }

        /// <summary>Gets the window the finger went down on (its events stay with it).</summary>
        internal PlatformPresentationSource Source { get; }

        internal Point Position => _position;

        /// <summary>Gets whether the touch is captured by an element that manipulates it (it is not a mouse then).</summary>
        internal bool IsManipulating => Captured is UIElement { IsManipulationEnabled: true };

        /// <summary>The finger went down (logical point, client area); returns whether a TouchDown handler handled it.</summary>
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
            if (relativeTo is not null && Source.RootVisual is Visual root)
            {
                Visual target = relativeTo as Visual;
                if (target is null && relativeTo is ContentElement content)
                {
                    // A content element: the visual that contains it.
                    for (DependencyObject parent = content; parent is not null && target is null; parent = parent is ContentElement c ? ContentOperations.GetParent(c) : null)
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
