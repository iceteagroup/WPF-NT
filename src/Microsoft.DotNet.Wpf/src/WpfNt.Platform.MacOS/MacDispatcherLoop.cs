// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Threading;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The dispatcher loop of the main thread: AppKit's event queue (<c>-[NSApplication nextEventMatchingMask:...]</c> in
/// the default run-loop mode, which also runs the main run loop's sources and timers) is the platform event source.
/// Other threads wake it by posting an application-defined event (<c>-[NSApplication postEvent:atStart:]</c>, which
/// AppKit allows from any thread); frames presented from the render thread are shown when it wakes.
/// </summary>
internal sealed class MacDispatcherLoop : ManagedDispatcherLoop, IDispatcherLoop
{
    private readonly MacPlatform _platform;

    internal MacDispatcherLoop(MacPlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    // Each turn of the loop (the dispatcher's work included) runs in an autorelease pool: objects AppKit and the
    // backend autorelease are released when it ends.
    bool IDispatcherLoop.RunOnce()
    {
        nint pool = ObjC.PoolPush();
        try
        {
            return RunOnce();
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    protected override bool HasPlatformEvents() => _platform.HasPendingEvents();

    protected override void DispatchPlatformEvents() => _platform.DispatchEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        _platform.WaitForEvent(millisecondsTimeout);
        return true;
    }

    protected override void WakeUp() => _platform.Wake();
}
