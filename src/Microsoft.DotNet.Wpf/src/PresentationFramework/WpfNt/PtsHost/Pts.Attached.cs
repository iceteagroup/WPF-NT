// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    // Floaters and figures anchored in text (attached objects) and the text that flows around them.
    //
    // Simplified placement: a floater is placed at the top of the line its anchor is in, at the left, center or right
    // of the track (its HorizontalAlignment); a figure where the client's CalcFigurePosition puts it (its anchors and
    // offsets). Each becomes an obstacle of the page (or subpage): the following lines of every paragraph get the
    // interval left of it or right of it (the larger one for Both/Largest, none for None: lines go below it). Lines
    // are single (one interval per line, never two segments), there is no tight wrap (polygons), floaters do not move
    // to the next column or page, and a paragraph's ClearFloaters moves it below the obstacles on that side.
    internal static unsafe partial class Pts
    {
        /// <summary>An area text flows around (a placed floater or figure).</summary>
        private sealed class Obstacle
        {
            internal FSRECT Rect;          // including the distances to text
            internal FSKWRAP Wrap;
            internal int Side;             // -1: in the left half of the track, 1: right half, 0: centered
        }

        /// <summary>The obstacles of a page or subpage.</summary>
        private static List<Obstacle> Obstacles(Geometry geometry) => geometry?.Obstacles;

        /// <summary>
        /// The horizontal interval for a line at <paramref name="vr"/> (of about <paramref name="height"/>) in a track,
        /// moving <paramref name="vr"/> below obstacles that leave no room.
        /// </summary>
        private static void LineInterval(Geometry geometry, in FSRECT track, ref int vr, int height, out int ur, out int dur)
        {
            ur = track.u;
            dur = track.du;
            List<Obstacle> obstacles = Obstacles(geometry);
            if (obstacles == null || obstacles.Count == 0)
            {
                return;
            }

            for (int attempt = 0; attempt < 64; attempt++)
            {
                int start = track.u;
                int end = track.u + track.du;
                int below = int.MaxValue;
                bool blocked = false;
                foreach (Obstacle obstacle in obstacles)
                {
                    FSRECT r = obstacle.Rect;
                    if (r.v >= vr + Math.Max(1, height) || r.v + r.dv <= vr || r.u >= end || r.u + r.du <= start)
                    {
                        continue;
                    }

                    below = Math.Min(below, r.v + r.dv);
                    int leftRoom = r.u - start;
                    int rightRoom = end - (r.u + r.du);
                    switch (obstacle.Wrap)
                    {
                        case FSKWRAP.fskwrNone:
                            blocked = true;
                            break;
                        case FSKWRAP.fskwrLeft:
                            end = Math.Min(end, r.u);
                            break;
                        case FSKWRAP.fskwrRight:
                            start = Math.Max(start, r.u + r.du);
                            break;
                        default:
                            if (rightRoom >= leftRoom)
                            {
                                start = Math.Max(start, r.u + r.du);
                            }
                            else
                            {
                                end = Math.Min(end, r.u);
                            }

                            break;
                    }
                }

                if (!blocked && end - start > 0)
                {
                    ur = start;
                    dur = end - start;
                    return;
                }

                if (below == int.MaxValue)
                {
                    return;
                }

                vr = below;
            }
        }

        /// <summary>Moves <paramref name="vr"/> below the obstacles on the side(s) <paramref name="clear"/> asks for.</summary>
        private static int ClearObstacles(Geometry geometry, FSKCLEAR clear, in FSRECT track, int vr)
        {
            List<Obstacle> obstacles = Obstacles(geometry);
            if (clear == FSKCLEAR.fskclearNone || obstacles == null)
            {
                return vr;
            }

            foreach (Obstacle obstacle in obstacles)
            {
                FSRECT r = obstacle.Rect;
                if (r.u >= track.u + track.du || r.u + r.du <= track.u)
                {
                    continue;
                }

                bool left = obstacle.Side <= 0;
                bool right = obstacle.Side >= 0;
                if (clear == FSKCLEAR.fskclearBoth || (clear == FSKCLEAR.fskclearLeft && left) || (clear == FSKCLEAR.fskclearRight && right))
                {
                    vr = Math.Max(vr, r.v + r.dv);
                }
            }

            return vr;
        }

        /// <summary>
        /// Places the floaters and figures anchored in a formatted line (at the top of the line). Returns whether any was
        /// placed: the line is then formatted again around them.
        /// </summary>
        private static bool FormatAttachedObjects(Context ctx, TextPara para, IntPtr nmp, IntPtr line, int dcpFirst, int dcpLim, int vr, in FormatInput input)
        {
            Check(ctx.Txt.pfnGetNumberAttachedObjectsInTextLine(ctx.Client, line, nmp, dcpFirst, dcpLim, False, 0, out int count));
            if (count <= 0)
            {
                return false;
            }

            var names = new IntPtr[count];
            var ids = new int[count];
            var anchors = new int[count];
            int actual;
            fixed (IntPtr* rgnm = names)
            fixed (int* rgid = ids)
            fixed (int* rgdcp = anchors)
            {
                Check(ctx.Txt.pfnGetAttachedObjectsInTextLine(ctx.Client, line, nmp, dcpFirst, dcpLim, False, 0, count, rgnm, rgid, rgdcp, out actual));
            }

            return PlaceAttachedObjects(ctx, para, names, ids, Math.Min(actual, count), vr, input);
        }

        /// <summary>Places the floaters and figures anchored before the text of the line that starts at <paramref name="dcpFirst"/>.</summary>
        private static void FormatAttachedObjectsBeforeLine(Context ctx, TextPara para, IntPtr nmp, int dcpFirst, int vr, in FormatInput input)
        {
            Check(ctx.Txt.pfnGetNumberAttachedObjectsBeforeTextLine(ctx.Client, nmp, dcpFirst, out int count));
            if (count <= 0)
            {
                return;
            }

            var names = new IntPtr[count];
            var ids = new int[count];
            var anchors = new int[count];
            int actual;
            fixed (IntPtr* rgnm = names)
            fixed (int* rgid = ids)
            fixed (int* rgdcp = anchors)
            {
                Check(ctx.Txt.pfnGetAttachedObjectsBeforeTextLine(ctx.Client, nmp, dcpFirst, count, rgnm, rgid, rgdcp, out actual, out _));
            }

            PlaceAttachedObjects(ctx, para, names, ids, Math.Min(actual, count), vr, input);
        }

        private static bool PlaceAttachedObjects(Context ctx, TextPara para, IntPtr[] names, int[] ids, int count, int vr, in FormatInput input)
        {
            bool placed = false;
            for (int i = 0; i < count; i++)
            {
                IntPtr name = names[i];
                if (para.AttachedObjects.Exists(a => a.Nmp == name))
                {
                    continue;
                }

                Check(ctx.Gen.pfnCreateParaclient(ctx.Client, name, out IntPtr paraClient));
                var attached = new Attached { Nmp = name, ParaClient = paraClient, IdObj = ids[i], VrStart = vr };
                para.AttachedObjects.Add(attached);
                if (ids[i] == fsidobjFigure)
                {
                    PlaceFigure(ctx, attached, vr, input);
                }
                else
                {
                    PlaceFloater(ctx, attached, vr, input);
                }

                placed = true;
            }

            return placed;
        }

        private static void PlaceFloater(Context ctx, Attached attached, int vr, in FormatInput input)
        {
            ref readonly FSFLOATERCBK cbk = ref ctx.FloaterCallbacks(FloaterId);
            Check(cbk.pfnGetFloaterProperties(ctx.Client, attached.Nmp, input.Fswdir, out FSFLOATERPROPS props));
            IntPtr content;
            int width, height;
            if (input.Finite)
            {
                int available = Math.Max(1, input.Rect.v + input.Rect.dv - vr);
                Check(cbk.pfnFormatFloaterContentFinite(ctx.Client, attached.ParaClient, IntPtr.Zero, False, attached.Nmp, IntPtr.Zero, False, False,
                    input.Fswdir, True, input.Rect.du, available, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA.fsksuppresshardbreakbeforefirstparaNone,
                    out _, out content, out IntPtr breakOut, out width, out height, out _, out _, out _));
                if (breakOut != IntPtr.Zero)
                {
                    cbk.pfnDestroyFloaterContentBreakRecord(ctx.Client, breakOut);
                }
            }
            else
            {
                Check(cbk.pfnFormatFloaterContentBottomless(ctx.Client, attached.ParaClient, attached.Nmp, False, input.Fswdir, True,
                    input.Rect.du, BottomlessHeight, out _, out content, out width, out height, out _, out _, out _));
            }

            width = Math.Clamp(width, 0, input.Rect.du);
            int u = props.fskfloatalignment switch
            {
                FSKFLOATALIGNMENT.fskfloatalignCenter => input.Rect.u + ((input.Rect.du - width) / 2),
                FSKFLOATALIGNMENT.fskfloatalignMax => input.Rect.u + input.Rect.du - width,
                _ => input.Rect.u,
            };
            var floater = new Floater { Context = ctx, Nm = attached.Nmp, Content = content, Rect = new FSRECT(u, vr, width, height) };
            attached.IdObj = FloaterId;
            attached.FsPara = floater.Handle;
            attached.DvrUsed = height;
            attached.BBox = new FSBBOX { fDefined = True, fsrc = floater.Rect };
            int side = props.fskfloatalignment switch
            {
                FSKFLOATALIGNMENT.fskfloatalignCenter => 0,
                FSKFLOATALIGNMENT.fskfloatalignMax => 1,
                _ => -1,
            };
            FSKWRAP wrap = props.fFloat == 0 || props.fskfloatalignment == FSKFLOATALIGNMENT.fskfloatalignCenter ? FSKWRAP.fskwrNone : props.fskwr;
            AddObstacle(input.Geometry, new FSRECT(u - props.durDistTextLeft, vr - props.dvrDistTextTop,
                width + props.durDistTextLeft + props.durDistTextRight, height + props.dvrDistTextTop + props.dvrDistTextBottom), wrap, side);
        }

        private static void PlaceFigure(Context ctx, Attached attached, int vr, in FormatInput input)
        {
            Check(ctx.Fig.pfnGetFigureProperties(ctx.Client, attached.ParaClient, attached.Nmp, True, input.Fswdir, FromBoolean(!input.Finite),
                out int dur, out int dvr, out FSFIGUREPROPS props, out _, out _,
                out int distLeft, out int distRight, out int distTop, out int distBottom));
            FSRECT page = input.Geometry?.PageRect ?? input.Rect;
            FSRECT margin = input.Geometry?.MarginRect ?? input.Rect;
            FSRECT track = input.Rect;
            FSRECT paragraph = new FSRECT(track.u, vr, track.du, track.dv);
            FSRECT refU = props.fskrefU switch { FSKREF.fskrefPage => page, FSKREF.fskrefMargin => margin, _ => track };
            FSRECT refV = props.fskrefV switch { FSKREF.fskrefPage => page, FSKREF.fskrefMargin => margin, FSKREF.fskrefParagraph => paragraph, FSKREF.fskrefChar => paragraph, _ => track };
            int u = props.fskalfU switch
            {
                FSKALIGNFIG.fskalfCenter => refU.u + ((refU.du - dur) / 2),
                FSKALIGNFIG.fskalfMax => refU.u + refU.du - dur,
                _ => refU.u,
            };
            int v = props.fskalfV switch
            {
                FSKALIGNFIG.fskalfCenter => refV.v + ((refV.dv - dvr) / 2),
                FSKALIGNFIG.fskalfMax => refV.v + refV.dv - dvr,
                _ => refV.v,
            };
            var preliminary = new FSRECT(u, v, dur, dvr);
            Check(ctx.Fig.pfnCalcFigurePosition(ctx.Client, attached.ParaClient, attached.Nmp, input.Fswdir, ref page, ref margin, ref track, ref preliminary,
                True, True, out _, out FSRECT flow, out _, out FSBBOX bbox, out _));
            var figure = new Figure { Context = ctx, FlowAround = flow, BBox = bbox.fDefined != 0 ? bbox : new FSBBOX { fDefined = True, fsrc = flow } };
            attached.FsPara = figure.Handle;
            attached.VrStart = flow.v;
            attached.DvrUsed = flow.dv;
            attached.BBox = figure.BBox;
            int center = track.u + (track.du / 2);
            int side = flow.u + flow.du <= center ? -1 : flow.u >= center ? 1 : 0;
            AddObstacle(input.Geometry, new FSRECT(flow.u - distLeft, flow.v - distTop, flow.du + distLeft + distRight, flow.dv + distTop + distBottom), props.fskwrap, side);
        }

        private static void AddObstacle(Geometry geometry, FSRECT rect, FSKWRAP wrap, int side)
        {
            if (geometry != null)
            {
                geometry.Obstacles ??= new List<Obstacle>();
                geometry.Obstacles.Add(new Obstacle { Rect = rect, Wrap = wrap, Side = side });
            }
        }

        private static void DestroyFigure(IntPtr handle)
        {
            FreeHandle(handle);
        }

        /// <summary>The bottom of the obstacles of a page or subpage (floaters below the last paragraph extend it).</summary>
        private static int ObstaclesBottom(Geometry geometry)
        {
            int bottom = int.MinValue;
            if (geometry?.Obstacles != null)
            {
                foreach (Obstacle obstacle in geometry.Obstacles)
                {
                    bottom = Math.Max(bottom, obstacle.Rect.v + obstacle.Rect.dv);
                }
            }

            return bottom;
        }
    }
}
