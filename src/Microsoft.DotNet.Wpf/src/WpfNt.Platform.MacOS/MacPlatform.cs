// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

[assembly: WpfNt.Platform.WpfNtPlatform(typeof(WpfNt.Platform.MacOS.MacPlatform))]

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The native macOS platform (docs/PLAN.md, section 7.2): AppKit through the Objective-C runtime. The main thread's
/// dispatcher loop is AppKit's event queue; windows are <c>NSWindow</c>s (popups, menus and tooltips non-activating
/// <c>NSPanel</c>s) whose content view shows the renderer's frames as its layer's contents; input from
/// <c>NSEvent</c>s and <c>NSTextInputClient</c>; <c>NSScreen</c>s; the appearance, accent color and other user
/// settings; <c>NSPasteboard</c>; drags in and out; the application menu (About, Hide, Quit) and the Dock icon.
/// </summary>
/// <remarks>
/// AppKit runs on the main thread only: windows are created on the dispatcher of the main thread (the thread
/// <c>Main</c> runs on). Dispatchers of other threads get a managed loop and cannot create windows.
/// </remarks>
public sealed unsafe class MacPlatform : IPlatform, IWindowingPlatform, IPlatformScreenCoordinates
{
    private static MacPlatform? s_instance;

    private readonly Lock _frameLock = new();
    private readonly HashSet<MacWindow> _pendingFrames = new();
    private readonly Queue<nint> _events = new();
    private readonly MacSystemSettings _settings;
    private readonly MacScreens _screens;
    private MacClipboard? _clipboard;
    private MacGeolocation? _geolocation;
    private nint _application;
    private nint _appDelegate;
    private nint _distantPast;
    private nint _distantFuture;
    private ExceptionDispatchInfo? _pendingException;
    private int _mainThreadId = -1;

    /// <summary>Initializes a new instance of the <see cref="MacPlatform"/> class.</summary>
    /// <exception cref="PlatformNotSupportedException">Not macOS, or AppKit cannot be loaded.</exception>
    public MacPlatform()
    {
        if (ObjC.EnsureLoaded() is { } reason)
        {
            throw new PlatformNotSupportedException(reason);
        }

        _settings = new MacSystemSettings(this);
        _screens = new MacScreens();
        s_instance = this;
    }

    /// <summary>Gets the platform instance (the last one created).</summary>
    internal static MacPlatform? Instance => s_instance;

    /// <summary>Gets whether tracing is on (<c>WPFNT_MACOS_TRACE</c>).</summary>
    internal static bool Trace { get; } = Environment.GetEnvironmentVariable("WPFNT_MACOS_TRACE") is { Length: > 0 } and not "0";

    /// <summary>Writes a trace line when <see cref="Trace"/> is on.</summary>
    internal static void Log(string message)
    {
        if (Trace)
        {
            Console.Error.WriteLine("WPF NT (macOS): " + message);
        }
    }

    /// <inheritdoc/>
    public string Name => "MacOS";

    /// <inheritdoc/>
    public ISystemSettings SystemSettings => _settings;

    /// <inheritdoc/>
    public IScreens Screens => _screens;

    /// <inheritdoc/>
    public IWindowingPlatform Windowing => this;

    /// <summary>Gets the general pasteboard.</summary>
    public IPlatformClipboard? Clipboard => _clipboard ??= new MacClipboard();

    /// <inheritdoc/>
    public IPlatformGeolocation? Geolocation => MacGeolocation.IsAvailable ? _geolocation ??= new MacGeolocation() : null;

    /// <summary>Gets the web engine of WebView2: WKWebView (<see cref="MacWebEngine"/>).</summary>
    public global::WpfNt.Platform.Web.IPlatformWebEngine? Web => _web ??= new MacWebEngine();

    private MacWebEngine? _web;

    /// <summary>Gets the system's dialogs: <c>NSAlert</c>, <c>NSOpenPanel</c> and <c>NSSavePanel</c>, as sheets on their owner.</summary>
    public global::WpfNt.Platform.Dialogs.IPlatformDialogs Dialogs { get; } = new MacDialogs();

    /// <summary>Plays the user's alert sound (<c>NSBeep</c>), whatever the sound: macOS has one alert sound.</summary>
    public bool PlaySystemSound(PlatformSystemSound sound)
    {
        if (ObjC.EnsureLoaded() is not null)
        {
            return false;
        }

        ObjC.NSBeep();
        return true;
    }

    /// <summary>Gets whether windows created with <see cref="PlatformWindowOptions.Transparent"/> show their alpha (always on macOS).</summary>
    public bool SupportsTransparency => true;

    internal MacScreens MacScreens => _screens;

    // System.Drawing's screen coordinates (CopyFromScreen) are points of the global display space; WPF NT's are the
    // screens' device pixels, points times each screen's backing scale (MacScreens.Build): PlatformScreenCoordinates.
    IReadOnlyList<Screen>? IPlatformScreenCoordinates.ScreenCoordinates => _screens.All;

    internal MacSystemSettings Settings => _settings;

    /// <summary>Gets <c>NSApp</c> (zero until the main thread's dispatcher started).</summary>
    internal nint Application => _application;

    /// <summary>Gets whether the calling thread is the main thread.</summary>
    internal static bool IsMainThread => ObjC.SendBool(ObjC.Class("NSThread"), "isMainThread");

    /// <inheritdoc/>
    public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (!IsMainThread)
        {
            // AppKit belongs to the main thread: other dispatchers wait on their own queue (no windows).
            return new ManagedDispatcherLoop(client);
        }

        EnsureApplication();
        return new MacDispatcherLoop(this, client);
    }

    /// <inheritdoc/>
    public IPlatformWindow CreateWindow(PlatformWindowOptions options, IPlatformWindowClient client)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        if (!IsMainThread)
        {
            throw new InvalidOperationException("WPF NT (macOS): windows are created on the main thread's dispatcher (AppKit runs on the main thread only).");
        }

        EnsureApplication();

        // NSAccessibility: WPF NT's bridge (WpfNt.Accessibility) answers for the content views.
        PlatformAccessibility.EnsureDesktopBridge();
        return new MacWindow(this, options, client);
    }

    /// <summary>Creates <c>NSApp</c> once (main thread): a regular application with a Dock icon and the application menu.</summary>
    internal void EnsureApplication()
    {
        if (_application != 0)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            _mainThreadId = Environment.CurrentManagedThreadId;
            _application = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
            ObjC.Send(_application, "setActivationPolicy:", AppKit.NSApplicationActivationPolicyRegular);
            _appDelegate = ObjC.New(MacClasses.AppDelegateClass);
            ObjC.Send(_application, "setDelegate:", _appDelegate);
            _distantPast = ObjC.Retain(ObjC.Send(ObjC.Class("NSDate"), "distantPast"));
            _distantFuture = ObjC.Retain(ObjC.Send(ObjC.Class("NSDate"), "distantFuture"));
            CreateMenu();

            // The system's appearance and colors: WPF re-reads its settings.
            nint distributed = ObjC.Send(ObjC.Class("NSDistributedNotificationCenter"), "defaultCenter");
            ObjC.Send(distributed, "addObserver:selector:name:object:", _appDelegate, ObjC.Sel("settingsChanged:"), ObjC.NSString("AppleInterfaceThemeChangedNotification"), 0);
            ObjC.Send(distributed, "addObserver:selector:name:object:", _appDelegate, ObjC.Sel("settingsChanged:"), ObjC.NSString("AppleColorPreferencesChangedNotification"), 0);
            nint center = ObjC.Send(ObjC.Class("NSNotificationCenter"), "defaultCenter");
            ObjC.Send(center, "addObserver:selector:name:object:", _appDelegate, ObjC.Sel("settingsChanged:"), ObjC.NSString("NSSystemColorsDidChangeNotification"), 0);
            // Reduce motion, Reduce transparency, Increase contrast.
            nint workspace = ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "notificationCenter");
            ObjC.Send(workspace, "addObserver:selector:name:object:", _appDelegate, ObjC.Sel("settingsChanged:"), ObjC.NSString("NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification"), 0);
            ObjC.Send(_application, "finishLaunching");
            Log("NSApplication started");
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    // The application menu: About, Hide, Hide Others, Show All, Quit (WPF's menus stay in the windows).
    private void CreateMenu()
    {
        string name = ApplicationName;
        nint mainMenu = ObjC.Send(ObjC.Send(ObjC.Class("NSMenu"), "alloc"), "initWithTitle:", ObjC.NSString(string.Empty));
        nint appItem = ObjC.New("NSMenuItem");
        ObjC.Send(mainMenu, "addItem:", appItem);
        nint appMenu = ObjC.Send(ObjC.Send(ObjC.Class("NSMenu"), "alloc"), "initWithTitle:", ObjC.NSString(name));

        nint about = AddItem(appMenu, "About " + name, "about:", string.Empty, 0);
        ObjC.Send(about, "setTarget:", _appDelegate);
        ObjC.Send(appMenu, "addItem:", ObjC.Send(ObjC.Class("NSMenuItem"), "separatorItem"));
        AddItem(appMenu, "Hide " + name, "hide:", "h", AppKit.NSEventModifierFlagCommand);
        AddItem(appMenu, "Hide Others", "hideOtherApplications:", "h", AppKit.NSEventModifierFlagCommand | AppKit.NSEventModifierFlagOption);
        AddItem(appMenu, "Show All", "unhideAllApplications:", string.Empty, 0);
        ObjC.Send(appMenu, "addItem:", ObjC.Send(ObjC.Class("NSMenuItem"), "separatorItem"));
        nint quit = AddItem(appMenu, "Quit " + name, "quit:", "q", AppKit.NSEventModifierFlagCommand);
        ObjC.Send(quit, "setTarget:", _appDelegate);

        ObjC.Send(appItem, "setSubmenu:", appMenu);
        ObjC.Send(_application, "setMainMenu:", mainMenu);
        ObjC.Release(appMenu);
        ObjC.Release(appItem);
        ObjC.Release(mainMenu);
    }

    private static nint AddItem(nint menu, string title, string action, string key, nuint modifiers)
    {
        nint item = ObjC.Send(ObjC.Send(ObjC.Class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", ObjC.NSString(title), ObjC.Sel(action), ObjC.NSString(key));
        if (key.Length > 0)
        {
            ObjC.Send(item, "setKeyEquivalentModifierMask:", (nint)modifiers);
        }

        ObjC.Send(menu, "addItem:", item);
        ObjC.Release(item);
        return item;
    }

    /// <summary>Gets the application's name (the entry assembly's, not "dotnet").</summary>
    internal static string ApplicationName => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name
        ?? System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "WPF NT");

    // --- The event loop (main thread) --------------------------------------------------------------------------------

    /// <summary>Gets whether events or frames wait (called with the dispatcher loop's lock held; never blocks).</summary>
    internal bool HasPendingEvents()
    {
        if (_events.Count > 0)
        {
            return true;
        }

        lock (_frameLock)
        {
            if (_pendingFrames.Count > 0)
            {
                return true;
            }
        }

        // AppKit's queue belongs to the main thread (nextEventMatchingMask throws elsewhere); other threads ask
        // IsInputPending too (media and render callbacks): they see the queued events and frames only.
        if (_application == 0 || Environment.CurrentManagedThreadId != _mainThreadId)
        {
            return false;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            return NextEvent(_distantPast, dequeue: false) != 0;
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    /// <summary>Shows the frames presented from other threads and dispatches waiting events (a few at a time).</summary>
    internal void DispatchEvents()
    {
        nint pool = ObjC.PoolPush();
        try
        {
            ShowPendingFrames();
            for (int i = 0; i < 8; i++)
            {
                nint e;
                if (_events.Count > 0)
                {
                    e = ObjC.Autorelease(_events.Dequeue());
                }
                else
                {
                    e = NextEvent(_distantPast, dequeue: true);
                }

                if (e == 0)
                {
                    break;
                }

                Dispatch(e);
                RethrowPending();
            }

            ObjC.Send(_application, "updateWindows");
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        RethrowPending();
    }

    /// <summary>Waits for the next event (or the timeout) and keeps it for <see cref="DispatchEvents"/>.</summary>
    internal void WaitForEvent(int millisecondsTimeout)
    {
        nint pool = ObjC.PoolPush();
        try
        {
            nint until = millisecondsTimeout < 0 ? _distantFuture : DateFromNow(millisecondsTimeout / 1000.0);
            nint e = NextEvent(until, dequeue: true);
            if (e != 0 && !IsWakeEvent(e))
            {
                _events.Enqueue(ObjC.Retain(e));
            }
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        RethrowPending();
    }

    /// <summary>Wakes the main thread's loop (any thread): posts an application-defined event.</summary>
    internal void Wake()
    {
        if (_application == 0)
        {
            return;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            nint e = ObjC.OtherEvent(AppKit.NSEventTypeApplicationDefined, default, 0, 0, 0, 0, AppKit.WakeEventSubtype, 0, 0);
            ObjC.SendFlag(_application, "postEvent:atStart:", e, false);
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    private nint NextEvent(nint until, bool dequeue) => NextEvent(ObjC.DefaultRunLoopMode, until, dequeue);

    /// <summary><c>-[NSApplication nextEventMatchingMask:untilDate:inMode:dequeue:]</c> for any event.</summary>
    internal nint NextEvent(nint mode, nint until, bool dequeue) => NextEvent(AppKit.NSEventMaskAny, mode, until, dequeue);

    /// <summary><c>-[NSApplication nextEventMatchingMask:untilDate:inMode:dequeue:]</c> for the events of a mask.</summary>
    internal nint NextEvent(ulong mask, nint mode, nint until, bool dequeue) =>
        ObjC.Send(_application, "nextEventMatchingMask:untilDate:inMode:dequeue:", unchecked((nuint)mask), until, mode, dequeue);

    /// <summary>Gets <c>+[NSDate dateWithTimeIntervalSinceNow:]</c> (autoreleased).</summary>
    internal static nint DateFromNow(double seconds) => ObjC.SendDouble(ObjC.Class("NSDate"), "dateWithTimeIntervalSinceNow:", seconds);

    private static bool IsWakeEvent(nint e) =>
        (nuint)ObjC.Send(e, "type") == AppKit.NSEventTypeApplicationDefined && (short)ObjC.Send(e, "subtype") == AppKit.WakeEventSubtype;

    /// <summary>Dispatches an event (main thread).</summary>
    internal void Dispatch(nint e)
    {
        if (IsWakeEvent(e))
        {
            return;
        }

        nuint type = (nuint)ObjC.Send(e, "type");
        if (Trace && type == AppKit.NSEventTypeKeyDown)
        {
            Log(FormattableString.Invariant($"key down {(ushort)ObjC.Send(e, "keyCode")} flags 0x{(nuint)ObjC.Send(e, "modifierFlags"):X} active={ObjC.SendBool(_application, "isActive")} key window={ObjC.Send(_application, "keyWindow") != 0}"));
        }

        // Command shortcuts: the application menu first (Command+Q, Command+H), then the key window as usual.
        if (type == AppKit.NSEventTypeKeyDown && ((nuint)ObjC.Send(e, "modifierFlags") & AppKit.NSEventModifierFlagCommand) != 0
            && ObjC.Send(_application, "mainMenu") is var menu && menu != 0)
        {
            bool handled = ObjC.SendBool(menu, "performKeyEquivalent:", e);
            Log("menu key equivalent: " + (handled ? "handled" : "not handled"));
            if (handled)
            {
                return;
            }

            // Command+Q (Command alone): Quit, also when the menu did not take its key equivalent (the menu of an
            // application AppKit's run loop does not run).
            const nuint OtherModifiers = AppKit.NSEventModifierFlagControl | AppKit.NSEventModifierFlagOption | AppKit.NSEventModifierFlagShift;
            if (((nuint)ObjC.Send(e, "modifierFlags") & OtherModifiers) == 0 && ObjC.Send(e, "charactersIgnoringModifiers") is var characters && characters != 0
                && ObjC.ToManagedString(characters) is "q" or "Q")
            {
                Log("Command+Q: quit");
                OnQuitRequested();
                return;
            }
        }

        // AppKit does not send the key-up of a key pressed with Command to the window: WPF needs it.
        if (type == AppKit.NSEventTypeKeyUp && ((nuint)ObjC.Send(e, "modifierFlags") & AppKit.NSEventModifierFlagCommand) != 0
            && ObjC.Send(_application, "keyWindow") is var key && key != 0)
        {
            ObjC.Send(key, "sendEvent:", e);
        }
        else
        {
            ObjC.Send(_application, "sendEvent:", e);
        }
    }

    /// <summary>Runs a callback from AppKit: an exception is kept and rethrown by the dispatcher loop.</summary>
    internal void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log("callback threw: " + e);
            _pendingException ??= ExceptionDispatchInfo.Capture(e);
        }
    }

    private void RethrowPending()
    {
        ExceptionDispatchInfo? pending = _pendingException;
        if (pending is not null)
        {
            _pendingException = null;
            pending.Throw();
        }
    }

    // --- Frames presented from other threads --------------------------------------------------------------------------

    /// <summary>A window has a frame to show (any thread): the main thread shows it when it wakes.</summary>
    internal void FramePending(MacWindow window)
    {
        lock (_frameLock)
        {
            _pendingFrames.Add(window);
        }

        Wake();
    }

    /// <summary>Shows the pending frames (main thread).</summary>
    internal void ShowPendingFrames()
    {
        MacWindow[] windows;
        lock (_frameLock)
        {
            if (_pendingFrames.Count == 0)
            {
                return;
            }

            windows = new MacWindow[_pendingFrames.Count];
            _pendingFrames.CopyTo(windows);
            _pendingFrames.Clear();
        }

        foreach (MacWindow window in windows)
        {
            window.ShowFrame();
        }
    }

    // --- Application events (the application delegate) ---------------------------------------------------------------

    /// <summary>Quit (Command+Q, the Dock's Quit): every top-level window is asked to close, as WPF's Closing allows.</summary>
    internal static void OnQuitRequested()
    {
        Log("quit requested");
        foreach (MacWindow window in MacWindow.All())
        {
            if (!window.IsPopup && !window.IsClosed)
            {
                window.RequestClose();
            }
        }
    }

    internal void OnSettingsChanged()
    {
        _settings.Invalidate();
        _screens.Invalidate();
    }

    internal void OnScreensChanged() => _screens.Invalidate();
}
