// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Win32 compatibility layer for what ILSpy and its libraries call (docs/COMPATIBILITY.md): window classes and
/// the message windows made from them (the shell integration library's <c>MessageWindow</c> in AvalonDock), the
/// defaults AvalonDock, AvalonEdit and TomsToolbox need to start, uxtheme's theme name, and the application data
/// folders. The exports are called through function pointers, as an application's P/Invokes reach them.
/// </summary>
public sealed unsafe class Win32WindowClassTests : ModernTest
{
    private static IntPtr Export(string name)
    {
        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");
        return NativeLibrary.GetExport(NativeLayer.Handle, name);
    }

    private static readonly List<(IntPtr Hwnd, uint Message, IntPtr WParam, IntPtr LParam)> s_messages = new();
    private static IntPtr s_createParam;

    [UnmanagedCallersOnly]
    private static IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        s_messages.Add((hwnd, message, wParam, lParam));
        switch (message)
        {
            case 0x0001: // WM_CREATE: CREATESTRUCT.lpCreateParams is the first field
                s_createParam = *(IntPtr*)lParam;
                return IntPtr.Zero;
            case 0x8001:
                return (IntPtr)((long)wParam + (long)lParam);
            default:
                return ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("DefWindowProcW"))(hwnd, message, wParam, lParam);
        }
    }

    [UnmanagedCallersOnly]
    private static IntPtr Subclass(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam) => message == 0x8002 ? (IntPtr)7 : IntPtr.Zero;

    [Test]
    public void RegisterClassEx_CreateWindowEx_MessagesReachTheWindowProcedure()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var registerClassEx = (delegate* unmanaged<byte*, ushort>)Export("RegisterClassExW");
        var createWindowEx = (delegate* unmanaged<uint, char*, char*, uint, int, int, int, int, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr>)Export("CreateWindowExW");
        var sendMessage = (delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW");
        var isWindow = (delegate* unmanaged<IntPtr, int>)Export("IsWindow");
        var getWindowRect = (delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect");
        var getWindowLongPtr = (delegate* unmanaged<IntPtr, int, IntPtr>)Export("GetWindowLongPtrW");
        var setWindowLongPtr = (delegate* unmanaged<IntPtr, int, IntPtr, IntPtr>)Export("SetWindowLongPtrW");
        var callWindowProc = (delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("CallWindowProcW");
        var destroyWindow = (delegate* unmanaged<IntPtr, int>)Export("DestroyWindow");
        var unregisterClass = (delegate* unmanaged<char*, IntPtr, int>)Export("UnregisterClassW");
        IntPtr procedure = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WindowProcedure;

        string className = "WpfNtTestClass+" + Guid.NewGuid();
        fixed (char* name = className)
        fixed (char* title = "probe")
        {
            // WNDCLASSEXW: cbSize, style, lpfnWndProc (8), ..., lpszClassName (64), hIconSm: 80 bytes.
            byte* windowClass = stackalloc byte[80];
            new Span<byte>(windowClass, 80).Clear();
            *(int*)windowClass = 80;
            *(IntPtr*)(windowClass + 8) = procedure;
            *(char**)(windowClass + 64) = name;
            ushort atom = registerClassEx(windowClass);
            True(atom >= 0xC000, "an atom");
            Equal((ushort)0, registerClassEx(windowClass)); // ERROR_CLASS_ALREADY_EXISTS

            // A class nobody registered (a system class): no window.
            fixed (char* unknown = "STATIC")
            {
                Equal(IntPtr.Zero, createWindowEx(0, unknown, title, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
            }

            s_messages.Clear();
            s_createParam = IntPtr.Zero;
            IntPtr hwnd = createWindowEx(0, name, title, 0, 10, 20, 300, 200, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, (IntPtr)0x1234);
            True(hwnd != IntPtr.Zero, "a handle");
            Equal(1, isWindow(hwnd));

            // WM_NCCREATE (DefWindowProc: TRUE), then WM_CREATE with the twelfth argument in the CREATESTRUCT.
            Equal(2, s_messages.Count);
            Equal(0x0081u, s_messages[0].Message);
            Equal(0x0001u, s_messages[1].Message);
            Equal(hwnd, s_messages[1].Hwnd);
            Equal((IntPtr)0x1234, s_createParam);

            int* rect = stackalloc int[4];
            Equal(1, getWindowRect(hwnd, rect));
            Equal(10, rect[0]);
            Equal(20, rect[1]);
            Equal(310, rect[2]);
            Equal(220, rect[3]);

            Equal((IntPtr)42, sendMessage(hwnd, 0x8001, (IntPtr)40, (IntPtr)2));
            Equal(IntPtr.Zero, sendMessage(hwnd, 0x033F, IntPtr.Zero, IntPtr.Zero)); // WM_GETTITLEBARINFOEX: DefWindowProc
            Equal(1, isWindow(hwnd));

            // By atom too; subclassing through GWLP_WNDPROC and CallWindowProc.
            IntPtr second = createWindowEx(0, (char*)(nuint)atom, null, 0, 0, 0, 0, 0, (IntPtr)(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            True(second != IntPtr.Zero && second != hwnd, "a second window, by atom");
            Equal(procedure, getWindowLongPtr(second, -4));
            Equal(procedure, setWindowLongPtr(second, -4, (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Subclass));
            Equal((IntPtr)7, sendMessage(second, 0x8002, IntPtr.Zero, IntPtr.Zero));
            Equal((IntPtr)5, callWindowProc(procedure, second, 0x8001, (IntPtr)2, (IntPtr)3));
            Equal(1, destroyWindow(second));

            s_messages.Clear();
            Equal(1, destroyWindow(hwnd));
            Equal(0, isWindow(hwnd));
            Equal(2, s_messages.Count);
            Equal(0x0002u, s_messages[0].Message); // WM_DESTROY
            Equal(0x0082u, s_messages[1].Message); // WM_NCDESTROY
            Equal(0, destroyWindow(hwnd));

            Equal(1, unregisterClass(name, IntPtr.Zero));
            Equal(0, unregisterClass(name, IntPtr.Zero));
            Equal(IntPtr.Zero, createWindowEx(0, name, title, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
        }
    }

    [Test]
    public void Defaults_HooksCaretsThemeName()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // AvalonDock's WH_CBT hook: a handle, which unhooks.
        IntPtr hook = ((delegate* unmanaged<int, IntPtr, IntPtr, int, IntPtr>)Export("SetWindowsHookEx"))(5, IntPtr.Zero, IntPtr.Zero, 1);
        True(hook != IntPtr.Zero, "a hook handle");
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("UnhookWindowsHookEx"))(hook));
        Equal(IntPtr.Zero, ((delegate* unmanaged<IntPtr, int, IntPtr, IntPtr, IntPtr>)Export("CallNextHookEx"))(hook, 0, IntPtr.Zero, IntPtr.Zero));

        // AvalonEdit's system caret.
        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, int, int, int>)Export("CreateCaret"))(IntPtr.Zero, IntPtr.Zero, 2, 16));
        Equal(1, ((delegate* unmanaged<int, int, int>)Export("SetCaretPos"))(3, 4));
        Equal(1, ((delegate* unmanaged<int>)Export("DestroyCaret"))());

        // The shell integration library reads the visual style's name when themes are active.
        Equal(1, ((delegate* unmanaged<int>)Export("IsThemeActive"))());
        char* name = stackalloc char[260];
        char* color = stackalloc char[260];
        char* size = stackalloc char[260];
        Equal(0, ((delegate* unmanaged<char*, int, char*, int, char*, int, int>)Export("GetCurrentThemeName"))(name, 260, color, 260, size, 260));
        Equal("Aero", Path.GetFileNameWithoutExtension(new string(name).Replace('\\', '/')));
        Equal("NormalColor", new string(color));
        Equal("NormalSize", new string(size));
    }

    [Test]
    public void SpecialFolders_AreCreatedWhenMissing()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // A new account or a container: no ~/.config yet, and Environment.GetFolderPath returns "" for it.
        string root = Path.Combine(Path.GetTempPath(), "wpfnt-folders-" + Environment.ProcessId);
        string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(root, "config"));
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(root, "data"));
            Equal(string.Empty, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            Win32Compat.Win32Compat.EnsureSpecialFolders();
            Equal(Path.Combine(root, "config"), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            Equal(Path.Combine(root, "data"), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            True(Directory.Exists(Path.Combine(root, "config")), "the folder exists");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", config);
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", data);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
