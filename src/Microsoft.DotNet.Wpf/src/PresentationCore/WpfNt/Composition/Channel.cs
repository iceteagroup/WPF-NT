// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media.Composition;
using MS.Internal.Interop;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A composition channel (milcore's <c>CMilChannel</c>): the UI-thread side allocates resource handles and batches
    /// commands; the partition side owns the resources those handles name and applies the batches.
    /// </summary>
    internal sealed class Channel : NativeObject
    {
        private readonly object _lock = new();

        // Client side: handle table and batches (UI thread).
        private readonly Dictionary<uint, ClientHandle> _clientHandles = new();
        private readonly Stack<uint> _freeHandles = new();
        private uint _nextHandle = 1;
        private CommandBatch _current = new();
        private List<CommandBatch> _closed = new();

        // Partition side: the resources (partition thread).
        private readonly Dictionary<uint, ServerResource> _resources = new();

        // Back channel.
        private readonly ConcurrentQueue<DUCE.MilMessage.Message> _messages = new();
        private IntPtr _notificationWindow;
        private WindowMessage _notificationMessage;

        internal Channel(Connection connection)
        {
            Connection = connection;
        }

        internal Connection Connection { get; }

        internal Partition Partition => Connection.Partition;

        /// <summary>Called (on the partition thread) when a back-channel message is posted, if set.</summary>
        internal Action NotificationCallback { get; set; }

        internal bool IsRegisteredForNotifications { get; set; }

        // ---------------------------------------------------------------------------------------------------------
        // Client side
        // ---------------------------------------------------------------------------------------------------------

        internal unsafe int CreateOrAddRef(DUCE.ResourceType type, ref DUCE.ResourceHandle handle)
        {
            lock (_lock)
            {
                uint value = (uint)handle;
                if (value != 0)
                {
                    if (!_clientHandles.TryGetValue(value, out ClientHandle entry))
                    {
                        return HResult.InvalidArgument;
                    }

                    entry.RefCount++;
                    _clientHandles[value] = entry;
                    return HResult.Ok;
                }

                value = _freeHandles.Count > 0 ? _freeHandles.Pop() : _nextHandle++;
                _clientHandles[value] = new ClientHandle(type, 1);
                handle = new DUCE.ResourceHandle(value);

                ChannelResourceCommand command = new() { Type = MILCMD.MilCmdChannelCreateResource, Handle = value, ResourceType = type };
                _current.Add((byte*)&command, sizeof(ChannelResourceCommand));
                return HResult.Ok;
            }
        }

        internal unsafe int Release(DUCE.ResourceHandle handle, out bool deleted)
        {
            lock (_lock)
            {
                uint value = (uint)handle;
                deleted = false;
                if (!_clientHandles.TryGetValue(value, out ClientHandle entry))
                {
                    return HResult.InvalidArgument;
                }

                if (--entry.RefCount > 0)
                {
                    _clientHandles[value] = entry;
                    return HResult.Ok;
                }

                _clientHandles.Remove(value);
                _freeHandles.Push(value);
                deleted = true;

                ChannelResourceCommand command = new() { Type = MILCMD.MilCmdChannelDeleteResource, Handle = value, ResourceType = entry.Type };
                _current.Add((byte*)&command, sizeof(ChannelResourceCommand));
                return HResult.Ok;
            }
        }

        internal int GetRefCount(DUCE.ResourceHandle handle, out uint refCount)
        {
            lock (_lock)
            {
                refCount = _clientHandles.TryGetValue((uint)handle, out ClientHandle entry) ? (uint)entry.RefCount : 0;
                return HResult.Ok;
            }
        }

        /// <summary>Makes <paramref name="duplicate"/> (a new handle on this channel) name the resource <paramref name="original"/> of <paramref name="source"/>.</summary>
        internal unsafe int Duplicate(Channel source, DUCE.ResourceHandle original, ref DUCE.ResourceHandle duplicate)
        {
            DUCE.ResourceType type;
            lock (source._lock)
            {
                if (!source._clientHandles.TryGetValue((uint)original, out ClientHandle entry))
                {
                    return HResult.InvalidArgument;
                }

                type = entry.Type;
            }

            lock (_lock)
            {
                uint value = _freeHandles.Count > 0 ? _freeHandles.Pop() : _nextHandle++;
                _clientHandles[value] = new ClientHandle(type, 1);
                duplicate = new DUCE.ResourceHandle(value);

                DuplicateHandleCommand command = new()
                {
                    Type = MILCMD.MilCmdChannelDuplicateHandle,
                    Handle = value,
                    SourceChannel = source.Pointer,
                    SourceHandle = (uint)original,
                };
                _current.Add((byte*)&command, sizeof(DuplicateHandleCommand));
                return HResult.Ok;
            }
        }

        internal unsafe int SendCommand(byte* data, uint size, bool separateBatch)
        {
            lock (_lock)
            {
                if (separateBatch)
                {
                    CloseBatchLocked();
                }

                _current.Add(data, checked((int)size));

                if (separateBatch)
                {
                    CloseBatchLocked();
                }

                return HResult.Ok;
            }
        }

        internal unsafe int BeginCommand(byte* data, uint size, uint extra)
        {
            lock (_lock)
            {
                _current.Begin(data, checked((int)size));
                return HResult.Ok;
            }
        }

        internal unsafe int AppendCommandData(byte* data, uint size)
        {
            lock (_lock)
            {
                _current.Append(data, checked((int)size));
                return HResult.Ok;
            }
        }

        internal int EndCommand()
        {
            lock (_lock)
            {
                _current.End();
                return HResult.Ok;
            }
        }

        internal int CloseBatch()
        {
            lock (_lock)
            {
                CloseBatchLocked();
                return HResult.Ok;
            }
        }

        internal int Commit()
        {
            List<CommandBatch> batches;
            lock (_lock)
            {
                if (_closed.Count == 0)
                {
                    return HResult.Ok;
                }

                batches = _closed;
                _closed = new List<CommandBatch>();
            }

            // What the UI thread knows of the frame these batches make, for the surfaces that present it
            // (global::WpfNt.Platform.Windowing.CompositionFrames: the remote backend's scroll regions).
            Partition.Submit(this, batches, global::WpfNt.Platform.Windowing.CompositionFrames.Capture());
            return HResult.Ok;
        }

        private void CloseBatchLocked()
        {
            if (_current.IsEmpty)
            {
                return;
            }

            if (_current.HasOpenCommand)
            {
                throw new InvalidOperationException("WPF NT: cannot close a batch with an open command.");
            }

            _closed.Add(_current);
            _current = new CommandBatch();
        }

        // ---------------------------------------------------------------------------------------------------------
        // Back channel
        // ---------------------------------------------------------------------------------------------------------

        internal void SetNotificationWindow(IntPtr hwnd, WindowMessage message)
        {
            _notificationWindow = hwnd;
            _notificationMessage = message;
        }

        /// <summary>Posts a message to the UI thread (partition thread).</summary>
        internal void PostMessage(in DUCE.MilMessage.Message message)
        {
            _messages.Enqueue(message);

            Action callback = NotificationCallback;
            if (callback is not null)
            {
                callback();
            }
            else if (_notificationWindow != IntPtr.Zero && OperatingSystem.IsWindows())
            {
                PostMessageW(_notificationWindow, (int)_notificationMessage, IntPtr.Zero, IntPtr.Zero);
            }
        }

        internal bool TryGetMessage(out DUCE.MilMessage.Message message) => _messages.TryDequeue(out message);

        internal bool HasMessages => !_messages.IsEmpty;

        // ---------------------------------------------------------------------------------------------------------
        // Partition side
        // ---------------------------------------------------------------------------------------------------------

        internal void CreateResource(uint handle, DUCE.ResourceType type)
        {
            RememberBinding(handle);
            if (_resources.ContainsKey(handle))
            {
                _unbound++;
            }

            _resources[handle] = ServerResource.Create(type, this);
        }

        internal void DeleteResource(uint handle)
        {
            RememberBinding(handle);
            if (_resources.Remove(handle, out ServerResource resource))
            {
                _unbound++;
                resource.ReleaseReference();
            }
        }

        internal void DuplicateResource(uint handle, Channel source, uint sourceHandle)
        {
            ServerResource resource = source.GetResource(sourceHandle);
            if (resource is not null)
            {
                RememberBinding(handle);
                if (_resources.ContainsKey(handle))
                {
                    _unbound++;
                }

                resource.AddReference();
                _resources[handle] = resource;
            }
        }

        /// <summary>
        /// Counts the handles deleted or bound again on this channel (partition thread): while it is unchanged, every
        /// handle still names what it named when render data arrived (<see cref="RenderDataResource"/>'s bindings).
        /// </summary>
        internal long UnboundCount => _unbound;

        private long _unbound;

        /// <summary>Gets the resource a handle names now, without recording a user (partition thread).</summary>
        internal ServerResource GetBound(uint handle) => handle != 0 && _resources.TryGetValue(handle, out ServerResource found) ? found : null;

        /// <summary>
        /// What the handles created, deleted or rebound since the last render named then (null: nothing), so that the
        /// render data of the last frame can still be read (dirty regions compare it with the new one, <see cref="RenderDataDiff"/>).
        /// Partition thread.
        /// </summary>
        private readonly Dictionary<uint, ServerResource> _previousBindings = new();

        private void RememberBinding(uint handle)
        {
            if (!_previousBindings.ContainsKey(handle))
            {
                _previousBindings[handle] = _resources.TryGetValue(handle, out ServerResource current) ? current : null;
                PartitionOfBindings?.NoteRebound(this);
            }
        }

        /// <summary>The partition that clears <see cref="_previousBindings"/> after it renders.</summary>
        internal Partition PartitionOfBindings { get; set; }

        /// <summary>Gets whether a handle was created, deleted or rebound since the last render.</summary>
        internal bool WasRebound(uint handle) => _previousBindings.Count > 0 && _previousBindings.ContainsKey(handle);

        /// <summary>Gets whether any handle was rebound since the last render.</summary>
        internal bool HasRebound => _previousBindings.Count > 0;

        /// <summary>Forgets the bindings of the last render (after a render).</summary>
        internal void ClearPreviousBindings() => _previousBindings.Clear();

        /// <summary>While set on this thread, <see cref="GetResource(uint)"/> resolves handles as they were at the last render.</summary>
        [ThreadStatic]
        internal static bool s_resolvePrevious;

        /// <summary>Gets the resource a handle names on this channel, or <see langword="null"/>.</summary>
        internal ServerResource GetResource(uint handle)
        {
            ServerResource resource;
            if (s_resolvePrevious && _previousBindings.Count > 0 && _previousBindings.TryGetValue(handle, out ServerResource previous))
            {
                resource = previous;
            }
            else if (!s_resolvePrevious && s_reading is { } reading && reading.Channel == this && reading.TryGetBinding(handle, out ServerResource bound))
            {
                // A handle of the render data being read that was deleted or bound again after the render data arrived:
                // what it named then (milcore's render data holds references to the resources it draws, so the UI
                // thread may release them before it sends the render data that replaces it, as a layout pass outside
                // a render does).
                resource = bound;
            }
            else
            {
                resource = handle != 0 && _resources.TryGetValue(handle, out ServerResource found) ? found : null;
            }

            if (resource is not null && s_user is { } user)
            {
                resource.AddUser(user);
            }

            return resource;
        }

        /// <summary>The render data whose records are being read on this thread, or null (<see cref="Reading"/>).</summary>
        [ThreadStatic]
        private static RenderDataResource s_reading;

        /// <summary>
        /// Until the returned scope is disposed, the handles looked up on this thread are resolved as they were when
        /// <paramref name="renderData"/> arrived (<see cref="RenderDataResource.TryGetBinding"/>): for reading its
        /// records. <see langword="null"/> suspends it (a resource resolving its own handles).
        /// </summary>
        internal static ReadingScope Reading(RenderDataResource renderData)
        {
            RenderDataResource previous = s_reading;
            s_reading = renderData;
            return new ReadingScope(previous);
        }

        internal readonly struct ReadingScope : IDisposable
        {
            private readonly RenderDataResource _previous;

            internal ReadingScope(RenderDataResource previous) => _previous = previous;

            public void Dispose() => s_reading = _previous;
        }

        /// <summary>
        /// The visual being drawn into a window on this thread, or null: resources looked up meanwhile record it as a
        /// user (<see cref="ServerResource.GetUsers"/>, dirty regions).
        /// </summary>
        [ThreadStatic]
        private static VisualResource s_user;

        /// <summary>Sets the visual resources looked up are recorded for; returns the previous one.</summary>
        internal static VisualResource SetUser(VisualResource visual)
        {
            VisualResource previous = s_user;
            s_user = visual;
            return previous;
        }

        internal T GetResource<T>(uint handle) where T : ServerResource => GetResource(handle) as T;

        internal T GetResource<T>(DUCE.ResourceHandle handle) where T : ServerResource => GetResource((uint)handle) as T;

        protected override void OnFinalRelease()
        {
            lock (_lock)
            {
                foreach (CommandBatch batch in _closed)
                {
                    batch.Return();
                }

                _closed.Clear();
                _current.Return();
            }
        }

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        private static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private struct ClientHandle
        {
            public DUCE.ResourceType Type;
            public int RefCount;

            public ClientHandle(DUCE.ResourceType type, int refCount)
            {
                Type = type;
                RefCount = refCount;
            }
        }
    }

    /// <summary>Internal create/delete command (the channel writes it; it never comes from PresentationCore).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct ChannelResourceCommand
    {
        public MILCMD Type;
        public uint Handle;
        public DUCE.ResourceType ResourceType;
    }

    /// <summary>Internal duplicate-handle command.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct DuplicateHandleCommand
    {
        public MILCMD Type;
        public uint Handle;
        public IntPtr SourceChannel;
        public uint SourceHandle;
    }
}
