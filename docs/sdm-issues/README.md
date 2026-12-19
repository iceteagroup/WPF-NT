# SDM issues: what would be better fixed or added in System.Drawing.Managed

WPF NT draws with System.Drawing.Managed (SDM) and never modifies it (`docs/PLAN.md`, decision D2): it uses the
SystemDrawing-NT package from nuget.org (until December 2026 it compiled the engine sources of a pinned version of
SDM's `4.2` branch, the one of November 22, 2026). Where SDM lacks something or behaves in a way WPF NT has to work around, WPF NT writes its own code. This
folder lists those places for SDM's owners: what is missing or wrong in SDM (with file and line in the November 18
version, where the items were written), what WPF NT does meanwhile, and what a change in SDM could look like. Every item was checked
in SDM's sources of that version; WPF NT's measurements are cited where they are the evidence.

Kinds: **bug** (SDM does something wrong), **behaviour** (correct alone, a problem for a host like WPF NT), **missing
feature**, **API gap** (the capability exists but a host cannot reach or replace it). Impact is for WPF NT and SDM's
other users, as far as it is known.

| Item | Kind | Impact | Status | Patch |
|---|---|---|---|---|
| [Antialiased coverage depends on where the raster bounds start](rasterizer-left-fold.md) | behaviour | medium: partial redraws and scrolled pixels differed by one level unless WPF NT widened dirty rectangles (code in four files, more pixels drawn) | fixed upstream, workaround removed | no |
| [Installed-font index rebuilt at every start, cannot be supplied](font-index.md) | API gap | medium: 2.8 s of a 4.3 s cold first start on Windows; WPF NT supplies its cached index | fixed upstream (`SystemFonts.SetIndexFactory`), used by WPF NT | no |
| [CID-keyed CFF fonts with only a Font DICT FontMatrix are 1000 times too small](cid-font-matrix.md) | bug | low: GNU Unifont (Linux) drew nothing; where it was the only font with some emoji, they drew blank | fixed upstream, checked in WPF NT | [yes](cid-font-matrix.patch) (applied upstream) |
| [iOS Simulator: the installed fonts are the Mac's](ios-simulator-fonts.md) | bug | low: simulator only (development, CI screenshots) | fixed upstream; WPF NT keeps its own folder list | [yes](ios-simulator-fonts.patch) (applied upstream) |
| [No radial gradient and no padded linear gradient in the engine](gradients.md) | missing feature | low: WPF NT has its own paints; SDM's SVG has them privately | implemented in WPF NT | no |
| [No square dash cap in the stroker](square-dash-caps.md) | missing feature | low: WPF NT approximates by lengthening dashes; SDM's SVG splits dashes itself (up to 20,000) | worked around in WPF NT and in SDM's SVG | no |
| [Variable fonts drawn at their default instance only](variable-fonts.md) | missing feature | medium: wrong weights and widths for variable families; named instances not listed | provided by SDM (TrueType and CFF2), used by WPF NT | no |
| [No colour glyphs (COLR/CPAL, CBDT, sbix)](colour-fonts.md) | missing feature | medium: no colour emoji on any platform | provided by SDM (CBDT, sbix, COLR/CPAL and a colour glyph API), not used by WPF NT yet | no |
| [Glyph masks are grayscale only, in GDI+'s modes](subpixel-text.md) | missing feature | low: WPF NT has its own text rasterizer; subpixel text is planned | implemented in WPF NT (grayscale) | no |
| [Offscreen layers and blur only inside the SVG renderer](layers-and-blur.md) | missing feature | low: WPF NT needs milcore's own kernels anyway | implemented in WPF NT | no |
| [No boolean operations on paths](vector-booleans.md) | missing feature | low | implemented in WPF NT | no |
| [Decoders deliver only GDI+ pixel layouts](wide-pixel-formats.md) | API gap | low: 16-bit and CMYK images decode as 8-bit RGB in WPF NT | partly covered in WPF NT | no |
| [System.Drawing.Common types and members SDM does not define](system-drawing-types.md) | API gap | low: 33 types and `Graphics.FromHwnd` fail at run time in applications that use them | fixed upstream (SDM defines them now); the facades follow winforms-nt's SDM | no |

Since the pin moved to the November 22 version the font index hook, the rasterizer accumulation, the CID font matrix, the iOS
Simulator's fonts, variable fonts and the System.Drawing types are done in SDM, and colour glyphs are in SDM's OpenType
layer, waiting for WPF NT to use them. Open: gradients, square dash caps, layers and blur, path booleans, subpixel
text for hosts and wide pixel formats.

## Tracked elsewhere

- **Glyph masks of different sizes share a cache key** (SDM bug in `GlyphMaskCache`, fix proposed): tracked by
  winforms-nt in
  [`docs/sdm-issues/glyph-cache.md`](https://github.com/iceteagroup/WinForms-NT/blob/main/docs/sdm-issues/glyph-cache.md),
  with a patch. It does not affect WPF NT, which rasterizes and caches glyphs itself (`Rendering/GlyphRasterizer.cs`,
  `Rendering/GlyphCache.cs`) and never uses SDM's glyph mask cache (`docs/MODERN.md`, "Notes"). Not duplicated here.

## Checked and not listed

- **Font discovery in the iOS sandbox.** WPF NT's own font listing once read `FileSystemEntry.Attributes`, which on
  iOS fails with an `OutOfMemoryException` (fixed since). SDM's `FontDirectories.EnumerateFontFiles` uses
  `Directory.GetFiles`/`GetDirectories` and `FileInfo.LinkTarget`, which do not read the read-only attribute, and
  WPF NT's iOS builds used SDM's listing without that failure before; SDM is not affected.
- **`Compositor.BlendSpan`.** A WPF NT commit message says it "scattered the rows of a mask"; the code of the
  November 18 version (`Raster/Compositor.cs`, line 273, `BlendSpan(int y, int x, …)`: note `y` first) shows no defect, and the
  call that showed it was never committed, so it cannot be re-examined. WPF NT uses `BlendMask`.
- **Pixel formats** (`docs/PLAN.md`, section 3): WPF's extra formats (`Gray32Float`, the 128-bit float formats,
  `Bgr101010`, …) are WPF's (WIC's), not something System.Drawing needs; only the decoder side is listed
  ([wide-pixel-formats.md](wide-pixel-formats.md)).

## Patches

Patches are against SDM's November 18 version and only for small changes; each was checked with `git apply --check`
on a clean checkout of it, and SDM builds with it for `net10.0`. Both (`cid-font-matrix.patch`,
`ios-simulator-fonts.patch`) are fixed upstream now and kept for reference. Apply with `git -C <sdm checkout> apply <path to the .patch>`. SDM is read-only for WPF NT,
so none is applied here.
