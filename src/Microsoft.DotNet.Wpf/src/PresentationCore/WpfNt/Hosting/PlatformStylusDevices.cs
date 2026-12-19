// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;
using System.Windows.Media;
using PointerSource = global::WpfNt.Platform.Windowing.PointerSource;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The stylus devices of WPF NT's fingers and of a pen that a backend delivers as the mouse (docs/TOUCH.md, "Pointer
    /// source"): mouse input promoted from them carries one as <c>MouseEventArgs.StylusDevice</c>, as WPF's stylus stack
    /// promotes touch and pens on Windows, so code that checks <c>e.StylusDevice != null</c> (no hover effects for a
    /// finger) works on a phone. Pure mouse input keeps it null. The touch device also raises WPF's stylus events for the
    /// fingers that the touch recognizer reports (StylusDown/Move/Up with their preview events, and the system gestures:
    /// Tap, RightTap, Drag, HoldEnter, HoldLeave), with the finger's position as its one stylus point. A pen that goes
    /// through WPF's pointer stylus stack (<see cref="PlatformStylusInputProvider"/>) has that stack's own device instead.
    /// </summary>
    internal static class PlatformStylusDevices
    {
        private static PlatformStylusDevice s_touch;
        private static PlatformStylusDevice s_pen;

        /// <summary>Gets the stylus device of the fingers (its tablet is of type <see cref="TabletDeviceType.Touch"/>).</summary>
        internal static PlatformStylusDevice Touch => s_touch ??= new PlatformStylusDevice(TabletDeviceType.Touch, "WPF NT touch", 0x57540);

        /// <summary>Gets the stylus device of a pen a backend delivers as the mouse (tablet of type <see cref="TabletDeviceType.Stylus"/>).</summary>
        internal static PlatformStylusDevice Pen => s_pen ??= new PlatformStylusDevice(TabletDeviceType.Stylus, "WPF NT pen", 0x57541);

        /// <summary>The stylus device of mouse input from a source, or null for the mouse.</summary>
        internal static StylusDevice For(PointerSource source) => source switch
        {
            PointerSource.Touch => Touch.StylusDevice,
            PointerSource.Pen => Pen.StylusDevice,
            _ => null,
        };
    }

    /// <summary>A tablet of WPF NT's own stylus devices (the touch screen, a pen delivered as the mouse).</summary>
    internal sealed class PlatformTabletDevice : TabletDeviceBase
    {
        private readonly StylusDeviceCollection _styluses;

        internal PlatformTabletDevice(TabletDeviceType type, string name, int id, PlatformStylusDevice stylus)
            : base(new TabletDeviceInfo
            {
                Id = id,
                Name = name,
                PlugAndPlayId = name,
                DeviceType = type,
                HardwareCapabilities = TabletHardwareCapabilities.Integrated | TabletHardwareCapabilities.SupportsPressure,
                SizeInfo = new TabletDeviceSizeInfo(new Size(1, 1), new Size(1, 1)),
                StylusPointProperties = new ReadOnlyCollection<StylusPointProperty>(new List<StylusPointProperty>
                {
                    StylusPointPropertyInfoDefaults.X,
                    StylusPointPropertyInfoDefaults.Y,
                    StylusPointPropertyInfoDefaults.NormalPressure,
                }),
                PressureIndex = 2,
                StylusDevicesInfo = Array.Empty<StylusDeviceInfo>(),
            })
        {
            _styluses = new StylusDeviceCollection(new StylusDeviceBase[] { stylus });
        }

        internal override IInputElement Target => _styluses.Count > 0 ? _styluses[0].Target : null;

        internal override PresentationSource ActiveSource => _styluses.Count > 0 ? _styluses[0].ActiveSource : null;

        internal override StylusDeviceCollection StylusDevices => _styluses;

        // 24 logical units, as a finger's double tap on the touch-first backends.
        internal override Size DoubleTapSize => new Size(24, 24);
    }

    /// <summary>
    /// One of WPF NT's own stylus devices (<see cref="PlatformStylusDevices"/>). Its mouse state is the system's (the
    /// promoted mouse input keeps the buttons and the position), its position the last one reported
    /// (<see cref="Report"/>), its target what it captured, else the element under it.
    /// </summary>
    internal sealed class PlatformStylusDevice : StylusDeviceBase
    {
        private readonly PlatformTabletDevice _tablet;
        private readonly StylusButtonCollection _buttons;
        private readonly int _id;
        private PresentationSource _source;
        private Point _position;
        private bool _inAir = true;
        private IInputElement _captured;
        private CaptureMode _captureMode;
        private int _tapCount = 1;

        internal PlatformStylusDevice(TabletDeviceType type, string name, int id)
        {
            _id = id;
            _tablet = new PlatformTabletDevice(type, name, id, this);
            _buttons = new StylusButtonCollection(new List<StylusButton>());
        }

        /// <summary>Gets the type of the device's tablet.</summary>
        internal TabletDeviceType Type => _tablet.Type;

        protected override void Dispose(bool disposing) => _disposed = true;

        /// <summary>Notes where the device is (logical units of the source's root) and whether it touches.</summary>
        internal void Report(PresentationSource source, Point position, bool inAir)
        {
            _source = source;
            _position = position;
            _inAir = inAir;
            if (inAir && _captured is not null && _captureMode != CaptureMode.None)
            {
                // As WPF's stylus devices: the capture ends with the contact.
                _captured = null;
                _captureMode = CaptureMode.None;
            }
        }

        /// <summary>
        /// Raises a stylus event pair for the device at its position (logical units of the source's root): the preview
        /// event, then the bubbling one, on what the device captured, else the element under it. Returns whether a
        /// handler handled it.
        /// </summary>
        internal bool Raise(RoutedEvent preview, RoutedEvent bubble, int timestamp)
        {
            if (Target is not DependencyObject target)
            {
                return false;
            }

            StylusEventArgs args = bubble == Stylus.StylusDownEvent ? new StylusDownEventArgs(StylusDevice, timestamp) : new StylusEventArgs(StylusDevice, timestamp);
            args.RoutedEvent = preview;
            RaiseOn(target, args);
            bool handled = args.Handled;
            StylusEventArgs second = bubble == Stylus.StylusDownEvent ? new StylusDownEventArgs(StylusDevice, timestamp) : new StylusEventArgs(StylusDevice, timestamp);
            second.RoutedEvent = bubble;
            second.Handled = handled;
            RaiseOn(target, second);
            return second.Handled;
        }

        /// <summary>Raises a system gesture (PreviewStylusSystemGesture, StylusSystemGesture) at the device's position.</summary>
        internal bool RaiseSystemGesture(SystemGesture gesture, int timestamp)
        {
            if (Target is not DependencyObject target)
            {
                return false;
            }

            var preview = new StylusSystemGestureEventArgs(StylusDevice, timestamp, gesture) { RoutedEvent = Stylus.PreviewStylusSystemGestureEvent };
            RaiseOn(target, preview);
            var args = new StylusSystemGestureEventArgs(StylusDevice, timestamp, gesture) { RoutedEvent = Stylus.StylusSystemGestureEvent, Handled = preview.Handled };
            RaiseOn(target, args);
            return args.Handled;
        }

        private static void RaiseOn(DependencyObject target, RoutedEventArgs args)
        {
            switch (target)
            {
                case UIElement element:
                    element.RaiseEvent(args);
                    break;
                case ContentElement content:
                    content.RaiseEvent(args);
                    break;
                case UIElement3D element3D:
                    element3D.RaiseEvent(args);
                    break;
            }
        }

        internal override IInputElement Target => _captured ?? DirectlyOver;

        internal override PresentationSource ActiveSource => _source is { IsDisposed: false } source ? source : null;

        internal override PresentationSource CriticalActiveSource => ActiveSource;

        internal override void UpdateEventStylusPoints(RawStylusInputReport report, bool resetIfNoOverride)
        {
        }

        internal override StylusPoint RawStylusPoint => new StylusPoint(_position.X, _position.Y);

        internal override bool IsValid => true;

        internal override IInputElement DirectlyOver
        {
            get
            {
                if (ActiveSource?.RootVisual is UIElement root)
                {
                    return root.InputHitTest(_position);
                }

                return null;
            }
        }

        internal override IInputElement Captured => _captured;

        internal override CaptureMode CapturedMode => _captureMode;

        internal override bool Capture(IInputElement element, CaptureMode captureMode)
        {
            _captured = captureMode == CaptureMode.None ? null : element;
            _captureMode = element is null ? CaptureMode.None : captureMode;
            return true;
        }

        internal override bool Capture(IInputElement element) => Capture(element, element is null ? CaptureMode.None : CaptureMode.Element);

        internal override void Synchronize()
        {
        }

        internal override TabletDevice TabletDevice => _tablet.TabletDevice;

        internal override string Name => _tablet.Name;

        internal override int Id => _id;

        internal override StylusPointCollection GetStylusPoints(IInputElement relativeTo) => GetStylusPoints(relativeTo, _tablet.StylusPointDescription);

        internal override StylusPointCollection GetStylusPoints(IInputElement relativeTo, StylusPointDescription subsetToReformatTo)
        {
            Point point = GetPosition(relativeTo);
            var points = new StylusPointCollection(new[] { new StylusPoint(point.X, point.Y, 0.5f) });
            if (subsetToReformatTo is null)
            {
                return points;
            }

            try
            {
                return points.Reformat(subsetToReformatTo);
            }
            catch (ArgumentException)
            {
                return points;
            }
        }

        internal override StylusButtonCollection StylusButtons => _buttons;

        internal override Point GetPosition(IInputElement relativeTo)
        {
            Point point = _position;
            if (relativeTo is not null && ActiveSource?.RootVisual is Visual root)
            {
                Visual target = relativeTo as Visual;
                if (target is null && relativeTo is ContentElement content)
                {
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

            return point;
        }

        internal override bool InAir => _inAir;

        internal override bool Inverted => false;

        internal override bool InRange => !_inAir;

        internal override int DoubleTapDeltaX => 24;

        internal override int DoubleTapDeltaY => 24;

        internal override int DoubleTapDeltaTime => 500;

        // The promoted mouse input keeps the system's state: the position and the buttons are the mouse's.
        internal override Point GetMouseScreenPosition(MouseDevice mouseDevice) => mouseDevice.GetScreenPositionFromSystem();

        internal override MouseButtonState GetMouseButtonState(MouseButton mouseButton, MouseDevice mouseDevice) => mouseDevice.GetButtonStateFromSystem(mouseButton);

        internal override int TapCount
        {
            get => _tapCount;
            set => _tapCount = value;
        }

        internal override StylusPlugInCollection GetCapturedPlugInCollection(ref bool elementHasCapture)
        {
            elementHasCapture = false;
            return null;
        }

        internal override StylusPlugInCollection CurrentVerifiedTarget { get; set; }
    }
}
