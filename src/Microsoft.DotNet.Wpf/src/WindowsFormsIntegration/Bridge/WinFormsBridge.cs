// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using System.Windows.Forms.Platform;
using System.Windows.Interop;
using System.Windows.Threading;
using WinFormsApplication = System.Windows.Forms.Application;

namespace System.Windows.Forms.Integration;

/// <summary>
/// Runs winforms-nt inside WPF NT: installs <see cref="BridgePlatform"/> as the winforms-nt platform and drives the
/// winforms-nt work queue (invokes, timers, layout and painting) from the WPF dispatcher.
/// </summary>
/// <remarks>
/// winforms-nt normally owns the message loop (<c>Application.Run</c> calls <c>IPlatform.ProcessEvents</c>). Here the
/// WPF dispatcher owns it, and the bridge runs one winforms-nt iteration (<see cref="WinFormsApplication.DoEvents"/>)
/// when there is work: after each input event it forwards, when winforms-nt calls <see cref="IPlatform.Wakeup"/>
/// (work queued from another thread), when the next winforms-nt timer is due, and when application code running in a
/// WPF dispatcher operation left work behind (a control invalidated, a timer started: winforms-nt does not call
/// <c>Wakeup</c> for work queued on its own thread, so the bridge checks after each operation and when the dispatcher
/// goes idle). When winforms-nt runs a loop of its own (a modal <c>ShowDialog</c>, a <c>MessageBox</c>), its
/// <c>ProcessEvents</c> calls run nested WPF dispatcher frames instead.
/// </remarks>
internal static class WinFormsBridge
{
    private static BridgePlatform? s_platform;
    private static DispatcherTimer? s_timer;
    private static DateTime s_timerDue = DateTime.MaxValue;
    private static WinFormsState? s_state;
    private static bool s_pumping;
    private static int s_pumpPosted;
    private static readonly object s_lock = new();

    /// <summary>The platform, once <see cref="EnsureInitialized"/> ran.</summary>
    internal static BridgePlatform Platform => s_platform ?? throw new InvalidOperationException("The WPF NT bridge of winforms-nt is not initialized.");

    internal static bool IsInitialized => s_platform is not null;

    /// <summary>Whether the bridge is running a winforms-nt iteration (<see cref="Pump"/>) now.</summary>
    internal static bool IsPumping => s_pumping;

    /// <summary>Installs the bridge platform on the current (WPF dispatcher) thread. Idempotent.</summary>
    internal static void EnsureInitialized() => EnsureInitialized(Dispatcher.CurrentDispatcher);

    /// <summary>
    /// Installs the bridge platform for the WPF dispatcher <paramref name="dispatcher"/>. Idempotent. Callable from any
    /// thread: winforms-nt's platform is claimed at once, on the calling thread, so that no winforms-nt call on another
    /// thread (a <c>Screen</c> query, a control's constructor) can choose winforms-nt's own platform in between; what
    /// belongs to the dispatcher's thread (its timer, its idle and operation hooks) is set up there, at once when this is
    /// that thread, else in a dispatcher operation of <see cref="DispatcherPriority.Send"/>.
    /// </summary>
    internal static void EnsureInitialized(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        BridgePlatform platform;
        lock (s_lock)
        {
            if (s_platform is not null)
            {
                return;
            }

            platform = new BridgePlatform(dispatcher);
            try
            {
                WinFormsApplication.SetPlatform(platform);
            }
            catch (InvalidOperationException e)
            {
                throw new InvalidOperationException(
                    $"winforms-nt already uses the '{WinFormsApplication.Platform.Name}' platform. Call WindowsFormsHost.EnableWindowsFormsInterop() " +
                    "before the first Windows Forms control or form is created.", e);
            }

            s_platform = platform;
        }

        if (dispatcher.CheckAccess())
        {
            Attach(dispatcher);
        }
        else
        {
            dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => Attach(dispatcher)));
        }
    }

    /// <summary>The bridge's part on the dispatcher's thread: the timer of winforms-nt's timers, the idle and operation hooks.</summary>
    private static void Attach(Dispatcher dispatcher)
    {
        s_state = WinFormsState.Create();
        s_timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        s_timer.Tick += (_, _) =>
        {
            s_timer.Stop();
            s_timerDue = DateTime.MaxValue;
            Pump();
        };
        ComponentDispatcher.ThreadIdle += (_, _) => OnThreadIdle();
        if (s_state is not null)
        {
            dispatcher.Hooks.OperationCompleted += (_, _) => CheckPendingWork();
        }

        // Operations that ran while a winforms-nt loop waits (OnThreadIdle). Send-priority ones are not counted: ending
        // a DispatcherFrame posts one to wake the loop, which would end the next wait at once.
        dispatcher.Hooks.OperationCompleted += (_, e) =>
        {
            if (s_platform is { IsWaiting: true } waiting && e.Operation.Priority != DispatcherPriority.Send)
            {
                waiting.OperationsDuringWait++;
            }
        };
    }

    /// <summary>
    /// Installs the bridge for WPF NT's automatic Windows Forms interop (<c>MS.Internal.WpfNt.Hosting.WinFormsInteropHook</c>
    /// in PresentationFramework calls it by reflection when winforms-nt is loaded in a WPF NT application). Returns
    /// whether the bridge is installed; false, without an exception, when winforms-nt already chose another platform.
    /// </summary>
    internal static bool TryEnableAutomatically() => TryEnableAutomatically(Dispatcher.CurrentDispatcher);

    /// <summary>
    /// <see cref="TryEnableAutomatically()"/> for the dispatcher of the WPF application, from any thread: WPF NT's hook
    /// calls it on the thread that loaded winforms-nt when that is not the application's thread, so that winforms-nt's
    /// platform is the bridge before that thread goes on (<see cref="EnsureInitialized(Dispatcher)"/>).
    /// </summary>
    internal static bool TryEnableAutomatically(Dispatcher dispatcher)
    {
        if (s_platform is not null)
        {
            return true;
        }

        try
        {
            EnsureInitialized(dispatcher);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Installs the bridge for an application that uses Windows Forms without WPF (or before its WPF
    /// <c>Application</c> exists): the WPF NT desktop runtime's startup hook (<c>WpfNt.Win32Compat</c>,
    /// <c>WindowsFormsActivation</c>) calls it by reflection on the thread that loaded winforms-nt, so that
    /// <c>Application.Run(form)</c>, <c>MessageBox.Show</c> and <c>Form.Show</c> of a Windows Forms application built for
    /// Windows show WPF NT windows. That thread becomes a WPF dispatcher thread. When a WPF <c>Application</c> exists, its
    /// own hook (<c>MS.Internal.WpfNt.Hosting.WinFormsInteropHook</c>) decides instead and this does nothing.
    /// </summary>
    internal static bool TryEnableForWindowsFormsApplication()
    {
        if (s_platform is not null)
        {
            return true;
        }

        if (System.Windows.Application.Current is not null)
        {
            return false;
        }

        return TryEnableAutomatically();
    }

    /// <summary>Runs one winforms-nt iteration now, or ends the WPF frame of a winforms-nt loop that is waiting.</summary>
    internal static void Pump()
    {
        if (s_platform is null)
        {
            return;
        }

        if (s_platform.EndWait())
        {
            // A winforms-nt loop (ShowDialog...) is waiting in ProcessEvents: it runs the iteration itself.
            return;
        }

        if (s_pumping)
        {
            return;
        }

        s_pumping = true;
        try
        {
            WinFormsApplication.DoEvents();
        }
        finally
        {
            s_pumping = false;
        }

        ScheduleTimer();
    }

    /// <summary>
    /// The dispatcher has nothing left to do: run a winforms-nt iteration, or, when a winforms-nt loop waits in
    /// <see cref="BridgePlatform.ProcessEvents"/>, end its wait only if something happened that the loop must look at:
    /// winforms-nt has work, or a dispatcher operation ran during the wait (a WPF handler or timer that may have changed
    /// winforms-nt state, such as a form's <c>DialogResult</c>). Otherwise the wait goes on and the dispatcher sleeps until
    /// the next platform event: ending it at every idle turned the outermost loop of a Windows Forms application into a
    /// busy loop in which the dispatcher never read the platform's input.
    /// </summary>
    private static void OnThreadIdle()
    {
        if (s_platform is null)
        {
            return;
        }

        if (s_platform.IsWaiting)
        {
            if (s_state is null || s_platform.OperationsDuringWait > 0 || s_state.HasPendingWork())
            {
                s_platform.EndWait();
            }

            return;
        }

        Pump();
    }

    /// <summary>Queues a <see cref="Pump"/> on the WPF dispatcher. Callable from any thread.</summary>
    internal static void PostPump()
    {
        BridgePlatform? platform = s_platform;
        if (platform is null || Interlocked.Exchange(ref s_pumpPosted, 1) == 1)
        {
            return;
        }

        platform.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            Volatile.Write(ref s_pumpPosted, 0);
            Pump();
        }));
    }

    /// <summary>After a WPF dispatcher operation: pumps if it left winforms-nt work, re-arms the timer if one was started.</summary>
    private static void CheckPendingWork()
    {
        if (s_pumping || s_state is null || Volatile.Read(ref s_pumpPosted) == 1)
        {
            return;
        }

        if (s_state.HasPendingWork())
        {
            PostPump();
        }
        else if (s_state.TimeToNextTimer() is { } next && DateTime.UtcNow + next < s_timerDue)
        {
            ScheduleTimer();
        }
    }

    /// <summary>Arms the timer for the next winforms-nt timer that is due.</summary>
    private static void ScheduleTimer()
    {
        if (s_timer is null)
        {
            return;
        }

        TimeSpan? next = s_state is not null ? s_state.TimeToNextTimer() : (s_platform!.HasWindows ? TimeSpan.FromMilliseconds(15) : null);
        s_timer.Stop();
        s_timerDue = DateTime.MaxValue;
        if (next is { } due)
        {
            due = due < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : due;
            s_timer.Interval = due;
            s_timerDue = DateTime.UtcNow + due;
            s_timer.Start();
        }
    }

    /// <summary>
    /// The state of the winforms-nt work queue. winforms-nt has no public API for it yet (docs/INTEROP.md, "Changes
    /// needed in winforms-nt"): the bridge reads its internal members when they are there; without them it polls every
    /// 15 ms while winforms-nt surfaces exist.
    /// </summary>
    private sealed class WinFormsState
    {
        private readonly Func<TimeSpan?> _timeToNextTimer;
        private readonly Func<bool> _hasPendingWork;
        private readonly Func<bool> _hasPendingPaint;

        private WinFormsState(Func<TimeSpan?> timeToNextTimer, Func<bool> hasPendingWork, Func<bool> hasPendingPaint)
        {
            _timeToNextTimer = timeToNextTimer;
            _hasPendingWork = hasPendingWork;
            _hasPendingPaint = hasPendingPaint;
        }

        internal TimeSpan? TimeToNextTimer() => _timeToNextTimer();

        internal bool HasPendingWork() => _hasPendingWork() || _hasPendingPaint();

        [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Optional: without the members the bridge polls.")]
        internal static WinFormsState? Create()
        {
            try
            {
                Assembly assembly = typeof(WinFormsApplication).Assembly;
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                Type? dispatcher = assembly.GetType("System.Windows.Forms.NTDispatcher");
                Type? windowManager = assembly.GetType("System.Windows.Forms.NTWindowManager");
                MethodInfo? timeToNextTimer = dispatcher?.GetMethod("TimeToNextTimer", flags, Type.EmptyTypes);
                MethodInfo? hasPendingWork = dispatcher?.GetProperty("HasPendingWork", flags)?.GetMethod;
                MethodInfo? hasPendingPaint = windowManager?.GetProperty("HasPendingPaint", flags)?.GetMethod;
                if (timeToNextTimer?.ReturnType != typeof(TimeSpan?) || hasPendingWork?.ReturnType != typeof(bool) || hasPendingPaint?.ReturnType != typeof(bool))
                {
                    return null;
                }

                return new WinFormsState(
                    timeToNextTimer.CreateDelegate<Func<TimeSpan?>>(),
                    hasPendingWork.CreateDelegate<Func<bool>>(),
                    hasPendingPaint.CreateDelegate<Func<bool>>());
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
