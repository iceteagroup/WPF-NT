// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// WPF NT's managed PTS (docs/PLAN.md, section 5.3): the page/track/paragraph formatter behind WPF's flow layout.
    /// The 40k-line PtsHost client (MS.Internal.PtsHost) stays as it is: it describes the document through the PTS
    /// callbacks (sections, segments, paragraphs, text lines from WPF's TextFormatter, object handlers for
    /// containers, subpages, floaters and tables) and reads the formatted result back through the query API. This
    /// class implements the <c>Fs*</c> entry points of PTS.dll that <c>PTS</c> (Pts.cs) forwards to.
    /// </summary>
    /// <remarks>
    /// Formatted objects (pages, sections, tracks, text paragraphs, subtracks, subpages, floaters, figures, tables,
    /// break records) are managed objects named by handles from a table of their own. The handles are large values,
    /// distinct from the client's (small indexes into <c>PtsContext</c>'s table), because the client checks some
    /// opaque pointers with <c>PtsContext.IsValidHandle</c> (floater contents).
    /// </remarks>
    internal static unsafe partial class Pts
    {
        // ------------------------------------------------------------------
        // Errors.
        // ------------------------------------------------------------------

        /// <summary>A PTS error code raised by a client callback or by the engine; returned by the entry point.</summary>
        private sealed class FsException : Exception
        {
            internal FsException(int code) : base("PTS error " + code) => Code = code;

            internal readonly int Code;
        }

        private static void Check(int fserr)
        {
            if (fserr != fserrNone)
            {
                throw new FsException(fserr);
            }
        }

        // ------------------------------------------------------------------
        // Handle table.
        // ------------------------------------------------------------------

        private static readonly Dictionary<IntPtr, object> s_objects = new();
        private static long s_nextHandle = 0x40000000;

        private static IntPtr NewHandle(object obj)
        {
            lock (s_objects)
            {
                var handle = (IntPtr)(++s_nextHandle);
                s_objects.Add(handle, obj);
                return handle;
            }
        }

        private static T Get<T>(IntPtr handle) where T : class
        {
            lock (s_objects)
            {
                if (handle != IntPtr.Zero && s_objects.TryGetValue(handle, out object obj) && obj is T t)
                {
                    return t;
                }
            }

            throw new FsException(tserrInvalidParameter);
        }

        private static T TryGet<T>(IntPtr handle) where T : class
        {
            lock (s_objects)
            {
                return handle != IntPtr.Zero && s_objects.TryGetValue(handle, out object obj) ? obj as T : null;
            }
        }

        private static bool FreeHandle(IntPtr handle)
        {
            lock (s_objects)
            {
                return s_objects.Remove(handle);
            }
        }

        /// <summary>Base of the objects named by a handle.</summary>
        private abstract class FsObject
        {
            protected FsObject() => Handle = NewHandle(this);

            internal readonly IntPtr Handle;
        }

        // ------------------------------------------------------------------
        // Context.
        // ------------------------------------------------------------------

        /// <summary>The installed object handlers (CreateInstalledObjectsInfo): the client's subtrack and subpage handlers.</summary>
        private sealed class InstalledObjects : FsObject
        {
            internal FSIMETHODS Subtrack;
            internal FSIMETHODS Subpage;
        }

        /// <summary>The output of a client's GetObjectHandlerInfo: the floater or table callbacks it passes to PTS.</summary>
        private sealed class HandlerInfo : FsObject
        {
            internal bool HasFloater;
            internal FSFLOATERINIT Floater;
            internal bool HasTable;
            internal FSTABLEOBJINIT Table;
        }

        /// <summary>A PTS document context (CreateDocContext).</summary>
        private sealed class Context : FsObject
        {
            internal Context(ref FSCONTEXTINFO info)
            {
                Info = info;
                Installed = TryGet<InstalledObjects>(info.pInstalledObjects);
            }

            internal readonly FSCONTEXTINFO Info;
            internal readonly InstalledObjects Installed;
            internal IntPtr Client => Info.pfsclient;
            internal ref readonly FSCBKGEN Gen => ref Info.fscbk.cbkgen;
            internal ref readonly FSCBKTXT Txt => ref Info.fscbk.cbktxt;
            internal ref readonly FSCBKOBJ Obj => ref Info.fscbk.cbkobj;
            internal ref readonly FSCBKFIG Fig => ref Info.fscbk.cbkfig;

            // Object contexts of the installed handlers, by object id.
            private readonly Dictionary<int, IntPtr> _objectContexts = new();
            private HandlerInfo _floater;
            private HandlerInfo _table;

            /// <summary>The object context (pfssobjc) of an installed handler, created on first use.</summary>
            internal IntPtr ObjectContext(int idobj, in FSIMETHODS methods)
            {
                if (!_objectContexts.TryGetValue(idobj, out IntPtr objc))
                {
                    Check(methods.pfnCreateContext(Client, Handle, IntPtr.Zero, Info.fsffi, idobj, out objc));
                    _objectContexts.Add(idobj, objc);
                }

                return objc;
            }

            internal ref readonly FSFLOATERCBK FloaterCallbacks(int idobj)
            {
                if (_floater == null)
                {
                    var info = new HandlerInfo();
                    Check(Obj.pfnGetObjectHandlerInfo(Client, idobj, info.Handle));
                    if (!info.HasFloater)
                    {
                        throw new FsException(tserrInvalidObjectIdFetched);
                    }

                    _floater = info;
                }

                return ref _floater.Floater.fsfloatercbk;
            }

            internal ref readonly FSTABLEOBJINIT TableCallbacks(int idobj)
            {
                if (_table == null)
                {
                    var info = new HandlerInfo();
                    Check(Obj.pfnGetObjectHandlerInfo(Client, idobj, info.Handle));
                    if (!info.HasTable)
                    {
                        throw new FsException(tserrInvalidObjectIdFetched);
                    }

                    _table = info;
                }

                return ref _table.Table;
            }

            internal void Destroy()
            {
                foreach (KeyValuePair<int, IntPtr> pair in _objectContexts)
                {
                    if (Installed != null)
                    {
                        if (pair.Key == SubtrackId)
                        {
                            Installed.Subtrack.pfnDestroyContext(pair.Value);
                        }
                        else if (pair.Key == SubpageId)
                        {
                            Installed.Subpage.pfnDestroyContext(pair.Value);
                        }
                    }
                }

                _objectContexts.Clear();
                if (_floater != null)
                {
                    FreeHandle(_floater.Handle);
                }

                if (_table != null)
                {
                    FreeHandle(_table.Handle);
                }

                FreeHandle(Handle);
            }
        }

        // Object ids of the handlers WPF installs (PtsHost: ContainerParagraphId, SubpageParagraphId,
        // FloaterParagraphId, TableParagraphId).
        private const int SubtrackId = 0;
        private const int SubpageId = 1;
        private const int FloaterId = 2;
        private const int TableId = 3;

        // ------------------------------------------------------------------
        // Formatted objects.
        // ------------------------------------------------------------------

        /// <summary>
        /// The area being formatted (a page or a subpage): passed to the paragraph handlers as the opaque geometry
        /// (pfsgeom) they give back when they format their own tracks.
        /// </summary>
        private sealed class Geometry : FsObject
        {
            internal bool Finite;
            internal FSRECT PageRect;
            internal FSRECT MarginRect;
            internal uint Fswdir;
            internal List<Obstacle> Obstacles;
        }

        /// <summary>A formatted paragraph in a track.</summary>
        private sealed class Para
        {
            internal IntPtr Nmp;
            internal IntPtr ParaClient;
            internal int IdObj;
            internal IntPtr FsPara;        // object data: TextPara, subtrack, subpage, Floater, Table
            internal int DvrUsed;
            internal int DvrTopSpace;
            internal FSBBOX BBox;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal IntPtr McsIn;         // owned copy: the margin collapsing state above it when it was formatted
            internal bool SuppressIn;      // whether its top space was suppressed
            internal IntPtr McsOut;        // owned: the margin collapsing state below it
            internal FSKCLEAR ClearOut;
        }

        /// <summary>A track (column, subtrack content): a vertical list of paragraphs.</summary>
        private sealed class Track : FsObject
        {
            internal IntPtr Nms;
            internal FSRECT Rect;
            internal FSBBOX BBox;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal readonly List<Para> Paras = new();
        }

        /// <summary>A section of a page: its columns.</summary>
        private sealed class Section : FsObject
        {
            internal IntPtr Nms;
            internal uint Fswdir;
            internal FSRECT Rect;
            internal FSBBOX BBox;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal readonly List<Track> Columns = new();
        }

        /// <summary>A page (finite or bottomless).</summary>
        private sealed class Page : FsObject
        {
            internal Context Context;
            internal bool Finite;
            internal uint Fswdir;
            internal FSRECT PageRect;
            internal FSRECT Margin;
            internal FSRECT Body;
            internal FSBBOX BBox;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal Geometry Geometry;
            internal readonly List<Section> Sections = new();
        }

        /// <summary>A subtrack (the content of a container paragraph: Section, List, ListItem, Paragraph with blocks).</summary>
        private sealed class Subtrack : FsObject
        {
            internal Context Context;
            internal Track Track;
        }

        /// <summary>A subpage (table cell, figure, floater content): columns in their own coordinates.</summary>
        private sealed class Subpage : FsObject
        {
            internal Context Context;
            internal IntPtr Nms;
            internal uint Fswdir;
            internal FSRECT Rect;
            internal FSBBOX BBox;
            internal Geometry Geometry;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal readonly List<Track> Columns = new();
        }

        /// <summary>A text paragraph: lines from the client's FormatLine, and the floaters and figures anchored in it.</summary>
        private sealed class TextPara : FsObject
        {
            internal Context Context;
            internal uint Fswdir;
            internal int DcpFirst;
            internal int DcpLim;
            internal bool SuppressTopSpace;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal FSBBOX BBox;
            internal readonly List<FSLINEDESCRIPTIONSINGLE> Lines = new();
            internal readonly List<Attached> AttachedObjects = new();

            internal void BBoxUnion(FSRECT rect) => BBox = Union(BBox, new FSBBOX { fDefined = True, fsrc = rect });
        }

        /// <summary>A floater or figure anchored in a text paragraph.</summary>
        private sealed class Attached
        {
            internal IntPtr Nmp;
            internal IntPtr ParaClient;
            internal int IdObj;
            internal IntPtr FsPara;
            internal int VrStart;
            internal int DvrUsed;
            internal FSBBOX BBox;
        }

        /// <summary>A floater (BlockUIContainer in a track, or a Floater anchored in text).</summary>
        private sealed class Floater : FsObject
        {
            internal Context Context;
            internal IntPtr Nm;
            internal FSRECT Rect;
            internal IntPtr Content;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
        }

        /// <summary>A figure anchored in a text paragraph.</summary>
        private sealed class Figure : FsObject
        {
            internal Context Context;
            internal FSRECT FlowAround;
            internal FSBBOX BBox;
        }

        // ------------------------------------------------------------------
        // Break records.
        // ------------------------------------------------------------------

        /// <summary>Where a text paragraph continues: the character position and the client's line break record.</summary>
        private sealed class TextBreak : FsObject
        {
            internal int Dcp;
            internal IntPtr LineBreak;
        }

        /// <summary>Where a track continues: the paragraph and its break record (none: from its start).</summary>
        private sealed class TrackBreak : FsObject
        {
            internal IntPtr Nmp;
            internal int IdObj;
            internal IntPtr ParaBreak;
        }

        /// <summary>A page break record: the section and where its main track continues.</summary>
        private sealed class PageBreak : FsObject
        {
            internal IntPtr Nms;
            internal TrackBreak Track;
        }
    }
}
