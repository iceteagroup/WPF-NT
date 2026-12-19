# SDM: no colour glyphs (COLR/CPAL, CBDT, sbix)

**Status:** provided by SDM since `96a4d518`, not used by WPF NT yet. SDM draws the bitmap glyphs of `CBDT`/`CBLC` and
`sbix` fonts (`b0d3422f`) and `COLR`/`CPAL` layered glyphs, with a colour glyph API for hosts (`47e963e5`:
`LayoutFace.IsColorGlyph`, `TextGeometry.ColorGlyphs`, `ColorGlyphRenderer`). WPF NT rasterizes and caches glyphs itself
and still draws every glyph from outlines in one colour; using SDM's colour glyphs (and listing the colour emoji fonts
among the fallback candidates again) is a separate WPF NT task (`docs/FEATURES.md`: planned on every platform).

The text below describes the state at `13703dc`.

## Need

Emoji and other colour glyphs. WPF on Windows gets them from DirectWrite (Segoe UI Emoji uses COLR/CPAL). The system
emoji fonts of the other platforms are bitmap fonts: Noto Color Emoji on Linux and Android (`CBDT`/`CBLC`, no `glyf`
table: the copy on the machine these notes were written on has the tables `CBDT CBLC GSUB OS/2 cmap head hhea hmtx maxp
name post vhea vmtx`) and Apple Color Emoji on macOS and iOS (`sbix`).

## Where in SDM (13703dc)

`NET/System/Drawing/Engine/Text/OpenType`:

- `Tags.cs`, lines 83-90 define `CBDT` and `sbix`; nothing reads them, and there are no `COLR`/`CPAL` tags or readers
  (only names in the WOFF2 decoder's table list).
- `OutlineFormat.cs`: `None` is "No outlines (bitmap-only fonts such as color emoji fonts): glyphs render empty";
  `FontInfoReader.cs`, lines 170-173, gives that format to any face without `glyf`/`loca`, `CFF2` or `CFF `.
- `FontCollectionIndex.cs`, lines 58, 203 and 295: such faces are not listed as families and font lookups skip them
  (GDI+ does not list bitmap fonts either).
- Faces with `COLR` and outlines (Segoe UI Emoji, for example) are drawn from their base glyphs' own outlines, if they
  have any, in one colour.

## What WPF NT does instead

Nothing that renders colour. `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/FontFallback.cs` lists the
outline emoji families among the fallback candidates ("Noto Emoji", "Segoe UI Emoji") and picks a candidate by its
character map. Noto Emoji is a monochrome outline font and draws emoji in one colour. WPF NT's system collection groups
every face of SDM's index, bitmap-only ones included (`Text/TextInterface/Fonts.cs`, `FontCollection`), so that
`Fonts.SystemFontFamilies` lists them and a family asked for by name resolves, as with DirectWrite. A face without
outlines covers no characters in WPF NT (`TextInterface.Font.HasCharacter`, `Font.HasOutlines`): font fallback skips it,
and text set in such a family falls back character by character to a font with outlines. This fixed a WPF NT bug: where
Noto Color Emoji was installed, emoji that no earlier fallback candidate had were given its glyphs, which have no
outlines, and drew as empty advances (as did all emoji set in `FontFamily="Noto Color Emoji"`). When SDM draws colour
bitmaps, `HasOutlines` becomes "has outlines or colour glyphs" and the colour emoji fonts go back among the fallback
candidates, before Noto Emoji.

## Proposed change

In SDM, in order of reach:

1. `CBDT`/`CBLC` and `sbix` bitmap glyphs: decode the strike nearest the requested size (PNG through SDM's PNG
   decoder), scale it, and draw it as an image at the glyph's position. This covers Linux, Android, macOS and iOS
   system emoji. Faces with colour bitmaps would then be listed (`OutlineFormat` or a separate flag for "has colour
   glyphs") so fallback can find them.
2. `COLR` v0 with `CPAL`: layers of outline glyphs, each filled with a palette colour (or the text colour, index
   0xFFFF).
3. `COLR` v1 (gradients, transforms, compositing) on top of that, reusing the engine paints of
   [gradients.md](gradients.md).

The text layer needs a way to say that a glyph is drawn as colour (an image or layers) rather than as a coverage mask
in the brush, both for System.Drawing's `DrawString` and for callers like WPF NT that place glyphs themselves (a
per-glyph "colour glyph" query and a draw call on the engine would be enough for WPF NT).
