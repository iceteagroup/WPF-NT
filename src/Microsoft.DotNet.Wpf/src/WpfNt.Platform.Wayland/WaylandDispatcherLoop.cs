// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Threading;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// A dispatcher thread's loop: waits in <c>poll</c> on the compositor's socket and an eventfd (posted work, timers,
/// frames presented from the render thread, key repeats), dispatches the thread's Wayland events and commits the
/// frames that are due.
/// </summary>
internal sealed class WaylandDispatcherLoop : ManagedDispatcherLoop
{
    private readonly WaylandConnection _connection;

    internal WaylandDispatcherLoop(WaylandConnection connection, IDispatcherLoopClient client)
        : base(client)
    {
        _connection = connection;
    }

    protected override bool HasPlatformEvents() =>
        _connection.HasEvents() || (_connection.Seat?.HasDueRepeat ?? false) || (_connection.Seat?.Cursors.HasDueAnimation ?? false) || _connection.IdleInhibitorStale;

    protected override void DispatchPlatformEvents()
    {
        _connection.Seat?.RunRepeat();
        _connection.Seat?.Cursors.RunAnimation();
        _connection.DispatchEvents();
    }

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        // Key repeats and animated cursors run on the loop's clock.
        foreach (int due in (ReadOnlySpan<int>)[_connection.Seat?.RepeatTimeout ?? -1, _connection.Seat?.Cursors.AnimationTimeout ?? -1])
        {
            if (due >= 0 && (millisecondsTimeout < 0 || due < millisecondsTimeout))
            {
                millisecondsTimeout = due;
            }
        }

        _connection.Wait(millisecondsTimeout);
        return true;
    }

    protected override void WakeUp() => _connection.Wake();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connection.Platform.OnLoopDisposed(_connection);
        }
    }
}
