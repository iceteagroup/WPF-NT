// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Dialogs;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>WpfNt.Modern.Tests --run-async-probe blocking|pumped</c>: an application started with
/// <c>Application.RunAsync(window)</c> that shuts down with exit code 7 from a timer. "blocking" runs it on the headless
/// platform (the call runs the message loop and returns a completed task); "pumped" on a platform that cannot block
/// at all, as a web page without JavaScript Promise Integration: the call returns at once and the probe calls
/// <see cref="ManagedDispatcherLoop.Pump"/> as the page's events would.
/// </summary>
internal static class RunAsyncProbe
{
    internal const string Argument = "--run-async-probe";

    internal static int Run(string mode)
    {
        var pumped = new PumpedPlatform();
        PlatformServices.Use(mode == "pumped" ? pumped : pumped.Inner);
        var app = new Application();
        bool loaded = false;
        var window = new Window { Width = 200, Height = 100, Content = new TextBlock { Text = "probe" } };
        window.Loaded += (_, _) => loaded = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => app.Shutdown(7);
        timer.Start();

        Task<int> task = app.RunAsync(window);
        if (mode != "pumped")
        {
            Console.WriteLine($"PROBE blocking completed={task.IsCompleted} exit={(task.IsCompleted ? task.Result : -1)} loaded={loaded}");
            return 0;
        }

        bool completedAtOnce = task.IsCompleted;
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted && watch.ElapsedMilliseconds < 20000)
        {
            int next = pumped.Loop.Pump();
            if (next != 0)
            {
                Thread.Sleep(next < 0 ? 5 : Math.Min(next, 20));
            }
        }

        Console.WriteLine($"PROBE pumped completedAtOnce={completedAtOnce} exit={(task.IsCompleted ? task.Result : -1)} loaded={loaded}");
        return 0;
    }

    /// <summary>The headless platform as a host that drives the dispatcher: nothing may block, not even the outermost frame.</summary>
    private sealed class PumpedPlatform : IPlatform
    {
        internal HeadlessPlatform Inner { get; } = new();

        internal ManagedDispatcherLoop Loop { get; private set; }

        public string Name => "Pumped";

        public bool BlockingCallsSupported => false;

        public IDispatcherLoop CreateDispatcherLoop(IDispatcherLoopClient client) => Loop = new ManagedDispatcherLoop(client);

        public ISystemSettings SystemSettings => Inner.SystemSettings;

        public IScreens Screens => Inner.Screens;

        public IWindowingPlatform Windowing => Inner.Windowing;

        public IPlatformDialogs Dialogs => Inner.Dialogs;
    }
}
