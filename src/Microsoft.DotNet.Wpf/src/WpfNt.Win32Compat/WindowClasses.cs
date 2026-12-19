// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Interop;
using WpfNt.Platform.Windowing;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// Window classes and the windows applications create from them (docs/COMPATIBILITY.md, "Window classes"):
/// <c>RegisterClassEx</c>, <c>CreateWindowEx</c>, <c>DefWindowProc</c>, <c>CallWindowProc</c>, <c>UnregisterClass</c>.
/// Applications and libraries create such windows to receive messages, not to show anything: the shell integration
/// library's <c>MessageWindow</c> (which AvalonDock, Fluent.Ribbon and older MahApps carry; its
/// <c>SystemParameters2</c> listens for setting changes on one), notification and hot key windows. A window made here
/// has a handle that <c>IsWindow</c>, <c>SendMessage</c>, <c>PostMessage</c>, <c>GetWindowLongPtr</c> and
/// <c>DestroyWindow</c> know, its class's window procedure receives the messages sent or posted to it (on the thread
/// that created it), and it is never shown. That holds for the windows an application means to show as well: a
/// layered tool window (ControlzEx's glow windows around a MahApps or Fluent.Ribbon window) keeps its styles, position
/// and size and takes every call (<see cref="LayeredWindows"/>), and nothing appears on screen or in the task bar.
/// </summary>
internal static unsafe class WindowClasses
{
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;
    private const int ERROR_CLASS_DOES_NOT_EXIST = 1411;
    private const int ERROR_CANNOT_FIND_WND_CLASS = 1407;
    private const uint WM_CREATE = 0x0001;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_NCCREATE = 0x0081;
    private const uint WM_NCDESTROY = 0x0082;
    private const int GWLP_WNDPROC = -4;

    private sealed class WindowClass
    {
        public required string Name { get; init; }

        public required ushort Atom { get; init; }

        public required IntPtr WindowProcedure { get; init; }
    }

    private static readonly object s_lock = new();
    private static readonly Dictionary<string, WindowClass> s_classes = new(StringComparer.OrdinalIgnoreCase);
    private static int s_nextAtom = 0xC100;

    // Below ApplicationMessageWindow's handles (0x7F000000...), above the platforms' window ids, within 32 bits.
    private static int s_nextHandle = 0x7E000000;

    // ---- Classes ------------------------------------------------------------------------------------------------

    // WNDCLASSEXW and WNDCLASSW (64-bit) have lpfnWndProc at 8 and lpszClassName at 64.
    private static ushort Register(byte* windowClass, bool? unicode)
    {
        if (windowClass is null)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return 0;
        }

        IntPtr procedure = *(IntPtr*)(windowClass + 8);
        byte* namePointer = *(byte**)(windowClass + 64);
        if ((ulong)namePointer < 0x10000)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return 0;
        }

        string? name = unicode switch { true => Utf16((char*)namePointer), false => Utf8(namePointer), _ => AutoString(namePointer) };
        if (string.IsNullOrEmpty(name))
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return 0;
        }

        lock (s_lock)
        {
            if (s_classes.ContainsKey(name))
            {
                SetLastError(ERROR_CLASS_ALREADY_EXISTS);
                return 0;
            }

            var entry = new WindowClass { Name = name, Atom = (ushort)Interlocked.Increment(ref s_nextAtom), WindowProcedure = procedure };
            s_classes[name] = entry;
            SetLastError(ERROR_SUCCESS);
            return entry.Atom;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "RegisterClassExW")]
    private static ushort RegisterClassExW(byte* windowClass) => Register(windowClass, true);

    [UnmanagedCallersOnly(EntryPoint = "RegisterClassExA")]
    private static ushort RegisterClassExA(byte* windowClass) => Register(windowClass, false);

    [UnmanagedCallersOnly(EntryPoint = "RegisterClassExAuto")]
    private static ushort RegisterClassExAuto(byte* windowClass) => Register(windowClass, null);

    private static WindowClass? Find(byte* nameOrAtom, bool? unicode)
    {
        lock (s_lock)
        {
            if ((ulong)nameOrAtom < 0x10000)
            {
                foreach (WindowClass c in s_classes.Values)
                {
                    if (c.Atom == (ushort)(ulong)nameOrAtom)
                    {
                        return c;
                    }
                }

                return null;
            }

            string? name = unicode switch { true => Utf16((char*)nameOrAtom), false => Utf8(nameOrAtom), _ => AutoString(nameOrAtom) };
            return name is not null && s_classes.TryGetValue(name, out WindowClass? found) ? found : null;
        }
    }

    private static int Unregister(byte* nameOrAtom, bool? unicode)
    {
        WindowClass? found = Find(nameOrAtom, unicode);
        if (found is null)
        {
            SetLastError(ERROR_CLASS_DOES_NOT_EXIST);
            return 0;
        }

        lock (s_lock)
        {
            s_classes.Remove(found.Name);
        }

        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "UnregisterClassW")]
    private static int UnregisterClassW(byte* nameOrAtom, IntPtr instance) => Unregister(nameOrAtom, true);

    [UnmanagedCallersOnly(EntryPoint = "UnregisterClassA")]
    private static int UnregisterClassA(byte* nameOrAtom, IntPtr instance) => Unregister(nameOrAtom, false);

    [UnmanagedCallersOnly(EntryPoint = "UnregisterClassAuto")]
    private static int UnregisterClassAuto(byte* nameOrAtom, IntPtr instance) => Unregister(nameOrAtom, null);

    // ---- Windows ------------------------------------------------------------------------------------------------

    /// <summary>A window created with <c>CreateWindowEx</c>: messages go to its window procedure; it is never shown.</summary>
    internal sealed class ClassWindow : Win32Window
    {
        private readonly SynchronizationContext? _context;
        private readonly int _managedThread;
        private PixelRect _bounds;
        private bool _destroyed;

        internal ClassWindow(IntPtr procedure, string title, PixelRect bounds, IntPtr owner)
            : base((IntPtr)Interlocked.Add(ref s_nextHandle, 4), isPopup: false)
        {
            WindowProcedure = procedure;
            Title = title;
            _bounds = bounds;
            Owner = owner;
            _context = SynchronizationContext.Current;
            _managedThread = Environment.CurrentManagedThreadId;
        }

        /// <summary>Gets or sets the window procedure (<c>GWLP_WNDPROC</c>).</summary>
        internal IntPtr WindowProcedure { get; set; }

        public override IPlatformWindow? PlatformWindow => null;

        public override string Title { get; set; }

        public override bool IsVisible => false;

        public override IntPtr Owner { get; }

        public override PixelRect Bounds => _bounds;

        public override PixelRect FrameBounds => _bounds;

        public override void SetBounds(int? x, int? y, int? width, int? height) =>
            _bounds = new PixelRect(x ?? _bounds.X, y ?? _bounds.Y, width ?? _bounds.Width, height ?? _bounds.Height);

        public override bool Show(Win32ShowCommand command) => false;

        public override bool Activate() => false;

        /// <summary>Calls the window procedure on the window's thread; every message counts as handled by it.</summary>
        public override bool SendMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (_destroyed)
            {
                return false;
            }

            if (_context is not null && Environment.CurrentManagedThreadId != _managedThread)
            {
                IntPtr value = IntPtr.Zero;
                _context.Send(_ => value = Call((uint)message, wParam, lParam), null);
                result = value;
            }
            else
            {
                result = Call((uint)message, wParam, lParam);
            }

            return true;
        }

        internal IntPtr Call(uint message, IntPtr wParam, IntPtr lParam)
        {
            IntPtr procedure = WindowProcedure;
            return procedure == IntPtr.Zero
                ? DefaultProcedure(Handle, message, wParam, lParam)
                : ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)procedure)(Handle, message, wParam, lParam);
        }

        public override void Post(Action action)
        {
            if (_context is not null)
            {
                _context.Post(_ => action(), null);
            }
            else
            {
                base.Post(action);
            }
        }

        /// <summary><c>DestroyWindow</c>: WM_DESTROY and WM_NCDESTROY, then the handle is gone.</summary>
        public override void Close()
        {
            if (_destroyed)
            {
                return;
            }

            try
            {
                Call(WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
                Call(WM_NCDESTROY, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                _destroyed = true;
                Win32Handles.Unregister(this);
            }
        }
    }

    private static IntPtr Create(uint exStyle, byte* className, byte* windowName, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param, bool? unicode)
    {
        WindowClass? found = Find(className, unicode);
        if (found is null)
        {
            // Not a class of the application (a system class such as STATIC or EDIT): there are no such windows.
            SetLastError(ERROR_CANNOT_FIND_WND_CLASS);
            return IntPtr.Zero;
        }

        string title = (unicode switch { true => Utf16((char*)windowName), false => Utf8(windowName), _ => AutoString(windowName) }) ?? string.Empty;
        const int CW_USEDEFAULT = unchecked((int)0x80000000);
        var window = new ClassWindow(found.WindowProcedure, title,
            new PixelRect(x == CW_USEDEFAULT ? 0 : x, y == CW_USEDEFAULT ? 0 : y, width == CW_USEDEFAULT ? 0 : width, height == CW_USEDEFAULT ? 0 : height),
            parent == (IntPtr)(-3) ? IntPtr.Zero : parent); // HWND_MESSAGE
        // The styles the application gave, for GetWindowLong (WS_VISIBLE is never set: the window is not shown).
        window.WindowLongs[-16] = (IntPtr)(int)(style & ~0x10000000u); // GWL_STYLE
        window.WindowLongs[-20] = (IntPtr)(int)exStyle; // GWL_EXSTYLE
        Win32Handles.Register(window);

        // CREATESTRUCTW (64-bit): lpCreateParams, hInstance, hMenu, hwndParent, cy, cx, y, x, style, lpszName, lpszClass, dwExStyle.
        byte* create = stackalloc byte[80];
        new Span<byte>(create, 80).Clear();
        *(IntPtr*)create = param;
        *(IntPtr*)(create + 8) = instance;
        *(IntPtr*)(create + 16) = menu;
        *(IntPtr*)(create + 24) = parent;
        *(int*)(create + 32) = height;
        *(int*)(create + 36) = width;
        *(int*)(create + 40) = y;
        *(int*)(create + 44) = x;
        *(int*)(create + 48) = (int)style;
        *(IntPtr*)(create + 56) = (IntPtr)windowName;
        *(IntPtr*)(create + 64) = (IntPtr)className;
        *(uint*)(create + 72) = exStyle;

        if (window.Call(WM_NCCREATE, IntPtr.Zero, (IntPtr)create) == IntPtr.Zero || window.Call(WM_CREATE, IntPtr.Zero, (IntPtr)create) == (IntPtr)(-1))
        {
            window.Close();
            SetLastError(ERROR_INVALID_PARAMETER);
            return IntPtr.Zero;
        }

        SetLastError(ERROR_SUCCESS);
        return window.Handle;
    }

    [UnmanagedCallersOnly(EntryPoint = "CreateWindowExW")]
    private static IntPtr CreateWindowExW(uint exStyle, byte* className, byte* windowName, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param)
    {
        try
        {
            return Create(exStyle, className, windowName, style, x, y, width, height, parent, menu, instance, param, true);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "CreateWindowExA")]
    private static IntPtr CreateWindowExA(uint exStyle, byte* className, byte* windowName, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param)
    {
        try
        {
            return Create(exStyle, className, windowName, style, x, y, width, height, parent, menu, instance, param, false);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "CreateWindowExAuto")]
    private static IntPtr CreateWindowExAuto(uint exStyle, byte* className, byte* windowName, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param)
    {
        try
        {
            return Create(exStyle, className, windowName, style, x, y, width, height, parent, menu, instance, param, null);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>DefWindowProc</c>: WM_NCCREATE succeeds (a window procedure that passes it on must not fail the creation),
    /// WM_CLOSE destroys a window made with <c>CreateWindowEx</c>; every other message returns 0.
    /// </summary>
    internal static IntPtr DefaultProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_NCCREATE:
                return 1;
            case WM_CLOSE:
                if (Window(hwnd) is ClassWindow window)
                {
                    window.Close();
                }

                return IntPtr.Zero;
            default:
                return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "DefWindowProc")]
    private static IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            return DefaultProcedure(hwnd, message, wParam, lParam);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>CallWindowProc</c>: calls a window procedure an application kept from <c>SetWindowLongPtr(GWLP_WNDPROC)</c>.</summary>
    [UnmanagedCallersOnly(EntryPoint = "CallWindowProc")]
    private static IntPtr CallWindowProc(IntPtr procedure, IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            return procedure == IntPtr.Zero
                ? DefaultProcedure(hwnd, message, wParam, lParam)
                : ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)procedure)(hwnd, message, wParam, lParam);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>GetWindowLongPtr(GWLP_WNDPROC)</c> of a window made with <c>CreateWindowEx</c>; false for other windows.</summary>
    internal static bool TryGetWindowProcedure(Win32Window window, int index, out IntPtr procedure)
    {
        procedure = IntPtr.Zero;
        if (index != GWLP_WNDPROC || window is not ClassWindow classWindow)
        {
            return false;
        }

        procedure = classWindow.WindowProcedure;
        return true;
    }

    /// <summary><c>SetWindowLongPtr(GWLP_WNDPROC)</c> on a window made with <c>CreateWindowEx</c> (subclassing).</summary>
    internal static bool TrySetWindowProcedure(Win32Window window, int index, IntPtr procedure)
    {
        if (index != GWLP_WNDPROC || window is not ClassWindow classWindow)
        {
            return false;
        }

        classWindow.WindowProcedure = procedure;
        return true;
    }

    // ---- uxtheme ------------------------------------------------------------------------------------------------

    /// <summary>
    /// uxtheme's <c>GetCurrentThemeName</c>: the Aero visual style in its normal color and size, which is what the
    /// reported Windows version (10.0.19045) uses and what goes with <c>IsThemeActive</c> = TRUE.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "GetCurrentThemeName")]
    private static int GetCurrentThemeName(char* themeFileName, int maxNameChars, char* color, int maxColorChars, char* size, int maxSizeChars)
    {
        CopyUtf16(@"C:\Windows\resources\Themes\Aero\Aero.msstyles", themeFileName, maxNameChars);
        CopyUtf16("NormalColor", color, maxColorChars);
        CopyUtf16("NormalSize", size, maxSizeChars);
        return S_OK;
    }
}
