// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

namespace MS.Internal.WpfNt.Documents
{
    /// <summary>
    /// Draws the marker of a list item (bullet or number) while WPF's TextFormatter has no LineServices: a line's
    /// <see cref="TextParagraphProperties.TextMarkerProperties"/> is a LineServices feature, so the marker text is
    /// formatted here as a line of its own and drawn so that it ends at the marker offset from the item's start, as
    /// LineServices places it (symbol markers are Unicode bullets where Wingdings is missing, see ListMarkerSymbols).
    /// </summary>
    internal static class ListMarkers
    {
        /// <summary>
        /// Draws the marker of <paramref name="properties"/> for a line that starts at <paramref name="x"/> with its
        /// baseline at <paramref name="baseline"/>. Returns false when LineServices is available (it draws markers).
        /// </summary>
        internal static bool Draw(DrawingContext context, TextFormatter formatter, TextParagraphProperties properties, double x, double baseline, bool mirror)
        {
            if (Interop.Pts.IsLineServicesAvailable)
            {
                return false;
            }

            TextMarkerProperties marker = properties.TextMarkerProperties;
            if (marker?.TextSource == null || marker.TextSource.GetTextRun(0) is not TextCharacters run || run.Length <= 0)
            {
                return true;
            }

            var range = new CharacterBufferRange(run.CharacterBufferReference, run.Length);
            var chars = new char[run.Length];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = range[i];
            }

            TextRunProperties runProperties = run.Properties;
            var source = new MarkerSource(new string(chars), runProperties);
            using TextLine line = formatter.FormatLine(source, 0, 0, new MarkerParagraphProperties(properties, runProperties), null);
            double end = x + marker.Offset;
            var origin = new Point(end - line.Width, baseline - line.Baseline);
            line.Draw(context, origin, mirror ? InvertAxes.Horizontal : InvertAxes.None);
            return true;
        }

        private sealed class MarkerSource : TextSource
        {
            private readonly string _text;
            private readonly TextRunProperties _properties;

            internal MarkerSource(string text, TextRunProperties properties)
            {
                _text = text;
                _properties = properties;
                PixelsPerDip = properties.PixelsPerDip;
            }

            public override TextRun GetTextRun(int textSourceCharacterIndex) => textSourceCharacterIndex < _text.Length
                ? new TextCharacters(_text, textSourceCharacterIndex, _text.Length - textSourceCharacterIndex, _properties)
                : new TextEndOfParagraph(1);

            public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int textSourceCharacterIndexLimit) =>
                new(0, new CultureSpecificCharacterBufferRange(null, CharacterBufferRange.Empty));

            public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int textSourceCharacterIndex) => textSourceCharacterIndex;
        }

        private sealed class MarkerParagraphProperties : TextParagraphProperties
        {
            private readonly TextParagraphProperties _properties;
            private readonly TextRunProperties _runProperties;

            internal MarkerParagraphProperties(TextParagraphProperties properties, TextRunProperties runProperties)
            {
                _properties = properties;
                _runProperties = runProperties;
            }

            public override FlowDirection FlowDirection => _properties.FlowDirection;

            public override TextAlignment TextAlignment => TextAlignment.Left;

            public override double LineHeight => 0;

            public override bool FirstLineInParagraph => true;

            public override TextRunProperties DefaultTextRunProperties => _runProperties;

            public override TextWrapping TextWrapping => TextWrapping.NoWrap;

            public override TextMarkerProperties TextMarkerProperties => null;

            public override double Indent => 0;
        }
    }
}
