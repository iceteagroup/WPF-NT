# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
"""Builds src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.Fluent/WpfNt/FluentIcons/WpfNtFluentIcons.ttf, the stand-in for Segoe Fluent Icons that WPF NT's
Fluent theme falls back to where that Windows font is not installed.

The glyphs come from Microsoft's Fluent UI System Icons (MIT license; the TrueType fonts in the npm package
@fluentui/react-icons, lib/utils/fonts) and are mapped to the Segoe Fluent Icons code points the Fluent theme uses
(Styles/*.xaml). Both fonts put a 16 px icon on the em square, baseline at the bottom, so the glyphs keep their size.

Usage: python3 make_fluent_icons.py <FluentSystemIcons-Regular.ttf> <FluentSystemIcons-Filled.ttf> <output.ttf>
Needs fontTools (pip install fonttools).
"""
import sys

from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont

FAMILY = "WPF NT Fluent Icons"

# Segoe Fluent Icons code point -> (source font, Fluent UI System Icons glyph).
GLYPHS = {
    0xE70D: ("regular", "ic_fluent_chevron_down_16_regular"),   # ChevronDown (ComboBox, Expander, ToolBar)
    0xE70E: ("regular", "ic_fluent_chevron_up_16_regular"),     # ChevronUp (Expander)
    0xE76B: ("regular", "ic_fluent_chevron_left_16_regular"),   # ChevronLeft (Expander, TreeView right-to-left)
    0xE76C: ("regular", "ic_fluent_chevron_right_16_regular"),  # ChevronRight (MenuItem, Expander, TreeView)
    0xE73E: ("regular", "ic_fluent_checkmark_16_regular"),      # CheckMark (CheckBox, MenuItem, DataGrid)
    0xE9AE: ("regular", "ic_fluent_subtract_16_regular"),       # indeterminate CheckBox
    0xE894: ("regular", "ic_fluent_dismiss_16_regular"),        # Clear (TextBox)
    0xE787: ("regular", "ic_fluent_calendar_ltr_16_regular"),   # Calendar (DatePicker)
    0xE72A: ("regular", "ic_fluent_arrow_right_16_regular"),    # Forward (Frame, NavigationWindow)
    0xE72B: ("regular", "ic_fluent_arrow_left_16_regular"),     # Back (Frame, NavigationWindow)
    0xEDD9: ("filled", "ic_fluent_caret_left_12_filled"),       # CaretLeftSolid8 (ScrollBar)
    0xEDDA: ("filled", "ic_fluent_caret_right_12_filled"),      # CaretRightSolid8 (ScrollBar)
    0xEDDB: ("filled", "ic_fluent_caret_up_12_filled"),         # CaretUpSolid8 (ScrollBar, Calendar)
    0xEDDC: ("filled", "ic_fluent_caret_down_12_filled"),       # CaretDownSolid8 (ScrollBar, Calendar)
}


def main(regular_path, filled_path, output_path):
    sources = {"regular": TTFont(regular_path), "filled": TTFont(filled_path)}
    upem = sources["regular"]["head"].unitsPerEm
    if sources["filled"]["head"].unitsPerEm != upem:
        raise SystemExit("the source fonts have different em sizes")

    order = [".notdef"]
    glyphs = {".notdef": TTGlyphPen(None).glyph()}
    metrics = {".notdef": (upem, 0)}
    cmap = {}
    for code, (style, name) in sorted(GLYPHS.items()):
        font = sources[style]
        glyph_set = font.getGlyphSet()
        pen = TTGlyphPen(glyph_set)
        glyph_set[name].draw(pen)
        glyph = pen.glyph()
        glyph.recalcBounds(None)
        target = "uni%04X" % code
        order.append(target)
        glyphs[target] = glyph
        metrics[target] = (glyph_set[name].width, getattr(glyph, "xMin", 0))
        cmap[code] = target

    builder = FontBuilder(upem, isTTF=True)
    builder.setupGlyphOrder(order)
    builder.setupCharacterMap(cmap)
    builder.setupGlyf(glyphs)
    builder.setupHorizontalMetrics(metrics)
    builder.setupHorizontalHeader(ascent=upem, descent=0)
    builder.setupNameTable({
        "familyName": FAMILY,
        "styleName": "Regular",
        "uniqueFontIdentifier": FAMILY + " Regular",
        "fullName": FAMILY,
        "psName": FAMILY.replace(" ", "") + "-Regular",
        "copyright": "Glyphs from Fluent UI System Icons, Copyright (c) 2020 Microsoft Corporation (MIT license)",
        "licenseDescription": "MIT license",
    })
    builder.setupOS2(sTypoAscender=upem, sTypoDescender=0, sTypoLineGap=0, usWinAscent=upem, usWinDescent=0,
                     fsType=0, achVendID="WPNT")
    builder.setupPost()
    builder.save(output_path)


if __name__ == "__main__":
    if len(sys.argv) != 4:
        raise SystemExit(__doc__)
    main(*sys.argv[1:])
