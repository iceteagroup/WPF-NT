// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MS.Internal.Text.TextInterface;
using MS.Internal.TextFormatting;

#pragma warning disable IDE1006 // The nodes are plain data holders: internal fields without a prefix.

namespace MS.Internal.WpfNt.Text.LineLayout
{
    /// <summary>The kinds of formatted pieces (LineServices' dnodes) of a line.</summary>
    internal enum NodeKind
    {
        /// <summary>Characters of a text run (between tabs).</summary>
        Text,

        /// <summary>A tab character.</summary>
        Tab,

        /// <summary>An inline object (TextEmbeddedObject).</summary>
        Object,

        /// <summary>The escape character that opens a reverse object (a bidi level up).</summary>
        ReverseStart,

        /// <summary>The escape character that closes a reverse object (a bidi level down).</summary>
        ReverseEnd,

        /// <summary>Hidden text.</summary>
        Hidden,

        /// <summary>A paragraph or line separator.</summary>
        EndOfLine,
    }

    /// <summary>
    /// A formatted piece of a line: a run (or the part of a run between tabs) with its characters, widths, glyphs and
    /// position.
    /// </summary>
    internal sealed class Dnode
    {
        internal NodeKind Kind;
        internal IntPtr Plsrun;
        internal int Lscp;
        internal int Dcp;
        internal char[] Chars = Array.Empty<char>();
        internal LsChp Chp;
        internal LsEndRes EndRes;

        /// <summary>The offset of the node's first character in the line's break text (-1 when it has none).</summary>
        internal int FlatStart = -1;

        // Unshaped text: one advance per character (justified).
        internal int[] CharWidths;

        // Glyph-based text.
        internal bool GlyphBased;
        internal ShapingGroup Group;
        internal ushort[] ClusterMap;
        internal ushort[] CharProps;
        internal ushort[] Glyphs;
        internal uint[] GlyphProps;
        internal int[] Advances;
        internal int[] JustifiedAdvances;
        internal GlyphOffset[] Offsets;
        internal LsExpType[] ExpTypes;

        // Inline object.
        internal bool ObjectFormatted;
        internal ObjDim ObjDim;
        internal int ObjectFormatPosition = int.MinValue;
        internal LsBrkCond BreakBefore = LsBrkCond.Please;
        internal LsBrkCond BreakAfter = LsBrkCond.Please;

        internal int Width;
        internal bool HasHeights;
        internal LsHeights Heights;

        // Cells (caret and hit-testing units): start character, first glyph and width of each.
        internal int[] CellStart;
        internal int[] CellWidth;
        internal int[] CellGlyph;

        // Layout.
        internal Subline Parent;
        internal int Depth;
        internal int UStart;
        internal int Dir = 1;

        internal int LscpLim => Lscp + Dcp;

        internal bool IsContent => Kind is NodeKind.Text or NodeKind.Tab or NodeKind.Object;

        internal int GlyphCount => Glyphs?.Length ?? 0;

        internal Dnode CloneHead(int dcp)
        {
            var head = (Dnode)MemberwiseClone();
            head.Dcp = dcp;
            if (Kind == NodeKind.Text)
            {
                head.Chars = Chars.AsSpan(0, dcp).ToArray();
                if (CharWidths != null)
                {
                    head.CharWidths = CharWidths.AsSpan(0, dcp).ToArray();
                }

                head.CellStart = null;
            }

            return head;
        }

        /// <summary>Computes the cells: characters (a surrogate pair is one) for unshaped text, clusters for glyphs.</summary>
        internal void ComputeCells()
        {
            var starts = new List<int>();
            var widths = new List<int>();
            var glyphs = new List<int>();
            if (Kind == NodeKind.Text && GlyphBased && ClusterMap != null)
            {
                for (int i = 0; i < Dcp; i++)
                {
                    if (i == 0 || ClusterMap[i] != ClusterMap[i - 1])
                    {
                        starts.Add(i);
                        glyphs.Add(ClusterMap[i]);
                    }
                }

                for (int c = 0; c < starts.Count; c++)
                {
                    int g0 = glyphs[c];
                    int g1 = c + 1 < starts.Count ? glyphs[c + 1] : GlyphCount;
                    int w = 0;
                    for (int g = g0; g < g1 && g < GlyphCount; g++)
                    {
                        w += JustifiedAdvances[g];
                    }

                    widths.Add(w);
                }
            }
            else if (Kind == NodeKind.Text && CharWidths != null)
            {
                for (int i = 0; i < Dcp; i++)
                {
                    if (i > 0 && char.IsLowSurrogate(Chars[i]) && char.IsHighSurrogate(Chars[i - 1]))
                    {
                        widths[^1] += CharWidths[i];
                        continue;
                    }

                    starts.Add(i);
                    widths.Add(CharWidths[i]);
                    glyphs.Add(0);
                }
            }
            else
            {
                starts.Add(0);
                widths.Add(Width);
                glyphs.Add(0);
            }

            CellStart = starts.ToArray();
            CellWidth = widths.ToArray();
            CellGlyph = glyphs.ToArray();
        }

        /// <summary>Returns the index of the cell that contains character <paramref name="offset"/> of the node.</summary>
        internal int CellOf(int offset)
        {
            int cell = 0;
            while (cell + 1 < CellStart.Length && CellStart[cell + 1] <= offset)
            {
                cell++;
            }

            return cell;
        }

        internal int CellEnd(int cell) => cell + 1 < CellStart.Length ? CellStart[cell + 1] : Dcp;

        internal int CellGlyphEnd(int cell) => cell + 1 < CellGlyph.Length ? CellGlyph[cell + 1] : GlyphCount;
    }

    /// <summary>Glyph-based text nodes shaped together (consecutive runs LineServices does not interrupt shaping between).</summary>
    internal sealed class ShapingGroup
    {
        internal readonly List<Dnode> Nodes = new();
        internal bool Shaped;
    }

    /// <summary>
    /// A subline: the main line, or the content of a reverse object, laid out in one direction.
    /// </summary>
    internal sealed class Subline
    {
        internal readonly List<object> Items = new();
        internal ReverseObject Owner;
        internal int LscpFirst;
        internal int LscpLim;
        internal int Width;
        internal int UStart;
        internal int Dir;
        internal LsTFlow Flow;
        internal int Depth;
    }

    /// <summary>A reverse object: a subline in the opposite direction (one bidi level up), between escape characters.</summary>
    internal sealed class ReverseObject
    {
        internal Dnode Start;
        internal Dnode End;
        internal Subline Inner;
        internal Subline Parent;
        internal int Width;
        internal int UStart;

        internal int LscpFirst => Start.Lscp;

        internal int LscpLim => End != null ? End.LscpLim : Inner.LscpLim;
    }
}
