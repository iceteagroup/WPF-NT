// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// A connection to the X server and the windows it serves: one per dispatcher thread (Xlib is made thread-safe with
/// <c>XInitThreads</c>, but each thread reads its own events). It knows the extensions the server has (MIT-SHM,
/// XInput 2, RandR, XKB), the window manager's EWMH support, and wakes its thread's loop with an eventfd.
/// </summary>
internal sealed unsafe class X11Connection : IDisposable
{
    private static int s_errorHandlerInstalled;

    [ThreadStatic]
    private static int s_lastError;

    private readonly Dictionary<IntPtr, X11Window> _windows = new();
    private readonly int _wakeFd;
    private readonly Dictionary<int, List<ScrollValuator>> _scrollValuators = new();
    private HashSet<IntPtr>? _wmSupported;
    private IntPtr _wmCheckWindow;
    private bool _applicationActive;

    private X11Connection(X11Platform platform, IntPtr display, bool watchesDesktop)
    {
        Platform = platform;
        Display = display;
        Thread = Thread.CurrentThread;
        ScreenNumber = Xlib.XDefaultScreen(display);
        Root = Xlib.XRootWindow(display, ScreenNumber);
        Visual = Xlib.XDefaultVisual(display, ScreenNumber);
        Depth = Xlib.XDefaultDepth(display, ScreenNumber);
        Colormap = Xlib.XDefaultColormap(display, ScreenNumber);
        Atoms = new X11Atoms(display);
        Fd = Xlib.XConnectionNumber(display);
        _wakeFd = LibC.eventfd(0, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK);
        WatchesDesktop = watchesDesktop;

        // Key repeats come as presses only (no release in between), so they can be told from new presses.
        Xlib.XkbSetDetectableAutoRepeat(display, 1, out _);
        QueryExtensions();
        if (watchesDesktop)
        {
            // Work area and resource database changes, XSETTINGS managers coming and going, monitor changes.
            Xlib.XSelectInput(display, Root, Xlib.PropertyChangeMask | Xlib.StructureNotifyMask);
            if (RandrEventBase >= 0)
            {
                XRandR.XRRSelectInput(display, Root, XRandR.RRScreenChangeNotifyMask | XRandR.RRCrtcChangeNotifyMask | XRandR.RROutputChangeNotifyMask);
            }
        }

        InputMethod = X11InputMethod.Open(this);
    }

    internal X11Platform Platform { get; }

    internal IntPtr Display { get; private set; }

    internal Thread Thread { get; }

    internal int ScreenNumber { get; }

    internal IntPtr Root { get; }

    internal IntPtr Visual { get; }

    internal int Depth { get; }

    internal IntPtr Colormap { get; }

    internal X11Atoms Atoms { get; }

    internal int Fd { get; }

    /// <summary>Gets whether this connection watches the desktop (screens, settings): the first one.</summary>
    internal bool WatchesDesktop { get; }

    /// <summary>Gets whether MIT-SHM can be used (a local server that attached a test segment).</summary>
    internal bool HasShm { get; private set; }

    /// <summary>Gets the XInput opcode when XInput 2.1 or later is available (smooth scrolling), else -1.</summary>
    internal int XiOpcode { get; private set; } = -1;

    /// <summary>Gets the RandR event base, or -1.</summary>
    internal int RandrEventBase { get; private set; } = -1;

    /// <summary>Gets the input method, or null when none could be opened.</summary>
    internal X11InputMethod? InputMethod { get; private set; }

    /// <summary>Gets the server time of the latest user input (for <c>_NET_WM_USER_TIME</c> and selections).</summary>
    internal IntPtr LastUserTime { get; set; }

    /// <summary>Gets the server time of the latest event that had one.</summary>
    internal IntPtr LastEventTime { get; set; }

    internal IEnumerable<X11Window> Windows => _windows.Values;

    /// <summary>
    /// Creates the connection of the calling dispatcher thread: the platform's display for the first one (which
    /// watches the desktop), a display of its own for the others; null when the display cannot be opened.
    /// </summary>
    internal static X11Connection? Create(X11Platform platform, IntPtr display)
    {
        bool first = display != IntPtr.Zero;
        if (!first)
        {
            display = Xlib.XOpenDisplay(null);
        }

        return display == IntPtr.Zero ? null : new X11Connection(platform, display, first);
    }

    /// <summary>Makes X protocol errors non-fatal (Xlib's default handler exits the process): they are traced.</summary>
    internal static void InstallErrorHandler()
    {
        if (Interlocked.Exchange(ref s_errorHandlerInstalled, 1) == 0)
        {
            Xlib.XSetErrorHandler(&OnError);
        }
    }

    /// <summary>Clears and returns the last X error of the calling thread (after an <c>XSync</c>).</summary>
    internal static int TakeLastError()
    {
        int error = s_lastError;
        s_lastError = 0;
        return error;
    }

    [UnmanagedCallersOnly]
    private static int OnError(IntPtr display, XErrorEvent* error)
    {
        s_lastError = error->ErrorCode;
        if (X11Platform.Trace)
        {
            byte* text = stackalloc byte[256];
            Xlib.XGetErrorText(display, error->ErrorCode, text, 256);
            Console.Error.WriteLine($"WPF NT (X11): X error {Marshal.PtrToStringUTF8((IntPtr)text)} (request {error->RequestCode}.{error->MinorCode}, resource 0x{error->ResourceId:x})");
        }

        return 0;
    }

    internal void Register(X11Window window) => _windows[window.XWindow] = window;

    internal void Unregister(X11Window window) => _windows.Remove(window.XWindow);

    internal X11Window? Find(IntPtr window) => window != IntPtr.Zero && _windows.TryGetValue(window, out X11Window? found) ? found : null;

    /// <summary>Wakes the thread's loop (any thread).</summary>
    internal void Wake()
    {
        ulong one = 1;
        LibC.write(_wakeFd, &one, 8);
    }

    /// <summary>Gets whether events are waiting (reads what the server sent without blocking).</summary>
    internal bool HasEvents() => Display != IntPtr.Zero && Xlib.XPending(Display) > 0;

    /// <summary>Waits for an event from the server or a wake-up.</summary>
    internal void Wait(int millisecondsTimeout)
    {
        if (Display == IntPtr.Zero)
        {
            Thread.Sleep(Math.Max(0, Math.Min(millisecondsTimeout < 0 ? 100 : millisecondsTimeout, 100)));
            return;
        }

        Xlib.XFlush(Display);
        if (Xlib.XEventsQueued(Display, 0 /* QueuedAlready */) > 0)
        {
            return;
        }

        PollFd* fds = stackalloc PollFd[2];
        fds[0] = new PollFd { Fd = Fd, Events = LibC.POLLIN };
        fds[1] = new PollFd { Fd = _wakeFd, Events = LibC.POLLIN };
        LibC.poll(fds, 2, millisecondsTimeout);
        if ((fds[1].Revents & LibC.POLLIN) != 0)
        {
            ulong value;
            LibC.read(_wakeFd, &value, 8);
        }
    }

    /// <summary>Handles the waiting events (up to a budget), then shows pending frames.</summary>
    internal void DispatchEvents()
    {
        int budget = 512;
        XEvent e;
        while (budget-- > 0 && Display != IntPtr.Zero && Xlib.XPending(Display) > 0)
        {
            Xlib.XNextEvent(Display, &e);
            Dispatch(&e);
        }

        foreach (X11Window window in new List<X11Window>(_windows.Values))
        {
            window.PresentPendingFrame();
        }

        UpdateApplicationActivation();
        if (Display != IntPtr.Zero)
        {
            Xlib.XFlush(Display);
        }
    }

    /// <summary>Gets whether a window of this connection has a frame to show.</summary>
    internal bool HasPendingFrames()
    {
        foreach (X11Window window in _windows.Values)
        {
            if (window.HasPendingFrame)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Handles one event (the loop, and nested loops such as a drag).</summary>
    internal void Dispatch(XEvent* e)
    {
        // The input method sees key events (and its own client messages) first.
        if (Xlib.XFilterEvent(e, IntPtr.Zero) != 0)
        {
            return;
        }

        switch (e->Type)
        {
            case Xlib.GenericEvent:
                DispatchGeneric(e);
                return;

            case Xlib.KeyPress:
            case Xlib.KeyRelease:
            case Xlib.ButtonPress:
            case Xlib.ButtonRelease:
            case Xlib.MotionNotify:
                LastEventTime = e->Key.Time;
                if (e->Type != Xlib.MotionNotify)
                {
                    LastUserTime = e->Key.Time;
                }

                break;

            case Xlib.MappingNotify:
                Xlib.XRefreshKeyboardMapping(e);
                return;

            case Xlib.PropertyNotify when e->Any.Window == Root || e->Any.Window == Platform.XSettingsOwner:
                LastEventTime = e->Property.Time;
                OnDesktopProperty(e->Property.Atom);
                return;

            case Xlib.ClientMessage when e->Any.Window == Root:
                // A new XSETTINGS manager announces itself with MANAGER on the root window.
                if (e->ClientMessage.MessageType == Atoms["MANAGER"])
                {
                    Platform.ReloadSettings(this);
                }

                return;

            case Xlib.DestroyNotify when e->Any.Window == Platform.XSettingsOwner:
                Platform.ReloadSettings(this);
                return;
        }

        if (RandrEventBase >= 0 && (e->Type == RandrEventBase + XRandR.RRScreenChangeNotify || e->Type == RandrEventBase + XRandR.RRNotify))
        {
            XRandR.XRRUpdateConfiguration(e);
            Platform.InvalidateScreens();
            return;
        }

        Find(e->Any.Window)?.HandleEvent(e);
    }

    private void DispatchGeneric(XEvent* e)
    {
        XGenericEventCookie* cookie = &e->Cookie;
        if (cookie->Extension != XiOpcode || Xlib.XGetEventData(Display, cookie) == 0)
        {
            return;
        }

        try
        {
            switch (cookie->EvType)
            {
                case XInput2.XI_HierarchyChanged:
                case XInput2.XI_DeviceChanged:
                    QueryScrollValuators();
                    break;

                case XInput2.XI_Enter:
                case XInput2.XI_Leave:
                {
                    var crossing = (XIEnterEvent*)cookie->Data;
                    LastEventTime = crossing->Time;
                    if (cookie->EvType == XInput2.XI_Enter)
                    {
                        // The valuators moved while the pointer was elsewhere: their current values are the base.
                        QueryScrollValuators();
                    }

                    Find(crossing->Event)?.HandleXiCrossing(crossing, cookie->EvType == XInput2.XI_Enter);
                    break;
                }

                default:
                {
                    var device = (XIDeviceEvent*)cookie->Data;
                    LastEventTime = device->Time;
                    if (cookie->EvType is XInput2.XI_ButtonPress or XInput2.XI_ButtonRelease)
                    {
                        LastUserTime = device->Time;
                    }

                    Find(device->Event)?.HandleXiDevice(device, cookie->EvType);
                    break;
                }
            }
        }
        finally
        {
            Xlib.XFreeEventData(Display, cookie);
        }
    }

    private void OnDesktopProperty(IntPtr atom)
    {
        if (atom == Atoms["_NET_WORKAREA"] || atom == Atoms["_GTK_WORKAREAS_D0"] || atom == Atoms["_GTK_WORKAREAS_D1"] || atom == Atoms["_GTK_WORKAREAS_D2"] || atom == Atoms["_GTK_WORKAREAS_D3"])
        {
            Platform.InvalidateScreens();
        }
        else if (atom == Atoms["RESOURCE_MANAGER"] || atom == Atoms["_XSETTINGS_SETTINGS"])
        {
            Platform.ReloadSettings(this);
        }
        else if (atom == Atoms["_NET_SUPPORTED"] || atom == Atoms["_NET_SUPPORTING_WM_CHECK"])
        {
            _wmSupported = null;
        }
    }

    // Application activation (WM_ACTIVATEAPP): whether any window of the connection has the focus, decided after an
    // event batch so focus moving between the application's windows does not deactivate it.
    private void UpdateApplicationActivation()
    {
        bool active = false;
        foreach (X11Window window in _windows.Values)
        {
            active |= window.IsActive;
        }

        if (active != _applicationActive)
        {
            _applicationActive = active;
            PlatformServices.RaiseApplicationActivationChanged(active);
        }
    }

    /// <summary>Gets whether the window manager announces an EWMH feature (<c>_NET_SUPPORTED</c>).</summary>
    internal bool WmSupports(string atom)
    {
        if (_wmSupported is null)
        {
            var supported = new HashSet<IntPtr>();
            _wmCheckWindow = IntPtr.Zero;
            if (GetWindowProperty(Root, Atoms["_NET_SUPPORTING_WM_CHECK"], Xlib.XA_WINDOW) is { Length: >= 1 } check && check[0] != 0)
            {
                _wmCheckWindow = (IntPtr)check[0];
                foreach (long value in GetWindowProperty(Root, Atoms["_NET_SUPPORTED"], Xlib.XA_ATOM) ?? [])
                {
                    supported.Add((IntPtr)value);
                }
            }

            _wmSupported = supported;
        }

        return _wmSupported.Contains(Atoms[atom]);
    }

    /// <summary>Gets whether an EWMH window manager runs.</summary>
    internal bool HasWindowManager
    {
        get
        {
            WmSupports("_NET_WM_STATE");
            return _wmCheckWindow != IntPtr.Zero;
        }
    }

    /// <summary>Reads a 32-bit property (atoms, windows, cardinals) as longs; null when absent.</summary>
    internal long[]? GetWindowProperty(IntPtr window, IntPtr property, IntPtr type, long maxItems = 4096)
    {
        if (Xlib.XGetWindowProperty(Display, window, property, 0, maxItems, 0, type, out IntPtr actualType, out int format, out ulong items, out _, out byte* data) != 0)
        {
            return null;
        }

        try
        {
            if (data == null || format != 32 || actualType == IntPtr.Zero)
            {
                return null;
            }

            var result = new long[(int)items];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = ((long*)data)[i];
            }

            return result;
        }
        finally
        {
            if (data != null)
            {
                Xlib.XFree(data);
            }
        }
    }

    /// <summary>Reads an 8-bit property; null when absent.</summary>
    internal byte[]? GetBytesProperty(IntPtr window, IntPtr property, IntPtr type)
    {
        if (Xlib.XGetWindowProperty(Display, window, property, 0, 1 << 24, 0, type, out IntPtr actualType, out int format, out ulong items, out _, out byte* data) != 0)
        {
            return null;
        }

        try
        {
            return data == null || format != 8 || actualType == IntPtr.Zero ? null : new ReadOnlySpan<byte>(data, (int)items).ToArray();
        }
        finally
        {
            if (data != null)
            {
                Xlib.XFree(data);
            }
        }
    }

    /// <summary>Sets a 32-bit property.</summary>
    internal void SetProperty(IntPtr window, string property, IntPtr type, ReadOnlySpan<long> values)
    {
        fixed (long* data = values)
        {
            Xlib.XChangeProperty(Display, window, Atoms[property], type, 32, Xlib.PropModeReplace, data, values.Length);
        }
    }

    /// <summary>Sets an 8-bit (UTF-8 string) property.</summary>
    internal void SetProperty(IntPtr window, string property, IntPtr type, string value)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value);
        fixed (byte* data = bytes)
        {
            Xlib.XChangeProperty(Display, window, Atoms[property], type, 8, Xlib.PropModeReplace, data, bytes.Length);
        }
    }

    /// <summary>Sends a 32-bit client message.</summary>
    internal void SendClientMessage(IntPtr destination, IntPtr window, IntPtr type, long d0, long d1 = 0, long d2 = 0, long d3 = 0, long d4 = 0, long mask = 0)
    {
        XEvent e = default;
        e.ClientMessage.Type = Xlib.ClientMessage;
        e.ClientMessage.Window = window;
        e.ClientMessage.MessageType = type;
        e.ClientMessage.Format = 32;
        e.ClientMessage.Data[0] = d0;
        e.ClientMessage.Data[1] = d1;
        e.ClientMessage.Data[2] = d2;
        e.ClientMessage.Data[3] = d3;
        e.ClientMessage.Data[4] = d4;
        Xlib.XSendEvent(Display, destination, 0, mask, &e);
    }

    /// <summary>Sends a message to the window manager (on the root window, as EWMH asks).</summary>
    internal void SendToWindowManager(IntPtr window, string type, long d0, long d1 = 0, long d2 = 0, long d3 = 0, long d4 = 0) =>
        SendClientMessage(Root, window, Atoms[type], d0, d1, d2, d3, d4, Xlib.SubstructureNotifyMask | Xlib.SubstructureRedirectMask);

    // XInput 2: smooth scrolling (2.1). Scroll valuators of each pointer device: their number, axis and increment.
    private void QueryExtensions()
    {
        byte* name = stackalloc byte[32];
        if (XShmAvailable())
        {
            HasShm = true;
        }

        if (QueryExtension("XInputExtension"u8, name, out int opcode) && Environment.GetEnvironmentVariable("WPFNT_X11_XI2") is not "0")
        {
            try
            {
                int major = 2, minor = 2;
                if (XInput2.XIQueryVersion(Display, ref major, ref minor) == 0 && (major > 2 || (major == 2 && minor >= 1)))
                {
                    XiOpcode = opcode;
                    QueryScrollValuators();

                    // Device changes (a mouse plugged in) refresh the scroll valuators.
                    byte* mask = stackalloc byte[4];
                    new Span<byte>(mask, 4).Clear();
                    SetMaskBit(mask, XInput2.XI_HierarchyChanged);
                    SetMaskBit(mask, XInput2.XI_DeviceChanged);
                    var eventMask = new XIEventMask { DeviceId = XInput2.XIAllDevices, MaskLength = 4, Mask = mask };
                    XInput2.XISelectEvents(Display, Root, &eventMask, 1);
                }
            }
            catch (DllNotFoundException)
            {
                XiOpcode = -1;
            }
        }

        try
        {
            if (XRandR.XRRQueryExtension(Display, out int eventBase, out _) != 0)
            {
                RandrEventBase = eventBase;
            }
        }
        catch (DllNotFoundException)
        {
            RandrEventBase = -1;
        }
    }

    private bool QueryExtension(ReadOnlySpan<byte> extension, byte* buffer, out int opcode)
    {
        extension.CopyTo(new Span<byte>(buffer, 31));
        buffer[extension.Length] = 0;
        return Xlib.XQueryExtension(Display, buffer, out opcode, out _, out _) != 0;
    }

    // MIT-SHM works when the server shares the machine's System V shared memory: attach a small segment and sync.
    private bool XShmAvailable()
    {
        if (Environment.GetEnvironmentVariable("WPFNT_X11_SHM") is "0")
        {
            return false;
        }

        try
        {
            if (XShm.XShmQueryExtension(Display) == 0)
            {
                return false;
            }
        }
        catch (DllNotFoundException)
        {
            return false;
        }

        int id = LibC.shmget(LibC.IPC_PRIVATE, 4096, LibC.IPC_CREAT | 0x180);
        if (id < 0)
        {
            return false;
        }

        void* address = LibC.shmat(id, null, 0);
        LibC.shmctl(id, LibC.IPC_RMID, null);
        if (address == (void*)-1)
        {
            return false;
        }

        var info = new XShmSegmentInfo { ShmId = id, ShmAddr = (byte*)address };
        Xlib.XSync(Display, 0);
        TakeLastError();
        bool ok = XShm.XShmAttach(Display, &info) != 0;
        Xlib.XSync(Display, 0);
        ok &= TakeLastError() == 0;
        if (ok)
        {
            XShm.XShmDetach(Display, &info);
            Xlib.XSync(Display, 0);
        }

        LibC.shmdt(address);
        return ok;
    }

    /// <summary>Stops using MIT-SHM (the server refused a segment).</summary>
    internal void DisableShm() => HasShm = false;

    internal static void SetMaskBit(byte* mask, int bit) => mask[bit >> 3] |= (byte)(1 << (bit & 7));

    private void QueryScrollValuators()
    {
        _scrollValuators.Clear();
        XIDeviceInfo* devices = XInput2.XIQueryDevice(Display, XInput2.XIAllDevices, out int count);
        if (devices == null)
        {
            return;
        }

        try
        {
            for (int i = 0; i < count; i++)
            {
                XIDeviceInfo* device = &devices[i];
                if (device->Use is not (XInput2.XISlavePointer or XInput2.XIMasterPointer))
                {
                    continue;
                }

                for (int c = 0; c < device->ClassCount; c++)
                {
                    XIAnyClassInfo* info = device->Classes[c];
                    if (info->Type == XInput2.XIScrollClass)
                    {
                        var scroll = (XIScrollClassInfo*)info;
                        if (!_scrollValuators.TryGetValue(device->DeviceId, out List<ScrollValuator>? list))
                        {
                            list = new List<ScrollValuator>();
                            _scrollValuators[device->DeviceId] = list;
                        }

                        var valuator = new ScrollValuator(scroll->Number, scroll->ScrollType == XInput2.XIScrollTypeVertical, scroll->Increment);
                        for (int v = 0; v < device->ClassCount; v++)
                        {
                            if (device->Classes[v]->Type == XInput2.XIValuatorClass && ((XIValuatorClassInfo*)device->Classes[v])->Number == scroll->Number)
                            {
                                valuator.Last = ((XIValuatorClassInfo*)device->Classes[v])->Value;
                            }
                        }

                        list.Add(valuator);
                    }
                }
            }
        }
        finally
        {
            XInput2.XIFreeDeviceInfo(devices);
        }
    }

    /// <summary>Gets whether a device scrolls smoothly (its wheel buttons are emulated from valuators).</summary>
    internal bool HasSmoothScrolling(int deviceId) => _scrollValuators.ContainsKey(deviceId);

    /// <summary>The smooth-scroll movement of an XInput 2 motion, in notches (positive up and right).</summary>
    internal bool ScrollDelta(XIDeviceEvent* e, out double deltaX, out double deltaY)
    {
        deltaX = deltaY = 0;
        if (!_scrollValuators.TryGetValue(e->SourceId, out List<ScrollValuator>? valuators))
        {
            return false;
        }

        bool scrolled = false;
        foreach (ScrollValuator valuator in valuators)
        {
            if (valuator.Number >= e->ValuatorsMaskLength * 8 || (e->ValuatorsMask[valuator.Number >> 3] & (1 << (valuator.Number & 7))) == 0)
            {
                continue;
            }

            // Values are packed: one per set bit, in order.
            int index = 0;
            for (int bit = 0; bit < valuator.Number; bit++)
            {
                if ((e->ValuatorsMask[bit >> 3] & (1 << (bit & 7))) != 0)
                {
                    index++;
                }
            }

            double value = e->ValuatorValues[index];
            double notches = X11Input.ScrollNotches(valuator.Last, value, valuator.Increment, valuator.Vertical);
            valuator.Last = value;
            if (notches != 0)
            {
                scrolled = true;
                if (valuator.Vertical)
                {
                    deltaY += notches;
                }
                else
                {
                    deltaX += notches;
                }
            }
        }

        return scrolled;
    }

    public void Dispose()
    {
        if (Display == IntPtr.Zero)
        {
            return;
        }

        InputMethod?.Dispose();
        InputMethod = null;
        foreach (X11Window window in new List<X11Window>(_windows.Values))
        {
            window.Dispose();
        }

        if (!WatchesDesktop)
        {
            Xlib.XCloseDisplay(Display);
            Display = IntPtr.Zero;
        }

        LibC.close(_wakeFd);
    }

    private sealed class ScrollValuator(int number, bool vertical, double increment)
    {
        internal int Number { get; } = number;

        internal bool Vertical { get; } = vertical;

        internal double Increment { get; } = increment;

        internal double Last { get; set; } = double.NaN;
    }
}
