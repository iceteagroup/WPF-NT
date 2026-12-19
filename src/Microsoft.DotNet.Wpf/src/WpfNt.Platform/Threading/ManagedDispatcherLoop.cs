// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;

namespace WpfNt.Platform.Threading;

/// <summary>
/// A dispatcher loop implemented in managed code. Platforms with their own event source (an X11 connection, a run
/// loop) derive from it and override <see cref="HasPlatformEvents"/>, <see cref="DispatchPlatformEvents"/>,
/// <see cref="WaitForPlatformEvents"/> and <see cref="WakeUp"/>.
/// </summary>
/// <remarks>
/// Event order follows the Win32 queue: posted processing requests, then platform (input) events, then timers.
/// </remarks>
public class ManagedDispatcherLoop : IDispatcherLoop
{
    private readonly object _lock = new();
    private readonly IDispatcherLoopClient _client;
    private bool _processingRequested;
    private long _backgroundDue = -1;
    private long _timerDue = -1;
    private bool _quit;
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="ManagedDispatcherLoop"/> class.</summary>
    public ManagedDispatcherLoop(IDispatcherLoopClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <inheritdoc/>
    public bool RequestProcessing()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            _processingRequested = true;
            Monitor.PulseAll(_lock);
        }

        WakeUp();
        return true;
    }

    /// <inheritdoc/>
    public void CancelProcessingRequest()
    {
        lock (_lock)
        {
            _processingRequested = false;
        }
    }

    /// <inheritdoc/>
    public bool SetBackgroundTimer(int milliseconds)
    {
        lock (_lock)
        {
            _backgroundDue = Environment.TickCount64 + Math.Max(0, milliseconds);
        }

        return true;
    }

    /// <inheritdoc/>
    public void KillBackgroundTimer()
    {
        lock (_lock)
        {
            _backgroundDue = -1;
        }
    }

    /// <inheritdoc/>
    public void SetTimer(int milliseconds)
    {
        lock (_lock)
        {
            _timerDue = Environment.TickCount64 + Math.Max(0, milliseconds);
        }
    }

    /// <inheritdoc/>
    public void KillTimer()
    {
        lock (_lock)
        {
            _timerDue = -1;
        }
    }

    /// <inheritdoc/>
    public virtual bool IsInputPending()
    {
        lock (_lock)
        {
            if (_processingRequested)
            {
                return true;
            }
        }

        return HasPlatformEvents();
    }

    /// <inheritdoc/>
    public bool RunOnce()
    {
        while (true)
        {
            Event next = TakeNext(out int timeout);
            if (next == Event.Quit)
            {
                return false;
            }

            if (next != Event.None)
            {
                Dispatch(next);
                return true;
            }

            Wait(timeout);
        }
    }

    /// <summary>
    /// Handles the events that are due without waiting, for hosts that drive the loop themselves instead of blocking
    /// in <see cref="RunOnce"/> (a web page without JavaScript Promise Integration, docs/WASM.md: each DOM event,
    /// wake-up and timer calls it). Returns the milliseconds until it must be called again: 0 when work is left
    /// (<paramref name="maxEvents"/> were handled), the time to the next timer, or -1 when only a new event
    /// (<see cref="WakeUp"/>) needs it.
    /// </summary>
    public int Pump(int maxEvents = 64)
    {
        for (int i = 0; i < maxEvents; i++)
        {
            Event next = TakeNext(out int timeout);
            if (next == Event.Quit)
            {
                return -1;
            }

            if (next == Event.None)
            {
                return timeout == Timeout.Infinite ? -1 : Math.Max(1, timeout);
            }

            Dispatch(next);
        }

        return 0;
    }

    private Event TakeNext(out int timeout)
    {
        timeout = 0;
        lock (_lock)
        {
            if (_quit || _disposed)
            {
                return Event.Quit;
            }

            long now = Environment.TickCount64;
            if (_processingRequested)
            {
                _processingRequested = false;
                return Event.ProcessQueue;
            }

            if (HasPlatformEvents())
            {
                return Event.Platform;
            }

            if (_backgroundDue >= 0 && _backgroundDue <= now)
            {
                _backgroundDue = -1;
                return Event.BackgroundTimer;
            }

            if (_timerDue >= 0 && _timerDue <= now)
            {
                _timerDue = -1;
                return Event.Timer;
            }

            long due = Min(_backgroundDue, _timerDue);
            timeout = due < 0 ? Timeout.Infinite : (int)Math.Clamp(due - now, 0, int.MaxValue);
            return Event.None;
        }
    }

    private void Dispatch(Event next)
    {
        switch (next)
        {
            case Event.ProcessQueue:
                _client.OnProcessQueue();
                break;
            case Event.Platform:
                DispatchPlatformEvents();
                break;
            case Event.BackgroundTimer:
                _client.OnBackgroundTimer();
                break;
            case Event.Timer:
                _client.OnTimer();
                break;
        }
    }

    /// <inheritdoc/>
    public void Quit()
    {
        lock (_lock)
        {
            _quit = true;
            Monitor.PulseAll(_lock);
        }

        WakeUp();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            Monitor.PulseAll(_lock);
        }

        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases platform resources.</summary>
    protected virtual void Dispose(bool disposing)
    {
    }

    /// <summary>Gets whether platform events are waiting. Called with the loop lock held; must not block.</summary>
    protected virtual bool HasPlatformEvents() => false;

    /// <summary>Handles the waiting platform events.</summary>
    protected virtual void DispatchPlatformEvents()
    {
    }

    /// <summary>
    /// Blocks until a platform event arrives, <see cref="WakeUp"/> is called, or <paramref name="millisecondsTimeout"/>
    /// elapses. The default implementation waits on the loop's monitor (no platform events).
    /// </summary>
    /// <returns><see langword="true"/> if the platform implemented the wait.</returns>
    protected virtual bool WaitForPlatformEvents(int millisecondsTimeout) => false;

    /// <summary>Interrupts <see cref="WaitForPlatformEvents"/> from any thread.</summary>
    protected virtual void WakeUp()
    {
    }

    private void Wait(int millisecondsTimeout)
    {
        if (WaitForPlatformEvents(millisecondsTimeout))
        {
            return;
        }

        lock (_lock)
        {
            if (!_processingRequested && !_quit && !_disposed)
            {
                Monitor.Wait(_lock, millisecondsTimeout);
            }
        }
    }

    private static long Min(long a, long b) => a < 0 ? b : b < 0 ? a : Math.Min(a, b);

    private enum Event
    {
        None,
        ProcessQueue,
        Platform,
        BackgroundTimer,
        Timer,
        Quit,
    }
}
