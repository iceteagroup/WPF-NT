// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MS.Internal.Text.TextInterface;
using MS.Internal.TextFormatting;
using LineBreakKind = System.Drawing.Engine.Text.Unicode.LineBreakKind;
using LineBreaker = System.Drawing.Engine.Text.Unicode.LineBreaker;

namespace MS.Internal.WpfNt.Text.LineLayout
{
    /// <summary>
    /// A line formatted by WPF NT's managed LineServices (<c>PLSLINE</c>): the runs fetched from the client, measured
    /// (character widths, or glyphs shaped by the client's GetGlyphs/GetGlyphPositions), broken at a line break
    /// opportunity (UAX #14) that fits the column, justified, and laid out in reverse objects for bidirectional text.
    /// Display, enumeration and queries (<see cref="Display"/>, <see cref="Enumerate"/>, <see cref="QueryCp"/>,
    /// <see cref="QueryPoint"/>) call back into the client with the stored layout.
    /// </summary>
    internal sealed unsafe partial class LsLine
    {
        /// <summary>The characters fetched after an overflow while looking for a break opportunity.</summary>
        private const int MaxLookAhead = 1024;

        private const char ObjectTerminator = '\u009F';
        private const char ObjectReplacement = '￼';

        private readonly LsContext _context;
        private readonly int _cpFirst;
        private readonly List<Dnode> _fetched = new();
        private readonly Dictionary<IntPtr, LsTxM> _metrics = new();
        private List<Dnode> _nodes;
        private LsPap _pap;
        private int _durLeft;
        private int _available;
        private bool _wrap;
        private bool _forceBreakAsNext;
        private bool _breakAlways;
        private string _flat = string.Empty;
        private int[] _flatPen = new int[1];
        private int _trailingStart;
        private int _flatEnd;
        private Subline _main;
        private List<Dnode> _marker = new();
        private int _markerStart;
        private int _markerEnd;
        private List<Dnode> _measured = new();

        private LsLine(LsContext context, int cpFirst)
        {
            _context = context;
            _cpFirst = cpFirst;
        }

        internal LsLInfo Info { get; private set; }

        internal LsLineWidths Widths { get; private set; }

        internal int MaxDepth { get; private set; } = 1;

        internal int CpLim { get; private set; }

        private bool MainRightToLeft => _pap.lstflow == LsTFlow.lstflowWS;

        private IntPtr Pols => _context.Pols;

        /// <summary>Formats a line from <paramref name="cpFirst"/> (LoCreateLine).</summary>
        internal static LsLine Create(LsContext context, int cpFirst, int ccpLim, int durColumn, LineFlags flags)
        {
            var line = new LsLine(context, cpFirst);
            line.Format(ccpLim, durColumn, flags);
            return line;
        }

        private void Format(int ccpLim, int durColumn, LineFlags flags)
        {
            LsContextInfo info = _context.Info;
            LsException.Check(info.pfnFetchPap(Pols, _cpFirst, ref _pap));
            LsLineProps props = default;
            LsException.Check(_context.Callbacks.pfnFetchLineProps(Pols, _cpFirst, 1, ref props));

            _durLeft = props.durLeft;
            _markerStart = _durLeft;
            _markerEnd = _durLeft;
            if ((_pap.grpf & LsPap.Flags.fFmiAnm) != 0)
            {
                FormatMarker();
            }

            _available = durColumn - props.durRightBreak - _durLeft;
            _wrap = (_pap.grpf & LsPap.Flags.fFmiApplyBreakingRules) != 0;
            _forceBreakAsNext = (_pap.grpf & LsPap.Flags.fFmiForceBreakAsNext) != 0;
            _breakAlways = (flags & LineFlags.BreakAlways) != 0;
            bool minMax = (flags & LineFlags.MinMax) != 0;

            // 1. Fetch and measure runs until the end of the line is known.
            int lscp = _cpFirst;
            int lscpLimit = ccpLim > 0 ? _cpFirst + ccpLim : int.MaxValue;
            int lookAheadStart = -1;
            bool endOfLine = false;
            while (!endOfLine && lscp < lscpLimit)
            {
                int count = _fetched.Count;
                lscp = FetchRun(lscp);
                for (int i = count; i < _fetched.Count; i++)
                {
                    endOfLine |= _fetched[i].Kind == NodeKind.EndOfLine;
                }

                if (ccpLim > 0 || endOfLine || !_wrap)
                {
                    continue;
                }

                Measure(_fetched);
                int overflow = OverflowPosition();
                if (overflow < 0)
                {
                    continue;
                }

                if (lookAheadStart < 0)
                {
                    lookAheadStart = _flat.Length;
                }

                if (HasBreakAfter(overflow) || _flat.Length - lookAheadStart > MaxLookAhead || HasMandatoryBreak())
                {
                    break;
                }
            }

            Measure(_fetched);

            // 2. Choose the end of the line.
            bool forced = false;
            int lineEnd;
            int dependEnd;
            LsEndRes endRes = LsEndRes.endrNormal;
            if (ccpLim > 0)
            {
                lineEnd = lscpLimit;
                dependEnd = lineEnd;
                foreach (Dnode node in _fetched)
                {
                    if (node.Kind == NodeKind.EndOfLine && node.LscpLim == lineEnd)
                    {
                        endRes = node.EndRes;
                    }
                }
            }
            else
            {
                int flatBreak = ChooseBreak(out forced, out bool atEnd);
                if (atEnd)
                {
                    Dnode eol = _fetched.Find(n => n.Kind == NodeKind.EndOfLine);
                    lineEnd = eol != null ? eol.LscpLim : (_fetched.Count > 0 ? _fetched[^1].LscpLim : _cpFirst);
                    endRes = eol != null ? eol.EndRes : LsEndRes.endrNormal;
                    dependEnd = lineEnd;
                }
                else
                {
                    lineEnd = LscpAtFlat(flatBreak);
                    int overflow = OverflowPosition();
                    dependEnd = overflow >= 0 ? Math.Max(lineEnd, LscpAtFlat(Math.Min(_flat.Length, overflow + 1))) : lineEnd;
                }
            }

            // 3. The nodes of the line; a text node cut by the break is split, and its glyphs shaped again.
            _nodes = new List<Dnode>();
            var cutGroups = new HashSet<ShapingGroup>();
            foreach (Dnode node in _fetched)
            {
                if (node.Lscp >= lineEnd)
                {
                    if (node.Group != null)
                    {
                        cutGroups.Add(node.Group);
                    }

                    continue;
                }

                if (node.LscpLim > lineEnd && node.Kind == NodeKind.Text)
                {
                    Dnode head = node.CloneHead(lineEnd - node.Lscp);
                    if (node.Group != null)
                    {
                        cutGroups.Add(node.Group);
                        int index = node.Group.Nodes.IndexOf(node);
                        node.Group.Nodes[index] = head;
                    }

                    _nodes.Add(head);
                }
                else
                {
                    _nodes.Add(node);
                }
            }

            foreach (ShapingGroup group in cutGroups)
            {
                group.Nodes.RemoveAll(n => n.Lscp >= lineEnd);
                if (group.Nodes.Count > 0)
                {
                    group.Shaped = false;
                }
            }

            CpLim = Math.Max(lineEnd, _nodes.Count > 0 ? _nodes[^1].LscpLim : _cpFirst);
            Measure(_nodes);
            ComputeTrailing();

            // 4. Justification (inter-word) of lines that end at a break opportunity.
            if (_pap.fJustify != 0 && endRes == LsEndRes.endrNormal && ccpLim <= 0)
            {
                Justify();
            }

            foreach (Dnode node in _nodes)
            {
                node.ComputeCells();
            }

            // 5. Reverse objects and positions.
            BuildSublines();

            // 6. Results.
            // The end of line (a paragraph end or a line break, which WPF gives the paragraph's default font) counts
            // only on a line without other content: a line of small text ended by a LineBreak is as tall as its text.
            int ascent = 0, descent = 0;
            bool hasHeights = false;
            bool contentHeights = _nodes.Exists(n => n.HasHeights && n.Kind != NodeKind.EndOfLine);
            foreach (Dnode node in _nodes)
            {
                if (!node.HasHeights || (contentHeights && node.Kind == NodeKind.EndOfLine))
                {
                    continue;
                }

                hasHeights = true;
                ascent = Math.Max(ascent, node.Heights.dvAscent);
                descent = Math.Max(descent, node.Heights.dvDescent);
            }

            int widthAtTrailing = _flatPen[_trailingStart];
            int width = _flatPen[_flatEnd];
            Info = new LsLInfo
            {
                dvpAscent = ascent,
                dvrAscent = ascent,
                dvpDescent = descent,
                dvrDescent = descent,
                dvpMultiLineHeight = hasHeights ? ascent + descent : int.MaxValue,
                dvrMultiLineHeight = hasHeights ? ascent + descent : int.MaxValue,
                cpLimToContinue = CpLim,
                cpLimToStay = CpLim,
                dcpDepend = Math.Max(0, dependEnd - CpLim),
                cpFirstVis = _cpFirst,
                endr = endRes,
                fFirstLineInPara = 1,
                fForcedBreak = forced ? 1 : 0,
            };

            int min = minMax ? MinimumWidth() : widthAtTrailing;
            Widths = new LsLineWidths
            {
                upStartMarker = _markerStart,
                upLimMarker = _markerEnd,
                upStartMainText = _durLeft,
                upStartTrailing = _durLeft + widthAtTrailing,
                upLimLine = _durLeft + width,
                upMinStartTrailing = _durLeft + min,
                upMinLimLine = _durLeft + Math.Max(min, width),
            };
        }

        // Autonumbering (list markers).

        /// <summary>
        /// Formats the autonumbering marker of a paragraph's first line (fFmiAnm): the marker text fetched from
        /// LscpFirstMarker up to its paragraph separator, placed at the line's left, then the character added after
        /// it (a tab to the main text's tab stop); the main text starts after it.
        /// </summary>
        private void FormatMarker()
        {
            var alignment = LsKAlign.lskalLeft;
            LsChp chp = default, addedChp = default;
            IntPtr plsrun = IntPtr.Zero, addedPlsrun = IntPtr.Zero;
            ushort added = 0;
            int word95 = 0, offset = 0, width = 0;
            LsException.Check(_context.Info.pfnGetAutoNumberInfo(Pols, ref alignment, ref chp, ref plsrun, ref added, ref addedChp, ref addedPlsrun, ref word95, ref offset, ref width));

            List<Dnode> main = new(_fetched);
            _fetched.Clear();
            int lscp = TextStore.LscpFirstMarker;
            for (int guard = 0; guard < 64; guard++)
            {
                int count = _fetched.Count;
                lscp = FetchRun(lscp);
                if (_fetched.Count > count && _fetched[^1].Kind == NodeKind.EndOfLine)
                {
                    _fetched.RemoveAt(_fetched.Count - 1);
                    break;
                }
            }

            int saved = _durLeft;
            Measure(_fetched);
            _marker = new List<Dnode>(_fetched);
            _fetched.Clear();
            _fetched.AddRange(main);
            int markerWidth = 0;
            foreach (Dnode node in _marker)
            {
                markerWidth += node.Width;
            }

            // The marker is aligned at the line's left indent (WPF asks for right alignment: the marker ends there, and
            // the added tab moves the main text on to its tab stop).
            int start = alignment switch
            {
                LsKAlign.lskalRight => saved - markerWidth,
                LsKAlign.lskalCentered => saved - (markerWidth / 2),
                _ => saved,
            };
            int u = start;
            foreach (Dnode node in _marker)
            {
                node.UStart = u;
                node.Dir = 1;
                u += node.Width;
            }

            _markerStart = start;
            _markerEnd = start + markerWidth;
            _durLeft = Math.Max(saved, _markerEnd);
            if (added == _context.Info.wchTab)
            {
                var tab = new Dnode { Kind = NodeKind.Tab, Chars = new[] { '\t' }, Dcp = 1 };
                var list = new List<Dnode> { tab };
                _durLeft += TabWidth(list, 0, 0);
            }
            else if (added != 0)
            {
                _durLeft += _marker.Count > 0 ? _marker[^1].Width / Math.Max(1, _marker[^1].Dcp) : 0;
            }
        }

        // Fetching.

        /// <summary>Fetches the run at <paramref name="lscp"/>, appends its nodes and returns the lscp after it.</summary>
        private int FetchRun(int lscp)
        {
            LscbkRedefined callbacks = _context.Callbacks;
            char* buffer = _context.Buffer(256, out int capacity);
            int bufferUsed = 0, cch = 0, hidden = 0;
            LsChp chp = default;
            IntPtr plsrun = IntPtr.Zero;
            LsException.Check(callbacks.pfnFetchRunRedefined(Pols, lscp, 0, IntPtr.Zero, buffer, capacity, ref bufferUsed, out char* text, ref cch, ref hidden, ref chp, ref plsrun));
            if (text == null && bufferUsed == 0)
            {
                // The buffer was too small: fetch again into one of the run's length.
                buffer = _context.Buffer(cch, out capacity);
                bufferUsed = 0;
                hidden = 0;
                chp = default;
                LsException.Check(callbacks.pfnFetchRunRedefined(Pols, lscp, 0, IntPtr.Zero, buffer, capacity, ref bufferUsed, out text, ref cch, ref hidden, ref chp, ref plsrun));
            }

            if (bufferUsed != 0)
            {
                text = buffer;
            }

            if (cch <= 0)
            {
                throw new LsException(LsErr.InvalidDcpFetched);
            }

            char[] chars = new ReadOnlySpan<char>(text, cch).ToArray();
            var node = new Dnode { Plsrun = plsrun, Lscp = lscp, Dcp = cch, Chars = chars, Chp = chp };
            LsContextInfo info = _context.Info;
            if (chp.idObj == LsContext.ReverseObjectId)
            {
                node.Kind = NodeKind.ReverseStart;
                Add(node);
            }
            else if (chp.idObj == LsContext.InlineObjectId)
            {
                node.Kind = NodeKind.Object;
                Add(node);
            }
            else if (hidden != 0)
            {
                node.Kind = NodeKind.Hidden;
                Add(node);
            }
            else if (cch == 1 && chars[0] == ObjectTerminator)
            {
                node.Kind = NodeKind.ReverseEnd;
                Add(node);
            }
            else if (chars[0] == info.wchEndPara1 || chars[0] == info.wchEndLineInPara || (chars[0] == info.wchEndPara2 && info.wchEndPara2 != info.wchUndef))
            {
                node.Kind = NodeKind.EndOfLine;
                node.EndRes = chars[0] == info.wchEndLineInPara ? LsEndRes.endrSoftCR : LsEndRes.endrEndPara;
                node.HasHeights = TryGetHeights(plsrun, out node.Heights);
                Add(node);
            }
            else
            {
                AddText(node);
            }

            return lscp + cch;
        }

        private void Add(Dnode node) => _fetched.Add(node);

        /// <summary>Adds the text of a run: tabs become nodes of their own, the text between them text nodes.</summary>
        private void AddText(Dnode run)
        {
            bool glyphBased = (run.Chp.flags & LsChp.Flags.fGlyphBased) != 0;
            bool hasHeights = TryGetHeights(run.Plsrun, out LsHeights heights);
            int start = 0;
            for (int i = 0; i <= run.Dcp; i++)
            {
                bool tab = i < run.Dcp && run.Chars[i] == _context.Info.wchTab;
                if (i < run.Dcp && !tab)
                {
                    continue;
                }

                if (i > start)
                {
                    var text = new Dnode
                    {
                        Kind = NodeKind.Text,
                        Plsrun = run.Plsrun,
                        Lscp = run.Lscp + start,
                        Dcp = i - start,
                        Chars = run.Chars.AsSpan(start, i - start).ToArray(),
                        Chp = run.Chp,
                        GlyphBased = glyphBased,
                        HasHeights = hasHeights,
                        Heights = heights,
                    };

                    if (glyphBased)
                    {
                        JoinGroup(text);
                    }
                    else
                    {
                        MeasureUnshaped(text);
                    }

                    _fetched.Add(text);
                }

                if (tab)
                {
                    _fetched.Add(new Dnode
                    {
                        Kind = NodeKind.Tab,
                        Plsrun = run.Plsrun,
                        Lscp = run.Lscp + i,
                        Dcp = 1,
                        Chars = new[] { run.Chars[i] },
                        Chp = run.Chp,
                        HasHeights = hasHeights,
                        Heights = heights,
                    });
                }

                start = i + 1;
            }
        }

        /// <summary>Puts a glyph-based node in the shaping group of the previous node when the client shapes them together.</summary>
        private void JoinGroup(Dnode node)
        {
            Dnode previous = _fetched.Count > 0 ? _fetched[^1] : null;
            if (previous is { Kind: NodeKind.Text, GlyphBased: true, Group: not null } && previous.LscpLim == node.Lscp)
            {
                int interruptOk = 1;
                LsException.Check(_context.Info.pfnFInterruptShaping(Pols, _pap.lstflow, (Plsrun)(uint)previous.Plsrun, (Plsrun)(uint)node.Plsrun, ref interruptOk));
                if (interruptOk == 0)
                {
                    previous.Group.Nodes.Add(node);
                    previous.Group.Shaped = false;
                    node.Group = previous.Group;
                    return;
                }
            }

            node.Group = new ShapingGroup();
            node.Group.Nodes.Add(node);
        }

        private bool TryGetHeights(IntPtr plsrun, out LsHeights heights)
        {
            if (!_metrics.TryGetValue(plsrun, out LsTxM metrics))
            {
                metrics = default;
                LsException.Check(_context.Info.pfnGetRunTextMetrics(Pols, (Plsrun)(uint)plsrun, LsDevice.Reference, _pap.lstflow, ref metrics));
                _metrics[plsrun] = metrics;
            }

            heights = new LsHeights { dvAscent = metrics.dvAscent, dvDescent = metrics.dvDescent, dvMultiLineHeight = metrics.dvMultiLineHeight };
            return true;
        }

        // Measuring.

        private void MeasureUnshaped(Dnode node)
        {
            node.CharWidths = new int[node.Dcp];
            int total = 0, fitted = 0;
            fixed (char* chars = node.Chars)
            fixed (int* widths = node.CharWidths)
            {
                LsException.Check(_context.Info.pfnGetRunCharWidths(Pols, (Plsrun)(uint)node.Plsrun, LsDevice.Reference, chars, node.Dcp, Constants.IdealInfiniteWidth, _pap.lstflow, widths, ref total, ref fitted));
            }

            node.Width = Sum(node.CharWidths);
        }

        /// <summary>Shapes a group of glyph-based nodes with the client's GetGlyphs and GetGlyphPositions.</summary>
        private void Shape(ShapingGroup group)
        {
            List<Dnode> nodes = group.Nodes;
            int cch = 0;
            foreach (Dnode node in nodes)
            {
                cch += node.Dcp;
            }

            var text = new char[cch];
            var plsruns = new IntPtr[nodes.Count];
            var cchRuns = new int[nodes.Count];
            int offset = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                nodes[i].Chars.CopyTo(text, offset);
                plsruns[i] = nodes[i].Plsrun;
                cchRuns[i] = nodes[i].Dcp;
                offset += nodes[i].Dcp;
            }

            var clusterMap = new ushort[cch];
            var charProps = new ushort[cch];
            int capacity = cch + 8;
            ushort[] glyphs;
            uint[] glyphProps;
            int glyphCount;
            while (true)
            {
                glyphs = new ushort[capacity];
                glyphProps = new uint[capacity];
                var canGlyphAlone = new int[Math.Max(capacity, cch)];
                int used = 0;
                glyphCount = 0;
                fixed (IntPtr* pRuns = plsruns)
                fixed (int* pCch = cchRuns)
                fixed (char* pText = text)
                fixed (ushort* pGlyphs = glyphs)
                fixed (uint* pProps = glyphProps)
                fixed (ushort* pMap = clusterMap)
                fixed (ushort* pCharProps = charProps)
                fixed (int* pAlone = canGlyphAlone)
                {
                    LsException.Check(_context.Callbacks.pfnGetGlyphsRedefined(Pols, pRuns, pCch, nodes.Count, pText, cch, _pap.lstflow, pGlyphs, pProps, capacity, ref used, pMap, pCharProps, pAlone, ref glyphCount));
                }

                if (used != 0 || glyphCount <= capacity)
                {
                    break;
                }

                capacity = glyphCount;
            }

            var advances = new int[glyphCount];
            var offsets = new GlyphOffset[glyphCount];
            fixed (IntPtr* pRuns = plsruns)
            fixed (int* pCch = cchRuns)
            fixed (char* pText = text)
            fixed (ushort* pGlyphs = glyphs)
            fixed (uint* pProps = glyphProps)
            fixed (ushort* pMap = clusterMap)
            fixed (ushort* pCharProps = charProps)
            fixed (int* pAdvances = advances)
            fixed (GlyphOffset* pOffsets = offsets)
            {
                LsException.Check(_context.Info.pfnGetGlyphPositions(Pols, pRuns, pCch, nodes.Count, LsDevice.Reference, pText, pMap, pCharProps, cch, pGlyphs, pProps, glyphCount, _pap.lstflow, pAdvances, pOffsets));
            }

            // Each node takes the clusters that start in it; characters that continue a cluster of the previous node
            // map to the node's first glyph.
            offset = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                Dnode node = nodes[i];
                int end = offset + node.Dcp;
                int g0 = FirstGlyphOfClustersFrom(clusterMap, offset, end, glyphCount);
                int g1 = end < cch ? FirstGlyphOfClustersFrom(clusterMap, end, cch, glyphCount) : glyphCount;
                g1 = Math.Max(g0, g1);
                int n = g1 - g0;
                node.Glyphs = glyphs.AsSpan(g0, n).ToArray();
                node.GlyphProps = glyphProps.AsSpan(g0, n).ToArray();
                node.Advances = advances.AsSpan(g0, n).ToArray();
                node.JustifiedAdvances = advances.AsSpan(g0, n).ToArray();
                node.Offsets = offsets.AsSpan(g0, n).ToArray();
                node.ExpTypes = new LsExpType[n];
                node.CharProps = charProps.AsSpan(offset, node.Dcp).ToArray();
                node.ClusterMap = new ushort[node.Dcp];
                for (int c = 0; c < node.Dcp; c++)
                {
                    node.ClusterMap[c] = (ushort)Math.Clamp(clusterMap[offset + c] - g0, 0, Math.Max(0, n - 1));
                }

                node.Width = Sum(node.Advances);
                offset = end;
            }

            group.Shaped = true;
        }

        /// <summary>The first glyph of the first cluster that starts at or after character <paramref name="from"/>.</summary>
        private static int FirstGlyphOfClustersFrom(ushort[] clusterMap, int from, int end, int glyphCount)
        {
            int start = from;
            while (start < end && start > 0 && clusterMap[start] == clusterMap[start - 1])
            {
                start++;
            }

            return start < end ? clusterMap[start] : (end < clusterMap.Length ? clusterMap[end] : glyphCount);
        }

        /// <summary>
        /// Measures <paramref name="nodes"/> in order: shapes the groups not shaped yet, formats inline objects at
        /// their pen position, resolves tabs, and fills the break text and its pen positions.
        /// </summary>
        private void Measure(List<Dnode> nodes)
        {
            foreach (Dnode node in nodes)
            {
                if (node.Group is { Shaped: false } group)
                {
                    Shape(group);
                }
            }

            _measured = nodes;
            foreach (Dnode node in _fetched)
            {
                node.FlatStart = -1;
            }

            var flat = new System.Text.StringBuilder();
            foreach (Dnode node in nodes)
            {
                node.FlatStart = -1;
                if (node.IsContent)
                {
                    node.FlatStart = flat.Length;
                    if (node.Kind == NodeKind.Object)
                    {
                        flat.Append(ObjectReplacement);
                    }
                    else
                    {
                        flat.Append(node.Chars);
                    }
                }
            }

            _flat = flat.ToString();
            _flatPen = new int[_flat.Length + 1];
            int pen = 0;
            for (int n = 0; n < nodes.Count; n++)
            {
                Dnode node = nodes[n];
                switch (node.Kind)
                {
                    case NodeKind.Text:
                        if (node.GlyphBased)
                        {
                            int glyph = 0;
                            for (int c = 0; c < node.Dcp; c++)
                            {
                                _flatPen[node.FlatStart + c] = pen;
                                if (c == 0 || node.ClusterMap[c] != node.ClusterMap[c - 1])
                                {
                                    int next = c + 1;
                                    while (next < node.Dcp && node.ClusterMap[next] == node.ClusterMap[c])
                                    {
                                        next++;
                                    }

                                    int g1 = next < node.Dcp ? node.ClusterMap[next] : node.GlyphCount;
                                    for (glyph = node.ClusterMap[c]; glyph < g1; glyph++)
                                    {
                                        pen += node.JustifiedAdvances[glyph];
                                    }
                                }
                            }

                            node.Width = Sum(node.JustifiedAdvances);
                        }
                        else
                        {
                            for (int c = 0; c < node.Dcp; c++)
                            {
                                _flatPen[node.FlatStart + c] = pen;
                                pen += node.CharWidths[c];
                            }

                            node.Width = Sum(node.CharWidths);
                        }

                        break;

                    case NodeKind.Tab:
                        _flatPen[node.FlatStart] = pen;
                        node.Width = TabWidth(nodes, n, pen);
                        pen += node.Width;
                        break;

                    case NodeKind.Object:
                        _flatPen[node.FlatStart] = pen;
                        FormatObject(node, pen);
                        node.Width = node.ObjDim.dur;
                        pen += node.Width;
                        break;

                    default:
                        node.Width = 0;
                        break;
                }
            }

            _flatPen[_flat.Length] = pen;
        }

        private void FormatObject(Dnode node, int pen)
        {
            if (node.ObjectFormatted && node.ObjectFormatPosition == pen)
            {
                return;
            }

            if (_context.InlineFormat is null)
            {
                throw new LsException(LsErr.InvalidObjectIdFetched);
            }

            ObjDim dim = default;
            LsException.Check(_context.InlineFormat(Pols, (Plsrun)(uint)node.Plsrun, node.Lscp, _durLeft + pen, _durLeft + _available, ref dim, out _, out _, out LsBrkCond before, out LsBrkCond after));
            node.ObjDim = dim;
            node.ObjectFormatted = true;
            node.ObjectFormatPosition = pen;
            node.BreakBefore = before;
            node.BreakAfter = after;
            node.HasHeights = true;
            node.Heights = dim.heightsRef;
        }

        /// <summary>The width of the tab node <paramref name="index"/> at <paramref name="pen"/> (left, right, center, decimal and incremental tab stops).</summary>
        private int TabWidth(List<Dnode> nodes, int index, int pen)
        {
            int position = _durLeft + pen;
            foreach (LsTbd tab in _context.Tabs)
            {
                if (tab.ur <= position)
                {
                    continue;
                }

                if (tab.lskt == LsKTab.lsktLeft)
                {
                    return tab.ur - position;
                }

                // Right, center and decimal tabs align the text after the tab (up to the next tab or the line end).
                int following = 0;
                int beforeDecimal = -1;
                char decimalChar = tab.lskt == LsKTab.lsktChar && tab.wchCharTab != '\0' ? tab.wchCharTab : '.';
                for (int n = index + 1; n < nodes.Count; n++)
                {
                    Dnode next = nodes[n];
                    if (next.Kind is NodeKind.Tab or NodeKind.EndOfLine)
                    {
                        break;
                    }

                    if (next.Kind == NodeKind.Text && beforeDecimal < 0 && tab.lskt is LsKTab.lsktDecimal or LsKTab.lsktChar)
                    {
                        int at = Array.IndexOf(next.Chars, decimalChar);
                        if (at >= 0)
                        {
                            beforeDecimal = following + PrefixWidth(next, at);
                        }
                    }

                    following += next.Kind == NodeKind.Object ? next.ObjDim.dur : NodeWidth(next);
                }

                int aligned = tab.lskt switch
                {
                    LsKTab.lsktRight => following,
                    LsKTab.lsktCenter => following / 2,
                    _ => beforeDecimal >= 0 ? beforeDecimal : following,
                };

                return Math.Max(0, tab.ur - position - aligned);
            }

            int increment = _context.IncrementalTab;
            if (increment <= 0)
            {
                return 0;
            }

            int stop = ((position / increment) + 1) * increment;
            if (position < 0)
            {
                stop = (int)Math.Floor((double)position / increment + 1) * increment;
            }

            return stop - position;
        }

        private static int NodeWidth(Dnode node) => node.Kind switch
        {
            NodeKind.Text => node.GlyphBased ? Sum(node.JustifiedAdvances) : Sum(node.CharWidths),
            _ => node.Width,
        };

        private static int PrefixWidth(Dnode node, int chars)
        {
            if (!node.GlyphBased)
            {
                return Sum(node.CharWidths.AsSpan(0, Math.Min(chars, node.CharWidths.Length)));
            }

            int glyphEnd = chars < node.Dcp ? node.ClusterMap[chars] : node.GlyphCount;
            return Sum(node.JustifiedAdvances.AsSpan(0, Math.Min(glyphEnd, node.GlyphCount)));
        }

        private static int Sum(ReadOnlySpan<int> values)
        {
            int sum = 0;
            foreach (int value in values)
            {
                sum += value;
            }

            return sum;
        }

        // Breaking.

        /// <summary>The first break-text position whose character ends beyond the available width, or -1.</summary>
        private int OverflowPosition()
        {
            for (int k = 0; k < _flat.Length; k++)
            {
                if (_flatPen[k + 1] > _available && _flat[k] != ' ')
                {
                    return k;
                }
            }

            return -1;
        }

        private LineBreakKind[] BreakOpportunities()
        {
            var breaks = new LineBreakKind[_flat.Length + 1];
            if (_flat.Length == 0)
            {
                return breaks;
            }

            LineBreaker.GetBreakOpportunities(_flat, breaks);

            // Inline objects: their break conditions replace UAX #14's (an object is a CB character).
            foreach (Dnode node in _measured)
            {
                if (node.Kind != NodeKind.Object || node.FlatStart < 0)
                {
                    continue;
                }

                breaks[node.FlatStart] = Condition(node.BreakBefore, breaks[node.FlatStart]);
                breaks[node.FlatStart + 1] = Condition(node.BreakAfter, breaks[node.FlatStart + 1]);
            }

            breaks[_flat.Length] = LineBreakKind.Allowed;
            breaks[0] = LineBreakKind.None;

            if (_breakAlways)
            {
                bool[] cells = CellBoundaries();
                for (int k = 1; k < _flat.Length; k++)
                {
                    if (cells[k] && breaks[k] == LineBreakKind.None)
                    {
                        breaks[k] = LineBreakKind.Allowed;
                    }
                }
            }

            return breaks;
        }

        private static LineBreakKind Condition(LsBrkCond condition, LineBreakKind uax14) => condition switch
        {
            LsBrkCond.Never => LineBreakKind.None,
            LsBrkCond.Must => LineBreakKind.Mandatory,
            LsBrkCond.Can => uax14 == LineBreakKind.None ? LineBreakKind.None : LineBreakKind.Allowed,
            _ => LineBreakKind.Allowed,
        };

        /// <summary>Whether each break-text position is a cell boundary (clusters and surrogate pairs are not split).</summary>
        private bool[] CellBoundaries()
        {
            var cells = new bool[_flat.Length + 1];
            cells[0] = true;
            cells[_flat.Length] = true;
            foreach (Dnode node in _measured)
            {
                if (node.FlatStart < 0)
                {
                    continue;
                }

                cells[node.FlatStart] = true;
                if (node.Kind != NodeKind.Text)
                {
                    continue;
                }

                for (int c = 1; c < node.Dcp; c++)
                {
                    bool boundary = node.GlyphBased
                        ? node.ClusterMap[c] != node.ClusterMap[c - 1]
                        : !(char.IsLowSurrogate(node.Chars[c]) && char.IsHighSurrogate(node.Chars[c - 1]));
                    cells[node.FlatStart + c] = boundary;
                }
            }

            return cells;
        }

        private bool HasBreakAfter(int position)
        {
            if (_breakAlways)
            {
                return true;
            }

            LineBreakKind[] breaks = BreakOpportunities();
            for (int k = position + 1; k < _flat.Length; k++)
            {
                if (breaks[k] != LineBreakKind.None)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasMandatoryBreak()
        {
            LineBreakKind[] breaks = BreakOpportunities();
            for (int k = 1; k < _flat.Length; k++)
            {
                if (breaks[k] == LineBreakKind.Mandatory)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The width up to break-text position <paramref name="k"/> without the spaces before it.</summary>
        private int WidthBefore(int k)
        {
            while (k > 0 && _flat[k - 1] == ' ')
            {
                k--;
            }

            return _flatPen[k];
        }

        /// <summary>
        /// Chooses where the line ends: the last break opportunity whose text (without trailing spaces) fits, else the
        /// next opportunity (wrap with overflow) or the last cell that fits (emergency break).
        /// </summary>
        private int ChooseBreak(out bool forced, out bool atEnd)
        {
            forced = false;
            atEnd = false;
            bool hasEndOfLine = _fetched.Exists(n => n.Kind == NodeKind.EndOfLine);
            LineBreakKind[] breaks = BreakOpportunities();
            int limit = _flat.Length;
            for (int k = 1; k < _flat.Length; k++)
            {
                if (breaks[k] == LineBreakKind.Mandatory)
                {
                    limit = k;
                    break;
                }
            }

            if (limit == _flat.Length && (!_wrap || WidthBefore(_flat.Length) <= _available) && (hasEndOfLine || !_wrap))
            {
                atEnd = true;
                return _flat.Length;
            }

            if (limit < _flat.Length && WidthBefore(limit) <= _available)
            {
                return limit;
            }

            if (!_wrap)
            {
                atEnd = limit == _flat.Length;
                return limit;
            }

            for (int k = limit; k > 0; k--)
            {
                if (breaks[k] != LineBreakKind.None && WidthBefore(k) <= _available)
                {
                    if (k == _flat.Length && hasEndOfLine)
                    {
                        atEnd = true;
                    }

                    return k;
                }
            }

            if (_forceBreakAsNext)
            {
                for (int k = 1; k <= limit; k++)
                {
                    if (breaks[k] != LineBreakKind.None)
                    {
                        atEnd = k == _flat.Length && hasEndOfLine;
                        return k;
                    }
                }
            }

            // Emergency break: the last cell boundary that fits (at least one cell).
            forced = true;
            bool[] cells = CellBoundaries();
            int first = -1;
            for (int k = 1; k <= limit; k++)
            {
                if (!cells[k])
                {
                    continue;
                }

                if (first < 0)
                {
                    first = k;
                }

                if (_flatPen[k] > _available)
                {
                    break;
                }

                first = k;
            }

            if (first < 0)
            {
                first = limit;
            }

            atEnd = first == _flat.Length && hasEndOfLine;
            return first;
        }

        /// <summary>
        /// The lscp where a line broken at break-text position <paramref name="k"/> ends: before the content at
        /// <paramref name="k"/> and the reverse objects that open before it (hidden text and closing escapes stay).
        /// </summary>
        private int LscpAtFlat(int k)
        {
            for (int n = 0; n < _fetched.Count; n++)
            {
                Dnode node = _fetched[n];
                if (node.FlatStart < 0 || k >= node.FlatStart + (node.Kind == NodeKind.Object ? 1 : node.Dcp))
                {
                    continue;
                }

                if (k > node.FlatStart)
                {
                    return node.Lscp + (k - node.FlatStart);
                }

                int end = n;
                while (end > 0 && _fetched[end - 1].Kind == NodeKind.ReverseStart)
                {
                    end--;
                }

                return _fetched[end].Lscp;
            }

            // After the last content: include the following hidden text and closing escapes.
            int last = _fetched.FindLastIndex(n => n.IsContent);
            int lim = last >= 0 ? _fetched[last].LscpLim : _cpFirst;
            for (int n = last + 1; n < _fetched.Count; n++)
            {
                if (_fetched[n].Kind is NodeKind.ReverseEnd or NodeKind.Hidden)
                {
                    lim = _fetched[n].LscpLim;
                    continue;
                }

                break;
            }

            return lim;
        }

        /// <summary>The trailing spaces of the line: <see cref="_trailingStart"/> and <see cref="_flatEnd"/> in the break text.</summary>
        private void ComputeTrailing()
        {
            _flatEnd = _flat.Length;
            int k = _flatEnd;
            while (k > 0 && _flat[k - 1] == ' ')
            {
                k--;
            }

            _trailingStart = k;
        }

        /// <summary>The widest piece of text between break opportunities (min/max formatting).</summary>
        private int MinimumWidth()
        {
            LineBreakKind[] breaks = BreakOpportunities();
            int widest = 0;
            int start = 0;
            for (int k = 1; k <= _flat.Length; k++)
            {
                if (k < _flat.Length && breaks[k] == LineBreakKind.None)
                {
                    continue;
                }

                widest = Math.Max(widest, WidthBefore(k) - _flatPen[start]);
                start = k;
            }

            return widest;
        }

        /// <summary>Distributes the space left on the line between its spaces (LineServices' inter-word justification).</summary>
        private void Justify()
        {
            int extra = _available - _flatPen[_trailingStart];
            if (extra <= 0)
            {
                return;
            }

            var spaces = new List<(Dnode Node, int Offset)>();
            foreach (Dnode node in _nodes)
            {
                if (node.Kind != NodeKind.Text)
                {
                    continue;
                }

                for (int c = 0; c < node.Dcp; c++)
                {
                    if (node.Chars[c] == ' ' && node.FlatStart + c < _trailingStart)
                    {
                        spaces.Add((node, c));
                    }
                }
            }

            if (spaces.Count == 0)
            {
                return;
            }

            int each = extra / spaces.Count;
            int rest = extra - (each * spaces.Count);
            for (int i = 0; i < spaces.Count; i++)
            {
                int add = each + (i < rest ? 1 : 0);
                (Dnode node, int c) = spaces[i];
                if (node.GlyphBased)
                {
                    int glyph = node.ClusterMap[c];
                    if (glyph < node.GlyphCount)
                    {
                        node.JustifiedAdvances[glyph] += add;
                        node.ExpTypes[glyph] = LsExpType.AddWhiteSpace;
                    }
                }
                else
                {
                    node.CharWidths[c] += add;
                }
            }

            Measure(_nodes);
            ComputeTrailing();
        }

        // Layout.

        /// <summary>Builds the reverse objects of the line and positions every node (main-flow u of its logical start).</summary>
        private void BuildSublines()
        {
            LsTFlow mainFlow = MainRightToLeft ? LsTFlow.lstflowWS : LsTFlow.lstflowES;
            _main = new Subline { LscpFirst = _cpFirst, LscpLim = CpLim, Dir = 1, Flow = mainFlow };
            var stack = new Stack<Subline>();
            stack.Push(_main);
            foreach (Dnode node in _nodes)
            {
                Subline current = stack.Peek();
                if (node.Kind == NodeKind.ReverseStart)
                {
                    var reverse = new ReverseObject { Start = node, Parent = current };
                    reverse.Inner = new Subline
                    {
                        Owner = reverse,
                        LscpFirst = node.LscpLim,
                        LscpLim = CpLim,
                        Depth = current.Depth + 1,
                        Flow = Opposite(current.Flow),
                    };
                    node.Parent = current;
                    node.Depth = current.Depth;
                    current.Items.Add(reverse);
                    stack.Push(reverse.Inner);
                    MaxDepth = Math.Max(MaxDepth, stack.Count);
                    continue;
                }

                if (node.Kind == NodeKind.ReverseEnd && stack.Count > 1)
                {
                    Subline inner = stack.Pop();
                    inner.LscpLim = node.Lscp;
                    inner.Owner.End = node;
                    node.Parent = stack.Peek();
                    node.Depth = node.Parent.Depth;
                    continue;
                }

                node.Parent = current;
                node.Depth = current.Depth;
                current.Items.Add(node);
            }

            Measure(_main);
            Layout(_main, _durLeft, 1);
        }

        private static LsTFlow Opposite(LsTFlow flow) => flow == LsTFlow.lstflowWS ? LsTFlow.lstflowES : LsTFlow.lstflowWS;

        private static int Measure(Subline subline)
        {
            int width = 0;
            foreach (object item in subline.Items)
            {
                if (item is ReverseObject reverse)
                {
                    reverse.Width = Measure(reverse.Inner);
                    width += reverse.Width;
                }
                else
                {
                    width += ((Dnode)item).Width;
                }
            }

            subline.Width = width;
            return width;
        }

        private static void Layout(Subline subline, int uStart, int dir)
        {
            subline.UStart = uStart;
            subline.Dir = dir;
            int pen = uStart;
            foreach (object item in subline.Items)
            {
                if (item is ReverseObject reverse)
                {
                    reverse.UStart = pen;
                    reverse.Start.UStart = pen;
                    reverse.Start.Dir = dir;
                    int end = pen + (dir * reverse.Width);
                    Layout(reverse.Inner, end, -dir);
                    if (reverse.End != null)
                    {
                        reverse.End.UStart = end;
                        reverse.End.Dir = dir;
                    }

                    pen = end;
                }
                else
                {
                    var node = (Dnode)item;
                    node.UStart = pen;
                    node.Dir = dir;
                    pen += dir * node.Width;
                }
            }
        }

        /// <summary>The absolute flow of a node or subline in direction <paramref name="dir"/> relative to the main flow.</summary>
        private LsTFlow FlowOf(int dir) => (dir > 0) != MainRightToLeft ? LsTFlow.lstflowES : LsTFlow.lstflowWS;

        /// <summary>The x of a main-flow u coordinate relative to the line origin (u grows leftwards in a right-to-left line).</summary>
        private int XOf(int u) => MainRightToLeft ? -u : u;
    }
}
