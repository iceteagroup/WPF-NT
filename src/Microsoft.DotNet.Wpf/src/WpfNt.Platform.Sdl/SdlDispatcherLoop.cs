// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using WpfNt.Platform.Threading;

namespace WpfNt.Platform.Sdl;

/// <summary>The UI thread's loop: waits in SDL, dispatches SDL events to windows, wakes with an SDL user event.</summary>
internal sealed unsafe class SdlDispatcherLoop : ManagedDispatcherLoop
{
    private readonly SdlPlatform _platform;

    internal SdlDispatcherLoop(SdlPlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    protected override bool HasPlatformEvents()
    {
        Sdl.PumpEvents();
        return Sdl.HasEvents(0, 0xFFFF) || HasPendingFrames();
    }

    protected override void DispatchPlatformEvents()
    {
        Sdl.Event e;
        int budget = 256;
        while (budget-- > 0 && Sdl.PollEvent(&e))
        {
            if (e.Type == _platform.WakeEventType)
            {
                continue;
            }

            if (e.Type == Sdl.EventQuit)
            {
                continue;
            }

            if (e.Type == Sdl.EventClipboardUpdate)
            {
                _platform.OnClipboardUpdate(e.ClipboardOwner != 0);
                continue;
            }

            SdlWindow? window = e.WindowId != 0 ? _platform.FindWindow(e.WindowId) : null;
            window?.HandleEvent(in e);
        }

        foreach (SdlWindow window in _platform.Windows.ToArray())
        {
            window.CompleteFocusChange();
        }

        foreach (SdlWindow window in _platform.Windows)
        {
            window.PresentPendingFrame();
        }
    }

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        // A null event waits without removing it from the queue.
        Sdl.WaitEventTimeout(null, millisecondsTimeout < 0 ? -1 : millisecondsTimeout);
        return true;
    }

    protected override void WakeUp()
    {
        Sdl.Event e = default;
        e.Type = _platform.WakeEventType;
        Sdl.PushEvent(&e);
    }

    private bool HasPendingFrames()
    {
        foreach (SdlWindow window in _platform.Windows)
        {
            if (window.HasPendingFrame)
            {
                return true;
            }
        }

        return false;
    }
}
