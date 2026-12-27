// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Applies command batches and renders the targets (milcore's partition). A threaded partition runs on its own
    /// composition thread; a same-thread partition does its work when the caller presents (synchronous channels,
    /// used by <c>RenderTargetBitmap</c>). Where threads cannot be started (a web page, docs/WASM.md) the
    /// asynchronous partition is "pumped": it does its work from a callback posted to the dispatcher that submitted it.
    /// </summary>
    internal sealed class Partition
    {
        private readonly object _lock = new();
        private readonly Queue<WorkItem> _work = new();
        private readonly HashSet<RenderTargetResource> _targets = new();
        private readonly HashSet<Channel> _presentNotifications = new();
        private readonly Thread _thread;
        private bool _shutdown;
        private bool _dirty;

        /// <summary>Resources changed since the last render (dirty regions), not counting those created meanwhile.</summary>
        private readonly HashSet<ServerResource> _changed = new();
        private readonly HashSet<ServerResource> _created = new();

        /// <summary>Whether the next render redraws the targets whole (the first, or a render request naming no resource).</summary>
        private bool _redrawAll = true;
        private bool _processing;
        private int _renderRequested;

        /// <summary>
        /// Gets whether the asynchronous partition runs without a thread of its own: in a web page (one thread), or
        /// with the <c>WpfNt.Composition.SingleThread</c> AppContext switch or <c>WPFNT_SINGLE_THREAD=1</c> (tests).
        /// </summary>
        internal static bool SingleThreaded { get; } = OperatingSystem.IsBrowser() || OperatingSystem.IsWasi()
            || (AppContext.TryGetSwitch("WpfNt.Composition.SingleThread", out bool single) && single)
            || Environment.GetEnvironmentVariable("WPFNT_SINGLE_THREAD") == "1";

        /// <summary>The dispatcher a pumped partition posts its work to (the one that created it), or null.</summary>
        private System.Windows.Threading.Dispatcher _pumpDispatcher;
        private readonly bool _pumped;
        private int _pumpPosted;

        private Partition(bool threaded)
        {
            if (threaded && SingleThreaded)
            {
                _pumped = true;
                return;
            }

            if (threaded)
            {
                _thread = new Thread(ThreadMain)
                {
                    Name = "WPF NT Composition",
                    IsBackground = true,
                };
                _thread.Start();
            }
        }

        internal static Partition CreateThreaded() => new(threaded: true);

        internal static Partition CreateSameThread() => new(threaded: false);

        internal bool IsThreaded => _thread is not null;

        // A pumped partition: the work queued is applied and rendered from the dispatcher, right after the callback
        // that queued it (Send priority), on the thread that draws everything in a page anyway.
        private void RequestPump()
        {
            if (!_pumped)
            {
                return;
            }

            // The dispatcher of the thread that submits (the UI thread; the partition may be created elsewhere).
            _pumpDispatcher ??= System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread);
            if (_pumpDispatcher is null || Interlocked.Exchange(ref _pumpPosted, 1) != 0)
            {
                return;
            }

            _pumpDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(Pump));
        }

        private void Pump()
        {
            Volatile.Write(ref _pumpPosted, 0);
            if (_shutdown)
            {
                return;
            }

            lock (_lock)
            {
                _processing = true;
            }

            _deferPresented = true;
            try
            {
                ProcessAndRender();
            }
            finally
            {
                _deferPresented = false;
                lock (_lock)
                {
                    _processing = false;
                }
            }
        }

        /// <summary>Gets whether everything submitted so far has been applied and rendered.</summary>
        internal bool IsIdle
        {
            get
            {
                lock (_lock)
                {
                    return _work.Count == 0 && !_processing;
                }
            }
        }

        /// <summary>Queues committed batches of a channel.</summary>
        internal void Submit(Channel channel, List<CommandBatch> batches, object state = null)
        {
            lock (_lock)
            {
                for (int i = 0; i < batches.Count; i++)
                {
                    // The state the UI thread captured at the commit goes with its last batch
                    // (global::WpfNt.Platform.Windowing.CompositionFrames).
                    _work.Enqueue(new WorkItem(channel, batches[i], null, i == batches.Count - 1 ? state : null));
                }

                Monitor.PulseAll(_lock);
            }

            RequestPump();

            // The startup trace: the UI thread's first frame (render data after the first window's layout) is committed.
            if (_thread is not null && !global::WpfNt.Platform.Diagnostics.StartupTrace.IsComplete && global::WpfNt.Platform.Diagnostics.StartupTrace.HasMark("layout"))
            {
                global::WpfNt.Platform.Diagnostics.StartupTrace.Mark("render");
            }
        }

        /// <summary>Waits until everything submitted so far has been applied and rendered.</summary>
        internal void Flush()
        {
            if (!IsThreaded)
            {
                ProcessAndRender();
                return;
            }

            using var done = new ManualResetEventSlim();
            lock (_lock)
            {
                _work.Enqueue(new WorkItem(null, null, done, null));
                Monitor.PulseAll(_lock);
            }

            done.Wait();
        }

        /// <summary>Applies the pending work and renders, on the calling thread (same-thread partitions).</summary>
        internal void Present()
        {
            if (IsThreaded)
            {
                Flush();
                return;
            }

            ProcessAndRender();
        }

        internal void Shutdown()
        {
            lock (_lock)
            {
                _shutdown = true;
                Monitor.PulseAll(_lock);
            }
        }

        internal void AddTarget(RenderTargetResource target)
        {
            _targets.Add(target);
            _dirty = true;
        }

        internal void RemoveTarget(RenderTargetResource target) => _targets.Remove(target);

        internal void Invalidate() => _dirty = true;

        /// <summary>
        /// Asks for a render although no command changed anything (a media player's new video frame): the visuals that
        /// draw <paramref name="source"/> are redrawn, or the targets whole without one. Any thread; requests made
        /// before the render are coalesced. A same-thread partition renders when its caller presents.
        /// </summary>
        internal void RequestRender(ServerResource source = null)
        {
            lock (_requested)
            {
                if (source is null)
                {
                    _requestedAll = true;
                }
                else
                {
                    _requested.Add(source);
                }
            }

            if (Interlocked.Exchange(ref _renderRequested, 1) != 0)
            {
                return;
            }

            lock (_lock)
            {
                _work.Enqueue(default);
                Monitor.PulseAll(_lock);
            }

            RequestPump();
        }

        /// <summary>The resources render requests named since the last render, and whether one named none.</summary>
        private readonly HashSet<ServerResource> _requested = new();
        private bool _requestedAll;

        private void ThreadMain()
        {
            while (true)
            {
                bool idle = false;
                lock (_lock)
                {
                    while (_work.Count == 0 && !_shutdown)
                    {
                        if (_idleDue != 0)
                        {
                            // Nothing to apply: paint ahead (scroll layers) when the target says it is due.
                            long wait = (_idleDue - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency;
                            if (wait <= 0)
                            {
                                idle = true;
                                break;
                            }

                            Monitor.Wait(_lock, (int)Math.Min(wait + 1, 1000));
                            continue;
                        }

                        if (_layers)
                        {
                            // Scroll layers are released some time after their last scroll.
                            Monitor.Wait(_lock, 1000);
                            if (_work.Count == 0 && !_shutdown)
                            {
                                idle = true;
                                break;
                            }

                            continue;
                        }

                        Monitor.Wait(_lock);
                    }

                    if (_shutdown)
                    {
                        return;
                    }

                    _processing = !idle;
                }

                if (idle)
                {
                    try
                    {
                        PaintIdle();
                    }
                    catch (Exception e)
                    {
                        Debug.Fail("WPF NT composition (idle): " + e);
                        Trace.WriteLine("WPF NT composition error (idle): " + e);
                        _idleDue = 0;
                    }

                    continue;
                }

                try
                {
                    ProcessAndRender();
                }
                catch (Exception e)
                {
                    // A failing partition must not take the process down silently; report and keep serving.
                    Debug.Fail("WPF NT composition: " + e);
                    Trace.WriteLine("WPF NT composition error: " + e);
                }
                finally
                {
                    lock (_lock)
                    {
                        _processing = false;
                    }
                }
            }
        }

        /// <summary>When a target has work to do while nothing else is pending (Stopwatch timestamp), or 0 (composition thread).</summary>
        private long _idleDue;

        /// <summary>Whether a target keeps a scroll layer (composition thread).</summary>
        private bool _layers;

        /// <summary>The time one idle step may take before pending work is looked at again.</summary>
        private static readonly long s_idleBudget = Stopwatch.Frequency * 2 / 1000;

        // One step of idle work: a band of a scroll layer of one window.
        private void PaintIdle()
        {
            long now = Stopwatch.GetTimestamp();
            bool painted = false;
            foreach (RenderTargetResource target in _targets)
            {
                if (target is WindowRenderTargetResource window)
                {
                    window.ReleaseExpired();
                    if (!painted && window.IdleWorkDue is long due && due != 0 && due <= now)
                    {
                        window.PaintIdle(s_idleBudget);
                        painted = true;
                    }
                }
            }

            UpdateIdleWork();
        }

        private void UpdateIdleWork()
        {
            long due = 0;
            bool layers = false;
            foreach (RenderTargetResource target in _targets)
            {
                if (target is WindowRenderTargetResource window)
                {
                    long windowDue = window.IdleWorkDue;
                    if (windowDue != 0 && (due == 0 || windowDue < due))
                    {
                        due = windowDue;
                    }

                    layers |= window.HasLayer;
                }
            }

            _idleDue = IsThreaded ? due : 0;
            _layers = layers && IsThreaded;
        }

        private void ProcessAndRender()
        {
            var flushes = new List<ManualResetEventSlim>();
            while (true)
            {
                WorkItem item;
                lock (_lock)
                {
                    if (_work.Count == 0)
                    {
                        break;
                    }

                    item = _work.Dequeue();
                }

                if (item.Flush is not null)
                {
                    flushes.Add(item.Flush);
                    continue;
                }

                if (item.Batch is null)
                {
                    // A render request (RequestRender).
                    Volatile.Write(ref _renderRequested, 0);
                    _dirty = true;
                    lock (_requested)
                    {
                        _redrawAll |= _requestedAll;
                        _requestedAll = false;
                        _changed.UnionWith(_requested);
                        _requested.Clear();
                    }

                    continue;
                }

                Apply(item.Channel, item.Batch);
                item.Batch.Return();
                global::WpfNt.Platform.Windowing.CompositionFrames.Applied(item.State);
            }

            if (_dirty)
            {
                _dirty = false;
                try
                {
                    foreach (RenderTargetResource target in _targets)
                    {
                        target.Render(_changed, _redrawAll);
                    }
                }
                finally
                {
                    ClearVisualChanges(_changed);
                    ClearVisualChanges(_created);
                    foreach (Channel rebound in _rebound)
                    {
                        rebound.ClearPreviousBindings();
                    }

                    _rebound.Clear();
                    _changed.Clear();
                    _created.Clear();
                    _redrawAll = false;
                }

                UpdateIdleWork();
            }

            if (_deferPresented && _presentNotifications.Count > 0)
            {
                // A pumped partition renders on the dispatcher thread: telling the media context at once that the
                // frame is presented would start the next animation frame right away, and with frames that take
                // longer than the media context's delay between them (10 ms) nothing below input priority would
                // ever run. The notification waits until the dispatcher has nothing above idle priority left, so
                // animations take the time that is free. A flush (a caller waiting for it) delivers it at once.
                _deferredNotifications.UnionWith(_presentNotifications);
                _presentNotifications.Clear();
                if (!_deferredPosted)
                {
                    _deferredPosted = true;
                    _pumpDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(DeliverDeferredNotifications));
                }
            }
            else
            {
                _presentNotifications.UnionWith(_deferredNotifications);
                _deferredNotifications.Clear();
                NotifyPresented(_presentNotifications);
                _presentNotifications.Clear();
            }

            foreach (ManualResetEventSlim flush in flushes)
            {
                flush.Set();
            }
        }

        /// <summary>Whether the render in progress is a pump's (its present notifications are deferred).</summary>
        private bool _deferPresented;
        private bool _deferredPosted;
        private readonly HashSet<Channel> _deferredNotifications = new();

        private void DeliverDeferredNotifications()
        {
            _deferredPosted = false;
            if (_deferredNotifications.Count > 0)
            {
                var channels = new List<Channel>(_deferredNotifications);
                _deferredNotifications.Clear();
                NotifyPresented(channels);
            }
        }

        private static void NotifyPresented(IEnumerable<Channel> channels)
        {
            foreach (Channel channel in channels)
            {
                var message = new DUCE.MilMessage.Message { Type = DUCE.MilMessage.Type.Presented };
                message.Presented.PresentationResults = MIL_PRESENTATION_RESULTS.MIL_PRESENTATION_VSYNC_UNSUPPORTED;
                message.Presented.RefreshRate = 60;
                message.Presented.PresentationTime = Stopwatch.GetTimestamp();
                channel.PostMessage(message);
            }
        }

        private static void ClearVisualChanges(HashSet<ServerResource> resources)
        {
            foreach (ServerResource resource in resources)
            {
                if (resource is VisualResource visual)
                {
                    visual.ClearChanges();
                }
                else if (resource is RenderDataResource renderData)
                {
                    renderData.PreviousInstructions = null;
                }
            }
        }

        /// <summary>The channels whose handles were rebound since the last render (<see cref="Channel.WasRebound"/>).</summary>
        private readonly HashSet<Channel> _rebound = new();

        internal void NoteRebound(Channel channel) => _rebound.Add(channel);

        private unsafe void Apply(Channel channel, CommandBatch batch)
        {
            batch.ForEach((command, size) =>
            {
                MILCMD type = *(MILCMD*)command;
                switch (type)
                {
                    case MILCMD.MilCmdChannelCreateResource:
                    {
                        var create = (ChannelResourceCommand*)command;
                        channel.PartitionOfBindings = this;
                        channel.CreateResource(create->Handle, create->ResourceType);
                        if (channel.GetResource(create->Handle) is { } created)
                        {
                            // A resource created since the last render was drawn by no visual yet: its first values
                            // change nothing on screen (the visuals that start using it change themselves).
                            _created.Add(created);
                        }

                        break;
                    }

                    case MILCMD.MilCmdChannelDeleteResource:
                        channel.PartitionOfBindings = this;
                        channel.DeleteResource(((ChannelResourceCommand*)command)->Handle);

                        // The handle may be reused for another resource: cached bounds that resolved it are stale.
                        Interlocked.Increment(ref ServerResource.s_contentEpoch);
                        break;

                    case MILCMD.MilCmdChannelDuplicateHandle:
                    {
                        var duplicate = (DuplicateHandleCommand*)command;
                        var source = (Channel)Interop.NativeObject.FromPointer(duplicate->SourceChannel);
                        channel.DuplicateResource(duplicate->Handle, source, duplicate->SourceHandle);
                        break;
                    }

                    case MILCMD.MilCmdPartitionRegisterForNotifications:
                        channel.IsRegisteredForNotifications = ((DUCE.MILCMD_PARTITION_REGISTERFORNOTIFICATIONS*)command)->Enable != 0;
                        break;

                    case MILCMD.MilCmdPartitionNotifyPresent:
                        _presentNotifications.Add(channel);
                        _dirty = true;
                        break;

                    case MILCMD.MilCmdPartitionSetVBlankSyncMode:
                        if (((DUCE.MILCMD_PARTITION_SETVBLANKSYNCMODE*)command)->Enable != 0)
                        {
                            // Interlocked presentation (milcore's CComposition::SetVBlankSyncMode): the UI thread commits
                            // one frame and waits for its Presented notification before the next, so it never produces
                            // frames faster than this partition renders them.
                            var status = new DUCE.MilMessage.Message { Type = DUCE.MilMessage.Type.SyncModeStatus };
                            status.SyncModeStatus.Enabled = 0;
                            channel.PostMessage(status);
                        }

                        break;

                    case MILCMD.MilCmdChannelRequestTier:
                    case MILCMD.MilCmdTransportSyncFlush:
                    case MILCMD.MilCmdPartitionNotifyPolicyChangeForNonInteractiveMode:
                        break;

                    default:
                    {
                        uint handle = *(uint*)(command + 4);
                        ServerResource resource = channel.GetResource(handle);
                        if (resource is not null)
                        {
                            resource.ProcessFrom(channel, this, type, command, size);
                            _dirty = true;
                            if (!_created.Contains(resource))
                            {
                                _changed.Add(resource);
                            }

                            if (resource is not (VisualResource or RenderDataResource or GlyphRunResource))
                            {
                                Interlocked.Increment(ref ServerResource.s_contentEpoch);
                            }
                        }
                        else if (type == MILCMD.MilCmdHwndTargetCreate)
                        {
                            // The window closed before this command was committed, and its target went with the out-of-band
                            // channel. Nothing takes over the reference that the command carries (PlatformWindowTarget).
                            Interop.NativeObject.FromPointer<PlatformSurfaceReference>((IntPtr)(long)((DUCE.MILCMD_HWNDTARGET_CREATE*)command)->hwnd).Release();
                        }

                        break;
                    }
                }
            });
        }

        private readonly record struct WorkItem(Channel Channel, CommandBatch Batch, ManualResetEventSlim Flush, object State);
    }
}
