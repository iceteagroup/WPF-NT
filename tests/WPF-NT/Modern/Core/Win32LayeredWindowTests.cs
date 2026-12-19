// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Win32 compatibility layer for an application's own layered windows (docs/COMPATIBILITY.md, "Layered windows"):
/// what ControlzEx's glow windows call around a MahApps.Metro or Fluent.Ribbon window (<c>CreateWindowEx</c> with
/// <c>WS_EX_LAYERED</c>, the <c>DeferWindowPos</c> functions, <c>AlphaBlend</c>, <c>UpdateLayeredWindow</c>), and the
/// other functions the sweep of the control libraries' imports added. The exports are called through function
/// pointers, as an application's P/Invokes reach them.
/// </summary>
public sealed unsafe class Win32LayeredWindowTests : ModernTest
{
    private static IntPtr Export(string name)
    {
        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");
        return NativeLibrary.GetExport(NativeLayer.Handle, name);
    }

    private static int s_hitTests;

    [UnmanagedCallersOnly]
    private static IntPtr GlowProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == 0x0084) // WM_NCHITTEST
        {
            s_hitTests++;
            return 10; // HTLEFT
        }

        return ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("DefWindowProcW"))(hwnd, message, wParam, lParam);
    }

    private static IntPtr CreateGlowWindow(string className, IntPtr owner)
    {
        var registerClassEx = (delegate* unmanaged<byte*, ushort>)Export("RegisterClassExW");
        var createWindowEx = (delegate* unmanaged<uint, char*, char*, uint, int, int, int, int, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr>)Export("CreateWindowExW");
        fixed (char* name = className)
        fixed (char* title = "Glow_Left")
        {
            // WNDCLASSEXW with DefWindowProc as its procedure, as ControlzEx registers its shared class.
            byte* windowClass = stackalloc byte[80];
            new Span<byte>(windowClass, 80).Clear();
            *(int*)windowClass = 80;
            *(IntPtr*)(windowClass + 8) = Export("DefWindowProcW");
            *(char**)(windowClass + 64) = name;
            True(registerClassEx(windowClass) != 0, "the class");

            // WS_EX_TOOLWINDOW | WS_EX_LAYERED, WS_POPUP | WS_CLIPSIBLINGS | WS_CLIPCHILDREN, owned.
            return createWindowEx(0x00080080, name, title, 0x86000000, 0, 0, 0, 0, owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        }
    }

    [Test]
    public void DeferWindowPos_AppliesThePositionsAtTheEnd()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var beginDeferWindowPos = (delegate* unmanaged<int, IntPtr>)Export("BeginDeferWindowPos");
        var deferWindowPos = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, int, int, int, int, uint, IntPtr>)Export("DeferWindowPos");
        var endDeferWindowPos = (delegate* unmanaged<IntPtr, int>)Export("EndDeferWindowPos");
        var getWindowRect = (delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect");
        var getWindowLongPtr = (delegate* unmanaged<IntPtr, int, IntPtr>)Export("GetWindowLongPtrW");
        var setWindowLongPtr = (delegate* unmanaged<IntPtr, int, IntPtr, IntPtr>)Export("SetWindowLongPtrW");
        var sendMessage = (delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW");
        var isWindowVisible = (delegate* unmanaged<IntPtr, int>)Export("IsWindowVisible");
        var destroyWindow = (delegate* unmanaged<IntPtr, int>)Export("DestroyWindow");

        IntPtr first = CreateGlowWindow("WpfNtGlow+" + Guid.NewGuid(), IntPtr.Zero);
        IntPtr second = CreateGlowWindow("WpfNtGlow+" + Guid.NewGuid(), first);
        True(first != IntPtr.Zero && second != IntPtr.Zero, "two layered windows");

        // The styles and the owner the application gave.
        Equal(0x00080080L, (long)getWindowLongPtr(second, -20));
        Equal(0x86000000L, (long)getWindowLongPtr(second, -16) & 0xFFFFFFFFL);
        Equal(first, getWindowLongPtr(second, -8));

        // Subclassed as GlowWindow does: WM_NCHITTEST reaches the new procedure.
        s_hitTests = 0;
        setWindowLongPtr(first, -4, (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&GlowProcedure);
        Equal((IntPtr)10, sendMessage(first, 0x0084, IntPtr.Zero, IntPtr.Zero));
        Equal(1, s_hitTests);

        IntPtr deferred = beginDeferWindowPos(4);
        True(deferred != IntPtr.Zero, "an HDWP");
        const uint Show = 0x4 | 0x10 | 0x200 | 0x40; // SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW
        IntPtr next = deferWindowPos(deferred, first, IntPtr.Zero, 91, 81, 9, 418, Show);
        True(next != IntPtr.Zero, "DeferWindowPos returns the handle to go on with");
        next = deferWindowPos(next, second, IntPtr.Zero, 100, 500, 640, 9, Show | 0x2); // SWP_NOMOVE
        True(next != IntPtr.Zero, "a second window");

        int* rect = stackalloc int[4];
        Equal(1, getWindowRect(first, rect));
        Equal(0, rect[2] - rect[0]); // not moved yet

        Equal(1, endDeferWindowPos(next));
        Equal(1, getWindowRect(first, rect));
        Equal(91, rect[0]);
        Equal(81, rect[1]);
        Equal(100, rect[2]);
        Equal(499, rect[3]);
        Equal(1, getWindowRect(second, rect));
        Equal(0, rect[0]); // SWP_NOMOVE
        Equal(640, rect[2]);
        Equal(9, rect[3]);

        // Never shown: SWP_SHOWWINDOW is accepted and nothing is on screen.
        Equal(0, isWindowVisible(first));

        // The handle is used up; an unknown window fails and ends its list.
        Equal(0, endDeferWindowPos(next));
        IntPtr other = beginDeferWindowPos(1);
        Equal(IntPtr.Zero, deferWindowPos(other, (IntPtr)0x7654321, IntPtr.Zero, 0, 0, 1, 1, 0));
        Equal(0, endDeferWindowPos(other));

        // A window destroyed between DeferWindowPos and EndDeferWindowPos is skipped.
        other = beginDeferWindowPos(2);
        other = deferWindowPos(other, second, IntPtr.Zero, 1, 2, 3, 4, 0);
        other = deferWindowPos(other, first, IntPtr.Zero, 5, 6, 7, 8, 0);
        Equal(1, destroyWindow(second));
        Equal(1, endDeferWindowPos(other));
        Equal(1, getWindowRect(first, rect));
        Equal(5, rect[0]);
        Equal(12, rect[2]);
        Equal(1, destroyWindow(first));
    }

    [Test]
    public void AlphaBlend_UpdateLayeredWindow_DrawTheBitmapAndKeepTheWindowHidden()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var getDC = (delegate* unmanaged<IntPtr, IntPtr>)Export("GetDC");
        var createCompatibleDC = (delegate* unmanaged<IntPtr, IntPtr>)Export("CreateCompatibleDC");
        var createDIBSection = (delegate* unmanaged<IntPtr, int*, uint, uint**, IntPtr, uint, IntPtr>)Export("CreateDIBSection");
        var selectObject = (delegate* unmanaged<IntPtr, IntPtr, IntPtr>)Export("SelectObject");
        var alphaBlend = (delegate* unmanaged<IntPtr, int, int, int, int, IntPtr, int, int, int, int, uint, int>)Export("AlphaBlend");
        var getPixel = (delegate* unmanaged<IntPtr, int, int, uint>)Export("GetPixel");
        var updateLayeredWindow = (delegate* unmanaged<IntPtr, IntPtr, int*, int*, IntPtr, int*, uint, uint*, uint, int>)Export("UpdateLayeredWindow");
        var setLayeredWindowAttributes = (delegate* unmanaged<IntPtr, uint, byte, uint, int>)Export("SetLayeredWindowAttributes");
        var getWindowRect = (delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect");
        var isWindowVisible = (delegate* unmanaged<IntPtr, int>)Export("IsWindowVisible");
        var destroyWindow = (delegate* unmanaged<IntPtr, int>)Export("DestroyWindow");
        var deleteDC = (delegate* unmanaged<IntPtr, int>)Export("DeleteDC");
        var deleteObject = (delegate* unmanaged<IntPtr, int>)Export("DeleteObject");

        IntPtr screen = getDC(IntPtr.Zero);
        IntPtr windowDc = createCompatibleDC(screen), partDc = createCompatibleDC(screen);

        // BITMAPINFOHEADER: 32 bits per pixel, top-down.
        int* header = stackalloc int[10];
        new Span<int>(header, 10).Clear();
        header[0] = 40;
        header[1] = 8;
        header[2] = -8;
        header[3] = 1 | (32 << 16);
        uint* window, part;
        IntPtr windowBitmap = createDIBSection(screen, header, 0, &window, IntPtr.Zero, 0);
        header[1] = 2;
        header[2] = -2;
        IntPtr partBitmap = createDIBSection(screen, header, 0, &part, IntPtr.Zero, 0);
        True(windowBitmap != IntPtr.Zero && partBitmap != IntPtr.Zero && window is not null && part is not null, "two DIB sections");
        selectObject(windowDc, windowBitmap);
        selectObject(partDc, partBitmap);

        // The part: premultiplied half-transparent red, and an opaque blue pixel at (1, 1).
        part[0] = part[1] = part[2] = 0x80800000;
        part[3] = 0xFF0000FF;

        // AC_SRC_OVER with AC_SRC_ALPHA and full constant alpha, stretched from 2 x 2 to 4 x 4 at (2, 2).
        const uint SourceAlpha = (255u << 16) | (1u << 24);
        Equal(1, alphaBlend(windowDc, 2, 2, 4, 4, partDc, 0, 0, 2, 2, SourceAlpha));
        Equal(0u, window[(1 * 8) + 2]);
        Equal(0x80800000u, window[(2 * 8) + 2]);
        Equal(0x80800000u, window[(3 * 8) + 5]); // the source's (1, 0)
        Equal(0xFF0000FFu, window[(4 * 8) + 4]); // the source's (1, 1), twice as large
        Equal(0xFF0000FFu, window[(5 * 8) + 5]);
        Equal(0u, window[(6 * 8) + 5]);

        // Over what is there: src + (1 - src alpha) * dst, for every channel.
        Equal(1, alphaBlend(windowDc, 2, 2, 1, 1, partDc, 0, 0, 1, 1, SourceAlpha));
        Equal(0xC0C00000u, window[(2 * 8) + 2]);

        // A constant alpha of 128 without AC_SRC_ALPHA: half of the source over half of the destination.
        Equal(1, alphaBlend(windowDc, 4, 4, 1, 1, partDc, 0, 0, 1, 1, 128u << 16));
        uint mixed = window[(4 * 8) + 4];
        True(((mixed >> 16) & 0xFF) is >= 0x3F and <= 0x41 && (mixed & 0xFF) is >= 0x7E and <= 0x80, $"0x{mixed:X8}");

        // A source rectangle outside the source bitmap fails, as in GDI; a window's device context draws nothing.
        Equal(0, alphaBlend(windowDc, 0, 0, 2, 2, partDc, 1, 1, 2, 2, SourceAlpha));
        Equal(1, alphaBlend(screen, 0, 0, 2, 2, partDc, 0, 0, 2, 2, SourceAlpha));

        // GetPixel: a COLORREF (0x00BBGGRR); CLR_INVALID outside the bitmap and for the screen.
        Equal(0x00FF0000u, getPixel(windowDc, 5, 5));
        Equal(0xFFFFFFFFu, getPixel(windowDc, 8, 0));
        Equal(0xFFFFFFFFu, getPixel(screen, 0, 0));

        // UpdateLayeredWindow: the layered window takes the position and size and is not shown.
        IntPtr glow = CreateGlowWindow("WpfNtGlow+" + Guid.NewGuid(), IntPtr.Zero);
        int* position = stackalloc int[2] { 300, 200 };
        int* size = stackalloc int[2] { 8, 8 };
        int* origin = stackalloc int[2] { 0, 0 };
        uint blend = SourceAlpha;
        Equal(1, updateLayeredWindow(glow, screen, position, size, windowDc, origin, 0, &blend, 2)); // ULW_ALPHA
        int* rect = stackalloc int[4];
        Equal(1, getWindowRect(glow, rect));
        Equal(300, rect[0]);
        Equal(200, rect[1]);
        Equal(308, rect[2]);
        Equal(208, rect[3]);
        Equal(1, updateLayeredWindow(glow, IntPtr.Zero, null, null, windowDc, origin, 0, &blend, 2)); // position and size kept
        Equal(1, getWindowRect(glow, rect));
        Equal(300, rect[0]);
        Equal(0, isWindowVisible(glow));
        Equal(1, setLayeredWindowAttributes(glow, 0, 128, 2));

        // Not a window: fails.
        Equal(0, updateLayeredWindow((IntPtr)0x7654321, screen, position, size, windowDc, origin, 0, &blend, 2));
        Equal(0, setLayeredWindowAttributes((IntPtr)0x7654321, 0, 128, 2));

        Equal(1, destroyWindow(glow));
        deleteDC(windowDc);
        deleteDC(partDc);
        deleteObject(windowBitmap);
        deleteObject(partBitmap);
    }

    [Test]
    public void SweptImports_RectanglesPropertiesAndDefaults()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Rectangles.
        int* a = stackalloc int[4] { 0, 0, 10, 10 };
        int* b = stackalloc int[4] { 5, 6, 20, 20 };
        int* r = stackalloc int[4];
        Equal(1, ((delegate* unmanaged<int*, int*, int*, int>)Export("IntersectRect"))(r, a, b));
        Equal(5, r[0]);
        Equal(6, r[1]);
        Equal(10, r[2]);
        Equal(10, r[3]);
        Equal(1, ((delegate* unmanaged<int*, int*, int*, int>)Export("UnionRect"))(r, a, b));
        Equal(0, r[0]);
        Equal(20, r[3]);
        b[0] = 10; // only touching
        Equal(0, ((delegate* unmanaged<int*, int*, int*, int>)Export("IntersectRect"))(r, a, b));
        Equal(1, ((delegate* unmanaged<int*, int>)Export("IsRectEmpty"))(r));
        Equal(1, ((delegate* unmanaged<int*, long, int>)Export("PtInRect"))(a, (9L << 32) | 9));
        Equal(0, ((delegate* unmanaged<int*, long, int>)Export("PtInRect"))(a, (9L << 32) | 10));
        Equal(1, ((delegate* unmanaged<int*, int, int, int>)Export("OffsetRect"))(a, 3, -2));
        Equal(1, ((delegate* unmanaged<int*, int, int, int>)Export("InflateRect"))(a, 1, 1));
        Equal(2, a[0]);
        Equal(-3, a[1]);
        Equal(14, a[2]);
        Equal(9, a[3]);
        Equal(1, ((delegate* unmanaged<int*, int*, int>)Export("CopyRect"))(r, a));
        Equal(1, ((delegate* unmanaged<int*, int*, int>)Export("EqualRect"))(r, a));

        // Window properties, by name and by atom, on a window of the layer.
        IntPtr hwnd = CreateGlowWindow("WpfNtGlow+" + Guid.NewGuid(), IntPtr.Zero);
        var setProp = (delegate* unmanaged<IntPtr, char*, IntPtr, int>)Export("SetPropW");
        var getProp = (delegate* unmanaged<IntPtr, char*, IntPtr>)Export("GetPropW");
        var removeProp = (delegate* unmanaged<IntPtr, char*, IntPtr>)Export("RemovePropW");
        fixed (char* name = "WpfNt.Test.Property")
        {
            Equal(IntPtr.Zero, getProp(hwnd, name));
            Equal(1, setProp(hwnd, name, (IntPtr)42));
            Equal(1, setProp(hwnd, (char*)0xC123, (IntPtr)43));
            Equal((IntPtr)42, getProp(hwnd, name));
            Equal((IntPtr)43, getProp(hwnd, (char*)0xC123));
            Equal((IntPtr)42, removeProp(hwnd, name));
            Equal(IntPtr.Zero, getProp(hwnd, name));
            Equal(0, setProp((IntPtr)0x7654321, name, (IntPtr)1));
        }

        // GetWindowInfo: the rectangles and styles GetWindowRect and GetWindowLong give.
        ((delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, uint, int>)Export("SetWindowPos"))(hwnd, IntPtr.Zero, 30, 40, 50, 60, 0);
        byte* info = stackalloc byte[60];
        *(uint*)info = 60;
        Equal(1, ((delegate* unmanaged<IntPtr, byte*, int>)Export("GetWindowInfo"))(hwnd, info));
        Equal(30, *(int*)(info + 4));
        Equal(40, *(int*)(info + 8));
        Equal(80, *(int*)(info + 12));
        Equal(100, *(int*)(info + 16));
        Equal(0x86000000u, *(uint*)(info + 36));
        Equal(0x00080080u, *(uint*)(info + 40));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("DestroyWindow"))(hwnd));

        // Documented defaults of the libraries' other imports: each binds and says "not here".
        Equal(1, ((delegate* unmanaged<int>)Export("ReleaseCapture"))());
        Equal(1, ((delegate* unmanaged<byte*, int>)Export("TrackMouseEvent"))(null));
        Equal(1, ((delegate* unmanaged<int*, uint, int, int>)Export("AdjustWindowRect"))(a, 0, 0));
        Equal(0, ((delegate* unmanaged<uint, byte*, int>)Export("Shell_NotifyIconW"))(0, null));
        Equal(0, ((delegate* unmanaged<int, int>)Export("#135"))(1));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("ImageList_Destroy"))(IntPtr.Zero));
        Equal(0, ((delegate* unmanaged<byte*, int>)Export("ChooseColorW"))(null));
        Equal(15700, ((delegate* unmanaged<int*, char*, int>)Export("GetCurrentPackageFullName"))(null, null));
        Equal(0, ((delegate* unmanaged<IntPtr, int>)Export("DwmInvalidateIconicBitmaps"))(IntPtr.Zero));
        Equal(0, ((delegate* unmanaged<uint, uint, byte*, char*, int, uint, int>)Export("ToUnicode"))(65, 0, null, null, 0, 0));
        True((uint)((delegate* unmanaged<int, uint>)Export("GetSysColor"))(5) <= 0x00FFFFFF, "a COLORREF"); // COLOR_WINDOW

        // The libraries the layer answers for now include msimg32, comctl32 and comdlg32.
        True(WpfNt.Win32Compat.Win32Compat.Libraries.Contains("msimg32") && WpfNt.Win32Compat.Win32Compat.Libraries.Contains("comctl32") && WpfNt.Win32Compat.Win32Compat.Libraries.Contains("comdlg32"), "the libraries");
    }

    [Test]
    public void TitleBarDrag_ReleaseCaptureAndNcLButtonDown_MoveTheWindowAndReleaseTheButton()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var releaseCapture = (delegate* unmanaged<int>)Export("ReleaseCapture");
        var getCapture = (delegate* unmanaged<IntPtr>)Export("GetCapture");
        var sendMessage = (delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW");

        // MahApps.Metro's title bar: a thumb that captures the mouse and, once dragged, calls ReleaseCapture and sends
        // the window WM_NCLBUTTONDOWN with HTCAPTION. MahApps.Metro 3.0.0-rc0516 reads the handle from Window's internal
        // CriticalHandle by reflection (WPF's name for it in .NET 8).
        PropertyInfo? criticalHandle = typeof(Window).GetProperty("CriticalHandle", BindingFlags.NonPublic | BindingFlags.Instance);
        True(criticalHandle is not null, "Window.CriticalHandle");
        var caption = new Border { Height = 40, Background = Brushes.SeaGreen, VerticalAlignment = VerticalAlignment.Top };
        int ups = 0, sent = 0;
        IntPtr captureBefore = IntPtr.Zero, handle = IntPtr.Zero;
        caption.MouseLeftButtonDown += (_, _) => caption.CaptureMouse();
        caption.MouseLeftButtonUp += (_, _) => ups++;
        caption.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || !caption.IsMouseCaptured)
            {
                return;
            }

            Window owner = Window.GetWindow(caption)!;
            handle = (IntPtr)criticalHandle!.GetValue(owner)!;
            captureBefore = getCapture();
            releaseCapture();
            sent++;
            sendMessage(handle, 0x00A1, 2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
        };
        var window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 300, Height = 200, Left = 100, Top = 80, Background = Brushes.White, Content = new Grid { Children = { caption } } };
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Equal(new WindowInteropHelper(window).Handle, (IntPtr)criticalHandle!.GetValue(window)!);
        Equal(new PixelPoint(100, 80), host.ScreenPosition);

        host.MouseMove(50, 20);
        host.MouseDown(50, 20);
        True(caption.IsMouseCaptured, "the caption has the capture");
        host.MouseMove(60, 25);
        Equal(1, sent);
        Equal(host.Handle, handle);
        Equal(host.Handle, captureBefore);
        True(!caption.IsMouseCaptured, "ReleaseCapture released WPF's capture");

        // The headless platform has no move of its own: the window follows the pointer from here, as for DragMove.
        host.MouseMove(80, 50);
        Equal(new PixelPoint(120, 105), host.ScreenPosition);
        Equal(1, sent); // WPF gets no pointer moves during the move
        host.MouseUp(80, 50);
        Equal(MouseButtonState.Released, Mouse.LeftButton);
        True(!host.HasCapture, "the capture ends with the move");
        host.MouseMove(90, 60);
        Equal(new PixelPoint(120, 105), host.ScreenPosition);
        Equal(1, sent);

        // Sent while no button is down in the window (a library that sends it out of turn): nothing moves.
        sendMessage(handle, 0x00A1, 2, IntPtr.Zero);
        host.MouseMove(120, 90);
        Equal(new PixelPoint(120, 105), host.ScreenPosition);
        Equal(1, releaseCapture()); // nothing captured: still succeeds
        window.Close();
    }
}
