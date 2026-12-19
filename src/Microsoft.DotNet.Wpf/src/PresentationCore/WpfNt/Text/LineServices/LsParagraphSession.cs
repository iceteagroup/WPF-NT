// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MS.Internal.TextFormatting;

namespace MS.Internal.WpfNt.Text.LineLayout
{
    /// <summary>
    /// A paragraph breaking session (LoCreateParaBreakingSession / LoCreateBreaks, the optimal paragraph API used by
    /// flow documents with IsOptimalParagraphEnabled). WPF NT breaks the lines one at a time (the same breaks as
    /// single-line formatting): each call returns one break, the best fit.
    /// </summary>
    internal sealed unsafe class LsParagraphSession : IDisposable
    {
        private readonly List<IntPtr> _blocks = new();

        internal LsParagraphSession(int cpParagraphFirst, int maxWidth)
        {
            CpFirst = cpParagraphFirst;
            MaxWidth = maxWidth;
        }

        internal int CpFirst { get; }

        internal int MaxWidth { get; }

        internal void CreateBreaks(LsContext context, int cpFirst, ref LsBreaks breaks, out int bestFitIndex)
        {
            LsLine line = LsLine.Create(context, cpFirst, 0, MaxWidth, LineFlags.None);
            var info = (LsLInfo*)Allocate(sizeof(LsLInfo));
            var penalties = (IntPtr*)Allocate(sizeof(IntPtr));
            var lines = (IntPtr*)Allocate(sizeof(IntPtr));
            *info = line.Info;
            *penalties = IntPtr.Zero;
            *lines = GCHandle.ToIntPtr(GCHandle.Alloc(line));
            breaks.cBreaks = 1;
            breaks.plslinfoArray = info;
            breaks.plinepenaltyArray = penalties;
            breaks.pplolineArray = lines;
            bestFitIndex = 0;
        }

        private void* Allocate(int size)
        {
            void* block = NativeMemory.AllocZeroed((nuint)size);
            _blocks.Add((IntPtr)block);
            return block;
        }

        public void Dispose()
        {
            foreach (IntPtr block in _blocks)
            {
                NativeMemory.Free((void*)block);
            }

            _blocks.Clear();
        }
    }
}
