// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;

namespace MS.Internal.WpfNt.Documents
{
    /// <summary>
    /// The symbol list markers (Disc, Circle, Square, Box) are Wingdings characters in WPF (TextMarkerSource,
    /// ListMarkerSourceInfo). Where Wingdings is not installed (Linux, macOS, iOS, Android) they would come out as
    /// control characters; there the markers are the corresponding Unicode bullets in the list's own font.
    /// </summary>
    internal static class ListMarkerSymbols
    {
        private static int s_hasWingdings; // 0: not checked, 1: installed, -1: not installed

        /// <summary>
        /// The font family for a symbol marker: Wingdings when it is installed; otherwise <paramref name="fallback"/>,
        /// and <paramref name="symbol"/> becomes the Unicode character.
        /// </summary>
        internal static FontFamily Family(ref string symbol, FontFamily fallback)
        {
            if (HasWingdings)
            {
                return new FontFamily("Wingdings");
            }

            symbol = ToUnicode(symbol);
            return fallback ?? new FontFamily("Global User Interface");
        }

        /// <summary>The Unicode character of a Wingdings marker character.</summary>
        internal static string ToUnicode(string symbol) => symbol switch
        {
            "\x9f" => "•",   // Disc: bullet
            "\xa1" => "◦",   // Circle: white bullet
            "\x71" => "▫",   // Square: white small square
            "\xa7" => "▪",   // Box: black small square
            _ => symbol,
        };

        private static bool HasWingdings
        {
            get
            {
                if (s_hasWingdings == 0)
                {
                    bool installed = false;
                    foreach (FontFamily family in Fonts.SystemFontFamilies)
                    {
                        installed = string.Equals(family.Source, "Wingdings", StringComparison.OrdinalIgnoreCase);
                        foreach (string name in family.FamilyNames.Values)
                        {
                            installed |= string.Equals(name, "Wingdings", StringComparison.OrdinalIgnoreCase);
                        }

                        if (installed)
                        {
                            break;
                        }
                    }

                    s_hasWingdings = installed ? 1 : -1;
                }

                return s_hasWingdings > 0;
            }
        }
    }
}
