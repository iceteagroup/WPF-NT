// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Input.StylusPointer;
using System.Windows.Media;
using MS.Internal.WpfNt.Interop;
using PenEvent = global::WpfNt.Platform.Windowing.PenEvent;
using PenEventKind = global::WpfNt.Platform.Windowing.PenEventKind;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;
using Pointer = MS.Win32.Pointer.UnsafeNativeMethods;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// A platform window's pen input as WPF stylus input: WPF NT's <c>HwndPointerInputProvider</c>. The pen's state goes
    /// to <see cref="PlatformPointers"/> (the WM_POINTER functions WPF's pointer stack reads), a raw stylus report goes
    /// through the stylus plug-ins and WPF's <c>PointerLogic</c> (StylusDown/Move/Up, InAirMove, InRange/OutOfRange,
    /// with pressure, the eraser as <c>Inverted</c> and the barrel button as a <c>StylusButton</c>), and the primary
    /// pen is promoted to the mouse as Windows does (mouse input whose extra information carries the pen's signature,
    /// so <c>MouseEventArgs.StylusDevice</c> is the pen).
    /// </summary>
    internal sealed class PlatformStylusInputProvider : IInputProvider, IDisposable
    {
        // MI_WP_SIGNATURE: mouse input promoted from a pen (the low byte is the cursor id).
        private const int PromotedSignature = unchecked((int)0xFF515700);

        private readonly PlatformPresentationSource _source;
        private readonly PointerLogic _pointerLogic;
        private InputProviderSite _site;
        private PointerTabletDevice _currentTabletDevice;
        private PointerStylusDevice _currentStylusDevice;
        private bool _inRange;
        private bool _contact;
        private bool _barrel;

        private PlatformStylusInputProvider(PlatformPresentationSource source, PointerLogic pointerLogic)
        {
            _source = source;
            _pointerLogic = pointerLogic;
            _site = InputManager.Current.RegisterInputProvider(this);
            _pointerLogic.PlugInManagers[_source] = new PointerStylusPlugInManager(_source);
        }

        /// <summary>Creates the provider of a window, or null when WPF's stylus stack is off (the platform has no pen).</summary>
        internal static PlatformStylusInputProvider Create(PlatformPresentationSource source)
        {
            if (!StylusLogic.IsStylusAndTouchSupportEnabled || !StylusLogic.IsPointerStackEnabled)
            {
                return null;
            }

            return StylusLogic.GetCurrentStylusLogicAs<PointerLogic>() is { } logic ? new PlatformStylusInputProvider(source, logic) : null;
        }

        public void Dispose()
        {
            _site?.Dispose();
            _site = null;
            _pointerLogic.PlugInManagers.Remove(_source);
        }

        bool IInputProvider.ProvidesInputForRootVisual(Visual v) => false;

        void IInputProvider.NotifyDeactivate()
        {
        }

        /// <summary>Reports a pen event; false when it could not be reported as stylus input.</summary>
        internal bool Report(in PenEvent e)
        {
            if (_site is null || _source.IsDisposed || _source.Window is not { } window || _source.RootVisual is null)
            {
                return false;
            }

            var screen = window.ScreenPosition;
            int screenX = screen.X + (int)Math.Round(e.X);
            int screenY = screen.Y + (int)Math.Round(e.Y);

            // A pen that touches without having been in range comes in range first (WM_POINTERENTER).
            bool primary;
            PenEventKind kind = e.Kind;
            if (!_inRange && kind != PenEventKind.Leave)
            {
                _inRange = true;
                PlatformPointers.Set(PenEventKind.Enter, screenX, screenY, e.Pressure, e.Eraser, e.Barrel, e.TiltX, e.TiltY, e.Timestamp, window.Handle);
                primary = Process(RawStylusActions.InRange, e.Timestamp);
                if (kind == PenEventKind.Enter)
                {
                    if (primary)
                    {
                        Promote(e);
                    }

                    return true;
                }
            }

            if (kind == PenEventKind.Enter)
            {
                kind = PenEventKind.Move;
            }

            PlatformPointers.Set(kind, screenX, screenY, e.Pressure, e.Eraser, e.Barrel, e.TiltX, e.TiltY, e.Timestamp, window.Handle);
            RawStylusActions action = kind switch
            {
                PenEventKind.Down => RawStylusActions.Down,
                PenEventKind.Up => RawStylusActions.Up,
                PenEventKind.Leave => RawStylusActions.OutOfRange,
                _ => RawStylusActions.Move,
            };
            primary = Process(action, e.Timestamp);
            if (kind == PenEventKind.Leave)
            {
                _inRange = false;
            }

            if (primary)
            {
                Promote(e);
            }

            return true;
        }

        // HwndPointerInputProvider.ProcessMessage: the raw stylus report through the plug-ins and WPF's input.
        private bool Process(RawStylusActions action, int timestamp)
        {
            var data = new PointerData(PlatformPointers.PenPointerId);
            if (!data.IsValid)
            {
                return false;
            }

            uint cursorId = 0;
            if (!Pointer.GetPointerCursorId(PlatformPointers.PenPointerId, ref cursorId) || !UpdateCurrentTabletAndStylus(data.Info.sourceDevice, cursorId))
            {
                return false;
            }

            if (action == RawStylusActions.Move
                && (data.Info.pointerFlags & Pointer.POINTER_FLAGS.POINTER_FLAG_INCONTACT) == 0
                && (data.Info.pointerFlags & Pointer.POINTER_FLAGS.POINTER_FLAG_INRANGE) != 0)
            {
                action = RawStylusActions.InAirMove;
            }

            PointerTabletDevice tablet = _currentTabletDevice;
            var report = new RawStylusInputReport(
                InputMode.Foreground,
                timestamp,
                _source,
                action,
                () => tablet.StylusPointDescription,
                tablet.Id,
                _currentStylusDevice.Id,
                GenerateRawStylusData(data, tablet))
            {
                StylusDevice = _currentStylusDevice.StylusDevice,
            };

            if (!_pointerLogic.InDragDrop && _source.IsInputEnabled && _pointerLogic.PlugInManagers.TryGetValue(_source, out PointerStylusPlugInManager manager))
            {
                manager.InvokeStylusPluginCollection(report);
            }

            _currentStylusDevice.Update(null, _source, data, report);
            _currentStylusDevice.UpdateInteractions(report);
            var args = new InputReportEventArgs(_currentStylusDevice.StylusDevice, report)
            {
                RoutedEvent = InputManager.PreviewInputReportEvent,
            };
            InputManager.UnsecureCurrent.ProcessInput(args);
            return _currentStylusDevice.IsPrimary;
        }

        // Windows promotes a pen's pointer input to mouse input (the left button; the barrel button is the right one).
        private void Promote(in PenEvent e)
        {
            if (!_source.IsInputEnabled)
            {
                return;
            }

            IntPtr extra = new IntPtr(PromotedSignature | (int)(e.Eraser ? PlatformPointers.EraserCursorId : PlatformPointers.TipCursorId));
            PlatformMouseInputProvider mouse = _source.MouseProvider;
            switch (e.Kind)
            {
                case PenEventKind.Down:
                    _contact = true;
                    _barrel = e.Barrel;
                    mouse.Report(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp), extra);

                    // The mouse activated where the pen came in range has not hit-tested yet (no move since).
                    Mouse.PrimaryDevice.Synchronize();
                    mouse.Report(new PointerEvent(PointerEventKind.ButtonDown, e.X, e.Y, _barrel ? PointerButton.Right : PointerButton.Left, 1, 0, 0, KeyModifiers.None, e.Timestamp), extra);
                    break;
                case PenEventKind.Up:
                    if (_contact)
                    {
                        _contact = false;
                        mouse.Report(new PointerEvent(PointerEventKind.ButtonUp, e.X, e.Y, _barrel ? PointerButton.Right : PointerButton.Left, 1, 0, 0, KeyModifiers.None, e.Timestamp), extra);
                    }

                    break;
                case PenEventKind.Leave:
                    mouse.Report(new PointerEvent(PointerEventKind.Leave, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp), extra);
                    break;
                default:
                    mouse.Report(new PointerEvent(PointerEventKind.Move, e.X, e.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, e.Timestamp), extra);
                    break;
            }
        }

        // HwndPointerInputProvider.GenerateRawStylusData: the properties' values relative to the window's origin, the
        // buttons as one bit field.
        private int[] GenerateRawStylusData(PointerData pointerData, PointerTabletDevice tabletDevice)
        {
            int pointerPropertyCount = tabletDevice.DeviceInfo.SupportedPointerProperties.Length;
            int[] rawPointerData = new int[pointerPropertyCount * pointerData.Info.historyCount];
            int[] data = Array.Empty<int>();
            if (Pointer.GetRawPointerDeviceData(pointerData.Info.pointerId, pointerData.Info.historyCount, (uint)pointerPropertyCount, tabletDevice.DeviceInfo.SupportedPointerProperties, rawPointerData))
            {
                Point origin = _source.RootVisual is Visual root ? root.PointToScreen(new Point(0, 0)) : default;
                Matrix screenToTablet = tabletDevice.TabletToScreen;
                screenToTablet.Invert();
                Point originTablet = origin * screenToTablet;
                int originOffsetX = (int)Math.Round(originTablet.X);
                int originOffsetY = (int)Math.Round(originTablet.Y);
                int numButtons = pointerPropertyCount - tabletDevice.DeviceInfo.SupportedButtonPropertyIndex;
                int rawDataPointSize = (numButtons > 0) ? pointerPropertyCount - numButtons + 1 : pointerPropertyCount;
                data = new int[rawDataPointSize * pointerData.Info.historyCount];
                for (int i = 0, j = rawPointerData.Length - pointerPropertyCount; i < data.Length; i += rawDataPointSize, j -= pointerPropertyCount)
                {
                    Array.Copy(rawPointerData, j, data, i, rawDataPointSize);
                    data[i + StylusPointDescription.RequiredXIndex] -= originOffsetX;
                    data[i + StylusPointDescription.RequiredYIndex] -= originOffsetY;
                    if (numButtons > 0)
                    {
                        int buttonIndex = i + rawDataPointSize - 1;
                        data[buttonIndex] = 0;
                        for (int k = tabletDevice.DeviceInfo.SupportedButtonPropertyIndex; k < pointerPropertyCount; k++)
                        {
                            data[buttonIndex] |= rawPointerData[j + k] << (k - tabletDevice.DeviceInfo.SupportedButtonPropertyIndex);
                        }
                    }
                }
            }

            return data;
        }

        private bool UpdateCurrentTabletAndStylus(IntPtr deviceId, uint cursorId)
        {
            PointerTabletDeviceCollection tablets = Tablet.TabletDevices?.As<PointerTabletDeviceCollection>();
            if (tablets is null)
            {
                return false;
            }

            if (!tablets.IsValid)
            {
                tablets.Refresh();
                if (!tablets.IsValid)
                {
                    return false;
                }
            }

            _currentTabletDevice = tablets.GetByDeviceId(deviceId);
            _currentStylusDevice = _currentTabletDevice?.GetStylusByCursorId(cursorId);
            if (_currentTabletDevice is null || _currentStylusDevice is null)
            {
                tablets.Refresh();
                _currentTabletDevice = tablets.GetByDeviceId(deviceId);
                _currentStylusDevice = _currentTabletDevice?.GetStylusByCursorId(cursorId);
            }

            return _currentTabletDevice is not null && _currentStylusDevice is not null;
        }
    }
}
