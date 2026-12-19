// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Threading;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The dispatcher loop of WPF's UI thread (<see cref="IosPlatform.UiThread"/>): a blocking loop, as on the desktop and
/// on Android. Platform events are the input the main thread queues (<see cref="IosPlatform.PostInput"/>) and delayed
/// actions; the loop sleeps until one of them, a dispatcher request or a dispatcher timer is due.
/// <see cref="IDispatcherLoop.RunOnce"/> runs nested (modal) frames: <c>Window.ShowDialog</c>, <c>MessageBox.Show</c>,
/// <c>Dispatcher.PushFrame</c>.
/// </summary>
internal sealed class IosDispatcherLoop : ManagedDispatcherLoop, IDispatcherLoop
{
    private readonly IosPlatform _platform;
    private int _depth;
    private bool _nested;

    internal IosDispatcherLoop(IosPlatform platform, IDispatcherLoopClient client)
        : base(client)
    {
        _platform = platform;
    }

    // A call inside a callback of another is a nested dispatcher frame (a modal dialog): logged for diagnostics.
    bool IDispatcherLoop.RunOnce()
    {
        if (_depth > 0 && !_nested)
        {
            _nested = true;
            IosLog.Info("nested dispatcher frame: running (a modal dialog)");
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
                IosLog.Info("nested dispatcher frame: ended");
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
}

/// <summary>
/// The backend's log: standard output, which the iOS Simulator shows (<c>xcrun simctl launch --console-pty</c>) and
/// Xcode's console captures. Tracing (touch, keyboard, accessibility) is on with the <c>WPFNT_TRACE</c> environment
/// variable (<c>SIMCTL_CHILD_WPFNT_TRACE=1</c> for <c>simctl launch</c>).
/// </summary>
public static class IosLog
{
    /// <summary>Gets whether tracing is on.</summary>
    public static bool Trace { get; } = Environment.GetEnvironmentVariable("WPFNT_TRACE") is { Length: > 0 } v && v != "0";

    /// <summary>Raised when a platform callback threw (the exception is logged and swallowed).</summary>
    public static event Action<Exception>? UnhandledException;

    /// <summary>Writes a line to the log.</summary>
    public static void Info(string message) => Console.WriteLine("WpfNt: " + message);

    /// <summary>Writes a line to the log when tracing is on.</summary>
    public static void Debug(string message)
    {
        if (Trace)
        {
            Info(message);
        }
    }

    /// <summary>Logs an exception.</summary>
    public static void Error(Exception e)
    {
        foreach (string line in e.ToString().Split('\n'))
        {
            Console.WriteLine("WpfNt: " + line.TrimEnd());
        }
    }

    /// <summary>Runs an action, logging (and swallowing) what it throws.</summary>
    public static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Error(e);
            UnhandledException?.Invoke(e);
        }
    }
}
