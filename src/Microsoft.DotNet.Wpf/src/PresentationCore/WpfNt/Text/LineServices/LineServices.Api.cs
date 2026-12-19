// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using MS.Internal.TextFormatting;
using MS.Internal.WpfNt.Text.LineLayout;

namespace MS.Internal.WpfNt.Interop
{
    // The LineServices entry points of PresentationNative (the Lo* functions behind MS.Internal.TextFormatting.
    // UnsafeNativeMethods), implemented by WPF NT's managed line engine (MS.Internal.WpfNt.Text.LineLayout). Handles
    // (contexts, lines, break records, paragraph sessions) are GC handles of the engine's objects.
    internal static unsafe partial class PresentationNative
    {
        internal static LsErr LoCreateContext(ref LsContextInfo contextInfo, ref LscbkRedefined lscbkRedef, out IntPtr ploc)
        {
            ploc = IntPtr.Zero;
            try
            {
                ploc = Handles.Create(new LsContext(contextInfo, lscbkRedef));
                return LsErr.None;
            }
            catch (LsException e)
            {
                return e.Error;
            }
        }

        internal static LsErr LoDestroyContext(IntPtr ploc)
        {
            Handles.Free(ploc);
            return LsErr.None;
        }

        internal static LsErr LoSetBreaking(IntPtr ploc, int strategy)
        {
            if (Handles.Get<LsContext>(ploc) is not { } context)
            {
                return LsErr.InvalidContext;
            }

            context.BreakingStrategy = strategy;
            return LsErr.None;
        }

        internal static LsErr LoSetDoc(IntPtr ploc, int isDisplay, int isReferencePresentationEqual, ref LsDevRes deviceInfo)
        {
            return Handles.Get<LsContext>(ploc) is null ? LsErr.InvalidContext : LsErr.None;
        }

        internal static LsErr LoSetTabs(IntPtr ploc, int durIncrementalTab, int tabCount, LsTbd* pTabs)
        {
            if (Handles.Get<LsContext>(ploc) is not { } context)
            {
                return LsErr.InvalidContext;
            }

            var tabs = new LsTbd[Math.Max(0, tabCount)];
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i] = pTabs[i];
            }

            context.IncrementalTab = durIncrementalTab;
            context.Tabs = tabs;
            return LsErr.None;
        }

        internal static LsErr LoCreateLine(
            IntPtr ploc,
            int cp,
            int ccpLim,
            int durColumn,
            uint dwLineFlags,
            IntPtr pInputBreakRec,
            out LsLInfo plslinfo,
            out IntPtr pploline,
            out int maxDepth,
            out LsLineWidths lineWidths)
        {
            plslinfo = default;
            pploline = IntPtr.Zero;
            maxDepth = 0;
            lineWidths = default;
            if (Handles.Get<LsContext>(ploc) is not { } context)
            {
                return LsErr.InvalidContext;
            }

            try
            {
                LsLine line = LsLine.Create(context, cp, ccpLim, durColumn, (LineFlags)dwLineFlags);
                plslinfo = line.Info;
                lineWidths = line.Widths;
                maxDepth = line.MaxDepth;
                pploline = Handles.Create(line);
                return LsErr.None;
            }
            catch (LsException e)
            {
                return e.Error;
            }
        }

        internal static LsErr LoDisposeLine(IntPtr ploline, bool finalizing)
        {
            Handles.Free(ploline);
            return LsErr.None;
        }

        internal static LsErr LoAcquireBreakRecord(IntPtr ploline, out IntPtr pbreakrec)
        {
            pbreakrec = IntPtr.Zero;
            if (Handles.Get<LsLine>(ploline) is not { } line)
            {
                return LsErr.InvalidLine;
            }

            pbreakrec = Handles.Create(new LsBreakRecord(line.CpLim));
            return LsErr.None;
        }

        internal static LsErr LoDisposeBreakRecord(IntPtr pBreakRec, bool finalizing)
        {
            Handles.Free(pBreakRec);
            return LsErr.None;
        }

        internal static LsErr LoCloneBreakRecord(IntPtr pBreakRec, out IntPtr pBreakRecClone)
        {
            pBreakRecClone = Handles.Get<LsBreakRecord>(pBreakRec) is { } record
                ? Handles.Create(new LsBreakRecord(record.Lscp))
                : IntPtr.Zero;
            return LsErr.None;
        }

        internal static LsErr LoRelievePenaltyResource(IntPtr ploline) => LsErr.None;

        internal static LsErr LoDisplayLine(IntPtr ploline, ref LSPOINT pt, uint displayMode, ref LSRECT clipRect)
        {
            if (Handles.Get<LsLine>(ploline) is not { } line)
            {
                return LsErr.InvalidLine;
            }

            try
            {
                line.Display(pt, displayMode, clipRect);
                return LsErr.None;
            }
            catch (LsException e)
            {
                return e.Error;
            }
        }

        internal static LsErr LoEnumLine(IntPtr ploline, bool reverseOrder, bool fGeometryNeeded, ref LSPOINT pt)
        {
            if (Handles.Get<LsLine>(ploline) is not { } line)
            {
                return LsErr.InvalidLine;
            }

            try
            {
                line.Enumerate(reverseOrder, pt);
                return LsErr.None;
            }
            catch (LsException e)
            {
                return e.Error;
            }
        }

        internal static LsErr LoQueryLineCpPpoint(
            IntPtr ploline,
            int lscpQuery,
            int depthQueryMax,
            IntPtr pSubLineInfo,
            out int actualDepthQuery,
            out LsTextCell lsTextCell)
        {
            actualDepthQuery = 0;
            lsTextCell = default;
            if (Handles.Get<LsLine>(ploline) is not { } line)
            {
                return LsErr.InvalidLine;
            }

            return line.QueryCp(lscpQuery, new Span<LsQSubInfo>((void*)pSubLineInfo, depthQueryMax), out actualDepthQuery, out lsTextCell);
        }

        internal static LsErr LoQueryLinePointPcp(
            IntPtr ploline,
            ref LSPOINT ptQuery,
            int depthQueryMax,
            IntPtr pSubLineInfo,
            out int actualDepthQuery,
            out LsTextCell lsTextCell)
        {
            actualDepthQuery = 0;
            lsTextCell = default;
            if (Handles.Get<LsLine>(ploline) is not { } line)
            {
                return LsErr.InvalidLine;
            }

            return line.QueryPoint(ptQuery.x, new Span<LsQSubInfo>((void*)pSubLineInfo, depthQueryMax), out actualDepthQuery, out lsTextCell);
        }

        internal static LsErr LoCreateBreaks(
            IntPtr ploc,
            int cpFirst,
            IntPtr previousBreakRecord,
            IntPtr ploparabreak,
            IntPtr ptslinevariantRestriction,
            ref LsBreaks lsbreaks,
            out int bestFitIndex)
        {
            bestFitIndex = 0;
            if (Handles.Get<LsContext>(ploc) is not { } context || Handles.Get<LsParagraphSession>(ploparabreak) is not { } session)
            {
                return LsErr.InvalidContext;
            }

            try
            {
                session.CreateBreaks(context, cpFirst, ref lsbreaks, out bestFitIndex);
                return LsErr.None;
            }
            catch (LsException e)
            {
                return e.Error;
            }
        }

        internal static LsErr LoCreateParaBreakingSession(
            IntPtr ploc,
            int cpParagraphFirst,
            int maxWidth,
            IntPtr previousParaBreakRecord,
            ref IntPtr pploparabreak,
            ref bool fParagraphJustified)
        {
            if (Handles.Get<LsContext>(ploc) is null)
            {
                return LsErr.InvalidContext;
            }

            pploparabreak = Handles.Create(new LsParagraphSession(cpParagraphFirst, maxWidth));
            fParagraphJustified = false;
            return LsErr.None;
        }

        internal static LsErr LoDisposeParaBreakingSession(IntPtr ploparabreak, bool finalizing)
        {
            if (Handles.Get<LsParagraphSession>(ploparabreak) is { } session)
            {
                session.Dispose();
            }

            Handles.Free(ploparabreak);
            return LsErr.None;
        }

        internal static LsErr LocbkGetObjectHandlerInfo(IntPtr ploc, uint objectId, void* objectInfo) => LsErr.None;

        internal static LsErr LoAcquirePenaltyModule(IntPtr ploc, out IntPtr penaltyModuleHandle)
        {
            penaltyModuleHandle = Handles.Create(new object());
            return LsErr.None;
        }

        internal static LsErr LoDisposePenaltyModule(IntPtr penaltyModuleHandle)
        {
            Handles.Free(penaltyModuleHandle);
            return LsErr.None;
        }

        internal static LsErr LoGetPenaltyModuleInternalHandle(IntPtr penaltyModuleHandle, out IntPtr penaltyModuleInternalHandle)
        {
            penaltyModuleInternalHandle = penaltyModuleHandle;
            return LsErr.None;
        }

        /// <summary>GC handles standing for the engine's objects in the IntPtr-based LineServices API.</summary>
        private static class Handles
        {
            internal static IntPtr Create(object value) => GCHandle.ToIntPtr(GCHandle.Alloc(value));

            internal static T Get<T>(IntPtr handle)
                where T : class
                => handle == IntPtr.Zero ? null : GCHandle.FromIntPtr(handle).Target as T;

            internal static void Free(IntPtr handle)
            {
                if (handle != IntPtr.Zero)
                {
                    GCHandle.FromIntPtr(handle).Free();
                }
            }
        }
    }
}
