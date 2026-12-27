// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.Remote.RemotePlatform))]

namespace WpfNt.Platform.Remote;

/// <summary>
/// The remote backend (docs/REMOTE.md): the application runs here, on a server, and a web browser shows it. Every
/// platform window is an element of the page with a canvas (client/wpf-nt.js); the page's calls go over a WebSocket
/// (<see cref="RemoteInterop"/>, <see cref="RemoteHost"/>), its DOM input comes back as events the dispatcher loop
/// reads like a desktop backend's, and the pixels go as frames (<see cref="RemoteFrames"/>). The loop blocks as on a
/// desktop, so <c>ShowDialog</c> and <c>MessageBox.Show</c> work unchanged. Selected by <c>WPFNT_PLATFORM=remote</c>
/// (<c>wpf-nt serve</c> sets it); never chosen by default. The platform classes started as a copy of the browser
/// backend's (WpfNt.Platform.Browser) and are maintained on their own.
/// </summary>
public sealed class RemotePlatform : IPlatform, IWindowingPlatform
{
    /// <summary>Numbers per queued event (wpf-nt.js).</summary>
    internal const int Slot = 8;

    private const int EventPointer = 1, EventWheel = 2, EventLeave = 3, EventKey = 4, EventText = 5, EventComposition = 6,
        EventResize = 7, EventClipboard = 8, EventPageFocus = 9, EventVisibility = 10, EventWindowMove = 11, EventWindowClose = 12,
        EventColorScheme = 13, EventTouch = 14, EventTouchUi = 15, EventFilesPicked = RemoteHost.EventFilesPicked,
        EventDrag = RemoteHost.EventDrag, EventDrop = RemoteHost.EventDrop, EventFling = 20, EventWebView = 21,
        EventTextEdit = 22, EventTextSelect = 23, EventTextScroll = 24,
        EventSequence = 25; // only numbers the input before it (AppliedInput)

    private readonly List<RemoteWindow> _windows = new(); // bottom to top
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly RemoteSettings _settings = new();
    private readonly RemoteScreens _screens = new();
    private readonly RemoteClipboard _clipboard = new();
    private readonly Dictionary<int, Action<string[]?>> _pickRequests = [];
    private RemoteWindow? _active;
    private RemoteWindow? _lastActive;
    private RemoteWindow? _capture;
    private RemoteWindow? _pressed;
    private RemoteWindow? _hover;
    private RemoteWindow? _dragWindow;
    private int _nextId = 1;
    private int _nextRequest = 1;
    private int _buttonsDown;
    private bool _pageFocused = true;
    private bool _touchUi;

    // Double clicks are counted here (the page's dblclick comes after both clicks were delivered).
    private double _lastDownX, _lastDownY, _lastDownTime;
    private int _lastDownButton = -1;
    private int _clickCount;
    private RemoteTouchInput? _touch;
    private int _uiThread = -1;

    /// <summary>
    /// Starts the remote host as the environment says (<c>WPFNT_REMOTE</c>: serve's socket, or the page served on
    /// loopback) and waits for the first browser: its screen is the application's.
    /// </summary>
    public RemotePlatform()
        : this(StartHost())
    {
    }

    /// <summary>A platform on a host that is already started (tests).</summary>
    internal RemotePlatform(RemoteHost host)
    {
        Host = host;
        RemoteInterop.Remote = host;
        _clipboard.ReadSystemText = () => host.ReadClipboard(RemoteHost.ClipboardReadTimeout);
        ApplyScreen(host.ScreenInfo(), initial: true);
    }

    private static RemoteHost StartHost()
    {
        if (RemoteInterop.Remote is { } running)
        {
            return running;
        }

        RemoteHost host = RemoteServer.Start();
        Remote.ApplyLocale(host);
        host.Abandoned = () =>
        {
            // Nobody came back (a closed tab, a lost connection): the application ends, as when its user closes it,
            // and is ended if it does not.
            Remote.ShutDownApplication();
            _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => Environment.Exit(0), TaskScheduler.Default);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            host.Shutdown(Remote.EndPageText);
            RemoveUploads();
        };
        return host;
    }

    internal RemoteHost Host { get; }

    private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_REMOTE_TRACE") == "1";

    /// <summary>Gets whether WPFNT_REMOTE_TRACE=1 (callers test it before they format a line).</summary>
    internal static bool TraceEnabled => s_trace;

    /// <summary>Writes a line to the standard error when WPFNT_REMOTE_TRACE=1.</summary>
    internal static void Trace(string text)
    {
        if (s_trace)
        {
            Console.Error.WriteLine("WPFNT-REMOTE " + text);
        }
    }

    private static readonly bool s_stats = Environment.GetEnvironmentVariable("WPFNT_REMOTE_STATS") == "1";
    private static readonly long s_statsStart = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>
    /// Gets whether WPFNT_REMOTE_STATS=1: a line per wheel event, present and frame, with times, sizes and the managed
    /// memory (docs/REMOTE.md, "Measuring"). Callers test it before they format a line.
    /// </summary>
    internal static bool StatsEnabled => s_stats;

    /// <summary>Milliseconds since the start, for the stats lines.</summary>
    internal static double StatsNow => System.Diagnostics.Stopwatch.GetElapsedTime(s_statsStart).TotalMilliseconds;

    /// <summary>Writes a stats line ("WPFNT-STATS t=... text") to the standard error when WPFNT_REMOTE_STATS=1.</summary>
    internal static void Stats(string text)
    {
        if (s_stats)
        {
            Console.Error.WriteLine(FormattableString.Invariant($"WPFNT-STATS t={StatsNow:F1} {text}"));
        }
    }

    /// <inheritdoc/>
    public string Name => "Remote";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <inheritdoc/>
    public bool SupportsTransparency => true;

    /// <inheritdoc/>
    public bool KeepsWindowsOnScreen => true; // the screen is the page, as small as a phone's

    /// <inheritdoc/>
    public IPlatformClipboard Clipboard => _clipboard;

    /// <summary>Gets the page that shows the application (<see cref="WpfNt.Web.Browser"/>).</summary>
    public IPlatformBrowser Browser { get; } = new RemoteBrowser();

    /// <summary>Gets the web engine: iframes in the user's page (<see cref="global::WpfNt.Platform.Web.PageFrameWebEngine"/>).</summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine Web => _web ??= new global::WpfNt.Platform.Web.PageFrameWebEngine("Remote", new PageFrames());

    private global::WpfNt.Platform.Web.PageFrameWebEngine? _web;

    private sealed class PageFrames : global::WpfNt.Platform.Web.IPageFrames
    {
        public int WindowId(IPlatformWindow window) => window is RemoteWindow remote ? remote.Id : -1;

        public void Call(string function, params object?[] arguments) => RemoteInterop.Call(function, arguments);
    }

    /// <summary>Gets the file dialogs: uploads and downloads (docs/REMOTE.md, "Platform services").</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs? Dialogs { get; } = NativeUI.RemoteFiles == NativeUIRemoteFiles.Server ? null : new RemoteDialogs();

    /// <summary>
    /// Plays a system sound in the page, as the browser backend does: a short tone of its own per sound (WebAudio;
    /// client/wpf-nt.js <c>playSystemSound</c>), silent until the user has interacted with the page (the browsers'
    /// autoplay rule) and while no page is connected (a sound is not kept for the next one).
    /// </summary>
    public bool PlaySystemSound(PlatformSystemSound sound)
    {
        if (RemoteInterop.Remote is null)
        {
            return false;
        }

        RemoteInterop.PlaySystemSound((int)sound);
        return true;
    }

    /// <summary>Gets the device pixels per CSS pixel (the browser's <c>devicePixelRatio</c>).</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>Gets the page's size in CSS pixels.</summary>
    public (double Width, double Height) PageSize { get; private set; }

    /// <summary>Gets whether the application's main window is the page (<see cref="Remote.MainWindowIsPage"/>, read when the platform is created).</summary>
    public bool PageMode { get; } = Remote.MainWindowIsPage;

    /// <summary>Gets the window that is the page: the application's main window, in page mode.</summary>
    internal RemoteWindow? MainWindow { get; set; }

    internal RemoteWindow? ActiveWindow => _active;

    internal IReadOnlyList<RemoteWindow> Windows => _windows;

    /// <summary>The page window of a presentation source and its CSS pixels per logical unit (TextMirror).</summary>
    private bool LocateTextMirror(System.Windows.PresentationSource source, out int window, out double css)
    {
        foreach (RemoteWindow candidate in _windows)
        {
            if (!candidate.IsDisposed && ReferenceEquals(candidate.Client, source))
            {
                window = candidate.Id;
                css = Scale > 0 && candidate.Scale > 0 ? candidate.Scale / Scale : 1;
                return true;
            }
        }

        window = 0;
        css = 1;
        return false;
    }

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) => new RemoteDispatcherLoop(this, client);

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        if (_nextId == 1)
        {
            // The scroll regions go with the frames, as the UI thread knew them when it committed what the pixels show
            // (docs/REMOTE.md, "Local scrolling"); the page learns there too where text is taken (the soft keyboard).
            _uiThread = Environment.CurrentManagedThreadId;
            WpfNt.Platform.Windowing.CompositionFrames.Committing = () =>
            {
                RemoteTextInput.UpdateTextAreas(this);
                return RemoteScrollRegions.Capture(this);
            };

            // The soft keyboard follows WPF's keyboard focus (the UI thread, once WPF runs).
            RemoteTextInput.Register();
            Mobile.TextMirror.Register(LocateTextMirror, (id, values, text, font) =>
            {
                if (RemoteInterop.Remote is not null)
                {
                    RemoteInterop.SetTextMirror(id, values, text, font);
                }
            });
            if (Remote.TouchUserInterface ?? _touchUi)
            {
                Mobile.MobileScrollBars.IsEnabled = true;
            }
        }

        var window = new RemoteWindow(this, options, client, _nextId++);
        _windows.Add(window);
        return window;
    }

    // --- Events ------------------------------------------------------------------------------------------------------

    internal bool HasEvents => !_posted.IsEmpty || Host.HasEvents;

    /// <summary>Gets whether this is the thread the windows were created on (the UI thread).</summary>
    internal bool IsUiThread => _uiThread == Environment.CurrentManagedThreadId;

    /// <summary>
    /// Gets the highest sequence number of the input events applied so far: the page stamps its touch, wheel and fling
    /// events in their last slot, and the frames carry this with the scroll regions, so that the page knows which of its
    /// local scrolls the server's pixels already show (docs/REMOTE.md, "Local scrolling").
    /// </summary>
    internal long AppliedInput { get; private set; }

    /// <summary>Gets the touch input (null until the first finger; the tests).</summary>
    internal RemoteTouchInput? TouchInput => _touch;

    /// <summary>Runs an action as a platform event, on the UI thread after the current work (any thread).</summary>
    internal void Post(Action action)
    {
        _posted.Enqueue(action);
        Host.Wakeup();
    }

    /// <summary>Handles the posted actions and the events the page sent.</summary>
    internal void ProcessEvents()
    {
        while (_posted.TryDequeue(out Action? action))
        {
            Guard(action);
        }

        double[] events = Host.TakeEvents();
        if (events.Length == 0)
        {
            return;
        }

        string[] texts = Host.TakeTexts();
        for (int i = 0; i + Slot <= events.Length; i += Slot)
        {
            int index = i;
            Guard(() => Handle(events.AsSpan(index, Slot), texts));
        }
    }

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (Remote.ReportUnhandled(e))
        {
        }
    }

    private void Handle(ReadOnlySpan<double> e, string[] texts)
    {
        if (TraceEnabled)
        {
            Trace($"event {e[0]} {e[1]} {e[2]} {e[3]} {e[4]} {e[5]}");
        }

        int type = (int)e[0];
        if (type is EventTouch or EventWheel or EventFling or EventTextScroll or EventSequence && e[7] > AppliedInput)
        {
            AppliedInput = (long)e[7];
        }

        switch (type)
        {
            case EventPointer:
                OnPointer((int)e[1], e[2] * Scale, e[3] * Scale, (int)e[4], (KeyModifiers)(int)e[5], (int)e[6], (int)e[7]);
                break;
            case EventWheel:
            {
                // A wheel step: a viewport it scrolls gets a scroll layer with a small margin (ScrollInput).
                WpfNt.Platform.Input.ScrollInput.NoteWheel();
                RemoteWindow? target = _capture ?? WindowAt(e[2] * Scale, e[3] * Scale);
                if (target is { IsEnabled: true })
                {
                    double start = StatsEnabled ? StatsNow : 0;
                    PixelPoint p = target.ScreenPosition;

                    // A list that scrolls by items counts a notch from its last layout: laid out between notches that come
                    // together, as on a slow link, it scrolls all of them (as the page has).
                    if (target.Client is System.Windows.PresentationSource { RootVisual: System.Windows.UIElement root })
                    {
                        root.UpdateLayout();
                    }

                    target.Client.OnPointer(new PointerEvent(PointerEventKind.Wheel, (e[2] * Scale) - p.X, (e[3] * Scale) - p.Y, PointerButton.None, 0, e[4], e[5], (KeyModifiers)(int)e[6], Environment.TickCount));
                    if (StatsEnabled)
                    {
                        Stats(FormattableString.Invariant($"wheel {target.Id} dx={e[4]} dy={e[5]} handled={StatsNow - start:F1}ms"));
                    }
                }

                break;
            }

            case EventLeave:
                SetHover(null);
                break;
            case EventKey:
                KeyTarget()?.Client.OnKey(new KeyEvent((int)e[1] != 0, (int)e[2], 0, (int)e[3] != 0, (KeyModifiers)(int)e[4], Environment.TickCount));
                break;
            case EventText:
                KeyTarget()?.Client.OnTextInput(Text(texts, (int)e[2]));
                break;
            case EventComposition:
            {
                string text = Text(texts, (int)e[2]);
                CompositionEvent composition = (int)e[1] switch
                {
                    0 => CompositionEvent.Start(),
                    1 => CompositionEvent.Update(text),
                    _ => text.Length > 0 ? CompositionEvent.Commit(text) : CompositionEvent.Cancel(),
                };
                KeyTarget()?.Client.OnComposition(composition);
                break;
            }

            case EventResize or EventColorScheme or EventTouchUi:
                OnScreenChanged(e.Slice(1, 6).ToArray());
                break;
            case EventClipboard:
                _clipboard.SetFromPage(Text(texts, (int)e[2]));
                break;
            case EventPageFocus:
                OnPageFocus((int)e[1] != 0);
                break;
            case EventVisibility:
                foreach (RemoteWindow window in _windows.ToArray())
                {
                    if (window.IsVisible)
                    {
                        window.Client.OnVisibilityChanged((int)e[1] != 0);
                    }
                }

                break;
            case EventWindowMove:
                Find((int)e[1])?.MovedByUser(e[2], e[3]);
                break;
            case EventWindowClose:
                if (Find((int)e[1]) is { IsEnabled: true } closing && closing.Client.OnCloseRequested())
                {
                    closing.Dispose();
                }

                break;
            case EventTouch:
                (_touch ??= new RemoteTouchInput(this)).OnTouch((int)e[1], (int)e[4], e[2] * Scale, e[3] * Scale, (int)e[5] != 0, (int)e[6]);
                break;
            case EventTextEdit: // the text field over the focused text box (TextMirror): start, text, end
                Mobile.TextMirror.OnEdit((int)e[1], (int)e[3], Text(texts, (int)e[2]));
                break;
            case EventTextSelect: // anchor, caret
                Mobile.TextMirror.OnSelect((int)e[1], (int)e[2]);
                break;
            case EventTextScroll: // x, y (CSS pixels)
                Mobile.TextMirror.OnScroll(e[1], e[2]);
                break;
            case EventWebView: // a web view's iframe: view, kind, text, extra, ok, request (PageFrameWebEngine.OnEvent)
                _web?.OnEvent((int)e[1], (int)e[2], Text(texts, (int)e[3]), Text(texts, (int)e[4]), (int)e[5] != 0, (int)e[6]);
                break;
            case EventFling: // a step of the page's fling after a lift: the finger's id, dx, dy (CSS pixels, the finger's direction)
                _touch?.OnFlingStep((int)e[1], e[2] * Scale, e[3] * Scale);
                break;
            case EventFilesPicked: // request, first file, count (-1: cancelled)
                if (_pickRequests.Remove((int)e[1], out Action<string[]?>? picked))
                {
                    picked((int)e[3] < 0 ? null : ReceiveFiles((int)e[2], (int)e[3]));
                }

                break;
            case EventDrag: // kind (0 over, 2 left the page), x, y, modifiers, kinds (1 files, 2 text), allowed effects
                OnDrag((int)e[1], e[2] * Scale, e[3] * Scale, (KeyModifiers)(int)e[4], (int)e[5], (PlatformDragEffects)(int)e[6]);
                break;
            case EventDrop: // x, y, first file, file count, text index (-1: none), modifiers
                OnDrop(e[1] * Scale, e[2] * Scale, (int)e[3], (int)e[4], (int)e[5] >= 0 ? Text(texts, (int)e[5]) : null, (KeyModifiers)(int)e[6]);
                break;
        }
    }

    private static string Text(string[] texts, int index) => index >= 0 && index < texts.Length ? texts[index] ?? string.Empty : string.Empty;

    private RemoteWindow? Find(int id)
    {
        foreach (RemoteWindow window in _windows)
        {
            if (window.Id == id)
            {
                return window;
            }
        }

        return null;
    }

    // The window that gets the keys: the active one, else the topmost visible top-level window (the page may have the
    // focus while WPF has activated nothing yet).
    private RemoteWindow? KeyTarget() => _active is { IsVisible: true } active ? active : _pageFocused ? TopmostTopLevel() : null;

    /// <summary>The topmost visible window at a point of the page (device pixels), or null.</summary>
    internal RemoteWindow? WindowAt(double x, double y)
    {
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            if (_windows[i].IsVisible && _windows[i].Contains(x, y))
            {
                return _windows[i];
            }
        }

        return null;
    }

    /// <summary>
    /// A finger as the mouse (<see cref="RemoteTouchInput"/>): kind 0 move, 1 down, 2 up, 3 cancel, at a point of the
    /// page (device pixels); <paramref name="clicks"/> is the click count the touch rules counted (0: counted here).
    /// </summary>
    internal void OnTouchPointer(int kind, double x, double y, int button, int time, int clicks) =>
        OnPointer(kind, x, y, button, KeyModifiers.None, time, 1, clicks);

    /// <summary>The finger was lifted after a pan or a touch that was not the mouse: the pointer leaves the windows.</summary>
    internal void TouchLeave() => SetHover(null);

    private void OnPointer(int kind, double x, double y, int button, KeyModifiers modifiers, int time, int pointerType, int clicks = 0)
    {
        // The window the event goes to: the one holding WPF's capture, else the one the buttons went down in (the
        // implicit grab of a desktop), else the one under the pointer.
        RemoteWindow? target = _capture ?? _pressed ?? WindowAt(x, y);
        Input.InputState.SetCursorPosition((int)Math.Round(x), (int)Math.Round(y));
        if (kind == 1)
        {
            if (_capture is null && target is { Kind: PlatformWindowKind.TopLevel })
            {
                if (!target.IsEnabled)
                {
                    // Disabled by a modal dialog: the dialog stays active and comes to the front.
                    if (_active is not null)
                    {
                        BringToFront(_active);
                    }

                    return;
                }

                if (_active != target)
                {
                    Activate(target);
                }
            }

            double now = time;
            bool repeat = button == _lastDownButton && now - _lastDownTime <= _settings.DoubleClickTime
                && Math.Abs(x - _lastDownX) <= _settings.DoubleClickDistance * Scale && Math.Abs(y - _lastDownY) <= _settings.DoubleClickDistance * Scale;
            _clickCount = clicks > 0 ? clicks : repeat ? _clickCount + 1 : 1;
            _lastDownButton = button;
            _lastDownTime = now;
            _lastDownX = x;
            _lastDownY = y;
            _buttonsDown++;
            _pressed ??= target;
        }

        if (target is null)
        {
            if (kind == 2 || kind == 3)
            {
                Released();
            }

            SetHover(null);
            return;
        }

        SetHover(target);

        // The device behind the event: WPF's MouseEventArgs.StylusDevice is the finger's or the pen's (docs/TOUCH.md).
        PointerSource source = pointerType switch { 1 => PointerSource.Touch, 2 => PointerSource.Pen, _ => PointerSource.Mouse };
        PixelPoint origin = target.ScreenPosition;
        double localX = x - origin.X, localY = y - origin.Y;
        PointerButton pointerButton = button switch
        {
            0 => PointerButton.Left,
            1 => PointerButton.Middle,
            2 => PointerButton.Right,
            3 => PointerButton.XButton1,
            4 => PointerButton.XButton2,
            _ => PointerButton.None,
        };
        switch (kind)
        {
            case 0:
                target.Client.OnPointer(new PointerEvent(PointerEventKind.Move, localX, localY, PointerButton.None, 0, 0, 0, modifiers, time) { Source = source });
                break;
            case 1:
                target.Client.OnPointer(new PointerEvent(PointerEventKind.ButtonDown, localX, localY, pointerButton, _clickCount, 0, 0, modifiers, time) { Source = source });
                break;
            default:
                Released();
                target.Client.OnPointer(new PointerEvent(PointerEventKind.ButtonUp, localX, localY, pointerButton, 1, 0, 0, modifiers, time) { Source = source });
                if (pointerType == 1 || kind == 3)
                {
                    // A finger that lifted is nowhere; a canceled pointer too.
                    SetHover(null);
                }

                break;
        }
    }

    private void Released()
    {
        _buttonsDown = Math.Max(0, _buttonsDown - 1);
        if (_buttonsDown == 0)
        {
            _pressed = null;
        }
    }

    private void SetHover(RemoteWindow? window)
    {
        if (_hover == window)
        {
            return;
        }

        RemoteWindow? old = _hover;
        _hover = window;
        if (old is { IsDisposed: false })
        {
            old.Client.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, KeyModifiers.None, Environment.TickCount));
        }
    }

    private void OnPageFocus(bool focused)
    {
        if (_pageFocused == focused)
        {
            return;
        }

        _pageFocused = focused;
        if (!focused)
        {
            _buttonsDown = 0;
            _pressed = null;
            if (_active is { } active)
            {
                _lastActive = active;
                _active = null;
                active.Client.OnActivated(false);
            }

            PlatformServices.RaiseApplicationActivationChanged(false);
        }
        else
        {
            // The user may have copied something elsewhere: a paste reads the browser's clipboard again.
            _clipboard.MarkStale();
            PlatformServices.RaiseApplicationActivationChanged(true);
            if (_active is null && (_lastActive is { IsDisposed: false, IsVisible: true } ? _lastActive : TopmostTopLevel()) is { } window)
            {
                Activate(window);
            }
        }
    }

    private void OnScreenChanged(double[] info)
    {
        ApplyScreen(info, initial: false);
        RemoteTextInput.PageHeightChanged(PageSize.Height);
        foreach (RemoteWindow window in _windows.ToArray())
        {
            window.PageChanged();
        }
    }

    // [width, height, devicePixelRatio, dark, reduced motion, touch-first] of the page.
    private void ApplyScreen(double[] info, bool initial)
    {
        PageSize = (info[0], info[1]);
        Scale = info[2] > 0 ? info[2] : 1;
        _screens.Set(new PixelRect(0, 0, (int)Math.Round(info[0] * Scale), (int)Math.Round(info[1] * Scale)), Scale);
        _settings.Update(info.Length > 3 && info[3] != 0, info.Length > 4 && info[4] != 0);
        bool touch = info.Length > 5 && info[5] != 0;
        if (touch != _touchUi || initial)
        {
            _touchUi = touch;
            if (!initial)
            {
                Mobile.MobileScrollBars.IsEnabled = Remote.TouchUserInterface ?? _touchUi;
            }
        }
    }

    // --- Drag and drop from the user's computer ------------------------------------------------------------------------

    private PlatformDragEffects _dragAllowed = PlatformDragEffects.Copy | PlatformDragEffects.Move | PlatformDragEffects.Link;
    private (bool Files, bool Text) _dragKinds;

    /// <summary>
    /// Files or text dragged over the page (kind 0) or out of it (2). The window under the pointer gets the drag (WPF's
    /// DragEnter, DragOver, DragLeave) with the formats only: a page cannot read what is dragged before the drop, so
    /// the file list is empty until then (as SDL gives it). The page gets the effect the element chose: the browser's
    /// drop cursor.
    /// </summary>
    private void OnDrag(int kind, double x, double y, KeyModifiers modifiers, int kinds, PlatformDragEffects allowed)
    {
        RemoteWindow? target = kind == 0 ? WindowAt(x, y) : null;
        if (_dragWindow is { } previous && previous != target)
        {
            _dragWindow = null;
            if (!previous.IsDisposed)
            {
                previous.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, [], modifiers));
            }
        }

        if (target is null || !target.IsEnabled)
        {
            if (kind == 0)
            {
                Host.Call("setDropEffect", "none");
            }

            return;
        }

        bool enter = _dragWindow != target;
        _dragWindow = target;
        _dragAllowed = allowed == PlatformDragEffects.None ? PlatformDragEffects.Copy : allowed;
        _dragKinds = ((kinds & 1) != 0, (kinds & 2) != 0);
        PixelPoint origin = target.ScreenPosition;
        PlatformDragEffects effect = target.Client.OnDragDrop(new FileDropEvent(enter ? FileDropEventKind.Enter : FileDropEventKind.Over, x - origin.X, y - origin.Y,
            [], modifiers, _dragKinds.Text && !_dragKinds.Files ? string.Empty : null, _dragAllowed));
        RemoteInterop.SetDropEffect(EffectName(effect));
    }

    /// <summary>Files (uploaded now into the session's folder) or text dropped on a window of the page.</summary>
    private void OnDrop(double x, double y, int first, int count, string? text, KeyModifiers modifiers)
    {
        string[] files = count > 0 ? ReceiveFiles(first, count) ?? [] : [];
        RemoteWindow? target = WindowAt(x, y);
        if (_dragWindow is { } previous && previous != target && !previous.IsDisposed)
        {
            previous.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, [], modifiers));
        }

        bool dragged = _dragWindow == target;
        _dragWindow = null;
        if (target is null)
        {
            return;
        }

        PixelPoint origin = target.ScreenPosition;
        if (files.Length == 0 && string.IsNullOrEmpty(text))
        {
            if (dragged)
            {
                target.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, [], modifiers));
            }

            return;
        }

        if (!dragged)
        {
            target.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Enter, x - origin.X, y - origin.Y, [], modifiers, null, _dragAllowed));
        }

        target.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Drop, x - origin.X, y - origin.Y, files, modifiers, string.IsNullOrEmpty(text) ? null : text, _dragAllowed));
    }

    private static string EffectName(PlatformDragEffects effect) =>
        (effect & PlatformDragEffects.Copy) != 0 ? "copy"
        : (effect & PlatformDragEffects.Move) != 0 ? "move"
        : (effect & PlatformDragEffects.Link) != 0 ? "link"
        : "none";

    // --- Files from the page ---------------------------------------------------------------------------------------

    /// <summary>Asks the page for files (the browser's file chooser); <paramref name="picked"/> gets their paths on the server, or null.</summary>
    internal void PickFiles(string accept, bool multiple, Action<string[]?> picked)
    {
        int request = _nextRequest++;
        _pickRequests[request] = picked;
        RemoteInterop.PickFiles(request, accept, multiple);
    }

    /// <summary>Why the files the page sent are refused (too large, or <see cref="Remote.Uploading"/>), or null.</summary>
    internal static string? RefuseUpload(int first, int count)
    {
        long total = 0;
        string[] names = new string[count];
        long[] sizes = new long[count];
        for (int i = 0; i < count; i++)
        {
            sizes[i] = RemoteInterop.FileSize(first + i);
            names[i] = Path.GetFileName(RemoteInterop.FileName(first + i));
            total += sizes[i];
        }

        if (total > RemoteInterop.MaxUpload)
        {
            return RemoteUpload.TooLarge(RemoteInterop.MaxUpload);
        }

        return Remote.AllowUpload(names, sizes) ? null : RemoteUpload.Refused;
    }

    /// <summary>Where the files the page sends (dropped, picked) are written: one folder per process, removed at its end.</summary>
    internal static readonly string UploadRoot = Path.Combine(Path.GetTempPath(), $"wpfnt-remote-{Environment.ProcessId}");

    private static int s_uploads;

    internal static void RemoveUploads()
    {
        try
        {
            if (Directory.Exists(UploadRoot))
            {
                Directory.Delete(UploadRoot, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A new folder of the session on the server, which only its user can open.</summary>
    internal static string NewFolder()
    {
        string folder = Path.Combine(UploadRoot, (++s_uploads).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(UploadRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return folder;
    }

    /// <summary>
    /// Writes the files the page sent (picked or dropped: the index of the first, how many) into a new folder of the
    /// session and returns their paths; null when they are refused: the page says so.
    /// </summary>
    private static string[]? ReceiveFiles(int first, int count)
    {
        if (RefuseUpload(first, count) is { } refusal)
        {
            RemoteInterop.FilesDone();
            RemoteInterop.Notice(refusal);
            return null;
        }

        string folder = NewFolder();
        string[] paths = new string[count];
        for (int i = 0; i < count; i++)
        {
            string name = Path.GetFileName(RemoteInterop.FileName(first + i).Replace('\\', '/'));
            if (string.IsNullOrEmpty(name) || name is "." or "..")
            {
                name = $"file{i + 1}";
            }

            paths[i] = Path.Combine(folder, name);
            File.WriteAllBytes(paths[i], RemoteInterop.FileData(first + i));
        }

        RemoteInterop.FilesDone();
        return paths;
    }

    // --- Activation, capture and z-order -----------------------------------------------------------------------------

    internal void Activate(RemoteWindow window)
    {
        BringToFront(window);
        if (_active == window || !_pageFocused)
        {
            _lastActive = window;
            return;
        }

        RemoteWindow? previous = _active;
        _active = window;
        _lastActive = window;
        if (previous is { IsDisposed: false })
        {
            previous.Client.OnActivated(false);
        }

        if (_active == window)
        {
            window.Client.OnActivated(true);
        }
    }

    internal void Deactivated(RemoteWindow window)
    {
        if (_capture == window)
        {
            _capture = null;
        }

        if (_pressed == window)
        {
            _pressed = null;
        }

        if (_hover == window)
        {
            _hover = null;
        }

        if (_dragWindow == window)
        {
            _dragWindow = null;
        }

        if (_lastActive == window)
        {
            _lastActive = null;
        }

        if (_active == window)
        {
            _active = null;
            if (!window.IsDisposed)
            {
                window.Client.OnActivated(false);
            }

            // As a window manager: the owner of a closed window, else the topmost one, becomes active.
            RemoteWindow? next = window.Owner is { IsVisible: true, IsDisposed: false, Kind: PlatformWindowKind.TopLevel } owner ? owner : TopmostTopLevel();
            if (next is not null && _pageFocused)
            {
                Post(() =>
                {
                    if (_active is null && next is { IsVisible: true, IsDisposed: false })
                    {
                        Activate(next);
                    }
                });
            }
        }
    }

    private RemoteWindow? TopmostTopLevel()
    {
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            if (_windows[i] is { IsVisible: true, Kind: PlatformWindowKind.TopLevel } window)
            {
                return window;
            }
        }

        return null;
    }

    internal void SetCapture(RemoteWindow window, bool capture)
    {
        if (capture)
        {
            _capture = window;
        }
        else if (_capture == window)
        {
            _capture = null;
        }
    }

    /// <summary>Raises a window above the others, with the windows it owns above it; popups stay above top-level windows.</summary>
    internal void BringToFront(RemoteWindow window)
    {
        var raised = new List<RemoteWindow>();
        Collect(window, raised);
        foreach (RemoteWindow w in raised)
        {
            _windows.Remove(w);
        }

        _windows.AddRange(raised);

        // Popups above every top-level window, keeping their order.
        var popups = _windows.FindAll(w => w.Kind == PlatformWindowKind.Popup);
        _windows.RemoveAll(w => w.Kind == PlatformWindowKind.Popup);
        _windows.AddRange(popups);
        var ids = new int[_windows.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = _windows[i].Id;
        }

        RemoteInterop.SetZOrder(ids);
    }

    private void Collect(RemoteWindow window, List<RemoteWindow> into)
    {
        if (into.Contains(window))
        {
            return;
        }

        into.Add(window);
        foreach (RemoteWindow other in _windows.ToArray())
        {
            if (other.Owner == window)
            {
                Collect(other, into);
            }
        }
    }

    internal void Remove(RemoteWindow window)
    {
        Deactivated(window);
        _windows.Remove(window);
        if (MainWindow == window)
        {
            MainWindow = null;
        }
    }
}

/// <summary>The page as the only screen: its viewport in device pixels.</summary>
internal sealed class RemoteScreens : IScreens
{
    private Screen[] _all = [new Screen(new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 720), 1, true)];

    public IReadOnlyList<Screen> All => _all;

    public event EventHandler? Changed;

    internal void Set(PixelRect bounds, double scale)
    {
        var screen = new Screen(bounds, bounds, scale, true);
        if (screen != _all[0])
        {
            _all = [screen];
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>Windows' default settings, with the browser's color scheme and reduced motion preference.</summary>
internal sealed class RemoteSettings : SystemSettings
{
    private bool _dark;
    private bool _reduceMotion;

    public override bool PrefersDarkTheme => _dark;

    // The web platform's scroll latching: a touch scroll gesture and its fling stay with the scroller they started in.
    public override TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.Latch;

    public override bool ReduceMotion => _reduceMotion;

    public override bool AnimationsEnabled => !_reduceMotion;

    public override bool? IsOnExternalPower => null;

    internal void Update(bool dark, bool reduce)
    {
        if (dark != _dark || reduce != _reduceMotion)
        {
            _dark = dark;
            _reduceMotion = reduce;
            OnChanged();
        }
    }
}

/// <summary>
/// The dispatcher loop of the remote backend: an ordinary thread of the server that blocks until the page sends events
/// (or a wake-up, or the next timer), as a desktop backend's loop blocks on its display connection.
/// </summary>
internal sealed class RemoteDispatcherLoop : ManagedDispatcherLoop
{
    private readonly RemotePlatform _platform;

    internal RemoteDispatcherLoop(RemotePlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    protected override bool HasPlatformEvents() => _platform.HasEvents;

    protected override void DispatchPlatformEvents() => _platform.ProcessEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        if (!_platform.HasEvents)
        {
            _platform.Host.Wait(millisecondsTimeout);
        }

        return true;
    }

    protected override void WakeUp() => _platform.Host.Wakeup();
}
