// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Threading;

namespace WpfNt.Platform.X11;

/// <summary>
/// A dispatcher thread's loop: waits in <c>poll</c> on the X connection and an eventfd (posted work, timers, frames
/// presented from the render thread), dispatches X events to the thread's windows and shows their pending frames.
/// </summary>
internal sealed class X11DispatcherLoop : ManagedDispatcherLoop
{
    private readonly X11Connection _connection;

    internal X11DispatcherLoop(X11Connection connection, IDispatcherLoopClient client)
        : base(client)
    {
        _connection = connection;
    }

    protected override bool HasPlatformEvents() => _connection.HasEvents() || _connection.HasPendingFrames();

    protected override void DispatchPlatformEvents() => _connection.DispatchEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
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
