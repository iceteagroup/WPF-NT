// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace Microsoft.Win32;

/// <summary>
/// Provides access to system event notifications: WPF NT's implementation of <c>Microsoft.Win32.SystemEvents</c>
/// (docs/MIGRATION.md). Handlers can be added and removed on every platform; a handler runs on the
/// <see cref="SynchronizationContext"/> of the thread that added it (a WPF dispatcher thread, for handlers added
/// there), or on the events thread when that thread had none, as in .NET's implementation.
/// </summary>
/// <remarks>
/// WPF NT raises <see cref="UserPreferenceChanged"/>, <see cref="UserPreferenceChanging"/>,
/// <see cref="DisplaySettingsChanged"/>, <see cref="DisplaySettingsChanging"/>, <see cref="PowerModeChanged"/> and
/// <see cref="TimeChanged"/> when its platform reports the corresponding change to WPF (the setting, theme, color,
/// display and power notifications of a WPF NT application's system resources). Session events
/// (<see cref="SessionEnding"/>, <see cref="SessionEnded"/>, <see cref="SessionSwitch"/>), <see cref="InstalledFontsChanged"/>,
/// <see cref="PaletteChanged"/> and <see cref="LowMemory"/> are accepted and not raised.
/// <see cref="CreateTimer"/> timers and <see cref="InvokeOnEventsThread"/> run on the events thread.
/// </remarks>
public sealed class SystemEvents
{
    private static readonly object s_lock = new();
    private static readonly Dictionary<object, List<Subscription>> s_handlers = new();
    private static readonly Dictionary<IntPtr, Timer> s_timers = new();
    private static readonly object s_userPreferenceChanged = new();
    private static readonly object s_userPreferenceChanging = new();
    private static readonly object s_displaySettingsChanged = new();
    private static readonly object s_displaySettingsChanging = new();
    private static readonly object s_powerModeChanged = new();
    private static readonly object s_timeChanged = new();
    private static readonly object s_sessionEnding = new();
    private static readonly object s_sessionEnded = new();
    private static readonly object s_sessionSwitch = new();
    private static readonly object s_installedFontsChanged = new();
    private static readonly object s_paletteChanged = new();
    private static readonly object s_lowMemory = new();
    private static readonly object s_timerElapsed = new();
    private static readonly object s_eventsThreadShutdown = new();
    private static long s_nextTimerId;
    private static BlockingCollection<Action>? s_queue;

    private SystemEvents()
    {
    }

    /// <summary>Occurs when the user changes the display settings.</summary>
    public static event EventHandler? DisplaySettingsChanged
    {
        add => Add(s_displaySettingsChanged, value);
        remove => Remove(s_displaySettingsChanged, value);
    }

    /// <summary>Occurs when the display settings are changing.</summary>
    public static event EventHandler? DisplaySettingsChanging
    {
        add => Add(s_displaySettingsChanging, value);
        remove => Remove(s_displaySettingsChanging, value);
    }

    /// <summary>Occurs before the thread that listens for system events is terminated.</summary>
    public static event EventHandler? EventsThreadShutdown
    {
        add => Add(s_eventsThreadShutdown, value);
        remove => Remove(s_eventsThreadShutdown, value);
    }

    /// <summary>Occurs when the user adds fonts to or removes fonts from the system.</summary>
    public static event EventHandler? InstalledFontsChanged
    {
        add => Add(s_installedFontsChanged, value);
        remove => Remove(s_installedFontsChanged, value);
    }

    /// <summary>Occurs when the system is running out of available RAM.</summary>
    [Obsolete("The LowMemory event has been deprecated and is not supported.")]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static event EventHandler? LowMemory
    {
        add => Add(s_lowMemory, value);
        remove => Remove(s_lowMemory, value);
    }

    /// <summary>Occurs when the user switches to an application that uses a different palette.</summary>
    public static event EventHandler? PaletteChanged
    {
        add => Add(s_paletteChanged, value);
        remove => Remove(s_paletteChanged, value);
    }

    /// <summary>Occurs when the user suspends or resumes the system.</summary>
    public static event PowerModeChangedEventHandler? PowerModeChanged
    {
        add => Add(s_powerModeChanged, value);
        remove => Remove(s_powerModeChanged, value);
    }

    /// <summary>Occurs when the user is logging off or shutting down the system.</summary>
    public static event SessionEndedEventHandler? SessionEnded
    {
        add => Add(s_sessionEnded, value);
        remove => Remove(s_sessionEnded, value);
    }

    /// <summary>Occurs when the user is trying to log off or shut down the system.</summary>
    public static event SessionEndingEventHandler? SessionEnding
    {
        add => Add(s_sessionEnding, value);
        remove => Remove(s_sessionEnding, value);
    }

    /// <summary>Occurs when the currently logged-in user has changed.</summary>
    public static event SessionSwitchEventHandler? SessionSwitch
    {
        add => Add(s_sessionSwitch, value);
        remove => Remove(s_sessionSwitch, value);
    }

    /// <summary>Occurs when the user changes the time on the system clock.</summary>
    public static event EventHandler? TimeChanged
    {
        add => Add(s_timeChanged, value);
        remove => Remove(s_timeChanged, value);
    }

    /// <summary>Occurs when a windows timer interval has expired.</summary>
    public static event TimerElapsedEventHandler? TimerElapsed
    {
        add => Add(s_timerElapsed, value);
        remove => Remove(s_timerElapsed, value);
    }

    /// <summary>Occurs when a user preference has changed.</summary>
    public static event UserPreferenceChangedEventHandler? UserPreferenceChanged
    {
        add => Add(s_userPreferenceChanged, value);
        remove => Remove(s_userPreferenceChanged, value);
    }

    /// <summary>Occurs when a user preference is changing.</summary>
    public static event UserPreferenceChangingEventHandler? UserPreferenceChanging
    {
        add => Add(s_userPreferenceChanging, value);
        remove => Remove(s_userPreferenceChanging, value);
    }

    /// <summary>Creates a new timer associated with the events thread.</summary>
    /// <param name="interval">The interval between timer notifications, in milliseconds.</param>
    /// <returns>The ID of the new timer.</returns>
    public static IntPtr CreateTimer(int interval)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
        IntPtr id = new(Interlocked.Increment(ref s_nextTimerId));
        Timer timer = new(_ => Post(() => Raise(s_timerElapsed, new TimerElapsedEventArgs(id))), null, interval, interval);
        lock (s_lock)
        {
            s_timers[id] = timer;
        }

        return id;
    }

    /// <summary>Terminates the timer specified by the given id.</summary>
    /// <param name="timerId">The ID of the timer to terminate.</param>
    public static void KillTimer(IntPtr timerId)
    {
        Timer? timer;
        lock (s_lock)
        {
            if (s_timers.Remove(timerId, out timer))
            {
                timer.Dispose();
            }
        }
    }

    /// <summary>Invokes the specified delegate using the thread that listens for system events.</summary>
    /// <param name="method">A delegate to invoke using the thread that listens for system events.</param>
    public static void InvokeOnEventsThread(Delegate method)
    {
        ArgumentNullException.ThrowIfNull(method);
        Post(() => method.DynamicInvoke(null));
    }

    // Called by WPF NT (PresentationFramework's system resources, by reflection) when the platform reports a change:
    // the window message WPF received for it, as on Windows (WM_SETTINGCHANGE, WM_THEMECHANGED, WM_SYSCOLORCHANGE,
    // WM_DISPLAYCHANGE, WM_POWERBROADCAST, WM_TIMECHANGE, WM_FONTCHANGE). Not part of the public surface.
    internal static void WpfNtOnSystemMessage(int message, IntPtr wParam)
    {
        switch (message)
        {
            case 0x001A: // WM_SETTINGCHANGE
                RaiseUserPreference(UserPreferenceCategory.General);
                break;
            case 0x031A: // WM_THEMECHANGED
                RaiseUserPreference(UserPreferenceCategory.VisualStyle);
                break;
            case 0x0015: // WM_SYSCOLORCHANGE
                RaiseUserPreference(UserPreferenceCategory.Color);
                break;
            case 0x007E: // WM_DISPLAYCHANGE
                Raise(s_displaySettingsChanging, EventArgs.Empty);
                Raise(s_displaySettingsChanged, EventArgs.Empty);
                break;
            case 0x0218: // WM_POWERBROADCAST
                PowerModes? mode = (long)wParam switch
                {
                    0x4 => PowerModes.Suspend, // PBT_APMSUSPEND
                    0x7 or 0x12 => PowerModes.Resume, // PBT_APMRESUMESUSPEND, PBT_APMRESUMEAUTOMATIC
                    0xA => PowerModes.StatusChange, // PBT_APMPOWERSTATUSCHANGE
                    _ => null,
                };
                if (mode is { } m)
                {
                    Raise(s_powerModeChanged, new PowerModeChangedEventArgs(m));
                }

                break;
            case 0x001E: // WM_TIMECHANGE
                Raise(s_timeChanged, EventArgs.Empty);
                break;
            case 0x001D: // WM_FONTCHANGE
                Raise(s_installedFontsChanged, EventArgs.Empty);
                break;
        }
    }

    private static void RaiseUserPreference(UserPreferenceCategory category)
    {
        Raise(s_userPreferenceChanging, new UserPreferenceChangingEventArgs(category));
        Raise(s_userPreferenceChanged, new UserPreferenceChangedEventArgs(category));
    }

    private static void Add(object key, Delegate? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (s_lock)
        {
            if (!s_handlers.TryGetValue(key, out List<Subscription>? list))
            {
                s_handlers[key] = list = new List<Subscription>();
            }

            list.Add(new Subscription(handler, SynchronizationContext.Current));
        }
    }

    private static void Remove(object key, Delegate? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (s_lock)
        {
            if (s_handlers.TryGetValue(key, out List<Subscription>? list))
            {
                int index = list.FindIndex(s => s.Handler.Equals(handler));
                if (index >= 0)
                {
                    list.RemoveAt(index);
                }
            }
        }
    }

    private static void Raise(object key, EventArgs args)
    {
        Subscription[] subscriptions;
        lock (s_lock)
        {
            if (!s_handlers.TryGetValue(key, out List<Subscription>? list) || list.Count == 0)
            {
                return;
            }

            subscriptions = list.ToArray();
        }

        foreach (Subscription subscription in subscriptions)
        {
            object?[] parameters = [null, args];
            if (subscription.Context is { } context)
            {
                // Posted, as .NET's implementation does from its events thread to the subscriber's context: the caller
                // (WPF's message processing, the events thread) does not wait for a handler on another thread.
                context.Post(_ => subscription.Handler.DynamicInvoke(parameters), null);
            }
            else
            {
                subscription.Handler.DynamicInvoke(parameters);
            }
        }
    }

    // The events thread: timers and InvokeOnEventsThread run there, one after the other.
    private static void Post(Action action)
    {
        BlockingCollection<Action>? queue = Volatile.Read(ref s_queue);
        if (queue is null)
        {
            lock (s_lock)
            {
                queue = s_queue;
                if (queue is null)
                {
                    queue = new BlockingCollection<Action>();
                    Thread thread = new(() => RunEventsThread(queue)) { IsBackground = true, Name = ".NET System Events" };
                    thread.Start();
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Raise(s_eventsThreadShutdown, EventArgs.Empty);
                    Volatile.Write(ref s_queue, queue);
                }
            }
        }

        queue.Add(action);
    }

    private static void RunEventsThread(BlockingCollection<Action> queue)
    {
        foreach (Action action in queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // An exception of a timer handler or of an InvokeOnEventsThread delegate does not end the events thread.
                System.Diagnostics.Trace.TraceError($"Microsoft.Win32.SystemEvents: {e}");
            }
        }
    }

    private sealed record Subscription(Delegate Handler, SynchronizationContext? Context);
}
