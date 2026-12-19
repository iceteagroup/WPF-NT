// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Interop;

/// <summary>
/// The pseudo Win32 handles of WPF NT outside Win32 (docs/COMPATIBILITY.md), shared by WPF NT and its Win32
/// compatibility layer (<c>WpfNt.Win32Compat</c>), so that a handle an application gets from WPF
/// (<c>WindowInteropHelper.Handle</c>) is the one the layer's <c>user32</c> functions take:
/// <list type="bullet">
/// <item><description>HWND: a platform window's <see cref="IPlatformWindow.Handle"/> (the X11 window id, SDL's window id,
/// the headless window's number), registered as a <see cref="Win32Window"/> while the window exists.</description></item>
/// <item><description>HMONITOR: the screen's index in <see cref="IScreens.All"/> plus one (the primary screen is 1), as WPF
/// NT's own <c>MonitorFromRect</c>.</description></item>
/// <item><description>HDC, HIMC: pseudo handles numbered per process (<see cref="CreateDeviceContext"/>,
/// <see cref="InputContextOf"/>) that remember their window; an input context also holds the window's input method
/// composition (<see cref="Win32InputContext"/>, <c>ImmGetCompositionString</c>).</description></item>
/// <item><description>HKL: Windows' form, the language id in both words (<see cref="KeyboardLayoutOf"/>).</description></item>
/// </list>
/// </summary>
public static class Win32Handles
{
    /// <summary>The pseudo handle of the desktop window (<c>GetDesktopWindow</c>), the parent of top-level windows.</summary>
    public static readonly IntPtr DesktopWindow = (IntPtr)0x10010;

    private const long DeviceContextBase = 0x0DC00000;
    private const long InputContextBase = 0x01C00000;

    private static readonly object s_lock = new();

    // Registration order; Activate moves a window to the end (WPF NT's z-order: the last is on top).
    private static readonly List<Win32Window> s_windows = new();
    private static readonly Dictionary<long, IntPtr> s_deviceContexts = new();
    private static readonly Dictionary<IntPtr, Win32InputContext> s_inputContexts = new(); // by window
    private static readonly Dictionary<IntPtr, Win32InputContext> s_contextHandles = new(); // by HIMC
    private static readonly Dictionary<IntPtr, IntPtr> s_associatedContexts = new(); // ImmAssociateContext: window -> HIMC
    private static long s_nextDeviceContext;
    private static long s_nextInputContext;
    private static IntPtr s_foreground;

    /// <summary>Raised after a window was registered or unregistered (tests, the compatibility layer's caches).</summary>
    public static event Action? WindowsChanged;

    /// <summary>
    /// Raised when a window of the process became the active (foreground) window, with its handle (the compatibility
    /// layer's <c>EVENT_SYSTEM_FOREGROUND</c> WinEvents); on the window's thread.
    /// </summary>
    public static event Action<IntPtr>? ForegroundChanged;

    /// <summary>Registers a window (replacing a registration with the same handle).</summary>
    public static void Register(Win32Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.Handle == IntPtr.Zero)
        {
            return;
        }

        lock (s_lock)
        {
            s_windows.RemoveAll(w => w.Handle == window.Handle);
            s_windows.Add(window);
        }

        WindowsChanged?.Invoke();
    }

    /// <summary>Unregisters a window (when its platform window is destroyed).</summary>
    public static void Unregister(Win32Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        lock (s_lock)
        {
            if (!s_windows.Remove(window))
            {
                return;
            }

            if (s_foreground == window.Handle)
            {
                s_foreground = IntPtr.Zero;
            }

            if (s_inputContexts.Remove(window.Handle, out Win32InputContext? context))
            {
                s_contextHandles.Remove(context.Handle);
            }

            s_associatedContexts.Remove(window.Handle);
        }

        WindowsChanged?.Invoke();
    }

    /// <summary>Returns the registered window with a handle, or null (not a window of this process, or destroyed).</summary>
    public static Win32Window? FromHwnd(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        lock (s_lock)
        {
            foreach (Win32Window window in s_windows)
            {
                if (window.Handle == hwnd)
                {
                    return window;
                }
            }
        }

        return null;
    }

    /// <summary>Gets the registered windows, bottom to top (the last activated or shown is last).</summary>
    public static Win32Window[] Windows
    {
        get
        {
            lock (s_lock)
            {
                return s_windows.ToArray();
            }
        }
    }

    /// <summary>Gets the active window of the process (<c>GetForegroundWindow</c>, <c>GetActiveWindow</c>), or zero.</summary>
    public static IntPtr ForegroundWindow
    {
        get
        {
            lock (s_lock)
            {
                return s_foreground;
            }
        }
    }

    /// <summary>Records that a window was activated (true) or deactivated (false); the active window goes on top.</summary>
    public static void NotifyActivated(Win32Window window, bool active)
    {
        ArgumentNullException.ThrowIfNull(window);
        bool changed = false;
        lock (s_lock)
        {
            if (active)
            {
                changed = s_foreground != window.Handle;
                s_foreground = window.Handle;
                if (s_windows.Remove(window))
                {
                    s_windows.Add(window);
                }
            }
            else if (s_foreground == window.Handle)
            {
                s_foreground = IntPtr.Zero;
            }
        }

        if (changed)
        {
            ForegroundChanged?.Invoke(window.Handle);
        }
    }

    /// <summary>Records that a window was shown: it goes on top, as a shown Win32 window does.</summary>
    public static void NotifyShown(Win32Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        lock (s_lock)
        {
            if (s_windows.Remove(window))
            {
                s_windows.Add(window);
            }
        }
    }

    // ---- Monitors -------------------------------------------------------------------------------------------------

    /// <summary>The monitor handle of a screen index (index + 1).</summary>
    public static IntPtr MonitorFromScreenIndex(int index) => index < 0 ? IntPtr.Zero : (IntPtr)(index + 1);

    /// <summary>The screen index of a monitor handle, or -1 when it names no screen of <paramref name="screens"/>.</summary>
    public static int ScreenIndexFromMonitor(IntPtr monitor, IReadOnlyList<Screen> screens)
    {
        long index = (long)monitor - 1;
        return index >= 0 && index < screens.Count ? (int)index : -1;
    }

    /// <summary>
    /// <c>MonitorFromRect</c>: the screen a rectangle (device pixels) overlaps most; when it overlaps none, the nearest
    /// (<paramref name="defaultTo"/> <c>MONITOR_DEFAULTTONEAREST</c> = 2), the primary (<c>MONITOR_DEFAULTTOPRIMARY</c> =
    /// 1) or none (<c>MONITOR_DEFAULTTONULL</c> = 0).
    /// </summary>
    public static IntPtr MonitorFromRect(IReadOnlyList<Screen> screens, int left, int top, int right, int bottom, int defaultTo = 2)
    {
        if (screens.Count == 0)
        {
            return IntPtr.Zero;
        }

        // An empty rectangle (MonitorFromPoint) is a point: it is "on" the screen that contains it.
        right = Math.Max(right, left + 1);
        bottom = Math.Max(bottom, top + 1);
        int best = -1;
        long bestArea = 0;
        for (int i = 0; i < screens.Count; i++)
        {
            PixelRect b = screens[i].Bounds;
            long w = Math.Min(right, b.Right) - Math.Max(left, b.X);
            long h = Math.Min(bottom, b.Bottom) - Math.Max(top, b.Y);
            long area = w > 0 && h > 0 ? w * h : 0;
            if (area > bestArea)
            {
                best = i;
                bestArea = area;
            }
        }

        if (best >= 0)
        {
            return MonitorFromScreenIndex(best);
        }

        switch (defaultTo)
        {
            case 0:
                return IntPtr.Zero;
            case 1:
                return MonitorFromScreenIndex(PrimaryIndex(screens));
        }

        double bestDistance = double.MaxValue;
        double cx = (left + right) / 2.0, cy = (top + bottom) / 2.0;
        for (int i = 0; i < screens.Count; i++)
        {
            PixelRect b = screens[i].Bounds;
            double dx = cx - Math.Clamp(cx, b.X, b.Right), dy = cy - Math.Clamp(cy, b.Y, b.Bottom);
            double distance = (dx * dx) + (dy * dy);
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return MonitorFromScreenIndex(best);
    }

    /// <summary>The index of the primary screen (the first, unless another says it is primary).</summary>
    public static int PrimaryIndex(IReadOnlyList<Screen> screens)
    {
        for (int i = 0; i < screens.Count; i++)
        {
            if (screens[i].IsPrimary)
            {
                return i;
            }
        }

        return 0;
    }

    // ---- Device contexts, input contexts, keyboard layouts --------------------------------------------------------

    /// <summary>A pseudo device context of a window (<c>GetDC</c>; zero: the screen's), until <see cref="ReleaseDeviceContext"/>.</summary>
    public static IntPtr CreateDeviceContext(IntPtr hwnd)
    {
        lock (s_lock)
        {
            long handle = DeviceContextBase + (++s_nextDeviceContext % 0x100000);
            s_deviceContexts[handle] = hwnd;
            return (IntPtr)handle;
        }
    }

    /// <summary>Gets whether a handle is a pseudo device context and the window it belongs to (zero: the screen).</summary>
    public static bool TryGetDeviceContext(IntPtr hdc, out IntPtr hwnd)
    {
        lock (s_lock)
        {
            return s_deviceContexts.TryGetValue((long)hdc, out hwnd);
        }
    }

    /// <summary>Releases a pseudo device context; false when it is not one.</summary>
    public static bool ReleaseDeviceContext(IntPtr hdc)
    {
        lock (s_lock)
        {
            return s_deviceContexts.Remove((long)hdc);
        }
    }

    /// <summary>The input method context of a window (<c>ImmGetContext</c>), the same handle for the window's lifetime.</summary>
    public static IntPtr InputContextOf(IntPtr hwnd) => InputContextFor(hwnd).Handle;

    /// <summary>The input method context of a window (its default context, which holds its composition).</summary>
    public static Win32InputContext InputContextFor(IntPtr hwnd)
    {
        lock (s_lock)
        {
            if (!s_inputContexts.TryGetValue(hwnd, out Win32InputContext? context))
            {
                context = new Win32InputContext((IntPtr)(InputContextBase + ++s_nextInputContext), hwnd);
                s_inputContexts[hwnd] = context;
                s_contextHandles[context.Handle] = context;
            }

            return context;
        }
    }

    /// <summary>Creates an input method context of no window (<c>ImmCreateContext</c>), until <see cref="DestroyInputContext"/>.</summary>
    public static Win32InputContext CreateInputContext()
    {
        lock (s_lock)
        {
            var context = new Win32InputContext((IntPtr)(InputContextBase + ++s_nextInputContext), IntPtr.Zero);
            s_contextHandles[context.Handle] = context;
            return context;
        }
    }

    /// <summary>Destroys a context made by <see cref="CreateInputContext"/>; false for a window's default context or no context.</summary>
    public static bool DestroyInputContext(IntPtr himc)
    {
        lock (s_lock)
        {
            if (!s_contextHandles.TryGetValue(himc, out Win32InputContext? context) || context.Window != IntPtr.Zero)
            {
                return false;
            }

            s_contextHandles.Remove(himc);
            foreach (KeyValuePair<IntPtr, IntPtr> association in new List<KeyValuePair<IntPtr, IntPtr>>(s_associatedContexts))
            {
                if (association.Value == himc)
                {
                    s_associatedContexts.Remove(association.Key);
                }
            }

            return true;
        }
    }

    /// <summary>Gets the input method context of a handle (<c>HIMC</c>), or null.</summary>
    public static Win32InputContext? InputContextFromHandle(IntPtr himc)
    {
        lock (s_lock)
        {
            return s_contextHandles.TryGetValue(himc, out Win32InputContext? context) ? context : null;
        }
    }

    /// <summary>
    /// The context associated with a window (<c>ImmGetContext</c>): its own unless <see cref="AssociateInputContext"/>
    /// gave it another; zero when the input method was disabled for it (associated with no context).
    /// </summary>
    public static IntPtr AssociatedInputContext(IntPtr hwnd)
    {
        lock (s_lock)
        {
            if (s_associatedContexts.TryGetValue(hwnd, out IntPtr himc))
            {
                return himc;
            }
        }

        return InputContextOf(hwnd);
    }

    /// <summary>Associates a context with a window (<c>ImmAssociateContext</c>; zero disables the input method); returns the previous one.</summary>
    public static IntPtr AssociateInputContext(IntPtr hwnd, IntPtr himc)
    {
        IntPtr previous = AssociatedInputContext(hwnd);
        lock (s_lock)
        {
            s_associatedContexts[hwnd] = himc;
        }

        return previous;
    }

    /// <summary>Gives a window its own context again (<c>ImmAssociateContextEx</c> with <c>IACE_DEFAULT</c>).</summary>
    public static void RestoreInputContext(IntPtr hwnd)
    {
        lock (s_lock)
        {
            s_associatedContexts.Remove(hwnd);
        }
    }

    private static readonly Dictionary<string, uint> s_windowMessages = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<IntPtr, byte[]> s_cursorImages = new();

    /// <summary>
    /// <c>RegisterWindowMessage</c>: the process's message id of a name (0xC000 to 0xFFFF, the same for the same name,
    /// ignoring case); 0 for no name.
    /// </summary>
    public static uint RegisterWindowMessage(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return 0;
        }

        lock (s_lock)
        {
            if (!s_windowMessages.TryGetValue(name, out uint id))
            {
                id = (uint)(0xC000 + Math.Min(s_windowMessages.Count, 0x3FFF));
                s_windowMessages[name] = id;
            }

            return id;
        }
    }

    /// <summary>
    /// Registers the image of a cursor or icon handle the compatibility layer made (<c>CreateIconIndirect</c>), as the
    /// bytes of a <c>.cur</c> file, so that a WPF <c>Cursor</c> made from the handle (<c>CursorInteropHelper.Create</c>)
    /// shows it; null unregisters it (<c>DestroyCursor</c>).
    /// </summary>
    public static void SetCursorImage(IntPtr handle, byte[]? cursorFile)
    {
        lock (s_lock)
        {
            if (cursorFile is null)
            {
                s_cursorImages.Remove(handle);
            }
            else
            {
                s_cursorImages[handle] = cursorFile;
            }
        }
    }

    /// <summary>Gets the <c>.cur</c> file of a cursor handle registered with <see cref="SetCursorImage"/>, or null.</summary>
    public static byte[]? CursorImageOf(IntPtr handle)
    {
        lock (s_lock)
        {
            return s_cursorImages.TryGetValue(handle, out byte[]? file) ? file : null;
        }
    }

    /// <summary>The <c>HKL</c> of a culture: its Windows language id in the low and the high word (0x04090409 for en-US).</summary>
    public static IntPtr KeyboardLayoutOf(System.Globalization.CultureInfo culture)
    {
        int lcid = culture.KeyboardLayoutId & 0xFFFF;
        if (lcid == 0 || lcid == 0x1000 || lcid == 0x7F)
        {
            lcid = 0x0409;
        }

        return (IntPtr)((lcid << 16) | lcid);
    }
}

/// <summary>
/// An input method context (<c>HIMC</c>) of the Win32 compatibility layer: the composition the platform's input method
/// is making in a window (WPF NT updates it before the window's <c>WM_IME_*</c> messages, docs/COMPATIBILITY.md),
/// which <c>ImmGetCompositionString</c> reads, and the open status and positions applications set.
/// </summary>
public sealed class Win32InputContext
{
    internal Win32InputContext(IntPtr handle, IntPtr window)
    {
        Handle = handle;
        Window = window;
    }

    /// <summary>Gets the context's handle.</summary>
    public IntPtr Handle { get; }

    /// <summary>Gets the window whose default context this is, or zero (<c>ImmCreateContext</c>).</summary>
    public IntPtr Window { get; }

    /// <summary>Gets or sets whether a composition is in progress.</summary>
    public bool IsComposing { get; set; }

    /// <summary>Gets or sets the composition's text (<c>GCS_COMPSTR</c>).</summary>
    public string Composition { get; set; } = string.Empty;

    /// <summary>Gets or sets the caret in the composition (<c>GCS_CURSORPOS</c>, UTF-16 code units).</summary>
    public int CursorPosition { get; set; }

    /// <summary>Gets or sets the clauses of the composition (start, length, and whether it is being converted).</summary>
    public IReadOnlyList<(int Start, int Length, byte Attribute)> Clauses { get; set; } = Array.Empty<(int, int, byte)>();

    /// <summary>Gets or sets the last committed text (<c>GCS_RESULTSTR</c>).</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>Gets or sets the open status (<c>ImmGetOpenStatus</c>/<c>ImmSetOpenStatus</c>).</summary>
    public bool IsOpen { get; set; }

    /// <summary>Gets or sets the conversion mode and sentence mode (<c>ImmGetConversionStatus</c>).</summary>
    public (int Conversion, int Sentence) ConversionStatus { get; set; }

    /// <summary>Gets or sets the composition window's position (client device pixels, <c>ImmSetCompositionWindow</c>), or null.</summary>
    public PixelRect? CompositionArea { get; set; }

    /// <summary>Gets or sets the composition font's height in device pixels (<c>ImmSetCompositionFont</c>), or 0.</summary>
    public int FontHeight { get; set; }
}

/// <summary>Win32's window show states, as <c>ShowWindow</c> takes them (<c>SW_*</c>).</summary>
public enum Win32ShowCommand
{
    /// <summary><c>SW_HIDE</c>.</summary>
    Hide = 0,

    /// <summary><c>SW_SHOWNORMAL</c>.</summary>
    ShowNormal = 1,

    /// <summary><c>SW_SHOWMINIMIZED</c>.</summary>
    ShowMinimized = 2,

    /// <summary><c>SW_SHOWMAXIMIZED</c> (<c>SW_MAXIMIZE</c>).</summary>
    ShowMaximized = 3,

    /// <summary><c>SW_SHOWNOACTIVATE</c>.</summary>
    ShowNoActivate = 4,

    /// <summary><c>SW_SHOW</c>.</summary>
    Show = 5,

    /// <summary><c>SW_MINIMIZE</c>.</summary>
    Minimize = 6,

    /// <summary><c>SW_SHOWMINNOACTIVE</c>.</summary>
    ShowMinNoActive = 7,

    /// <summary><c>SW_SHOWNA</c>.</summary>
    ShowNA = 8,

    /// <summary><c>SW_RESTORE</c>.</summary>
    Restore = 9,

    /// <summary><c>SW_SHOWDEFAULT</c>.</summary>
    ShowDefault = 10,
}

/// <summary>
/// A WPF NT platform window as a Win32 window (<see cref="Win32Handles"/>): what <c>user32</c>'s window functions read
/// and change. Positions are in device pixels of the virtual screen; <see cref="Bounds"/> is the client area,
/// <see cref="FrameBounds"/> adds the system frame where the platform knows it.
/// </summary>
public abstract class Win32Window
{
    /// <summary>Initializes a new instance of the <see cref="Win32Window"/> class.</summary>
    protected Win32Window(IntPtr handle, bool isPopup)
    {
        Handle = handle;
        IsPopup = isPopup;
        ThreadId = Win32Thread.CurrentThreadId;
    }

    /// <summary>Gets the window's handle (the platform window's <see cref="IPlatformWindow.Handle"/>).</summary>
    public IntPtr Handle { get; }

    /// <summary>Gets whether the window is a popup (menus, tooltips, combo box drop-downs: <c>WS_POPUP</c>).</summary>
    public bool IsPopup { get; }

    /// <summary>Gets the thread that created the window (an operating system thread id, as <c>GetCurrentThreadId</c>).</summary>
    public int ThreadId { get; }

    /// <summary>Gets the platform window, or null once it is destroyed.</summary>
    public abstract IPlatformWindow? PlatformWindow { get; }

    /// <summary>Gets or sets the title (<c>GetWindowText</c>, <c>SetWindowText</c>).</summary>
    public abstract string Title { get; set; }

    /// <summary>Gets whether the window is shown (<c>WS_VISIBLE</c>).</summary>
    public abstract bool IsVisible { get; }

    /// <summary>Gets whether the window takes input (false while a modal dialog disables it).</summary>
    public virtual bool IsEnabled => true;

    /// <summary>Gets the owner window's handle, or zero.</summary>
    public virtual IntPtr Owner => IntPtr.Zero;

    /// <summary>Gets the window's state: 0 normal, 1 minimized, 2 maximized.</summary>
    public virtual int State => 0;

    /// <summary>Gets whether the window is topmost (<c>WS_EX_TOPMOST</c>).</summary>
    public virtual bool IsTopmost => false;

    /// <summary>
    /// Gets the window rectangle on the screen (<c>GetWindowRect</c>, device pixels): the client area and the system
    /// frame around it where the platform knows the frame (<see cref="IPlatformWindow.FrameExtents"/>), else the client area.
    /// </summary>
    public virtual PixelRect FrameBounds
    {
        get
        {
            PixelRect client = Bounds;
            if (IsPopup || PlatformWindow?.FrameExtents is not { } frame)
            {
                return client;
            }

            return new PixelRect(client.X - frame.Left, client.Y - frame.Top, client.Width + frame.Left + frame.Right, client.Height + frame.Top + frame.Bottom);
        }
    }

    /// <summary>
    /// Sends a window message to the window's hooks (<c>HwndSource.AddHook</c>) on the window's thread, as
    /// <c>SendMessage</c>; true when a hook handled it, with its <paramref name="result"/>. The default handles nothing.
    /// </summary>
    public virtual bool SendMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        return false;
    }

    /// <summary>Runs an action on the window's thread later (<c>PostMessage</c>); the default runs it on the thread pool.</summary>
    public virtual void Post(Action action) => System.Threading.ThreadPool.QueueUserWorkItem(_ => action());

    /// <summary>Asks for the user's attention (<c>FlashWindowEx</c>; false stops); false when the platform cannot.</summary>
    public virtual bool RequestAttention(bool attention) => PlatformWindow?.RequestAttention(attention) ?? false;

    /// <summary>Tells the platform's input method where text is entered (client device pixels, <c>ImmSetCompositionWindow</c>).</summary>
    public virtual void SetTextInputArea(PixelRect area, int cursorOffset) => PlatformWindow?.SetTextInputArea(area, cursorOffset);

    /// <summary>
    /// Ends the input method's composition (<c>ImmNotifyIME(NI_COMPOSITIONSTR)</c>): <paramref name="complete"/> commits
    /// its text (<c>CPS_COMPLETE</c>), else it is removed (<c>CPS_CANCEL</c>); false when no composition was in progress.
    /// </summary>
    public virtual bool EndComposition(bool complete) => false;

    /// <summary>Gets the client area's bounds on the screen (device pixels).</summary>
    public virtual PixelRect Bounds
    {
        get
        {
            if (PlatformWindow is not { } window)
            {
                return default;
            }

            PixelPoint origin = window.ScreenPosition;
            PixelSize size = window.ClientSize;
            return new PixelRect(origin.X, origin.Y, size.Width, size.Height);
        }
    }

    /// <summary>Gets the ratio of device pixels to logical units (DPI / 96).</summary>
    public virtual double Scale => PlatformWindow?.Scale ?? 1.0;

    /// <summary>Moves and/or resizes the window (device pixels; null: unchanged), as <c>SetWindowPos</c>.</summary>
    public abstract void SetBounds(int? x, int? y, int? width, int? height);

    /// <summary>Shows, hides, minimizes, maximizes or restores the window (<c>ShowWindow</c>); returns whether it was visible.</summary>
    public abstract bool Show(Win32ShowCommand command);

    /// <summary>Activates the window (<c>SetForegroundWindow</c>, <c>SetActiveWindow</c>); false when it cannot.</summary>
    public abstract bool Activate();

    /// <summary>
    /// The application says the window's frame changed (<c>SetWindowPos</c> with <c>SWP_FRAMECHANGED</c>): on Win32
    /// the window then gets <c>WM_NCCALCSIZE</c>. The default does nothing.
    /// </summary>
    public virtual void FrameChanged()
    {
    }

    /// <summary>Asks the window to close (<c>WM_CLOSE</c>: the application can cancel).</summary>
    public virtual void Close()
    {
    }

    /// <summary>
    /// Starts the system's window move while the left button is down, as <c>DefWindowProc</c> does for
    /// <c>WM_NCLBUTTONDOWN</c> with <c>HTCAPTION</c> (libraries send it themselves to move a window by their own
    /// title bar). The default asks the platform window.
    /// </summary>
    public virtual bool BeginMove() => PlatformWindow?.BeginMove() ?? false;

    /// <summary>
    /// Releases the pointer capture this window holds (<c>ReleaseCapture</c>), as <c>WM_CAPTURECHANGED</c> tells the
    /// window on Win32; false when it holds none. The default does nothing.
    /// </summary>
    public virtual bool ReleaseCapture() => false;

    /// <summary>The values the application stored with <c>SetWindowLongPtr</c> (by index), which Win32 keeps per window.</summary>
    public Dictionary<int, IntPtr> WindowLongs { get; } = new();

    /// <summary>The window properties the application stored with <c>SetProp</c>.</summary>
    public Dictionary<string, IntPtr> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Operating system thread ids, as Win32's <c>GetCurrentThreadId</c> gives them.</summary>
public static partial class Win32Thread
{
    [ThreadStatic]
    private static int t_id;

    /// <summary>Gets the calling thread's operating system id (Linux: <c>gettid</c>; macOS: <c>pthread_threadid_np</c>).</summary>
    public static int CurrentThreadId
    {
        get
        {
            int id = t_id;
            if (id == 0)
            {
                id = t_id = Query();
            }

            return id;
        }
    }

    private static int Query()
    {
        try
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            {
                return Native.gettid();
            }

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
            {
                return Native.pthread_threadid_np(IntPtr.Zero, out ulong tid) == 0 ? (int)tid : Environment.CurrentManagedThreadId;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        return Environment.CurrentManagedThreadId;
    }

    private static partial class Native
    {
        [System.Runtime.InteropServices.LibraryImport("libc")]
        internal static partial int gettid();

        [System.Runtime.InteropServices.LibraryImport("libc")]
        internal static partial int pthread_threadid_np(IntPtr thread, out ulong id);
    }
}
