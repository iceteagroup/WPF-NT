// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    internal static unsafe partial class Pts
    {
        /// <summary>What a track or a paragraph is formatted into.</summary>
        private struct FormatInput
        {
            internal Geometry Geometry;
            internal bool Finite;
            internal uint Fswdir;
            internal FSRECT Rect;              // available rectangle; dv is the remaining height on finite pages
            internal IntPtr McsIn;             // borrowed
            internal bool SuppressTopSpace;
            internal bool EmptyOk;
            internal IntPtr BreakIn;           // borrowed
            internal bool BreakFromPreviousPage;
            internal FSKCLEAR ClearIn;
        }

        /// <summary>The result of formatting a track or a paragraph.</summary>
        private struct FormatOutput
        {
            internal FSFMTRKSTOP Kstop;
            internal IntPtr FsPara;
            internal IntPtr BreakOut;          // owned by the caller
            internal int DvrUsed;
            internal FSBBOX BBox;
            internal IntPtr McsOut;            // owned by the caller
            internal FSKCLEAR ClearOut;
            internal int DvrTopSpace;

            internal readonly bool NoProgress => Kstop >= FSFMTRKSTOP.fmtrNoProgressOutOfSpace;
        }

        private const int BottomlessHeight = dvBottomUndefined / 2;

        // ------------------------------------------------------------------
        // Pages.
        // ------------------------------------------------------------------

        private static Page FormatPage(Context ctx, bool finite, IntPtr nmsStart, PageBreak breakIn, out FSFMTR fmtr, out PageBreak breakOut)
        {
            var page = new Page { Context = ctx, Finite = finite };
            try
            {
                FormatPageContent(ctx, page, nmsStart, breakIn, out fmtr, out breakOut);
            }
            catch
            {
                DestroyPage(page);
                throw;
            }

            return page;
        }

        private static void FormatPageContent(Context ctx, Page page, IntPtr nmsStart, PageBreak breakIn, out FSFMTR fmtr, out PageBreak breakOut)
        {
            bool finite = page.Finite;
            IntPtr nms = breakIn?.Nms ?? nmsStart;
            FSRECT margin = default;
            Check(ctx.Gen.pfnGetPageDimensions(ctx.Client, nms, out uint fswdir, out _, out int durPage, out int dvrPage, ref margin));
            if (!finite)
            {
                dvrPage = dvBottomUndefined;
                margin.dv = BottomlessHeight;
            }

            page.Fswdir = fswdir;
            page.PageRect = new FSRECT(0, 0, durPage, dvrPage);
            page.Margin = margin;
            page.Geometry = new Geometry { Finite = finite, PageRect = page.PageRect, MarginRect = margin, Fswdir = fswdir };

            fmtr = default;
            fmtr.kstop = FSFMTRKSTOP.fmtrGoalReached;
            breakOut = null;
            int vr = margin.v;
            TrackBreak trackBreak = breakIn?.Track;
            bool firstSection = true;
            while (true)
            {
                Section section = FormatSection(ctx, page, nms, vr, finite ? margin.v + margin.dv - vr : BottomlessHeight, trackBreak, firstSection && breakIn != null, out FSFMTRKSTOP kstop, out TrackBreak sectionBreak);
                page.Sections.Add(section);
                vr += section.Rect.dv;
                page.BBox = Union(page.BBox, section.BBox);
                trackBreak = null;
                firstSection = false;
                if (sectionBreak != null)
                {
                    fmtr.kstop = kstop;
                    breakOut = new PageBreak { Nms = nms, Track = sectionBreak };
                    break;
                }

                Check(ctx.Gen.pfnGetNextSection(ctx.Client, nms, out int found, out IntPtr next));
                if (found == 0)
                {
                    break;
                }

                nms = next;
                Check(ctx.Gen.pfnGetSectionProperties(ctx.Client, nms, out int newPage, out _, out _, out _, out _, out _));
                if (finite && newPage != 0)
                {
                    breakOut = new PageBreak { Nms = nms };
                    fmtr.kstop = FSFMTRKSTOP.fmtrBrokenPageBreakBeforeSection;
                    break;
                }
            }

            page.Body = margin;
            if (!finite)
            {
                page.Body.dv = Math.Max(vr, ObstaclesBottom(page.Geometry)) - margin.v;
            }
        }

        private static Section FormatSection(Context ctx, Page page, IntPtr nms, int vr, int dvAvailable, TrackBreak breakIn, bool breakFromPreviousPage, out FSFMTRKSTOP kstop, out TrackBreak breakOut)
        {
            var section = new Section { Nms = nms };
            Check(ctx.Gen.pfnGetSectionProperties(ctx.Client, nms, out _, out uint fswdir, out _, out int ccol, out _, out _));
            section.Fswdir = fswdir;
            ccol = Math.Max(1, ccol);
            var columns = new FSCOLUMNINFO[ccol];
            int ccolActual = 1;
            fixed (FSCOLUMNINFO* rgcol = columns)
            {
                Check(ctx.Gen.pfnGetSectionColumnInfo(ctx.Client, nms, fswdir, ccol, rgcol, out ccolActual));
            }

            ccolActual = Math.Clamp(ccolActual, 1, ccol);
            if (ccolActual == 1 && columns[0].durWidth <= 0)
            {
                columns[0] = new FSCOLUMNINFO { durBefore = 0, durWidth = page.Margin.du };
            }

            Check(ctx.Gen.pfnGetMainTextSegment(ctx.Client, nms, out IntPtr nmSegment));

            kstop = FSFMTRKSTOP.fmtrGoalReached;
            breakOut = null;
            int ur = page.Margin.u;
            int dvrUsed = 0;
            TrackBreak trackBreak = breakIn;
            bool fromPreviousPage = breakFromPreviousPage;
            for (int i = 0; i < ccolActual; i++)
            {
                ur += columns[i].durBefore;
                var track = new Track { Nms = nmSegment, Rect = new FSRECT(ur, vr, columns[i].durWidth, dvAvailable) };
                ur += columns[i].durWidth;
                if (i > 0 && trackBreak == null)
                {
                    // Earlier columns took the whole segment: the remaining columns are empty.
                    track.Rect.dv = page.Finite ? dvAvailable : 0;
                    section.Columns.Add(track);
                    continue;
                }

                var input = new FormatInput
                {
                    Geometry = page.Geometry,
                    Finite = page.Finite,
                    Fswdir = fswdir,
                    Rect = track.Rect,
                    SuppressTopSpace = true,
                    EmptyOk = i > 0,
                    BreakIn = trackBreak?.Handle ?? IntPtr.Zero,
                    BreakFromPreviousPage = fromPreviousPage,
                };
                FormatOutput output = FormatTrack(ctx, track, nmSegment, input);
                DestroyMcs(ctx, output.McsOut);
                if (trackBreak != null && trackBreak != breakIn)
                {
                    DestroyTrackBreak(ctx, trackBreak);
                }

                trackBreak = TryGet<TrackBreak>(output.BreakOut);
                fromPreviousPage = false;
                track.Rect.dv = page.Finite ? dvAvailable : output.DvrUsed;
                section.Columns.Add(track);
                section.BBox = Union(section.BBox, track.BBox);
                dvrUsed = Math.Max(dvrUsed, output.DvrUsed);
                kstop = output.Kstop;
            }

            breakOut = trackBreak;
            if (breakOut == null && kstop != FSFMTRKSTOP.fmtrGoalReached)
            {
                kstop = FSFMTRKSTOP.fmtrGoalReached;
            }

            section.Rect = new FSRECT(page.Margin.u, vr, page.Margin.du, page.Finite ? dvAvailable : dvrUsed);
            return section;
        }

        private static void DestroyPage(Page page)
        {
            foreach (Section section in page.Sections)
            {
                foreach (Track track in section.Columns)
                {
                    DestroyTrack(page.Context, track);
                }

                FreeHandle(section.Handle);
            }

            page.Sections.Clear();
            if (page.Geometry != null)
            {
                FreeHandle(page.Geometry.Handle);
                page.Geometry = null;
            }
        }

        // ------------------------------------------------------------------
        // Tracks.
        // ------------------------------------------------------------------

        /// <summary>Formats the paragraphs of segment <paramref name="nms"/> into <paramref name="track"/>.</summary>
        private static FormatOutput FormatTrack(Context ctx, Track track, IntPtr nms, in FormatInput input)
        {
            track.Nms = nms;
            track.Rect = input.Rect;
            TrackBreak breakIn = TryGet<TrackBreak>(input.BreakIn);
            IntPtr nmp;
            IntPtr paraBreak = IntPtr.Zero;
            if (breakIn != null)
            {
                nmp = breakIn.Nmp;
                paraBreak = breakIn.ParaBreak;
            }
            else
            {
                Check(ctx.Gen.pfnGetFirstPara(ctx.Client, nms, out int found, out nmp));
                if (found == 0)
                {
                    return new FormatOutput { Kstop = FSFMTRKSTOP.fmtrGoalReached, McsOut = DuplicateMcs(ctx, input.McsIn), ClearOut = input.ClearIn };
                }
            }

            var cursor = new TrackCursor
            {
                Vr = input.Rect.v,
                Mcs = input.McsIn,
                Suppress = input.SuppressTopSpace,
                First = true,
                Clear = input.ClearIn,
                ParaBreak = paraBreak,
            };
            return FormatParas(ctx, track, nms, nmp, input, ref cursor, null);
        }

        /// <summary>Where formatting a track goes on: the position, the margin collapsing state of the paragraph above.</summary>
        private struct TrackCursor
        {
            internal int Vr;
            internal IntPtr Mcs;           // borrowed: the input's or the previous paragraph's
            internal bool Suppress;
            internal bool First;
            internal FSKCLEAR Clear;
            internal IntPtr ParaBreak;     // borrowed: where the first paragraph continues
            internal int DvrTopSpace;
        }

        /// <summary>
        /// The paragraphs of a track formatted before an update: the ones the client reports unchanged are kept (moved
        /// when the paragraphs above them changed height) instead of being formatted again.
        /// </summary>
        private sealed class PreviousParas
        {
            internal readonly Dictionary<IntPtr, int> Index = new();
            internal readonly List<Para> Paras;
            internal readonly List<int> Tops = new();
            internal readonly bool[] Done;

            internal PreviousParas(List<Para> paras, int top)
            {
                Paras = paras;
                Done = new bool[paras.Count];
                for (int i = 0; i < paras.Count; i++)
                {
                    Index[paras[i].Nmp] = i;
                    Tops.Add(top);
                    top += Math.Max(0, paras[i].DvrUsed);
                }
            }
        }

        /// <summary>Formats paragraphs from <paramref name="nmp"/> on (to the end of the segment, or a break).</summary>
        private static FormatOutput FormatParas(Context ctx, Track track, IntPtr nms, IntPtr nmp, in FormatInput input, ref TrackCursor cursor, PreviousParas previous)
        {
            var output = new FormatOutput { Kstop = FSFMTRKSTOP.fmtrGoalReached };
            int vrTop = input.Rect.v;
            int bottom = input.Finite ? input.Rect.v + input.Rect.dv : int.MaxValue;
            while (true)
            {
                if (previous != null && Reuse(ctx, track, nms, ref nmp, ref cursor, previous, out bool done))
                {
                    if (done)
                    {
                        break;
                    }

                    continue;
                }

                FSPAP pap = default;
                Check(ctx.Gen.pfnGetParaProperties(ctx.Client, nmp, ref pap));
                if (input.Finite && !cursor.First && (pap.fBreakPageBefore != 0 || pap.fBreakColumnBefore != 0))
                {
                    output.Kstop = pap.fBreakPageBefore != 0 ? FSFMTRKSTOP.fmtrBrokenPageBreak : FSFMTRKSTOP.fmtrBrokenColumnBreak;
                    output.BreakOut = new TrackBreak { Nmp = nmp, IdObj = pap.idobj }.Handle;
                    break;
                }

                if (cursor.First && cursor.Clear != FSKCLEAR.fskclearNone)
                {
                    cursor.Vr = ClearObstacles(input.Geometry, cursor.Clear, input.Rect, cursor.Vr);
                }

                Check(ctx.Gen.pfnCreateParaclient(ctx.Client, nmp, out IntPtr paraClient));
                var paraInput = new FormatInput
                {
                    Geometry = input.Geometry,
                    Finite = input.Finite,
                    Fswdir = input.Fswdir,
                    Rect = new FSRECT(input.Rect.u, cursor.Vr, input.Rect.du, input.Finite ? Math.Max(0, bottom - cursor.Vr) : BottomlessHeight),
                    McsIn = cursor.Mcs,
                    SuppressTopSpace = cursor.Suppress,
                    EmptyOk = input.EmptyOk || !cursor.First,
                    BreakIn = cursor.ParaBreak,
                    BreakFromPreviousPage = cursor.First && input.BreakFromPreviousPage,
                    ClearIn = cursor.Clear,
                };
                FormatOutput paraOutput;
                try
                {
                    paraOutput = FormatPara(ctx, pap.idobj, nmp, paraClient, paraInput);
                }
                catch
                {
                    ctx.Gen.pfnDestroyParaclient(ctx.Client, paraClient);
                    throw;
                }

                if (input.Finite && paraOutput.NoProgress && (input.EmptyOk || !cursor.First))
                {
                    // Nothing of the paragraph fits: the track breaks before it.
                    DestroyParaData(ctx, pap.idobj, paraOutput.FsPara);
                    DestroyParaBreak(ctx, pap.idobj, paraOutput.BreakOut);
                    DestroyMcs(ctx, paraOutput.McsOut);
                    ctx.Gen.pfnDestroyParaclient(ctx.Client, paraClient);
                    output.Kstop = cursor.First ? FSFMTRKSTOP.fmtrNoProgressOutOfSpace : FSFMTRKSTOP.fmtrBrokenOutOfSpace;
                    output.BreakOut = new TrackBreak { Nmp = nmp, IdObj = pap.idobj, ParaBreak = DuplicateParaBreak(ctx, pap.idobj, cursor.ParaBreak) }.Handle;
                    break;
                }

                var para = new Para
                {
                    Nmp = nmp,
                    ParaClient = paraClient,
                    IdObj = pap.idobj,
                    FsPara = paraOutput.FsPara,
                    DvrUsed = paraOutput.DvrUsed,
                    DvrTopSpace = paraOutput.DvrTopSpace,
                    BBox = paraOutput.BBox,
                    McsIn = DuplicateMcs(ctx, cursor.Mcs),
                    SuppressIn = cursor.Suppress,
                    McsOut = paraOutput.McsOut,
                    ClearOut = paraOutput.ClearOut,
                };
                Advance(track, para, ref cursor);
                if (paraOutput.BreakOut != IntPtr.Zero)
                {
                    output.Kstop = paraOutput.Kstop == FSFMTRKSTOP.fmtrGoalReached ? FSFMTRKSTOP.fmtrBrokenOutOfSpace : paraOutput.Kstop;
                    output.BreakOut = new TrackBreak { Nmp = nmp, IdObj = pap.idobj, ParaBreak = paraOutput.BreakOut }.Handle;
                    break;
                }

                if (input.Finite && (paraOutput.Kstop == FSFMTRKSTOP.fmtrBrokenPageBreak || paraOutput.Kstop == FSFMTRKSTOP.fmtrBrokenColumnBreak))
                {
                    Check(ctx.Gen.pfnGetNextPara(ctx.Client, nms, nmp, out int hasNext, out IntPtr nextPara));
                    if (hasNext != 0)
                    {
                        FSPAP nextPap = default;
                        Check(ctx.Gen.pfnGetParaProperties(ctx.Client, nextPara, ref nextPap));
                        output.Kstop = paraOutput.Kstop;
                        output.BreakOut = new TrackBreak { Nmp = nextPara, IdObj = nextPap.idobj }.Handle;
                    }

                    break;
                }

                Check(ctx.Gen.pfnGetNextPara(ctx.Client, nms, nmp, out int found, out IntPtr next));
                if (found == 0)
                {
                    break;
                }

                nmp = next;
            }

            output.DvrUsed = cursor.Vr - vrTop;
            output.DvrTopSpace = cursor.DvrTopSpace;
            if (output.BreakOut == IntPtr.Zero)
            {
                output.McsOut = DuplicateMcs(ctx, cursor.Mcs);
            }

            output.ClearOut = cursor.Clear;
            output.BBox = track.BBox;
            return output;
        }

        /// <summary>Adds a formatted (or kept) paragraph to a track and moves the cursor below it.</summary>
        private static void Advance(Track track, Para para, ref TrackCursor cursor)
        {
            track.Paras.Add(para);
            if (cursor.First)
            {
                cursor.DvrTopSpace = para.DvrTopSpace;
            }

            cursor.Vr += Math.Max(0, para.DvrUsed);
            track.BBox = Union(track.BBox, para.BBox);
            cursor.Mcs = para.McsOut;
            cursor.Clear = para.ClearOut;
            if (para.DvrUsed > 0)
            {
                cursor.Suppress = false;
            }

            cursor.First = false;
            cursor.ParaBreak = IntPtr.Zero;
        }

        /// <summary>
        /// During an update, keeps the previous result of paragraph <paramref name="nmp"/> when the client reports it
        /// unchanged and it starts in the same state (margin collapsing, top space), moved to the cursor; and every
        /// following one too when the client reports no further changes. Returns false when the paragraph has to be
        /// formatted; <paramref name="done"/> when the segment's paragraphs are all placed.
        /// </summary>
        private static bool Reuse(Context ctx, Track track, IntPtr nms, ref IntPtr nmp, ref TrackCursor cursor, PreviousParas previous, out bool done)
        {
            done = false;
            Check(ctx.Gen.pfnUpdGetParaChange(ctx.Client, nmp, out FSKCHANGE change, out int noFurtherChanges));
            if (!previous.Index.TryGetValue(nmp, out int index) || previous.Done[index])
            {
                return false;
            }

            Para old = previous.Paras[index];
            int delta = cursor.Vr - previous.Tops[index];
            if (change != FSKCHANGE.fskchNone || (delta != 0 && !CanShift(old)) || old.SuppressIn != cursor.Suppress
                || cursor.Clear != FSKCLEAR.fskclearNone || !McsEqual(ctx, old.McsIn, cursor.Mcs))
            {
                // Formatted again: the previous result of the paragraph goes.
                previous.Done[index] = true;
                DestroyPara(ctx, old);
                return false;
            }

            int last = index;
            if (noFurtherChanges != 0)
            {
                // The client is in sync: the following paragraphs are the ones formatted before.
                last = previous.Paras.Count - 1;
                for (int i = index + 1; i <= last; i++)
                {
                    if (previous.Done[i] || (delta != 0 && !CanShift(previous.Paras[i])))
                    {
                        last = index;
                        break;
                    }
                }
            }

            for (int i = index; i <= last; i++)
            {
                Para para = previous.Paras[i];
                previous.Done[i] = true;
                if (delta != 0)
                {
                    Shift(para, delta);
                    para.Update = FSKUPDATE.fskupdShifted;
                }
                else
                {
                    para.Update = FSKUPDATE.fskupdNoChange;
                }

                Advance(track, para, ref cursor);
            }

            if (last == previous.Paras.Count - 1 && noFurtherChanges != 0)
            {
                done = true;
                return true;
            }

            Check(ctx.Gen.pfnGetNextPara(ctx.Client, nms, previous.Paras[last].Nmp, out int found, out IntPtr next));
            if (found == 0)
            {
                done = true;
                return true;
            }

            nmp = next;
            return true;
        }

        private static bool McsEqual(Context ctx, IntPtr a, IntPtr b)
        {
            if (a == IntPtr.Zero || b == IntPtr.Zero)
            {
                return a == b;
            }

            Check(ctx.Obj.pfnFEqualMcsclient(ctx.Client, a, b, out int equal));
            return equal != 0;
        }

        /// <summary>Whether a paragraph's formatted result can be moved vertically (text, and containers of text).</summary>
        private static bool CanShift(Para para)
        {
            switch (TryGet<object>(para.FsPara))
            {
                case TextPara text:
                    return text.AttachedObjects.Count == 0;
                case Subtrack subtrack:
                    foreach (Para child in subtrack.Track.Paras)
                    {
                        if (!CanShift(child))
                        {
                            return false;
                        }
                    }

                    return true;
                default:
                    return false;
            }
        }

        private static void Shift(Para para, int delta)
        {
            if (para.BBox.fDefined != 0)
            {
                para.BBox.fsrc.v += delta;
            }

            switch (TryGet<object>(para.FsPara))
            {
                case TextPara text:
                    for (int i = 0; i < text.Lines.Count; i++)
                    {
                        FSLINEDESCRIPTIONSINGLE line = text.Lines[i];
                        line.vrStart += delta;
                        text.Lines[i] = line;
                    }

                    if (text.BBox.fDefined != 0)
                    {
                        text.BBox.fsrc.v += delta;
                    }

                    break;
                case Subtrack subtrack:
                    subtrack.Track.Rect.v += delta;
                    if (subtrack.Track.BBox.fDefined != 0)
                    {
                        subtrack.Track.BBox.fsrc.v += delta;
                    }

                    foreach (Para child in subtrack.Track.Paras)
                    {
                        Shift(child, delta);
                    }

                    break;
            }
        }

        private static void DestroyPara(Context ctx, Para para)
        {
            DestroyParaData(ctx, para.IdObj, para.FsPara);
            DestroyMcs(ctx, para.McsIn);
            DestroyMcs(ctx, para.McsOut);
            ctx.Gen.pfnDestroyParaclient(ctx.Client, para.ParaClient);
        }

        /// <summary>
        /// Updates the main track of a one-column bottomless page: the paragraphs before the client's first change and
        /// the unchanged ones after it keep their result (moved as needed); the others are formatted again.
        /// Returns false when the page has to be formatted again as a whole.
        /// </summary>
        private static bool UpdateBottomlessTrack(Context ctx, Page page)
        {
            if (page.Finite || page.Sections.Count != 1 || page.Sections[0].Columns.Count != 1 || page.Geometry?.Obstacles?.Count > 0)
            {
                return false;
            }

            Section section = page.Sections[0];
            Track track = section.Columns[0];
            Check(ctx.Gen.pfnUpdGetFirstChangeInSegment(ctx.Client, track.Nms, out int found, out int changeFirst, out IntPtr nmpBeforeChange));
            var previous = new PreviousParas(new List<Para>(track.Paras), track.Rect.v);
            int keep = 0;
            if (found == 0)
            {
                keep = previous.Paras.Count;
            }
            else if (changeFirst == 0)
            {
                if (!previous.Index.TryGetValue(nmpBeforeChange, out int before))
                {
                    return false;
                }

                keep = before + 1;
            }

            track.Paras.Clear();
            track.BBox = default;
            var input = new FormatInput
            {
                Geometry = page.Geometry,
                Finite = false,
                Fswdir = section.Fswdir,
                Rect = new FSRECT(track.Rect.u, track.Rect.v, track.Rect.du, BottomlessHeight),
                SuppressTopSpace = true,
            };
            var cursor = new TrackCursor { Vr = track.Rect.v, Suppress = true, First = true };
            for (int i = 0; i < keep; i++)
            {
                previous.Done[i] = true;
                previous.Paras[i].Update = FSKUPDATE.fskupdNoChange;
                Advance(track, previous.Paras[i], ref cursor);
            }

            FormatOutput output = default;
            if (found != 0)
            {
                IntPtr nmp;
                int more;
                if (changeFirst != 0)
                {
                    Check(ctx.Gen.pfnGetFirstPara(ctx.Client, track.Nms, out more, out nmp));
                }
                else
                {
                    Check(ctx.Gen.pfnGetNextPara(ctx.Client, track.Nms, nmpBeforeChange, out more, out nmp));
                }

                if (more != 0)
                {
                    output = FormatParas(ctx, track, track.Nms, nmp, input, ref cursor, previous);
                    DestroyMcs(ctx, output.McsOut);
                }
            }

            // The paragraphs of the previous result that are gone.
            for (int i = 0; i < previous.Paras.Count; i++)
            {
                if (!previous.Done[i])
                {
                    DestroyPara(ctx, previous.Paras[i]);
                }
            }

            int dvrUsed = cursor.Vr - track.Rect.v;
            track.Rect.dv = dvrUsed;
            track.Update = found != 0 ? FSKUPDATE.fskupdChangeInside : FSKUPDATE.fskupdNoChange;
            section.Rect.dv = dvrUsed;
            section.BBox = track.BBox;
            section.Update = track.Update;
            page.BBox = section.BBox;
            page.Body.dv = dvrUsed;
            page.Update = track.Update;
            return true;
        }

        private static void DestroyTrack(Context ctx, Track track)
        {
            ClearTrack(ctx, track);
            FreeHandle(track.Handle);
        }

        /// <summary>Destroys the paragraphs of a track (their data and paragraph clients).</summary>
        private static void ClearTrack(Context ctx, Track track)
        {
            foreach (Para para in track.Paras)
            {
                DestroyPara(ctx, para);
            }

            track.Paras.Clear();
            track.BBox = default;
            track.Update = FSKUPDATE.fskupdNew;
        }

        private static void ClearUpdateInfo(Track track)
        {
            track.Update = FSKUPDATE.fskupdInherited;
            foreach (Para para in track.Paras)
            {
                para.Update = FSKUPDATE.fskupdInherited;
                switch (TryGet<object>(para.FsPara))
                {
                    case TextPara text:
                        text.Update = FSKUPDATE.fskupdInherited;
                        break;
                    case Subtrack subtrack:
                        ClearUpdateInfo(subtrack.Track);
                        break;
                    case Subpage subpage:
                        ClearUpdateInfo(subpage);
                        break;
                    case Floater floater:
                        floater.Update = FSKUPDATE.fskupdInherited;
                        break;
                    case Table table:
                        ClearUpdateInfo(table);
                        break;
                }
            }
        }

        private static void ClearUpdateInfo(Subpage subpage)
        {
            subpage.Update = FSKUPDATE.fskupdInherited;
            foreach (Track column in subpage.Columns)
            {
                ClearUpdateInfo(column);
            }
        }

        // ------------------------------------------------------------------
        // Paragraphs.
        // ------------------------------------------------------------------

        private static FormatOutput FormatPara(Context ctx, int idobj, IntPtr nmp, IntPtr paraClient, in FormatInput input)
        {
            switch (idobj)
            {
                case fsidobjText:
                    return FormatText(ctx, nmp, paraClient, input);
                case SubtrackId:
                    return FormatInstalled(ctx, idobj, ctx.Installed.Subtrack, nmp, paraClient, input);
                case SubpageId:
                    return FormatInstalled(ctx, idobj, ctx.Installed.Subpage, nmp, paraClient, input);
                case FloaterId:
                    return FormatFloaterInTrack(ctx, nmp, paraClient, input);
                case TableId:
                    return FormatTable(ctx, nmp, paraClient, input);
                default:
                    throw new FsException(tserrInvalidObjectIdFetched);
            }
        }

        /// <summary>Formats a paragraph of an installed handler (subtrack: containers; subpage: cells and anchored blocks).</summary>
        private static FormatOutput FormatInstalled(Context ctx, int idobj, in FSIMETHODS methods, IntPtr nmp, IntPtr paraClient, in FormatInput input)
        {
            IntPtr objc = ctx.ObjectContext(idobj, methods);
            var output = new FormatOutput();
            IntPtr geometry = input.Geometry?.Handle ?? IntPtr.Zero;
            if (input.Finite)
            {
                FSRECT rect = input.Rect;
                Check(methods.pfnFormatParaFinite(objc, paraClient, input.BreakIn, FromBoolean(input.BreakFromPreviousPage), nmp, 0, IntPtr.Zero, geometry,
                    FromBoolean(input.EmptyOk), FromBoolean(input.SuppressTopSpace), input.Fswdir, ref rect, input.McsIn, input.ClearIn,
                    FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone, False,
                    out FSFMTR fmtr, out output.FsPara, out output.BreakOut, out output.DvrUsed, out output.BBox, out output.McsOut,
                    out output.ClearOut, out output.DvrTopSpace, out _));
                output.Kstop = fmtr.kstop;
            }
            else
            {
                Check(methods.pfnFormatParaBottomless(objc, paraClient, nmp, 0, geometry, FromBoolean(input.SuppressTopSpace), input.Fswdir,
                    input.Rect.u, input.Rect.du, input.Rect.v, input.McsIn, input.ClearIn, False,
                    out _, out output.FsPara, out output.DvrUsed, out output.BBox, out output.McsOut, out output.ClearOut,
                    out output.DvrTopSpace, out _));
                output.Kstop = FSFMTRKSTOP.fmtrGoalReached;
            }

            return output;
        }

        private static void DestroyParaData(Context ctx, int idobj, IntPtr fspara)
        {
            if (fspara == IntPtr.Zero)
            {
                return;
            }

            switch (idobj)
            {
                case fsidobjText:
                    DestroyTextPara(ctx, fspara);
                    break;
                case SubtrackId:
                    ctx.Installed.Subtrack.pfnDestroyPara(fspara);
                    break;
                case SubpageId:
                    ctx.Installed.Subpage.pfnDestroyPara(fspara);
                    break;
                case FloaterId:
                    DestroyFloater(ctx, fspara);
                    break;
                case TableId:
                    DestroyTable(ctx, fspara);
                    break;
                case fsidobjFigure:
                    DestroyFigure(fspara);
                    break;
            }
        }

        // ------------------------------------------------------------------
        // Break records.
        // ------------------------------------------------------------------

        private static IntPtr DuplicateParaBreak(Context ctx, int idobj, IntPtr br)
        {
            if (br == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            IntPtr dup;
            switch (idobj)
            {
                case fsidobjText:
                    TextBreak text = Get<TextBreak>(br);
                    var copy = new TextBreak { Dcp = text.Dcp };
                    if (text.LineBreak != IntPtr.Zero)
                    {
                        Check(ctx.Txt.pfnDuplicateLineBreakRecord(ctx.Client, text.LineBreak, out copy.LineBreak));
                    }

                    return copy.Handle;
                case SubtrackId:
                    Check(ctx.Installed.Subtrack.pfnDuplicateBreakRecord(ctx.ObjectContext(idobj, ctx.Installed.Subtrack), br, out dup));
                    return dup;
                case SubpageId:
                    Check(ctx.Installed.Subpage.pfnDuplicateBreakRecord(ctx.ObjectContext(idobj, ctx.Installed.Subpage), br, out dup));
                    return dup;
                case FloaterId:
                    Check(ctx.FloaterCallbacks(FloaterId).pfnDuplicateFloaterContentBreakRecord(ctx.Client, br, out dup));
                    return dup;
                case TableId:
                    return DuplicateTableBreak(ctx, br);
                default:
                    return IntPtr.Zero;
            }
        }

        private static void DestroyParaBreak(Context ctx, int idobj, IntPtr br)
        {
            if (br == IntPtr.Zero)
            {
                return;
            }

            switch (idobj)
            {
                case fsidobjText:
                    TextBreak text = TryGet<TextBreak>(br);
                    if (text != null)
                    {
                        if (text.LineBreak != IntPtr.Zero)
                        {
                            ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, text.LineBreak);
                        }

                        FreeHandle(br);
                    }

                    break;
                case SubtrackId:
                    ctx.Installed.Subtrack.pfnDestroyBreakRecord(ctx.ObjectContext(idobj, ctx.Installed.Subtrack), br);
                    break;
                case SubpageId:
                    ctx.Installed.Subpage.pfnDestroyBreakRecord(ctx.ObjectContext(idobj, ctx.Installed.Subpage), br);
                    break;
                case FloaterId:
                    ctx.FloaterCallbacks(FloaterId).pfnDestroyFloaterContentBreakRecord(ctx.Client, br);
                    break;
                case TableId:
                    DestroyTableBreak(ctx, br);
                    break;
            }
        }

        private static TrackBreak DuplicateTrackBreak(Context ctx, TrackBreak br)
        {
            return br == null ? null : new TrackBreak { Nmp = br.Nmp, IdObj = br.IdObj, ParaBreak = DuplicateParaBreak(ctx, br.IdObj, br.ParaBreak) };
        }

        private static void DestroyTrackBreak(Context ctx, TrackBreak br)
        {
            if (br != null && FreeHandle(br.Handle))
            {
                DestroyParaBreak(ctx, br.IdObj, br.ParaBreak);
            }
        }

        // ------------------------------------------------------------------
        // Margin collapsing states (client objects).
        // ------------------------------------------------------------------

        private static IntPtr DuplicateMcs(Context ctx, IntPtr mcs)
        {
            if (mcs == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            Check(ctx.Obj.pfnDuplicateMcsclient(ctx.Client, mcs, out IntPtr dup));
            return dup;
        }

        private static void DestroyMcs(Context ctx, IntPtr mcs)
        {
            if (mcs != IntPtr.Zero)
            {
                ctx.Obj.pfnDestroyMcsclient(ctx.Client, mcs);
            }
        }

        // ------------------------------------------------------------------
        // Text paragraphs.
        // ------------------------------------------------------------------

        private static FormatOutput FormatText(Context ctx, IntPtr nmp, IntPtr paraClient, in FormatInput input)
        {
            var output = new FormatOutput { Kstop = FSFMTRKSTOP.fmtrGoalReached };
            FSTXTPROPS props = default;
            Check(ctx.Txt.pfnGetTextProperties(ctx.Client, nmp, 0, ref props));
            var para = new TextPara { Context = ctx, Fswdir = props.fswdir, SuppressTopSpace = input.SuppressTopSpace };
            output.FsPara = para.Handle;

            TextBreak breakIn = TryGet<TextBreak>(input.BreakIn);
            int dcp = breakIn?.Dcp ?? props.dcpStartContent;
            IntPtr lineBreak = IntPtr.Zero;
            if (breakIn != null && breakIn.LineBreak != IntPtr.Zero)
            {
                Check(ctx.Txt.pfnDuplicateLineBreakRecord(ctx.Client, breakIn.LineBreak, out lineBreak));
            }

            int space = 0;
            if (breakIn == null)
            {
                Check(ctx.Obj.pfnConvertMcsclient(ctx.Client, paraClient, nmp, input.Fswdir, input.McsIn, FromBoolean(input.SuppressTopSpace), out space));
                if (input.Finite && space > input.Rect.dv)
                {
                    space = Math.Max(0, input.Rect.dv);
                }
            }

            // Lines are laid out in the paragraph's direction: transform the track's rectangle when it differs.
            FSRECT rect = input.Rect;
            if (props.fswdir != input.Fswdir && input.Geometry != null)
            {
                FSRECT pageRect = input.Geometry.PageRect;
                TransformRectangle(input.Fswdir, pageRect, rect, props.fswdir, out rect);
            }

            int urPageLeftMargin = input.Geometry?.MarginRect.u ?? 0;
            int vrTop = input.Rect.v;
            int vr = vrTop + space;
            int bottom = input.Finite ? input.Rect.v + input.Rect.dv : int.MaxValue;
            bool firstLine = breakIn == null;
            var lines = new List<IntPtr>();
            IntPtr lastLine = IntPtr.Zero;
            int lastLineHeight = 0;
            bool aroundObstacles = props.fswdir == input.Fswdir;
            bool reformatted = false;
            try
            {
                while (true)
                {
                    // Floaters and figures anchored before the line's text; the line's interval: the track, less the
                    // floaters and figures beside it.
                    if (!reformatted)
                    {
                        FormatAttachedObjectsBeforeLine(ctx, para, nmp, dcp, vr, input);
                    }

                    int urLine = rect.u, durLine = rect.du;
                    if (aroundObstacles)
                    {
                        LineInterval(input.Geometry, rect, ref vr, lastLineHeight, out urLine, out durLine);
                    }

                    Check(ctx.Txt.pfnFormatLine(ctx.Client, paraClient, nmp, 0, dcp, lineBreak, props.fswdir, urLine, durLine, rect.u, rect.du,
                        urPageLeftMargin, True, False, False, FromBoolean(firstLine), False, FromBoolean(input.SuppressTopSpace && para.Lines.Count == 0),
                        out IntPtr line, out int dcpLine, out IntPtr lineBreakOut, out int forcedBroken, out FSFLRES flres,
                        out int ascent, out int descent, out int urBBox, out int durBBox, out _, out _));
                    int height = ascent + descent;

                    // Floaters and figures anchored in the line are placed at its top; the line is formatted again around them.
                    if (!reformatted && FormatAttachedObjects(ctx, para, nmp, line, dcp, dcp + dcpLine, vr, input))
                    {
                        ctx.Txt.pfnDestroyLine(ctx.Client, line);
                        if (lineBreakOut != IntPtr.Zero)
                        {
                            ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, lineBreakOut);
                        }

                        reformatted = true;
                        lastLineHeight = Math.Max(lastLineHeight, height);
                        continue;
                    }

                    reformatted = false;
                    if (input.Finite && vr + height > bottom && (para.Lines.Count > 0 || input.EmptyOk))
                    {
                        // The line does not fit: the paragraph breaks before it.
                        ctx.Txt.pfnDestroyLine(ctx.Client, line);
                        if (lineBreakOut != IntPtr.Zero)
                        {
                            ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, lineBreakOut);
                        }

                        if (para.Lines.Count == 0)
                        {
                            output.Kstop = FSFMTRKSTOP.fmtrNoProgressOutOfSpace;
                            if (lineBreak != IntPtr.Zero)
                            {
                                ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, lineBreak);
                            }
                        }
                        else
                        {
                            output.Kstop = FSFMTRKSTOP.fmtrBrokenOutOfSpace;
                            output.BreakOut = new TextBreak { Dcp = dcp, LineBreak = lineBreak }.Handle;
                        }

                        lineBreak = IntPtr.Zero;
                        break;
                    }

                    lines.Add(line);
                    lastLine = line;
                    lastLineHeight = height;
                    para.Lines.Add(new FSLINEDESCRIPTIONSINGLE
                    {
                        pfslineclient = IntPtr.Zero,
                        pfsbreakreclineclient = lineBreak,
                        dcpFirst = dcp,
                        dcpLim = dcp + dcpLine,
                        urStart = urLine,
                        dur = durLine,
                        fAllowHyphenation = True,
                        urBBox = urBBox,
                        durBBox = durBBox,
                        vrStart = vr,
                        dvrAscent = ascent,
                        dvrDescent = descent,
                        fClearOnLeft = False,
                        fClearOnRight = False,
                        fTreatedAsFirst = FromBoolean(firstLine),
                        fForceBroken = forcedBroken,
                    });
                    para.BBoxUnion(new FSRECT(urBBox, vr, durBBox, height));
                    vr += height;
                    dcp += dcpLine;
                    lineBreak = lineBreakOut;
                    firstLine = false;

                    bool endOfParagraph = flres is FSFLRES.fsflrEndOfParagraph or FSFLRES.fsflrEndOfParagraphClearLeft
                        or FSFLRES.fsflrEndOfParagraphClearRight or FSFLRES.fsflrEndOfParagraphClearBoth;
                    if (endOfParagraph || dcpLine <= 0)
                    {
                        break;
                    }

                    if (input.Finite && (flres == FSFLRES.fsflrPageBreak || flres == FSFLRES.fsflrColumnBreak))
                    {
                        output.Kstop = flres == FSFLRES.fsflrPageBreak ? FSFMTRKSTOP.fmtrBrokenPageBreak : FSFMTRKSTOP.fmtrBrokenColumnBreak;
                        output.BreakOut = new TextBreak { Dcp = dcp, LineBreak = lineBreak }.Handle;
                        lineBreak = IntPtr.Zero;
                        break;
                    }
                }

                if (lineBreak != IntPtr.Zero)
                {
                    ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, lineBreak);
                    lineBreak = IntPtr.Zero;
                }

                if (output.BreakOut == IntPtr.Zero && !output.NoProgress)
                {
                    Check(ctx.Txt.pfnFormatBottomText(ctx.Client, paraClient, nmp, 0, props.fswdir, lastLine, lastLineHeight, out output.McsOut));
                }
            }
            finally
            {
                foreach (IntPtr line in lines)
                {
                    ctx.Txt.pfnDestroyLine(ctx.Client, line);
                }
            }

            if (para.Lines.Count > 0)
            {
                para.DcpFirst = para.Lines[0].dcpFirst;
                para.DcpLim = para.Lines[^1].dcpLim;
            }

            output.DvrUsed = output.NoProgress ? 0 : vr - vrTop;
            output.DvrTopSpace = space;
            output.BBox = para.BBox;
            foreach (Attached attached in para.AttachedObjects)
            {
                output.BBox = Union(output.BBox, attached.BBox);
            }

            if (props.fswdir != input.Fswdir && input.Geometry != null && output.BBox.fDefined != 0)
            {
                FSRECT pageRect = input.Geometry.PageRect;
                TransformRectangle(props.fswdir, pageRect, output.BBox.fsrc, input.Fswdir, out output.BBox.fsrc);
            }

            return output;
        }

        private static void DestroyTextPara(Context ctx, IntPtr handle)
        {
            TextPara para = TryGet<TextPara>(handle);
            if (para == null)
            {
                return;
            }

            foreach (FSLINEDESCRIPTIONSINGLE line in para.Lines)
            {
                if (line.pfsbreakreclineclient != IntPtr.Zero)
                {
                    ctx.Txt.pfnDestroyLineBreakRecord(ctx.Client, line.pfsbreakreclineclient);
                }
            }

            para.Lines.Clear();
            foreach (Attached attached in para.AttachedObjects)
            {
                DestroyParaData(ctx, attached.IdObj, attached.FsPara);
                ctx.Gen.pfnDestroyParaclient(ctx.Client, attached.ParaClient);
            }

            para.AttachedObjects.Clear();
            FreeHandle(handle);
        }

        // ------------------------------------------------------------------
        // Geometry helpers.
        // ------------------------------------------------------------------

        private static FSBBOX Union(FSBBOX a, FSBBOX b)
        {
            if (b.fDefined == 0)
            {
                return a;
            }

            if (a.fDefined == 0)
            {
                return b;
            }

            return new FSBBOX { fDefined = True, fsrc = Union(a.fsrc, b.fsrc) };
        }

        private static FSRECT Union(FSRECT a, FSRECT b)
        {
            int u = Math.Min(a.u, b.u);
            int v = Math.Min(a.v, b.v);
            int u2 = Math.Max(a.u + a.du, b.u + b.du);
            int v2 = Math.Max(a.v + a.dv, b.v + b.dv);
            return new FSRECT(u, v, u2 - u, v2 - v);
        }

        /// <summary>
        /// Converts a rectangle between writing directions. Each direction's coordinate system has its origin in a
        /// corner of the page so that the page is in the positive area (fswdir bits: fUDirection, fVDirection, fUVertical).
        /// </summary>
        private static void TransformRectangle(uint fswdirIn, in FSRECT page, in FSRECT rect, uint fswdirOut, out FSRECT result)
        {
            if (fswdirIn == fswdirOut)
            {
                result = rect;
                return;
            }

            // To the page's physical (ES) coordinates.
            FSRECT physical = ToPhysical(fswdirIn, page, rect);
            result = FromPhysical(fswdirOut, page, physical, fswdirIn);
        }

        private static FSRECT ToPhysical(uint fswdir, in FSRECT page, in FSRECT rect)
        {
            FSRECT r = rect;
            if ((fswdir & fUVertical) != 0)
            {
                r = new FSRECT(rect.v, rect.u, rect.dv, rect.du);
            }

            bool flipX = (fswdir & fUVertical) == 0 ? (fswdir & fUDirection) != 0 : (fswdir & fVDirection) != 0;
            bool flipY = (fswdir & fUVertical) == 0 ? (fswdir & fVDirection) != 0 : (fswdir & fUDirection) != 0;
            if (flipX)
            {
                r.u = (2 * page.u) + page.du - (r.u + r.du);
            }

            if (flipY)
            {
                r.v = (2 * page.v) + page.dv - (r.v + r.dv);
            }

            return r;
        }

        private static FSRECT FromPhysical(uint fswdir, in FSRECT page, in FSRECT physical, uint fswdirPage)
        {
            // Mirroring is its own inverse; a transposition is too.
            FSRECT r = physical;
            bool flipX = (fswdir & fUVertical) == 0 ? (fswdir & fUDirection) != 0 : (fswdir & fVDirection) != 0;
            bool flipY = (fswdir & fUVertical) == 0 ? (fswdir & fVDirection) != 0 : (fswdir & fUDirection) != 0;
            if (flipX)
            {
                r.u = (2 * page.u) + page.du - (r.u + r.du);
            }

            if (flipY)
            {
                r.v = (2 * page.v) + page.dv - (r.v + r.dv);
            }

            if ((fswdir & fUVertical) != 0)
            {
                r = new FSRECT(r.v, r.u, r.dv, r.du);
            }

            _ = fswdirPage;
            return r;
        }
    }
}
