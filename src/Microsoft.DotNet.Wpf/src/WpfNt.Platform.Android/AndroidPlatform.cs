// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>
/// The Android platform (docs/PLAN.md, sections 7.2 and 9.6). Android shows one activity at a time: the screen is the
/// activity's <see cref="AndroidHostView"/> (a SurfaceView). Top-level windows without an owner cover the area inside
/// the system bars, the display cutout and the soft keyboard (<see cref="SafeAreaInsets"/>, <see cref="KeyboardInset"/>);
/// owned windows (dialogs) keep their size, centered or where WPF puts them, above a dimmed backdrop; popups (combo box
/// drop-downs, menus, tooltips, the command palette) are drawn at their bounds above them. Everything is composited
/// into the view's surface on a compositor thread.
/// </summary>
/// <remarks>
/// <para>
/// Threads: WPF (its dispatcher, layout, input handling and rendering) runs on a thread of its own, the UI thread
/// (<see cref="UiThread"/>), with a blocking loop (<see cref="AndroidDispatcherLoop"/>), so nested dispatcher frames
/// work (<c>Window.ShowDialog</c>, <c>MessageBox.Show</c>, <c>Dispatcher.PushFrame</c>). Android's main thread keeps
/// the activity, the view, the surface, input, the input method and accessibility: input events are queued to the UI
/// thread (<see cref="PostInput"/>), and calls into Android's UI go back to the main thread
/// (<see cref="RunOnMainThread"/>). Neither thread ever waits for the other, except the main thread for the end of a
/// frame being copied to the surface when the surface is destroyed.
/// </para>
/// <para>
/// The platform needs the activity's view, so it is not found by name (no <c>WpfNtPlatform</c> attribute):
/// <see cref="WpfNtActivity"/> creates it and passes it to <c>PlatformServices.Use</c>. The WPF application lives as
/// long as the process: a recreated activity attaches its new view (<see cref="AttachView"/>).
/// </para>
/// <para>
/// Device pixels are the view's pixels; <see cref="IPlatformWindow.Scale"/> is the display density
/// (<c>DisplayMetrics.Density</c>, 1.0 at 160 dpi), so a logical unit is a density-independent pixel (dp) and the
/// responsive layouts see the screen width in dp.
/// </para>
/// </remarks>
public sealed partial class AndroidPlatform : IPlatform, IWindowingPlatform
{
    private readonly object _lock = new();
    private readonly List<AndroidWindow> _windows = new();
    private readonly AndroidScreens _screens;
    private readonly AndroidSystemSettings _settings;
    private readonly AndroidClipboard _clipboard;
    private readonly object _queueLock = new();
    private readonly Queue<Action> _input = new();
    private readonly List<DelayedAction> _delayed = new();
    private readonly AutoResetEvent _composeRequested = new(false);
    private bool _signaled;
    private int _nextHandle = 1;
    private volatile AndroidHostView _view;
    private PixelSize _viewSize;
    private PixelInsets _insets;
    private PixelInsets _keyboard;
    private double _density;

    /// <summary>Initializes a new instance of the <see cref="AndroidPlatform"/> class for the view of an activity (main thread).</summary>
    public AndroidPlatform(AndroidHostView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _view = view;
        MainThread = Thread.CurrentThread;
        Handler = new global::Android.OS.Handler(global::Android.OS.Looper.MainLooper!);
        Context = view.Context!.ApplicationContext ?? view.Context!;
        float density = view.Resources?.DisplayMetrics?.Density ?? 1f;
        _density = density > 0 ? density : 1.0;
        _viewSize = new PixelSize(view.Width, view.Height);
        _screens = new AndroidScreens(this);
        _settings = new AndroidSystemSettings(Context);
        _clipboard = new AndroidClipboard(Context);
        Touch = new TouchInput(this);
        Ime = new AndroidIme(new ImeHost(this));
        Pen = new PenInput(this);
        view.Attach(this);
        var compositor = new Thread(ComposeLoop, 256 * 1024) { IsBackground = true, Name = "WPF NT compositor" };
        compositor.Start();
    }

    /// <inheritdoc/>
    public string Name => "Android";

    /// <summary>Gets the view that shows the windows (the current activity's).</summary>
    public AndroidHostView View => _view;

    /// <summary>Gets the application context.</summary>
    public global::Android.Content.Context Context { get; }

    /// <summary>Gets the activity that shows the windows, or null while there is none.</summary>
    public global::Android.App.Activity? CurrentActivity { get; internal set; }

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <inheritdoc/>
    public IPlatformClipboard Clipboard => _clipboard;

    /// <summary>Gets the system's dialogs: <c>AlertDialog</c> message boxes and the Storage Access Framework's document picker.</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs => _dialogs ??= new AndroidDialogs(this);

    private AndroidDialogs? _dialogs;

    /// <summary>Gets the media backend: Android's <c>MediaPlayer</c> (<see cref="AndroidMedia"/>).</summary>
    public global::WpfNt.Platform.Media.IPlatformMedia Media => _media ??= new AndroidMedia(Context);

    /// <summary>Gets the web engine of WebView2: Android's WebView (<see cref="AndroidWebEngine"/>).</summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine Web => _web ??= new AndroidWebEngine(this);

    private AndroidWebEngine? _web;

    private AndroidMedia? _media;

    /// <inheritdoc/>
    public IReadOnlyList<string> FontDirectories { get; } = ["/system/fonts", "/product/fonts"];

    /// <summary>Gets the display density: device pixels per logical unit.</summary>
    public double Density => _density;

    /// <summary>Gets the screen (the view) size in device pixels.</summary>
    public PixelSize ScreenSize
    {
        get
        {
            PixelSize size = _viewSize;
            if (size.Width > 0 && size.Height > 0)
            {
                return size;
            }

            global::Android.Util.DisplayMetrics? metrics = Context.Resources?.DisplayMetrics;
            return new PixelSize(Math.Max(1, metrics?.WidthPixels ?? 1080), Math.Max(1, metrics?.HeightPixels ?? 1920));
        }
    }

    /// <summary>
    /// Gets the screen area the windows use, in device pixels: the view without the system bars, the display cutout and
    /// the soft keyboard. Windows without an owner fill it; dialogs and popups stay inside it.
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

    /// <summary>Gets the area taken by the status bar, the navigation bar and the display cutout, in logical units (dp).</summary>
    public System.Windows.Thickness SafeAreaInsets => _insets.ToThickness(_density);

    /// <summary>Gets the area the soft keyboard takes at the bottom (beyond <see cref="SafeAreaInsets"/>), in logical units (dp).</summary>
    public double KeyboardInset => _keyboard.Bottom / _density;

    /// <summary>Raised on the UI thread when <see cref="SafeAreaInsets"/> or <see cref="KeyboardInset"/> changed (the windows are already resized).</summary>
    public event EventHandler? InsetsChanged;

    /// <summary>Gets whether the activity is visible (started and not stopped).</summary>
    public bool IsVisible { get; private set; } = true;

    /// <summary>
    /// Gets or sets the finder of the scrollable area under a point, for drag-to-scroll (set by
    /// <see cref="WpfNtActivity"/>, which knows WPF's visual tree). Arguments: the window, a point in its client area in
    /// logical units. Called on the UI thread.
    /// </summary>
    public Func<AndroidWindow, double, double, ITouchScrollTarget?>? ScrollTargetFinder { get; set; }

    /// <summary>Gets the touch input state machine (UI thread).</summary>
    internal TouchInput Touch { get; }

    /// <summary>Gets the input method's text handling (UI thread).</summary>
    internal AndroidIme Ime { get; }

    // The platform as the input method's text handling sees it: the active window, and the main thread's connection.
    private sealed class ImeHost(AndroidPlatform platform) : IAndroidImeHost
    {
        public IPlatformWindowClient? ActiveClient => platform.ActiveWindow?.Client;

        public void SendEditorState(EditorState state)
        {
            AndroidHostView view = platform.View;
            platform.RunOnMainThread(() => view.OnEditorState(state));
        }
    }

    /// <summary>Gets the text selection UI for WPF text boxes, with Android's toolbar (created on first use, UI thread).</summary>
    internal global::WpfNt.Platform.Mobile.TextSelectionUi TextSelection => _textSelection ??= new global::WpfNt.Platform.Mobile.TextSelectionUi(new AndroidTextEditMenu(this));

    private global::WpfNt.Platform.Mobile.TextSelectionUi? _textSelection;

    /// <summary>Gets the pen input.</summary>
    internal PenInput Pen { get; }

    /// <summary>Gets Android's main thread.</summary>
    public Thread MainThread { get; }

    /// <summary>Gets the thread WPF runs on (its dispatcher), once started.</summary>
    public Thread? UiThread { get; private set; }

    internal global::Android.OS.Handler Handler { get; }

    internal bool IsUiThread => Thread.CurrentThread == UiThread;

    /// <summary>Runs an action on Android's main thread (any thread; at once when called there).</summary>
    public void RunOnMainThread(Action action)
    {
        if (Thread.CurrentThread == MainThread)
        {
            AndroidDispatcherLoop.Guard(action);
        }
        else
        {
            Handler.Post(() => AndroidDispatcherLoop.Guard(action));
        }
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

        // WPF's layout and rendering recurse deeply (visual tree walks): a large stack, as the main thread's.
        var thread = new Thread(() => RunUiThread(start), 16 * 1024 * 1024) { Name = "WPF NT UI" };
        UiThread = thread;
        thread.Start();
    }

    private void RunUiThread(Action start)
    {
        System.Windows.Threading.Dispatcher dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += (s, e) =>
        {
            AndroidDispatcherLoop.Log(e.Exception);
            e.Handled = true;
        };
        AndroidDispatcherLoop.Guard(start);
        while (!dispatcher.HasShutdownStarted)
        {
            try
            {
                System.Windows.Threading.Dispatcher.Run();
                break;
            }
            catch (Exception e)
            {
                AndroidDispatcherLoop.Log(e);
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

    /// <summary>Gets whether input events wait to be handled (the dispatcher's background work waits for them).</summary>
    internal bool HasPendingInput
    {
        get
        {
            lock (_queueLock)
            {
                return _input.Count > 0;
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

            AndroidDispatcherLoop.Guard(next);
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
                AndroidDispatcherLoop.Guard(item.Action);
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

    // Composition: a thread of its own copies the windows' frames into the surface.

    /// <summary>Asks for the screen to be composed (any thread; coalesced).</summary>
    internal void RequestCompose() => _composeRequested.Set();

    private void ComposeLoop()
    {
        while (true)
        {
            _composeRequested.WaitOne();
            AndroidDispatcherLoop.Guard(() => _view.Compose());
        }
    }

    /// <summary>Gets the visible windows, bottom to top.</summary>
    public IReadOnlyList<AndroidWindow> VisibleWindows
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
    public AndroidWindow? ActiveWindow { get; private set; }

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) =>
        IsUiThread ? new AndroidDispatcherLoop(this, client) : new ManagedDispatcherLoop(client);

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        if (!IsUiThread)
        {
            throw new InvalidOperationException("WPF NT (Android): windows can only be created on the WPF UI thread (AndroidPlatform.UiThread).");
        }

        var window = new AndroidWindow(this, options, client, (IntPtr)_nextHandle++);
        lock (_lock)
        {
            _windows.Add(window);
        }

        return window;
    }

    internal void BringToFront(AndroidWindow window)
    {
        lock (_lock)
        {
            _windows.Remove(window);
            _windows.Add(window);
        }
    }

    internal void Remove(AndroidWindow window)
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
    internal void Activate(AndroidWindow window)
    {
        if (ActiveWindow == window)
        {
            return;
        }

        AndroidWindow? previous = ActiveWindow;
        ActiveWindow = window;
        previous?.Client.OnActivated(false);

        // In the background (paused), the window becomes active when the activity resumes.
        if (_resumed)
        {
            window.Client.OnActivated(true);
            SetApplicationActive(true);
        }
    }

    // The application is active while the activity is resumed and has an active window (WM_ACTIVATEAPP).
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
        IReadOnlyList<AndroidWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            if (windows[i].Kind == PlatformWindowKind.TopLevel)
            {
                Activate(windows[i]);
                return;
            }
        }
    }

    /// <summary>A new activity shows the application (main thread): its view becomes the screen.</summary>
    public void AttachView(AndroidHostView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (ReferenceEquals(_view, view))
        {
            return;
        }

        _view = view;
        view.Attach(this);
        OnViewSizeChanged(view.Width, view.Height);
    }

    /// <summary>The view changed size (rotation, multi-window; main thread): full-screen windows follow it.</summary>
    internal void OnViewSizeChanged(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        float density = _view.Resources?.DisplayMetrics?.Density ?? (float)_density;
        PostInput(() =>
        {
            _viewSize = new PixelSize(width, height);
            _density = density > 0 ? density : _density;
            OnScreenChanged();
        });
    }

    /// <summary>The system bars, the display cutout or the soft keyboard changed (main thread; device pixels).</summary>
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
            global::Android.Util.Log.Info("WpfNt", $"insets: safe area {safeArea}, keyboard {keyboard} (device pixels)");
            OnScreenChanged();
            InsetsChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnScreenChanged()
    {
        _screens.RaiseChanged();
        foreach (AndroidWindow window in VisibleWindows)
        {
            window.OnScreenChanged();
        }

        RequestCompose();
    }

    private bool _resumed = true;

    /// <summary>The activity resumed (true: in the foreground) or paused (main thread).</summary>
    internal void OnResumed(bool resumed)
    {
        PostInput(() =>
        {
            if (_resumed == resumed)
            {
                return;
            }

            _resumed = resumed;
            if (ActiveWindow is { } window)
            {
                window.Client.OnActivated(resumed);
                SetApplicationActive(resumed);
            }
        });
    }

    /// <summary>The activity started (true: visible) or stopped (main thread): rendering stops while it is not visible.</summary>
    internal void OnVisible(bool visible)
    {
        PostInput(() =>
        {
            if (IsVisible == visible)
            {
                return;
            }

            IsVisible = visible;
            foreach (AndroidWindow window in VisibleWindows)
            {
                window.Client.OnVisibilityChanged(visible);
            }

            RequestCompose();
        });
    }

    /// <summary>Android asks for memory (main thread): frames of hidden windows are dropped (rendered again when shown). No collection is forced: the runtime collects on its own.</summary>
    internal void OnTrimMemory(bool uiHidden)
    {
        PostInput(() =>
        {
            if (uiHidden && !IsVisible)
            {
                lock (_lock)
                {
                    foreach (AndroidWindow window in _windows)
                    {
                        window.DropFrame();
                    }
                }
            }
        });
    }

    /// <summary>
    /// The Back button (main thread): closes the topmost popup (Escape, as WPF's combo boxes, menus and the command
    /// palette close on it), else asks the topmost owned window (a dialog) to close, else goes back in the application
    /// when it can (<see cref="WpfNt.Platform.Input.SystemBack"/>: a navigation shell's sections and pages). Returns
    /// false when none of these applies (the activity then does what Back does by default).
    /// </summary>
    public bool OnBack()
    {
        IReadOnlyList<AndroidWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            AndroidWindow w = windows[i];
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

        return WpfNt.Platform.Input.SystemBack.Request();
    }

    /// <summary>Sends a key press (down and up) to a window.</summary>
    internal static void SendKey(AndroidWindow window, int virtualKey, KeyModifiers modifiers = KeyModifiers.None)
    {
        int time = Environment.TickCount;
        window.Client.OnKey(new KeyEvent(true, virtualKey, 0, false, modifiers, time));
        window.Client.OnKey(new KeyEvent(false, virtualKey, 0, false, modifiers, time));
    }

    /// <summary>Finds the window under a screen point (device pixels): popups first, then top-level windows, topmost first.</summary>
    internal AndroidWindow? WindowAt(double x, double y, out bool blocked)
    {
        blocked = false;
        IReadOnlyList<AndroidWindow> windows = VisibleWindows;
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            AndroidWindow w = windows[i];
            if (w.Kind == PlatformWindowKind.Popup && w.Contains(x, y))
            {
                return w;
            }
        }

        for (int i = windows.Count - 1; i >= 0; i--)
        {
            AndroidWindow w = windows[i];
            if (w.Kind != PlatformWindowKind.TopLevel)
            {
                continue;
            }

            if (w.Contains(x, y))
            {
                return w;
            }

            // An owned window (a dialog) is modal on a phone: touches outside it go nowhere.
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

    public System.Windows.Thickness ToThickness(double density) => new(Left / density, Top / density, Right / density, Bottom / density);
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

    /// <summary>The finger was lifted: the moves that follow are a fling (see <c>ISystemSettings.TouchScrollChaining</c>: on Android it goes on in the areas around the one it moves, at its end).</summary>
    void End()
    {
    }

    /// <summary>Gets whether the pan ended (<see cref="End"/>) with the content pulled past its end: it springs back, and no fling starts.</summary>
    bool SpringsBack => false;
}

/// <summary>The screen: the view's bounds in device pixels (the work area inside the insets) and the display density.</summary>
internal sealed class AndroidScreens : IScreens
{
    private readonly AndroidPlatform _platform;

    internal AndroidScreens(AndroidPlatform platform) => _platform = platform;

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

/// <summary>System settings for a touch screen: Roboto, larger double-tap and drag distances, the night mode.</summary>
internal sealed class AndroidSystemSettings : SystemSettings
{
    private readonly global::Android.Content.Context _context;

    internal AndroidSystemSettings(global::Android.Content.Context context) => _context = context;

    private float Density => _context.Resources?.DisplayMetrics?.Density ?? 1f;

    public override int DoubleClickTime => 400;

    public override int DoubleClickDistance => (int)Math.Round(24 * Density);

    public override int DragDistance => (int)Math.Round(8 * Density);

    public override int MouseHoverTime => 600;

    public override int CaretWidth => Math.Max(1, (int)Math.Round(Density));

    // AndroidX nested scrolling (NestedScrollingChild3/Parent3: RecyclerView, NestedScrollView): what the view under
    // the finger cannot use of a drag goes to its parent in the same drag (dispatchNestedScroll with the unconsumed
    // distance), and a fling at the child's edge goes on in the parent (the fling's unconsumed distance, TYPE_NON_TOUCH).
    public override TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.HandOver;

    public override bool PrefersDarkTheme =>
        ((_context.Resources?.Configuration?.UiMode ?? 0) & global::Android.Content.Res.UiMode.NightMask) == global::Android.Content.Res.UiMode.NightYes;

    // Developer options or Accessibility > "Remove animations": the animator duration scale is 0.
    public override bool ReduceMotion
    {
        get
        {
            try
            {
                return global::Android.Provider.Settings.Global.GetFloat(_context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public override bool AnimationsEnabled => !ReduceMotion;

    protected override string UserInterfaceFontFamily => "Roboto";
}
