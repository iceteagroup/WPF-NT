// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Interop;
using WpfNt.Platform.Windowing;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Compatibility phase 2 (docs/COMPATIBILITY.md): a platform window's presentation source is an <c>HwndSource</c>
/// (casts, <c>FromHwnd</c>, hooks that get synthesized window messages, an <c>HwndTarget</c>), the window rectangle with
/// the system frame, activation and attention, the input method's IMM32 view, and GDI memory bitmaps and cursors.
/// </summary>
public sealed unsafe class HwndSourceCompatTests : ModernTest
{
    private sealed class MessageLog
    {
        public readonly List<(int Message, IntPtr WParam, IntPtr LParam)> Messages = new();
        public Func<int, IntPtr, IntPtr, (bool Handled, IntPtr Result)>? Handler;

        public IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            Messages.Add((msg, wParam, lParam));
            if (Handler?.Invoke(msg, wParam, lParam) is { Handled: true } answer)
            {
                handled = true;
                return answer.Result;
            }

            return IntPtr.Zero;
        }

        public bool Has(int message) => Messages.Any(m => m.Message == message);

        public int Count(int message) => Messages.Count(m => m.Message == message);

        public int IndexOf(int message) => Messages.FindIndex(m => m.Message == message);
    }

    private (HeadlessWindow Headless, Window Window, HwndSource Source, MessageLog Log) HostWithHook(FrameworkElement content, double width = 300, double height = 200)
    {
        HeadlessWindow headless = Host(content, width, height);
        Window window = Window.GetWindow(content);
        var source = (HwndSource)PresentationSource.FromVisual(content);
        var log = new MessageLog();
        source.AddHook(log.Hook);
        return (headless, window, source, log);
    }

    [Test]
    public void PresentationSource_IsAnHwndSource_FromHwnd_CompositionTarget()
    {
        var content = new Border();
        HeadlessWindow headless = Host(content, 300, 200);
        Window window = Window.GetWindow(content);
        PresentationSource presentation = PresentationSource.FromVisual(content);
        True(presentation is HwndSource, $"{presentation?.GetType().FullName} is an HwndSource");
        var source = (HwndSource)presentation;
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        Equal(headless.Handle, source.Handle);
        Equal(hwnd, source.Handle);
        Equal(hwnd, source.CreateHandleRef().Handle);
        True(ReferenceEquals(source, HwndSource.FromHwnd(hwnd)), "FromHwnd");
        True(HwndSource.FromHwnd((IntPtr)0x7FFF1234) is null);
        True(ReferenceEquals(window, source.RootVisual));
        True(!source.IsDisposed);

        // The composition target is an HwndTarget, the same object as PresentationSource.CompositionTarget.
        HwndTarget target = source.CompositionTarget;
        True(target is not null);
        True(ReferenceEquals(target, ((PresentationSource)source).CompositionTarget));
        Near(headless.Scale, target.TransformToDevice.M11);
        Near(1 / headless.Scale, target.TransformFromDevice.M22);
        Equal(RenderMode.Default, target.RenderMode);
        target.RenderMode = RenderMode.SoftwareOnly;
        Equal(RenderMode.SoftwareOnly, target.RenderMode);
        Color background = target.BackgroundColor;
        target.BackgroundColor = Colors.Red;
        Equal(Colors.Red, target.BackgroundColor);
        target.BackgroundColor = background;
        True(!source.UsesPerPixelOpacity);

        // SizeToContent goes to the platform source.
        Equal(window.SizeToContent, source.SizeToContent);

        // IWin32Window (WinForms interop, third-party owners) and the keyboard sink.
        Equal(hwnd, ((IWin32Window)source).Handle);
        True(source is IKeyboardInputSink);

        // Disposed and WM_DESTROY when the window closes; FromHwnd forgets it.
        var log = new MessageLog();
        source.AddHook(log.Hook);
        int disposed = 0;
        source.Disposed += (_, _) => disposed++;
        window.Close();
        DoEvents();
        Equal(1, disposed);
        True(log.Has(0x0002), "WM_DESTROY");
        True(log.Has(0x0082), "WM_NCDESTROY");
        True(source.IsDisposed);
        True(HwndSource.FromHwnd(hwnd) is null);
        True(source.CompositionTarget is null);
        CloseWindows();
    }

    [Test]
    public void Popups_AreHwndSources_Too()
    {
        var content = new Border();
        Host(content, 300, 200);
        var child = new Border { Width = 40, Height = 20 };
        var popup = new System.Windows.Controls.Primitives.Popup { PlacementTarget = content, Child = child };
        popup.IsOpen = true;
        DoEvents();
        var source = PresentationSource.FromVisual(child) as HwndSource;
        True(source is not null, "the popup's source is an HwndSource");
        True(source.Handle != IntPtr.Zero);
        True(ReferenceEquals(source, HwndSource.FromHwnd(source.Handle)));
        popup.IsOpen = false;
        DoEvents();
        CloseWindows();
    }

    [Test]
    public void Hooks_GetSizeMoveDpiAndStateMessages()
    {
        var content = new Border();
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(content);

        headless.UserResize(400, 260);
        DoEvents();
        var size = log.Messages.LastOrDefault(m => m.Message == 0x0005);
        Equal(0x0005, size.Message);
        Equal(400, (int)size.LParam & 0xFFFF);
        Equal(260, ((int)size.LParam >> 16) & 0xFFFF);
        Equal(IntPtr.Zero, size.WParam);
        True(log.IndexOf(0x0046) >= 0 && log.IndexOf(0x0047) > log.IndexOf(0x0046), "WM_WINDOWPOSCHANGING, then CHANGED");

        log.Messages.Clear();
        headless.UserMove(30, 40);
        DoEvents();
        var move = log.Messages.LastOrDefault(m => m.Message == 0x0003);
        Equal(0x0003, move.Message);
        Equal(30, (short)((int)move.LParam & 0xFFFF));
        Equal(40, (short)(((int)move.LParam >> 16) & 0xFFFF));
        True(log.Has(0x0047), "WM_WINDOWPOSCHANGED");

        // A scale change: WM_DPICHANGED with the new DPI in both words, and HwndSource.DpiChanged.
        log.Messages.Clear();
        double oldScale = headless.Scale;
        DpiScale? newDpi = null;
        source.DpiChanged += (_, e) => newDpi = e.NewDpi;
        headless.ChangeScale(oldScale * 2);
        DoEvents();
        var dpi = log.Messages.FirstOrDefault(m => m.Message == 0x02E0);
        Equal(0x02E0, dpi.Message);
        Equal((int)Math.Round(96 * oldScale * 2), (int)dpi.WParam & 0xFFFF);
        True(newDpi is { } d && Math.Abs(d.DpiScaleX - (oldScale * 2)) < 0.01, "DpiChanged");
        headless.ChangeScale(oldScale);
        DoEvents();

        // The user maximizes: WM_SYSCOMMAND(SC_MAXIMIZE) as a notification, WM_GETMINMAXINFO, WM_SIZE(SIZE_MAXIMIZED).
        log.Messages.Clear();
        window.WindowState = WindowState.Maximized;
        DoEvents();
        if (log.Has(0x0112))
        {
            True(log.Messages.Any(m => m.Message == 0x0112 && (int)m.WParam == 0xF030), "SC_MAXIMIZE");
            True(log.Has(0x0024), "WM_GETMINMAXINFO");
            True(log.Messages.Any(m => m.Message == 0x0005 && m.WParam == 2), "SIZE_MAXIMIZED");
        }

        window.WindowState = WindowState.Normal;
        DoEvents();
        CloseWindows();
    }

    [Test]
    public void Hooks_GetActivationMessages_InWin32Order()
    {
        var content = new Border();
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(content);
        headless.Activate(false);
        DoEvents();
        log.Messages.Clear();

        headless.Activate(true);
        DoEvents();
        int activate = log.IndexOf(0x0006), ncActivate = log.IndexOf(0x0086), setFocus = log.IndexOf(0x0007);
        True(activate >= 0 && ncActivate >= 0 && setFocus >= 0, "WM_NCACTIVATE, WM_ACTIVATE, WM_SETFOCUS");
        True(ncActivate < activate && activate < setFocus, "in Win32's order");
        Equal((IntPtr)1, log.Messages[activate].WParam); // WA_ACTIVE
        Equal(source.Handle, Win32Handles.ForegroundWindow);

        log.Messages.Clear();
        headless.Activate(false);
        DoEvents();
        True(log.Messages.Any(m => m.Message == 0x0006 && m.WParam == IntPtr.Zero), "WA_INACTIVE");
        True(log.Has(0x0008), "WM_KILLFOCUS");
        True(log.Messages.Any(m => m.Message == 0x001C && m.WParam == IntPtr.Zero), "WM_ACTIVATEAPP(FALSE) when no window of the application is active");
        log.Messages.Clear();
        headless.Activate(true);
        DoEvents();
        True(log.Messages.Any(m => m.Message == 0x001C && m.WParam == (IntPtr)1), "WM_ACTIVATEAPP(TRUE)");
        CloseWindows();
    }

    [Test]
    public void Hooks_HandlingWmClose_KeepsTheWindowOpen()
    {
        var content = new Border();
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(content);
        bool keep = true;
        log.Handler = (msg, w, l) => (msg == 0x0010 && keep, IntPtr.Zero);
        True(!headless.RequestClose(), "a hook handled WM_CLOSE");
        DoEvents();
        True(window.IsVisible);
        True(log.Messages.Any(m => m.Message == 0x0112 && (int)m.WParam == 0xF060), "WM_SYSCOMMAND(SC_CLOSE) first");
        keep = false;
        headless.RequestClose(); // the Window closes itself (Closing, then Close)
        DoEvents();
        True(!window.IsVisible);
        CloseWindows();
    }

    [Test]
    public void Hooks_RemoveHook_StopsMessages()
    {
        var content = new Border();
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(content);
        source.RemoveHook(log.Hook);
        log.Messages.Clear();
        headless.UserResize(350, 210);
        DoEvents();
        Equal(0, log.Messages.Count);
        CloseWindows();
    }

    private static IntPtr Export(string name)
    {
        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");
        return NativeLibrary.GetExport(NativeLayer.Handle, name);
    }

    [Test]
    public void Native_SendAndPostMessage_ReachTheHooks()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var content = new Border();
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(content);
        uint custom;
        fixed (char* name = "WpfNt.Test.Message")
        {
            custom = ((delegate* unmanaged<char*, uint>)Export("RegisterWindowMessageW"))(name);
        }

        True(custom >= 0xC000, "a registered message");
        fixed (char* name = "WPFNT.TEST.MESSAGE")
        {
            Equal(custom, ((delegate* unmanaged<char*, uint>)Export("RegisterWindowMessageW"))(name));
        }

        log.Handler = (msg, w, l) => ((uint)msg == custom || msg == 0x8001, (IntPtr)(w + 1));
        var sendMessage = (delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW");
        Equal((IntPtr)42, sendMessage(source.Handle, custom, (IntPtr)41, IntPtr.Zero));
        Equal((IntPtr)8, sendMessage(source.Handle, 0x8001, (IntPtr)7, IntPtr.Zero)); // WM_APP + 1

        log.Messages.Clear();
        Equal(1, ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, int>)Export("PostMessageW"))(source.Handle, 0x8001, (IntPtr)3, IntPtr.Zero));
        True(!log.Has(0x8001), "posted: later");
        DoEvents();
        True(log.Has(0x8001), "posted: delivered on the window's thread");

        // A hook that handles WM_CLOSE sent by an application keeps the window; unhandled, it closes.
        log.Handler = (msg, w, l) => (msg == 0x0010, IntPtr.Zero);
        sendMessage(source.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
        DoEvents();
        True(window.IsVisible);
        log.Handler = null;
        sendMessage(source.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
        DoEvents();
        True(!window.IsVisible);
        CloseWindows();
    }

    [Test]
    public void Native_WindowRect_IncludesTheFrame_ClientMappingConsistent()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var content = new Border();
        HeadlessWindow headless = Host(content, 300, 200);
        IntPtr hwnd = new WindowInteropHelper(Window.GetWindow(content)).Handle;
        headless.FrameExtents = new PlatformFrameExtents(4, 30, 6, 8);
        PixelPoint origin = headless.ScreenPosition;
        PixelSize client = headless.ClientSize;

        int* r = stackalloc int[4];
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect"))(hwnd, r));
        Equal(origin.X - 4, r[0]);
        Equal(origin.Y - 30, r[1]);
        Equal(origin.X + client.Width + 6, r[2]);
        Equal(origin.Y + client.Height + 8, r[3]);
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("GetClientRect"))(hwnd, r));
        Equal(client.Width, r[2]);

        // ClientToScreen: the client origin (inside the frame), ScreenToClient back.
        int* p = stackalloc int[2];
        p[0] = 0;
        p[1] = 0;
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("ClientToScreen"))(hwnd, p));
        Equal(origin.X, p[0]);
        Equal(origin.Y, p[1]);
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("ScreenToClient"))(hwnd, p));
        Equal(0, p[0]);

        // DWMWA_EXTENDED_FRAME_BOUNDS is the window rectangle too.
        Equal(0, ((delegate* unmanaged<IntPtr, uint, int*, uint, int>)Export("DwmGetWindowAttribute"))(hwnd, 9, r, 16));
        Equal(origin.Y - 30, r[1]);

        // SetWindowPos takes the window rectangle: the client area lands inside the frame.
        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, uint, int>)Export("SetWindowPos"))(hwnd, IntPtr.Zero, 100, 100, 410, 338, 0x4));
        DoEvents();
        Equal(new PixelPoint(104, 130), headless.ScreenPosition);
        Equal(new PixelSize(400, 300), headless.ClientSize);
        headless.FrameExtents = null;
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect"))(hwnd, r));
        Equal(104, r[0]);
        CloseWindows();
    }

    private static readonly List<(uint Event, IntPtr Hwnd)> s_winEvents = new();

    [UnmanagedCallersOnly]
    private static void OnWinEvent(IntPtr hook, uint winEvent, IntPtr hwnd, int obj, int child, uint thread, uint time) => s_winEvents.Add((winEvent, hwnd));

    [Test]
    public void Native_Activation_Attention_WinEvents()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var first = new Border();
        HeadlessWindow headless = Host(first, 300, 200);
        Window window = Window.GetWindow(first);
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        var second = new Window { Width = 100, Height = 80, Content = new Border(), ShowActivated = false };
        second.Show();
        DoEvents();
        IntPtr other = new WindowInteropHelper(second).Handle;

        ((delegate* unmanaged<IntPtr, int>)Export("SetForegroundWindow"))(hwnd);
        DoEvents();
        s_winEvents.Clear();
        IntPtr hook = ((delegate* unmanaged<uint, uint, IntPtr, IntPtr, uint, uint, uint, IntPtr>)Export("SetWinEventHook"))(
            3, 3, IntPtr.Zero, (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, int, int, uint, uint, void>)&OnWinEvent, 0, 0, 0);
        True(hook != IntPtr.Zero);

        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("SetForegroundWindow"))(other));
        DoEvents();
        Equal(other, ((delegate* unmanaged<IntPtr>)Export("GetForegroundWindow"))());
        Equal(other, ((delegate* unmanaged<IntPtr>)Export("GetActiveWindow"))());
        True(s_winEvents.Any(e => e.Event == 3 && e.Hwnd == other), "EVENT_SYSTEM_FOREGROUND");

        Equal(other, ((delegate* unmanaged<IntPtr, IntPtr>)Export("SetActiveWindow"))(hwnd));
        DoEvents();
        Equal(hwnd, ((delegate* unmanaged<IntPtr>)Export("GetForegroundWindow"))());
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("BringWindowToTop"))(other));
        DoEvents();
        Equal(1, ((delegate* unmanaged<uint, uint, int, int>)Export("AttachThreadInput"))(1, 2, 1));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("UnhookWinEvent"))(hook));
        s_winEvents.Clear();
        ((delegate* unmanaged<IntPtr, int>)Export("SetForegroundWindow"))(hwnd);
        DoEvents();
        Equal(0, s_winEvents.Count);

        // FlashWindowEx: the platform's attention request while the window is not active; FLASHW_STOP ends it.
        headless.Activate(false);
        DoEvents();
        byte* info = stackalloc byte[32];
        new Span<byte>(info, 32).Clear();
        *(uint*)info = 32;
        *(IntPtr*)(info + 8) = hwnd;
        *(uint*)(info + 16) = 3 | 0xC; // FLASHW_ALL | FLASHW_TIMERNOFG
        Equal(0, ((delegate* unmanaged<byte*, int>)Export("FlashWindowEx"))(info));
        True(headless.DemandsAttention);
        *(uint*)(info + 16) = 0; // FLASHW_STOP
        ((delegate* unmanaged<byte*, int>)Export("FlashWindowEx"))(info);
        True(!headless.DemandsAttention);
        second.Close();
        CloseWindows();
    }

    [Test]
    public void Ime_CompositionMessages_CompositionString_HandledResult()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var target = new Border { Focusable = true, Background = Brushes.White };
        (HeadlessWindow headless, Window window, HwndSource source, MessageLog log) = HostWithHook(target);
        target.Focus();
        string typed = string.Empty;
        target.TextInput += (_, e) => typed += e.Text;
        DoEvents();

        var getContext = (delegate* unmanaged<IntPtr, IntPtr>)Export("ImmGetContext");
        var getString = (delegate* unmanaged<IntPtr, int, char*, int, int>)Export("ImmGetCompositionStringW");
        IntPtr himc = getContext(source.Handle);
        True(himc != IntPtr.Zero);
        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, int>)Export("ImmReleaseContext"))(source.Handle, himc));

        string? seenComposition = null;
        log.Handler = (msg, w, l) =>
        {
            if (msg == 0x010F && ((int)l & 0x8) != 0)
            {
                char[] buffer = new char[16];
                fixed (char* b = buffer)
                {
                    int bytes = ((delegate* unmanaged<IntPtr, int, char*, int, int>)Export("ImmGetCompositionStringW"))(himc, 0x8, b, 32);
                    seenComposition = new string(b, 0, bytes / 2);
                }
            }

            return (false, IntPtr.Zero);
        };

        headless.StartComposition();
        headless.Compose("nih", 3);
        DoEvents();
        True(log.Has(0x010D), "WM_IME_STARTCOMPOSITION");
        Equal("nih", seenComposition);
        Equal(6, getString(himc, 0x8, null, 0));
        Equal(3, getString(himc, 0x80, null, 0)); // GCS_CURSORPOS
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("ImmGetOpenStatus"))(himc));

        // ImmSetCompositionWindow: the platform's text input area (client device pixels).
        int* form = stackalloc int[7];
        form[0] = 2; // CFS_POINT
        form[1] = 40;
        form[2] = 50;
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("ImmSetCompositionWindow"))(himc, form));
        True(headless.TextInputArea is { X: 40, Y: 50 }, $"{headless.TextInputArea}");

        // Unhandled result: WPF gets the text.
        headless.CommitComposition("你");
        DoEvents();
        True(log.Has(0x010E), "WM_IME_ENDCOMPOSITION");
        Equal("你", typed);
        char* result = stackalloc char[8];
        Equal(2, getString(himc, 0x800, result, 16));
        Equal('你', result[0]);

        // A hook that handles the result takes it: WPF does not get it.
        log.Handler = (msg, w, l) => (msg == 0x010F && ((int)l & 0x800) != 0, IntPtr.Zero);
        headless.StartComposition();
        headless.Compose("ha");
        headless.CommitComposition("好");
        DoEvents();
        Equal("你", typed);

        // ImmNotifyIME(NI_COMPOSITIONSTR, CPS_COMPLETE) commits the composition in progress.
        log.Handler = null;
        headless.StartComposition();
        headless.Compose("ma");
        DoEvents();
        int ended = headless.CompositionsEnded;
        Equal(1, ((delegate* unmanaged<IntPtr, int, int, int, int>)Export("ImmNotifyIME"))(himc, 0x15, 1, 0));
        DoEvents();
        True(headless.CompositionsEnded > ended, "the platform's input method forgets it");
        Equal("你ma", typed);

        // Contexts: create, associate (zero disables), restore.
        IntPtr created = ((delegate* unmanaged<IntPtr>)Export("ImmCreateContext"))();
        Equal(himc, ((delegate* unmanaged<IntPtr, IntPtr, IntPtr>)Export("ImmAssociateContext"))(source.Handle, IntPtr.Zero));
        Equal(IntPtr.Zero, getContext(source.Handle));
        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, uint, int>)Export("ImmAssociateContextEx"))(source.Handle, IntPtr.Zero, 0x10));
        Equal(himc, getContext(source.Handle));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("ImmDestroyContext"))(created));
        IntPtr manager = (IntPtr)1;
        Equal(unchecked((int)0x80004001), ((delegate* unmanaged<IntPtr*, int>)Export("TF_CreateThreadMgr"))(&manager));
        Equal(IntPtr.Zero, manager);
        CloseWindows();
    }

    [Test]
    public void InputMethod_WpfPaths_WorkOnPlatformWindows()
    {
        var box = new TextBox();
        Host(box, 300, 100);
        box.Focus();
        DoEvents();
        _ = InputMethod.Current.ImeState;
        InputMethod.Current.ImeState = InputMethodState.On;
        _ = InputMethod.Current.ImeConversionMode;
        _ = InputMethod.Current.ImeSentenceMode;
        InputMethod.SetIsInputMethodEnabled(box, false);
        DoEvents();
        InputMethod.SetIsInputMethodEnabled(box, true);
        InputMethod.SetPreferredImeState(box, InputMethodState.Off);
        DoEvents();
        box.Focus();
        DoEvents();
        CloseWindows();
    }

    [Test]
    public void Gdi_MemoryDCs_DibSections_BitBlt_Icons()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var createDC = (delegate* unmanaged<IntPtr, IntPtr>)Export("CreateCompatibleDC");
        var selectObject = (delegate* unmanaged<IntPtr, IntPtr, IntPtr>)Export("SelectObject");
        var deleteObject = (delegate* unmanaged<IntPtr, int>)Export("DeleteObject");
        var deleteDC = (delegate* unmanaged<IntPtr, int>)Export("DeleteDC");
        var bitBlt = (delegate* unmanaged<IntPtr, int, int, int, int, IntPtr, int, int, uint, int>)Export("BitBlt");
        var createDib = (delegate* unmanaged<IntPtr, byte*, uint, void**, IntPtr, uint, IntPtr>)Export("CreateDIBSection");
        var getDIBits = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, byte*, byte*, uint, int>)Export("GetDIBits");
        var getObject = (delegate* unmanaged<IntPtr, int, byte*, int>)Export("GetObjectW");

        IntPtr screen = ((delegate* unmanaged<IntPtr, IntPtr>)Export("GetDC"))(IntPtr.Zero);
        IntPtr source = createDC(screen), target = createDC(screen);
        True(source != IntPtr.Zero && target != IntPtr.Zero);

        // A 4 x 3 top-down 32-bit DIB section the application writes directly.
        byte* info = stackalloc byte[44];
        new Span<byte>(info, 44).Clear();
        *(int*)info = 40;
        *(int*)(info + 4) = 4;
        *(int*)(info + 8) = -3;
        *(ushort*)(info + 12) = 1;
        *(ushort*)(info + 14) = 32;
        void* bits;
        IntPtr dib = createDib(screen, info, 0, &bits, IntPtr.Zero, 0);
        True(dib != IntPtr.Zero && bits is not null);
        uint* pixels = (uint*)bits;
        for (int i = 0; i < 12; i++)
        {
            pixels[i] = 0xFF000000u | (uint)(i * 0x10);
        }

        byte* bitmapInfo = stackalloc byte[32];
        Equal(32, getObject(dib, 32, bitmapInfo));
        Equal(4, *(int*)(bitmapInfo + 4));
        Equal(3, *(int*)(bitmapInfo + 8));
        Equal(32, *(ushort*)(bitmapInfo + 18));
        Equal((IntPtr)bits, *(IntPtr*)(bitmapInfo + 24));

        IntPtr compatible = ((delegate* unmanaged<IntPtr, int, int, IntPtr>)Export("CreateCompatibleBitmap"))(screen, 4, 3);
        IntPtr oldSource = selectObject(source, dib), oldTarget = selectObject(target, compatible);
        True(oldSource != IntPtr.Zero && oldTarget != IntPtr.Zero, "the stock bitmaps");
        Equal(1, bitBlt(target, 1, 1, 2, 2, source, 0, 0, 0x00CC0020)); // SRCCOPY
        Equal(0, deleteObject(compatible), "selected: not deleted");

        // Read the copy back bottom-up (positive height), 32 bits.
        byte* read = stackalloc byte[44];
        new Span<byte>(read, 44).Clear();
        *(int*)read = 40;
        Equal(3, getDIBits(target, compatible, 0, 3, null, read, 0));
        Equal(4, *(int*)(read + 4));
        uint* back = stackalloc uint[12];
        *(ushort*)(read + 14) = 32;
        Equal(3, getDIBits(target, compatible, 0, 3, (byte*)back, read, 0));
        // Row 1 (from the top) is row 1 from the bottom too in a 3-row bitmap: pixel (1,1) is source (0,0).
        Equal(pixels[0], back[(1 * 4) + 1]);
        Equal(pixels[5], back[(0 * 4) + 2]); // (2,2) from the top is the bottom row: source (1,1)
        Equal(0u, back[0] & 0xFFFFFF);

        // A cursor from the DIB (alpha) and a mask: its image is registered for WPF's Cursor of the handle.
        IntPtr mask = ((delegate* unmanaged<int, int, uint, uint, byte*, IntPtr>)Export("CreateBitmap"))(4, 3, 1, 1, null);
        byte* iconInfo = stackalloc byte[32];
        new Span<byte>(iconInfo, 32).Clear();
        *(int*)(iconInfo + 4) = 1;
        *(int*)(iconInfo + 8) = 2;
        *(IntPtr*)(iconInfo + 16) = mask;
        *(IntPtr*)(iconInfo + 24) = dib;
        IntPtr cursor = ((delegate* unmanaged<byte*, IntPtr>)Export("CreateIconIndirect"))(iconInfo);
        True(cursor != IntPtr.Zero);
        byte[] file = Win32Handles.CursorImageOf(cursor);
        True(file is { Length: > 22 } && file[2] == 2, "a .cur file");
        var image = new PlatformCursorImage(file, scaleWithDpi: false);
        Equal(1, image.Info.Frames.Count);
        Equal(1, image.Info.Frames[0].HotspotX);
        Equal(2, image.Info.Frames[0].HotspotY);
        new Span<byte>(iconInfo, 32).Clear();
        Equal(1, ((delegate* unmanaged<IntPtr, byte*, int>)Export("GetIconInfo"))(cursor, iconInfo));
        Equal(1, *(int*)(iconInfo + 4));
        IntPtr colorCopy = *(IntPtr*)(iconInfo + 24);
        True(colorCopy != IntPtr.Zero && colorCopy != dib);
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("DestroyCursor"))(cursor));
        True(Win32Handles.CursorImageOf(cursor) is null);

        selectObject(source, oldSource);
        selectObject(target, oldTarget);
        Equal(1, deleteObject(compatible));
        Equal(1, deleteObject(dib));
        Equal(1, deleteObject(mask));
        Equal(1, deleteObject(colorCopy));
        Equal(1, deleteObject(*(IntPtr*)(iconInfo + 16)));
        Equal(1, deleteDC(source));
        Equal(1, deleteDC(target));
        True(((delegate* unmanaged<IntPtr, IntPtr, IntPtr>)Export("LoadCursorW"))(IntPtr.Zero, (IntPtr)32512) != IntPtr.Zero, "IDC_ARROW");
    }
}
