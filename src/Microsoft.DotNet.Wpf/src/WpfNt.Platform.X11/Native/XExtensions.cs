// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.X11.Native;

/// <summary>The MIT shared memory extension (libXext): frames are put from shared memory segments.</summary>
internal static unsafe partial class XShm
{
    private const string Library = "libXext.so.6";

    [LibraryImport(Library)]
    internal static partial int XShmQueryExtension(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XShmGetEventBase(IntPtr display);

    [LibraryImport(Library)]
    internal static partial IntPtr XShmCreateImage(IntPtr display, IntPtr visual, uint depth, int format, byte* data, XShmSegmentInfo* info, uint width, uint height);

    [LibraryImport(Library)]
    internal static partial int XShmAttach(IntPtr display, XShmSegmentInfo* info);

    [LibraryImport(Library)]
    internal static partial int XShmDetach(IntPtr display, XShmSegmentInfo* info);

    [LibraryImport(Library)]
    internal static partial int XShmPutImage(IntPtr display, IntPtr drawable, IntPtr gc, IntPtr image, int sourceX, int sourceY, int x, int y, uint width, uint height, int sendEvent);
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XShmSegmentInfo
{
    public IntPtr ShmSeg;
    public int ShmId;
    public byte* ShmAddr;
    public int ReadOnly;
}

/// <summary>The RandR extension (libXrandr): monitors and their changes.</summary>
internal static unsafe partial class XRandR
{
    private const string Library = "libXrandr.so.2";

    internal const int RRScreenChangeNotifyMask = 1 << 0;
    internal const int RRCrtcChangeNotifyMask = 1 << 1;
    internal const int RROutputChangeNotifyMask = 1 << 2;
    internal const int RRScreenChangeNotify = 0;
    internal const int RRNotify = 1;

    [LibraryImport(Library)]
    internal static partial int XRRQueryExtension(IntPtr display, out int eventBase, out int errorBase);

    [LibraryImport(Library)]
    internal static partial int XRRQueryVersion(IntPtr display, out int major, out int minor);

    [LibraryImport(Library)]
    internal static partial XRRMonitorInfo* XRRGetMonitors(IntPtr display, IntPtr window, int getActive, out int count);

    [LibraryImport(Library)]
    internal static partial void XRRFreeMonitors(XRRMonitorInfo* monitors);

    [LibraryImport(Library)]
    internal static partial void XRRSelectInput(IntPtr display, IntPtr window, int mask);

    [LibraryImport(Library)]
    internal static partial int XRRUpdateConfiguration(XEvent* e);
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XRRMonitorInfo
{
    public IntPtr Name;
    public int Primary;
    public int Automatic;
    public int OutputCount;
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int WidthMm;
    public int HeightMm;
    public IntPtr* Outputs;
}

/// <summary>The X Input extension 2 (libXi): smooth scrolling, precise devices and touch.</summary>
internal static unsafe partial class XInput2
{
    private const string Library = "libXi.so.6";

    internal const int XIAllDevices = 0;
    internal const int XIAllMasterDevices = 1;

    internal const int XI_DeviceChanged = 1;
    internal const int XI_KeyPress = 2;
    internal const int XI_KeyRelease = 3;
    internal const int XI_ButtonPress = 4;
    internal const int XI_ButtonRelease = 5;
    internal const int XI_Motion = 6;
    internal const int XI_Enter = 7;
    internal const int XI_Leave = 8;
    internal const int XI_HierarchyChanged = 11;
    internal const int XI_TouchBegin = 18;
    internal const int XI_TouchUpdate = 19;
    internal const int XI_TouchEnd = 20;

    internal const int XIMasterPointer = 1;
    internal const int XISlavePointer = 3;
    internal const int XIFloatingSlave = 5;

    internal const int XIButtonClass = 1;
    internal const int XIValuatorClass = 2;
    internal const int XIScrollClass = 3;
    internal const int XITouchClass = 8;

    internal const int XIScrollTypeVertical = 1;
    internal const int XIScrollTypeHorizontal = 2;

    internal const int XIPointerEmulated = 1 << 16;

    [LibraryImport(Library)]
    internal static partial int XIQueryVersion(IntPtr display, ref int major, ref int minor);

    [LibraryImport(Library)]
    internal static partial int XISelectEvents(IntPtr display, IntPtr window, XIEventMask* masks, int count);

    [LibraryImport(Library)]
    internal static partial XIDeviceInfo* XIQueryDevice(IntPtr display, int deviceId, out int count);

    [LibraryImport(Library)]
    internal static partial void XIFreeDeviceInfo(XIDeviceInfo* info);
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIEventMask
{
    public int DeviceId;
    public int MaskLength;
    public byte* Mask;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIDeviceInfo
{
    public int DeviceId;
    public byte* Name;
    public int Use;
    public int Attachment;
    public int Enabled;
    public int ClassCount;
    public XIAnyClassInfo** Classes;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XIAnyClassInfo
{
    public int Type;
    public int SourceId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XIScrollClassInfo
{
    public int Type;
    public int SourceId;
    public int Number;
    public int ScrollType;
    public double Increment;
    public int Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XIValuatorClassInfo
{
    public int Type;
    public int SourceId;
    public int Number;
    public IntPtr Label;
    public double Min;
    public double Max;
    public double Value;
    public int Resolution;
    public int Mode;
}

/// <summary>XI2's <c>XIDeviceEvent</c> (pointer, key and touch events).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIDeviceEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public int Extension;
    public int EvType;
    public IntPtr Time;
    public int DeviceId;
    public int SourceId;
    public int Detail;
    public IntPtr Root;
    public IntPtr Event;
    public IntPtr Child;
    public double RootX;
    public double RootY;
    public double EventX;
    public double EventY;
    public int Flags;

    // XIButtonState is a struct holding a pointer: 8-byte aligned.
    private int _padding;
    public int ButtonsMaskLength;
    public byte* ButtonsMask;
    public int ValuatorsMaskLength;
    public byte* ValuatorsMask;
    public double* ValuatorValues;
    public int ModsBase;
    public int ModsLatched;
    public int ModsLocked;
    public int ModsEffective;
    public int GroupBase;
    public int GroupLatched;
    public int GroupLocked;
    public int GroupEffective;
}

/// <summary>XI2's <c>XIEnterEvent</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIEnterEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public int Extension;
    public int EvType;
    public IntPtr Time;
    public int DeviceId;
    public int SourceId;
    public int Detail;
    public IntPtr Root;
    public IntPtr Event;
    public IntPtr Child;
    public double RootX;
    public double RootY;
    public double EventX;
    public double EventY;
    public int Mode;
    public int Focus;
    public int SameScreen;

    // XIButtonState is a struct holding a pointer: 8-byte aligned.
    private int _padding;
    public int ButtonsMaskLength;
    public byte* ButtonsMask;
    public int ModsBase;
    public int ModsLatched;
    public int ModsLocked;
    public int ModsEffective;
}

/// <summary>Themed cursors (libXcursor).</summary>
internal static unsafe partial class XCursor
{
    private const string Library = "libXcursor.so.1";

    [LibraryImport(Library)]
    internal static partial IntPtr XcursorLibraryLoadCursor(IntPtr display, byte* name);

    [LibraryImport(Library)]
    internal static partial int XcursorGetDefaultSize(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XcursorSetDefaultSize(IntPtr display, int size);

    [LibraryImport(Library)]
    internal static partial int XcursorSetTheme(IntPtr display, byte* theme);
}

/// <summary>The XFixes extension (libXfixes): notifications of selection owner changes (the clipboard's <c>Changed</c>).</summary>
internal static unsafe partial class XFixes
{
    private const string Library = "libXfixes.so.3";

    internal const int XFixesSetSelectionOwnerNotifyMask = 1;

    [LibraryImport(Library)]
    internal static partial int XFixesQueryExtension(IntPtr display, out int eventBase, out int errorBase);

    [LibraryImport(Library)]
    internal static partial void XFixesSelectSelectionInput(IntPtr display, IntPtr window, IntPtr selection, ulong mask);
}

/// <summary>The C library calls of the backend: poll, an eventfd wake-up, System V shared memory, the locale.</summary>
internal static unsafe partial class LibC
{
    private const string Library = "libc";

    internal const short POLLIN = 0x001;
    internal const int EFD_CLOEXEC = 0x80000;
    internal const int EFD_NONBLOCK = 0x800;
    internal const int IPC_PRIVATE = 0;
    internal const int IPC_CREAT = 0x200;
    internal const int IPC_RMID = 0;
    internal const int LC_CTYPE = 0;

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int poll(PollFd* fds, nuint count, int timeout);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int eventfd(uint initial, int flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint read(int fd, void* buffer, nuint count);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint write(int fd, void* buffer, nuint count);

    [LibraryImport(Library)]
    internal static partial int close(int fd);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int shmget(int key, nuint size, int flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial void* shmat(int id, void* address, int flags);

    [LibraryImport(Library)]
    internal static partial int shmdt(void* address);

    [LibraryImport(Library)]
    internal static partial int shmctl(int id, int command, void* buffer);

    [LibraryImport(Library)]
    internal static partial IntPtr setlocale(int category, byte* locale);

    [LibraryImport(Library)]
    internal static partial int getpid();

    [LibraryImport(Library)]
    internal static partial int gethostname(byte* name, nuint length);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    public int Fd;
    public short Events;
    public short Revents;
}

/// <summary>Xinerama (libXinerama): the heads of servers whose RandR does not describe them (Xephyr, Xnest, Xinerama layouts).</summary>
internal static unsafe partial class XXinerama
{
    private const string Library = "libXinerama.so.1";

    [LibraryImport(Library)]
    internal static partial int XineramaIsActive(IntPtr display);

    [LibraryImport(Library)]
    internal static partial XineramaScreenInfo* XineramaQueryScreens(IntPtr display, out int number);
}

/// <summary><c>XineramaScreenInfo</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XineramaScreenInfo
{
    public int ScreenNumber;
    public short XOrg;
    public short YOrg;
    public short Width;
    public short Height;
}
