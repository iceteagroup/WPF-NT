// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media.TextFormatting;
using MS.Internal.Text;

namespace System.Windows.Controls
{
    /// <summary>
    /// The lines a <see cref="TextBlock"/> formatted to measure itself, for the drawing that follows: WPF formats every line
    /// twice. Kept from the measure pass to the next drawing, or until a property or the text changes.
    /// </summary>
    internal partial class TextBlockCache
    {
        /// <summary>The most lines kept: those of a longer text, most of them out of view, would only take memory.</summary>
        private const int MaxLines = 64;

        private List<(TextLine Line, int Dcp)> _lines;
        private double _pixelsPerDip;

        /// <summary>
        /// Gets whether the lines formatted to measure a text are those to draw. The measure pass formats them at the width
        /// it is offered and aligned to the left, the drawing at the width the element got and aligned as asked: the same
        /// for left-aligned text read from left to right (the drawing keeps the line breaks of the measure pass). Trimmed
        /// text depends on the final width, and the content elements of inlines can change in between.
        /// </summary>
        internal static bool CanKeepLines(LineProperties properties, bool hasInlines) =>
            !hasInlines && properties.TextAlignmentInternal == TextAlignment.Left &&
            properties.FlowDirection == FlowDirection.LeftToRight && properties.TextTrimming == TextTrimming.None;

        /// <summary>Keeps a measured line (the next one of the text); its <see cref="Line"/> no longer owns it.</summary>
        internal void KeepLine(Line line, int dcp, double pixelsPerDip)
        {
            _lines ??= new List<(TextLine, int)>(1);
            if (_lines.Count < MaxLines)
            {
                _pixelsPerDip = pixelsPerDip;
                _lines.Add((line.DetachTextLine(), dcp));
            }
        }

        /// <summary>Gives a kept line to <paramref name="line"/>, which owns it then; false when it has to be formatted.</summary>
        internal bool TakeLine(Line line, int index, int dcp, double width, double pixelsPerDip)
        {
            if (_lines is null || index >= _lines.Count || _lines[index].Line is not { } kept || _lines[index].Dcp != dcp || _pixelsPerDip != pixelsPerDip)
            {
                return false;
            }

            _lines[index] = default;
            line.AttachTextLine(kept, dcp, width);
            return true;
        }

        /// <summary>Disposes the lines that were not drawn.</summary>
        internal void ReleaseLines()
        {
            if (_lines is null)
            {
                return;
            }

            foreach ((TextLine line, _) in _lines)
            {
                line?.Dispose();
            }

            _lines = null;
        }
    }
}
