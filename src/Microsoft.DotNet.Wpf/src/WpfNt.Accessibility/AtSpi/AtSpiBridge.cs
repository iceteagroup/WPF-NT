// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;
using WpfNt.Platform.DBus;
using WpfNt.Platform;

namespace WpfNt.Accessibility.AtSpi;

/// <summary>
/// The AT-SPI2 bridge (Linux desktop accessibility, docs/ACCESSIBILITY.md): exposes WPF's automation tree on the
/// accessibility bus so Orca, accerciser and other assistive technologies see WPF NT windows.
/// </summary>
/// <remarks>
/// <para>
/// The bridge asks the session bus for the accessibility bus (<c>org.a11y.Bus.GetAddress</c>, or
/// <c>AT_SPI_BUS_ADDRESS</c>), connects with WPF NT's own D-Bus client, and embeds its application object in the
/// registry's desktop (<c>org.a11y.atspi.Socket.Embed</c>). Each automation peer of the UI thread's visible windows is
/// an object at <c>/org/a11y/atspi/accessible/&lt;id&gt;</c> implementing Accessible and Component, plus Action
/// (Invoke, Toggle, SelectionItem, ExpandCollapse), Text and EditableText (text boxes, password boxes, rich text
/// boxes, labels, documents), Value (RangeValue), Selection, Table and TableCell where the peer has the patterns.
/// </para>
/// <para>
/// Threading (as the Android and iOS bridges): the UI thread takes <see cref="AccessibilitySnapshot"/>s; the D-Bus
/// thread answers from the latest one and asks the UI thread for a new one when WPF changed (layout, focus, automation
/// events) since. Actions and text edits are queued to the UI thread. While assistive technologies listen for events
/// (the registry's registered events), changes are snapshotted shortly after they happen and the differences are
/// sent as AT-SPI events: focus, state changes, names, descriptions and values, children added and removed, text
/// inserted and deleted, caret moves, selection changes, windows created, destroyed, activated and deactivated, and
/// announcements (WPF's notification and live region events).
/// </para>
/// </remarks>
internal sealed partial class AtSpiBridge : IPlatformAutomationEvents, IDisposable
{
    internal const string RootPath = "/org/a11y/atspi/accessible/root";
    internal const string NodePrefix = "/org/a11y/atspi/accessible/";
    internal const string NullPath = "/org/a11y/atspi/null";
    internal const string CachePath = "/org/a11y/atspi/cache";

    private static readonly object s_lock = new();
    private static readonly List<AtSpiBridge> s_bridges = new();
    private static bool s_classHandlers;

    private readonly Dispatcher _dispatcher;
    private readonly SnapshotBuilder _builder = new();
    private readonly UIElement _layoutProbe;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IPlatformAutomationEvents? _previousEvents;
    private AccessibilitySnapshot? _snapshot;
    private long _builtAt;
    private volatile bool _dirty = true;
    private DBusConnection? _bus;
    private object?[] _desktop = { string.Empty, new ObjectPath(NullPath) };
    private int _eventListeners;
    private DispatcherTimer? _timer;
    private DispatcherTimer? _settleTimer;
    private bool _disposed;

    /// <summary>Creates the bridge for the calling UI thread.</summary>
    public AtSpiBridge()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _layoutProbe = new UIElement();
        _layoutProbe.LayoutUpdated += (_, _) => OnChanged();
        lock (s_lock)
        {
            s_bridges.Add(this);
            if (!s_classHandlers)
            {
                s_classHandlers = true;
                EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
                EventManager.RegisterClassHandler(typeof(ContentElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
            }
        }

        _previousEvents = PlatformServices.AutomationEvents;
        PlatformServices.AutomationEvents = this;
    }

    /// <summary>Gets a task completed when the application is registered on the accessibility bus, or the bridge gave up (no bus).</summary>
    public Task Ready => _ready.Task;

    /// <summary>Gets the connection to the accessibility bus, once connected.</summary>
    internal DBusConnection? Bus => _bus;

    /// <summary>Gets or sets whether events are sent even when the registry reports no listener (tests).</summary>
    internal bool ForceEvents { get; set; }

    private bool EventsWanted => _bus is { IsConnected: true } && (ForceEvents || Volatile.Read(ref _eventListeners) > 0);

    /// <summary>Gets the application name shown to assistive technologies.</summary>
    internal string ApplicationName { get; set; } = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? AppDomain.CurrentDomain.FriendlyName;

    /// <summary>Gets the application id the registry assigned.</summary>
    internal int ApplicationId { get; private set; }

    /// <summary>Finds the accessibility bus and connects in the background.</summary>
    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            string? address = await FindAccessibilityBusAsync().ConfigureAwait(false);
            if (address is null)
            {
                Trace("no accessibility bus");
                _ready.TrySetResult();
                return;
            }

            await ConnectAsync(address).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // No accessibility bus (or no registry): the application runs without the bridge.
            Trace("not connected: " + e.Message);
            _ready.TrySetResult();
        }
    });

    /// <summary>The accessibility bus address: <c>AT_SPI_BUS_ADDRESS</c>, or <c>org.a11y.Bus.GetAddress</c> on the session bus.</summary>
    internal static async Task<string?> FindAccessibilityBusAsync()
    {
        string? address = Environment.GetEnvironmentVariable("AT_SPI_BUS_ADDRESS");
        if (!string.IsNullOrEmpty(address))
        {
            return address;
        }

        string? session = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        if (string.IsNullOrEmpty(session) && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
            && System.IO.File.Exists(System.IO.Path.Combine(runtime, "bus")))
        {
            session = "unix:path=" + System.IO.Path.Combine(runtime, "bus");
        }

        if (string.IsNullOrEmpty(session))
        {
            return null;
        }

        using DBusConnection connection = await DBusConnection.ConnectAsync(session).ConfigureAwait(false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        DBusMessage reply = await connection.CallAsync(DBusMessage.MethodCall("org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress"), timeout.Token).ConfigureAwait(false);
        return reply.Values[0] as string;
    }

    /// <summary>Connects to an accessibility bus and registers the application with its registry.</summary>
    internal async Task ConnectAsync(string address)
    {
        DBusConnection bus = await DBusConnection.ConnectAsync(address).ConfigureAwait(false);
        bus.MethodCallHandler = HandleCall;
        bus.SignalReceived += OnSignal;
        bus.Closed += _ => Trace("accessibility bus closed");
        _bus = bus;
        Trace("connected as " + bus.UniqueName);

        await bus.CallBusAsync("AddMatch", "s", "type='signal',interface='org.a11y.atspi.Registry'").ConfigureAwait(false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        DBusMessage embedded = await bus.CallAsync(
            DBusMessage.MethodCall("org.a11y.atspi.Registry", RootPath, "org.a11y.atspi.Socket", "Embed", "(so)", new object?[] { new object?[] { bus.UniqueName, new ObjectPath(RootPath) } }),
            timeout.Token).ConfigureAwait(false);
        if (embedded.Values.Length > 0 && embedded.Values[0] is object?[] desktop)
        {
            _desktop = desktop;
        }

        try
        {
            DBusMessage events = await bus.CallAsync(
                DBusMessage.MethodCall("org.a11y.atspi.Registry", "/org/a11y/atspi/registry", "org.a11y.atspi.Registry", "GetRegisteredEvents"),
                timeout.Token).ConfigureAwait(false);
            if (events.Values.Length > 0 && events.Values[0] is System.Collections.ICollection list)
            {
                Interlocked.Exchange(ref _eventListeners, list.Count);
            }
        }
        catch (DBusException e)
        {
            // An older registry: assume a listener.
            Trace("GetRegisteredEvents: " + e.Message);
            Interlocked.Exchange(ref _eventListeners, 1);
        }

        _ready.TrySetResult();
        ScheduleEvents();
    }

    private void OnSignal(DBusMessage signal)
    {
        if (signal.Interface != "org.a11y.atspi.Registry")
        {
            return;
        }

        if (signal.Member == "EventListenerRegistered")
        {
            Interlocked.Increment(ref _eventListeners);
            ScheduleEvents();
        }
        else if (signal.Member == "EventListenerDeregistered" && Interlocked.Decrement(ref _eventListeners) < 0)
        {
            Interlocked.Exchange(ref _eventListeners, 0);
        }
    }

    private void ScheduleEvents()
    {
        if (EventsWanted)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(OnChanged));
        }
    }

    internal static void Trace(string message)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_ACCESSIBILITY_TRACE") is { Length: > 0 })
        {
            Console.Error.WriteLine("WPF NT AT-SPI: " + message);
        }
    }

    // UI thread: changes.

    private static void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender != e.NewFocus)
        {
            return;
        }

        AtSpiBridge[] bridges;
        lock (s_lock)
        {
            bridges = s_bridges.ToArray();
        }

        foreach (AtSpiBridge bridge in bridges)
        {
            if (bridge._dispatcher.CheckAccess())
            {
                bridge.OnChanged();
            }
        }
    }

    /// <summary>WPF changed (UI thread): the snapshot is stale; with event listeners, a new one is taken soon.</summary>
    private void OnChanged()
    {
        _dirty = true;
        if (_disposed || !EventsWanted)
        {
            return;
        }

        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Loaded, _dispatcher) { Interval = TimeSpan.FromMilliseconds(80) };
            _timer.Tick += (_, _) =>
            {
                _timer!.Stop();
                if (_dirty)
                {
                    Rebuild();
                }
            };
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    bool IPlatformAutomationEvents.IsListening(int automationEvent) => _bus is { IsConnected: true } || (_previousEvents?.IsListening(automationEvent) ?? false);

    void IPlatformAutomationEvents.OnAutomationEvent(object peer, int automationEvent, string? text)
    {
        _previousEvents?.OnAutomationEvent(peer, automationEvent, text);
        if (_bus is not { IsConnected: true } || peer is not AutomationPeer automationPeer || !_dispatcher.CheckAccess())
        {
            return;
        }

        OnChanged();
        var kind = (AutomationEvents)automationEvent;
        if (kind is AutomationEvents.Notification or AutomationEvents.LiveRegionChanged && EventsWanted)
        {
            // AT-SPI announcements: Orca speaks them (object:announcement).
            string announcement = kind == AutomationEvents.Notification ? text ?? string.Empty : automationPeer.GetName() ?? string.Empty;
            if (announcement.Length > 0)
            {
                int politeness = automationPeer.GetLiveSetting() == AutomationLiveSetting.Assertive ? 2 : 1;
                EmitObject(PathOf(_builder.IdOfPeer(automationPeer)), "Announcement", string.Empty, politeness, 0, new Variant("s", announcement));
            }
        }
    }

    void IPlatformAutomationEvents.OnPropertyChanged(object peer, int propertyId, object? oldValue, object? newValue)
    {
        _previousEvents?.OnPropertyChanged(peer, propertyId, oldValue, newValue);
        if (_bus is { IsConnected: true } && _dispatcher.CheckAccess())
        {
            OnChanged();
        }
    }

    /// <summary>Takes a new snapshot (UI thread) and sends the differences as events.</summary>
    internal AccessibilitySnapshot Rebuild()
    {
        AccessibilitySnapshot snapshot = _builder.Build();
        _dirty = false;
        AccessibilitySnapshot? previous = Interlocked.Exchange(ref _snapshot, snapshot);
        Volatile.Write(ref _builtAt, Stopwatch.GetTimestamp());
        if (previous is not null && EventsWanted)
        {
            int events = 0;
            try
            {
                events = EmitDifferences(previous, snapshot);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                SnapshotBuilder.Trace(e);
            }

            Trace($"{DateTime.Now:HH:mm:ss.fff} snapshot: {snapshot.Nodes.Count} nodes, {events} events");
            if (events > 0 || snapshot.Nodes.Count != previous.Nodes.Count)
            {
                // Something changed: popups and expanders animate (render only, no layout), so look again when the
                // animation is over; a look that finds nothing new ends it.
                _settleTimer ??= CreateSettleTimer();
                _settleTimer.Stop();
                _settleTimer.Start();
            }
        }

        return snapshot;
    }

    private DispatcherTimer CreateSettleTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Loaded, _dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            OnChanged();
        };
        return timer;
    }

    /// <summary>The current snapshot (D-Bus thread): a new one when WPF changed since the last one.</summary>
    internal AccessibilitySnapshot Current()
    {
        AccessibilitySnapshot? snapshot = Volatile.Read(ref _snapshot);
        bool stale = snapshot is null || _dirty || Stopwatch.GetElapsedTime(Volatile.Read(ref _builtAt)).TotalMilliseconds > 500;
        if (!stale)
        {
            return snapshot!;
        }

        if (_dispatcher.CheckAccess())
        {
            return Rebuild();
        }

        try
        {
            return _dispatcher.Invoke(Rebuild, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2)) ?? snapshot ?? s_empty;
        }
        catch (Exception e) when (e is TaskCanceledException or OperationCanceledException or InvalidOperationException or TimeoutException)
        {
            return snapshot ?? s_empty;
        }
    }

    private static readonly AccessibilitySnapshot s_empty = new(new Dictionary<int, AccessibleNode>(), Array.Empty<int>(), 0);

    /// <summary>Runs a function on the UI thread and waits (D-Bus thread), or returns <paramref name="fallback"/>.</summary>
    private T OnUiThread<T>(Func<T> function, T fallback)
    {
        if (_dispatcher.CheckAccess())
        {
            return function();
        }

        try
        {
            return _dispatcher.Invoke(function, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2));
        }
        catch (Exception e) when (e is TaskCanceledException or OperationCanceledException or InvalidOperationException or TimeoutException)
        {
            return fallback;
        }
    }

    /// <summary>
    /// Queues work to the UI thread (actions); the snapshot is stale afterwards. Bridge work runs at Loaded priority:
    /// above Input, so the dispatcher wakes for it at once (lower priorities wait for a pause in input).
    /// </summary>
    private void Post(Action action)
    {
        _dirty = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                Trace($"{DateTime.Now:HH:mm:ss.fff} performing " + action.Method.Name);
                action();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                SnapshotBuilder.Trace(e);
            }

            OnChanged();
        }));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (s_lock)
        {
            s_bridges.Remove(this);
        }

        if (ReferenceEquals(PlatformServices.AutomationEvents, this))
        {
            PlatformServices.AutomationEvents = _previousEvents;
        }

        _timer?.Stop();
        _settleTimer?.Stop();
        _bus?.Dispose();
    }
}
