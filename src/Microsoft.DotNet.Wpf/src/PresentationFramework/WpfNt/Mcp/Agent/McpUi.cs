// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using WpfNt.Mcp;

namespace MS.Internal.WpfNt.Mcp
{
    /// <summary>
    /// Runs the agent's work on the UI thread, from the pipe's threads (or from the browser's event loop), through the
    /// application's <see cref="System.Windows.Threading.Dispatcher"/>: posted work also runs inside nested frames, so
    /// requests are served while a modal dialog is up (docs/MCP.md, "Design points").
    /// </summary>
    internal static class McpUi
    {
        /// <summary>How long a request waits for the UI thread by default.</summary>
        internal static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(30);

        private static Dispatcher? s_dispatcher;

        /// <summary>
        /// The UI thread's dispatcher: the application's, else the one of the first window shown (an application
        /// without <see cref="Application"/>).
        /// </summary>
        internal static Dispatcher? Dispatcher
        {
            get
            {
                Dispatcher? dispatcher = Application.Current?.Dispatcher ?? Volatile.Read(ref s_dispatcher);
                return dispatcher is { HasShutdownFinished: false } ? dispatcher : null;
            }
        }

        /// <summary>Remembers the calling thread's dispatcher (the framework starts on the UI thread).</summary>
        internal static void CaptureDispatcher()
        {
            if (Volatile.Read(ref s_dispatcher) is null && System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) is { } current)
            {
                Volatile.Write(ref s_dispatcher, current);
            }
        }

        /// <summary>Whether the application runs its UI thread's loop (a frame is pushed: Application.Run, Dispatcher.Run).</summary>
        internal static bool HasUIThread => Dispatcher is { } dispatcher && dispatcher.WpfNtFrameDepth > 0;

        /// <summary>The modal depth: the nested frames of the UI thread (1 in Run, more in ShowDialog). On the UI thread.</summary>
        internal static int ModalDepth => Dispatcher?.WpfNtFrameDepth ?? 0;

        /// <summary>Waits until the application runs its UI thread's loop (an application that is still starting).</summary>
        internal static async Task WaitForUIThreadAsync(TimeSpan timeout)
        {
            var watch = Stopwatch.StartNew();
            while (!HasUIThread)
            {
                if (watch.Elapsed > timeout)
                {
                    throw new McpToolException("the application runs no UI loop (yet): no Application.Run or Dispatcher.Run", McpWire.Busy);
                }

                await Task.Delay(50).ConfigureAwait(false);
            }
        }

        /// <summary>Runs <paramref name="work"/> on the UI thread and returns its result.</summary>
        internal static async Task<T> RunAsync<T>(Func<T> work, TimeSpan? timeout = null, DispatcherPriority priority = DispatcherPriority.Normal)
        {
            TimeSpan limit = timeout ?? DefaultTimeout;
            await WaitForUIThreadAsync(limit).ConfigureAwait(false);
            Dispatcher dispatcher = Dispatcher ?? throw new McpToolException("the application has shut down");
            if (dispatcher.CheckAccess() && OperatingSystem.IsBrowser())
            {
                // The browser has one thread: the work runs at the next pass of the loop.
                await Task.Yield();
            }

            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool started = false;
            _ = dispatcher.BeginInvoke(priority, new Action(() =>
            {
                Volatile.Write(ref started, true);
                try
                {
                    completion.TrySetResult(work());
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }));

            Task finished = await Task.WhenAny(completion.Task, Task.Delay(limit)).ConfigureAwait(false);
            if (finished != completion.Task)
            {
                throw new McpToolException(Volatile.Read(ref started)
                    ? $"the request is still running on the UI thread after {limit.TotalSeconds:0} s"
                    : $"the UI thread did not take the request within {limit.TotalSeconds:0} s: it is busy or blocked", McpWire.Busy);
            }

            return await completion.Task.ConfigureAwait(false);
        }

        /// <summary>
        /// Runs an action that may open a modal dialog (a click, a menu item, a key): the result comes when it returns
        /// and the work it queued has run (a menu item's Click is raised after rendering), or as soon as a nested frame
        /// runs meanwhile, with <c>"modal"</c> describing the dialog. The requests that follow run inside that frame and
        /// address the dialog.
        /// </summary>
        internal static async Task<JsonObject> RunActionAsync(Func<JsonObject> action, TimeSpan? timeout = null)
        {
            TimeSpan limit = timeout ?? DefaultTimeout;
            await WaitForUIThreadAsync(limit).ConfigureAwait(false);
            Dispatcher dispatcher = Dispatcher ?? throw new McpToolException("the application has shut down");
            var completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool started = false;
            JsonObject? result = null;
            int depth = 0;
            var returnedAt = new Stopwatch();
            _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                depth = dispatcher.WpfNtFrameDepth;
                Volatile.Write(ref started, true);
                try
                {
                    JsonObject done = action();
                    Volatile.Write(ref result, done);
                    returnedAt.Start();

                    // The work the action queued (a deferred Click) runs first; a dialog it opens is reported instead.
                    _ = dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        if (dispatcher.WpfNtFrameDepth <= depth)
                        {
                            completion.TrySetResult(done);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }));

            var watch = Stopwatch.StartNew();
            while (!completion.Task.IsCompleted)
            {
                // A probe: it runs only when a frame runs, and inside the action only when that is a nested frame. A
                // frame the action pushed (a dialog, a message box, a drag) answers the call; the next requests run in it.
                _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (Volatile.Read(ref started) && dispatcher.WpfNtFrameDepth > depth)
                    {
                        JsonObject modal = McpEngine.ModalWindow() is { } window
                            ? McpEngine.DescribeWindow(window)
                            : new JsonObject
                            {
                                ["type"] = "modal-loop",
                                ["note"] = "a nested frame without a modal window: a native dialog of the platform (a file picker), a drag, or a Dispatcher.PushFrame; "
                                    + "it ends when that loop ends",
                            };
                        JsonObject answer = Volatile.Read(ref result) is { } done ? (JsonObject)done.DeepClone() : [];
                        answer["modal"] = modal;
                        answer["pending"] = "the action (or what it queued) continues when the dialog closes";
                        completion.TrySetResult(answer);
                    }
                }));

                await Task.WhenAny(completion.Task, Task.Delay(100)).ConfigureAwait(false);

                // A UI that never gets idle (constant work) after the action returned: its result.
                if (Volatile.Read(ref result) is { } returned && returnedAt.Elapsed > TimeSpan.FromSeconds(2))
                {
                    completion.TrySetResult(returned);
                }

                if (watch.Elapsed > limit && !completion.Task.IsCompleted)
                {
                    throw new McpToolException(Volatile.Read(ref started)
                        ? $"the action is still running on the UI thread after {limit.TotalSeconds:0} s"
                        : $"the UI thread did not take the request within {limit.TotalSeconds:0} s: it is busy or blocked", McpWire.Busy);
                }
            }

            return await completion.Task.ConfigureAwait(false);
        }

        /// <summary>
        /// Waits until the UI is idle: a probe at <see cref="DispatcherPriority.ApplicationIdle"/> runs (no input,
        /// layout, rendering or data binding work queued) with the renderer idle, for <paramref name="quiet"/> in a row;
        /// or, while something animates, once three more frames were presented after the work was done. Repeating
        /// timers do not count (a clock would never let it be idle).
        /// </summary>
        internal static async Task<bool> WaitIdleAsync(TimeSpan timeout, TimeSpan? quiet = null)
        {
            TimeSpan calm = quiet ?? TimeSpan.FromMilliseconds(150);
            var watch = Stopwatch.StartNew();
            TimeSpan? idleSince = null;
            long? framesAtFirstIdle = null;
            while (watch.Elapsed < timeout)
            {
                bool idle;
                try
                {
                    idle = await RunAsync(IsIdle, timeout - watch.Elapsed, DispatcherPriority.ApplicationIdle).ConfigureAwait(false);
                }
                catch (McpToolException)
                {
                    return false;
                }

                long frames = global::WpfNt.Platform.Windowing.RenderStatus.PresentedFrames;
                if (idle)
                {
                    idleSince ??= watch.Elapsed;
                    if (watch.Elapsed - idleSince.Value >= calm)
                    {
                        return true;
                    }
                }
                else
                {
                    idleSince = null;
                }

                // An animation: the work queued ran (the probe did), and frames keep coming.
                framesAtFirstIdle ??= frames;
                if (frames - framesAtFirstIdle.Value >= 3 && watch.Elapsed >= calm)
                {
                    return true;
                }

                await Task.Delay(30).ConfigureAwait(false);
            }

            return false;
        }

        /// <summary>Whether the renderer has rendered and presented every change. On the UI thread.</summary>
        internal static bool IsIdle() => global::WpfNt.Platform.Windowing.RenderStatus.IsIdle;
    }
}
