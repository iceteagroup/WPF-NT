// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    internal static unsafe partial class Pts
    {
        // ------------------------------------------------------------------
        // Subtracks (the client's container paragraphs format their content through these).
        // ------------------------------------------------------------------

        private static Subtrack FormatSubtrack(Context ctx, Subtrack subtrack, IntPtr nms, in FormatInput input, out FormatOutput output)
        {
            subtrack ??= new Subtrack { Context = ctx, Track = new Track() };
            output = FormatTrack(ctx, subtrack.Track, nms, input);
            subtrack.Track.Rect = new FSRECT(input.Rect.u, input.Rect.v, input.Rect.du, output.DvrUsed);
            return subtrack;
        }

        private static void DestroySubtrack(IntPtr handle)
        {
            Subtrack subtrack = TryGet<Subtrack>(handle);
            if (subtrack != null)
            {
                DestroyTrack(subtrack.Context, subtrack.Track);
                FreeHandle(handle);
            }
        }

        // ------------------------------------------------------------------
        // Subpages (table cells, figures, floaters: columns in coordinates of their own).
        // ------------------------------------------------------------------

        private static Subpage FormatSubpage(
            Context ctx, Subpage subpage, IntPtr nms, bool finite, TrackBreak breakIn, bool breakFromPreviousPage, bool emptyOk,
            bool suppressTopSpace, uint fswdir, int width, int height, FSRECT margin, int columnCount, FSCOLUMNINFO* columns,
            out FSFMTRKSTOP kstop, out TrackBreak breakOut, out int dvrUsed, out FSBBOX bbox, out IntPtr mcsOut, out int topSpace)
        {
            subpage ??= new Subpage { Context = ctx };
            subpage.Nms = nms;
            subpage.Fswdir = fswdir;
            if (subpage.Geometry != null)
            {
                FreeHandle(subpage.Geometry.Handle);
            }

            subpage.Geometry = new Geometry { Finite = finite, PageRect = new FSRECT(0, 0, width, finite ? height : BottomlessHeight), MarginRect = margin, Fswdir = fswdir };
            kstop = FSFMTRKSTOP.fmtrGoalReached;
            breakOut = null;
            dvrUsed = 0;
            bbox = default;
            mcsOut = IntPtr.Zero;
            topSpace = 0;

            if (columnCount <= 0 || columns == null)
            {
                columnCount = 1;
            }

            TrackBreak trackBreak = breakIn;
            int ur = margin.u;
            for (int i = 0; i < columnCount; i++)
            {
                FSCOLUMNINFO column = columns != null ? columns[i] : new FSCOLUMNINFO { durWidth = margin.du };
                ur += column.durBefore;
                var track = new Track { Rect = new FSRECT(ur, margin.v, column.durWidth, finite ? margin.dv : BottomlessHeight) };
                ur += column.durWidth;
                track.Nms = nms;
                if (i > 0 && trackBreak == null)
                {
                    track.Rect.dv = 0;
                    subpage.Columns.Add(track);
                    continue;
                }

                var input = new FormatInput
                {
                    Geometry = subpage.Geometry,
                    Finite = finite,
                    Fswdir = fswdir,
                    Rect = track.Rect,
                    SuppressTopSpace = suppressTopSpace || i > 0,
                    EmptyOk = emptyOk || i > 0,
                    BreakIn = trackBreak?.Handle ?? IntPtr.Zero,
                    BreakFromPreviousPage = i == 0 && breakFromPreviousPage,
                };
                FormatOutput output = FormatTrack(ctx, track, nms, input);
                if (trackBreak != null && trackBreak != breakIn)
                {
                    DestroyTrackBreak(ctx, trackBreak);
                }

                trackBreak = TryGet<TrackBreak>(output.BreakOut);
                if (i == 0)
                {
                    topSpace = output.DvrTopSpace;
                    kstop = output.Kstop;
                }
                else if (output.Kstop != FSFMTRKSTOP.fmtrGoalReached || kstop >= FSFMTRKSTOP.fmtrNoProgressOutOfSpace)
                {
                    kstop = output.Kstop;
                }
                else
                {
                    kstop = FSFMTRKSTOP.fmtrGoalReached;
                }

                if (output.BreakOut == IntPtr.Zero)
                {
                    mcsOut = output.McsOut;
                }
                else
                {
                    DestroyMcs(ctx, output.McsOut);
                }

                track.Rect.dv = finite ? margin.dv : output.DvrUsed;
                subpage.Columns.Add(track);
                bbox = Union(bbox, track.BBox);
                dvrUsed = Math.Max(dvrUsed, output.DvrUsed);
            }

            breakOut = trackBreak;
            if (breakOut != null && kstop == FSFMTRKSTOP.fmtrGoalReached)
            {
                kstop = FSFMTRKSTOP.fmtrBrokenOutOfSpace;
            }

            int obstaclesBottom = ObstaclesBottom(subpage.Geometry);
            if (!finite && obstaclesBottom > margin.v + dvrUsed)
            {
                dvrUsed = obstaclesBottom - margin.v;
            }

            subpage.Rect = new FSRECT(0, 0, width, finite ? height : dvrUsed + margin.v);
            subpage.BBox = bbox;
            subpage.Update = FSKUPDATE.fskupdNew;
            return subpage;
        }

        private static void ClearSubpage(Context ctx, Subpage subpage)
        {
            foreach (Track column in subpage.Columns)
            {
                DestroyTrack(ctx, column);
            }

            subpage.Columns.Clear();
        }

        private static void DestroySubpage(IntPtr handle)
        {
            Subpage subpage = TryGet<Subpage>(handle);
            if (subpage != null)
            {
                FreeHandle(handle);
                ClearSubpage(subpage.Context, subpage);
                if (subpage.Geometry != null)
                {
                    FreeHandle(subpage.Geometry.Handle);
                }
            }
        }

        // ------------------------------------------------------------------
        // Floaters as paragraphs of a track (BlockUIContainer).
        // ------------------------------------------------------------------

        private static FormatOutput FormatFloaterInTrack(Context ctx, IntPtr nmp, IntPtr paraClient, in FormatInput input)
        {
            ref readonly FSFLOATERCBK cbk = ref ctx.FloaterCallbacks(FloaterId);
            var output = new FormatOutput { Kstop = FSFMTRKSTOP.fmtrGoalReached };
            Check(cbk.pfnGetFloaterProperties(ctx.Client, nmp, input.Fswdir, out FSFLOATERPROPS props));
            int space = 0;
            if (input.BreakIn == IntPtr.Zero)
            {
                Check(ctx.Obj.pfnConvertMcsclient(ctx.Client, paraClient, nmp, input.Fswdir, input.McsIn, FromBoolean(input.SuppressTopSpace), out space));
            }

            IntPtr content;
            int width, height;
            FSBBOX contentBBox;
            if (input.Finite)
            {
                Check(cbk.pfnFormatFloaterContentFinite(ctx.Client, paraClient, input.BreakIn, FromBoolean(input.BreakFromPreviousPage), nmp, IntPtr.Zero,
                    FromBoolean(input.EmptyOk), FromBoolean(input.SuppressTopSpace), input.Fswdir, True, input.Rect.du, Math.Max(0, input.Rect.dv - space),
                    FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone,
                    out FSFMTR fmtr, out content, out IntPtr breakOut, out width, out height, out contentBBox, out _, out _));
                output.Kstop = fmtr.kstop;
                output.BreakOut = breakOut;
                if (output.NoProgress)
                {
                    if (content != IntPtr.Zero)
                    {
                        cbk.pfnDestroyFloaterContent(content);
                    }

                    return output;
                }
            }
            else
            {
                Check(cbk.pfnFormatFloaterContentBottomless(ctx.Client, paraClient, nmp, FromBoolean(input.SuppressTopSpace), input.Fswdir, True,
                    input.Rect.du, BottomlessHeight, out _, out content, out width, out height, out contentBBox, out _, out _));
            }

            int u = props.fskfloatalignment switch
            {
                FSKFLOATALIGNMENT.fskfloatalignCenter => input.Rect.u + ((input.Rect.du - width) / 2),
                FSKFLOATALIGNMENT.fskfloatalignMax => input.Rect.u + input.Rect.du - width,
                _ => input.Rect.u,
            };
            var floater = new Floater { Context = ctx, Nm = nmp, Content = content, Rect = new FSRECT(u, input.Rect.v + space, width, height) };
            output.FsPara = floater.Handle;
            if (output.BreakOut == IntPtr.Zero)
            {
                Check(cbk.pfnGetMCSClientAfterFloater(ctx.Client, paraClient, nmp, input.Fswdir, input.McsIn, out output.McsOut));
            }

            output.DvrUsed = space + height;
            output.DvrTopSpace = space;
            output.BBox = new FSBBOX { fDefined = True, fsrc = floater.Rect };
            _ = contentBBox;
            return output;
        }

        private static void DestroyFloater(Context ctx, IntPtr handle)
        {
            Floater floater = TryGet<Floater>(handle);
            if (floater != null)
            {
                FreeHandle(handle);
                if (floater.Content != IntPtr.Zero)
                {
                    ctx.FloaterCallbacks(FloaterId).pfnDestroyFloaterContent(floater.Content);
                }
            }
        }
    }
}
