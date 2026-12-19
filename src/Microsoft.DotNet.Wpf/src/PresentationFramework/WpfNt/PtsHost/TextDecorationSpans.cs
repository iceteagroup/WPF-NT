// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Documents;
using MS.Internal.Text;

namespace MS.Internal.WpfNt.Documents
{
    /// <summary>
    /// Text decorations of inline elements (Underline, a Span or Run with TextDecorations) in flow content. WPF hands
    /// them to the TextFormatter as text modifier runs around the element's content, which only LineServices
    /// formats. Without LineServices, the element edges are hidden runs and each text run carries the decorations
    /// of the inlines it is in (the simple text line draws a run's underline).
    /// </summary>
    internal static class TextDecorationSpans
    {
        /// <summary>Whether decorated inlines are flattened into their text runs (no LineServices).</summary>
        internal static bool Flatten => !Interop.Pts.IsLineServicesAvailable;

        /// <summary>
        /// The properties of a text run in <paramref name="element"/>, with the decorations of the inlines between it
        /// and <paramref name="paragraph"/> when decorated inlines are flattened.
        /// </summary>
        internal static TextProperties Apply(TextProperties properties, DependencyObject element, DependencyObject paragraph)
        {
            if (!Flatten)
            {
                return properties;
            }

            System.Windows.TextDecorationCollection combined = null;
            for (DependencyObject e = element; e is Inline && e != paragraph; e = ((Inline)e).Parent)
            {
                System.Windows.TextDecorationCollection decorations = DynamicPropertyReader.GetTextDecorations(e);
                if (decorations == null || decorations.Count == 0 || (e == element && properties.TextDecorations == decorations))
                {
                    continue;
                }

                combined ??= properties.TextDecorations != null ? new System.Windows.TextDecorationCollection(properties.TextDecorations) : new System.Windows.TextDecorationCollection();
                foreach (System.Windows.TextDecoration decoration in decorations)
                {
                    if (!combined.Contains(decoration))
                    {
                        combined.Add(decoration);
                    }
                }
            }

            if (combined == null)
            {
                return properties;
            }

            combined.Freeze();
            return new TextProperties(properties, combined);
        }
    }
}
