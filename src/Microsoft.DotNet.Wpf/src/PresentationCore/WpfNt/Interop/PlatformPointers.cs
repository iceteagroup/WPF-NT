// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using static MS.Win32.Pointer.UnsafeNativeMethods;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// The WM_POINTER functions WPF's pointer stylus stack (<c>PointerLogic</c>, <c>PointerTabletDevice</c>,
    /// <c>PointerStylusDevice</c>) calls, outside Win32: one integrated pen device whose state the platform's pen input
    /// sets (<see cref="Set"/>) before WPF NT reports it (<c>PlatformStylusInputProvider</c>). The pen has a tip and an
    /// eraser cursor and reports X and Y (screen pixels: the tablet is the screen), tip pressure (0 to 1023), the tip
    /// switch and the barrel button. Called on the UI thread.
    /// </summary>
    internal static class PlatformPointers
    {
        /// <summary>The pen device's handle.</summary>
        internal static readonly IntPtr s_device = new IntPtr(0x57504E);

        /// <summary>The pen's pointer id.</summary>
        internal const uint PenPointerId = 1;

        /// <summary>The cursor (WPF stylus device) id of the pen's tip.</summary>
        internal const uint TipCursorId = 1;

        /// <summary>The cursor (WPF stylus device) id of the pen's eraser.</summary>
        internal const uint EraserCursorId = 2;

        private const int MaxPressure = 1023;
        private const ushort GenericPage = 0x01;
        private const ushort DigitizerPage = 0x0D;
        private const ushort UsageX = 0x30;
        private const ushort UsageY = 0x31;
        private const ushort UsageTipPressure = 0x30;
        private const ushort UsageTipSwitch = 0x42;
        private const ushort UsageBarrelSwitch = 0x44;

        private static POINTER_INFO s_info;
        private static POINTER_PEN_INFO s_penInfo;
        private static uint s_cursorId = TipCursorId;
        private static uint s_frame;
        private static (int Width, int Height) s_screen;

        /// <summary>Gets whether a pen has reported input.</summary>
        internal static bool HasPen => s_info.pointerId != 0;

        /// <summary>The screen the pen's coordinates cover (pixels).</summary>
        private static (int Width, int Height) Screen
        {
            get
            {
                if (s_screen.Width == 0)
                {
                    int width = 0;
                    int height = 0;
                    foreach (global::WpfNt.Platform.Screen screen in global::WpfNt.Platform.PlatformServices.Current.Screens.All)
                    {
                        width = Math.Max(width, screen.Bounds.X + screen.Bounds.Width);
                        height = Math.Max(height, screen.Bounds.Y + screen.Bounds.Height);
                    }

                    s_screen = (Math.Max(width, 1), Math.Max(height, 1));
                }

                return s_screen;
            }
        }

        /// <summary>Sets the pen's state for the event being reported (screen pixels).</summary>
        internal static void Set(global::WpfNt.Platform.Windowing.PenEventKind kind, int screenX, int screenY, double pressure, bool eraser, bool barrel, double tiltX, double tiltY, int timestamp, IntPtr window)
        {
            bool inContact = kind is global::WpfNt.Platform.Windowing.PenEventKind.Down or global::WpfNt.Platform.Windowing.PenEventKind.Move
                && (kind == global::WpfNt.Platform.Windowing.PenEventKind.Down || (s_info.pointerFlags & POINTER_FLAGS.POINTER_FLAG_INCONTACT) != 0);
            POINTER_FLAGS flags = POINTER_FLAGS.POINTER_FLAG_PRIMARY | POINTER_FLAGS.POINTER_FLAG_CONFIDENCE;
            if (kind != global::WpfNt.Platform.Windowing.PenEventKind.Leave)
            {
                flags |= POINTER_FLAGS.POINTER_FLAG_INRANGE;
            }

            if (inContact)
            {
                flags |= POINTER_FLAGS.POINTER_FLAG_INCONTACT | POINTER_FLAGS.POINTER_FLAG_FIRSTBUTTON;
            }

            if (barrel)
            {
                flags |= POINTER_FLAGS.POINTER_FLAG_SECONDBUTTON;
            }

            flags |= kind switch
            {
                global::WpfNt.Platform.Windowing.PenEventKind.Enter => POINTER_FLAGS.POINTER_FLAG_NEW | POINTER_FLAGS.POINTER_FLAG_UPDATE,
                global::WpfNt.Platform.Windowing.PenEventKind.Down => POINTER_FLAGS.POINTER_FLAG_DOWN,
                global::WpfNt.Platform.Windowing.PenEventKind.Up => POINTER_FLAGS.POINTER_FLAG_UP,
                _ => POINTER_FLAGS.POINTER_FLAG_UPDATE,
            };

            s_cursorId = eraser ? EraserCursorId : TipCursorId;
            var location = new POINT { X = screenX, Y = screenY };
            var himetric = new POINT { X = (int)Math.Round(screenX * 2540.0 / 96), Y = (int)Math.Round(screenY * 2540.0 / 96) };
            s_info = new POINTER_INFO
            {
                pointerType = POINTER_INPUT_TYPE.PT_PEN,
                pointerId = PenPointerId,
                frameId = ++s_frame,
                pointerFlags = flags,
                sourceDevice = s_device,
                hwndTarget = window,
                ptPixelLocation = location,
                ptHimetricLocation = himetric,
                ptPixelLocationRaw = location,
                ptHimetricLocationRaw = himetric,
                dwTime = unchecked((uint)timestamp),
                historyCount = 1,
                ButtonChangeType = kind switch
                {
                    global::WpfNt.Platform.Windowing.PenEventKind.Down => POINTER_BUTTON_CHANGE_TYPE.POINTER_CHANGE_FIRSTBUTTON_DOWN,
                    global::WpfNt.Platform.Windowing.PenEventKind.Up => POINTER_BUTTON_CHANGE_TYPE.POINTER_CHANGE_FIRSTBUTTON_UP,
                    _ => POINTER_BUTTON_CHANGE_TYPE.POINTER_CHANGE_NONE,
                },
            };

            PEN_FLAGS penFlags = PEN_FLAGS.PEN_FLAG_NONE;
            if (barrel)
            {
                penFlags |= PEN_FLAGS.PEN_FLAG_BARREL;
            }

            if (eraser)
            {
                penFlags |= PEN_FLAGS.PEN_FLAG_INVERTED | (inContact ? PEN_FLAGS.PEN_FLAG_ERASER : 0);
            }

            s_penInfo = new POINTER_PEN_INFO
            {
                pointerInfo = s_info,
                penFlags = penFlags,
                penMask = PEN_MASK.PEN_MASK_PRESSURE | PEN_MASK.PEN_MASK_TILT_X | PEN_MASK.PEN_MASK_TILT_Y,
                pressure = inContact ? (uint)Math.Round(Math.Clamp(pressure, 0, 1) * 1024) : 0,
                tiltX = (int)Math.Round(tiltX),
                tiltY = (int)Math.Round(tiltY),
            };
        }

        internal static bool GetPointerDevices(ref uint deviceCount, POINTER_DEVICE_INFO[] devices)
        {
            if (devices is null)
            {
                deviceCount = 1;
                return true;
            }

            if (deviceCount < 1 || devices.Length < 1)
            {
                return false;
            }

            devices[0] = new POINTER_DEVICE_INFO
            {
                displayOrientation = 0,
                device = s_device,
                pointerDeviceType = POINTER_DEVICE_TYPE.POINTER_DEVICE_TYPE_INTEGRATED_PEN,
                monitor = IntPtr.Zero,
                startingCursorId = TipCursorId,
                maxActiveContacts = 1,
                productString = "WPF NT pen",
            };
            deviceCount = 1;
            return true;
        }

        internal static bool GetPointerDeviceCursors(IntPtr device, ref uint cursorCount, POINTER_DEVICE_CURSOR_INFO[] cursors)
        {
            if (device != s_device)
            {
                return false;
            }

            if (cursors is null)
            {
                cursorCount = 2;
                return true;
            }

            if (cursors.Length < 2)
            {
                return false;
            }

            cursors[0] = new POINTER_DEVICE_CURSOR_INFO { cursorId = TipCursorId, cursor = POINTER_DEVICE_CURSOR_TYPE.POINTER_DEVICE_CURSOR_TYPE_TIP };
            cursors[1] = new POINTER_DEVICE_CURSOR_INFO { cursorId = EraserCursorId, cursor = POINTER_DEVICE_CURSOR_TYPE.POINTER_DEVICE_CURSOR_TYPE_ERASER };
            cursorCount = 2;
            return true;
        }

        internal static bool GetPointerDeviceProperties(IntPtr device, ref uint propertyCount, POINTER_DEVICE_PROPERTY[] properties)
        {
            if (device != s_device)
            {
                return false;
            }

            (int width, int height) = Screen;
            POINTER_DEVICE_PROPERTY[] all =
            {
                // X and Y in screen pixels; their physical range in 0.01 mm at 96 pixels per inch.
                new() { logicalMin = 0, logicalMax = width, physicalMin = 0, physicalMax = (int)Math.Round(width * 2540.0 / 96), unit = 0x11, unitExponent = 0x0E, usagePageId = GenericPage, usageId = UsageX },
                new() { logicalMin = 0, logicalMax = height, physicalMin = 0, physicalMax = (int)Math.Round(height * 2540.0 / 96), unit = 0x11, unitExponent = 0x0E, usagePageId = GenericPage, usageId = UsageY },
                new() { logicalMin = 0, logicalMax = MaxPressure, usagePageId = DigitizerPage, usageId = UsageTipPressure },
                new() { logicalMin = 0, logicalMax = 1, usagePageId = DigitizerPage, usageId = UsageTipSwitch },
                new() { logicalMin = 0, logicalMax = 1, usagePageId = DigitizerPage, usageId = UsageBarrelSwitch },
            };
            if (properties is null)
            {
                propertyCount = (uint)all.Length;
                return true;
            }

            if (properties.Length < all.Length)
            {
                return false;
            }

            all.CopyTo(properties, 0);
            propertyCount = (uint)all.Length;
            return true;
        }

        internal static bool GetPointerDeviceRects(IntPtr device, ref RECT pointerDeviceRect, ref RECT displayRect)
        {
            if (device != s_device)
            {
                return false;
            }

            (int width, int height) = Screen;
            pointerDeviceRect = new RECT { left = 0, top = 0, right = (int)Math.Round(width * 2540.0 / 96), bottom = (int)Math.Round(height * 2540.0 / 96) };
            displayRect = new RECT { left = 0, top = 0, right = width, bottom = height };
            return true;
        }

        internal static bool GetPointerInfo(uint pointerId, ref POINTER_INFO pointerInfo)
        {
            if (pointerId != PenPointerId || !HasPen)
            {
                return false;
            }

            pointerInfo = s_info;
            return true;
        }

        internal static bool GetPointerInfoHistory(uint pointerId, ref uint entriesCount, POINTER_INFO[] pointerInfo)
        {
            if (pointerId != PenPointerId || !HasPen || pointerInfo is null || pointerInfo.Length < 1)
            {
                return false;
            }

            pointerInfo[0] = s_info;
            entriesCount = 1;
            return true;
        }

        internal static bool GetPointerCursorId(uint pointerId, ref uint cursorId)
        {
            if (pointerId != PenPointerId || !HasPen)
            {
                return false;
            }

            cursorId = s_cursorId;
            return true;
        }

        internal static bool GetPointerPenInfo(uint pointerId, ref POINTER_PEN_INFO penInfo)
        {
            if (pointerId != PenPointerId || !HasPen)
            {
                return false;
            }

            penInfo = s_penInfo;
            return true;
        }

        internal static bool GetRawPointerDeviceData(uint pointerId, uint historyCount, uint propertiesCount, POINTER_DEVICE_PROPERTY[] properties, int[] values)
        {
            if (pointerId != PenPointerId || !HasPen || properties is null || values is null || values.Length < propertiesCount)
            {
                return false;
            }

            bool inContact = (s_info.pointerFlags & POINTER_FLAGS.POINTER_FLAG_INCONTACT) != 0;
            for (int i = 0; i < propertiesCount; i++)
            {
                POINTER_DEVICE_PROPERTY property = properties[i];
                values[i] = (property.usagePageId, property.usageId) switch
                {
                    (GenericPage, UsageX) => s_info.ptPixelLocation.X,
                    (GenericPage, UsageY) => s_info.ptPixelLocation.Y,
                    (DigitizerPage, UsageTipPressure) => (int)Math.Min(MaxPressure, s_penInfo.pressure),
                    (DigitizerPage, UsageTipSwitch) => inContact ? 1 : 0,
                    (DigitizerPage, UsageBarrelSwitch) => (s_penInfo.penFlags & PEN_FLAGS.PEN_FLAG_BARREL) != 0 ? 1 : 0,
                    _ => 0,
                };
            }

            return true;
        }
    }
}
