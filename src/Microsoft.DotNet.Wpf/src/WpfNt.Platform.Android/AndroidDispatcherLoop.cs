// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Threading;

namespace WpfNt.Platform.Android;

/// <summary>
/// The dispatcher loop of WPF's UI thread (<see cref="AndroidPlatform.UiThread"/>): a blocking loop, as on the desktop.
/// Platform events are the input the main thread queues (<see cref="AndroidPlatform.PostInput"/>) and delayed actions;
/// the loop sleeps until one of them, a dispatcher request or a dispatcher timer is due. <see cref="IDispatcherLoop.RunOnce"/>
/// runs nested (modal) frames: <c>Window.ShowDialog</c>, <c>MessageBox.Show</c>, <c>Dispatcher.PushFrame</c>.
/// </summary>
internal sealed class AndroidDispatcherLoop : ManagedDispatcherLoop, IDispatcherLoop
{
    private readonly AndroidPlatform _platform;
    private int _depth;
    private bool _nested;

    internal AndroidDispatcherLoop(AndroidPlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    /// <summary>Raised when a platform callback threw (the exception is logged and swallowed).</summary>
    internal static event Action<Exception>? UnhandledException;

    // A call inside a callback of another is a nested dispatcher frame (a modal dialog): logged for diagnostics.
    bool IDispatcherLoop.RunOnce()
    {
        if (_depth > 0 && !_nested)
        {
            _nested = true;
            global::Android.Util.Log.Info("WpfNt", "nested dispatcher frame: running (a modal dialog)");
        }

        _depth++;
        try
        {
            return RunOnce();
        }
        finally
        {
            _depth--;
            if (_depth == 0 && _nested)
            {
                _nested = false;
                global::Android.Util.Log.Info("WpfNt", "nested dispatcher frame: ended");
            }
        }
    }

    protected override bool HasPlatformEvents() => _platform.HasPlatformEvents;

    protected override void DispatchPlatformEvents() => _platform.DispatchPlatformEvents();

    protected override bool WaitForPlatformEvents(int millisecondsTimeout)
    {
        _platform.WaitForEvents(millisecondsTimeout);
        return true;
    }

    protected override void WakeUp() => _platform.Signal();

    /// <summary>Logs an exception to logcat line by line (logcat cuts long messages).</summary>
    internal static void Log(Exception e)
    {
        foreach (string line in e.ToString().Split('\n'))
        {
            global::Android.Util.Log.Error("WpfNt", line.TrimEnd());
        }
    }

    internal static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log(e);
            UnhandledException?.Invoke(e);
        }
    }
}
