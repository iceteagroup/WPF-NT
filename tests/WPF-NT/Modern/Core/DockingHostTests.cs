// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Win32Compat;

namespace WpfNt.Modern.Tests;

/// <summary>
/// What docking libraries do with windows (found with ILSpy's AvalonDock, docs/COMPATIBILITY.md): an HwndHost that
/// builds an HwndSource for its content (floating windows, auto-hide panes), a window that gets its owner after it is
/// loaded, a window whose chrome the application draws through Win32 (WM_NCCALCSIZE and WM_NCHITTEST hooks, the shell
/// integration library), and a window that disposes its own source when it is closed.
/// </summary>
public sealed unsafe class DockingHostTests : ModernTest
{
    /// <summary>As AvalonDock's FloatingWindowContentHost and LayoutAutoHideWindowControl: the content lives in a child HwndSource.</summary>
    private sealed class SourceHost : HwndHost
    {
        private HwndSource _source;

        public UIElement HostedContent { get; init; }

        public Border Root { get; private set; }

        public bool Destroyed { get; private set; }

        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000;
            _source = new HwndSource(new HwndSourceParameters { ParentWindow = hwndParent.Handle, WindowStyle = WS_CHILD | WS_VISIBLE, Width = 1, Height = 1 });
            Root = new Border { Background = Brushes.Teal, Child = HostedContent };
            _source.RootVisual = Root;
            return new HandleRef(this, _source.Handle);
        }

        protected override void DestroyWindowCore(HandleRef hwnd)
        {
            Destroyed = true;
            _source?.Dispose();
            _source = null;
        }
    }

    [Test]
    public void HwndHost_ShowsTheRootOfTheHwndSourceItBuilds()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        int clicks = 0;
        var button = new Button { Content = "Hosted", Width = 120, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        button.Click += (_, _) => clicks++;
        var host = new SourceHost { HostedContent = button, Margin = new Thickness(20, 10, 0, 0), Width = 200, Height = 100, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        HeadlessWindow window = Host(new Grid { Children = { host } }, 400, 300);
        Window wpfWindow = Window.GetWindow(host);

        // The source's root is the host's visual child: laid out over the host, in the window's tree.
        True(host.Handle != IntPtr.Zero, "a handle");
        True(ReferenceEquals(VisualTreeHelper.GetParent(host.Root), host), "the root is the host's child");
        Equal(1, VisualTreeHelper.GetChildrenCount(host));
        Near(200, host.Root.ActualWidth);
        Near(100, host.Root.ActualHeight);
        True(ReferenceEquals(PresentationSource.FromVisual(button), PresentationSource.FromVisual(wpfWindow)), "one presentation source");
        Near(20, button.TranslatePoint(default, wpfWindow).X);
        Near(10, button.TranslatePoint(default, wpfWindow).Y);

        // It is drawn and takes input.
        Equal(Colors.Teal, PixelAt(window, 20 + 190, 10 + 90));
        Point center = CenterOf(button);
        window.Click(center.X, center.Y);
        DoEvents();
        Equal(1, clicks);

        // Disposing the host takes the root out again before the derived class disposes its source.
        host.Dispose();
        True(host.Destroyed, "DestroyWindowCore ran");
        True(VisualTreeHelper.GetParent(host.Root) is null, "the root left the host");
        Equal(0, VisualTreeHelper.GetChildrenCount(host));
        Equal(IntPtr.Zero, host.Handle);
    }

    [Test]
    public void HwndHost_WithAHostedSource_ClosesWithItsWindow()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // As an AvalonDock floating window that is docked again: the window closes while its host has the content.
        var host = new SourceHost { HostedContent = new Button { Content = "Hosted" } };
        var window = new Window { Width = 300, Height = 200, WindowStyle = WindowStyle.None, Content = host };
        window.Show();
        DoEvents();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(ReferenceEquals(VisualTreeHelper.GetParent(host.Root), host), "hosted");

        window.Close();
        DoEvents();
        True(!Windowing.Windows.Contains(headless), "the platform window is gone");
        True(ReferenceEquals(VisualTreeHelper.GetParent(host.Root), host), "the root stays with its host");
        host.Dispose();
        True(host.Destroyed, "DestroyWindowCore ran");
    }

    [Test]
    public void Owner_SetAfterTheWindowIsShown_ReachesThePlatformWindow()
    {
        HeadlessWindow main = Host(new Border(), 400, 300);
        Window mainWindow = WindowOf(main);

        var floating = new Window { Width = 200, Height = 100, WindowStyle = WindowStyle.None };
        floating.Show();
        DoEvents();
        HeadlessWindow floatingHeadless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(floatingHeadless.Owner is null, "no owner yet");

        // As AvalonDock's floating windows (UpdateOwnership in Loaded).
        floating.Owner = mainWindow;
        True(floatingHeadless.Owner == main, "the platform window got the owner");
        floating.Owner = null;
        True(floatingHeadless.Owner is null, "and lost it");
        floating.Close();
        DoEvents();
    }

    private Window WindowOf(HeadlessWindow headless)
    {
        foreach (PresentationSource source in PresentationSource.CurrentSources)
        {
            if (source is HwndSource hwndSource && hwndSource.Handle == headless.Handle && hwndSource.RootVisual is Window window)
            {
                return window;
            }
        }

        throw new InvalidOperationException("no window for the platform window");
    }

    [Test]
    public void ApplicationChrome_AHookThatHandlesNcCalcSize_TakesTheSystemFrame()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var window = new Window { Width = 300, Height = 200, Left = 50, Top = 50, Content = new Border() };
        window.Show();
        DoEvents();
        try
        {
            HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
            var source = (HwndSource)PresentationSource.FromVisual(window);
            True(NativeLayer.TryLoad(), "the native layer");
            var setWindowPos = (delegate* unmanaged<IntPtr, IntPtr, int, int, int, int, uint, int>)NativeLibrary.GetExport(NativeLayer.Handle, "SetWindowPos");
            const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_FRAMECHANGED = 0x20;

            // Without a hook that handles WM_NCCALCSIZE the frame stays the system's.
            Equal(1, setWindowPos(source.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER));
            True(headless.Chrome is null, "the system's frame");

            // The shell integration library's WindowChromeWorker: WM_NCCALCSIZE handled (the client area is the whole
            // window), WM_NCHITTEST says what the application's chrome has under the pointer.
            int calcSize = 0;
            bool chrome = true;
            HwndSourceHook hook = (IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                switch (message)
                {
                    case 0x0083 when chrome: // WM_NCCALCSIZE
                        calcSize++;
                        True(wParam == (IntPtr)1 && lParam != IntPtr.Zero, "NCCALCSIZE_PARAMS");
                        handled = true;
                        return (IntPtr)0x0300; // WVR_REDRAW
                    case 0x0084 when chrome: // WM_NCHITTEST: screen coordinates
                        handled = true;
                        int y = (short)((long)lParam >> 16) - headless.ScreenPosition.Y;
                        return (IntPtr)(y < 20 ? 2 : 1); // HTCAPTION : HTCLIENT
                    default:
                        return IntPtr.Zero;
                }
            };
            source.AddHook(hook);
            Equal(1, setWindowPos(source.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER));
            Equal(1, calcSize);
            True(headless.Chrome is not null, "custom chrome: no system frame");
            True(!headless.Chrome.UseSystemCaptionButtons, "the application draws the buttons");
            Equal(PlatformHitTest.Caption, headless.HitTest(100, 5));
            Equal(PlatformHitTest.Client, headless.HitTest(100, 100));

            // The application gives the frame back.
            chrome = false;
            Equal(1, setWindowPos(source.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER));
            True(headless.Chrome is null, "the system's frame again");
            source.RemoveHook(hook);
        }
        finally
        {
            window.Close();
            DoEvents();
        }
    }

    [Test]
    public void SourceInitialized_IsRaisedOnceBeforeTheWindowIsShown()
    {
        // As ILSpy's MainWindow.OnSourceInitialized: the window's bounds are restored when it has its source.
        int raised = 0;
        bool hadSource = false, hadHandle = false, wasShown = true;
        var window = new Window { Width = 300, Height = 200, Left = 10, Top = 10, WindowStyle = WindowStyle.None, Content = new Border() };
        int topLevel = Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel);
        window.SourceInitialized += (_, _) =>
        {
            raised++;
            hadSource = PresentationSource.FromVisual(window) is HwndSource;
            hadHandle = new WindowInteropHelper(window).Handle != IntPtr.Zero;
            HeadlessWindow created = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
            wasShown = created.IsVisible;
            window.Left = 120;
            window.Top = 80;
            window.Width = 420;
            window.Height = 260;
        };
        window.Show();
        DoEvents();
        try
        {
            Equal(1, raised);
            True(hadSource, "the source exists in SourceInitialized");
            True(hadHandle, "and the handle");
            True(!wasShown, "the window is not shown yet");
            HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
            Equal(topLevel + 1, Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel));
            Equal(new PixelPoint(120, 80), headless.ScreenPosition);
            Equal(new PixelSize(420, 260), headless.ClientSize);

            // Hiding and showing again does not raise it again.
            window.Hide();
            window.Show();
            DoEvents();
            Equal(1, raised);
        }
        finally
        {
            window.Close();
            DoEvents();
        }
    }

    /// <summary>As AvalonDock's LayoutFloatingWindowControl: OnClosed disposes the window's own source.</summary>
    private sealed class SelfDisposingWindow : Window
    {
        private HwndSource _source;

        public bool SourceDisposed { get; private set; }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _source = (HwndSource)PresentationSource.FromVisual(this);
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_source is not null)
            {
                _source.Dispose();
                _source = null;
                SourceDisposed = true;
            }

            base.OnClosed(e);
        }
    }

    [Test]
    public void Close_AWindowThatDisposesItsSourceInOnClosed_DestroysThePlatformWindow()
    {
        int before = Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel);
        var window = new SelfDisposingWindow { Width = 200, Height = 100, Content = new Border() };
        window.Show();
        DoEvents();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Equal(before + 1, Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel));

        window.Close();
        DoEvents();
        True(window.SourceDisposed, "OnClosed disposed the source");
        True(!Windowing.Windows.Contains(headless), "the platform window is gone");
        True(!headless.IsVisible, "and not shown");
        Equal(before, Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel));
    }
}
