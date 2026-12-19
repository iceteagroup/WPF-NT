// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // Fields named as in the PTS headers and in Pts.cs

using static MS.Internal.PtsHost.UnsafeNativeMethods.PTS;

namespace MS.Internal.WpfNt.Interop
{
    // The table object handler: PTS formats tables itself, asking the client (TableParagraph, RowParagraph,
    // CellParagraph, TableParaClient) for the rows, their properties and cells, the column widths (AutofitTable) and
    // each cell's content (a subpage the client formats). Rows are stacked; a row is as high as its tallest cell (a
    // cell spanning rows is set on its last row); rows break between pages, a row is not split.
    internal static unsafe partial class Pts
    {
        /// <summary>A formatted table (also its "table proper": no captions).</summary>
        private sealed class Table : FsObject
        {
            internal Context Context;
            internal IntPtr Nm;
            internal FSRECT Rect;
            internal uint Fswdir;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal readonly List<TableRow> Rows = new();
            internal readonly HashSet<IntPtr> Cells = new();
        }

        /// <summary>A formatted row of a table.</summary>
        private sealed class TableRow : FsObject
        {
            internal IntPtr Nm;
            internal int DvrRow;
            internal int DvrAbove;
            internal int DvrBelow;
            internal FSKTABLEROWBOUNDARY BoundaryAbove;
            internal FSKTABLEROWBOUNDARY BoundaryBelow;
            internal FSKUPDATE Update = FSKUPDATE.fskupdNew;
            internal IntPtr[] Cells = Array.Empty<IntPtr>();
            internal FSTABLEKCELLMERGE[] Merge = Array.Empty<FSTABLEKCELLMERGE>();
        }

        /// <summary>Where a table continues on the next page: the row.</summary>
        private sealed class TableBreak : FsObject
        {
            internal IntPtr NmRow;
        }

        /// <summary>A cell spanning rows, while its rows are formatted.</summary>
        private sealed class SpanningCell
        {
            internal IntPtr Cell;
            internal int Height;
            internal int Top;    // vr of the cell's top (content top of its first row), relative to the table
        }

        private static FormatOutput FormatTable(Context ctx, IntPtr nmp, IntPtr paraClient, in FormatInput input)
        {
            ref readonly FSTABLEOBJINIT init = ref ctx.TableCallbacks(TableId);
            ref readonly FSTABLECBKFETCH fetch = ref init.tablecbkfetch;
            ref readonly FSTABLECBKCELL cellCbk = ref init.tablecbkcell;
            var output = new FormatOutput { Kstop = FSFMTRKSTOP.fmtrGoalReached };

            Check(init.tableobjcbk.pfnGetTableProperties(ctx.Client, nmp, input.Fswdir, out FSTABLEOBJPROPS props));
            int space = 0;
            TableBreak breakIn = TryGet<TableBreak>(input.BreakIn);
            if (breakIn == null)
            {
                Check(ctx.Obj.pfnConvertMcsclient(ctx.Client, paraClient, nmp, input.Fswdir, input.McsIn, FromBoolean(input.SuppressTopSpace), out space));
            }

            Check(init.tableobjcbk.pfnAutofitTable(ctx.Client, paraClient, nmp, input.Fswdir, input.Rect.du, out int width));
            uint fswdirTable = props.fswdirTable;
            var table = new Table { Context = ctx, Nm = nmp, Fswdir = fswdirTable };
            output.FsPara = table.Handle;

            int u = props.ktablealignment switch
            {
                FSKTABLEOBJALIGNMENT.fsktableobjAlignRight => input.Rect.u + input.Rect.du - width,
                FSKTABLEOBJALIGNMENT.fsktableobjAlignCenter => input.Rect.u + ((input.Rect.du - width) / 2),
                _ => input.Rect.u,
            };
            int vrTop = input.Rect.v + space;
            int available = input.Finite ? input.Rect.dv - space : int.MaxValue;

            IntPtr nmRow;
            int found;
            if (breakIn != null)
            {
                nmRow = breakIn.NmRow;
                found = True;
            }
            else
            {
                Check(fetch.pfnGetFirstRow(ctx.Client, nmp, out found, out nmRow));
            }

            bool firstRowOfTable = breakIn == null;
            var spanning = new Dictionary<IntPtr, SpanningCell>();
            int dvrTable = 0;
            try
            {
                while (found != 0)
                {
                    Check(fetch.pfnGetRowProperties(ctx.Client, nmRow, fswdirTable, out FSTABLEROWPROPS rowProps));
                    Check(fetch.pfnGetNextRow(ctx.Client, nmp, nmRow, out int hasNext, out IntPtr nextRow));
                    bool lastRowOfTable = hasNext == 0;
                    int cellCount = Math.Max(0, rowProps.cCells);
                    var row = new TableRow
                    {
                        Nm = nmRow,
                        Cells = new IntPtr[cellCount],
                        Merge = new FSTABLEKCELLMERGE[cellCount],
                        DvrAbove = firstRowOfTable ? rowProps.dvrAboveTopRow : (table.Rows.Count == 0 ? rowProps.dvrAboveRowBreak : rowProps.dvrAboveRow),
                        DvrBelow = lastRowOfTable ? rowProps.dvrBelowBottomRow : rowProps.dvrBelowRow,
                        BoundaryAbove = firstRowOfTable ? FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter : (table.Rows.Count == 0 ? FSKTABLEROWBOUNDARY.fsktablerowboundaryBreak : FSKTABLEROWBOUNDARY.fsktablerowboundaryInner),
                        BoundaryBelow = lastRowOfTable ? FSKTABLEROWBOUNDARY.fsktablerowboundaryOuter : FSKTABLEROWBOUNDARY.fsktablerowboundaryInner,
                    };
                    var nmCells = new IntPtr[cellCount];
                    if (cellCount > 0)
                    {
                        fixed (IntPtr* rgnm = nmCells)
                        fixed (FSTABLEKCELLMERGE* rgmerge = row.Merge)
                        {
                            Check(fetch.pfnGetCells(ctx.Client, nmRow, cellCount, rgnm, rgmerge));
                        }
                    }

                    // Format the cells that start in this row; a cell spanning rows is formatted in its first row.
                    int content = 0;
                    int rowTop = dvrTable + row.DvrAbove;
                    var newCells = new List<IntPtr>();
                    for (int i = 0; i < cellCount; i++)
                    {
                        IntPtr nmCell = nmCells[i];
                        FSTABLEKCELLMERGE merge = row.Merge[i];
                        if (nmCell == IntPtr.Zero)
                        {
                            continue;
                        }

                        if ((merge == FSTABLEKCELLMERGE.fskcellmergeMiddle || merge == FSTABLEKCELLMERGE.fskcellmergeLast) && spanning.TryGetValue(nmCell, out SpanningCell span))
                        {
                            row.Cells[i] = span.Cell;
                            continue;
                        }

                        IntPtr cell;
                        int dvrUsed;
                        if (input.Finite)
                        {
                            Check(cellCbk.pfnFormatCellFinite(ctx.Client, paraClient, IntPtr.Zero, nmCell, IntPtr.Zero, False, fswdirTable, 0,
                                Math.Max(1, available == int.MaxValue ? BottomlessHeight : available - dvrTable - row.DvrAbove - row.DvrBelow),
                                out FSFMTR fmtr, out cell, out IntPtr cellBreak, out dvrUsed));
                            if (cellBreak != IntPtr.Zero)
                            {
                                cellCbk.pfnDestroyCellBreakRecord(ctx.Client, cellBreak);
                            }

                            _ = fmtr;
                        }
                        else
                        {
                            Check(cellCbk.pfnFormatCellBottomless(ctx.Client, paraClient, nmCell, fswdirTable, out _, out cell, out dvrUsed));
                        }

                        row.Cells[i] = cell;
                        if (cell != IntPtr.Zero)
                        {
                            table.Cells.Add(cell);
                            newCells.Add(cell);
                        }

                        if (merge == FSTABLEKCELLMERGE.fskcellmergeFirst || (merge != FSTABLEKCELLMERGE.fskcellmergeNo && !spanning.ContainsKey(nmCell)))
                        {
                            spanning[nmCell] = new SpanningCell { Cell = cell, Height = dvrUsed, Top = rowTop };
                        }
                        else
                        {
                            content = Math.Max(content, dvrUsed);
                        }
                    }

                    // Cells spanning rows that end here push this row down.
                    for (int i = 0; i < cellCount; i++)
                    {
                        if (row.Merge[i] == FSTABLEKCELLMERGE.fskcellmergeLast && spanning.TryGetValue(nmCells[i], out SpanningCell span))
                        {
                            content = Math.Max(content, span.Top + span.Height - rowTop);
                        }
                    }

                    content = rowProps.fskrowheight switch
                    {
                        FSKROWHEIGHTRESTRICTION.fskrowheightAtLeast => Math.Max(content, rowProps.dvrRowHeightRestriction),
                        FSKROWHEIGHTRESTRICTION.fskrowheightAtMostNoBreak => Math.Min(content, rowProps.dvrRowHeightRestriction),
                        FSKROWHEIGHTRESTRICTION.fskrowheightExactNoBreak => rowProps.dvrRowHeightRestriction,
                        _ => content,
                    };
                    row.DvrRow = row.DvrAbove + content + row.DvrBelow;

                    // A row that does not fit goes to the next page (unless it is the first one here).
                    bool spanOpen = false;
                    foreach (SpanningCell s in spanning.Values)
                    {
                        spanOpen |= s.Top < rowTop && !RowEndsSpan(row, nmCells, s);
                    }

                    if (input.Finite && dvrTable + row.DvrRow > available && (table.Rows.Count > 0 || input.EmptyOk) && !spanOpen)
                    {
                        foreach (IntPtr cell in newCells)
                        {
                            table.Cells.Remove(cell);
                            cellCbk.pfnDestroyCell(cell);
                        }

                        FreeHandle(row.Handle);
                        if (table.Rows.Count == 0)
                        {
                            output.Kstop = FSFMTRKSTOP.fmtrNoProgressOutOfSpace;
                        }
                        else
                        {
                            output.Kstop = FSFMTRKSTOP.fmtrBrokenOutOfSpace;
                            output.BreakOut = new TableBreak { NmRow = nmRow }.Handle;
                            table.Rows[^1].BoundaryBelow = FSKTABLEROWBOUNDARY.fsktablerowboundaryBreak;
                        }

                        break;
                    }

                    // The cells ending in this row get their height.
                    for (int i = 0; i < cellCount; i++)
                    {
                        IntPtr cell = row.Cells[i];
                        if (cell == IntPtr.Zero)
                        {
                            continue;
                        }

                        FSTABLEKCELLMERGE merge = row.Merge[i];
                        if (merge == FSTABLEKCELLMERGE.fskcellmergeNo)
                        {
                            Check(cellCbk.pfnSetCellHeight(cell, paraClient, IntPtr.Zero, nmCells[i], False, fswdirTable, content));
                        }
                        else if (merge == FSTABLEKCELLMERGE.fskcellmergeLast && spanning.TryGetValue(nmCells[i], out SpanningCell span))
                        {
                            Check(cellCbk.pfnSetCellHeight(cell, paraClient, IntPtr.Zero, nmCells[i], False, fswdirTable, rowTop + content - span.Top));
                            spanning.Remove(nmCells[i]);
                        }
                    }

                    row.DvrAbove = Math.Max(0, row.DvrAbove);
                    table.Rows.Add(row);
                    dvrTable += row.DvrRow;
                    firstRowOfTable = false;
                    found = hasNext;
                    nmRow = nextRow;
                }

                // Cells spanning past the last formatted row end with it.
                foreach (KeyValuePair<IntPtr, SpanningCell> pair in spanning)
                {
                    if (pair.Value.Cell != IntPtr.Zero && table.Cells.Contains(pair.Value.Cell))
                    {
                        Check(cellCbk.pfnSetCellHeight(pair.Value.Cell, paraClient, IntPtr.Zero, pair.Key, False, fswdirTable,
                            Math.Max(pair.Value.Height, dvrTable - pair.Value.Top)));
                    }
                }
            }
            catch
            {
                DestroyTable(ctx, table.Handle);
                throw;
            }

            if (output.NoProgress)
            {
                DestroyTable(ctx, table.Handle);
                output.FsPara = IntPtr.Zero;
                return output;
            }

            table.Rect = new FSRECT(u, vrTop, width, dvrTable);
            if (output.BreakOut == IntPtr.Zero)
            {
                Check(init.tableobjcbk.pfnGetMCSClientAfterTable(ctx.Client, paraClient, nmp, input.Fswdir, input.McsIn, out output.McsOut));
            }

            output.DvrUsed = space + dvrTable;
            output.DvrTopSpace = space;
            output.BBox = new FSBBOX { fDefined = True, fsrc = table.Rect };
            return output;
        }

        private static bool RowEndsSpan(TableRow row, IntPtr[] nmCells, SpanningCell span)
        {
            for (int i = 0; i < nmCells.Length; i++)
            {
                if (row.Cells[i] == span.Cell && row.Merge[i] == FSTABLEKCELLMERGE.fskcellmergeLast)
                {
                    return true;
                }
            }

            return false;
        }

        private static void DestroyTable(Context ctx, IntPtr handle)
        {
            Table table = TryGet<Table>(handle);
            if (table == null)
            {
                return;
            }

            FreeHandle(handle);
            ref readonly FSTABLECBKCELL cellCbk = ref ctx.TableCallbacks(TableId).tablecbkcell;
            foreach (IntPtr cell in table.Cells)
            {
                cellCbk.pfnDestroyCell(cell);
            }

            table.Cells.Clear();
            foreach (TableRow row in table.Rows)
            {
                FreeHandle(row.Handle);
            }

            table.Rows.Clear();
        }

        private static IntPtr DuplicateTableBreak(Context ctx, IntPtr br)
        {
            TableBreak tableBreak = TryGet<TableBreak>(br);
            return tableBreak == null ? IntPtr.Zero : new TableBreak { NmRow = tableBreak.NmRow }.Handle;
        }

        private static void DestroyTableBreak(Context ctx, IntPtr br)
        {
            FreeHandle(br);
        }

        private static void ClearUpdateInfo(Table table)
        {
            table.Update = FSKUPDATE.fskupdInherited;
            foreach (TableRow row in table.Rows)
            {
                row.Update = FSKUPDATE.fskupdInherited;
            }
        }

        // ------------------------------------------------------------------
        // Queries.
        // ------------------------------------------------------------------

        internal static int FsQueryTableObjDetails(IntPtr pfscontext, IntPtr pfstableobj, out FSTABLEOBJDETAILS pfstableobjdetails)
        {
            Table table = TryGet<Table>(pfstableobj);
            if (table == null)
            {
                pfstableobjdetails = default;
                return tserrInvalidParameter;
            }

            pfstableobjdetails = new FSTABLEOBJDETAILS
            {
                fsnmTable = table.Nm,
                fsrcTableObj = table.Rect,
                fswdirTable = table.Fswdir,
                fskupdTableProper = table.Update,
                pfstableProper = table.Handle,
            };
            return fserrNone;
        }

        internal static int FsQueryTableObjTableProperDetails(IntPtr pfscontext, IntPtr pfstableProper, out FSTABLEDETAILS pfstabledetailsProper)
        {
            Table table = TryGet<Table>(pfstableProper);
            pfstabledetailsProper = table == null ? default : new FSTABLEDETAILS { dvrTable = table.Rect.dv, cRows = table.Rows.Count };
            return table == null ? tserrInvalidParameter : fserrNone;
        }

        internal static int FsQueryTableObjRowList(IntPtr pfscontext, IntPtr pfstableProper, int cRows, FSTABLEROWDESCRIPTION* rgtablerowdescr, out int pcRowsActual)
        {
            Table table = TryGet<Table>(pfstableProper);
            pcRowsActual = table?.Rows.Count ?? 0;
            if (table == null || cRows < table.Rows.Count)
            {
                return table == null ? tserrInvalidParameter : tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < table.Rows.Count; i++)
            {
                TableRow row = table.Rows[i];
                var description = new FSTABLEROWDESCRIPTION
                {
                    fsupdinf = new FSUPDATEINFO { fskupd = row.Update },
                    fsnmRow = row.Nm,
                    pfstablerow = row.Handle,
                    fRowInSeparateRect = False,
                };
                description.u.dvrRow = row.DvrRow;
                rgtablerowdescr[i] = description;
            }

            return fserrNone;
        }

        internal static int FsQueryTableObjRowDetails(IntPtr pfscontext, IntPtr pfstablerow, out FSTABLEROWDETAILS ptableorowdetails)
        {
            TableRow row = TryGet<TableRow>(pfstablerow);
            if (row == null)
            {
                ptableorowdetails = default;
                return tserrInvalidParameter;
            }

            ptableorowdetails = new FSTABLEROWDETAILS
            {
                fskboundaryAbove = row.BoundaryAbove,
                dvrAbove = row.DvrAbove,
                fskboundaryBelow = row.BoundaryBelow,
                dvrBelow = row.DvrBelow,
                cCells = row.Cells.Length,
                fForcedRow = False,
            };
            return fserrNone;
        }

        internal static int FsQueryTableObjCellList(IntPtr pfscontext, IntPtr pfstablerow, int cCells, FSKUPDATE* rgfskupd, IntPtr* rgpfscell, FSTABLEKCELLMERGE* rgkcellmerge, out int pcCellsActual)
        {
            TableRow row = TryGet<TableRow>(pfstablerow);
            pcCellsActual = row?.Cells.Length ?? 0;
            if (row == null || cCells < row.Cells.Length)
            {
                return row == null ? tserrInvalidParameter : tserrOutputArrayTooSmall;
            }

            for (int i = 0; i < row.Cells.Length; i++)
            {
                rgfskupd[i] = row.Update;
                rgpfscell[i] = row.Cells[i];
                rgkcellmerge[i] = row.Merge[i];
            }

            return fserrNone;
        }
    }
}
