// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The iOS and iPadOS platform (docs/PLAN.md, sections 7.2 and 9.6). The screen is the root view controller's
/// <see cref="IosHostView"/>. Top-level windows without an owner cover the area inside the safe area (status bar,
/// sensor housing, home indicator) and the soft keyboard (<see cref="SafeAreaInsets"/>, <see cref="KeyboardInset"/>);
/// owned windows (dialogs) keep their size, centered or where WPF puts them, above a dimmed backdrop; popups (combo box
/// drop-downs, menus, tooltips, the command palette) are drawn at their bounds above them. Everything is composited
/// into the view's layer on a compositor thread.
/// </summary>
/// <remarks>
/// <para>
/// Threads (as on Android): WPF (its dispatcher, layout, input handling and rendering) runs on a thread of its own,
/// the UI thread (<see cref="UiThread"/>), with a blocking loop (<see cref="IosDispatcherLoop"/>), so nested dispatcher
/// frames work (<c>Window.ShowDialog</c>, <c>MessageBox.Show</c>, <c>Dispatcher.PushFrame</c>). UIKit's main thread
/// keeps the application, the view, input, the keyboard and accessibility: input events are queued to the UI thread
/// (<see cref="PostInput"/>), and calls into UIKit go back to the main thread (<see cref="RunOnMainThread"/>). The
/// main thread never waits for the UI thread (except, once, for the first accessibility snapshot).
/// </para>
/// <para>
/// Device pixels are the view's pixels; <see cref="IPlatformWindow.Scale"/> is the screen's scale (2 or 3 on
/// iPhones, 2 on iPads), so a WPF logical unit is an iOS point and the responsive layouts see the screen width in
/// points.
/// </para>
/// </remarks>
public sealed partial class IosPlatform : IPlatform, IWindowingPlatform
{
    private readonly object _lock = new();
    private readonly List<IosWindow> _windows = new();
    private readonly IosScreens _screens;
    private readonly IosSystemSettings _settings;
    private readonly IosClipboard _clipboard;
    private readonly object _queueLock = new();
    private readonly Queue<Action> _input = new();
    private readonly List<DelayedAction> _delayed = new();
    private readonly AutoResetEvent _composeRequested = new(false);
    private bool _signaled;
    private int _nextHandle = 1;
    private PixelSize _viewSize;
    private PixelInsets _insets;
    private PixelInsets _keyboard;
    private double _scale;

    /// <summary>Initializes a new instance of the <see cref="IosPlatform"/> class for the host view (main thread).</summary>
    public IosPlatform(IosHostView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        View = view;
        MainThread = Thread.CurrentThread;
        _scale = Math.Max(1.0, (double)UIKit.UIScreen.MainScreen.Scale);
        CoreGraphics.CGRect bounds = view.Bounds;
        _viewSize = new PixelSize((int)Math.Round(bounds.Width * _scale), (int)Math.Round(bounds.Height * _scale));
        _screens = new IosScreens(this);
        _settings = new IosSystemSettings(this);
        _clipboard = new IosClipboard(this);
        FontDirectories = ComputeFontDirectories();
        Touch = new TouchInput(this);
        Ime = new IosIme(this);
        Pen = new PenInput(this);
        view.Attach(this);
        var compositor = new Thread(ComposeLoop, 512 * 1024) { IsBackground = true, Name = "WPF NT compositor" };
        compositor.Start();
    }

    /// <inheritdoc/>
    public string Name => "iOS";

    /// <summary>Gets the view that shows the windows.</summary>
    public IosHostView View { get; }

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <inheritdoc/>
    public IPlatformClipboard Clipboard => _clipboard;

    /// <summary>Gets the system's dialogs: <c>UIAlertController</c> message boxes and the document picker.</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs => _dialogs ??= new IosDialogs(this);

    /// <summary>Gets the web engine of WebView2: WKWebView (<see cref="IosWebEngine"/>).</summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine Web => _web ??= new IosWebEngine(this);

    private IosWebEngine? _web;

    private IosDialogs? _dialogs;

    /// <summary>Raises the clipboard's change when another application copied since (main thread).</summary>
    internal void ClipboardCheck() => _clipboard.CheckForChanges();

    /// <summary>
    /// Gets the system font directories: <c>/System/Library/Fonts</c> (with its subfolders), in the iOS Simulator the
    /// simulated system's (below <c>IPHONE_SIMULATOR_ROOT</c>), not the Mac's.
    /// </summary>
    public IReadOnlyList<string> FontDirectories { get; }

    private static string[] ComputeFontDirectories()
    {
        string? root = Environment.GetEnvironmentVariable("IPHONE_SIMULATOR_ROOT") ?? Environment.GetEnvironmentVariable("SIMULATOR_ROOT");
        if (!string.IsNullOrEmpty(root) && Directory.Exists(Path.Combine(root, "System", "Library", "Fonts")))
        {
            return [Path.Combine(root, "System", "Library", "Fonts")];
        }

        return ["/System/Library/Fonts"];
    }

    /// <summary>Gets the screen scale: device pixels per logical unit (point).</summary>
    public double Density => _scale;

    /// <summary>Gets the screen (the view) size in device pixels.</summary>
    public PixelSize ScreenSize => _viewSize.Width > 0 && _viewSize.Height > 0 ? _viewSize : new PixelSize(1170, 2532);

    /// <summary>
    /// Gets the screen area the windows use, in device pixels: the view inside the safe area and above the soft
    /// keyboard. Windows without an owner fill it; dialogs and popups stay inside it.
    /// </summary>
    public PixelRect WorkArea
    {
        get
        {
            PixelSize size = ScreenSize;
            PixelInsets i = _insets + _keyboard;
            return new PixelRect(i.Left, i.Top, Math.Max(1, size.Width - i.Left - i.Right), Math.Max(1, size.Height - i.Top - i.Bottom));
        }
    }

    /// <summary>Gets the safe area insets (status bar, sensor housing, home indicator), in logical units (points).</summary>
    public System.Windows.Thickness SafeAreaInsets => _insets.ToThickness(_scale);

    /// <summary>Gets the area the soft keyboard takes at the bottom (beyond <see cref="SafeAreaInsets"/>), in logical units (points).</summary>
    public double KeyboardInset => _keyboard.Bottom / _scale;

    /// <summary>Raised on the UI thread when <see cref="SafeAreaInsets"/> or <see cref="KeyboardInset"/> changed (the windows are already resized).</summary>
    public event EventHandler? InsetsChanged;

    /// <summary>Gets whether the application is visible (in the foreground).</summary>
    public bool IsVisible { get; private set; } = true;

    /// <summary>
    /// Gets or sets the finder of the scrollable area under a point, for drag-to-scroll (set by
    /// <see cref="WpfNtAppDelegate"/>, which knows WPF's visual tree). Arguments: the window, a point in its client area
    /// in logical units. Called on the UI thread.
    /// </summary>
    public Func<IosWindow, double, double, ITouchScrollTarget?>? ScrollTargetFinder { get; set; }

    /// <summary>Gets the touch input state machine (UI thread).</summary>
    internal TouchInput Touch { get; }

    /// <summary>Gets the text selection UI for WPF text boxes, with iOS's edit menu (created on first use, UI thread).</summary>
    internal global::WpfNt.Platform.Mobile.TextSelectionUi TextSelection => _textSelection ??= new global::WpfNt.Platform.Mobile.TextSelectionUi(new IosTextEditMenu(this));

    private global::WpfNt.Platform.Mobile.TextSelectionUi? _textSelection;

    /// <summary>Gets the keyboard's text handling (UI thread).</summary>
    internal IosIme Ime { get; }

    /// <summary>Gets the Apple Pencil input.</summary>
    internal PenInput Pen { get; }

    /// <summary>Gets UIKit's main thread.</summary>
    public Thread MainThread { get; }

    /// <summary>Gets the thread WPF runs on (its dispatcher), once started.</summary>
    public Thread? UiThread { get; private set; }

    internal bool IsUiThread => Thread.CurrentThread == UiThread;

    /// <summary>Runs an action on UIKit's main thread (any thread; at once when called there).</summary>
    public void RunOnMainThread(Action action)
    {
        if (Thread.CurrentThread == MainThread)
        {
            IosLog.Guard(action);
        }
        else
        {
            CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() => IosLog.Guard(action));
        }
    }

    /// <summary>Runs a function on UIKit's main thread and waits for its result (UI thread; for UIPasteboard).</summary>
    internal T InvokeOnMainThread<T>(Func<T> function)
    {
        if (Thread.CurrentThread == MainThread)
        {
            return function();
        }

        T result = default!;
        Exception? error = null;
        CoreFoundation.DispatchQueue.MainQueue.DispatchSync(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        if (error is not null)
        {
            throw error;
        }

        return result;
    }

    /// <summary>
    /// Starts WPF's UI thread (once): it runs <paramref name="start"/> (create the application and show its main
    /// window), then the dispatcher until it shuts down.
    /// </summary>
    internal void StartUiThread(Action start)
    {
        if (UiThread is not null)
        {
            return;
        }

        // WPF's layout and rendering recurse deeply (visual tree walks): a large stack.
        var thread = new Thread(() => RunUiThread(start), 16 * 1024 * 1024) { Name = "WPF NT UI" };
        UiThread = thread;
        thread.Start();
    }

    private void RunUiThread(Action start)
    {
        System.Windows.Threading.Dispatcher dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += (s, e) =>
        {
            IosLog.Error(e.Exception);
            e.Handled = true;
        };
        IosLog.Guard(start);
        while (!dispatcher.HasShutdownStarted)
        {
            try
            {
                System.Windows.Threading.Dispatcher.Run();
                break;
            }
            catch (Exception e)
            {
                IosLog.Error(e);
            }
        }
    }

    // UI thread queue: input from the main thread, delayed actions (fling), handled by the dispatcher loop.

    /// <summary>Queues an input event (any thread), handled on the UI thread in order.</summary>
    public void PostInput(Action handler)
    {
        lock (_queueLock)
        {
            _input.Enqueue(handler);
            _signaled = true;
            Monitor.PulseAll(_queueLock);
        }
    }

    /// <summary>Runs an action on the UI thread after a delay (milliseconds); returns a handle for <see cref="CancelDelayed"/>.</summary>
    internal object PostDelayed(Action action, int milliseconds)
    {
        var item = new DelayedAction(Environment.TickCount64 + Math.Max(0, milliseconds), action);
        lock (_queueLock)
        {
            _delayed.Add(item);
            _signaled = true;
            Monitor.PulseAll(_queueLock);
        }

        return item;
    }

    internal void CancelDelayed(object? handle)
    {
        if (handle is DelayedAction item)
        {
            lock (_queueLock)
            {
                _delayed.Remove(item);
            }
        }
    }

    internal bool HasPlatformEvents
    {
        get
        {
            lock (_queueLock)
            {
                return _input.Count > 0 || NextDue() <= Environment.TickCount64;
            }
        }
    }

    /// <summary>Handles the queued input and the due delayed actions (UI thread).</summary>
    internal void DispatchPlatformEvents()
    {
        int count;
        lock (_queueLock)
        {
            count = _input.Count;
        }

        // The events queued so far: input queued while they run waits for the next round (the dispatcher's own work
        // gets its turn in between).
        for (int i = 0; i < count; i++)
        {
            Action? next;
            lock (_queueLock)
            {
                if (!_input.TryDequeue(out next))
                {
                    break;
                }
            }

            IosLog.Guard(next);
        }

        long now = Environment.TickCount64;
        List<DelayedAction>? due = null;
        lock (_queueLock)
        {
            for (int i = _delayed.Count - 1; i >= 0; i--)
            {
                if (_delayed[i].Due <= now)
                {
                    (due ??= new()).Insert(0, _delayed[i]);
                    _delayed.RemoveAt(i);
                }
            }
        }

        if (due is not null)
        {
            foreach (DelayedAction item in due)
            {
                IosLog.Guard(item.Action);
            }
        }
    }

    /// <summary>Waits until an event arrives or the timeout (milliseconds, -1: none) ends (UI thread).</summary>
    internal void WaitForEvents(int millisecondsTimeout)
    {
        lock (_queueLock)
        {
            if (!_signaled && _input.Count == 0)
            {
                long due = NextDue();
                if (due != long.MaxValue)
                {
                    int untilDue = (int)Math.Clamp(due - Environment.TickCount64, 0, int.MaxValue);
                    millisecondsTimeout = millisecondsTimeout < 0 ? untilDue : Math.Min(millisecondsTimeout, untilDue);
                }

                if (millisecondsTimeout != 0)
                {
                    Monitor.Wait(_queueLock, millisecondsTimeout);
                }
            }

            _signaled = false;
        }
    }

    /// <summary>Wakes the UI thread's loop (any thread).</summary>
    internal void Signal()
    {
        lock (_queueLock)
        {
            _signaled = true;
            Monitor.PulseAll(_queueLock);
        }
    }

    private long NextDue()
    {
        long due = long.MaxValue;
        foreach (DelayedAction item in _delayed)
        {
            due = Math.Min(due, item.Due);
        }

        return due;
    }

    private sealed record DelayedAction(long Due, Action Action);

    // Composition: a thread of its own composes the windows' frames into an image for the view's layer.

    /// <summary>Asks for the screen to be composed (any thread; coalesced).</summary>
    internal void RequestCompose() => _composeRequested.Set();

    private void ComposeLoop()
    {
        while (true)
        {
            _composeRequested.WaitOne();
            IosLog.Guard(() => View.Compose());
        }
    }

    /// <summary>Gets the visible windows, bottom to top.</summary>
    public IReadOnlyList<IosWindow> VisibleWindows
    {
        get
        {
            lock (_lock)
            {
                return _windows.FindAll(w => w.IsVisible);
            }
        }
    }

    /// <summary>Gets the active top-level window (keyboard input goes to it), or null.</summary>
    public IosWindow? ActiveWindow { get; private set; }

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) =>
        IsUiThread ? new IosDispatcherLoop(this, client) : new ManagedDispatcherLoop(client);

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        if (!IsUiThread)
        {
            throw new InvalidOperationException("WPF NT (iOS): windows can only be created on the WPF UI thread (IosPlatform.UiThread).");
        }

        var window = new IosWindow(this, options, client, (IntPtr)_nextHandle++);
        lock (_lock)
        {
            _windows.Add(window);
        }

        return window;
    }

    internal void BringToFront(IosWindow window)
    {
        lock (_lock)
        {
            _windows.Remove(window);
            _windows.Add(window);
        }
    }

    internal void Remove(IosWindow window)
    {
        lock (_lock)
        {
            _windows.Remove(window);
        }

        if (ActiveWindow == window)
        {
            ActiveWindow = null;
            ActivateTopmost();
        }

        RequestCompose();
    }

    /// <summary>Makes <paramref name="window"/> the active (keyboard) window.</summary>
    internal void Activate(IosWindow window)
    {
        if (ActiveWindow == window)
        {
            return;
        }

        IosWindow? previous = ActiveWindow;
        ActiveWindow = window;
        previous?.Client.OnActivated(false);

        // In the background (inactive), the window becomes active when the application is active again.
        if (_active)
        {
            window.Client.OnActivated(true);
            SetApplicationActive(true);
        }
    }

    // The application is active while UIKit says so and it has an active window (WM_ACTIVATEAPP).
    private void SetApplicationActive(bool active)
    {
        if (_applicationActive != active)
        {
            _applicationActive = active;
            PlatformServices.RaiseApplicationActivationChanged(active);
        }
    }

    private bool _applicationActive;

    /// <summary>Activates the topmost visible top-level window (after the active one was hidden or closed).</summary>
    internal void ActivateTopmost()
    {
        IReadOnlyList<IosWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            if (windows[i].Kind == PlatformWindowKind.TopLevel)
            {
                Activate(windows[i]);
                return;
            }
        }
    }

    /// <summary>The view changed size (rotation, Split View, Stage Manager; main thread; device pixels).</summary>
    internal void OnViewSizeChanged(int width, int height, double scale)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        PostInput(() =>
        {
            var size = new PixelSize(width, height);
            if (size == _viewSize && scale == _scale)
            {
                return;
            }

            IosLog.Info($"screen: {width} x {height} device pixels, scale {scale}");
            _viewSize = size;
            _scale = scale > 0 ? scale : _scale;
            OnScreenChanged();
        });
    }

    /// <summary>The safe area or the soft keyboard changed (main thread; device pixels).</summary>
    internal void OnInsetsChanged(PixelInsets safeArea, PixelInsets keyboard)
    {
        PostInput(() =>
        {
            if (safeArea == _insets && keyboard == _keyboard)
            {
                return;
            }

            _insets = safeArea;
            _keyboard = keyboard;
            IosLog.Info($"insets: safe area {safeArea}, keyboard {keyboard} (device pixels)");
            OnScreenChanged();
            InsetsChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnScreenChanged()
    {
        _screens.RaiseChanged();
        foreach (IosWindow window in VisibleWindows)
        {
            window.OnScreenChanged();
        }

        RequestCompose();
    }

    private bool _active = true;

    /// <summary>The application became active (true) or inactive (main thread): app switcher, Control Center, a call.</summary>
    internal void OnActiveChanged(bool active)
    {
        PostInput(() =>
        {
            if (_active == active)
            {
                return;
            }

            _active = active;
            IosLog.Info(active ? "application: active" : "application: inactive");
            if (ActiveWindow is { } window)
            {
                window.Client.OnActivated(active);
                SetApplicationActive(active);
            }
        });
    }

    /// <summary>The application entered the foreground (true) or the background (main thread): rendering stops in the background.</summary>
    internal void OnVisible(bool visible)
    {
        PostInput(() =>
        {
            if (IsVisible == visible)
            {
                return;
            }

            IsVisible = visible;
            IosLog.Info(visible ? "application: foreground (rendering on)" : "application: background (rendering off)");
            foreach (IosWindow window in VisibleWindows)
            {
                window.Client.OnVisibilityChanged(visible);
            }

            RequestCompose();
        });
    }

    /// <summary>iOS warns of low memory (main thread): frames of hidden windows are dropped. No collection is forced: the runtime collects on its own.</summary>
    internal void OnMemoryWarning()
    {
        PostInput(() =>
        {
            if (!IsVisible)
            {
                lock (_lock)
                {
                    foreach (IosWindow window in _windows)
                    {
                        window.DropFrame();
                    }
                }
            }
        });
    }

    /// <summary>Sets the dark appearance (main thread, from the trait collection).</summary>
    internal void OnAppearanceChanged(bool dark) => _settings.Dark = dark;

    /// <summary>
    /// Closes the topmost popup (Escape, as WPF's combo boxes, menus and the command palette close on it), else asks
    /// the topmost owned window (a dialog) to close (main thread; the swipe-down or Escape of a hardware keyboard).
    /// Returns false when only the main window is left.
    /// </summary>
    public bool CloseTopmost()
    {
        IReadOnlyList<IosWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            IosWindow w = windows[i];
            if (w.Kind == PlatformWindowKind.Popup && w.ClientSize.Width > 1 && ActiveWindow is not null)
            {
                PostInput(() =>
                {
                    if (ActiveWindow is { } target)
                    {
                        SendKey(target, 0x1B);
                    }
                });
                return true;
            }

            if (w.Kind == PlatformWindowKind.TopLevel)
            {
                if (!w.IsOwned)
                {
                    break;
                }

                PostInput(() =>
                {
                    if (w.IsVisible && w.Client.OnCloseRequested())
                    {
                        w.Dispose();
                    }
                });
                return true;
            }
        }

        return false;
    }

    /// <summary>Sends a key press (down and up) to a window.</summary>
    internal static void SendKey(IosWindow window, int virtualKey, KeyModifiers modifiers = KeyModifiers.None)
    {
        int time = Environment.TickCount;
        window.Client.OnKey(new KeyEvent(true, virtualKey, 0, false, modifiers, time));
        window.Client.OnKey(new KeyEvent(false, virtualKey, 0, false, modifiers, time));
    }

    /// <summary>Finds the window under a screen point (device pixels): popups first, then top-level windows, topmost first.</summary>
    internal IosWindow? WindowAt(double x, double y, out bool blocked)
    {
        blocked = false;
        IReadOnlyList<IosWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            IosWindow w = windows[i];
            if (w.Kind == PlatformWindowKind.Popup && w.Contains(x, y))
            {
                return w;
            }
        }

        for (int i = windows.Count - 1; i >= 0; i--)
        {
            IosWindow w = windows[i];
            if (w.Kind != PlatformWindowKind.TopLevel)
            {
                continue;
            }

            if (w.Contains(x, y))
            {
                return w;
            }

            // An owned window (a dialog) is modal: touches outside it go nowhere.
            if (w.IsOwned)
            {
                blocked = true;
                return null;
            }
        }

        return null;
    }
}

/// <summary>Distances from the edges of the screen, in device pixels.</summary>
internal readonly record struct PixelInsets(int Left, int Top, int Right, int Bottom)
{
    public static PixelInsets operator +(PixelInsets a, PixelInsets b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);

    public System.Windows.Thickness ToThickness(double scale) => new(Left / scale, Top / scale, Right / scale, Bottom / scale);
}

/// <summary>A scrollable area under the finger (drag-to-scroll).</summary>
public interface ITouchScrollTarget
{
    /// <summary>Scrolls the content by a distance in logical units (positive: content moves up/left, as a finger moving up/left drags it). Returns false when nothing scrolled.</summary>
    bool ScrollBy(double dx, double dy);

    /// <summary>
    /// Gets how quickly a fling of this area slows down, in logical units per square millisecond (a scroll viewer's
    /// <c>PanningDeceleration</c>; WPF's default otherwise).
    /// </summary>
    double Deceleration => WpfNt.Platform.Input.TouchFling.DefaultDeceleration;

    /// <summary>The pan starts: the finger moved this far (logical units) from where it went down (a clear direction locks the pan to that axis).</summary>
    void Begin(double dx, double dy)
    {
    }

    /// <summary>The finger was lifted: the moves that follow are a fling, which only moves what the pan was latched to (UIKit).</summary>
    void End()
    {
    }

    /// <summary>Gets whether the pan ended (<see cref="End"/>) with the content pulled past its end: it springs back, and no fling starts.</summary>
    bool SpringsBack => false;
}

/// <summary>The screen: the view's bounds in device pixels (the work area inside the insets) and the screen scale.</summary>
internal sealed class IosScreens : IScreens
{
    private readonly IosPlatform _platform;

    internal IosScreens(IosPlatform platform) => _platform = platform;

    public IReadOnlyList<Screen> All
    {
        get
        {
            PixelSize size = _platform.ScreenSize;
            var bounds = new PixelRect(0, 0, size.Width, size.Height);
            return [new Screen(bounds, _platform.WorkArea, _platform.Density, IsPrimary: true)];
        }
    }

    public event EventHandler? Changed;

    internal void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>System settings for a touch screen: Helvetica Neue, larger double-tap and drag distances, the dark appearance.</summary>
internal sealed class IosSystemSettings : SystemSettings
{
    private readonly IosPlatform _platform;

    internal IosSystemSettings(IosPlatform platform) => _platform = platform;

    internal volatile bool Dark;

    public override int DoubleClickTime => 400;

    public override int DoubleClickDistance => (int)Math.Round(24 * _platform.Density);

    public override int DragDistance => (int)Math.Round(8 * _platform.Density);

    public override int MouseHoverTime => 600;

    public override int CaretWidth => Math.Max(1, (int)Math.Round(2 * _platform.Density / 2));

    // UIKit's nested UIScrollViews do not hand a pan over: the scroll view whose pan gesture recognizer begins keeps
    // the gesture and its deceleration to its edge (where UIKit bounces it; WPF NT has no rubber band, the pan stops),
    // and the outer one scrolls when the pan starts where the inner one cannot scroll that way. Latching.
    public override TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.Latch;

    public override bool PrefersDarkTheme => Dark;

    // Settings > Accessibility > Motion > Reduce Motion.
    public override bool ReduceMotion => UIKit.UIAccessibility.IsReduceMotionEnabled;

    public override bool AnimationsEnabled => !ReduceMotion;

    // Settings > Accessibility > Display & Text Size > Reduce Transparency.
    public override bool ReduceTransparency => UIKit.UIAccessibility.IsReduceTransparencyEnabled;

    public override bool HighContrast => UIKit.UIAccessibility.DarkerSystemColorsEnabled;

    // SF Pro, the iOS UI font, is not available by name ("System Font", hidden families): Helvetica Neue is.
    protected override string UserInterfaceFontFamily => "Helvetica Neue";
}
