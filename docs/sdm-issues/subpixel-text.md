# SDM: glyph masks are grayscale only, in GDI+'s rasterization modes

**Status:** SDM missing feature for hosts, no patch proposed. Low impact for WPF NT today: it has its own glyph
rasterizer and cache, and draws ClearType as grayscale (as WPF does under `RenderTargetBitmap`). Since `96a4d518` SDM
draws subpixel (ClearType) text with text gamma and enhanced contrast as opt-in `Graphics` extensions (`773455af`,
`ab2bf8b6`, `Raster/Compositor.TextMasks.cs`); not checked here whether a host that places glyphs itself can use it.

## Need

1. Subpixel (LCD, ClearType-style) text: three coverages per pixel, filtered, blended per colour channel. WPF uses it
   for `TextRenderingMode.ClearType`/`Auto` on opaque, axis-aligned text; GDI+ for `TextRenderingHint.ClearTypeGridFit`.
2. DirectWrite's natural rendering, which WPF's text is measured against: outlines grid-fitted vertically only
   (TrueType instructions in ClearType mode) with natural x positions, each pixel row sampled on its centre line with
   dropout control, horizontal coverage over the pixel's width, and the enhanced contrast curve.

## Where in SDM (13703dc)

- `NET/System/Drawing/Engine/Text/Layout/GlyphMaskMode.cs`: `Aliased`, `BoxFilter` (GDI+'s 8 x 4 filter) and
  `ExactArea`; one byte of coverage per pixel.
- `NET/System/Drawing/Engine/Text/OpenType/Hinting/GridFitMode.cs`, line 23: "ClearType grid-fitted text, drawn here as
  grayscale antialiased text"; `HintingPolicy.cs`, line 18, likewise.
- `NET/System/Drawing/Engine/Raster/Compositor.Masks.cs`, line 29: `BlendMask` takes one coverage per pixel; the
  compositor has no per-channel blend.
- The TrueType interpreter already has a ClearType mode (`HintingMode`), which WPF NT uses.

## What WPF NT does instead

- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Rendering/GlyphRasterizer.cs`: WPF's grayscale text (milcore's
  `CGlyphRunRealization` over DirectWrite's natural mode and `CSWGlyphRunPainter`): row-centre sampling with dropout
  control, coverage in thirds of a pixel (`Subpixels = 3`) of which the grayscale painter keeps the pixel's whole
  width, and the enhanced contrast table (k = 0.5). Fitted on WPF NT's fidelity corpus (`docs/FIDELITY.md`): text went
  from 97.08 to 99.71 when it replaced outline filling (commit `f449f39`).
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Rendering/GlyphCache.cs`: its own bounded glyph cache (16
  horizontal positions per pixel, grid-fitted or natural x), drawn through SDM's `Compositor.BlendMask`. WPF NT does
  not use SDM's `GlyphMaskCache`, which is why the [glyph-cache bug](README.md#tracked-elsewhere) does not affect it.
- Grid fitting itself is SDM's (`GlyphOutlineCache.GetGridFitted` with `HintingMode.ClearType`, from
  `Composition/Resources/GlyphRunResource.cs`).

Subpixel (coloured) text is not implemented (`docs/FEATURES.md`: "ClearType (subpixel) text", planned).

## Proposed change

In SDM, if subpixel text is wanted for System.Drawing too:

- a glyph mask mode with three coverages per pixel (the outline rasterized at three times the horizontal resolution,
  then a 5-tap FIR filter as ClearType's or FreeType's default LCD filter), cached like the other masks;
- a compositor blend that takes a coverage per channel (source over, with the alpha of each channel), only for
  opaque destinations, as both GDI+ and WPF restrict it;
- optionally DirectWrite's natural mode above as a `GlyphMaskMode` (vertical grid fit, row-centre sampling), which
  WPF NT would then use instead of its own rasterizer. WPF NT's `GlyphRasterizer` (MIT) shows the algorithm and the
  constants.

The masks of WPF NT's cache already hold the three subpixel bins, so a per-channel blend in SDM's compositor is the
part WPF NT would need first.
