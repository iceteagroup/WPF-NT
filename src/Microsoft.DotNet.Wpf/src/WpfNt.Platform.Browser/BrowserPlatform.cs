// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.Browser.BrowserPlatform))]

namespace WpfNt.Platform.Browser;

/// <summary>
/// WPF NT in a web page (docs/WASM.md): every platform window is an element of the page with a canvas, composed by the
/// browser; DOM events are queued by wpf-nt.js and read by the dispatcher loop as its platform events; the loop
/// suspends through JavaScript Promise Integration where the browser has it, and is driven by the page elsewhere
/// (<see cref="BlockingCallsSupported"/>).
/// </summary>
public sealed class BrowserPlatform : IPlatform, IWindowingPlatform
{
    /// <summary>Numbers per queued event (wpf-nt.js).</summary>
    internal const int Slot = 8;

    private const int EventPointer = 1, EventWheel = 2, EventLeave = 3, EventKey = 4, EventText = 5, EventComposition = 6,
        EventResize = 7, EventClipboard = 8, EventPageFocus = 9, EventVisibility = 10, EventWindowMove = 11, EventWindowClose = 12,
        EventColorScheme = 13, EventTouch = 14, EventTouchUi = 15, EventWebView = 16, EventTextEdit = 17, EventTextSelect = 18, EventTextScroll = 19,
        EventAccessibility = 20;

    private readonly List<BrowserWindow> _windows = new(); // bottom to top
    private readonly Queue<Action> _posted = new();
    private readonly BrowserSettings _settings = new();
    private readonly BrowserScreens _screens = new();
    private BrowserDispatcherLoop? _loop;
    private BrowserWindow? _active;
    private BrowserWindow? _lastActive;
    private BrowserWindow? _capture;
    private BrowserWindow? _pressed;
    private BrowserWindow? _hover;
    private int _nextId = 1;
    private int _buttonsDown;
    private bool _pageFocused = true;
    private bool _pageClosed;

    // Double clicks are counted here (the page's dblclick comes after both clicks were delivered).
    private double _lastDownX, _lastDownY, _lastDownTime;
    private int _lastDownButton = -1;
    private int _clickCount;
    private BrowserTouchInput? _touch;

    /// <summary>Initializes the platform from the page (viewport, device pixel ratio, color scheme).</summary>
    public BrowserPlatform()
    {
        BlockingCallsSupported = BrowserInterop.BlockingMode() == "jspi";
        UpdateScreen();
        Clipboard = new BrowserClipboard();
    }

    private static readonly bool s_trace = BrowserInterop.TraceEnabled();

    /// <summary>Gets whether the page was opened with ?trace (callers test it before they format a line).</summary>
    internal static bool TraceEnabled => s_trace;

    /// <summary>Writes a line to the console when the page was opened with ?trace.</summary>
    internal static void Trace(string text)
    {
        if (s_trace)
        {
            BrowserInterop.Log("WPFNT-TRACE " + text);
        }
    }

    /// <inheritdoc/>
    public string Name => "Browser";

    /// <summary>
    /// Gets whether the browser has JavaScript Promise Integration (Chrome and Edge 137 and later), so that
    /// <c>Application.Run</c>, <c>ShowDialog</c>, <c>MessageBox.Show</c> and nested dispatcher frames block as on the
    /// desktop. False elsewhere: those throw and the application uses their asynchronous forms (docs/WASM.md).
    /// </summary>
    public bool BlockingCallsSupported { get; }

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
    public IPlatformClipboard Clipboard { get; }

    /// <summary>Gets the page the application runs in (<see cref="WpfNt.Web.Browser"/>).</summary>
    public IPlatformBrowser Browser { get; } = new BrowserPage();

    /// <summary>Gets the browser's file dialogs (the file picker, the save picker or a download): docs/WASM.md, "Files".</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs { get; } = new BrowserDialogs();

    /// <summary>Gets the web engine: iframes in the page (<see cref="global::WpfNt.Platform.Web.PageFrameWebEngine"/>).</summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine Web => _web ??= new global::WpfNt.Platform.Web.PageFrameWebEngine("Browser", new PageFrames());

    private global::WpfNt.Platform.Web.PageFrameWebEngine? _web;

    private sealed class PageFrames : global::WpfNt.Platform.Web.IPageFrames
    {
        public int WindowId(IPlatformWindow window) => window is BrowserWindow browser ? browser.Id : -1;

        public void Call(string function, params object?[] a)
        {
            switch (function)
            {
                case "webviewCreate":
                    BrowserInterop.WebViewCreate((int)a[0]!, (int)a[1]!);
                    break;
                case "webviewDestroy":
                    BrowserInterop.WebViewDestroy((int)a[0]!);
                    break;
                case "webviewBounds":
                    BrowserInterop.WebViewBounds((int)a[0]!, (double)a[1]!, (double)a[2]!, (double)a[3]!, (double)a[4]!);
                    break;
                case "webviewVisible":
                    BrowserInterop.WebViewVisible((int)a[0]!, (bool)a[1]!);
                    break;
                case "webviewFocus":
                    BrowserInterop.WebViewFocus((int)a[0]!);
                    break;
                case "webviewNavigate":
                    BrowserInterop.WebViewNavigate((int)a[0]!, (string)a[1]!);
                    break;
                case "webviewHtml":
                    BrowserInterop.WebViewHtml((int)a[0]!, (string)a[1]!);
                    break;
                case "webviewStop":
                    BrowserInterop.WebViewStop((int)a[0]!);
                    break;
                case "webviewEval":
                    BrowserInterop.WebViewEval((int)a[0]!, (int)a[1]!, (string)a[2]!);
                    break;
                case "webviewScripts":
                    BrowserInterop.WebViewScripts((int)a[0]!, (string[])a[1]!);
                    break;
                case "webviewPost":
                    BrowserInterop.WebViewPost((int)a[0]!, (string)a[1]!);
                    break;
            }
        }
    }

    /// <summary>
    /// Plays a system sound in the page: a short tone of its own per sound (WebAudio; wpf-nt.js <c>playSystemSound</c>),
    /// silent until the user has interacted with the page (the browsers' autoplay rule).
    /// </summary>
    public bool PlaySystemSound(PlatformSystemSound sound) => BrowserInterop.PlaySystemSound((int)sound);

    /// <summary>Gets the fonts' folder in the page's in-memory file system (<see cref="BrowserApplication.LoadFontsAsync"/>).</summary>
    public IReadOnlyList<string> FontDirectories { get; } = [BrowserApplication.FontDirectory];

    /// <summary>Gets the device pixels per CSS pixel (<c>devicePixelRatio</c>).</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>Gets the page's size in CSS pixels.</summary>
    public (double Width, double Height) PageSize { get; private set; }

    /// <summary>
    /// Gets whether the application's main window is the page (<see cref="BrowserApplication.MainWindowIsPage"/>, read
    /// when the platform is created).
    /// </summary>
    public bool PageMode { get; } = BrowserApplication.MainWindowIsPage;

    /// <summary>Gets the window that is the page: the application's main window, in page mode.</summary>
    internal BrowserWindow? MainWindow { get; set; }

    internal BrowserWindow? ActiveWindow => _active;

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) => _loop = new BrowserDispatcherLoop(this, client);

    /// <summary>The dispatcher loop of the UI thread (the page has one thread), once WPF created it.</summary>
    internal BrowserDispatcherLoop? Loop => _loop;

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        var window = new BrowserWindow(this, options, client, _nextId++);
        _windows.Add(window);
        return window;
    }

    // --- Events ------------------------------------------------------------------------------------------------------

    internal bool HasEvents => _posted.Count > 0 || BrowserInterop.EventCount() > 0;

    /// <summary>Runs an action as a platform event, after the current callback.</summary>
    internal void Post(Action action)
    {
        _posted.Enqueue(action);
        BrowserInterop.Wakeup();
    }

    /// <summary>Handles the posted actions and the events the page queued.</summary>
    internal void ProcessEvents()
    {
        while (_posted.TryDequeue(out Action? action))
        {
            Guard(action);
        }

        if (BrowserInterop.EventCount() == 0)
        {
            return;
        }

        double[] events = BrowserInterop.TakeEvents();
        string[]? texts = null;
        for (int i = 0; i + Slot <= events.Length; i += Slot)
        {
            int index = i;
            Guard(() => Handle(events.AsSpan(index, Slot), ref texts));
        }
    }

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (BrowserApplication.ReportUnhandled(e))
        {
        }
    }

    private void Handle(ReadOnlySpan<double> e, ref string[]? texts)
    {
        if (TraceEnabled)
        {
            Trace($"event {e[0]} {e[1]} {e[2]} {e[3]} {e[4]}");
        }

        switch ((int)e[0])
        {
            case EventPointer:
                OnPointer((int)e[1], e[2] * Scale, e[3] * Scale, (int)e[4], (KeyModifiers)(int)e[5], (int)e[6], (int)e[7]);
                break;
            case EventWheel:
            {
                // A wheel step: a viewport it scrolls gets a scroll layer with a small margin (ScrollInput).
                WpfNt.Platform.Input.ScrollInput.NoteWheel();
                BrowserWindow? target = _capture ?? WindowAt(e[2] * Scale, e[3] * Scale);
                if (target is { IsEnabled: true })
                {
                    PixelPoint p = target.ScreenPosition;
                    target.Client.OnPointer(new PointerEvent(PointerEventKind.Wheel, (e[2] * Scale) - p.X, (e[3] * Scale) - p.Y, PointerButton.None, 0, e[4], e[5], (KeyModifiers)(int)e[6], Environment.TickCount));
                }

                break;
            }

            case EventLeave:
                SetHover(null);
                break;
            case EventKey:
                _active?.Client.OnKey(new KeyEvent((int)e[1] != 0, (int)e[2], 0, (int)e[3] != 0, (KeyModifiers)(int)e[4], Environment.TickCount));
                break;
            case EventText:
                _active?.Client.OnTextInput(Text(ref texts, (int)e[2]));
                break;
            case EventComposition:
            {
                string text = Text(ref texts, (int)e[2]);
                CompositionEvent composition = (int)e[1] switch
                {
                    0 => CompositionEvent.Start(),
                    1 => CompositionEvent.Update(text),
                    _ => text.Length > 0 ? CompositionEvent.Commit(text) : CompositionEvent.Cancel(),
                };
                _active?.Client.OnComposition(composition);
                break;
            }

            case EventResize:
                OnPageResized();
                break;
            case EventClipboard:
                ((BrowserClipboard)Clipboard).SetFromPage(Text(ref texts, (int)e[2]));
                break;
            case EventPageFocus:
                OnPageFocus((int)e[1] != 0);
                break;
            case EventVisibility:
                foreach (BrowserWindow window in _windows.ToArray())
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
            case EventColorScheme:
                _settings.Update();
                break;
            case EventTouch:
                (_touch ??= new BrowserTouchInput(this)).OnTouch((int)e[1], (int)e[4], e[2] * Scale, e[3] * Scale, (int)e[5] != 0, (int)e[6]);
                break;
            case EventTouchUi:
                BrowserApplication.UpdateTouchUserInterface();
                break;
            case EventTextEdit: // the text field over the focused text box (TextMirror): start, text, end
                global::WpfNt.Platform.Mobile.TextMirror.OnEdit((int)e[1], (int)e[3], Text(ref texts, (int)e[2]));
                break;
            case EventTextSelect: // anchor, caret
                global::WpfNt.Platform.Mobile.TextMirror.OnSelect((int)e[1], (int)e[2]);
                break;
            case EventTextScroll: // x, y (CSS pixels)
                global::WpfNt.Platform.Mobile.TextMirror.OnScroll(e[1], e[2]);
                break;
            case EventAccessibility: // kind (0 turned on or off, 1 activate, 2 focus), on or window, node
                BrowserAccessibility.OnEvent(this, (int)e[1], (int)e[2], (int)e[3]);
                break;
            case EventWebView: // a web view's iframe: view, kind, text, extra, ok, request (PageFrameWebEngine.OnEvent)
                _web?.OnEvent((int)e[1], (int)e[2], Text(ref texts, (int)e[3]), Text(ref texts, (int)e[4]), (int)e[5] != 0, (int)e[6]);
                break;
        }
    }

    private static string Text(ref string[]? texts, int index)
    {
        texts ??= BrowserInterop.TakeTexts();
        return index >= 0 && index < texts.Length ? texts[index] ?? string.Empty : string.Empty;
    }

    private BrowserWindow? Find(int id)
    {
        foreach (BrowserWindow window in _windows)
        {
            if (window.Id == id)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>The topmost visible window at a point of the page (device pixels), or null.</summary>
    internal BrowserWindow? WindowAt(double x, double y)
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
    /// A finger as the mouse (<see cref="BrowserTouchInput"/>): kind 0 move, 1 down, 2 up, 3 cancel, at a point of the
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
        BrowserWindow? target = _capture ?? _pressed ?? WindowAt(x, y);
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

    /// <summary>The page window of a presentation source and its CSS pixels per logical unit (TextMirror).</summary>
    internal bool LocateTextMirror(System.Windows.PresentationSource source, out int window, out double css)
    {
        foreach (BrowserWindow candidate in _windows)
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

    /// <summary>The window of a presentation source (accessibility).</summary>
    internal BrowserWindow? FindWindow(System.Windows.PresentationSource source)
        => LocateTextMirror(source, out int id, out _) ? Find(id) : null;

    private void Released()
    {
        _buttonsDown = Math.Max(0, _buttonsDown - 1);
        if (_buttonsDown == 0)
        {
            _pressed = null;
        }
    }

    private void SetHover(BrowserWindow? window)
    {
        if (_hover == window)
        {
            return;
        }

        BrowserWindow? old = _hover;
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
            PlatformServices.RaiseApplicationActivationChanged(true);
            if (_active is null && (_lastActive is { IsDisposed: false, IsVisible: true } ? _lastActive : TopmostTopLevel()) is { } window)
            {
                Activate(window);
            }
        }
    }

    private void OnPageResized()
    {
        UpdateScreen();
        BrowserTextInput.PageHeightChanged(PageSize.Height);
        foreach (BrowserWindow window in _windows.ToArray())
        {
            window.PageChanged();
        }
    }

    private void UpdateScreen()
    {
        double[] info = BrowserInterop.ScreenInfo();
        PageSize = (info[0], info[1]);
        Scale = info[2] > 0 ? info[2] : 1;
        _screens.Set(new PixelRect(0, 0, (int)Math.Round(info[0] * Scale), (int)Math.Round(info[1] * Scale)), Scale);
        _settings.Update();
    }

    // --- Activation, capture and z-order -----------------------------------------------------------------------------

    internal void Activate(BrowserWindow window)
    {
        BringToFront(window);
        if (_active == window || !_pageFocused)
        {
            _lastActive = window;
            return;
        }

        BrowserWindow? previous = _active;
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

    internal void Deactivated(BrowserWindow window)
    {
        if (_capture == window)
        {
            _capture = null;
            BrowserInterop.SetCapture(false);
        }

        if (_pressed == window)
        {
            _pressed = null;
        }

        if (_hover == window)
        {
            _hover = null;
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
            BrowserWindow? next = window.Owner is { IsVisible: true, IsDisposed: false, Kind: PlatformWindowKind.TopLevel } owner ? owner : TopmostTopLevel();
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

    private BrowserWindow? TopmostTopLevel()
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

    internal void SetCapture(BrowserWindow window, bool capture)
    {
        if (capture)
        {
            _capture = window;
            BrowserInterop.SetCapture(true);
        }
        else if (_capture == window)
        {
            _capture = null;
            BrowserInterop.SetCapture(false);
        }
    }

    /// <summary>Raises a window above the others, with the windows it owns above it; popups stay above top-level windows.</summary>
    internal void BringToFront(BrowserWindow window)
    {
        var raised = new List<BrowserWindow>();
        Collect(window, raised);
        foreach (BrowserWindow w in raised)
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

        BrowserInterop.SetZOrder(ids);
    }

    private void Collect(BrowserWindow window, List<BrowserWindow> into)
    {
        if (into.Contains(window))
        {
            return;
        }

        into.Add(window);
        foreach (BrowserWindow other in _windows.ToArray())
        {
            if (other.Owner == window)
            {
                Collect(other, into);
            }
        }
    }

    internal void Remove(BrowserWindow window, bool wasPage)
    {
        Deactivated(window);
        _windows.Remove(window);
        if (MainWindow == window)
        {
            MainWindow = null;
        }

        if (wasPage)
        {
            _pageClosed = true;
        }

        // The page was closed by code (only code can) and, once the current work is done, no window is left: the
        // application has ended (BrowserApplication.End closes the tab or shows the end page).
        if (_pageClosed)
        {
            Post(EndIfNoWindows);
        }
    }

    /// <summary>Ends the page when the main window (the page) was closed and no top-level window is left.</summary>
    internal void EndIfNoWindows()
    {
        if (!PageMode || MainWindow is not null)
        {
            return;
        }

        foreach (BrowserWindow window in _windows)
        {
            if (window.Kind == PlatformWindowKind.TopLevel)
            {
                return;
            }
        }

        BrowserApplication.End();
    }

    /// <summary>Whether the page (the main window) was closed by the application.</summary>
    internal bool PageClosed => _pageClosed;
}

/// <summary>The page as the only screen: its viewport in device pixels.</summary>
internal sealed class BrowserScreens : IScreens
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

/// <summary>Windows' default settings, with the page's color scheme and reduced motion preference.</summary>
internal sealed class BrowserSettings : SystemSettings
{
    private bool _dark;
    private bool _reduceMotion;
    private bool _reduceTransparency;

    public override bool ReduceTransparency => _reduceTransparency;

    public override bool PrefersDarkTheme => _dark;

    // The web platform's scroll latching (Chrome, Safari, Firefox, on every operating system, Android and iOS
    // included): a touch scroll gesture and its fling stay with the scroller they started in; the next gesture chains.
    public override TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.Latch;

    public override bool ReduceMotion => _reduceMotion;

    public override bool AnimationsEnabled => !_reduceMotion;

    public override bool? IsOnExternalPower => null;

    internal void Update()
    {
        double[] info = BrowserInterop.ScreenInfo();
        bool dark = info.Length > 3 && info[3] != 0, reduce = info.Length > 4 && info[4] != 0, solid = info.Length > 6 && info[6] != 0;
        if (dark != _dark || reduce != _reduceMotion || solid != _reduceTransparency)
        {
            _dark = dark;
            _reduceMotion = reduce;
            _reduceTransparency = solid;
            OnChanged();
        }
    }
}

/// <summary>
/// The clipboard of a page: text written with the asynchronous Clipboard API (from the key or click that copied, while
/// the user activation is valid), and read from the page's paste event, which arrives before the Ctrl+V key reaches
/// WPF. A Paste without that key (a menu's) reads the system clipboard first with the Clipboard API
/// (<see cref="RefreshThen"/>: the browser may ask the user); refused, it pastes the last text the page saw. Until then
/// another application may hold text the page has not seen, so it peeks as holding text (Paste enabled), with the token
/// of what WPF placed while the clipboard still holds that.
/// </summary>
internal sealed class BrowserClipboard : IPlatformClipboard
{
    private string? _text;
    private string? _token;
    private List<Action>? _afterRefresh;

    public event Action? Changed;

    public string? GetText() => _text;

    public void SetText(string? text)
    {
        _text = text;
        _token = null;
        BrowserInterop.ClipboardWriteText(text ?? string.Empty);
        Changed?.Invoke();
    }

    public void SetContent(PlatformClipboardContent content)
    {
        SetText(content.Text);
        _token = content.Token;
    }

    public PlatformClipboardContent? GetContent()
        => _text is null ? null : new PlatformClipboardContent { Text = _text, Token = _token };

    public PlatformClipboardContent? PeekContent()
        => new() { Text = _text ?? string.Empty, Token = _token };

    public void RefreshThen(Action then)
    {
        bool reading = _afterRefresh is not null;
        (_afterRefresh ??= []).Add(then);
        if (!reading)
        {
            BrowserInterop.ClipboardRefresh();
        }
    }

    /// <summary>The text of the system clipboard: from a paste event, or the answer to a read (empty when refused).</summary>
    internal void SetFromPage(string text)
    {
        if (_afterRefresh is { } pending)
        {
            _afterRefresh = null;
            if (text.Length > 0 && text != _text)
            {
                _text = text;
                _token = null;
            }

            Changed?.Invoke();
            foreach (Action action in pending)
            {
                action();
            }

            return;
        }

        if (text != _text)
        {
            _token = null;
        }

        _text = text;
        Changed?.Invoke();
    }
}

/// <summary>
/// The dispatcher loop of a page. Platform events are the DOM events wpf-nt.js queued. With JavaScript Promise
/// Integration the wait suspends the WebAssembly stack (the import behind <c>Console.Clear()</c> is wrapped with
/// <c>WebAssembly.Suspending</c>, docs/WASM.md); without it nothing waits: the page calls <see cref="PumpOnce"/>.
/// </summary>
internal sealed class BrowserDispatcherLoop : ManagedDispatcherLoop, IDispatcherLoop
{
    private readonly BrowserPlatform _platform;
    private int _depth;

    internal BrowserDispatcherLoop(BrowserPlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    bool IDispatcherLoop.RunOnce()
    {
        BrowserYield.IfDue();
        _depth++;
        try
        {
            return RunOnce();
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>One pass without waiting (the page drives the loop); returns when the next one is needed.</summary>
    internal int PumpOnce()
    {
        _depth++;
        try
        {
            return Pump();
        }
        finally
        {
            _depth--;
        }
    }

    // A timer armed outside the loop (a callback of the runtime running on top of the suspended loop, or between two
    // pumps) must wake it: the wait's timeout was computed before.
    void IDispatcherLoop.SetTimer(int milliseconds)
    {
        SetTimer(milliseconds);
        WakeIfOutside();
    }

    bool IDispatcherLoop.SetBackgroundTimer(int milliseconds)
    {
        bool result = SetBackgroundTimer(milliseconds);
        WakeIfOutside();
        return result;
    }

    private void WakeIfOutside()
    {
        if (_depth == 0)
        {
            BrowserInterop.Wakeup();
        }
    }

    protected override bool HasPlatformEvents() => _platform.HasEvents;

    protected override void DispatchPlatformEvents() => _platform.ProcessEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        switch (BrowserInterop.ArmWait(millisecondsTimeout))
        {
            case 1:
                // The suspending import: the WebAssembly stack is suspended until an event, a wake-up or the timeout.
                BrowserInterop.Suspend();
                BrowserYield.Suspended();
                break;
            case -1:
                throw new PlatformNotSupportedException(
                    "A blocking call (a nested dispatcher frame: ShowDialog, MessageBox.Show, Dispatcher.PushFrame) was made outside the dispatcher's loop, "
                    + "from a callback the runtime runs on top of it (a thread pool work item, a timer or a task continuation without the dispatcher's SynchronizationContext). "
                    + "In a web page such code cannot wait: post it to the dispatcher (Dispatcher.InvokeAsync) or use the asynchronous forms (docs/WASM.md).");
        }

        return true;
    }

    protected override void WakeUp() => BrowserInterop.Wakeup();
}

/// <summary>
/// A dispatcher loop that only waits (<see cref="BrowserApplication.CreateWaitLoop"/>): no windows of the page, the
/// page's queued input is dropped. The wait suspends through JavaScript Promise Integration.
/// </summary>
internal sealed class BrowserWaitLoop : ManagedDispatcherLoop, IDispatcherLoop
{
    internal BrowserWaitLoop(IDispatcherLoopClient client)
        : base(client)
    {
    }

    bool IDispatcherLoop.RunOnce()
    {
        BrowserYield.IfDue();
        return RunOnce();
    }

    protected override bool HasPlatformEvents() => BrowserInterop.EventCount() > 0;

    protected override void DispatchPlatformEvents() => BrowserInterop.TakeEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        switch (BrowserInterop.ArmWait(millisecondsTimeout))
        {
            case 1:
                BrowserInterop.Suspend();
                BrowserYield.Suspended();
                break;
            case -1:
                throw new PlatformNotSupportedException("The dispatcher loop cannot wait here: it needs a browser with JavaScript Promise Integration and code started by BrowserApplication.Run (docs/WASM.md).");
        }

        return true;
    }

    protected override void WakeUp() => BrowserInterop.Wakeup();
}

/// <summary>
/// A loop that suspends through JavaScript Promise Integration lets the browser run only while it waits. A loop that
/// stays busy (a nested frame with continuous work, a test pumping the dispatcher) would starve what the browser runs
/// between tasks: the runtime's thread pool and timers (task continuations without a synchronization context,
/// <c>Task.Delay</c>), the network, the page's rendering. So a loop that has not suspended for
/// <see cref="Interval"/> milliseconds suspends for a zero delay before its next pass.
/// </summary>
internal static class BrowserYield
{
    private const int Interval = 30;
    private static long s_lastSuspended = Environment.TickCount64;

    internal static void Suspended() => s_lastSuspended = Environment.TickCount64;

    internal static void IfDue()
    {
        if (Environment.TickCount64 - s_lastSuspended < Interval)
        {
            return;
        }

        s_lastSuspended = Environment.TickCount64;
        if (BrowserInterop.ArmYield() == 1)
        {
            BrowserInterop.Suspend();
            s_lastSuspended = Environment.TickCount64;
        }
    }
}
