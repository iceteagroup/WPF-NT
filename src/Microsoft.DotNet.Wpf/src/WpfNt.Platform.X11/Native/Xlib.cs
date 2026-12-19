// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.X11.Native;

/// <summary>
/// The libX11 (Xlib) entry points, constants and structures the backend uses. libX11 is loaded when the first call is
/// made (<see cref="LibraryImportAttribute"/> binds lazily), so the assembly loads on systems without X11. Structures
/// are declared for LP64 (64-bit Linux and BSDs), the only targets of the backend.
/// </summary>
internal static unsafe partial class Xlib
{
    internal const string Library = "libX11.so.6";

    // Event types.
    internal const int KeyPress = 2;
    internal const int KeyRelease = 3;
    internal const int ButtonPress = 4;
    internal const int ButtonRelease = 5;
    internal const int MotionNotify = 6;
    internal const int EnterNotify = 7;
    internal const int LeaveNotify = 8;
    internal const int FocusIn = 9;
    internal const int FocusOut = 10;
    internal const int Expose = 12;
    internal const int VisibilityNotify = 15;
    internal const int DestroyNotify = 17;
    internal const int UnmapNotify = 18;
    internal const int MapNotify = 19;
    internal const int ReparentNotify = 21;
    internal const int ConfigureNotify = 22;
    internal const int PropertyNotify = 28;
    internal const int SelectionClear = 29;
    internal const int SelectionRequest = 30;
    internal const int SelectionNotify = 31;
    internal const int ClientMessage = 33;
    internal const int MappingNotify = 34;
    internal const int GenericEvent = 35;

    // Event masks.
    internal const long KeyPressMask = 1L << 0;
    internal const long KeyReleaseMask = 1L << 1;
    internal const long ButtonPressMask = 1L << 2;
    internal const long ButtonReleaseMask = 1L << 3;
    internal const long EnterWindowMask = 1L << 4;
    internal const long LeaveWindowMask = 1L << 5;
    internal const long PointerMotionMask = 1L << 6;
    internal const long ButtonMotionMask = 1L << 13;
    internal const long ExposureMask = 1L << 15;
    internal const long VisibilityChangeMask = 1L << 16;
    internal const long StructureNotifyMask = 1L << 17;
    internal const long SubstructureNotifyMask = 1L << 19;
    internal const long SubstructureRedirectMask = 1L << 20;
    internal const long FocusChangeMask = 1L << 21;
    internal const long PropertyChangeMask = 1L << 22;
    internal const long OwnerGrabButtonMask = 1L << 24;

    // Key and button state masks.
    internal const uint ShiftMask = 1 << 0;
    internal const uint LockMask = 1 << 1;
    internal const uint ControlMask = 1 << 2;
    internal const uint Mod1Mask = 1 << 3;
    internal const uint Mod2Mask = 1 << 4;
    internal const uint Mod4Mask = 1 << 6;
    internal const uint Mod5Mask = 1 << 7;
    internal const uint Button1Mask = 1 << 8;
    internal const uint Button2Mask = 1 << 9;
    internal const uint Button3Mask = 1 << 10;

    // Window attribute value masks.
    internal const ulong CWBackPixel = 1 << 1;
    internal const ulong CWBorderPixel = 1 << 3;
    internal const ulong CWBitGravity = 1 << 4;
    internal const ulong CWOverrideRedirect = 1 << 9;
    internal const ulong CWSaveUnder = 1 << 10;
    internal const ulong CWEventMask = 1 << 11;
    internal const ulong CWColormap = 1 << 13;
    internal const ulong CWCursor = 1 << 14;

    internal const int InputOutput = 1;
    internal const int InputOnly = 2;
    internal const int NorthWestGravity = 1;
    internal const int StaticGravity = 10;

    internal const int PropModeReplace = 0;
    internal const int PropModeAppend = 2;
    internal const int PropertyNewValue = 0;
    internal const int PropertyDelete = 1;

    internal const IntPtr AnyPropertyType = 0;
    internal const IntPtr XA_ATOM = 4;
    internal const IntPtr XA_CARDINAL = 6;
    internal const IntPtr XA_STRING = 31;
    internal const IntPtr XA_WINDOW = 33;
    internal const IntPtr XA_WM_NAME = 39;
    internal const IntPtr XA_PRIMARY = 1;

    internal const int CurrentTime = 0;
    internal const int GrabModeAsync = 1;
    internal const int GrabSuccess = 0;
    internal const int RevertToParent = 2;
    internal const int RevertToPointerRoot = 1;
    internal const int NotifyNormal = 0;
    internal const int NotifyGrab = 1;
    internal const int NotifyUngrab = 2;
    internal const int NotifyInferior = 2;
    internal const int NotifyPointer = 5;
    internal const int ZPixmap = 2;
    internal const int LSBFirst = 0;
    internal const int TrueColor = 4;

    // XSizeHints flags.
    internal const long USPosition = 1 << 0;
    internal const long PPosition = 1 << 2;
    internal const long PMinSize = 1 << 4;
    internal const long PMaxSize = 1 << 5;
    internal const long PWinGravity = 1 << 9;

    // XWMHints flags.
    internal const long InputHint = 1 << 0;
    internal const long StateHint = 1 << 1;
    internal const int NormalState = 1;
    internal const int IconicState = 3;

    // XIM.
    internal const long XIMPreeditCallbacks = 0x0002;
    internal const long XIMPreeditPosition = 0x0004;
    internal const long XIMPreeditNothing = 0x0008;
    internal const long XIMPreeditNone = 0x0010;
    internal const long XIMStatusNothing = 0x0400;
    internal const long XIMStatusNone = 0x0800;
    internal const int XBufferOverflow = -1;
    internal const int XLookupNone = 1;
    internal const int XLookupChars = 2;
    internal const int XLookupKeySym = 3;
    internal const int XLookupBoth = 4;

    [LibraryImport(Library)]
    internal static partial int XInitThreads();

    [LibraryImport(Library)]
    internal static partial IntPtr XOpenDisplay(byte* name);

    [LibraryImport(Library)]
    internal static partial int XCloseDisplay(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XConnectionNumber(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XDefaultScreen(IntPtr display);

    [LibraryImport(Library)]
    internal static partial IntPtr XRootWindow(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial IntPtr XDefaultVisual(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial int XDefaultDepth(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial IntPtr XDefaultColormap(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial int XDisplayWidth(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial int XDisplayHeight(IntPtr display, int screen);

    [LibraryImport(Library)]
    internal static partial int XImageByteOrder(IntPtr display);

    [LibraryImport(Library)]
    internal static partial IntPtr XInternAtom(IntPtr display, byte* name, int onlyIfExists);

    [LibraryImport(Library)]
    internal static partial IntPtr XGetAtomName(IntPtr display, IntPtr atom);

    [LibraryImport(Library)]
    internal static partial int XFree(void* data);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateWindow(IntPtr display, IntPtr parent, int x, int y, uint width, uint height, uint borderWidth, int depth, uint windowClass, IntPtr visual, ulong valueMask, XSetWindowAttributes* attributes);

    [LibraryImport(Library)]
    internal static partial int XChangeWindowAttributes(IntPtr display, IntPtr window, ulong valueMask, XSetWindowAttributes* attributes);

    [LibraryImport(Library)]
    internal static partial int XDestroyWindow(IntPtr display, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XMapWindow(IntPtr display, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XMapRaised(IntPtr display, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XUnmapWindow(IntPtr display, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XWithdrawWindow(IntPtr display, IntPtr window, int screen);

    [LibraryImport(Library)]
    internal static partial int XIconifyWindow(IntPtr display, IntPtr window, int screen);

    [LibraryImport(Library)]
    internal static partial int XMoveWindow(IntPtr display, IntPtr window, int x, int y);

    [LibraryImport(Library)]
    internal static partial int XResizeWindow(IntPtr display, IntPtr window, uint width, uint height);

    [LibraryImport(Library)]
    internal static partial int XMoveResizeWindow(IntPtr display, IntPtr window, int x, int y, uint width, uint height);

    [LibraryImport(Library)]
    internal static partial int XRaiseWindow(IntPtr display, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XSelectInput(IntPtr display, IntPtr window, long mask);

    [LibraryImport(Library)]
    internal static partial int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, void* data, int elements);

    [LibraryImport(Library)]
    internal static partial int XDeleteProperty(IntPtr display, IntPtr window, IntPtr property);

    [LibraryImport(Library)]
    internal static partial int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property, long offset, long length, int delete, IntPtr requestedType, out IntPtr actualType, out int actualFormat, out ulong items, out ulong bytesAfter, out byte* data);

    [LibraryImport(Library)]
    internal static partial int XSetWMProtocols(IntPtr display, IntPtr window, IntPtr* protocols, int count);

    [LibraryImport(Library)]
    internal static partial void XSetWMNormalHints(IntPtr display, IntPtr window, XSizeHints* hints);

    [LibraryImport(Library)]
    internal static partial int XSetWMHints(IntPtr display, IntPtr window, XWMHints* hints);

    [LibraryImport(Library)]
    internal static partial int XSetClassHint(IntPtr display, IntPtr window, XClassHint* hint);

    [LibraryImport(Library)]
    internal static partial int XSetTransientForHint(IntPtr display, IntPtr window, IntPtr owner);

    [LibraryImport(Library)]
    internal static partial int XSendEvent(IntPtr display, IntPtr window, int propagate, long mask, XEvent* e);

    [LibraryImport(Library)]
    internal static partial int XFlush(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XSync(IntPtr display, int discard);

    [LibraryImport(Library)]
    internal static partial int XPending(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XEventsQueued(IntPtr display, int mode);

    [LibraryImport(Library)]
    internal static partial int XNextEvent(IntPtr display, XEvent* e);

    [LibraryImport(Library)]
    internal static partial int XCheckTypedWindowEvent(IntPtr display, IntPtr window, int type, XEvent* e);

    [LibraryImport(Library)]
    internal static partial int XFilterEvent(XEvent* e, IntPtr window);

    [LibraryImport(Library)]
    internal static partial int XTranslateCoordinates(IntPtr display, IntPtr source, IntPtr destination, int x, int y, out int destinationX, out int destinationY, out IntPtr child);

    [LibraryImport(Library)]
    internal static partial int XQueryPointer(IntPtr display, IntPtr window, out IntPtr root, out IntPtr child, out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);

    [LibraryImport(Library)]
    internal static partial int XQueryTree(IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent, out IntPtr* children, out uint count);

    [LibraryImport(Library)]
    internal static partial int XGetWindowAttributes(IntPtr display, IntPtr window, XWindowAttributes* attributes);

    [LibraryImport(Library)]
    internal static partial int XGrabPointer(IntPtr display, IntPtr window, int ownerEvents, uint eventMask, int pointerMode, int keyboardMode, IntPtr confineTo, IntPtr cursor, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XUngrabPointer(IntPtr display, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XChangeActivePointerGrab(IntPtr display, uint eventMask, IntPtr cursor, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XGrabKeyboard(IntPtr display, IntPtr window, int ownerEvents, int pointerMode, int keyboardMode, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XUngrabKeyboard(IntPtr display, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XSetInputFocus(IntPtr display, IntPtr window, int revertTo, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XGetInputFocus(IntPtr display, out IntPtr window, out int revertTo);

    [LibraryImport(Library)]
    internal static partial int XDefineCursor(IntPtr display, IntPtr window, IntPtr cursor);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateFontCursor(IntPtr display, uint shape);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreatePixmapCursor(IntPtr display, IntPtr source, IntPtr mask, XColor* foreground, XColor* background, uint x, uint y);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreatePixmap(IntPtr display, IntPtr drawable, uint width, uint height, uint depth);

    [LibraryImport(Library)]
    internal static partial int XFreePixmap(IntPtr display, IntPtr pixmap);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateImage(IntPtr display, IntPtr visual, uint depth, int format, int offset, byte* data, uint width, uint height, int bitmapPad, int bytesPerLine);

    [LibraryImport(Library)]
    internal static partial int XPutImage(IntPtr display, IntPtr drawable, IntPtr gc, IntPtr image, int sourceX, int sourceY, int x, int y, uint width, uint height);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateGC(IntPtr display, IntPtr drawable, ulong valueMask, void* values);

    [LibraryImport(Library)]
    internal static partial int XFreeGC(IntPtr display, IntPtr gc);

    [LibraryImport(Library)]
    internal static partial int XSetForeground(IntPtr display, IntPtr gc, ulong pixel);

    [LibraryImport(Library)]
    internal static partial int XFillRectangle(IntPtr display, IntPtr drawable, IntPtr gc, int x, int y, uint width, uint height);

    [LibraryImport(Library)]
    internal static partial IntPtr XGetSelectionOwner(IntPtr display, IntPtr selection);

    [LibraryImport(Library)]
    internal static partial int XSetSelectionOwner(IntPtr display, IntPtr selection, IntPtr owner, IntPtr time);

    [LibraryImport(Library)]
    internal static partial int XConvertSelection(IntPtr display, IntPtr selection, IntPtr target, IntPtr property, IntPtr requestor, IntPtr time);

    [LibraryImport(Library)]
    internal static partial IntPtr XResourceManagerString(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XMatchVisualInfo(IntPtr display, int screen, int depth, int visualClass, XVisualInfo* info);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateColormap(IntPtr display, IntPtr window, IntPtr visual, int alloc);

    [LibraryImport(Library)]
    internal static partial int XFreeColormap(IntPtr display, IntPtr colormap);

    [LibraryImport(Library)]
    internal static partial int XQueryExtension(IntPtr display, byte* name, out int majorOpcode, out int firstEvent, out int firstError);

    [LibraryImport(Library)]
    internal static partial int XGetEventData(IntPtr display, XGenericEventCookie* cookie);

    [LibraryImport(Library)]
    internal static partial void XFreeEventData(IntPtr display, XGenericEventCookie* cookie);

    [LibraryImport(Library)]
    internal static partial IntPtr XSetErrorHandler(delegate* unmanaged<IntPtr, XErrorEvent*, int> handler);

    [LibraryImport(Library)]
    internal static partial int XGetErrorText(IntPtr display, int code, byte* buffer, int length);

    [LibraryImport(Library)]
    internal static partial IntPtr XMaxRequestSize(IntPtr display);

    [LibraryImport(Library)]
    internal static partial IntPtr XExtendedMaxRequestSize(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int XBell(IntPtr display, int percent);

    // Keyboard.
    [LibraryImport(Library)]
    internal static partial IntPtr XkbKeycodeToKeysym(IntPtr display, byte keycode, int group, int level);

    [LibraryImport(Library)]
    internal static partial int XkbSetDetectableAutoRepeat(IntPtr display, int detectable, out int supported);

    [LibraryImport(Library)]
    internal static partial int XLookupString(XKeyEvent* e, byte* buffer, int length, out IntPtr keysym, void* status);

    [LibraryImport(Library)]
    internal static partial byte XKeysymToKeycode(IntPtr display, IntPtr keysym);

    [LibraryImport(Library)]
    internal static partial int XRefreshKeyboardMapping(XEvent* e);

    // Input methods (XIM).
    [LibraryImport(Library)]
    internal static partial int XSupportsLocale();

    [LibraryImport(Library)]
    internal static partial IntPtr XSetLocaleModifiers(byte* modifiers);

    [LibraryImport(Library)]
    internal static partial IntPtr XOpenIM(IntPtr display, IntPtr database, IntPtr resourceName, IntPtr resourceClass);

    [LibraryImport(Library)]
    internal static partial int XCloseIM(IntPtr im);

    [LibraryImport(Library, EntryPoint = "XGetIMValues")]
    internal static partial IntPtr XGetIMValues(IntPtr im, byte* name1, void* value1, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XSetIMValues")]
    internal static partial IntPtr XSetIMValues(IntPtr im, byte* name1, void* value1, IntPtr end);

    // XCreateIC is variadic: the argument lists the backend passes are declared as fixed signatures (on LP64 Linux
    // pointer-sized variadic arguments are passed as named ones).
    [LibraryImport(Library, EntryPoint = "XCreateIC")]
    internal static partial IntPtr XCreateIC(IntPtr im, byte* name1, IntPtr value1, byte* name2, IntPtr value2, byte* name3, IntPtr value3, byte* name4, IntPtr value4, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XCreateIC")]
    internal static partial IntPtr XCreateIC(IntPtr im, byte* name1, IntPtr value1, byte* name2, IntPtr value2, byte* name3, IntPtr value3, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XSetICValues")]
    internal static partial IntPtr XSetICValues(IntPtr ic, byte* name1, IntPtr value1, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XVaCreateNestedList")]
    internal static partial IntPtr XVaCreateNestedList(int unused, byte* name1, IntPtr value1, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XVaCreateNestedList")]
    internal static partial IntPtr XVaCreateNestedList(int unused, byte* name1, IntPtr value1, byte* name2, IntPtr value2, IntPtr end);

    [LibraryImport(Library, EntryPoint = "XVaCreateNestedList")]
    internal static partial IntPtr XVaCreateNestedList(int unused, byte* name1, IntPtr value1, byte* name2, IntPtr value2, byte* name3, IntPtr value3, byte* name4, IntPtr value4, IntPtr end);

    [LibraryImport(Library)]
    internal static partial IntPtr XCreateFontSet(IntPtr display, byte* baseFontNameList, out IntPtr missingCharsetList, out int missingCharsetCount, out IntPtr defString);

    [LibraryImport(Library)]
    internal static partial void XFreeFontSet(IntPtr display, IntPtr fontSet);

    [LibraryImport(Library)]
    internal static partial void XFreeStringList(IntPtr list);

    [LibraryImport(Library)]
    internal static partial void XDestroyIC(IntPtr ic);

    [LibraryImport(Library)]
    internal static partial void XSetICFocus(IntPtr ic);

    [LibraryImport(Library)]
    internal static partial void XUnsetICFocus(IntPtr ic);

    [LibraryImport(Library)]
    internal static partial IntPtr Xutf8ResetIC(IntPtr ic);

    [LibraryImport(Library)]
    internal static partial int Xutf8LookupString(IntPtr ic, XKeyEvent* e, byte* buffer, int length, out IntPtr keysym, out int status);

    [LibraryImport(Library)]
    internal static partial int XRegisterIMInstantiateCallback(IntPtr display, IntPtr database, IntPtr resourceName, IntPtr resourceClass, delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback, IntPtr clientData);

    [LibraryImport(Library)]
    internal static partial int XUnregisterIMInstantiateCallback(IntPtr display, IntPtr database, IntPtr resourceName, IntPtr resourceClass, delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback, IntPtr clientData);

    /// <summary>Gets the name of an atom (null for None or an unknown atom).</summary>
    internal static string? AtomName(IntPtr display, IntPtr atom)
    {
        if (atom == IntPtr.Zero)
        {
            return null;
        }

        IntPtr name = XGetAtomName(display, atom);
        if (name == IntPtr.Zero)
        {
            return null;
        }

        string? result = Marshal.PtrToStringUTF8(name);
        XFree((void*)name);
        return result;
    }
}

/// <summary>An X event (the C union <c>XEvent</c>, 24 longs).</summary>
[StructLayout(LayoutKind.Explicit, Size = 192)]
internal unsafe struct XEvent
{
    [FieldOffset(0)]
    public int Type;
    [FieldOffset(0)]
    public XAnyEvent Any;
    [FieldOffset(0)]
    public XKeyEvent Key;
    [FieldOffset(0)]
    public XButtonEvent Button;
    [FieldOffset(0)]
    public XMotionEvent Motion;
    [FieldOffset(0)]
    public XCrossingEvent Crossing;
    [FieldOffset(0)]
    public XFocusChangeEvent Focus;
    [FieldOffset(0)]
    public XExposeEvent Expose;
    [FieldOffset(0)]
    public XConfigureEvent Configure;
    [FieldOffset(0)]
    public XMapEvent Map;
    [FieldOffset(0)]
    public XPropertyEvent Property;
    [FieldOffset(0)]
    public XClientMessageEvent ClientMessage;
    [FieldOffset(0)]
    public XSelectionRequestEvent SelectionRequest;
    [FieldOffset(0)]
    public XSelectionEvent Selection;
    [FieldOffset(0)]
    public XSelectionClearEvent SelectionClear;
    [FieldOffset(0)]
    public XGenericEventCookie Cookie;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XAnyEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XKeyEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Root;
    public IntPtr Subwindow;
    public IntPtr Time;
    public int X;
    public int Y;
    public int XRoot;
    public int YRoot;
    public uint State;
    public uint Keycode;
    public int SameScreen;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XButtonEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Root;
    public IntPtr Subwindow;
    public IntPtr Time;
    public int X;
    public int Y;
    public int XRoot;
    public int YRoot;
    public uint State;
    public uint Button;
    public int SameScreen;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XMotionEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Root;
    public IntPtr Subwindow;
    public IntPtr Time;
    public int X;
    public int Y;
    public int XRoot;
    public int YRoot;
    public uint State;
    public byte IsHint;
    public int SameScreen;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XCrossingEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Root;
    public IntPtr Subwindow;
    public IntPtr Time;
    public int X;
    public int Y;
    public int XRoot;
    public int YRoot;
    public int Mode;
    public int Detail;
    public int SameScreen;
    public int Focus;
    public uint State;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XFocusChangeEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public int Mode;
    public int Detail;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XExposeEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int Count;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XConfigureEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Event;
    public IntPtr Window;
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int BorderWidth;
    public IntPtr Above;
    public int OverrideRedirect;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XMapEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Event;
    public IntPtr Window;
    public int OverrideRedirect;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XPropertyEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Atom;
    public IntPtr Time;
    public int State;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XClientMessageEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr MessageType;
    public int Format;
    public fixed long Data[5];
}

[StructLayout(LayoutKind.Sequential)]
internal struct XSelectionRequestEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Owner;
    public IntPtr Requestor;
    public IntPtr Selection;
    public IntPtr Target;
    public IntPtr Property;
    public IntPtr Time;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XSelectionEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Requestor;
    public IntPtr Selection;
    public IntPtr Target;
    public IntPtr Property;
    public IntPtr Time;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XSelectionClearEvent
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public IntPtr Window;
    public IntPtr Selection;
    public IntPtr Time;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XGenericEventCookie
{
    public int Type;
    public ulong Serial;
    public int SendEvent;
    public IntPtr Display;
    public int Extension;
    public int EvType;
    public uint Cookie;
    public void* Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XErrorEvent
{
    public int Type;
    public IntPtr Display;
    public IntPtr ResourceId;
    public ulong Serial;
    public byte ErrorCode;
    public byte RequestCode;
    public byte MinorCode;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XSetWindowAttributes
{
    public IntPtr BackgroundPixmap;
    public ulong BackgroundPixel;
    public IntPtr BorderPixmap;
    public ulong BorderPixel;
    public int BitGravity;
    public int WinGravity;
    public int BackingStore;
    public ulong BackingPlanes;
    public ulong BackingPixel;
    public int SaveUnder;
    public long EventMask;
    public long DoNotPropagateMask;
    public int OverrideRedirect;
    public IntPtr Colormap;
    public IntPtr Cursor;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XWindowAttributes
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int BorderWidth;
    public int Depth;
    public IntPtr Visual;
    public IntPtr Root;
    public int Class;
    public int BitGravity;
    public int WinGravity;
    public int BackingStore;
    public ulong BackingPlanes;
    public ulong BackingPixel;
    public int SaveUnder;
    public IntPtr Colormap;
    public int MapInstalled;
    public int MapState;
    public long AllEventMasks;
    public long YourEventMask;
    public long DoNotPropagateMask;
    public int OverrideRedirect;
    public IntPtr Screen;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XSizeHints
{
    public long Flags;
    public int X;
    public int Y;
    public int Width;
    public int Height;
    public int MinWidth;
    public int MinHeight;
    public int MaxWidth;
    public int MaxHeight;
    public int WidthInc;
    public int HeightInc;
    public int MinAspectX;
    public int MinAspectY;
    public int MaxAspectX;
    public int MaxAspectY;
    public int BaseWidth;
    public int BaseHeight;
    public int WinGravity;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XWMHints
{
    public long Flags;
    public int Input;
    public int InitialState;
    public IntPtr IconPixmap;
    public IntPtr IconWindow;
    public int IconX;
    public int IconY;
    public IntPtr IconMask;
    public IntPtr WindowGroup;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XClassHint
{
    public byte* ResName;
    public byte* ResClass;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XVisualInfo
{
    public IntPtr Visual;
    public IntPtr VisualId;
    public int Screen;
    public int Depth;
    public int Class;
    public ulong RedMask;
    public ulong GreenMask;
    public ulong BlueMask;
    public int ColormapSize;
    public int BitsPerRgb;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XColor
{
    public ulong Pixel;
    public ushort Red;
    public ushort Green;
    public ushort Blue;
    public byte Flags;
    public byte Pad;
}

/// <summary>The head of Xlib's <c>XImage</c> (the fields the backend reads or clears).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XImage
{
    public int Width;
    public int Height;
    public int XOffset;
    public int Format;
    public byte* Data;
    public int ByteOrder;
    public int BitmapUnit;
    public int BitmapBitOrder;
    public int BitmapPad;
    public int Depth;
    public int BytesPerLine;
    public int BitsPerPixel;
    public ulong RedMask;
    public ulong GreenMask;
    public ulong BlueMask;
    public IntPtr ObData;
}

/// <summary>An XIM callback (<c>XIMCallback</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIMCallback
{
    public IntPtr ClientData;
    public void* Callback;
}

/// <summary>XIM's <c>XIMPreeditDrawCallbackStruct</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIMPreeditDrawCallbackStruct
{
    public int Caret;
    public int ChgFirst;
    public int ChgLength;
    public XIMText* Text;
}

/// <summary>XIM's <c>XIMText</c> (the string is multibyte in the locale's encoding, or wide).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIMText
{
    public ushort Length;
    public ulong* Feedback;
    public int EncodingIsWChar;
    public byte* String;
}

/// <summary>XIM's <c>XIMPreeditCaretCallbackStruct</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XIMPreeditCaretCallbackStruct
{
    public int Position;
    public int Direction;
    public int Style;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XPoint
{
    public short X;
    public short Y;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XIMStyles
{
    public ushort CountStyles;
    public long* SupportedStyles;
}
