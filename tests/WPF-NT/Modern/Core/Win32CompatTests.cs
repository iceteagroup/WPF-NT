// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Interop;
using WpfNt.Platform.Windowing;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Win32 compatibility layer (docs/COMPATIBILITY.md): which imports it resolves, the pseudo handles shared with
/// WPF NT (Win32Handles), and its native exports called as an application calls them, against the headless screens.
/// </summary>
public sealed unsafe class Win32CompatTests : ModernTest
{
    // ---- The resolver's decision ----------------------------------------------------------------------------------

    [Test]
    public void Resolver_ApplicationAssemblies_Win32LibraryNames()
    {
        if (OperatingSystem.IsWindows())
        {
            True(!Win32Compat.Win32Compat.ShouldResolve(typeof(Win32CompatTests).Assembly, "user32"), "never on Windows");
            return;
        }

        // An application assembly (this test assembly is WPF NT's own, WpfNt.*, so a dynamic one stands in).
        Assembly app = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("MyWpfApp"), AssemblyBuilderAccess.Run);
        foreach (string name in new[] { "user32", "user32.dll", "USER32.DLL", "User32", "kernel32", "gdi32.dll", "shcore", "dwmapi", "imm32", "uxtheme", "shell32", "ole32", "advapi32", "ntdll.dll" })
        {
            True(Win32Compat.Win32Compat.ShouldResolve(app, name), name);
        }

        foreach (string name in new[] { "libc", "libX11.so.6", "user32x", "msvcrt", "WebView2Loader.dll", "", "Microsoft.Data.SqlClient.SNI.dll" })
        {
            True(!Win32Compat.Win32Compat.ShouldResolve(app, name), name);
        }

        Equal(0, Win32Compat.Win32Compat.LibraryIndex(@"C:\Windows\System32\user32.dll"));
    }

    [Test]
    public void Resolver_FrameworkAssemblies_AreNeverResolved()
    {
        // The runtime's own assemblies (System.Private.CoreLib, ...) and WPF NT's (by name, also next to an application).
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(object).Assembly, "user32"));
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(Marshal).Assembly, "kernel32"));
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(Window).Assembly, "user32"), "PresentationFramework");
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(UIElement).Assembly, "user32"), "PresentationCore");
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(System.Windows.Threading.Dispatcher).Assembly, "user32"), "WindowsBase");
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(PlatformServices).Assembly, "user32"), "WpfNt.Platform");
        True(!Win32Compat.Win32Compat.ShouldResolve(typeof(Win32Compat.Win32Compat).Assembly, "user32"), "WpfNt.Win32Compat");

        // Assemblies in a shared framework's folder (the desktop runtime: <root>/shared/Microsoft.WindowsDesktop.App/<v>).
        True(Win32Compat.Win32Compat.IsSharedFrameworkDirectory("/usr/share/dotnet/shared/Microsoft.WindowsDesktop.App/10.0.15"));
        True(Win32Compat.Win32Compat.IsSharedFrameworkDirectory("/opt/wpfnt/shared/Microsoft.WindowsDesktop.App/8.0.99/"));
        True(!Win32Compat.Win32Compat.IsSharedFrameworkDirectory("/home/user/apps/LINQPad"));
        True(!Win32Compat.Win32Compat.IsSharedFrameworkDirectory(AppContext.BaseDirectory));

        // Dynamic assemblies and assemblies loaded from memory are the application's.
        AssemblyBuilder dynamic = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Win32CompatDynamic"), AssemblyBuilderAccess.Run);
        True(Win32Compat.Win32Compat.ShouldResolve(dynamic, "user32") || OperatingSystem.IsWindows());
        True(!Win32Compat.Win32Compat.IsFrameworkAssembly(dynamic));
        True(Win32Compat.Win32Compat.IsFrameworkAssembly(typeof(Win32CompatTests).Assembly), "WpfNt.* is WPF NT's");
    }

    // ---- Monitors (pure) ------------------------------------------------------------------------------------------

    private static readonly Screen[] TwoScreens =
    [
        new Screen(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1.0, IsPrimary: true),
        new Screen(new PixelRect(1920, -200, 2560, 1440), new PixelRect(1920, -200, 2560, 1400), 1.5, IsPrimary: false),
    ];

    [Test]
    public void MonitorFromRect_OverlapNearestPrimaryNull()
    {
        Equal((IntPtr)1, Win32Handles.MonitorFromRect(TwoScreens, 10, 10, 200, 200));
        Equal((IntPtr)2, Win32Handles.MonitorFromRect(TwoScreens, 2000, 0, 2100, 100));
        // Straddling: the screen with the larger share.
        Equal((IntPtr)2, Win32Handles.MonitorFromRect(TwoScreens, 1900, 0, 2100, 100));
        Equal((IntPtr)1, Win32Handles.MonitorFromRect(TwoScreens, 1800, 0, 1940, 100));
        // Points (empty rectangles) on an edge belong to the screen they start.
        Equal((IntPtr)2, Win32Handles.MonitorFromRect(TwoScreens, 1920, 500, 1920, 500));
        // Off every screen: nearest (2), primary (1), or none (0).
        Equal((IntPtr)2, Win32Handles.MonitorFromRect(TwoScreens, 5000, 0, 5010, 10, defaultTo: 2));
        Equal((IntPtr)1, Win32Handles.MonitorFromRect(TwoScreens, 5000, 0, 5010, 10, defaultTo: 1));
        Equal(IntPtr.Zero, Win32Handles.MonitorFromRect(TwoScreens, 5000, 0, 5010, 10, defaultTo: 0));
        Equal((IntPtr)1, Win32Handles.MonitorFromRect(TwoScreens, -500, -500, -400, -400));
        Equal(1, Win32Handles.ScreenIndexFromMonitor((IntPtr)2, TwoScreens));
        Equal(-1, Win32Handles.ScreenIndexFromMonitor((IntPtr)3, TwoScreens));
        Equal(-1, Win32Handles.ScreenIndexFromMonitor(IntPtr.Zero, TwoScreens));
    }

    [Test]
    public void PseudoHandles_DeviceContexts_InputContexts_KeyboardLayouts()
    {
        IntPtr dc = Win32Handles.CreateDeviceContext((IntPtr)42);
        True(dc != IntPtr.Zero);
        True(Win32Handles.TryGetDeviceContext(dc, out IntPtr hwnd));
        Equal((IntPtr)42, hwnd);
        True(Win32Handles.ReleaseDeviceContext(dc));
        True(!Win32Handles.ReleaseDeviceContext(dc), "released once");
        Equal(Win32Handles.InputContextOf((IntPtr)7), Win32Handles.InputContextOf((IntPtr)7));
        True(Win32Handles.InputContextOf((IntPtr)7) != Win32Handles.InputContextOf((IntPtr)8));
        Equal((IntPtr)0x04090409, Win32Handles.KeyboardLayoutOf(new System.Globalization.CultureInfo("en-US")));
        Equal((IntPtr)0x04070407, Win32Handles.KeyboardLayoutOf(new System.Globalization.CultureInfo("de-DE")));
    }

    // ---- The handle table shared with WPF NT ----------------------------------------------------------------------

    [Test]
    public void WindowHandle_IsThePlatformWindowsHandle_AndRegistered()
    {
        var content = new Border();
        HeadlessWindow headless = Host(content, 300, 200);
        Window window = Window.GetWindow(content);
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        Equal(headless.Handle, hwnd);
        Equal(hwnd, new WindowInteropHelper(window).EnsureHandle());

        Win32Window win32 = Win32Handles.FromHwnd(hwnd);
        True(win32 is not null, "registered");
        True(win32.IsVisible);
        True(!win32.IsPopup);
        Equal(Win32Thread.CurrentThreadId, win32.ThreadId);
        Equal(new PixelRect(headless.ScreenPosition.X, headless.ScreenPosition.Y, headless.ClientSize.Width, headless.ClientSize.Height), win32.Bounds);

        // Title both ways (SetWindowText changes Window.Title).
        window.Title = "From WPF";
        Equal("From WPF", win32.Title);
        win32.Title = "From Win32";
        Equal("From Win32", window.Title);

        // Hidden and shown through the Window.
        True(win32.Show(Win32ShowCommand.Hide), "was visible");
        DoEvents();
        True(!window.IsVisible);
        True(!win32.IsVisible);
        True(!win32.Show(Win32ShowCommand.Show), "was hidden");
        DoEvents();
        True(window.IsVisible);

        // Moved and resized in device pixels: WPF's Left/Top/Width follow, as after WM_MOVE/WM_SIZE.
        win32.SetBounds(100, 120, 400, 250);
        DoEvents();
        Equal(new PixelRect(100, 120, 400, 250), win32.Bounds);
        Near(100 / headless.Scale, window.Left);
        Near(400 / headless.Scale, window.ActualWidth);

        window.Close();
        DoEvents();
        True(Win32Handles.FromHwnd(hwnd) is null, "unregistered when closed");
        Equal(IntPtr.Zero, new WindowInteropHelper(window).Handle);
        CloseWindows();
    }

    [Test]
    public void WindowHandle_OwnerAndPopups()
    {
        var content = new Border();
        Host(content, 300, 200);
        Window owner = Window.GetWindow(content);
        var dialog = new Window { Owner = owner, Width = 120, Height = 80, WindowStyle = WindowStyle.None, Content = new Border() };
        dialog.Show();
        DoEvents();
        IntPtr ownerHandle = new WindowInteropHelper(owner).Handle, dialogHandle = new WindowInteropHelper(dialog).Handle;
        Equal(ownerHandle, Win32Handles.FromHwnd(dialogHandle).Owner);
        Equal(IntPtr.Zero, Win32Handles.FromHwnd(ownerHandle).Owner);

        var button = new Button { Content = "x" };
        var popup = new Popup { PlacementTarget = content, Child = new Border { Width = 50, Height = 20, Child = button } };
        popup.IsOpen = true;
        DoEvents();
        Win32Window popupWindow = Win32Handles.Windows.LastOrDefault(w => w.IsPopup);
        True(popupWindow is not null && popupWindow.IsVisible, "the popup's window is registered");
        popup.IsOpen = false;
        dialog.Close();
        DoEvents();
        True(Win32Handles.FromHwnd(dialogHandle) is null);
        CloseWindows();
    }

    // ---- The native exports, called as an application calls them ---------------------------------------------------

    private static IntPtr Export(string name)
    {
        True(NativeLayer.TryLoad(), $"{NativeLayer.FileName} next to WpfNt.Win32Compat.dll");
        return NativeLibrary.GetExport(NativeLayer.Handle, name);
    }

    [Test]
    public void Native_EveryRealFunctionIsBound()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Export("GetSystemMetrics");
        int count = NativeLayer.Count;
        True(count > 150, $"{count} exports");
        var implementations = new HashSet<string>(NativeLayer.Implementations().Select(i => i.Name));
        for (int i = 0; i < count; i++)
        {
            if (NativeLayer.Implementation(i) is { } impl)
            {
                True(NativeLayer.IsBound(i), $"{NativeLayer.Dll(i)}!{NativeLayer.Export(i)} -> {impl}");
                True(implementations.Contains(impl), impl);
            }
        }

        foreach (string impl in implementations)
        {
            True(Enumerable.Range(0, count).Any(i => NativeLayer.Implementation(i) == impl), $"{impl} is in Exports.tsv");
        }

        // Every row is exported under the name the runtime asks for when an application imports it (dlsym with the
        // entry point's name, ordinals as "#135"), and that export is the function the table gives for the row.
        int ordinals = 0;
        for (int i = 0; i < count; i++)
        {
            string name = NativeLayer.Export(i)!;
            True(NativeLibrary.TryGetExport(NativeLayer.Handle, name, out IntPtr address), $"{NativeLayer.Dll(i)}!{name} is exported as \"{name}\"");
            Equal(NativeLayer.Address(i), address);
            ordinals += name.StartsWith('#') ? 1 : 0;
        }

        True(ordinals >= 8, $"{ordinals} ordinal exports");

        // No ntdll!wine_get_version: applications that probe for Wine must not take this for Wine.
        Equal(-1, NativeLayer.Find("ntdll", "wine_get_version"));
    }

    [Test]
    public void Native_MessageBeep_PlaysThePlatformsSound()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var messageBeep = (delegate* unmanaged<uint, int>)Export("MessageBeep");
        Platform.ClearSounds();
        try
        {
            Equal(1, messageBeep(0x30)); // MB_ICONEXCLAMATION
            Equal(1, messageBeep(0x10)); // MB_ICONHAND
            Equal(1, messageBeep(0x24)); // MB_ICONQUESTION | MB_YESNO
            Equal(1, messageBeep(0x40)); // MB_ICONASTERISK
            Equal(1, messageBeep(0xFFFFFFFF)); // the simple beep
            PlatformSystemSound[] expected = [PlatformSystemSound.Exclamation, PlatformSystemSound.Hand, PlatformSystemSound.Question, PlatformSystemSound.Asterisk, PlatformSystemSound.Beep];
            True(expected.SequenceEqual(Platform.SoundsPlayed), string.Join(", ", Platform.SoundsPlayed));
        }
        finally
        {
            Platform.ClearSounds();
        }
    }

    [Test]
    public void Resolver_SystemWindowsExtensions_User32()
    {
        // System.Media.SystemSounds (the Windows build of System.Windows.Extensions, which WPF NT ships) calls user32's
        // MessageBeep; in the desktop runtime it is a framework assembly, and the layer answers its user32 import anyway.
        Assembly extensions = typeof(System.Media.SystemSounds).Assembly;
        Equal("System.Windows.Extensions", extensions.GetName().Name);
        True(Win32Compat.Win32Compat.IsSystemSoundsImport(extensions, "user32.dll"));
        True(!Win32Compat.Win32Compat.IsSystemSoundsImport(extensions, "winmm.dll"), "SoundPlayer: not answered");
        True(!Win32Compat.Win32Compat.IsSystemSoundsImport(extensions, "kernel32"));
        True(!Win32Compat.Win32Compat.IsSystemSoundsImport(typeof(object).Assembly, "user32"));
        Equal(!OperatingSystem.IsWindows(), Win32Compat.Win32Compat.ShouldResolve(extensions, "user32.dll"));
        True(!Win32Compat.Win32Compat.ShouldResolve(extensions, "winmm.dll"));
    }

    [Test]
    public void SystemSounds_Play_ReachesThePlatformThroughTheLayer()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Without the layer, SystemSound.Play's user32 import is not found (Linux and macOS have no user32).
        bool threw = false;
        try
        {
            System.Media.SystemSounds.Beep.Play();
        }
        catch (DllNotFoundException)
        {
            threw = true;
        }

        // The layer answers it as in the desktop runtime and in SDK-built applications (the resolver of the Windows
        // build of System.Windows.Extensions here stands in for the layer's ResolvingUnmanagedDll handler).
        Assembly extensions = typeof(System.Media.SystemSounds).Assembly;
        True(NativeLayer.TryLoad());
        try
        {
            NativeLibrary.SetDllImportResolver(extensions, (name, assembly, _) =>
                Win32Compat.Win32Compat.ShouldResolve(assembly, name) ? NativeLayer.Handle : IntPtr.Zero);
        }
        catch (InvalidOperationException)
        {
            // Set by an earlier run of this test in the process.
        }

        Platform.ClearSounds();
        try
        {
            System.Media.SystemSounds.Asterisk.Play();
            System.Media.SystemSounds.Beep.Play();
            System.Media.SystemSounds.Exclamation.Play();
            System.Media.SystemSounds.Hand.Play();
            System.Media.SystemSounds.Question.Play();
            PlatformSystemSound[] expected = [PlatformSystemSound.Asterisk, PlatformSystemSound.Beep, PlatformSystemSound.Exclamation, PlatformSystemSound.Hand, PlatformSystemSound.Question];
            True(expected.SequenceEqual(Platform.SoundsPlayed), string.Join(", ", Platform.SoundsPlayed));
            True(threw, "without the layer: DllNotFoundException");
        }
        finally
        {
            Platform.ClearSounds();
        }
    }

    [Test]
    public void Native_MetricsMonitorsDpi_MatchThePlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var screens = Platform.Screens.All;
        Screen primary = screens[0];
        var getSystemMetrics = (delegate* unmanaged<int, int>)Export("GetSystemMetrics");
        Equal(primary.Bounds.Width, getSystemMetrics(0));
        Equal(primary.Bounds.Height, getSystemMetrics(1));
        Equal(screens.Count, getSystemMetrics(80));
        Equal(Win32SystemMetrics.GetSystemMetric(4), getSystemMetrics(4));
        var forDpi = (delegate* unmanaged<int, uint, int>)Export("GetSystemMetricsForDpi");
        Equal(Win32SystemMetrics.GetSystemMetric(4) * 2, forDpi(4, 192));
        Equal(primary.Bounds.Width, forDpi(0, 192));

        var monitorFromPoint = (delegate* unmanaged<long, uint, IntPtr>)Export("MonitorFromPoint");
        IntPtr monitor = monitorFromPoint((10L << 32) | 10, 0);
        Equal((IntPtr)1, monitor);
        Equal(IntPtr.Zero, monitorFromPoint((-50000L << 32) | 0xFFFF0000L, 0));

        byte* info = stackalloc byte[104];
        *(uint*)info = 104;
        var getMonitorInfoW = (delegate* unmanaged<IntPtr, byte*, int>)Export("GetMonitorInfoW");
        Equal(1, getMonitorInfoW(monitor, info));
        Equal(primary.Bounds.Width, ((int*)info)[3] - ((int*)info)[1]);
        Equal(primary.WorkArea.Height, ((int*)info)[8] - ((int*)info)[6]);
        Equal(1u, *(uint*)(info + 36));
        Equal(@"\\.\DISPLAY1", new string((char*)(info + 40)));
        Equal(0, getMonitorInfoW((IntPtr)99, info));

        var getDpiForMonitor = (delegate* unmanaged<IntPtr, int, uint*, uint*, int>)Export("GetDpiForMonitor");
        uint dx, dy;
        Equal(0, getDpiForMonitor(monitor, 0, &dx, &dy));
        Equal((uint)Math.Round(96 * primary.Scale), dx);

        var enumDisplayMonitors = (delegate* unmanaged<IntPtr, void*, IntPtr, IntPtr, int>)Export("EnumDisplayMonitors");
        s_monitors.Clear();
        Equal(1, enumDisplayMonitors(IntPtr.Zero, null, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr, int>)&OnMonitor, (IntPtr)5));
        Equal(screens.Count, s_monitors.Count);
        Equal((IntPtr)1, s_monitors[0]);

        var getDeviceCaps = (delegate* unmanaged<IntPtr, int, int>)Export("GetDeviceCaps");
        var getDC = (delegate* unmanaged<IntPtr, IntPtr>)Export("GetDC");
        var releaseDC = (delegate* unmanaged<IntPtr, IntPtr, int>)Export("ReleaseDC");
        IntPtr hdc = getDC(IntPtr.Zero);
        Equal((int)dx, getDeviceCaps(hdc, 88));
        Equal(primary.Bounds.Width, getDeviceCaps(hdc, 8));
        Equal(32, getDeviceCaps(hdc, 12));
        Equal(1, releaseDC(IntPtr.Zero, hdc));

        var spi = (delegate* unmanaged<uint, uint, void*, uint, int>)Export("SystemParametersInfoW");
        int* rect = stackalloc int[4];
        Equal(1, spi(0x30, 0, rect, 0));
        Equal(primary.WorkArea.Height, rect[3] - rect[1]);
        byte* ncm = stackalloc byte[504];
        *(uint*)ncm = 504;
        Equal(1, spi(0x29, 504, ncm, 0));
        True(*(int*)(ncm + 504 - 4 - 92) < 0, "lfMessageFont.lfHeight is a character height");
        int wheel;
        Equal(1, spi(0x68, 0, &wheel, 0));
        Equal(Platform.SystemSettings.WheelScrollLines, wheel);
        Equal(0, spi(0xFFFF, 0, &wheel, 0));
    }

    private static readonly List<IntPtr> s_monitors = new();

    [UnmanagedCallersOnly]
    private static int OnMonitor(IntPtr monitor, IntPtr hdc, int* rect, IntPtr data)
    {
        s_monitors.Add(monitor);
        return 1;
    }

    [Test]
    public void ApplicationHwndSource_IsAMessageWindow()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // A source the application creates itself (a tray icon's callback window): a window of the layer, whose
        // messages reach the hooks.
        using var source = new HwndSource(new HwndSourceParameters("WpfNtTrayProbe") { Width = 0, Height = 0, WindowStyle = 0 });
        IntPtr hwnd = source.Handle;
        True(hwnd != IntPtr.Zero);
        True(ReferenceEquals(source, HwndSource.FromHwnd(hwnd)));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("IsWindow"))(hwnd));
        Equal(0, ((delegate* unmanaged<IntPtr, int>)Export("IsWindowVisible"))(hwnd));
        fixed (char* title = "WpfNtTrayProbe")
        {
            Equal(hwnd, ((delegate* unmanaged<char*, char*, IntPtr>)Export("FindWindowW"))(null, title));
        }

        int seen = 0;
        source.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == 0x8001 && h == hwnd)
            {
                seen++;
                handled = true;
                return (IntPtr)42;
            }

            return IntPtr.Zero;
        });
        Equal((IntPtr)42, ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW"))(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero));
        Equal(1, seen);
        bool disposed = false;
        source.Disposed += (_, _) => disposed = true;
        source.Dispose();
        True(disposed);
        Equal(IntPtr.Zero, source.Handle);
        Equal(0, ((delegate* unmanaged<IntPtr, int>)Export("IsWindow"))(hwnd));
    }

    [Test]
    public void LoadString_User32CaptionButtons()
    {
        // The layer's native library is built for Linux and macOS (Windows has the real user32).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        IntPtr user32;
        fixed (char* name = "user32.dll")
        {
            user32 = ((delegate* unmanaged<char*, IntPtr>)Export("LoadLibraryW"))(name);
        }

        var loadString = (delegate* unmanaged<IntPtr, uint, char*, int, int>)Export("LoadStringW");
        char* text = stackalloc char[32];
        Equal(8, loadString(user32, 900, text, 32));
        Equal("Minimize", new string(text));
        Equal(5, loadString(user32, 905, text, 32));
        Equal("Close", new string(text));
        Equal(3, loadString(user32, 903, text, 4));
        Equal("Res", new string(text));
        IntPtr resource;
        Equal(8, loadString(user32, 901, (char*)&resource, 0));
        Equal("Maximize", new string((char*)resource, 0, 8));
        Equal(0, loadString(user32, 1, text, 32));
        Equal(0, loadString(IntPtr.Zero, 900, text, 32));
    }

    [Test]
    public void Native_WindowFunctions_OnAWpfWindow()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var content = new Border();
        HeadlessWindow headless = Host(content, 300, 200);
        Window window = Window.GetWindow(content);
        window.Title = "Probe";
        IntPtr hwnd = new WindowInteropHelper(window).Handle;

        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("IsWindow"))(hwnd));
        Equal(0, ((delegate* unmanaged<IntPtr, int>)Export("IsWindow"))((IntPtr)0x7FFF0001));
        Equal(1, ((delegate* unmanaged<IntPtr, int>)Export("IsWindowVisible"))(hwnd));
        int* r = stackalloc int[4];
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("GetWindowRect"))(hwnd, r));
        Equal(headless.ScreenPosition.X, r[0]);
        Equal(headless.ClientSize.Width, r[2] - r[0]);
        Equal(1, ((delegate* unmanaged<IntPtr, int*, int>)Export("GetClientRect"))(hwnd, r));
        Equal(0, r[0]);
        Equal(headless.ClientSize.Height, r[3]);

        char* title = stackalloc char[32];
        Equal(5, ((delegate* unmanaged<IntPtr, char*, int, int>)Export("GetWindowTextW"))(hwnd, title, 32));
        Equal("Probe", new string(title));
        byte* utf8 = stackalloc byte[3];
        Equal(2, ((delegate* unmanaged<IntPtr, byte*, int, int>)Export("GetWindowTextA"))(hwnd, utf8, 3));
        Equal("Pr", Marshal.PtrToStringUTF8((IntPtr)utf8));
        fixed (char* text = "Renamed")
        {
            Equal(1, ((delegate* unmanaged<IntPtr, char*, int>)Export("SetWindowTextW"))(hwnd, text));
        }

        Equal("Renamed", window.Title);
        Equal((uint)Math.Round(96 * headless.Scale), ((delegate* unmanaged<IntPtr, uint>)Export("GetDpiForWindow"))(hwnd));
        Equal((IntPtr)1, ((delegate* unmanaged<IntPtr, uint, IntPtr>)Export("MonitorFromWindow"))(hwnd, 0));

        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, uint, int>)Export("SetWindowPos"))(hwnd, IntPtr.Zero, 60, 70, 320, 210, 0x4));
        DoEvents();
        Equal(new PixelPoint(60, 70), headless.ScreenPosition);
        Equal(new PixelSize(320, 210), headless.ClientSize);

        s_windows.Clear();
        Equal(1, ((delegate* unmanaged<IntPtr, IntPtr, int>)Export("EnumWindows"))((IntPtr)(delegate* unmanaged<IntPtr, IntPtr, int>)&OnWindow, IntPtr.Zero));
        True(s_windows.Contains(hwnd));
        uint pid;
        Equal((uint)Win32Thread.CurrentThreadId, ((delegate* unmanaged<IntPtr, uint*, uint>)Export("GetWindowThreadProcessId"))(hwnd, &pid));
        Equal((uint)Environment.ProcessId, pid);
        Equal(hwnd, ((delegate* unmanaged<IntPtr, uint, IntPtr>)Export("GetAncestor"))(hwnd, 3));
        Equal(Win32Handles.DesktopWindow, ((delegate* unmanaged<IntPtr, uint, IntPtr>)Export("GetAncestor"))(hwnd, 1));
        long style = ((delegate* unmanaged<IntPtr, int, IntPtr>)Export("GetWindowLongPtrW"))(hwnd, -16);
        True((style & 0x10000000) != 0, "WS_VISIBLE");
        Equal(IntPtr.Zero, ((delegate* unmanaged<IntPtr, int, IntPtr, IntPtr>)Export("SetWindowLongPtrW"))(hwnd, -21, (IntPtr)1234));
        Equal((IntPtr)1234, ((delegate* unmanaged<IntPtr, int, IntPtr>)Export("GetWindowLongPtrW"))(hwnd, -21));

        Equal(1, ((delegate* unmanaged<IntPtr, int, int>)Export("ShowWindow"))(hwnd, 0));
        DoEvents();
        True(!window.IsVisible, "SW_HIDE hides the Window");
        Equal(0, ((delegate* unmanaged<IntPtr, int, int>)Export("ShowWindow"))(hwnd, 5));
        DoEvents();
        True(window.IsVisible, "SW_SHOW shows it");

        // Defaults: DWM accepts attributes, CreateWindowEx fails, a missing menu item is -1.
        int dark = 1;
        Equal(0, ((delegate* unmanaged<IntPtr, int, int*, int, int>)Export("DwmSetWindowAttribute"))(hwnd, 20, &dark, 4));
        Equal(IntPtr.Zero, ((delegate* unmanaged<IntPtr>)Export("CreateWindowExW"))());
        Equal(-1, ((delegate* unmanaged<int>)Export("EnableMenuItem"))());

        ((delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)Export("SendMessageW"))(hwnd, 0x10, IntPtr.Zero, IntPtr.Zero);
        DoEvents();
        Equal(0, ((delegate* unmanaged<IntPtr, int>)Export("IsWindow"))(hwnd));
        CloseWindows();
    }

    private static readonly List<IntPtr> s_windows = new();

    [UnmanagedCallersOnly]
    private static int OnWindow(IntPtr hwnd, IntPtr data)
    {
        s_windows.Add(hwnd);
        return 1;
    }

    [Test]
    public void Native_ModulesAndOptionalFeatureProbes()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var getModuleHandleW = (delegate* unmanaged<char*, IntPtr>)Export("GetModuleHandleW");
        var getProcAddress = (delegate* unmanaged<IntPtr, byte*, IntPtr>)Export("GetProcAddress");
        IntPtr user32, ntdll, unknown, main = getModuleHandleW(null);
        fixed (char* u = "USER32.DLL", n = "ntdll", x = "d3d9.dll")
        {
            user32 = getModuleHandleW(u);
            ntdll = getModuleHandleW(n);
            unknown = getModuleHandleW(x);
        }

        True(main != IntPtr.Zero && user32 != IntPtr.Zero && ntdll != IntPtr.Zero && user32 != ntdll);
        Equal(IntPtr.Zero, unknown);
        Equal(126, Marshal.GetLastSystemError());

        IntPtr Proc(IntPtr module, string name)
        {
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(name + "\0");
            fixed (byte* p = bytes)
            {
                return getProcAddress(module, p);
            }
        }

        IntPtr dpi = Proc(user32, "GetDpiForWindow");
        Equal(NativeLibrary.GetExport(NativeLayer.Handle, "GetDpiForWindow"), dpi);
        Equal(IntPtr.Zero, Proc(user32, "GetDpiForMonitor"));  // shcore's, not user32's
        Equal(IntPtr.Zero, Proc(ntdll, "wine_get_version"));
        Equal(127, Marshal.GetLastSystemError());
        Equal(IntPtr.Zero, Proc(main, "GetDpiForWindow"));
        // An ordinal (MAKEINTRESOURCE): shell32 #680 is IsUserAnAdmin.
        IntPtr shell32;
        fixed (char* s = "shell32.dll")
        {
            shell32 = getModuleHandleW(s);
        }

        Equal(NativeLibrary.GetExport(NativeLayer.Handle, "IsUserAnAdmin") != IntPtr.Zero, getProcAddress(shell32, (byte*)680) != IntPtr.Zero);
        var isUserAnAdmin = (delegate* unmanaged<int>)Export("IsUserAnAdmin");
        Equal(Environment.UserName == "root" ? 1 : 0, isUserAnAdmin());

        var rtlGetVersion = (delegate* unmanaged<byte*, int>)Export("RtlGetVersion");
        byte* version = stackalloc byte[284];
        *(uint*)version = 284;
        Equal(0, rtlGetVersion(version));
        Equal(10u, ((uint*)version)[1]);
        Equal(19045u, ((uint*)version)[3]);
        // A shorter structure (ControlzEx's RTL_OSVERSIONINFOEX marshals to 152 bytes): nothing is written past its size.
        byte* small = stackalloc byte[160];
        new Span<byte>(small, 160).Fill(0xAB);
        *(uint*)small = 152;
        Equal(0, rtlGetVersion(small));
        Equal(10u, ((uint*)small)[1]);
        Equal(19045u, ((uint*)small)[3]);
        Equal((byte)0xAB, small[152]);
        Equal((byte)0xAB, small[159]);
        *(uint*)small = 8;
        True(rtlGetVersion(small) != 0);

        long counter, frequency;
        Equal(1, ((delegate* unmanaged<long*, int>)Export("QueryPerformanceCounter"))(&counter));
        Equal(1, ((delegate* unmanaged<long*, int>)Export("QueryPerformanceFrequency"))(&frequency));
        True(counter > 0 && frequency == System.Diagnostics.Stopwatch.Frequency);
        Equal((uint)Environment.ProcessId, ((delegate* unmanaged<uint>)Export("GetCurrentProcessId"))());
        Equal((uint)Win32Thread.CurrentThreadId, ((delegate* unmanaged<uint>)Export("GetCurrentThreadId"))());
    }

    [Test]
    public void PowerStatus_FromSysfs()
    {
        string root = Path.Combine(Path.GetTempPath(), "wpfnt-power-" + Environment.ProcessId);
        try
        {
            void Supply(string name, params (string File, string Text)[] files)
            {
                Directory.CreateDirectory(Path.Combine(root, name));
                foreach ((string file, string text) in files)
                {
                    File.WriteAllText(Path.Combine(root, name, file), text + "\n");
                }
            }

            Directory.CreateDirectory(root);
            Equal(new Kernel32.PowerStatus(1, 128, 255), Kernel32.ReadPowerStatus(root));
            Supply("AC", ("type", "Mains"), ("online", "0"));
            Supply("BAT0", ("type", "Battery"), ("capacity", "20"), ("status", "Discharging"));
            Equal(OperatingSystem.IsLinux() ? new Kernel32.PowerStatus(0, 2, 20) : new Kernel32.PowerStatus(1, 128, 255), Kernel32.ReadPowerStatus(root));
            File.WriteAllText(Path.Combine(root, "AC", "online"), "1\n");
            File.WriteAllText(Path.Combine(root, "BAT0", "status"), "Charging\n");
            File.WriteAllText(Path.Combine(root, "BAT0", "capacity"), "90\n");
            Equal(OperatingSystem.IsLinux() ? new Kernel32.PowerStatus(1, 1 | 8, 90) : new Kernel32.PowerStatus(1, 128, 255), Kernel32.ReadPowerStatus(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
