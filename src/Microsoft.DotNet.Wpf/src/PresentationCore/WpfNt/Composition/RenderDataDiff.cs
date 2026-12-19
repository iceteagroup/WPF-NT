// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Compares the render data a visual drew in the last frame with its new render data, record by record, and gives
    /// the bounds of the records that differ: a control that draws everything in <c>OnRender</c> (a board, a chart, a
    /// calendar) and changes one part redraws that part, not the whole control (dirty regions).
    /// </summary>
    /// <remarks>
    /// Records are equal when their bytes are equal, they are drawn under equal pushes (transforms, clips, opacity,
    /// guidelines) and none of the handles they may name was created, deleted or rebound since the last render: then they
    /// name the same resources, and a resource that changed itself makes the visual dirty on its own (it is a user of
    /// it). The records between the common start and end are matched greedily within a window (a card moved within a
    /// list of cards is a removal and an insertion). The bounds of an old record are computed with the handles as they
    /// were at the last render (<see cref="Channel.s_resolvePrevious"/>). One instance per window target.
    /// </remarks>
    internal sealed class RenderDataDiff
    {
        /// <summary>How far ahead a record is looked for when the sequences differ.</summary>
        private const int Window = 48;

        /// <summary>More differing records than this: the whole content (one rectangle would cover them anyway).</summary>
        private const int MaxChanged = 256;

        /// <summary>Why the last comparison failed (WPFNT_TRACE_SCROLL).</summary>
        internal string Reason { get; private set; }

        internal static bool TraceDetails { get; } = global::WpfNt.Platform.Diagnostics.TraceOutput.IsOn("WPFNT_TRACE_SCROLL");

        private readonly List<Entry> _old = new();
        private readonly List<Entry> _new = new();
        private readonly Stack<(ulong State, Matrix Transform, bool Unbounded)> _stack = new();

        private struct Entry
        {
            public int Offset;
            public int Length;
            public ulong Hash;
            public ulong State;
            public Matrix Transform;
            public bool Unbounded;
            public MILCMD Id;
            public bool Changed;
        }

        /// <summary>
        /// Adds the local bounds of the old records that differ to <paramref name="oldRects"/> and of the new ones to
        /// <paramref name="newRects"/>; false when the difference cannot be bounded (an effect pushed, too many changes):
        /// then the whole content redraws.
        /// </summary>
        internal unsafe bool Compare(byte[] oldInstructions, Channel oldChannel, byte[] newInstructions, Channel newChannel, List<Rect> oldRects, List<Rect> newRects)
        {
            oldInstructions ??= Array.Empty<byte>();
            newInstructions ??= Array.Empty<byte>();
            Reason = "parse";
            if (!Parse(oldInstructions, oldChannel, _old) || !Parse(newInstructions, newChannel, _new))
            {
                return false;
            }

            int start = 0, oldEnd = _old.Count, newEnd = _new.Count;
            while (start < oldEnd && start < newEnd && Equal(start, start, oldInstructions, oldChannel, newInstructions, newChannel))
            {
                start++;
            }

            while (oldEnd > start && newEnd > start && Equal(oldEnd - 1, newEnd - 1, oldInstructions, oldChannel, newInstructions, newChannel))
            {
                oldEnd--;
                newEnd--;
            }

            int i = start, j = start, changed = 0;
            while (i < oldEnd || j < newEnd)
            {
                if (i < oldEnd && j < newEnd && Equal(i, j, oldInstructions, oldChannel, newInstructions, newChannel))
                {
                    i++;
                    j++;
                    continue;
                }

                // A run removed from the old records, or inserted into the new ones, within the window.
                int skipOld = -1, skipNew = -1;
                for (int k = 1; k <= Window && skipOld < 0 && skipNew < 0; k++)
                {
                    if (j < newEnd && i + k < oldEnd && Equal(i + k, j, oldInstructions, oldChannel, newInstructions, newChannel))
                    {
                        skipOld = k;
                    }
                    else if (i < oldEnd && j + k < newEnd && Equal(i, j + k, oldInstructions, oldChannel, newInstructions, newChannel))
                    {
                        skipNew = k;
                    }
                }

                if (skipOld > 0)
                {
                    changed += Mark(_old, i, i + skipOld);
                    i += skipOld;
                }
                else if (skipNew > 0)
                {
                    changed += Mark(_new, j, j + skipNew);
                    j += skipNew;
                }
                else
                {
                    if (i < oldEnd)
                    {
                        changed += Mark(_old, i, ++i);
                    }

                    if (j < newEnd)
                    {
                        changed += Mark(_new, j, ++j);
                    }
                }

                if (changed > MaxChanged)
                {
                    Reason = TraceDetails ? $"changed more than {MaxChanged} of {_old.Count}/{_new.Count}" : null;
                    return false;
                }
            }

            if (TraceDetails)
            {
                var why = new System.Text.StringBuilder();
                int shown = 0;
                for (int q = 0; q < _old.Count && shown < 8; q++)
                {
                    if (_old[q].Changed && _old[q].Id != MILCMD.MilPop && !IsPush(_old[q].Id))
                    {
                        shown++;
                        why.Append($" old#{q} {_old[q].Id}");
                    }
                }

                Reason = $"changed {changed} of {_old.Count}/{_new.Count}, common {start} + {_old.Count - oldEnd}{why}";
            }

            bool resolvePrevious = Channel.s_resolvePrevious;
            VisualResource user = Channel.SetUser(null);
            try
            {
                Channel.s_resolvePrevious = true;
                if (!Bounds(_old, oldInstructions, oldChannel, oldRects))
                {
                    return false;
                }

                Channel.s_resolvePrevious = false;
                return Bounds(_new, newInstructions, newChannel, newRects);
            }
            finally
            {
                Channel.s_resolvePrevious = resolvePrevious;
                Channel.SetUser(user);
            }
        }

        private static int Mark(List<Entry> entries, int from, int to)
        {
            int count = 0;
            for (int k = from; k < to; k++)
            {
                Entry e = entries[k];
                e.Changed = true;
                entries[k] = e;
                count++;
            }

            return count;
        }

        private unsafe bool Bounds(List<Entry> entries, byte[] instructions, Channel channel, List<Rect> rects)
        {
            fixed (byte* start = instructions)
            {
                foreach (Entry e in entries)
                {
                    if (!e.Changed || IsPush(e.Id) || e.Id == MILCMD.MilPop)
                    {
                        continue;
                    }

                    if (e.Unbounded)
                    {
                        Reason = "unbounded";
                        return false;
                    }

                    Rect bounds = BoundsCalculator.ConservativeRecord(channel, e.Id, start + e.Offset + sizeof(RenderData.RecordHeader), e.Transform);
                    if (bounds == BoundsCalculator.Unbounded)
                    {
                        return false;
                    }

                    if (!bounds.IsEmpty)
                    {
                        rects.Add(bounds);
                    }
                }
            }

            return true;
        }

        private static bool IsPush(MILCMD id) => id is MILCMD.MilPushTransform or MILCMD.MilPushClip or MILCMD.MilPushOpacity or MILCMD.MilPushOpacityAnimate
            or MILCMD.MilPushOpacityMask or MILCMD.MilPushGuidelineSet or MILCMD.MilPushGuidelineY1 or MILCMD.MilPushGuidelineY2 or MILCMD.MilPushEffect;

        // The records with their pushes' state (a hash of the pushes in effect) and their transform.
        private unsafe bool Parse(byte[] instructions, Channel channel, List<Entry> entries)
        {
            entries.Clear();
            _stack.Clear();
            ulong state = 1469598103934665603UL;
            Matrix transform = Matrix.Identity;
            bool unbounded = false;
            bool resolvePrevious = Channel.s_resolvePrevious;
            Channel.s_resolvePrevious = ReferenceEquals(entries, _old);
            VisualResource user = Channel.SetUser(null);
            try
            {
                fixed (byte* start = instructions)
                {
                    int offset = 0;
                    while (offset + sizeof(RenderData.RecordHeader) <= instructions.Length)
                    {
                        var header = (RenderData.RecordHeader*)(start + offset);
                        int length = Math.Max(header->Size, sizeof(RenderData.RecordHeader));
                        if (offset + length > instructions.Length)
                        {
                            return false;
                        }

                        ulong hash = Hash(start + offset, length);
                        entries.Add(new Entry { Offset = offset, Length = length, Hash = hash, State = state, Transform = transform, Unbounded = unbounded, Id = header->Id });
                        if (IsPush(header->Id))
                        {
                            _stack.Push((state, transform, unbounded));
                            state = (state ^ PushKey(channel, header->Id, start + offset, length, ReferenceEquals(entries, _old))) * 1099511628211UL;
                            if (header->Id == MILCMD.MilPushTransform &&
                                channel.GetResource<TransformResource>(((MILCMD_PUSH_TRANSFORM*)(start + offset + sizeof(RenderData.RecordHeader)))->hTransform) is { } pushed)
                            {
                                transform = pushed.Value * transform;
                            }

                            unbounded |= header->Id == MILCMD.MilPushEffect;
                        }
                        else if (header->Id == MILCMD.MilPop && _stack.Count > 0)
                        {
                            (state, transform, unbounded) = _stack.Pop();
                        }

                        offset += length;
                    }
                }
            }
            finally
            {
                Channel.s_resolvePrevious = resolvePrevious;
                Channel.SetUser(user);
            }

            return true;
        }

        // What a push does, for the state of the records after it: its bytes, with the resources it names by value
        // (a transform made again with the same matrix pushes the same).
        private static unsafe ulong PushKey(Channel channel, MILCMD id, byte* record, int length, bool old)
        {
            int[] handles = HandleOffsets(id);
            if (handles is null)
            {
                // Handles at unknown places: a rebound one makes the old and the new pushes differ.
                return Hash(record, length) ^ (NamesRebound(channel, record, length) ? (old ? 0x5bd1e995UL : 0xc2b2ae35UL) : 0);
            }

            ulong key = 1469598103934665603UL;
            int previous = 0;
            foreach (int handle in handles)
            {
                int at = sizeof(RenderData.RecordHeader) + handle;
                if (at + 4 > length)
                {
                    break;
                }

                key = (key ^ Hash(record + previous, at - previous)) * 1099511628211UL;
                uint value = *(uint*)(record + at);
                ServerResource resource = value == 0 ? null : channel.GetResource(value);
                if (resource?.LastCommand is { } command && !NamesRebound(channel, command))
                {
                    fixed (byte* bytes = command)
                    {
                        key = (key ^ Hash(bytes, command.Length) ^ (ulong)resource.GetType().GetHashCode()) * 1099511628211UL;
                    }
                }
                else
                {
                    key = (key ^ value ^ (value != 0 && channel.WasRebound(value) ? (old ? 0x5bd1e995UL : 0xc2b2ae35UL) : 0)) * 1099511628211UL;
                }

                previous = at + 4;
            }

            return (key ^ Hash(record + previous, length - previous)) * 1099511628211UL;
        }

        private static bool NamesRebound(Channel channel, byte[] command)
        {
            if (!channel.HasRebound)
            {
                return false;
            }

            for (int k = 0; k + 4 <= command.Length; k += 4)
            {
                uint word = BitConverter.ToUInt32(command, k);
                if (word != 0 && channel.WasRebound(word))
                {
                    return true;
                }
            }

            return false;
        }

        private static unsafe ulong Hash(byte* data, int length)
        {
            ulong hash = 1469598103934665603UL;
            int words = length / 8;
            for (int k = 0; k < words; k++)
            {
                hash = (hash ^ ((ulong*)data)[k]) * 1099511628211UL;
            }

            for (int k = words * 8; k < length; k++)
            {
                hash = (hash ^ data[k]) * 1099511628211UL;
            }

            return hash;
        }

        private unsafe bool Equal(int i, int j, byte[] oldInstructions, Channel oldChannel, byte[] newInstructions, Channel newChannel)
        {
            Entry a = _old[i], b = _new[j];
            if (a.State != b.State || a.Length != b.Length || a.Id != b.Id || oldChannel != newChannel)
            {
                return false;
            }

            ReadOnlySpan<byte> x = oldInstructions.AsSpan(a.Offset, a.Length), y = newInstructions.AsSpan(b.Offset, b.Length);
            int[] handles = HandleOffsets(a.Id);
            if (a.Hash == b.Hash && x.SequenceEqual(y))
            {
                if (handles is null)
                {
                    fixed (byte* record = y)
                    {
                        return !NamesRebound(newChannel, record, y.Length);
                    }
                }
            }
            else if (handles is null)
            {
                return false;
            }

            // Equal apart from the handles, and the handles name resources that draw the same (a glyph run made again for
            // the same text, a brush of the same color).
            int previous = 0;
            foreach (int handle in handles)
            {
                int at = sizeof(RenderData.RecordHeader) + handle;
                if (at + 4 > y.Length || !x[previous..at].SequenceEqual(y[previous..at]))
                {
                    return false;
                }

                uint oldHandle = BitConverter.ToUInt32(x.Slice(at, 4)), newHandle = BitConverter.ToUInt32(y.Slice(at, 4));
                if (oldHandle != newHandle || (newHandle != 0 && newChannel.WasRebound(newHandle)))
                {
                    bool resolvePrevious = Channel.s_resolvePrevious;
                    VisualResource user = Channel.SetUser(null);
                    try
                    {
                        Channel.s_resolvePrevious = true;
                        ServerResource before = oldChannel.GetResource(oldHandle);
                        Channel.s_resolvePrevious = false;
                        if (!ServerResource.SameValue(before, newChannel.GetResource(newHandle), newChannel))
                        {
                            return false;
                        }
                    }
                    finally
                    {
                        Channel.s_resolvePrevious = resolvePrevious;
                        Channel.SetUser(user);
                    }
                }

                previous = at + 4;
            }

            return x[previous..].SequenceEqual(y[previous..]);
        }

        private static readonly Dictionary<MILCMD, int[]> s_handles = new()
        {
            [MILCMD.MilDrawLine] = Offsets<MILCMD_DRAW_LINE>(nameof(MILCMD_DRAW_LINE.hPen)),
            [MILCMD.MilDrawRectangle] = Offsets<MILCMD_DRAW_RECTANGLE>(nameof(MILCMD_DRAW_RECTANGLE.hBrush), nameof(MILCMD_DRAW_RECTANGLE.hPen)),
            [MILCMD.MilDrawRoundedRectangle] = Offsets<MILCMD_DRAW_ROUNDED_RECTANGLE>(nameof(MILCMD_DRAW_ROUNDED_RECTANGLE.hBrush), nameof(MILCMD_DRAW_ROUNDED_RECTANGLE.hPen)),
            [MILCMD.MilDrawEllipse] = Offsets<MILCMD_DRAW_ELLIPSE>(nameof(MILCMD_DRAW_ELLIPSE.hBrush), nameof(MILCMD_DRAW_ELLIPSE.hPen)),
            [MILCMD.MilDrawGeometry] = Offsets<MILCMD_DRAW_GEOMETRY>(nameof(MILCMD_DRAW_GEOMETRY.hBrush), nameof(MILCMD_DRAW_GEOMETRY.hPen), nameof(MILCMD_DRAW_GEOMETRY.hGeometry)),
            [MILCMD.MilDrawGlyphRun] = Offsets<MILCMD_DRAW_GLYPH_RUN>(nameof(MILCMD_DRAW_GLYPH_RUN.hForegroundBrush), nameof(MILCMD_DRAW_GLYPH_RUN.hGlyphRun)),
            [MILCMD.MilPushTransform] = Offsets<MILCMD_PUSH_TRANSFORM>(nameof(MILCMD_PUSH_TRANSFORM.hTransform)),
            [MILCMD.MilPushClip] = Offsets<MILCMD_PUSH_CLIP>(nameof(MILCMD_PUSH_CLIP.hClipGeometry)),
        };

        /// <summary>The offsets of the handles in a record's data, ascending, or null when they are not known (then records must be equal byte for byte).</summary>
        internal static int[] HandleOffsets(MILCMD id) => s_handles.TryGetValue(id, out int[] offsets) ? offsets : null;

        private static int[] Offsets<T>(params string[] fields)
        {
            var offsets = new int[fields.Length];
            for (int k = 0; k < fields.Length; k++)
            {
                offsets[k] = (int)System.Runtime.InteropServices.Marshal.OffsetOf<T>(fields[k]);
            }

            Array.Sort(offsets);
            return offsets;
        }

        // Whether a record holds a value that may be a handle which now names something else (handles are 32-bit words).
        private static unsafe bool NamesRebound(Channel channel, byte* record, int length)
        {
            if (!channel.HasRebound)
            {
                return false;
            }

            for (int k = sizeof(RenderData.RecordHeader); k + 4 <= length; k += 4)
            {
                uint word = *(uint*)(record + k);
                if (word != 0 && channel.WasRebound(word))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
