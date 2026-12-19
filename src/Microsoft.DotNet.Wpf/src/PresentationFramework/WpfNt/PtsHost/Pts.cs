// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    // The entry points of PTS.dll (PresentationNative) that MS.Internal.PtsHost.UnsafeNativeMethods.PTS forwards to.
    // Each returns a PTS error code: fserrNone, or the code a client callback returned (fserrCallbackException: the
    // client keeps the exception in its PtsContext).
    internal static unsafe partial class Pts
    {
        private static int s_penaltyModule; // 0: not checked, 1: available, -1: not available

        /// <summary>
        /// Whether WPF's TextFormatter has LineServices (its context and the penalty module of the optimal paragraph
        /// can be created). PtsCache asks before it sets up an optimal-paragraph context (without one, lines are
        /// formatted one by one, as this engine does in any case); list markers are drawn by
        /// <see cref="Documents.ListMarkers"/> without it.
        /// </summary>
        internal static bool IsLineServicesAvailable
        {
            get
            {
                if (s_penaltyModule == 0)
                {
                    try
                    {
                        var context = new System.Windows.Media.TextFormatting.TextFormatterContext();
                        context.GetTextPenaltyModule().Dispose();
                        s_penaltyModule = 1;
                    }
                    catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException or NotImplementedException)
                    {
                        s_penaltyModule = -1;
                    }
                }

                return s_penaltyModule > 0;
            }
        }

        private static int Run(Action action)
        {
            try
            {
                action();
                return fserrNone;
            }
            catch (FsException e)
            {
                return e.Code;
            }
        }

        // ------------------------------------------------------------------
        // Context and object handlers.
        // ------------------------------------------------------------------

        internal static int CreateInstalledObjectsInfo(ref FSIMETHODS fssubtrackparamethods, ref FSIMETHODS fssubpageparamethods, out IntPtr pInstalledObjects, out int cInstalledObjects)
        {
            var installed = new InstalledObjects { Subtrack = fssubtrackparamethods, Subpage = fssubpageparamethods };
            pInstalledObjects = installed.Handle;
            cInstalledObjects = 4; // subtrack, subpage, floater, table
            return fserrNone;
        }

        internal static int DestroyInstalledObjectsInfo(IntPtr pInstalledObjects)
        {
            FreeHandle(pInstalledObjects);
            return fserrNone;
        }

        internal static int GetFloaterHandlerInfo(ref FSFLOATERINIT pfsfloaterinit, IntPtr pFloaterObjectInfo)
        {
            HandlerInfo info = TryGet<HandlerInfo>(pFloaterObjectInfo);
            if (info == null)
            {
                return tserrInvalidParameter;
            }

            info.Floater = pfsfloaterinit;
            info.HasFloater = true;
            return fserrNone;
        }

        internal static int GetTableObjHandlerInfo(ref FSTABLEOBJINIT pfstableobjinit, IntPtr pTableObjectInfo)
        {
            HandlerInfo info = TryGet<HandlerInfo>(pTableObjectInfo);
            if (info == null)
            {
                return tserrInvalidParameter;
            }

            info.Table = pfstableobjinit;
            info.HasTable = true;
            return fserrNone;
        }

        internal static int CreateDocContext(ref FSCONTEXTINFO fscontextinfo, out IntPtr pfscontext)
        {
            var ctx = new Context(ref fscontextinfo);
            pfscontext = ctx.Handle;
            return fserrNone;
        }

        internal static int DestroyDocContext(IntPtr pfscontext)
        {
            TryGet<Context>(pfscontext)?.Destroy();
            return fserrNone;
        }

        // ------------------------------------------------------------------
        // Pages.
        // ------------------------------------------------------------------

        internal static int FsCreatePageFinite(IntPtr pfscontext, IntPtr pfsBRPageStart, IntPtr fsnmSectStart, out FSFMTR pfsfmtrOut, out IntPtr ppfsPageOut, out IntPtr ppfsBRPageOut)
        {
            FSFMTR fmtr = default;
            IntPtr page = IntPtr.Zero, brOut = IntPtr.Zero;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfscontext);
                Page p = FormatPage(ctx, true, fsnmSectStart, TryGet<PageBreak>(pfsBRPageStart), out fmtr, out PageBreak br);
                page = p.Handle;
                brOut = br?.Handle ?? IntPtr.Zero;
            });
            pfsfmtrOut = fmtr;
            ppfsPageOut = page;
            ppfsBRPageOut = brOut;
            return fserr;
        }

        internal static int FsUpdateFinitePage(IntPtr pfscontext, IntPtr pfspage, IntPtr pfsBRPageStart, IntPtr fsnmSectStart, out FSFMTR pfsfmtrOut, out IntPtr ppfsBRPageOut)
        {
            FSFMTR fmtr = default;
            IntPtr brOut = IntPtr.Zero;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfscontext);
                Page page = Get<Page>(pfspage);
                DestroyPage(page);
                page.BBox = default;
                page.Update = FSKUPDATE.fskupdNew;
                FormatPageContent(ctx, page, fsnmSectStart, TryGet<PageBreak>(pfsBRPageStart), out fmtr, out PageBreak br);
                brOut = br?.Handle ?? IntPtr.Zero;
            });
            pfsfmtrOut = fmtr;
            ppfsBRPageOut = brOut;
            return fserr;
        }

        internal static int FsCreatePageBottomless(IntPtr pfscontext, IntPtr fsnmsect, out FSFMTRBL pfsfmtrbl, out IntPtr ppfspage)
        {
            IntPtr page = IntPtr.Zero;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfscontext);
                page = FormatPage(ctx, false, fsnmsect, null, out _, out _).Handle;
            });
            pfsfmtrbl = FSFMTRBL.fmtrblGoalReached;
            ppfspage = page;
            return fserr;
        }

        internal static int FsUpdateBottomlessPage(IntPtr pfscontext, IntPtr pfspage, IntPtr fsnmsect, out FSFMTRBL pfsfmtrbl)
        {
            // The main track of a one-column page is updated (unchanged paragraphs keep their result); otherwise the
            // whole page is formatted again, the client's paragraphs bringing their structure up to date as they are
            // fetched.
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfscontext);
                Page page = Get<Page>(pfspage);
                FSRECT margin = default;
                Check(ctx.Gen.pfnGetPageDimensions(ctx.Client, fsnmsect, out _, out _, out int durPage, out _, ref margin));
                if (margin.u == page.Margin.u && margin.du == page.Margin.du && durPage == page.PageRect.du && UpdateBottomlessTrack(ctx, page))
                {
                    return;
                }

                DestroyPage(page);
                page.BBox = default;
                page.Update = FSKUPDATE.fskupdNew;
                FormatPageContent(ctx, page, fsnmsect, null, out _, out _);
            });
            pfsfmtrbl = FSFMTRBL.fmtrblGoalReached;
            return fserr;
        }

        internal static int FsClearUpdateInfoInPage(IntPtr pfscontext, IntPtr pfspage)
        {
            Page page = TryGet<Page>(pfspage);
            if (page != null)
            {
                page.Update = FSKUPDATE.fskupdNoChange;
                foreach (Section section in page.Sections)
                {
                    section.Update = FSKUPDATE.fskupdInherited;
                    foreach (Track track in section.Columns)
                    {
                        ClearUpdateInfo(track);
                    }
                }
            }

            return fserrNone;
        }

        internal static int FsDestroyPage(IntPtr pfscontext, IntPtr pfspage)
        {
            return Run(() =>
            {
                Page page = TryGet<Page>(pfspage);
                if (page != null)
                {
                    FreeHandle(pfspage);
                    DestroyPage(page);
                }
            });
        }

        internal static int FsDestroyPageBreakRecord(IntPtr pfscontext, IntPtr pfsbreakrec)
        {
            return Run(() =>
            {
                PageBreak br = TryGet<PageBreak>(pfsbreakrec);
                if (br != null)
                {
                    FreeHandle(pfsbreakrec);
                    DestroyTrackBreak(Get<Context>(pfscontext), br.Track);
                }
            });
        }

        // ------------------------------------------------------------------
        // Subpages.
        // ------------------------------------------------------------------

        internal static int FsCreateSubpageFinite(IntPtr pfsContext, IntPtr pBRSubPageStart, int fFromPreviousPage, IntPtr nSeg, IntPtr pFtnRej, int fEmptyOk, int fSuppressTopSpace, uint fswdir, int lWidth, int lHeight, ref FSRECT rcMargin, int cColumns, FSCOLUMNINFO* rgColumnInfo, int fApplyColumnBalancing, int cSegmentAreas, IntPtr* rgnSegmentForArea, int* rgSpanForSegmentArea, int cHeightAreas, int* rgHeightForArea, int* rgSpanForHeightArea, int fAllowOverhangBottom, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA fsksuppresshardbreakbeforefirstparaIn, out FSFMTR fsfmtr, out IntPtr pSubPage, out IntPtr pBRSubPageOut, out int dvrUsed, out FSBBOX fsBBox, out IntPtr pfsMcsClient, out int topSpace)
        {
            FSFMTR fmtr = default;
            IntPtr subpage = IntPtr.Zero, brOut = IntPtr.Zero, mcs = IntPtr.Zero;
            int used = 0, top = 0;
            FSBBOX bbox = default;
            FSRECT margin = rcMargin;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                Subpage s = FormatSubpage(ctx, null, nSeg, true, TryGet<TrackBreak>(pBRSubPageStart), fFromPreviousPage != 0, fEmptyOk != 0, fSuppressTopSpace != 0,
                    fswdir, lWidth, lHeight, margin, cColumns, rgColumnInfo, out fmtr.kstop, out TrackBreak br, out used, out bbox, out mcs, out top);
                subpage = s.Handle;
                brOut = br?.Handle ?? IntPtr.Zero;
            });
            fsfmtr = fmtr;
            pSubPage = subpage;
            pBRSubPageOut = brOut;
            dvrUsed = used;
            fsBBox = bbox;
            pfsMcsClient = mcs;
            topSpace = top;
            return fserr;
        }

        internal static int FsCreateSubpageBottomless(IntPtr pfsContext, IntPtr nSeg, int fSuppressTopSpace, uint fswdir, int lWidth, int urMargin, int durMargin, int vrMargin, int cColumns, FSCOLUMNINFO* rgColumnInfo, int cSegmentAreas, IntPtr* rgnSegmentForArea, int* rgSpanForSegmentArea, int cHeightAreas, int* rgHeightForArea, int* rgSpanForHeightArea, int fINterrruptible, out FSFMTRBL pfsfmtr, out IntPtr ppSubPage, out int pdvrUsed, out FSBBOX pfsBBox, out IntPtr pfsMcsClient, out int pTopSpace, out int fPageBecomesUninterruptible)
        {
            IntPtr subpage = IntPtr.Zero, mcs = IntPtr.Zero;
            int used = 0, top = 0;
            FSBBOX bbox = default;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                Subpage s = FormatSubpage(ctx, null, nSeg, false, null, false, false, fSuppressTopSpace != 0,
                    fswdir, lWidth, 0, new FSRECT(urMargin, vrMargin, durMargin, BottomlessHeight), cColumns, rgColumnInfo, out _, out TrackBreak br, out used, out bbox, out mcs, out top);
                DestroyTrackBreak(ctx, br);
                subpage = s.Handle;
            });
            pfsfmtr = FSFMTRBL.fmtrblGoalReached;
            ppSubPage = subpage;
            pdvrUsed = used;
            pfsBBox = bbox;
            pfsMcsClient = mcs;
            pTopSpace = top;
            fPageBecomesUninterruptible = False;
            return fserr;
        }

        internal static int FsUpdateBottomlessSubpage(IntPtr pfsContext, IntPtr pfsSubpage, IntPtr nmSeg, int fSuppressTopSpace, uint fswdir, int lWidth, int urMargin, int durMargin, int vrMargin, int cColumns, FSCOLUMNINFO* rgColumnInfo, int cSegmentAreas, IntPtr* rgnSegmentForArea, int* rgSpanForSegmentArea, int cHeightAreas, int* rgHeightForArea, int* rgSpanForHeightArea, int fINterrruptible, out FSFMTRBL pfsfmtr, out int pdvrUsed, out FSBBOX pfsBBox, out IntPtr pfsMcsClient, out int pTopSpace, out int fPageBecomesUninterruptible)
        {
            IntPtr mcs = IntPtr.Zero;
            int used = 0, top = 0;
            FSBBOX bbox = default;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                Subpage s = Get<Subpage>(pfsSubpage);
                ClearSubpage(ctx, s);
                FormatSubpage(ctx, s, nmSeg, false, null, false, false, fSuppressTopSpace != 0,
                    fswdir, lWidth, 0, new FSRECT(urMargin, vrMargin, durMargin, BottomlessHeight), cColumns, rgColumnInfo, out _, out TrackBreak br, out used, out bbox, out mcs, out top);
                DestroyTrackBreak(ctx, br);
            });
            pfsfmtr = FSFMTRBL.fmtrblGoalReached;
            pdvrUsed = used;
            pfsBBox = bbox;
            pfsMcsClient = mcs;
            pTopSpace = top;
            fPageBecomesUninterruptible = False;
            return fserr;
        }

        internal static int FsCompareSubpages(IntPtr pfsContext, IntPtr pfsSubpageOld, IntPtr pfsSubpageNew, out FSCOMPRESULT fsCompResult)
        {
            fsCompResult = pfsSubpageOld == pfsSubpageNew ? FSCOMPRESULT.fscmprNoChange : FSCOMPRESULT.fscmprChangeInside;
            return fserrNone;
        }

        internal static int FsClearUpdateInfoInSubpage(IntPtr pfscontext, IntPtr pSubpage)
        {
            Subpage subpage = TryGet<Subpage>(pSubpage);
            if (subpage != null)
            {
                ClearUpdateInfo(subpage);
            }

            return fserrNone;
        }

        internal static int FsDestroySubpage(IntPtr pfsContext, IntPtr pSubpage)
        {
            return Run(() => DestroySubpage(pSubpage));
        }

        internal static int FsDuplicateSubpageBreakRecord(IntPtr pfsContext, IntPtr pBreakRecSubPageIn, out IntPtr ppBreakRecSubPageOut)
        {
            IntPtr dup = IntPtr.Zero;
            int fserr = Run(() => dup = DuplicateTrackBreak(Get<Context>(pfsContext), TryGet<TrackBreak>(pBreakRecSubPageIn))?.Handle ?? IntPtr.Zero);
            ppBreakRecSubPageOut = dup;
            return fserr;
        }

        internal static int FsDestroySubpageBreakRecord(IntPtr pfscontext, IntPtr pfsbreakrec)
        {
            return Run(() => DestroyTrackBreak(Get<Context>(pfscontext), TryGet<TrackBreak>(pfsbreakrec)));
        }

        internal static int FsGetSubpageColumnBalancingInfo(IntPtr pfsContext, IntPtr pSubpage, out uint fswdir, out int lLineNumber, out int lLineHeights, out int lMinimumLineHeight)
        {
            Subpage subpage = TryGet<Subpage>(pSubpage);
            fswdir = subpage?.Fswdir ?? fswdirES;
            lLineNumber = 0;
            lLineHeights = 0;
            lMinimumLineHeight = 0;
            return fserrNone;
        }

        internal static int FsGetNumberSubpageFootnotes(IntPtr pfsContext, IntPtr pSubpage, out int cFootnotes)
        {
            cFootnotes = 0;
            return fserrNone;
        }

        internal static int FsGetSubpageFootnoteInfo(IntPtr pfsContext, IntPtr pSubpage, int cArraySize, int indexStart, out uint fswdir, FSFTNINFO* rgFootnoteInfo, out int indexLim)
        {
            fswdir = TryGet<Subpage>(pSubpage)?.Fswdir ?? fswdirES;
            indexLim = indexStart;
            return fserrNone;
        }

        internal static int FsTransferDisplayInfoSubpage(IntPtr pfsContext, IntPtr pSubpageOld, IntPtr pfsSubpageNew) => fserrNone;

        // ------------------------------------------------------------------
        // Subtracks.
        // ------------------------------------------------------------------

        internal static int FsFormatSubtrackFinite(IntPtr pfsContext, IntPtr pfsBRSubtackIn, int fFromPreviousPage, IntPtr fsnmSegment, int iArea, IntPtr pfsFtnRej, IntPtr pfsGeom, int fEmptyOk, int fSuppressTopSpace, uint fswdir, ref FSRECT fsRectToFill, IntPtr pfsMcsClientIn, FSKCLEAR fsKClearIn, FSKSUPPRESSHARDBREAKBEFOREFIRSTPARA fsksuppresshardbreakbeforefirstpara, out FSFMTR pfsfmtr, out IntPtr ppfsSubtrack, out IntPtr pfsBRSubtrackOut, out int pdvrUsed, out FSBBOX pfsBBox, out IntPtr ppfsMcsClientOut, out FSKCLEAR pfsKClearOut, out int pTopSpace)
        {
            FormatOutput output = default;
            IntPtr subtrack = IntPtr.Zero;
            FSRECT rect = fsRectToFill;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                var input = new FormatInput
                {
                    Geometry = TryGet<Geometry>(pfsGeom),
                    Finite = true,
                    Fswdir = fswdir,
                    Rect = rect,
                    McsIn = pfsMcsClientIn,
                    SuppressTopSpace = fSuppressTopSpace != 0,
                    EmptyOk = fEmptyOk != 0,
                    BreakIn = pfsBRSubtackIn,
                    BreakFromPreviousPage = fFromPreviousPage != 0,
                    ClearIn = fsKClearIn,
                };
                subtrack = FormatSubtrack(ctx, null, fsnmSegment, input, out output).Handle;
            });
            pfsfmtr = new FSFMTR { kstop = output.Kstop };
            ppfsSubtrack = subtrack;
            pfsBRSubtrackOut = output.BreakOut;
            pdvrUsed = output.DvrUsed;
            pfsBBox = output.BBox;
            ppfsMcsClientOut = output.McsOut;
            pfsKClearOut = output.ClearOut;
            pTopSpace = output.DvrTopSpace;
            return fserr;
        }

        internal static int FsFormatSubtrackBottomless(IntPtr pfsContext, IntPtr fsnmSegment, int iArea, IntPtr pfsGeom, int fSuppressTopSpace, uint fswdir, int ur, int dur, int vr, IntPtr pfsMcsClientIn, FSKCLEAR fsKClearIn, int fCanBeInterruptedIn, out FSFMTRBL pfsfmtrbl, out IntPtr ppfsSubtrack, out int pdvrUsed, out FSBBOX pfsBBox, out IntPtr ppfsMcsClientOut, out FSKCLEAR pfsKClearOut, out int pTopSpace, out int pfCanBeInterruptedOut)
        {
            FormatOutput output = default;
            IntPtr subtrack = IntPtr.Zero;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                var input = new FormatInput
                {
                    Geometry = TryGet<Geometry>(pfsGeom),
                    Finite = false,
                    Fswdir = fswdir,
                    Rect = new FSRECT(ur, vr, dur, BottomlessHeight),
                    McsIn = pfsMcsClientIn,
                    SuppressTopSpace = fSuppressTopSpace != 0,
                    ClearIn = fsKClearIn,
                };
                subtrack = FormatSubtrack(ctx, null, fsnmSegment, input, out output).Handle;
            });
            pfsfmtrbl = FSFMTRBL.fmtrblGoalReached;
            ppfsSubtrack = subtrack;
            pdvrUsed = output.DvrUsed;
            pfsBBox = output.BBox;
            ppfsMcsClientOut = output.McsOut;
            pfsKClearOut = output.ClearOut;
            pTopSpace = output.DvrTopSpace;
            pfCanBeInterruptedOut = False;
            return fserr;
        }

        internal static int FsUpdateBottomlessSubtrack(IntPtr pfsContext, IntPtr pfsSubtrack, IntPtr fsnmSegment, int iArea, IntPtr pfsGeom, int fSuppressTopSpace, uint fswdir, int ur, int dur, int vr, IntPtr pfsMcsClientIn, FSKCLEAR fsKClearIn, int fCanBeInterruptedIn, out FSFMTRBL pfsfmtrbl, out int pdvrUsed, out FSBBOX pfsBBox, out IntPtr ppfsMcsClientOut, out FSKCLEAR pfsKClearOut, out int pTopSpace, out int pfCanBeInterruptedOut)
        {
            FormatOutput output = default;
            int fserr = Run(() =>
            {
                Context ctx = Get<Context>(pfsContext);
                Subtrack subtrack = Get<Subtrack>(pfsSubtrack);
                ClearTrack(ctx, subtrack.Track);
                var input = new FormatInput
                {
                    Geometry = TryGet<Geometry>(pfsGeom),
                    Finite = false,
                    Fswdir = fswdir,
                    Rect = new FSRECT(ur, vr, dur, BottomlessHeight),
                    McsIn = pfsMcsClientIn,
                    SuppressTopSpace = fSuppressTopSpace != 0,
                    ClearIn = fsKClearIn,
                };
                FormatSubtrack(ctx, subtrack, fsnmSegment, input, out output);
            });
            pfsfmtrbl = FSFMTRBL.fmtrblGoalReached;
            pdvrUsed = output.DvrUsed;
            pfsBBox = output.BBox;
            ppfsMcsClientOut = output.McsOut;
            pfsKClearOut = output.ClearOut;
            pTopSpace = output.DvrTopSpace;
            pfCanBeInterruptedOut = False;
            return fserr;
        }

        internal static int FsSynchronizeBottomlessSubtrack(IntPtr pfsContext, IntPtr pfsSubtrack, IntPtr pfsGeom, uint fswdir, int vrShift) => fserrNone;

        internal static int FsCompareSubtrack(IntPtr pfsContext, IntPtr pfsSubtrackOld, IntPtr pfsSubtrackNew, uint fswdir, out FSCOMPRESULT fsCompResult, out int dvrShifted)
        {
            fsCompResult = pfsSubtrackOld == pfsSubtrackNew ? FSCOMPRESULT.fscmprNoChange : FSCOMPRESULT.fscmprChangeInside;
            dvrShifted = 0;
            return fserrNone;
        }

        internal static int FsClearUpdateInfoInSubtrack(IntPtr pfsContext, IntPtr pfsSubtrack)
        {
            Subtrack subtrack = TryGet<Subtrack>(pfsSubtrack);
            if (subtrack != null)
            {
                ClearUpdateInfo(subtrack.Track);
            }

            return fserrNone;
        }

        internal static int FsDestroySubtrack(IntPtr pfsContext, IntPtr pfsSubtrack)
        {
            return Run(() => DestroySubtrack(pfsSubtrack));
        }

        internal static int FsDuplicateSubtrackBreakRecord(IntPtr pfsContext, IntPtr pfsBRSubtrackIn, out IntPtr ppfsBRSubtrackOut)
        {
            IntPtr dup = IntPtr.Zero;
            int fserr = Run(() => dup = DuplicateTrackBreak(Get<Context>(pfsContext), TryGet<TrackBreak>(pfsBRSubtrackIn))?.Handle ?? IntPtr.Zero);
            ppfsBRSubtrackOut = dup;
            return fserr;
        }

        internal static int FsDestroySubtrackBreakRecord(IntPtr pfscontext, IntPtr pfsbreakrec)
        {
            return Run(() => DestroyTrackBreak(Get<Context>(pfscontext), TryGet<TrackBreak>(pfsbreakrec)));
        }

        internal static int FsGetSubtrackColumnBalancingInfo(IntPtr pfscontext, IntPtr pfsSubtrack, uint fswdir, out int lLineNumber, out int lLineHeights, out int lMinimumLineHeight)
        {
            lLineNumber = 0;
            lLineHeights = 0;
            lMinimumLineHeight = 0;
            return fserrNone;
        }

        internal static int FsGetNumberSubtrackFootnotes(IntPtr pfscontext, IntPtr pfsSubtrack, out int cFootnotes)
        {
            cFootnotes = 0;
            return fserrNone;
        }

        internal static int FsTransferDisplayInfoSubtrack(IntPtr pfscontext, IntPtr pfsSubtrackOld, IntPtr pfsSubtrackNew) => fserrNone;

        // ------------------------------------------------------------------
        // Queries.
        // ------------------------------------------------------------------

        private static FSTRACKDESCRIPTION Describe(Track track) => new FSTRACKDESCRIPTION
        {
            fsupdinf = new FSUPDATEINFO { fskupd = track.Update },
            nms = track.Nms,
            fsrc = track.Rect,
            fsbbox = track.BBox,
            fTrackRelativeToRect = False,
            pfstrack = track.Handle,
        };

        private static FSPARADESCRIPTION Describe(Para para) => new FSPARADESCRIPTION
        {
            fsupdinf = new FSUPDATEINFO { fskupd = para.Update },
            pfspara = para.FsPara,
            pfsparaclient = para.ParaClient,
            nmp = para.Nmp,
            idobj = para.IdObj,
            dvrUsed = para.DvrUsed,
            fsbbox = para.BBox,
            dvrTopSpace = para.DvrTopSpace,
        };

        private static int ParaList(List<Para> paras, int count, FSPARADESCRIPTION* list, out int actual)
        {
            actual = paras.Count;
            if (count < paras.Count)
            {
                return tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < paras.Count; i++)
            {
                list[i] = Describe(paras[i]);
            }

            return fserrNone;
        }

        private static int TrackList(List<Track> tracks, int count, FSTRACKDESCRIPTION* list, out int actual)
        {
            actual = tracks.Count;
            if (count < tracks.Count)
            {
                return tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < tracks.Count; i++)
            {
                list[i] = Describe(tracks[i]);
            }

            return fserrNone;
        }

        internal static int FsQueryPageDetails(IntPtr pfsContext, IntPtr pPage, out FSPAGEDETAILS pPageDetails)
        {
            pPageDetails = default;
            Page page = TryGet<Page>(pPage);
            if (page == null)
            {
                return tserrInvalidParameter;
            }

            pPageDetails.fskupd = page.Update;
            pPageDetails.fSimple = False;
            ref FSPAGEDETAILSCOMPLEX complex = ref pPageDetails.u.complex;
            complex.fswdirHeader = page.Fswdir;
            complex.fswdirFooter = page.Fswdir;
            complex.fskalpg = FSKALIGNPAGE.fskalpgTop;
            complex.fswdirPageProper = page.Fswdir;
            complex.fsupdinfPageBody = new FSUPDATEINFO { fskupd = page.Update };
            complex.fsrcPageBody = page.Body;
            complex.fsrcPageMarginActual = page.Margin;
            complex.fsbboxPageBody = page.BBox;
            complex.cSections = page.Sections.Count;
            complex.cFootnoteColumns = 0;
            return fserrNone;
        }

        internal static int FsQueryPageSectionList(IntPtr pfsContext, IntPtr pPage, int cArraySize, FSSECTIONDESCRIPTION* rgSectionDescription, out int cActualSize)
        {
            Page page = TryGet<Page>(pPage);
            cActualSize = page?.Sections.Count ?? 0;
            if (page == null || cArraySize < page.Sections.Count)
            {
                return page == null ? tserrInvalidParameter : tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < page.Sections.Count; i++)
            {
                Section section = page.Sections[i];
                rgSectionDescription[i] = new FSSECTIONDESCRIPTION
                {
                    fsupdinf = new FSUPDATEINFO { fskupd = section.Update },
                    nms = section.Nms,
                    fsrc = section.Rect,
                    fsbbox = section.BBox,
                    pfssection = section.Handle,
                };
            }

            return fserrNone;
        }

        internal static int FsQuerySectionDetails(IntPtr pfsContext, IntPtr pSection, out FSSECTIONDETAILS pSectionDetails)
        {
            pSectionDetails = default;
            Section section = TryGet<Section>(pSection);
            if (section == null)
            {
                return tserrInvalidParameter;
            }

            pSectionDetails.fFootnotesAsPagenotes = True;
            ref FSSECTIONDETAILSWITHPAGENOTES details = ref pSectionDetails.u.withpagenotes;
            details.fswdir = section.Fswdir;
            details.fsrcSectionBody = section.Rect;
            details.fsbboxSectionBody = section.BBox;
            details.cBasicColumns = section.Columns.Count;
            return fserrNone;
        }

        internal static int FsQuerySectionBasicColumnList(IntPtr pfsContext, IntPtr pSection, int cArraySize, FSTRACKDESCRIPTION* rgColumnDescription, out int cActualSize)
        {
            Section section = TryGet<Section>(pSection);
            if (section == null)
            {
                cActualSize = 0;
                return tserrInvalidParameter;
            }

            return TrackList(section.Columns, cArraySize, rgColumnDescription, out cActualSize);
        }

        internal static int FsQueryTrackDetails(IntPtr pfsContext, IntPtr pTrack, out FSTRACKDETAILS pTrackDetails)
        {
            pTrackDetails = new FSTRACKDETAILS { cParas = TryGet<Track>(pTrack)?.Paras.Count ?? 0 };
            return fserrNone;
        }

        internal static int FsQueryTrackParaList(IntPtr pfsContext, IntPtr pTrack, int cParas, FSPARADESCRIPTION* rgParaDesc, out int cParaDesc)
        {
            Track track = TryGet<Track>(pTrack);
            if (track == null)
            {
                cParaDesc = 0;
                return tserrInvalidParameter;
            }

            return ParaList(track.Paras, cParas, rgParaDesc, out cParaDesc);
        }

        internal static int FsQuerySubpageDetails(IntPtr pfsContext, IntPtr pSubPage, out FSSUBPAGEDETAILS pSubPageDetails)
        {
            pSubPageDetails = default;
            Subpage subpage = TryGet<Subpage>(pSubPage);
            if (subpage == null)
            {
                return tserrInvalidParameter;
            }

            if (subpage.Columns.Count == 1)
            {
                pSubPageDetails.fSimple = True;
                pSubPageDetails.u.simple.fswdir = subpage.Fswdir;
                pSubPageDetails.u.simple.trackdescr = Describe(subpage.Columns[0]);
            }
            else
            {
                pSubPageDetails.fSimple = False;
                ref FSSUBPAGEDETAILSCOMPLEX complex = ref pSubPageDetails.u.complex;
                complex.nms = subpage.Nms;
                complex.fswdir = subpage.Fswdir;
                complex.fsrc = subpage.Rect;
                complex.fsbbox = subpage.BBox;
                complex.cBasicColumns = subpage.Columns.Count;
            }

            return fserrNone;
        }

        internal static int FsQuerySubpageBasicColumnList(IntPtr pfsContext, IntPtr pSubPage, int cArraySize, FSTRACKDESCRIPTION* rgColumnDescription, out int cActualSize)
        {
            Subpage subpage = TryGet<Subpage>(pSubPage);
            if (subpage == null)
            {
                cActualSize = 0;
                return tserrInvalidParameter;
            }

            return TrackList(subpage.Columns, cArraySize, rgColumnDescription, out cActualSize);
        }

        internal static int FsQuerySubtrackDetails(IntPtr pfsContext, IntPtr pSubTrack, out FSSUBTRACKDETAILS pSubTrackDetails)
        {
            pSubTrackDetails = default;
            Subtrack subtrack = TryGet<Subtrack>(pSubTrack);
            if (subtrack == null)
            {
                return tserrInvalidParameter;
            }

            pSubTrackDetails.fsupdinf = new FSUPDATEINFO { fskupd = subtrack.Track.Update };
            pSubTrackDetails.nms = subtrack.Track.Nms;
            pSubTrackDetails.fsrc = subtrack.Track.Rect;
            pSubTrackDetails.cParas = subtrack.Track.Paras.Count;
            return fserrNone;
        }

        internal static int FsQuerySubtrackParaList(IntPtr pfsContext, IntPtr pSubTrack, int cParas, FSPARADESCRIPTION* rgParaDesc, out int cParaDesc)
        {
            Subtrack subtrack = TryGet<Subtrack>(pSubTrack);
            if (subtrack == null)
            {
                cParaDesc = 0;
                return tserrInvalidParameter;
            }

            return ParaList(subtrack.Track.Paras, cParas, rgParaDesc, out cParaDesc);
        }

        internal static int FsQueryTextDetails(IntPtr pfsContext, IntPtr pPara, out FSTEXTDETAILS pTextDetails)
        {
            pTextDetails = default;
            TextPara para = TryGet<TextPara>(pPara);
            if (para == null)
            {
                return tserrInvalidParameter;
            }

            pTextDetails.fsktd = FSKTEXTDETAILS.fsktdFull;
            ref FSTEXTDETAILSFULL full = ref pTextDetails.u.full;
            full.fswdir = para.Fswdir;
            full.fsklines = FSKTEXTLINES.fsklinesNormal;
            full.fLinesComposite = False;
            full.cLines = para.Lines.Count;
            full.cAttachedObjects = para.AttachedObjects.Count;
            full.dcpFirst = para.DcpFirst;
            full.dcpLim = para.DcpLim;
            full.fDropCapPresent = False;
            full.fSuppressTopLineSpacing = FromBoolean(para.SuppressTopSpace);
            full.fUpdateInfoForLinesPresent = False;
            return fserrNone;
        }

        internal static int FsQueryLineListSingle(IntPtr pfsContext, IntPtr pPara, int cLines, FSLINEDESCRIPTIONSINGLE* rgLineDesc, out int cLineDesc)
        {
            TextPara para = TryGet<TextPara>(pPara);
            cLineDesc = para?.Lines.Count ?? 0;
            if (para == null || cLines < para.Lines.Count)
            {
                return para == null ? tserrInvalidParameter : tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < para.Lines.Count; i++)
            {
                rgLineDesc[i] = para.Lines[i];
            }

            return fserrNone;
        }

        internal static int FsQueryLineListComposite(IntPtr pfsContext, IntPtr pPara, int cElements, FSLINEDESCRIPTIONCOMPOSITE* rgLineDescription, out int cLineElements)
        {
            // Lines are never composite (FsQueryTextDetails reports simple lines).
            cLineElements = 0;
            return fserrNone;
        }

        internal static int FsQueryLineCompositeElementList(IntPtr pfsContext, IntPtr pLine, int cElements, FSLINEELEMENT* rgLineElement, out int cLineElements)
        {
            cLineElements = 0;
            return fserrNone;
        }

        internal static int FsQueryAttachedObjectList(IntPtr pfsContext, IntPtr pPara, int cAttachedObject, FSATTACHEDOBJECTDESCRIPTION* rgAttachedObjects, out int cAttachedObjectDesc)
        {
            TextPara para = TryGet<TextPara>(pPara);
            cAttachedObjectDesc = para?.AttachedObjects.Count ?? 0;
            if (para == null || cAttachedObject < para.AttachedObjects.Count)
            {
                return para == null ? tserrInvalidParameter : tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < para.AttachedObjects.Count; i++)
            {
                Attached attached = para.AttachedObjects[i];
                rgAttachedObjects[i] = new FSATTACHEDOBJECTDESCRIPTION
                {
                    fsupdinf = new FSUPDATEINFO { fskupd = para.Update },
                    pfspara = attached.FsPara,
                    pfsparaclient = attached.ParaClient,
                    nmp = attached.Nmp,
                    idobj = attached.IdObj,
                    vrStart = attached.VrStart,
                    dvrUsed = attached.DvrUsed,
                    fsbbox = attached.BBox,
                    dvrTopSpace = 0,
                };
            }

            return fserrNone;
        }

        internal static int FsQueryFloaterDetails(IntPtr pfsContext, IntPtr pfsfloater, out FSFLOATERDETAILS fsfloaterdetails)
        {
            Floater floater = TryGet<Floater>(pfsfloater);
            if (floater == null)
            {
                fsfloaterdetails = default;
                return tserrInvalidParameter;
            }

            fsfloaterdetails = new FSFLOATERDETAILS
            {
                fskupdContent = floater.Update,
                fsnmFloater = floater.Nm,
                fsrcFloater = floater.Rect,
                pfsFloaterContent = floater.Content,
            };
            return fserrNone;
        }

        internal static int FsQueryFigureObjectDetails(IntPtr pfsContext, IntPtr pPara, out FSFIGUREDETAILS fsFigureDetails)
        {
            Figure figure = TryGet<Figure>(pPara);
            if (figure == null)
            {
                fsFigureDetails = default;
                return tserrInvalidParameter;
            }

            fsFigureDetails = new FSFIGUREDETAILS { fsrcFlowAround = figure.FlowAround, fsbbox = figure.BBox, fsptPosPreliminary = new FSPOINT(figure.FlowAround.u, figure.FlowAround.v), fDelayed = False };
            return fserrNone;
        }

        // ------------------------------------------------------------------
        // Coordinate transformations.
        // ------------------------------------------------------------------

        internal static int FsTransformRectangle(uint fswdirIn, ref FSRECT rectPage, ref FSRECT rectTransform, uint fswdirOut, out FSRECT rectOut)
        {
            TransformRectangle(fswdirIn, rectPage, rectTransform, fswdirOut, out rectOut);
            return fserrNone;
        }

        internal static int FsTransformBbox(uint fswdirIn, ref FSRECT rectPage, ref FSBBOX bboxTransform, uint fswdirOut, out FSBBOX bboxOut)
        {
            bboxOut = bboxTransform;
            if (bboxTransform.fDefined != 0)
            {
                TransformRectangle(fswdirIn, rectPage, bboxTransform.fsrc, fswdirOut, out bboxOut.fsrc);
            }

            return fserrNone;
        }
    }
}
