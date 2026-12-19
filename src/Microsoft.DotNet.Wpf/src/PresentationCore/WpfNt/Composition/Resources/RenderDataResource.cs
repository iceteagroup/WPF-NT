// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// The drawing instructions of a visual (what <c>DrawingContext</c> recorded): a sequence of records,
    /// each a <c>RenderData.RecordHeader</c> followed by a <c>MILCMD_DRAW_*</c>/<c>MILCMD_PUSH_*</c> struct whose
    /// resource references are handles on this resource's channel.
    /// </summary>
    internal sealed class RenderDataResource : ServerResource
    {
        internal RenderDataResource(Channel channel)
            : base(channel)
        {
        }

        internal byte[] Instructions { get; private set; } = Array.Empty<byte>();

        /// <summary>Gets the number of times the instructions were replaced.</summary>
        internal int Version { get; private set; }

        /// <summary>Cached conservative bounds of the instructions in the visual's space (culling), and what they were computed for.</summary>
        internal System.Windows.Rect CullBounds { get; set; }
        internal long CullEpoch { get; set; } = -1;
        internal int CullVersion { get; set; } = -1;

        /// <summary>The instructions drawn at the last render when they were replaced since (null otherwise), and their cached conservative bounds (empty if unknown).</summary>
        internal byte[] PreviousInstructions { get; set; }
        internal System.Windows.Rect PreviousBounds { get; set; }

        /// <summary>Cached: whether the instructions draw exactly the same pixels moved by whole pixels (scrolling), and what for.</summary>
        internal bool IsTranslationExact { get; set; }

        internal int ExactVersion { get; set; } = -1;
        internal long ExactEpoch { get; set; } = -1;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command != MILCMD.MilCmdRenderData)
            {
                return;
            }

            var cmd = (DUCE.MILCMD_RENDERDATA*)data;
            int header = sizeof(DUCE.MILCMD_RENDERDATA);
            int length = checked((int)cmd->cbData);
            if (header + length > size)
            {
                throw new InvalidOperationException("WPF NT: malformed render data command.");
            }

            // The instructions of the last render, for dirty regions (the first replacement since it).
            if (PreviousInstructions is null && Version > 0)
            {
                PreviousInstructions = Instructions;
                PreviousBounds = CullVersion == Version ? CullBounds : System.Windows.Rect.Empty;
            }

            Instructions = new ReadOnlySpan<byte>(data + header, length).ToArray();
            Version++;
            Bind();
        }

        protected override void OnDeleted() => Unbind();

        // What the records' handles name when the render data arrives, held (a reference each) until it is replaced or
        // deleted, as milcore's render data holds its resources: the UI thread releases the resources of a visual's old
        // content when it closes the new one (UIElement.RenderClose, in a layout pass) and sends the new content with
        // the next render; a commit in between (MediaContext.CommitChannel when the last frame is presented) deletes a
        // brush that only that content used (a DataGrid's rows, each with the shared window brush, arranged again by a
        // VirtualizingStackPanel outside a render) while the old content is still drawn. Without the binding the rows
        // were drawn without their background for a frame.
        private uint[] _boundHandles;
        private ServerResource[] _boundResources;
        private long _boundAt;

        /// <summary>
        /// Gets what <paramref name="handle"/>, a handle of this render data's records, named when the render data
        /// arrived, when it was deleted or bound again since; otherwise false (the channel's table is current).
        /// </summary>
        internal bool TryGetBinding(uint handle, out ServerResource resource)
        {
            resource = null;
            uint[] handles = _boundHandles;
            if (handles is null || Channel.UnboundCount == _boundAt)
            {
                return false;
            }

            int index = Array.BinarySearch(handles, handle);
            if (index < 0)
            {
                return false;
            }

            resource = _boundResources[index];
            return true;
        }

        [ThreadStatic]
        private static System.Collections.Generic.List<(uint Handle, ServerResource Resource)> s_binding;

        private unsafe void Bind()
        {
            System.Collections.Generic.List<(uint Handle, ServerResource Resource)> found = s_binding ??= new();
            found.Clear();
            byte[] instructions = Instructions;
            fixed (byte* start = instructions)
            {
                int offset = 0;
                while (offset + sizeof(System.Windows.Media.RenderData.RecordHeader) <= instructions.Length)
                {
                    var header = (System.Windows.Media.RenderData.RecordHeader*)(start + offset);
                    int size = Math.Min(Math.Max(header->Size, sizeof(System.Windows.Media.RenderData.RecordHeader)), instructions.Length - offset);
                    byte* record = start + offset + sizeof(System.Windows.Media.RenderData.RecordHeader);
                    int length = size - sizeof(System.Windows.Media.RenderData.RecordHeader);
                    if (RenderDataDiff.HandleOffsets(header->Id) is { } offsets)
                    {
                        foreach (int at in offsets)
                        {
                            if (at + 4 <= length)
                            {
                                Add(found, *(uint*)(record + at));
                            }
                        }
                    }
                    else
                    {
                        // Handles at places not listed: every word that names a resource now (a word that is not a
                        // handle is never looked up as one).
                        for (int at = 0; at + 4 <= length; at += 4)
                        {
                            Add(found, *(uint*)(record + at));
                        }
                    }

                    offset += size;
                }
            }

            uint[] oldHandles = _boundHandles;
            ServerResource[] oldResources = _boundResources;
            if (found.Count == 0)
            {
                _boundHandles = null;
                _boundResources = null;
            }
            else
            {
                found.Sort(static (a, b) => a.Handle.CompareTo(b.Handle));
                int unique = 0;
                for (int i = 0; i < found.Count; i++)
                {
                    if (unique == 0 || found[unique - 1].Handle != found[i].Handle)
                    {
                        found[unique++] = found[i];
                    }
                }

                var handles = new uint[unique];
                var resources = new ServerResource[unique];
                for (int i = 0; i < unique; i++)
                {
                    handles[i] = found[i].Handle;
                    resources[i] = found[i].Resource;
                    resources[i].AddReference();
                }

                _boundHandles = handles;
                _boundResources = resources;
            }

            _boundAt = Channel.UnboundCount;
            found.Clear();
            Release(oldResources);

            void Add(System.Collections.Generic.List<(uint Handle, ServerResource Resource)> list, uint handle)
            {
                // Render data draws resources, never visuals or targets (a word that only looks like their handle).
                if (handle != 0 && Channel.GetBound(handle) is { } resource && resource != this && resource is not (VisualResource or RenderDataResource or RenderTargetResource))
                {
                    list.Add((handle, resource));
                }
            }
        }

        private void Unbind()
        {
            ServerResource[] resources = _boundResources;
            _boundHandles = null;
            _boundResources = null;
            Release(resources);
        }

        private static void Release(ServerResource[] resources)
        {
            if (resources is not null)
            {
                foreach (ServerResource resource in resources)
                {
                    resource.ReleaseReference();
                }
            }
        }
    }
}
