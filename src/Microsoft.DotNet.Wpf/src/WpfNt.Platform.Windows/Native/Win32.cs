// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Windows.Native;

/// <summary>The user32, gdi32, kernel32 and shcore entry points, messages and structures the backend uses.</summary>
internal static unsafe partial class Win32
{
    private const string User32 = "user32.dll";
    private const string Gdi32 = "gdi32.dll";
    private const string Kernel32 = "kernel32.dll";

    // Messages.
    internal const uint WM_NULL = 0x0000;
    internal const uint WM_CREATE = 0x0001;
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_MOVE = 0x0003;
    internal const uint WM_SIZE = 0x0005;
    internal const uint WM_ACTIVATE = 0x0006;
    internal const uint WM_SETFOCUS = 0x0007;
    internal const uint WM_KILLFOCUS = 0x0008;
    internal const uint WM_PAINT = 0x000F;
    internal const uint WM_CLOSE = 0x0010;
    internal const uint WM_QUIT = 0x0012;
    internal const uint WM_ERASEBKGND = 0x0014;
    internal const uint WM_SYSCOLORCHANGE = 0x0015;
    internal const uint WM_SHOWWINDOW = 0x0018;
    internal const uint WM_SETTINGCHANGE = 0x001A;
    internal const uint WM_FONTCHANGE = 0x001D;
    internal const uint WM_ACTIVATEAPP = 0x001C;
    internal const uint WM_SETCURSOR = 0x0020;
    internal const uint WM_MOUSEACTIVATE = 0x0021;
    internal const uint WM_GETMINMAXINFO = 0x0024;
    internal const uint WM_GETOBJECT = 0x003D;
    internal const uint WM_WINDOWPOSCHANGED = 0x0047;
    internal const uint WM_DISPLAYCHANGE = 0x007E;
    internal const uint WM_SETICON = 0x0080;
    internal const uint WM_NCCREATE = 0x0081;
    internal const uint WM_NCDESTROY = 0x0082;
    internal const uint WM_NCCALCSIZE = 0x0083;
    internal const uint WM_NCHITTEST = 0x0084;
    internal const uint WM_NCACTIVATE = 0x0086;
    internal const uint WM_NCMOUSEMOVE = 0x00A0;
    internal const uint WM_NCLBUTTONDOWN = 0x00A1;
    internal const uint WM_NCLBUTTONUP = 0x00A2;
    internal const uint WM_NCRBUTTONUP = 0x00A5;
    internal const uint WM_NCLBUTTONDBLCLK = 0x00A3;
    internal const uint WM_NCMOUSELEAVE = 0x02A2;
    internal const uint WM_KEYDOWN = 0x0100;
    internal const uint WM_KEYUP = 0x0101;
    internal const uint WM_CHAR = 0x0102;
    internal const uint WM_DEADCHAR = 0x0103;
    internal const uint WM_SYSKEYDOWN = 0x0104;
    internal const uint WM_SYSKEYUP = 0x0105;
    internal const uint WM_SYSCHAR = 0x0106;
    internal const uint WM_SYSDEADCHAR = 0x0107;
    internal const uint WM_UNICHAR = 0x0109;
    internal const uint WM_IME_STARTCOMPOSITION = 0x010D;
    internal const uint WM_IME_ENDCOMPOSITION = 0x010E;
    internal const uint WM_IME_COMPOSITION = 0x010F;
    internal const uint WM_SYSCOMMAND = 0x0112;
    internal const uint WM_TIMER = 0x0113;
    internal const uint WM_MOUSEMOVE = 0x0200;
    internal const uint WM_LBUTTONDOWN = 0x0201;
    internal const uint WM_LBUTTONUP = 0x0202;
    internal const uint WM_LBUTTONDBLCLK = 0x0203;
    internal const uint WM_RBUTTONDOWN = 0x0204;
    internal const uint WM_RBUTTONUP = 0x0205;
    internal const uint WM_RBUTTONDBLCLK = 0x0206;
    internal const uint WM_MBUTTONDOWN = 0x0207;
    internal const uint WM_MBUTTONUP = 0x0208;
    internal const uint WM_MBUTTONDBLCLK = 0x0209;
    internal const uint WM_MOUSEWHEEL = 0x020A;
    internal const uint WM_XBUTTONDOWN = 0x020B;
    internal const uint WM_XBUTTONUP = 0x020C;
    internal const uint WM_XBUTTONDBLCLK = 0x020D;
    internal const uint WM_MOUSEHWHEEL = 0x020E;
    internal const uint WM_CAPTURECHANGED = 0x0215;
    internal const uint WM_ENTERSIZEMOVE = 0x0231;
    internal const uint WM_EXITSIZEMOVE = 0x0232;
    internal const uint WM_POINTERUPDATE = 0x0245;
    internal const uint WM_POINTERDOWN = 0x0246;
    internal const uint WM_POINTERUP = 0x0247;
    internal const uint WM_POINTERENTER = 0x0249;
    internal const uint WM_POINTERLEAVE = 0x024A;
    internal const uint WM_POINTERCAPTURECHANGED = 0x024C;
    internal const uint WM_IME_SETCONTEXT = 0x0281;
    internal const uint WM_IME_NOTIFY = 0x0282;
    internal const uint WM_IME_REQUEST = 0x0288;
    internal const uint WM_MOUSELEAVE = 0x02A3;
    internal const uint WM_DPICHANGED = 0x02E0;
    internal const uint WM_THEMECHANGED = 0x031A;
    internal const uint WM_CLIPBOARDUPDATE = 0x031D;
    internal const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
    internal const uint WM_APP = 0x8000;

    // Window styles.
    internal const uint WS_OVERLAPPED = 0x00000000;
    internal const uint WS_POPUP = 0x80000000;
    internal const uint WS_CLIPSIBLINGS = 0x04000000;
    internal const uint WS_CLIPCHILDREN = 0x02000000;
    internal const uint WS_CAPTION = 0x00C00000;
    internal const uint WS_SYSMENU = 0x00080000;
    internal const uint WS_THICKFRAME = 0x00040000;
    internal const uint WS_MINIMIZEBOX = 0x00020000;
    internal const uint WS_MAXIMIZEBOX = 0x00010000;
    internal const uint WS_OVERLAPPEDWINDOW = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;

    internal const uint WS_EX_DLGMODALFRAME = 0x00000001;
    internal const uint WS_EX_TOPMOST = 0x00000008;
    internal const uint WS_EX_TOOLWINDOW = 0x00000080;
    internal const uint WS_EX_APPWINDOW = 0x00040000;
    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;

    internal const uint CS_VREDRAW = 0x0001;
    internal const uint CS_HREDRAW = 0x0002;
    internal const uint CS_DROPSHADOW = 0x00020000;

    internal const int CW_USEDEFAULT = unchecked((int)0x80000000);

    internal const int SW_HIDE = 0;
    internal const int SW_SHOWNORMAL = 1;
    internal const int SW_SHOWMINIMIZED = 2;
    internal const int SW_SHOWMAXIMIZED = 3;
    internal const int SW_SHOWNOACTIVATE = 4;
    internal const int SW_SHOW = 5;
    internal const int SW_MINIMIZE = 6;
    internal const int SW_SHOWNA = 8;
    internal const int SW_RESTORE = 9;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_FRAMECHANGED = 0x0020;
    internal const uint SWP_SHOWWINDOW = 0x0040;
    internal const uint SWP_NOOWNERZORDER = 0x0200;

    internal const nint HWND_TOPMOST = -1;
    internal const nint HWND_MESSAGE = -3;

    internal const int GWLP_USERDATA = -21;
    internal const int GWL_STYLE = -16;
    internal const int GWL_EXSTYLE = -20;

    internal const int WA_INACTIVE = 0;
    internal const int MA_NOACTIVATE = 3;
    internal const int HTCLIENT = 1;
    internal const int SIZE_MINIMIZED = 1;
    internal const int SIZE_MAXIMIZED = 2;
    internal const int SC_KEYMENU = 0xF100;

    internal const uint TME_LEAVE = 0x00000002;
    internal const uint TME_NONCLIENT = 0x00000010;
    internal const uint TME_CANCEL = 0x80000000;

    internal const uint QS_KEY = 0x0001;
    internal const uint QS_MOUSEMOVE = 0x0002;
    internal const uint QS_MOUSEBUTTON = 0x0004;
    internal const uint QS_POSTMESSAGE = 0x0008;
    internal const uint QS_TIMER = 0x0010;
    internal const uint QS_PAINT = 0x0020;
    internal const uint QS_SENDMESSAGE = 0x0040;
    internal const uint QS_RAWINPUT = 0x0400;
    internal const uint QS_POINTER = 0x1000;
    internal const uint QS_TOUCH = 0x0800;
    internal const uint QS_INPUT = QS_KEY | QS_MOUSEMOVE | QS_MOUSEBUTTON | QS_RAWINPUT | QS_TOUCH | QS_POINTER;
    internal const uint MWMO_INPUTAVAILABLE = 0x0004;
    internal const uint PM_REMOVE = 0x0001;
    internal const uint PM_NOREMOVE = 0x0000;

    internal const int ICON_SMALL = 0;
    internal const int ICON_BIG = 1;

    internal const int IDC_ARROW = 32512;
    internal const int IDC_IBEAM = 32513;
    internal const int IDC_WAIT = 32514;
    internal const int IDC_CROSS = 32515;
    internal const int IDC_SIZENWSE = 32642;
    internal const int IDC_SIZENESW = 32643;
    internal const int IDC_SIZEWE = 32644;
    internal const int IDC_SIZENS = 32645;
    internal const int IDC_SIZEALL = 32646;
    internal const int IDC_NO = 32648;
    internal const int IDC_HAND = 32649;
    internal const int IDC_UPARROW = 32516;
    internal const int IDC_APPSTARTING = 32650;
    internal const int IDC_HELP = 32651;

    internal const int COLOR_WINDOW = 5;

    internal const uint MONITOR_DEFAULTTONEAREST = 2;
    internal const uint MONITOR_DEFAULTTOPRIMARY = 1;
    internal const uint MONITORINFOF_PRIMARY = 1;

    internal const nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;

    internal const int SM_CXDOUBLECLK = 36;
    internal const int SM_CYDOUBLECLK = 37;
    internal const int SM_CXDRAG = 68;
    internal const int SM_CYDRAG = 69;
    internal const int SM_SWAPBUTTON = 23;
    internal const int SM_CXICON = 11;
    internal const int SM_CXSMICON = 49;
    internal const int SM_CXSIZEFRAME = 32;
    internal const int SM_CYSIZEFRAME = 33;
    internal const int SM_CXPADDEDBORDER = 92;

    internal const uint IMAGE_CURSOR = 2;
    internal const uint LR_LOADFROMFILE = 0x00000010;
    internal const uint LR_DEFAULTSIZE = 0x00000040;
    internal const int WVR_REDRAW = 0x0300;
    internal const uint PT_TOUCH = 2;

    // SystemParametersInfo actions.
    internal const uint SPI_GETKEYBOARDSPEED = 0x000A;
    internal const uint SPI_GETKEYBOARDDELAY = 0x0016;
    internal const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    internal const uint SPI_GETWHEELSCROLLCHARS = 0x006C;
    internal const uint SPI_GETMOUSEHOVERTIME = 0x0066;
    internal const uint SPI_GETMENUSHOWDELAY = 0x006A;
    internal const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    internal const uint SPI_GETKEYBOARDCUES = 0x100A;
    internal const uint SPI_GETCARETWIDTH = 0x2006;
    internal const uint SPI_GETHIGHCONTRAST = 0x0042;
    internal const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    internal const uint SPI_GETICONTITLELOGFONT = 0x001F;
    internal const uint SPI_GETWORKAREA = 0x0030;
    internal const uint SPI_SETWORKAREA = 0x002F;
    internal const uint HCF_HIGHCONTRASTON = 0x00000001;

    internal const uint DIB_RGB_COLORS = 0;
    internal const uint SRCCOPY = 0x00CC0020;
    internal const uint ULW_ALPHA = 0x00000002;
    internal const byte AC_SRC_OVER = 0;
    internal const byte AC_SRC_ALPHA = 1;

    internal const uint GMEM_MOVEABLE = 0x0002;
    internal const uint GMEM_ZEROINIT = 0x0040;

    internal const uint MAPVK_VK_TO_VSC = 0;
    internal const uint MAPVK_VSC_TO_VK_EX = 3;

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SIZE
    {
        public int Cx;
        public int Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;

        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public POINT Pt;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WNDCLASSEXW
    {
        public uint CbSize;
        public uint Style;
        public IntPtr LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public IntPtr HInstance;
        public IntPtr HIcon;
        public IntPtr HCursor;
        public IntPtr HbrBackground;
        public char* LpszMenuName;
        public char* LpszClassName;
        public IntPtr HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CREATESTRUCTW
    {
        public IntPtr LpCreateParams;
        public IntPtr HInstance;
        public IntPtr HMenu;
        public IntPtr HwndParent;
        public int Cy;
        public int Cx;
        public int Y;
        public int X;
        public int Style;
        public char* LpszName;
        public char* LpszClass;
        public uint DwExStyle;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PAINTSTRUCT
    {
        public IntPtr Hdc;
        public int FErase;
        public RECT RcPaint;
        public int FRestore;
        public int FIncUpdate;
        public fixed byte RgbReserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TRACKMOUSEEVENT
    {
        public uint CbSize;
        public uint DwFlags;
        public IntPtr HwndTrack;
        public uint DwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public uint CbSize;
        public RECT RcMonitor;
        public RECT RcWork;
        public uint DwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MINMAXINFO
    {
        public POINT PtReserved;
        public POINT PtMaxSize;
        public POINT PtMaxPosition;
        public POINT PtMinTrackSize;
        public POINT PtMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWPLACEMENT
    {
        public uint Length;
        public uint Flags;
        public uint ShowCmd;
        public POINT PtMinPosition;
        public POINT PtMaxPosition;
        public RECT RcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LOGFONTW
    {
        public int LfHeight;
        public int LfWidth;
        public int LfEscapement;
        public int LfOrientation;
        public int LfWeight;
        public byte LfItalic;
        public byte LfUnderline;
        public byte LfStrikeOut;
        public byte LfCharSet;
        public byte LfOutPrecision;
        public byte LfClipPrecision;
        public byte LfQuality;
        public byte LfPitchAndFamily;
        public fixed char LfFaceName[32];

        public readonly string FaceName
        {
            get
            {
                fixed (char* name = LfFaceName)
                {
                    return new string(name, 0, Math.Max(0, new ReadOnlySpan<char>(name, 32).IndexOf('\0') is int n and >= 0 ? n : 32));
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NONCLIENTMETRICSW
    {
        public uint CbSize;
        public int IBorderWidth;
        public int IScrollWidth;
        public int IScrollHeight;
        public int ICaptionWidth;
        public int ICaptionHeight;
        public LOGFONTW LfCaptionFont;
        public int ISmCaptionWidth;
        public int ISmCaptionHeight;
        public LOGFONTW LfSmCaptionFont;
        public int IMenuWidth;
        public int IMenuHeight;
        public LOGFONTW LfMenuFont;
        public LOGFONTW LfStatusFont;
        public LOGFONTW LfMessageFont;
        public int IPaddedBorderWidth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIGHCONTRASTW
    {
        public uint CbSize;
        public uint DwFlags;
        public IntPtr LpszDefaultScheme;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ICONINFO
    {
        public int FIcon;
        public uint XHotspot;
        public uint YHotspot;
        public IntPtr HbmMask;
        public IntPtr HbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINTER_INFO
    {
        public uint PointerType;
        public uint PointerId;
        public uint FrameId;
        public uint PointerFlags;
        public IntPtr SourceDevice;
        public IntPtr HwndTarget;
        public POINT PtPixelLocation;
        public POINT PtHimetricLocation;
        public POINT PtPixelLocationRaw;
        public POINT PtHimetricLocationRaw;
        public uint DwTime;
        public uint HistoryCount;
        public int InputData;
        public uint DwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINTER_PEN_INFO
    {
        public POINTER_INFO PointerInfo;
        public uint PenFlags;
        public uint PenMask;
        public uint Pressure;
        public uint Rotation;
        public int TiltX;
        public int TiltY;
    }

    internal const uint PT_PEN = 3;
    internal const uint POINTER_FLAG_INRANGE = 0x00000002;
    internal const uint POINTER_FLAG_INCONTACT = 0x00000004;
    internal const uint PEN_FLAG_BARREL = 0x00000001;
    internal const uint PEN_FLAG_INVERTED = 0x00000002;
    internal const uint PEN_FLAG_ERASER = 0x00000004;
    internal const uint PEN_MASK_PRESSURE = 0x00000001;
    internal const uint PEN_MASK_TILT_X = 0x00000004;
    internal const uint PEN_MASK_TILT_Y = 0x00000008;

    internal static int LoWord(IntPtr value) => (int)(short)((long)value & 0xFFFF);

    internal static int HiWord(IntPtr value) => (int)(short)(((long)value >> 16) & 0xFFFF);

    internal static int LoWordUnsigned(IntPtr value) => (int)((long)value & 0xFFFF);

    internal static int HiWordUnsigned(IntPtr value) => (int)(((long)value >> 16) & 0xFFFF);

    internal static IntPtr MakeLParam(int low, int high) => (IntPtr)(int)((high << 16) | (low & 0xFFFF));

    // user32: windows and messages.
    [LibraryImport(User32, EntryPoint = "RegisterClassExW", SetLastError = true)]
    internal static partial ushort RegisterClassEx(WNDCLASSEXW* wndClass);

    [LibraryImport(User32, EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport(User32, EntryPoint = "DestroyWindow", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "DefWindowProcW")]
    internal static partial IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport(User32, EntryPoint = "GetMessageW")]
    internal static partial int GetMessage(MSG* msg, IntPtr hwnd, uint min, uint max);

    [LibraryImport(User32, EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PeekMessage(MSG* msg, IntPtr hwnd, uint min, uint max, uint remove);

    [LibraryImport(User32, EntryPoint = "TranslateMessage")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TranslateMessage(MSG* msg);

    [LibraryImport(User32, EntryPoint = "DispatchMessageW")]
    internal static partial IntPtr DispatchMessage(MSG* msg);

    [LibraryImport(User32, EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport(User32, EntryPoint = "GetSystemMenu")]
    internal static partial IntPtr GetSystemMenu(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool revert);

    [LibraryImport(User32, EntryPoint = "EnableMenuItem")]
    internal static partial int EnableMenuItem(IntPtr menu, uint item, uint enable);

    [LibraryImport(User32, EntryPoint = "TrackPopupMenuEx")]
    internal static partial uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);

    [LibraryImport(User32, EntryPoint = "SendMessageW")]
    internal static partial IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport(User32, EntryPoint = "SetTimer")]
    internal static partial nuint SetTimer(IntPtr hwnd, nuint id, uint elapse, IntPtr timerProc);

    [LibraryImport(User32, EntryPoint = "KillTimer")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool KillTimer(IntPtr hwnd, nuint id);

    [LibraryImport(User32, EntryPoint = "MsgWaitForMultipleObjectsEx")]
    internal static partial uint MsgWaitForMultipleObjectsEx(uint count, IntPtr* handles, uint milliseconds, uint wakeMask, uint flags);

    [LibraryImport(User32, EntryPoint = "GetQueueStatus")]
    internal static partial uint GetQueueStatus(uint flags);

    [LibraryImport(User32, EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport(User32, EntryPoint = "SetWindowPos", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport(User32, EntryPoint = "GetWindowRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    internal struct FLASHWINFO
    {
        public uint CbSize;
        public IntPtr Hwnd;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [LibraryImport(User32, EntryPoint = "FlashWindowEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FlashWindowEx(ref FLASHWINFO info);

    [LibraryImport(User32, EntryPoint = "GetClientRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(IntPtr hwnd, out RECT rect);

    [LibraryImport(User32, EntryPoint = "ClientToScreen")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(IntPtr hwnd, ref POINT point);

    [LibraryImport(User32, EntryPoint = "ScreenToClient")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ScreenToClient(IntPtr hwnd, ref POINT point);

    [LibraryImport(User32, EntryPoint = "GetWindowPlacement")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [LibraryImport(User32, EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowText(IntPtr hwnd, string text);

    [LibraryImport(User32, EntryPoint = "EnableWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnableWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool enable);

    [LibraryImport(User32, EntryPoint = "IsWindowEnabled")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowEnabled(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "IsWindowVisible")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "IsIconic")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "IsZoomed")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsZoomed(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "SetForegroundWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "GetForegroundWindow")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport(User32, EntryPoint = "SetActiveWindow")]
    internal static partial IntPtr SetActiveWindow(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "GetFocus")]
    internal static partial IntPtr GetFocus();

    [LibraryImport(User32, EntryPoint = "SetFocus")]
    internal static partial IntPtr SetFocus(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "SetCapture")]
    internal static partial IntPtr SetCapture(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "ReleaseCapture")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReleaseCapture();

    [LibraryImport(User32, EntryPoint = "GetCapture")]
    internal static partial IntPtr GetCapture();

    [LibraryImport(User32, EntryPoint = "SetCursor")]
    internal static partial IntPtr SetCursor(IntPtr cursor);

    [LibraryImport(User32, EntryPoint = "LoadCursorW")]
    internal static partial IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [LibraryImport(User32, EntryPoint = "GetCursorPos")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT point);

    [LibraryImport(User32, EntryPoint = "TrackMouseEvent")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TrackMouseEvent(TRACKMOUSEEVENT* track);

    [LibraryImport(User32, EntryPoint = "GetKeyState")]
    internal static partial short GetKeyState(int virtualKey);

    [LibraryImport(User32, EntryPoint = "MapVirtualKeyW")]
    internal static partial uint MapVirtualKey(uint code, uint mapType);

    [LibraryImport(User32, EntryPoint = "GetMessageTime")]
    internal static partial int GetMessageTime();

    [LibraryImport(User32, EntryPoint = "GetDoubleClickTime")]
    internal static partial uint GetDoubleClickTime();

    [LibraryImport(User32, EntryPoint = "GetCaretBlinkTime")]
    internal static partial uint GetCaretBlinkTime();

    [LibraryImport(User32, EntryPoint = "GetSystemMetrics")]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport(User32, EntryPoint = "GetSysColor")]
    internal static partial uint GetSysColor(int index);

    [LibraryImport(User32, EntryPoint = "GetSysColorBrush")]
    internal static partial IntPtr GetSysColorBrush(int index);

    [LibraryImport(User32, EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SystemParametersInfo(uint action, uint param, void* data, uint winIni);

    [LibraryImport(User32, EntryPoint = "SystemParametersInfoForDpi")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SystemParametersInfoForDpi(uint action, uint param, void* data, uint winIni, uint dpi);

    [LibraryImport(User32, EntryPoint = "InvalidateRect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool InvalidateRect(IntPtr hwnd, RECT* rect, [MarshalAs(UnmanagedType.Bool)] bool erase);

    internal const uint RDW_INVALIDATE = 0x0001;
    internal const uint RDW_ALLCHILDREN = 0x0080;
    internal const uint RDW_FRAME = 0x0400;

    [LibraryImport(User32, EntryPoint = "RedrawWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RedrawWindow(IntPtr hwnd, RECT* update, IntPtr region, uint flags);

    [LibraryImport(User32, EntryPoint = "BeginPaint")]
    internal static partial IntPtr BeginPaint(IntPtr hwnd, PAINTSTRUCT* paint);

    [LibraryImport(User32, EntryPoint = "EndPaint")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EndPaint(IntPtr hwnd, PAINTSTRUCT* paint);

    [LibraryImport(User32, EntryPoint = "FillRect")]
    internal static partial int FillRect(IntPtr hdc, RECT* rect, IntPtr brush);

    [LibraryImport(User32, EntryPoint = "GetDC")]
    internal static partial IntPtr GetDC(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "ReleaseDC")]
    internal static partial int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [LibraryImport(User32, EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, POINT* ptDst, SIZE* size, IntPtr hdcSrc, POINT* ptSrc, uint key, BLENDFUNCTION* blend, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    internal struct UPDATELAYEREDWINDOWINFO
    {
        public uint CbSize;
        public IntPtr HdcDst;
        public POINT* PptDst;
        public SIZE* Psize;
        public IntPtr HdcSrc;
        public POINT* PptSrc;
        public uint CrKey;
        public BLENDFUNCTION* Pblend;
        public uint DwFlags;
        public RECT* PrcDirty;
    }

    internal const uint LWA_ALPHA = 0x00000002;

    [LibraryImport(User32, EntryPoint = "SetLayeredWindowAttributes", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [LibraryImport(User32, EntryPoint = "UpdateLayeredWindowIndirect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateLayeredWindowIndirect(IntPtr hwnd, UPDATELAYEREDWINDOWINFO* info);

    [LibraryImport(User32, EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

    [LibraryImport(User32, EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLong32(IntPtr hwnd, int index);

    [LibraryImport(User32, EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport(User32, EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLong32(IntPtr hwnd, int index, int value);

    internal static IntPtr GetWindowLongPtr(IntPtr hwnd, int index) => IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : GetWindowLong32(hwnd, index);

    internal static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value) => IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : SetWindowLong32(hwnd, index, value.ToInt32());

    [LibraryImport(User32, EntryPoint = "GetWindowThreadProcessId")]
    internal static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport(User32, EntryPoint = "GetAncestor")]
    internal static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [LibraryImport(User32, EntryPoint = "MessageBeep")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool MessageBeep(uint type);

    [LibraryImport(User32, EntryPoint = "FlashWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FlashWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool invert);

    // DPI and monitors.
    [LibraryImport(User32, EntryPoint = "SetProcessDpiAwarenessContext")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessDpiAwarenessContext(IntPtr context);

    [LibraryImport(User32, EntryPoint = "SetThreadDpiAwarenessContext")]
    internal static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [LibraryImport(User32, EntryPoint = "GetDpiForWindow")]
    internal static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "GetDpiForSystem")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport(User32, EntryPoint = "AdjustWindowRectExForDpi")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AdjustWindowRectExForDpi(ref RECT rect, uint style, [MarshalAs(UnmanagedType.Bool)] bool menu, uint exStyle, uint dpi);

    [LibraryImport(User32, EntryPoint = "MonitorFromPoint")]
    internal static partial IntPtr MonitorFromPoint(POINT point, uint flags);

    [LibraryImport(User32, EntryPoint = "MonitorFromWindow")]
    internal static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [LibraryImport(User32, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(IntPtr monitor, MONITORINFO* info);

    [LibraryImport(User32, EntryPoint = "EnumDisplayMonitors")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumDisplayMonitors(IntPtr hdc, RECT* clip, delegate* unmanaged<IntPtr, IntPtr, RECT*, IntPtr, int> callback, IntPtr data);

    [LibraryImport("shcore.dll", EntryPoint = "GetDpiForMonitor")]
    internal static partial int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    // Pointer (pen) input.
    [LibraryImport(User32, EntryPoint = "GetPointerType")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerType(uint pointerId, out uint pointerType);

    [LibraryImport(User32, EntryPoint = "GetPointerInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerInfo(uint pointerId, POINTER_INFO* info);

    [LibraryImport(User32, EntryPoint = "SkipPointerFrameMessages")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SkipPointerFrameMessages(uint pointerId);

    [LibraryImport(User32, EntryPoint = "GetPointerPenInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPointerPenInfo(uint pointerId, POINTER_PEN_INFO* info);

    // Clipboard.
    [LibraryImport(User32, EntryPoint = "AddClipboardFormatListener")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AddClipboardFormatListener(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "OpenClipboard", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(IntPtr hwnd);

    [LibraryImport(User32, EntryPoint = "CloseClipboard")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();

    [LibraryImport(User32, EntryPoint = "EmptyClipboard")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EmptyClipboard();

    [LibraryImport(User32, EntryPoint = "GetClipboardData")]
    internal static partial IntPtr GetClipboardData(uint format);

    [LibraryImport(User32, EntryPoint = "SetClipboardData")]
    internal static partial IntPtr SetClipboardData(uint format, IntPtr data);

    [LibraryImport(User32, EntryPoint = "IsClipboardFormatAvailable")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport(User32, EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterClipboardFormat(string name);

    [LibraryImport(User32, EntryPoint = "GetClipboardOwner")]
    internal static partial IntPtr GetClipboardOwner();

    [LibraryImport(User32, EntryPoint = "GetClipboardFormatNameW")]
    internal static partial int GetClipboardFormatName(uint format, char* name, int maxCount);

    [LibraryImport(Kernel32, EntryPoint = "WideCharToMultiByte")]
    internal static partial int WideCharToMultiByte(uint codePage, uint flags, char* wide, int wideLength, byte* multiByte, int multiByteLength, IntPtr defaultChar, IntPtr usedDefaultChar);

    // Icons and cursors.
    [LibraryImport(User32, EntryPoint = "CreateIconIndirect")]
    internal static partial IntPtr CreateIconIndirect(ICONINFO* info);

    [LibraryImport(User32, EntryPoint = "DestroyIcon")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport(User32, EntryPoint = "DestroyCursor")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyCursor(IntPtr cursor);

    [LibraryImport(User32, EntryPoint = "GetCursor")]
    internal static partial IntPtr GetCursor();

    [LibraryImport(User32, EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr LoadImage(IntPtr instance, string name, uint type, int cx, int cy, uint flags);

    [LibraryImport(User32, EntryPoint = "GetSystemMetricsForDpi")]
    internal static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport(Gdi32, EntryPoint = "CreateBitmap")]
    internal static partial IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, void* bits);

    // gdi32.
    [LibraryImport(Gdi32, EntryPoint = "CreateDIBSection")]
    internal static partial IntPtr CreateDIBSection(IntPtr hdc, BITMAPINFOHEADER* info, uint usage, void** bits, IntPtr section, uint offset);

    [LibraryImport(Gdi32, EntryPoint = "CreateCompatibleDC")]
    internal static partial IntPtr CreateCompatibleDC(IntPtr hdc);

    [LibraryImport(Gdi32, EntryPoint = "SelectObject")]
    internal static partial IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [LibraryImport(Gdi32, EntryPoint = "CreateSolidBrush")]
    internal static partial IntPtr CreateSolidBrush(uint color);

    [LibraryImport(Gdi32, EntryPoint = "DeleteObject")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(IntPtr obj);

    [LibraryImport(Gdi32, EntryPoint = "DeleteDC")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(IntPtr hdc);

    [LibraryImport(Gdi32, EntryPoint = "BitBlt")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, uint rop);

    [LibraryImport(Gdi32, EntryPoint = "GdiFlush")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GdiFlush();

    // kernel32.
    [LibraryImport(Kernel32, EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr GetModuleHandle(string? name);

    [LibraryImport(Kernel32, EntryPoint = "GetCurrentThreadId")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport(Kernel32, EntryPoint = "GlobalAlloc")]
    internal static partial IntPtr GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport(Kernel32, EntryPoint = "GlobalLock")]
    internal static partial void* GlobalLock(IntPtr memory);

    [LibraryImport(Kernel32, EntryPoint = "GlobalUnlock")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalUnlock(IntPtr memory);

    [LibraryImport(Kernel32, EntryPoint = "GlobalSize")]
    internal static partial nuint GlobalSize(IntPtr memory);

    [LibraryImport(Kernel32, EntryPoint = "GlobalFree")]
    internal static partial IntPtr GlobalFree(IntPtr memory);

    // advapi32: a DWORD under HKEY_CURRENT_USER.
    private const nint HKEY_CURRENT_USER = unchecked((int)0x80000001);
    private const uint RRF_RT_REG_DWORD = 0x00000010;

    [LibraryImport("advapi32.dll", EntryPoint = "RegGetValueW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegGetValue(IntPtr key, string subKey, string value, uint flags, IntPtr type, void* data, ref uint size);

    internal static uint? ReadUserDword(string subKey, string value)
    {
        uint data = 0;
        uint size = sizeof(uint);
        return RegGetValue(HKEY_CURRENT_USER, subKey, value, RRF_RT_REG_DWORD, IntPtr.Zero, &data, ref size) == 0 ? data : null;
    }

    // shell32: the application's icon.
    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint ExtractIconEx(string file, int index, IntPtr* large, IntPtr* small, uint icons);

    // dwmapi.
    [LibraryImport("dwmapi.dll", EntryPoint = "DwmExtendFrameIntoClientArea")]
    internal static partial int DwmExtendFrameIntoClientArea(IntPtr hwnd, MARGINS* margins);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmDefWindowProc")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DwmDefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, IntPtr* result);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    internal static partial int DwmSetWindowAttribute(IntPtr hwnd, uint attribute, void* value, uint size);
}
