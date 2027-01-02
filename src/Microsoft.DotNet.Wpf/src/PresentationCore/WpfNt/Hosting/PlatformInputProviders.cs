// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InputState = global::WpfNt.Platform.Input.InputState;
using PixelSize = global::WpfNt.Platform.Windowing.PixelSize;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using IPlatformWindowClient = global::WpfNt.Platform.Windowing.IPlatformWindowClient;
using PlatformWindowOptions = global::WpfNt.Platform.Windowing.PlatformWindowOptions;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using KeyEvent = global::WpfNt.Platform.Windowing.KeyEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PlatformCursor = global::WpfNt.Platform.Windowing.PlatformCursor;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>Reports a platform window's pointer events as WPF raw mouse input (WPF NT's <c>HwndMouseInputProvider</c>).</summary>
    internal sealed class PlatformMouseInputProvider : IMouseInputProvider, IDisposable
    {
        private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_TRACE_INPUT") is not null;
        private readonly PlatformPresentationSource _source;
        private InputProviderSite _site;
        private bool _active;
        private bool _captured;
        private bool _leftDown;
        private double _lastX;
        private double _lastY;
        private double _wheelRemainder;   // the part of the wheel deltas, in 1/120 notches, not raised yet

        internal PlatformMouseInputProvider(PlatformPresentationSource source)
        {
            _source = source;
            _site = InputManager.Current.RegisterInputProvider(this);
        }

        public void Dispose()
        {
            // Another window that has the capture by now: a menu that opened while this one faded out.
            PlatformMouseInputProvider other = InputState.CaptureWindow is var captureWindow && captureWindow != IntPtr.Zero && captureWindow != _source.Window?.Handle
                && PlatformPresentationSource.FromHandle(captureWindow) is { IsDisposed: false, MouseProvider: { _site: not null } provider } ? provider : null;

            // The closed window isn't the mouse's any more: MouseDevice would keep it until another window has the pointer.
            if (_site is not null && Mouse.PrimaryDevice.ActiveSource == _source)
            {
                _active = false;
                if (other is not null)
                {
                    // The mouse is that window's now. A Deactivate would take the capture away, and close the menu.
                    (int x, int y) = InputState.CursorPosition;
                    Point client = PointUtil.ScreenToClient(new Point(x, y), other._source);
                    other._active = true;
                    other._site.ReportInput(new RawMouseInputReport(InputMode.Foreground, Environment.TickCount, other._source, RawMouseActions.Activate, (int)Math.Round(client.X), (int)Math.Round(client.Y), 0, IntPtr.Zero));
                }
                else
                {
                    _site.ReportInput(new RawMouseInputReport(InputMode.Foreground, Environment.TickCount, _source, RawMouseActions.Deactivate, 0, 0, 0, IntPtr.Zero));
                }
            }

            _site?.Dispose();
            _site = null;

            // As WM_CAPTURECHANGED when a window with the capture is destroyed.
            if (_captured)
            {
                _captured = false;
                if (InputState.CaptureWindow == (_source.Window?.Handle ?? IntPtr.Zero))
                {
                    InputState.CaptureWindow = IntPtr.Zero;
                }

                if (other is null)
                {
                    ReportCancelCapture(this);
                }
            }
        }

        internal bool IsAlive => _site is not null;

        bool IInputProvider.ProvidesInputForRootVisual(Visual v) => _source.RootVisual == v;

        void IInputProvider.NotifyDeactivate() => _active = false;

        bool IMouseInputProvider.SetCursor(Cursor cursor)
        {
            if (cursor?.PlatformImage is { } image)
            {
                // A cursor file (new Cursor(stream)).
                _source.Window?.SetCursor(image);
            }
            else
            {
                _source.Window?.SetCursor(cursor is null ? PlatformCursor.Arrow : ToPlatformCursor(cursor.CursorType));
            }

            return true;
        }

        bool IMouseInputProvider.CaptureMouse()
        {
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT capture: source={_source.GetHashCode()}");
            }

            _captured = true;
            _source.Window?.SetCapture(true);
            InputState.CaptureWindow = _source.Window?.Handle ?? IntPtr.Zero;
            return true;
        }

        void IMouseInputProvider.ReleaseMouseCapture()
        {
            if (s_trace)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT release capture: source={_source.GetHashCode()} captured={_captured}");
            }

            bool wasCaptured = _captured;
            _captured = false;
            _source.Window?.SetCapture(false);
            InputState.CaptureWindow = IntPtr.Zero;

            // Win32 answers ReleaseCapture with WM_CAPTURECHANGED, which the mouse provider reports as CancelCapture.
            // The capture may have been taken through another provider (e.g. from a popup root to its menu): release
            // whenever WPF still holds one.
            if (wasCaptured || Mouse.Captured is not null)
            {
                ReportCancelCapture(this);
            }
        }

        /// <summary>
        /// Reports a capture loss. The mouse device only takes it from its active source: it goes through that source's
        /// provider; when the mouse is over no window (capture taken and released from code) or this provider's window
        /// is gone (a closed popup), through a live window, which then becomes the mouse's source.
        /// </summary>
        private static void ReportCancelCapture(PlatformMouseInputProvider preferred)
        {
            PlatformMouseInputProvider target = Mouse.PrimaryDevice.CriticalActiveSource is PlatformPresentationSource { IsDisposed: false } active
                && active.MouseProvider._site is not null ? active.MouseProvider : null;
            RawMouseActions actions = RawMouseActions.CancelCapture;
            if (target is null)
            {
                target = preferred._site is not null && !preferred._source.IsDisposed ? preferred : PlatformPresentationSource.FirstLiveMouseProvider();
                if (target is null)
                {
                    return;
                }

                actions |= RawMouseActions.Activate;
                target._active = true;
            }

            Point client = default;
            if (target._source.Window is not null)
            {
                (int x, int y) = InputState.CursorPosition;
                client = PointUtil.ScreenToClient(new Point(x, y), target._source);
            }

            target._site.ReportInput(new RawMouseInputReport(InputMode.Foreground, Environment.TickCount, target._source, actions, (int)Math.Round(client.X), (int)Math.Round(client.Y), 0, IntPtr.Zero));
        }

        int IMouseInputProvider.GetIntermediatePoints(IInputElement relativeTo, Point[] points) => -1;

        internal void Report(in PointerEvent e, IntPtr extraInformation = default)
        {
            if (_site is null || _source.IsDisposed)
            {
                return;
            }

            // As Win32: while a window has the capture, it receives the mouse input (in its own client coordinates).
            IntPtr captureWindow = InputState.CaptureWindow;
            if (captureWindow != IntPtr.Zero && _source.Window is { } own && captureWindow != own.Handle
                && PlatformPresentationSource.FromHandle(captureWindow) is { IsDisposed: false } captureSource)
            {
                if (e.Kind is PointerEventKind.Enter or PointerEventKind.Leave)
                {
                    return;
                }

                Point screen = PointUtil.ClientToScreen(new Point(e.X, e.Y), _source);
                Point client = PointUtil.ScreenToClient(screen, captureSource);
                captureSource.MouseProvider.Report(e with { X = client.X, Y = client.Y }, extraInformation);
                return;
            }

            RawMouseActions actions = RawMouseActions.None;
            int wheel = 0;
            switch (e.Kind)
            {
                case PointerEventKind.Move:
                    actions = RawMouseActions.AbsoluteMove;
                    break;
                case PointerEventKind.ButtonDown:
                    actions = e.Button switch
                    {
                        PointerButton.Left => RawMouseActions.Button1Press,
                        PointerButton.Right => RawMouseActions.Button2Press,
                        PointerButton.Middle => RawMouseActions.Button3Press,
                        PointerButton.XButton1 => RawMouseActions.Button4Press,
                        PointerButton.XButton2 => RawMouseActions.Button5Press,
                        _ => RawMouseActions.None,
                    };
                    InputState.SetKey(VirtualKey(e.Button), true);
                    _leftDown |= e.Button == PointerButton.Left;
                    break;
                case PointerEventKind.ButtonUp:
                    actions = e.Button switch
                    {
                        PointerButton.Left => RawMouseActions.Button1Release,
                        PointerButton.Right => RawMouseActions.Button2Release,
                        PointerButton.Middle => RawMouseActions.Button3Release,
                        PointerButton.XButton1 => RawMouseActions.Button4Release,
                        PointerButton.XButton2 => RawMouseActions.Button5Release,
                        _ => RawMouseActions.None,
                    };
                    InputState.SetKey(VirtualKey(e.Button), false);
                    _leftDown &= e.Button != PointerButton.Left;
                    break;
                case PointerEventKind.Wheel:
                    if (e.WheelDeltaX != 0 && Mouse.DirectlyOver is ISidewaysWheelTarget sideways)
                    {
                        sideways.OnSidewaysWheel(e.WheelDeltaX);
                    }

                    // A touchpad or a smooth-scrolling mouse gives fractions of a notch, some smaller than one unit of
                    // the delta (1/120 of a notch): what rounding leaves out is kept for the next step, so a slow
                    // movement adds up instead of being lost (or read as a step up). A step of less than one unit is
                    // not raised.
                    _wheelRemainder += e.WheelDeltaY * 120;
                    wheel = (int)Math.Round(_wheelRemainder);
                    _wheelRemainder -= wheel;
                    if (wheel == 0)
                    {
                        return;
                    }

                    actions = RawMouseActions.VerticalWheelRotate;
                    break;
                case PointerEventKind.Leave:
                    if (s_trace)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT mouse leave: active={_active} captured={_captured} source={_source.GetHashCode()}");
                    }

                    if (_active && !_captured)
                    {
                        _active = false;
                        _site.ReportInput(new RawMouseInputReport(InputMode.Foreground, e.Timestamp, _source, RawMouseActions.Deactivate, 0, 0, 0, extraInformation));
                    }

                    return;
                default:
                    return;
            }

            _lastX = e.X;
            _lastY = e.Y;
            int x = (int)Math.Round(e.X);
            int y = (int)Math.Round(e.Y);
            InputState.SetCursorPosition(x, y);
            InputState.WindowUnderPointer = _source.Window?.Handle ?? IntPtr.Zero;
            if (!_active)
            {
                actions |= RawMouseActions.Activate | RawMouseActions.AbsoluteMove;
                _active = true;
            }
            else if (actions != RawMouseActions.AbsoluteMove)
            {
                actions |= RawMouseActions.AbsoluteMove;
            }

            // Mouse input from a finger or a pen: its MouseEventArgs.StylusDevice is their stylus device (a pen promoted
            // by WPF's pointer stack carries its own in the extra information).
            StylusDevice stylus = extraInformation == IntPtr.Zero ? PlatformStylusDevices.For(e.Source) : null;
            if (stylus?.StylusDeviceImpl is PlatformStylusDevice platformStylus)
            {
                platformStylus.Report(_source, PointUtil.TryClientToRoot(new Point(e.X, e.Y), _source, false, out _), inAir: !(_leftDown || e.Kind == PointerEventKind.ButtonDown));
            }

            _site.ReportInput(stylus, new RawMouseInputReport(InputMode.Foreground, e.Timestamp, _source, actions, x, y, wheel, extraInformation));
        }

        /// <summary>Gets whether the left button was pressed in this window (or while it had the capture) and is still down.</summary>
        internal bool IsLeftButtonDownHere => _leftDown;

        /// <summary>Gets where the pointer last was in the window's client area (device pixels).</summary>
        internal (double X, double Y) LastPosition => (_lastX, _lastY);

        /// <summary>
        /// The system's window move took the left button over (<c>Window.DragMove</c>): as WPF's <c>DragMove</c> on Win32
        /// sends <c>WM_LBUTTONUP</c> after the move loop, the button is released where the pointer last was.
        /// </summary>
        internal void ReleaseLeftButton() =>
            Report(new PointerEvent(PointerEventKind.ButtonUp, _lastX, _lastY, PointerButton.Left, 1, 0, 0, KeyModifiers.None, Environment.TickCount));

        private static int VirtualKey(PointerButton button) => button switch
        {
            PointerButton.Left => 0x01,
            PointerButton.Right => 0x02,
            PointerButton.Middle => 0x04,
            PointerButton.XButton1 => 0x05,
            PointerButton.XButton2 => 0x06,
            _ => 0,
        };

        internal static PlatformCursor ToPlatformCursor(CursorType type) => type switch
        {
            CursorType.None => PlatformCursor.None,
            CursorType.IBeam => PlatformCursor.IBeam,
            CursorType.Wait => PlatformCursor.Wait,
            CursorType.AppStarting => PlatformCursor.AppStarting,
            CursorType.Help => PlatformCursor.Help,
            CursorType.UpArrow => PlatformCursor.UpArrow,
            CursorType.Pen => PlatformCursor.Pen,
            CursorType.ScrollNS => PlatformCursor.ScrollNS,
            CursorType.ScrollWE => PlatformCursor.ScrollWE,
            CursorType.ScrollAll => PlatformCursor.ScrollAll,
            CursorType.ScrollN => PlatformCursor.ScrollN,
            CursorType.ScrollS => PlatformCursor.ScrollS,
            CursorType.ScrollW => PlatformCursor.ScrollW,
            CursorType.ScrollE => PlatformCursor.ScrollE,
            CursorType.ScrollNW => PlatformCursor.ScrollNW,
            CursorType.ScrollNE => PlatformCursor.ScrollNE,
            CursorType.ScrollSW => PlatformCursor.ScrollSW,
            CursorType.ScrollSE => PlatformCursor.ScrollSE,
            CursorType.ArrowCD => PlatformCursor.ArrowCD,
            CursorType.Hand => PlatformCursor.Hand,
            CursorType.Cross => PlatformCursor.Cross,
            CursorType.SizeWE => PlatformCursor.SizeWE,
            CursorType.SizeNS => PlatformCursor.SizeNS,
            CursorType.SizeNWSE => PlatformCursor.SizeNWSE,
            CursorType.SizeNESW => PlatformCursor.SizeNESW,
            CursorType.SizeAll => PlatformCursor.SizeAll,
            CursorType.No => PlatformCursor.No,
            _ => PlatformCursor.Arrow,
        };
    }

    /// <summary>Reports a platform window's key and text events as WPF raw keyboard and text input.</summary>
    internal sealed class PlatformKeyboardInputProvider : IKeyboardInputProvider, IDisposable
    {
        private readonly PlatformPresentationSource _source;
        private InputProviderSite _site;
        private bool _active;

        internal PlatformKeyboardInputProvider(PlatformPresentationSource source)
        {
            _source = source;
            _site = InputManager.Current.RegisterInputProvider(this);
        }

        public void Dispose()
        {
            // As WM_KILLFOCUS when the window with the focus is destroyed: KeyboardDevice would keep the closed window until
            // another one is activated.
            if (_site is not null && Keyboard.PrimaryDevice.ActiveSource == _source)
            {
                _active = false;
                InputState.FocusWindow = IntPtr.Zero;
                _site.ReportInput(new RawKeyboardInputReport(_source, InputMode.Foreground, Environment.TickCount, RawKeyboardActions.Deactivate, 0, false, false, 0, IntPtr.Zero));
            }

            _site?.Dispose();
            _site = null;
        }

        bool IInputProvider.ProvidesInputForRootVisual(Visual v) => _source.RootVisual == v;

        void IInputProvider.NotifyDeactivate() => _active = false;

        bool IKeyboardInputProvider.AcquireFocus(bool checkOnly) => true;

        internal void OnActivated(bool active)
        {
            if (_site is null || _source.IsDisposed || active == _active)
            {
                return;
            }

            _active = active;
            InputState.FocusWindow = active ? _source.Window?.Handle ?? IntPtr.Zero : IntPtr.Zero;

            // As HwndKeyboardInputProvider (WM_KILLFOCUS): the element with the focus is remembered for the next activation.
            if (!active && Keyboard.FocusedElement is DependencyObject focused && PresentationSource.CriticalFromVisual(focused) == _source)
            {
                _restoreFocus = new WeakReference<IInputElement>((IInputElement)focused);
            }

            int time = Environment.TickCount;
            _site.ReportInput(new RawKeyboardInputReport(_source, InputMode.Foreground, time, active ? RawKeyboardActions.Activate : RawKeyboardActions.Deactivate, 0, false, false, 0, IntPtr.Zero));
            if (active)
            {
                RestoreFocus();
            }
        }

        private WeakReference<IInputElement> _restoreFocus;

        /// <summary>
        /// As HwndKeyboardInputProvider (WM_SETFOCUS): an activated window gives the keyboard focus back to the element
        /// that had it, or (when the focus is not in the window) to the window's root, which hands it to its focus
        /// scope's focused element (a dialog's default button, a text box focused before the window was active).
        /// </summary>
        private void RestoreFocus()
        {
            IInputElement restore = null;
            if (_restoreFocus is not null && _restoreFocus.TryGetTarget(out IInputElement element)
                && element is DependencyObject d && PresentationSource.CriticalFromVisual(d) == _source)
            {
                restore = element;
            }

            _restoreFocus = null;
            if (restore is null && Keyboard.FocusedElement is DependencyObject current && PresentationSource.CriticalFromVisual(current) == _source)
            {
                return;
            }

            if (restore is null && _source.RootVisual is DependencyObject root)
            {
                restore = FocusManager.GetFocusedElement(root) is { } scoped && scoped is DependencyObject s && PresentationSource.CriticalFromVisual(s) == _source
                    ? scoped
                    : root as IInputElement;
            }

            if (restore is not null)
            {
                Keyboard.Focus(restore);
            }
        }

        internal void ReportKey(in KeyEvent e)
        {
            if (_site is null || _source.IsDisposed || e.VirtualKey == 0)
            {
                return;
            }

            InputState.SetKey(e.VirtualKey, e.IsDown);
            if (!_active)
            {
                OnActivated(true);
            }

            bool isSystemKey = (e.Modifiers & KeyModifiers.Alt) != 0 && (e.Modifiers & KeyModifiers.Control) == 0;
            bool isExtended = e.VirtualKey is >= 0x21 and <= 0x2E or 0xA3 or 0xA5 or 0x6F or 0x90;
            RawKeyboardActions action = e.IsDown ? RawKeyboardActions.KeyDown : RawKeyboardActions.KeyUp;
            bool handled = _site.ReportInput(new RawKeyboardInputReport(_source, InputMode.Foreground, e.Timestamp, action, e.ScanCode, isExtended, isSystemKey, e.VirtualKey, IntPtr.Zero));

            // Win32 does not translate a handled WM_KEYDOWN into WM_CHAR: the text of a handled key is dropped. A key's
            // text comes before its release: text after it (an input method's) is not the key's.
            _suppressText = e.IsDown && handled;
        }

        private bool _suppressText;

        /// <summary>Reports an input method composition event (WPF's composition events; text boxes show it in place).</summary>
        internal void ReportComposition(in global::WpfNt.Platform.Windowing.CompositionEvent e)
        {
            if (_site is null || _source.IsDisposed)
            {
                return;
            }

            if (!_active)
            {
                OnActivated(true);
            }

            _suppressText = false;
            if (!PlatformTextComposition.Report(_source, e))
            {
                ReportText(e.Text);
            }
        }

        internal void ReportText(string text)
        {
            if (_site is null || _source.IsDisposed)
            {
                return;
            }

            if (_suppressText)
            {
                _suppressText = false;
                return;
            }

            int time = Environment.TickCount;
            foreach (char c in text)
            {
                _site.ReportInput(new RawTextInputReport(_source, InputMode.Foreground, time, false, false, char.IsControl(c), c));
            }
        }
    }
}
