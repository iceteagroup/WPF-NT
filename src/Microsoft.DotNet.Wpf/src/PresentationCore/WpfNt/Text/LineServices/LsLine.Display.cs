// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MS.Internal.Text.TextInterface;
using MS.Internal.TextFormatting;

namespace MS.Internal.WpfNt.Text.LineLayout
{
    // Display, enumeration and queries of a formatted line.
    internal sealed unsafe partial class LsLine
    {
        /// <summary>
        /// Draws the line (LoDisplayLine): text through DrawGlyphs (glyph-based runs) or DrawTextRun, inline objects
        /// through their draw callback, then underlines and strikethroughs. Positions are passed at each run's logical
        /// start in the run's flow, x growing leftwards from the origin in a right-to-left line.
        /// </summary>
        internal void Display(LSPOINT origin, uint displayMode, LSRECT clip)
        {
            LsContextInfo info = _context.Info;
            foreach (Dnode node in _marker.Count > 0 ? [.. _marker, .. _nodes] : _nodes)
            {
                if (!node.IsContent || node.Kind == NodeKind.Tab)
                {
                    continue;
                }

                LSPOINT point = PointOf(origin, node);
                LsTFlow flow = FlowOf(node.Dir);
                LsHeights heights = node.Heights;
                if (node.Kind == NodeKind.Object)
                {
                    if (_context.InlineDraw is not null)
                    {
                        LsException.Check(_context.InlineDraw(Pols, (Plsrun)(uint)node.Plsrun, ref point, flow, node.Width));
                    }

                    continue;
                }

                if (node.GlyphBased)
                {
                    if (node.GlyphCount == 0)
                    {
                        continue;
                    }

                    fixed (char* chars = node.Chars)
                    fixed (ushort* map = node.ClusterMap)
                    fixed (ushort* charProps = node.CharProps)
                    fixed (ushort* glyphs = node.Glyphs)
                    fixed (int* justified = node.JustifiedAdvances)
                    fixed (int* advances = node.Advances)
                    fixed (GlyphOffset* offsets = node.Offsets)
                    fixed (uint* glyphProps = node.GlyphProps)
                    fixed (LsExpType* expTypes = node.ExpTypes)
                    {
                        LsException.Check(info.pfnDrawGlyphs(Pols, (Plsrun)(uint)node.Plsrun, chars, map, charProps, node.Dcp, glyphs, justified, advances, offsets, glyphProps, expTypes, node.GlyphCount, flow, displayMode, ref point, ref heights, node.Width, ref clip));
                    }
                }
                else
                {
                    LSPOINT run = point;
                    fixed (char* chars = node.Chars)
                    fixed (int* widths = node.CharWidths)
                    {
                        LsException.Check(info.pfnDrawTextRun(Pols, (Plsrun)(uint)node.Plsrun, ref point, chars, widths, node.Dcp, flow, displayMode, ref run, ref heights, node.Width, ref clip));
                    }
                }
            }

            // Decorations, after the text (trailing spaces at the end of the line are not underlined).
            foreach (Dnode node in _nodes)
            {
                if (node.Kind is not (NodeKind.Text or NodeKind.Object or NodeKind.Tab))
                {
                    continue;
                }

                bool underline = (node.Chp.flags & LsChp.Flags.fUnderline) != 0;
                bool strike = (node.Chp.flags & LsChp.Flags.fStrike) != 0;
                if (!underline && !strike)
                {
                    continue;
                }

                int length = node.Width - TrailingWidth(node);
                if (length <= 0)
                {
                    continue;
                }

                LsTFlow flow = FlowOf(node.Dir);
                LsHeights heights = node.Heights;
                if (underline)
                {
                    LsULInfo ul = default;
                    LsException.Check(info.pfnGetRunUnderlineInfo(Pols, (Plsrun)(uint)node.Plsrun, ref heights, flow, ref ul));
                    LSPOINT point = PointOf(origin, node);
                    point.y += ul.dvpUnderlineOriginOffset + ul.dvpFirstUnderlineOffset;
                    LsException.Check(info.pfnDrawUnderline(Pols, (Plsrun)(uint)node.Plsrun, ul.kulBase, ref point, length, Math.Max(1, ul.dvpFirstUnderlineSize), flow, displayMode, ref clip));
                }

                if (strike)
                {
                    LsStInfo st = default;
                    LsException.Check(info.pfnGetRunStrikethroughInfo(Pols, (Plsrun)(uint)node.Plsrun, ref heights, flow, ref st));
                    LSPOINT point = PointOf(origin, node);
                    point.y -= st.dvpLowerStrikethroughOffset;
                    LsException.Check(info.pfnDrawStrikethrough(Pols, (Plsrun)(uint)node.Plsrun, st.kstBase, ref point, length, Math.Max(1, st.dvpLowerStrikethroughSize), flow, displayMode, ref clip));
                }
            }
        }

        /// <summary>Enumerates the text and tabs of the line in logical order (LoEnumLine).</summary>
        internal void Enumerate(bool reverseOrder, LSPOINT origin)
        {
            LsContextInfo info = _context.Info;
            IEnumerable<Dnode> nodes = reverseOrder ? Reversed(_nodes) : _nodes;
            foreach (Dnode node in nodes)
            {
                LSPOINT point = PointOf(origin, node);
                LsTFlow flow = FlowOf(node.Dir);
                LsHeights heights = node.Heights;
                if (node.Kind == NodeKind.Tab)
                {
                    fixed (char* chars = node.Chars)
                    {
                        LsException.Check(info.pfnEnumTab(Pols, (Plsrun)(uint)node.Plsrun, node.Lscp, chars, ' ', flow, reverseOrder ? 1 : 0, 0, ref point, ref heights, node.Width));
                    }

                    continue;
                }

                if (node.Kind != NodeKind.Text)
                {
                    continue;
                }

                if (node.GlyphBased)
                {
                    fixed (char* chars = node.Chars)
                    fixed (ushort* map = node.ClusterMap)
                    fixed (ushort* charProps = node.CharProps)
                    fixed (ushort* glyphs = node.Glyphs)
                    fixed (int* justified = node.JustifiedAdvances)
                    fixed (GlyphOffset* offsets = node.Offsets)
                    fixed (uint* glyphProps = node.GlyphProps)
                    {
                        LsException.Check(info.pfnEnumText(Pols, (Plsrun)(uint)node.Plsrun, node.Lscp, node.Dcp, chars, node.Dcp, flow, reverseOrder ? 1 : 0, 0, ref point, ref heights, node.Width, 1, null, map, charProps, glyphs, justified, offsets, glyphProps, node.GlyphCount));
                    }
                }
                else
                {
                    fixed (char* chars = node.Chars)
                    fixed (int* widths = node.CharWidths)
                    {
                        LsException.Check(info.pfnEnumText(Pols, (Plsrun)(uint)node.Plsrun, node.Lscp, node.Dcp, chars, node.Dcp, flow, reverseOrder ? 1 : 0, 0, ref point, ref heights, node.Width, 0, widths, null, null, null, null, null, null, 0));
                    }
                }
            }
        }

        private static IEnumerable<Dnode> Reversed(List<Dnode> nodes)
        {
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                yield return nodes[i];
            }
        }

        private LSPOINT PointOf(LSPOINT origin, Dnode node) => new(origin.x + XOf(node.UStart), origin.y - node.Chp.dvpPos);

        /// <summary>The width of the line's trailing spaces that are in <paramref name="node"/>.</summary>
        private int TrailingWidth(Dnode node)
        {
            if (node.Kind != NodeKind.Text || node.FlatStart < 0 || node.FlatStart + node.Dcp <= _trailingStart)
            {
                return 0;
            }

            int width = 0;
            for (int c = 0; c < node.CellStart.Length; c++)
            {
                if (node.FlatStart + node.CellStart[c] >= _trailingStart)
                {
                    width += node.CellWidth[c];
                }
            }

            return width;
        }

        // Queries.

        /// <summary>The sublines and the text cell of <paramref name="lscp"/> (LoQueryLineCpPpoint).</summary>
        internal LsErr QueryCp(int lscp, Span<LsQSubInfo> sublines, out int depth, out LsTextCell cell)
        {
            depth = 0;
            cell = default;
            int index = _nodes.FindIndex(n => lscp >= n.Lscp && lscp < n.LscpLim);
            if (index < 0)
            {
                index = lscp < _cpFirst ? 0 : _nodes.Count - 1;
            }

            if (index < 0)
            {
                return LsErr.None;
            }

            Dnode node = _nodes[index];
            int offset = lscp - node.Lscp;
            if (!IsQueryable(node))
            {
                // Hidden text and escapes: the next visible place, else the previous one.
                Dnode next = null;
                for (int i = index + 1; i < _nodes.Count && next == null; i++)
                {
                    next = IsQueryable(_nodes[i]) ? _nodes[i] : null;
                }

                if (next != null)
                {
                    node = next;
                    offset = 0;
                }
                else
                {
                    for (int i = index - 1; i >= 0 && !IsQueryable(node); i--)
                    {
                        node = _nodes[i];
                    }

                    if (!IsQueryable(node))
                    {
                        return LsErr.None;
                    }

                    offset = node.Dcp - 1;
                }
            }

            offset = Math.Clamp(offset, 0, node.Dcp - 1);
            return Fill(node, node.CellOf(offset), sublines, out depth, out cell);
        }

        /// <summary>The sublines and the text cell at main-flow position <paramref name="u"/> (LoQueryLinePointPcp).</summary>
        internal LsErr QueryPoint(int u, Span<LsQSubInfo> sublines, out int depth, out LsTextCell cell)
        {
            depth = 0;
            cell = default;
            Dnode best = null;
            int bestDistance = int.MaxValue;
            foreach (Dnode node in _nodes)
            {
                if (!node.IsContent || node.Width <= 0)
                {
                    continue;
                }

                int left = node.Dir > 0 ? node.UStart : node.UStart - node.Width;
                int right = left + node.Width;
                int distance = u < left ? left - u : (u >= right ? u - right + 1 : 0);
                if (distance < bestDistance)
                {
                    best = node;
                    bestDistance = distance;
                }
            }

            if (best == null)
            {
                Dnode eol = _nodes.Find(n => n.Kind == NodeKind.EndOfLine) ?? _nodes.Find(IsQueryable);
                return eol == null ? LsErr.None : Fill(eol, 0, sublines, out depth, out cell);
            }

            // The cell at the logical distance from the node's start.
            int d = best.Dir > 0 ? u - best.UStart : best.UStart - u;
            int pen = 0;
            int found = best.CellStart.Length - 1;
            for (int c = 0; c < best.CellStart.Length; c++)
            {
                if (d < pen + best.CellWidth[c] || d < 0)
                {
                    found = c;
                    break;
                }

                pen += best.CellWidth[c];
            }

            // A zero-width cell is not a hit: take the nearest cell with width.
            if (best.CellWidth[found] == 0)
            {
                for (int c = found; c >= 0; c--)
                {
                    if (best.CellWidth[c] > 0)
                    {
                        found = c;
                        break;
                    }
                }
            }

            return Fill(best, found, sublines, out depth, out cell);
        }

        private static bool IsQueryable(Dnode node) => node.IsContent || node.Kind == NodeKind.EndOfLine;

        private LsErr Fill(Dnode node, int cellIndex, Span<LsQSubInfo> sublines, out int depth, out LsTextCell cell)
        {
            cell = default;
            depth = 0;
            node.CellStart ??= Array.Empty<int>();
            if (node.CellStart.Length == 0)
            {
                node.ComputeCells();
            }

            // The sublines from the main line to the node's.
            var chain = new List<Subline>();
            for (Subline s = node.Parent ?? _main; s != null; s = s.Owner?.Parent)
            {
                chain.Insert(0, s);
            }

            if (chain.Count > sublines.Length)
            {
                return LsErr.InsufficientQueryDepth;
            }

            var heights = new LsHeights { dvAscent = Info.dvpAscent, dvDescent = Info.dvpDescent, dvMultiLineHeight = Info.dvpAscent + Info.dvpDescent };
            for (int level = 0; level < chain.Count; level++)
            {
                Subline s = chain[level];
                ref LsQSubInfo q = ref sublines[level];
                q = default;
                q.lstflowSubLine = s.Flow;
                q.lscpFirstSubLine = s.LscpFirst;
                q.lsdcpSubLine = s.LscpLim - s.LscpFirst;
                q.pointUvStartSubLine = new LSPOINT(s.UStart, 0);
                q.lsHeightsPresSubLine = heights;
                q.dupSubLine = s.Width;
                if (level + 1 < chain.Count)
                {
                    ReverseObject reverse = chain[level + 1].Owner;
                    q.idobj = LsContext.ReverseObjectId;
                    q.plsrun = reverse.Start.Plsrun;
                    q.lscpFirstRun = reverse.LscpFirst;
                    q.lsdcpRun = reverse.LscpLim - reverse.LscpFirst;
                    q.pointUvStartRun = new LSPOINT(reverse.UStart, 0);
                    q.lsHeightsPresRun = heights;
                    q.dupRun = reverse.Width;
                    q.pointUvStartObj = q.pointUvStartRun;
                    q.lsHeightsPresObj = heights;
                    q.dupObj = reverse.Width;
                }
                else
                {
                    q.idobj = node.Chp.idObj;
                    q.plsrun = node.Plsrun;
                    q.lscpFirstRun = node.Lscp;
                    q.lsdcpRun = node.Dcp;
                    q.pointUvStartRun = new LSPOINT(node.UStart, 0);
                    q.lsHeightsPresRun = node.HasHeights ? node.Heights : heights;
                    q.dupRun = node.Width;
                    q.dvpPosRun = node.Chp.dvpPos;
                    q.pointUvStartObj = q.pointUvStartRun;
                    q.lsHeightsPresObj = q.lsHeightsPresRun;
                    q.dupObj = node.Width;
                }
            }

            depth = chain.Count;
            cellIndex = Math.Clamp(cellIndex, 0, node.CellStart.Length - 1);
            int before = 0;
            for (int c = 0; c < cellIndex; c++)
            {
                before += node.CellWidth[c];
            }

            int start = node.CellStart[cellIndex];
            int end = node.CellEnd(cellIndex);
            cell = new LsTextCell
            {
                lscpStartCell = node.Lscp + start,
                lscpEndCell = node.Lscp + end - 1,
                pointUvStartCell = new LSPOINT(node.UStart + (node.Dir * before), 0),
                dupCell = node.CellWidth[cellIndex],
                cCharsInCell = end - start,
                cGlyphsInCell = node.GlyphBased ? node.CellGlyphEnd(cellIndex) - node.CellGlyph[cellIndex] : end - start,
            };

            return LsErr.None;
        }
    }
}
