// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System.ComponentModel;
using System.Runtime.InteropServices;
using MS.Internal;

#if RIBBON_IN_FRAMEWORK
namespace System.Windows.Controls.Ribbon
#else
namespace Microsoft.Windows.Controls.Ribbon
#endif
{
    internal static class NativeMethods
    {
        public const int MONITOR_DEFAULTTONEAREST = 2;
        internal const int COMBINE_RGN_OR = 2;

        /// <summary>
        /// These are the flags used to create our window.
        /// </summary>
        internal const SWP SWPFlags = SWP.FRAMECHANGED
                            | SWP.NOSIZE
                            | SWP.NOMOVE
                            | SWP.NOZORDER
                            | SWP.NOOWNERZORDER
                            | SWP.NOACTIVATE;

        /// <summary>
        /// SetWindowPos options
        /// </summary>
        [Flags]
        internal enum SWP
        {
            ASYNCWINDOWPOS = 0x4000,
            DEFERERASE = 0x2000,
            DRAWFRAME = 0x0020,
            FRAMECHANGED = 0x0020,
            HIDEWINDOW = 0x0080,
            NOACTIVATE = 0x0010,
            NOCOPYBITS = 0x0100,
            NOMOVE = 0x0002,
            NOOWNERZORDER = 0x0200,
            NOREDRAW = 0x0008,
            NOREPOSITION = 0x0200,
            NOSENDCHANGING = 0x0400,
            NOSIZE = 0x0001,
            NOZORDER = 0x0004,
            SHOWWINDOW = 0x0040,
        }

        internal enum SC
        {
            SIZE = 0xF000,
            MOVE = 0xF010,
            MINIMIZE = 0xF020,
            MAXIMIZE = 0xF030,
            NEXTWINDOW = 0xF040,
            PREVWINDOW = 0xF050,
            CLOSE = 0xF060,
            VSCROLL = 0xF070,
            HSCROLL = 0xF080,
            MOUSEMENU = 0xF090,
            KEYMENU = 0xF100,
            ARRANGE = 0xF110,
            RESTORE = 0xF120,
            TASKLIST = 0xF130,
            SCREENSAVE = 0xF140,
            HOTKEY = 0xF150,
            DEFAULT = 0xF160,
            MONITORPOWER = 0xF170,
            CONTEXTHELP = 0xF180,
            SEPARATOR = 0xF00F,
            /// <summary>
            /// SCF_ISSECURE
            /// </summary>
            F_ISSECURE = 0x00000001,
            ICON = MINIMIZE,
            ZOOM = MAXIMIZE,
        }
        
        internal enum HT
        {
            ERROR = -2,
            TRANSPARENT = -1,
            NOWHERE = 0,
            CLIENT = 1,
            CAPTION = 2,
            SYSMENU = 3,
            GROWBOX = 4,
            MENU = 5,
            HSCROLL = 6,
            VSCROLL = 7,
            MINBUTTON = 8,
            MAXBUTTON = 9,
            LEFT = 10,
            RIGHT = 11,
            TOP = 12,
            TOPLEFT = 13,
            TOPRIGHT = 14,
            BOTTOM = 15,
            BOTTOMLEFT = 16,
            BOTTOMRIGHT = 17,
            BORDER = 18,
            OBJECT = 19,
            CLOSE = 20,
            HELP = 21
        }

        [Flags]
        internal enum WS : uint
        {
            OVERLAPPED = 0x00000000,
            POPUP = 0x80000000,
            CHILD = 0x40000000,
            MINIMIZE = 0x20000000,
            VISIBLE = 0x10000000,
            DISABLED = 0x08000000,
            CLIPSIBLINGS = 0x04000000,
            CLIPCHILDREN = 0x02000000,
            MAXIMIZE = 0x01000000,
            BORDER = 0x00800000,
            DLGFRAME = 0x00400000,
            VSCROLL = 0x00200000,
            HSCROLL = 0x00100000,
            SYSMENU = 0x00080000,
            THICKFRAME = 0x00040000,
            GROUP = 0x00020000,
            TABSTOP = 0x00010000,

            MINIMIZEBOX = 0x00020000,
            MAXIMIZEBOX = 0x00010000,

            CAPTION = BORDER | DLGFRAME,
            TILED = OVERLAPPED,
            ICONIC = MINIMIZE,
            SIZEBOX = THICKFRAME,
            TILEDWINDOW = OVERLAPPEDWINDOW,

            OVERLAPPEDWINDOW = OVERLAPPED | CAPTION | SYSMENU | THICKFRAME | MINIMIZEBOX | MAXIMIZEBOX,
            POPUPWINDOW = POPUP | BORDER | SYSMENU,
            CHILDWINDOW = CHILD,
        }

        internal enum WM
        {
            NULL = 0x0000,
            CREATE = 0x0001,
            DESTROY = 0x0002,
            MOVE = 0x0003,
            SIZE = 0x0005,
            ACTIVATE = 0x0006,
            SETFOCUS = 0x0007,
            KILLFOCUS = 0x0008,
            ENABLE = 0x000A,
            SETREDRAW = 0x000B,
            SETTEXT = 0x000C,
            GETTEXT = 0x000D,
            GETTEXTLENGTH = 0x000E,
            PAINT = 0x000F,
            CLOSE = 0x0010,
            QUERYENDSESSION = 0x0011,
            QUIT = 0x0012,
            QUERYOPEN = 0x0013,
            ERASEBKGND = 0x0014,
            SYSCOLORCHANGE = 0x0015,

            WINDOWPOSCHANGING = 0x0046,
            WINDOWPOSCHANGED = 0x0047,

            SETICON = 0x0080,
            NCCREATE = 0x0081,
            NCDESTROY = 0x0082,
            NCCALCSIZE = 0x0083,
            NCHITTEST = 0x0084,
            NCPAINT = 0x0085,
            NCACTIVATE = 0x0086,
            GETDLGCODE = 0x0087,
            SYNCPAINT = 0x0088,
            NCMOUSEMOVE = 0x00A0,
            NCLBUTTONDOWN = 0x00A1,
            NCLBUTTONUP = 0x00A2,
            NCLBUTTONDBLCLK = 0x00A3,
            NCRBUTTONDOWN = 0x00A4,
            NCRBUTTONUP = 0x00A5,
            NCRBUTTONDBLCLK = 0x00A6,
            NCMBUTTONDOWN = 0x00A7,
            NCMBUTTONUP = 0x00A8,
            NCMBUTTONDBLCLK = 0x00A9,

            SYSKEYDOWN = 0x0104,
            SYSKEYUP = 0x0105,
            SYSCHAR = 0x0106,
            SYSDEADCHAR = 0x0107,
            SYSCOMMAND = 0x0112,

            DWMCOMPOSITIONCHANGED = 0x031E,
            USER = 0x0400,
            APP = 0x8000,
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Message
        {
            public IntPtr handle;
            public uint msg;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT p;
        }

        [Flags]
        internal enum WS_EX : uint
        {
            None = 0,
            DLGMODALFRAME = 0x00000001,
            NOPARENTNOTIFY = 0x00000004,
            TOPMOST = 0x00000008,
            ACCEPTFILES = 0x00000010,
            TRANSPARENT = 0x00000020,
            MDICHILD = 0x00000040,
            TOOLWINDOW = 0x00000080,
            WINDOWEDGE = 0x00000100,
            CLIENTEDGE = 0x00000200,
            CONTEXTHELP = 0x00000400,
            RIGHT = 0x00001000,
            LEFT = 0x00000000,
            RTLREADING = 0x00002000,
            LTRREADING = 0x00000000,
            LEFTSCROLLBAR = 0x00004000,
            RIGHTSCROLLBAR = 0x00000000,
            CONTROLPARENT = 0x00010000,
            STATICEDGE = 0x00020000,
            APPWINDOW = 0x00040000,
            LAYERED = 0x00080000,
            NOINHERITLAYOUT = 0x00100000, // Disable inheritence of mirroring by children
            LAYOUTRTL = 0x00400000, // Right to left mirroring
            COMPOSITED = 0x02000000,
            NOACTIVATE = 0x08000000,
            OVERLAPPEDWINDOW = (WINDOWEDGE | CLIENTEDGE),
            PALETTEWINDOW = (WINDOWEDGE | TOOLWINDOW | TOPMOST),
        }
        
        internal enum GWL
        {
            WNDPROC = (-4),
            HINSTANCE = (-6),
            HWNDPARENT = (-8),
            STYLE = (-16),
            EXSTYLE = (-20),
            USERDATA = (-21),
            ID = (-12)
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int cxLeftWidth;      // width of left border that retains its size
            public int cxRightWidth;     // width of right border that retains its size
            public int cyTopHeight;      // height of top border that retains its size
            public int cyBottomHeight;   // height of bottom border that retains its size
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto, Pack = 4)]
        public class MONITORINFOEX
        {
            internal int cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
            internal RECT rcMonitor = new RECT();
            internal RECT rcWork = new RECT();
            internal int dwFlags;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 0x20)]
            internal char[] szDevice = new char[0x20];
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public int flags;
        }

        /// <summary>
        /// EnableMenuItem uEnable values, MF_*
        /// </summary>
        [Flags]
        internal enum MF : uint
        {
            ENABLED = 0,
            BYCOMMAND = 0,
            GRAYED = 1,
            DISABLED = 2,
        }

        // WPF NT: the user32 and gdi32 calls below are Win32 on Windows; elsewhere they use the platform layer
        // (WpfNt.Platform: screens, settings) or answer as Windows does without the feature.

        [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "MonitorFromRect")]
        private static extern IntPtr RawMonitorFromRect(ref RECT rect, int flags);

        /// <summary>Outside Windows the monitor "handle" is 1 + the index of the platform screen nearest the rectangle.</summary>
        public static IntPtr MonitorFromRect(ref RECT rect, int flags)
        {
            if (OperatingSystem.IsWindows())
            {
                return RawMonitorFromRect(ref rect, flags);
            }

            var screens = global::WpfNt.Platform.PlatformServices.Current.Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return IntPtr.Zero;
            }

            int best = 0;
            long bestDistance = long.MaxValue;
            int cx = (rect.left + rect.right) / 2, cy = (rect.top + rect.bottom) / 2;
            for (int i = 0; i < screens.Count; i++)
            {
                var b = screens[i].Bounds;
                long dx = cx < b.X ? b.X - cx : cx >= b.Right ? cx - b.Right + 1 : 0;
                long dy = cy < b.Y ? b.Y - cy : cy >= b.Bottom ? cy - b.Bottom + 1 : 0;
                long distance = (dx * dx) + (dy * dy);
                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return new IntPtr(best + 1);
        }

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfo", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RawGetMonitorInfo(HandleRef hmonitor, [In, Out] MONITORINFOEX info);

        public static bool GetMonitorInfo(HandleRef hmonitor, [In, Out] MONITORINFOEX info)
        {
            if (OperatingSystem.IsWindows())
            {
                return RawGetMonitorInfo(hmonitor, info);
            }

            var screens = global::WpfNt.Platform.PlatformServices.Current.Screens?.All;
            int index = (int)hmonitor.Handle - 1;
            if (screens is null || index < 0 || index >= screens.Count)
            {
                return false;
            }

            var screen = screens[index];
            info.rcMonitor = new RECT { left = screen.Bounds.X, top = screen.Bounds.Y, right = screen.Bounds.Right, bottom = screen.Bounds.Bottom };
            info.rcWork = new RECT { left = screen.WorkArea.X, top = screen.WorkArea.Y, right = screen.WorkArea.Right, bottom = screen.WorkArea.Bottom };
            info.dwFlags = screen.IsPrimary ? 1 : 0; // MONITORINFOF_PRIMARY
            return true;
        }

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Auto, EntryPoint = "GetDoubleClickTime")]
        private static extern int RawGetDoubleClickTime();

        public static int GetDoubleClickTime() =>
            OperatingSystem.IsWindows() ? RawGetDoubleClickTime() : global::WpfNt.Platform.PlatformServices.Current.SystemSettings.DoubleClickTime;

        /// <summary>
        /// WPF NT: the platform's system sound, user32 on Windows when it has none (WpfNt.Platform.PlatformSounds).
        /// </summary>
        public static int MessageBeep(int uType) => global::WpfNt.Platform.PlatformSounds.MessageBeep(unchecked((uint)uType)) ? 1 : 0;

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Auto, EntryPoint = "GetCapture")]
        private static extern IntPtr RawGetCapture();

        /// <summary>No window handles outside Windows: no HWND has the capture.</summary>
        public static IntPtr GetCapture() => OperatingSystem.IsWindows() ? RawGetCapture() : IntPtr.Zero;

        /// <summary>
        /// GetDeviceCaps nIndex values.
        /// </summary>
        internal enum DeviceCap
        {
            /// <summary>Number of bits per pixel
            /// </summary>
            BITSPIXEL = 12,
            /// <summary>
            /// Number of planes
            /// </summary>
            PLANES = 14,
        }

        [DllImport("gdi32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Auto, EntryPoint = "GetDeviceCaps")]
        private static extern int RawGetDeviceCaps(HandleRef hDC, int nIndex);

        /// <summary>Outside Windows (no device contexts) a 32-bit display: 32 bits per pixel, 1 plane.</summary>
        public static int GetDeviceCaps(HandleRef hDC, int nIndex) =>
            OperatingSystem.IsWindows() ? RawGetDeviceCaps(hDC, nIndex) : nIndex == (int)DeviceCap.BITSPIXEL ? 32 : 1;

        [DllImport("user32.dll", SetLastError = true, ExactSpelling = true, EntryPoint = "GetDC", CharSet = CharSet.Auto)]
        private static extern IntPtr IntGetDC(HandleRef hWnd);
        public static IntPtr GetDC(HandleRef hWnd)
        {
            // WPF NT: no device contexts outside Windows; GetDeviceCaps answers without one.
            if (!OperatingSystem.IsWindows())
            {
                return IntPtr.Zero;
            }

            IntPtr hDc = IntGetDC(hWnd);
            if (hDc == IntPtr.Zero)
            {
                throw new Win32Exception();
            }

            return hDc;
        }

        [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "ReleaseDC", CharSet = CharSet.Auto)]
        private static extern int IntReleaseDC(HandleRef hWnd, HandleRef hDC);
        public static int ReleaseDC(HandleRef hWnd, HandleRef hDC)
        {
            if (!OperatingSystem.IsWindows())
            {
                return 1;
            }

            return IntReleaseDC(hWnd, hDC);
        }

        #region Helper Functions
        /// <summary>
        ///     Converts a rectangle from an Avalon Rect to a Win32 RECT
        /// </summary>
        /// <remarks>
        ///     Rounds "double" values to the nearest "int"
        /// </remarks>
        /// <param name="rect">
        ///     The rectangle as an Avalon Rect
        /// </param>
        /// <returns>
        ///     The rectangle as a Win32 RECT
        /// </returns>
        internal static NativeMethods.RECT FromRect(Rect rect)
        {
            NativeMethods.RECT rc = new NativeMethods.RECT
            {
                top = DoubleUtil.DoubleToInt(rect.Y),
                left = DoubleUtil.DoubleToInt(rect.X),
                bottom = DoubleUtil.DoubleToInt(rect.Bottom),
                right = DoubleUtil.DoubleToInt(rect.Right)
            };

            return rc;
        }

        /// <summary>
        ///     Converts a rectangle from a Win32 RECT to an Avalon Rect
        /// </summary>
        /// <param name="rc">
        ///     The rectangle as a Win32 RECT
        /// </param>
        /// <returns>
        ///     The rectangle as an Avalon Rect
        /// </returns>
        internal static Rect ToRect(NativeMethods.RECT rc)
        {
            Rect rect = new Rect
            {
                X = rc.left,
                Y = rc.top,
                Width = rc.right - rc.left,
                Height = rc.bottom - rc.top
            };

            return rect;
        }
        #endregion
    }

}
