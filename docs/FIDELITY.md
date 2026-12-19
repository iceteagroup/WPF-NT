# Fidelity: WPF NT against Microsoft's WPF

Microsoft's WPF is the oracle for WPF NT's rendering (PLAN 8.1). A **golden corpus** of small XAML scenes is rendered
by Microsoft's WPF on a Windows CI runner (the *references*, committed to the repository) and by WPF NT's headless
renderer on Linux; every scene is compared pixel by pixel and the results are written to a report with diff images.
Per-scene thresholds in a baseline file turn regressions into CI failures while known differences stay accepted.

| Part | Where |
|---|---|
| Scenes (XAML, one feature each, plus composite screens) | `tests/WPF-NT/Fidelity/Scenes/<category>/<name>.xaml` |
| Corpus fonts (Liberation Sans/Serif/Mono 2.1, SIL OFL 1.1) | `tests/WPF-NT/Fidelity/Scenes/Fonts` (license: `OFL.txt`) |
| Corpus images (generated test patterns, MIT like the repository) | `tests/WPF-NT/Fidelity/Scenes/Images` |
| Corpus pixel shaders (HLSL sources; `.ps` bytecode and `.asm` listings compiled by fxc on the Windows runner) | `tests/WPF-NT/Fidelity/Scenes/Shaders` |
| Text probes (FormattedText cases) | `tests/WPF-NT/Fidelity/Scenes/text-probes.json` |
| Shared loading/rendering code (compiled into both sides) | `tests/WPF-NT/Fidelity/Shared` |
| Reference renderer (Microsoft's WPF, `net10.0-windows`, `UseWPF`) | `tests/WPF-NT/Fidelity/Reference` |
| References (PNG per scene, `text-metrics.json`) | `tests/WPF-NT/Fidelity/References/<dpi>` |
| WPF NT renderer, comparison and report | `tests/WPF-NT/Fidelity/Runner` (`WpfNt.Fidelity`, in WPF-NT.slnx) |
| Thresholds | `tests/WPF-NT/Fidelity/baseline.json` |
| Workflow (Windows references + Linux comparison) | `.github/workflows/wpfnt-fidelity.yml` |
| Comparison in CI (started by hand) | `.github/workflows/wpfnt-ci.yml` (Linux job, artifact `fidelity-report`) |

## How a scene is rendered

Both sides run the same code (`Shared/SceneHost.cs`), so the only difference is the WPF underneath:

1. An `Application` is created (pack URIs need it) — on WPF NT after the headless platform is installed.
2. The scene file is parsed with `XamlReader.Load` and a `ParserContext` whose base URI is the scene file, so relative
   image sources (`../Images/small.png`) resolve the same on both sides.
3. It is placed in a white `Border` that carries the corpus font (`Liberation Sans`, 12 px, inherited) and the
   resources `FidelitySans`, `FidelitySerif` and `FidelityMono` (use them with `{DynamicResource ...}`), and the theme
   dictionary named by the scene's directive (Aero2 by default; `Fluent.Light`, `Fluent.Dark`, or `None`).
4. Measure/arrange at the scene root's `Width`/`Height`, drain the dispatcher (bindings, templates, `Loaded`), three
   times; then `RenderTargetBitmap` at the DPI (96 for now) in `Pbgra32`, written as an opaque PNG.

Both sides load the same font files through file URIs, so text differences are differences of the text stack
(shaping, positioning, rasterization), not of the fonts. Controls are never focused, so no caret or focus visual
appears; no scene animates (no indeterminate progress bars).

## Adding a scene

1. Add `Scenes/<category>/<name>.xaml` (the scene's name is `<category>-<name>`; category folder names must not
   collide with `Fonts` or `Images` when case is ignored, since the references are rendered on Windows). Start with the copyright comment;
   add `<!-- fidelity: theme=Fluent.Light -->` for another theme. The root element needs a fixed `Width` and `Height`
   (keep it small: 200x150 is typical). Use only the corpus fonts and images.
2. Render it with WPF NT to check it loads: `dotnet artifacts/bin/WpfNt.Fidelity/x64/Release/net10.0/WpfNt.Fidelity.dll <name>`
   (it reports "no reference" until the references are regenerated).
3. Regenerate the references (below), commit the new PNG, and add the scene to the baseline.

Scenes with a `ShaderEffect` use `FidelityShader` (`Shared/FidelityShader.cs`, prefix
`xmlns:f="clr-namespace:WpfNt.Fidelity;assembly=WpfNt.Fidelity"`): `Shader` names a compiled shader in
`Scenes/Shaders`, `Input`/`Input2` are samplers s0 and s1 (`InputSampling` sets s0's sampling mode), `C0`..`C5` are
float registers (`Point4D`), plus `DdxUvRegister` and `PadLeft`/`PadTop`/`PadRight`/`PadBottom`. fxc runs only on
Windows: add the `.fx` source (`ps_2_0`, or a `// target: ps_3_0` line), run the workflow, and commit the `.ps` and
`.asm` files of its `fidelity-shaders` artifact next to the source (the reference job compiles the shaders before
rendering, so its references already use them).

Text probes are entries of `text-probes.json` (`id`, `text`, `font` Sans/Serif/Mono, `size`, `bold`, `italic`,
`maxWidth`, `maxHeight`, `lineHeight`, `alignment`, `trimming`).

## Regenerating the references

Real WPF runs only on the GitHub runner (Microsoft's WindowsDesktop runtime installed there):

1. Actions > **WPF NT Fidelity** > Run workflow (input `dpi`, default 96). The `references` job builds
   `Reference/WpfNt.Fidelity.Reference.csproj` and runs it over the corpus; it uploads the artifact
   `fidelity-references-<dpi>` (one PNG per scene plus `text-metrics.json`). With `use_fresh_references` the Linux job
   compares against them directly instead of the committed ones.
2. Download the artifact and unpack it into `tests/WPF-NT/Fidelity/References/<dpi>/`; commit.

Locally on Windows: `dotnet run --project tests/WPF-NT/Fidelity/Reference -c Release -- tests/WPF-NT/Fidelity/Scenes
tests/WPF-NT/Fidelity/References/96 96 [scene filter...]`. The project has its own `Directory.Build.props/targets` so
the repository's build (which builds WPF from source) does not apply to it, and it is not in WPF-NT.slnx.

## Running the comparison

```sh
eng/WPF-NT/make-prebuilt.sh /tmp/wpfnt-prebuilt                       # or build from source without WpfNtPrebuilt
dotnet build tests/WPF-NT/Fidelity/Runner -c Release -p:Platform=x64 -p:WpfNtPrebuilt=/tmp/wpfnt-prebuilt
dotnet artifacts/bin/WpfNt.Fidelity/x64/Release/net10.0/WpfNt.Fidelity.dll [--check] [--update-baseline] [--ink] [--dpi 96] [filter...]
```

Output in `artifacts/fidelity/`: `report.md`, `results.json`, `compare/<scene>.png` (WPF | WPF NT | diff),
`wpfnt/<scene>.png` and `diff/<scene>.png`. The whole corpus renders in a few seconds. `--ink` also prints, for every
band of rows with ink in a scene (a line of text), WPF NT's ink relative to WPF's (below).

## Reading the report

Per scene:

- **Differing px**: percentage of pixels whose largest channel difference exceeds the tolerance (16 of 255; set in
  `baseline.json`). Anti-aliasing differences of one or two levels do not count.
- **Mean delta** / **Max delta**: mean and largest absolute channel difference (0–255).
- **SSIM**: structural similarity of the luminance (8x8 windows, stride 4), 1 = identical. It is less sensitive to
  sub-pixel shifts than the pixel count and is the basis of the score.
- **Ink** (console and `results.json`): the sum of (255 - luminance) over the image, WPF NT's divided by WPF's. Below 1
  WPF NT draws lighter, above 1 heavier; meaningful for dark content on light backgrounds, such as text.
- **Status**: `ok` (within the baseline), `improved` (better than the baseline by more than the slack: update the
  baseline), `REGRESSION`, `new` (not in the baseline yet).

The **overall score** is the mean SSIM of all compared scenes times 100 (100 = every scene identical to WPF).

In the diff image, red pixels differ beyond the tolerance; tinted ones differ within it; the rest is the reference,
faded.

**Text conformance**: for every probe, WPF NT's FormattedText metrics minus WPF's (width, height, baseline, extent),
the largest difference of a character's highlight box (`BuildHighlightGeometry`) edges horizontally (char x: glyph
positions and advances along the line) and vertically (char y: line positions and heights), the largest difference
of the font's advance widths, and the number of lines on each side. `Error` is the largest of these, in DIPs.

## The baseline

`baseline.json` holds, per scene, the differing-pixel percentage and SSIM of the last accepted run, and per text probe
its error. `--check` fails when a scene's differing pixels grow by more than 0.5 percentage points or its SSIM drops by
more than 0.005, or a probe's error grows by more than 0.25 DIP. Scenes missing from the baseline or without a
reference never fail. When a renderer change improves (or deliberately changes) results, update the baseline in the
same commit:

```sh
dotnet artifacts/bin/WpfNt.Fidelity/x64/Release/net10.0/WpfNt.Fidelity.dll --update-baseline
```

(with a filter, only those scenes are updated). Rendering is deterministic, so the slack only absorbs small
cross-machine differences.

## Status (November 17, 2026, 96 DPI)

**144 scenes, overall score 99.84** (mean SSIM x 100); mean differing pixels 0.80%; 106 scenes within 1%.
**Text conformance: all 25 FormattedText probes match WPF exactly** (widths, heights, baselines, every character's
box, advances and line breaks, to 1/100 DIP), so the remaining text differences are rasterization and layout ones.

| Category | Scenes | Score | Worst |
|---|---:|---:|---:|
| clip | 5 | 99.95 | 99.92 |
| brushes | 11 | 99.92 | 99.70 |
| controls-aero2 | 14 | 99.92 | 99.83 |
| viewport3d | 8 | 99.92 | 99.59 |
| layout | 11 | 99.91 | 99.72 |
| shadereffect | 11 | 99.90 | 99.53 |
| opacity | 6 | 99.90 | 99.77 |
| controls-fluent | 14 | 99.90 | 99.63 |
| transforms | 6 | 99.88 | 99.76 |
| imaging | 11 | 99.80 | 98.26 |
| effects | 5 | 99.79 | 99.15 |
| shapes | 13 | 99.78 | 99.32 |
| tilebrush | 9 | 99.74 | 99.42 |
| text | 15 | 99.71 | 99.04 |
| flow | 5 | 99.62 | 98.89 |

The first comparison (score 98.00) found two renderer bugs that were fixed with it: dash lengths were scaled by the
pen thickness twice (`shapes-dashes` 0.81 -> 0.98), and a translucent visual applied its opacity to each drawing
instead of to its content as a whole, so overlapping children showed through each other (`opacity-nested-opacity`
0.95 -> 1.00).

### Resolved since the first comparison

- **Pixel snapping (guidelines)**, 98.00 -> 98.64: the renderer implements milcore's snapping frames
  (`Composition/SnappingFrame.cs`). A visual's guidelines (`SnapsToDevicePixels`, `VisualXSnappingGuidelines`), a
  `GuidelineSet` pushed in a drawing or set on a `DrawingGroup`, and the dynamic y guidelines of text lines
  (`PushGuidelineY1/Y2`: baselines, underline offsets) are converted to device space with the offset that rounds each
  to a pixel boundary; every device point of a fill, a widened stroke or an image moves by the offset of its nearest
  guideline, and glyph runs move vertically by their baseline's. As in milcore, a frame applies only under a scale and
  translation, a visual's content never snaps to its parent's guidelines, and a null `GuidelineSet` keeps the current
  ones. Aero2 borders are now single crisp pixel rows (`controls-aero2-textbox` 0.87 -> 0.98, `-combobox` 0.91 ->
  0.98, `-button` 0.93 -> 0.98, `-datagrid` 0.93 -> 0.98) and text baselines sit on pixel rows like WPF's.
  ![button](images/fidelity/controls-aero2-button.png)
- **`CombinedGeometry`**, 98.64 -> 98.78: the four combine modes are real boolean operations
  (`Geometry/PolygonOutline.cs`). Both operands are flattened, every edge is split where it meets another, and the pieces
  with the result on one side only are linked into the result's outline (outer contours and holes in opposite
  directions), so the combination fills and strokes like WPF's: Union no longer strokes the overlap, Intersect, Xor and
  Exclude are no longer drawn as the first geometry (`shapes-combined-geometry` 0.82 -> 1.00). `Geometry.Combine` and
  `GetOutlinedPathGeometry` return the same outlines instead of trapezoids, so their results can be stroked too.
  ![combined geometry](images/fidelity/shapes-combined-geometry.png)
- **Bitmap scaling**, 98.78 -> 98.89: `HighQuality` reductions follow milcore: an image reduced by more than √2 is
  first prefiltered with WIC's Fant scaler (area averaging) to the size `CBaseMatrix::ComputePrefilteringDimensions`
  picks (the original size times the largest power of 1/√2 not below the scale, per axis), then sampled bilinearly;
  the mipmaps that looked like point sampling are gone (`imaging-downscale-highquality` 0.92 -> 0.98).
  `NearestNeighbor` takes the texel after a sample that falls on a texel boundary, WPF's phase
  (`imaging-downscale-nearest` 0.93 -> 1.00).
  ![downscale](images/fidelity/imaging-downscale-highquality.png)
- **Bold and oblique simulation**, 98.89 -> 98.91: a font family lists the simulated faces DirectWrite adds: an
  oblique of every upright face without an italic of its weight and stretch, and an emboldened copy of the heaviest
  regular-weight face of each stretch and slope that has no semibold or heavier face. WPF picks typefaces from that
  list, so bold and italic text in a family such as the corpus' Liberation Serif (regular face only) is synthesized as
  in WPF. Simulated bold strokes are widened by 1/24 em, DirectWrite's strength (`flow-paragraphs` 0.94 -> 0.96; the
  remaining difference was the weight of small text, resolved by the grayscale text rasterization below).
  ![flow paragraphs](images/fidelity/flow-paragraphs.png)
- **List markers in flow documents**, 98.91 -> 98.93: the managed LineServices placed the marker at the line's left
  indent as left-aligned text, so the main text's tab stop fell inside it ("1Numbered", the period hidden). WPF asks
  for right alignment (`GetAutoNumberInfo`): the marker now ends at the marker offset and the added tab moves the text to
  its tab stop, with WPF's gap (`flow-lists` 0.94 -> 0.97).
  ![lists](images/fidelity/flow-lists.png)
- **Lines with mixed font sizes**, 98.93 -> 99.06: a line's height came from all its runs including the line break or
  paragraph end, which WPF gives the paragraph's default font, so a line of 9 px text ended by a `LineBreak` in a
  14 px TextBlock was as tall as a 14 px line. As in LineServices, the end of line now counts only on a line without
  other content (`text-inlines` 0.83 -> 0.98).
  ![inlines](images/fidelity/text-inlines.png)
- **Relative linear gradients on non-square bounds** (mean differing pixels 2.03% -> 1.87%): as in milcore
  (`RealizeGradientPoints`), relative start and end points are mapped to the bounding box first and the color bands are
  perpendicular to the gradient vector there, then the brush transforms apply; WPF NT drew the bands perpendicular in
  the unit square, so on a wide box they leaned towards the other diagonal (`clip-clip-ellipse` 10.2% -> 0.6% differing
  pixels, `shapes-stroke-gradient` 10.7% -> 1.2%; small deltas over large areas, so SSIM barely moves).
  ![gradient](images/fidelity/clip-clip-ellipse.png)
- **Square dash caps**, 99.06 -> 99.07: the SDM stroker has only flat, round and triangle dash caps, so `Square` came
  out flat (short dashes, long gaps). The pen stroker now lengthens every dash by half the thickness at both ends
  (pattern units are thicknesses: each dash grows by one unit into its gap, gaps shorter than that join, and the pattern
  starts half a unit earlier), which is the square cap's shape (`shapes-dashes` 0.980 -> 0.993). Zero-length round
  dashes already match WPF pixel for pixel since the snapping change.
  ![dashes](images/fidelity/shapes-dashes.png)
- **Fluent accent colors** (mean differing pixels 1.87% -> 1.74%): outside Windows (no WinRT `UISettings`) every
  accent shade was `#0078D4`, because `AccentColorHelper` ignored the per-shade value. Each shade now falls back to
  Windows 11's default blue palette as `UISettings` reports it there (`AccentDark1` `#0067C0` for light-theme fills,
  `AccentLight2` `#60CDFF` for dark-theme fills, ...), the colors the Windows runner's WPF uses
  (`controls-fluent-progressbar` 8.5% -> 0.0% differing pixels, `-slider` 3.1% -> 0.1%, `-button` 3.8% -> 1.3%).
  ![fluent progress bar](images/fidelity/controls-fluent-progressbar.png)
- **Fluent icon font**, 99.07 -> 99.11: the Fluent theme's symbol font (`Segoe Fluent Icons, Segoe MDL2 Assets`) now
  ends with WPF NT's stand-in, `WPF NT Fluent Icons` (`src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.Fluent/WpfNt/FluentIcons`, a resource of
  PresentationFramework.Fluent): the theme's 14 icons (check mark, indeterminate mark, chevrons, carets, clear, calendar,
  back and forward) drawn from Microsoft's Fluent UI System Icons (MIT license) at the Segoe Fluent Icons code points
  (`eng/WPF-NT/tools/FluentIcons/make_fluent_icons.py`). Where Segoe Fluent Icons is installed it still wins. Two
  bugs kept fonts in assembly resources from loading outside Windows and were fixed with it: a location such as
  `/Assembly;component/Fonts/` parsed as an absolute Unix path instead of relative to the base URI, and a missing file
  location went to the Windows file mapping
  (`controls-fluent-expander` 0.957 -> 0.994, `-combobox` 0.982 -> 0.990, `-checkbox` 0.980 -> 0.985).
  ![fluent checkbox](images/fidelity/controls-fluent-checkbox.png)

- **ShaderEffect and 3D** (new categories; score 99.11 -> 99.21 with them): 11 `shadereffect-*` scenes run
  fxc-compiled `ps_2_0` shaders (grayscale, invert, color matrix, ripple with bilinear and nearest sampling, swirl with
  coordinates outside 0..1, texkill and cmp, a padded shadow using the DdxUvDdyUv register, two-input blends with image
  and visual brushes, effects under a scale), all at 0.995 SSIM or above: the interpreter follows milcore's software
  path (texture coordinates at pixel corners, nearest-neighbor for `Auto`, round-to-nearest-even bytes); the remaining
  differences are single pixels at antialiased edges. 8 `viewport3d-*` scenes (directional, point and spot lights,
  specular, emissive and back materials, depth, perspective, orthographic and matrix cameras, image and gradient
  textures, `Viewport2DVisual3D`) match WPF's software 3D pixel for pixel or nearly (worst 0.996: the visual brush
  texture of `Viewport2DVisual3D` is slightly softer). Two fixes came from them: additive light (emissive, specular)
  wrapped around in the compositor's blending instead of saturating (`viewport3d-ortho-depth` 0.870 -> 1.000), and image
  brushes on meshes are sampled at the image's resolution as milcore does (`viewport3d-textures` 0.977 -> 0.9999).
  ![sphere](images/fidelity/viewport3d-sphere-specular.png)
  ![swirl](images/fidelity/shadereffect-swirl.png)
- **Grayscale text rasterization**, 99.21 -> 99.84 (text 97.08 -> 99.71, controls-aero2 98.49 -> 99.92, flow 97.39 ->
  99.62, controls-fluent 99.22 -> 99.90, layout 99.14 -> 99.91): text was filled as antialiased outlines, 10-25% lighter
  than WPF's at 9-14 px. Glyph runs are now drawn as milcore draws text realized as bitmaps
  (`Rendering/GlyphRasterizer.cs`, `RenderWalker.DrawGlyphRunMask`): `CGlyphRunResource` asks DirectWrite for its
  ClearType natural mode (for `TextRenderingMode` Auto and Grayscale with ideal metrics), which grid-fits the outlines
  vertically with the font's TrueType instructions and samples every pixel row once, on its center line, so horizontal
  stems and the x-height fill whole rows; `CGlyphRunRealization` applies the enhanced contrast table
  (alpha (k + 1) / (alpha k + 1)) to the 3x1 ClearType texture; the grayscale painter (`CSWGlyphRunPainter`) samples each
  pixel's middle subpixel. The match was measured, not assumed (`--ink`): the per-line ink ratio of 7-48 px text is
  0.99-1.01 with contrast k = 0.5 (DirectWrite's default ClearType contrast), the gamma correction off (gamma 1.0 under
  `RenderTargetBitmap`; 1.8-2.2 makes black text 5-15% lighter than WPF's), a pixel-wide horizontal filter (a
  1-2-3-2-1 subpixel filter is 5% heavier and blurrier), hinting at the size rounded to whole pixels per em whatever the
  `gasp` table says (text at 19.6 px has the cap height of 20 px, as in WPF; honoring `gasp` loses the hinting of 7 and
  8 px text, which WPF grid-fits), and TrueType dropout control for parts thinner than a row (serif feet). With
  grid-fitted y and natural x (subpixel positions, as DirectWrite's natural mode), simulated bold and oblique are applied
  after grid fitting. Rotated, skewed and non-uniformly scaled text is realized in the glyph run's scaled space and
  sampled bilinearly (`text-rotated` 0.978 -> 0.996); above 100 pixels per em text stays geometry, DirectWrite's
  outline mode. `TextOptions.TextRenderingMode` is followed: `Aliased` with display metrics is realized bilevel with
  monochrome hinting, the others grayscale (ClearType is grayscale under `RenderTargetBitmap`), and display-measured
  runs start on whole pixels with grid-fitted x. Per scene: `text-small` 0.961 -> 0.990 (ink 0.76 -> 0.99),
  `text-sizes` 0.969 -> 0.996 (0.89 -> 1.01), `text-styles` 0.966 -> 0.995, `text-trimming` 0.952 -> 0.998,
  `flow-paragraphs` 0.961 -> 0.989 (0.80 -> 0.98), `controls-aero2-checkbox` 0.972 -> 0.999, `layout-viewbox` 0.988 ->
  0.997. All 25 `FormattedText` probes still match exactly.
  ![sizes](images/fidelity/text-sizes.png)
  ![small](images/fidelity/text-small.png)
  ![flow paragraphs](images/fidelity/flow-paragraphs.png)

### Known differences (follow-up)

Each image shows WPF | WPF NT | diff.

1. **Text hinting details**: SDM's TrueType interpreter and DirectWrite's natural mode round a few heights differently
   (an x-height or a serif a row apart in some glyphs), and Liberation Serif's simulated bold and italic are drawn
   slightly lighter (`flow-paragraphs`, ink 0.98).
2. **Disc bullets** are about 3 px across at 12 px where WPF's Wingdings bullet is 4 px (the Unicode bullet of the
   list's font stands in for Wingdings).
3. **Fluent theme icons** come from Fluent UI System Icons where Segoe Fluent Icons is not installed; a few glyphs
   (the DataGrid sort arrows, the resize grip, the Frame menu marker) have no stand-in yet.
4. **Dash phase on closed curves**: on the dashed ellipse of `shapes-dashes` the dashes sit up to a pixel from WPF's
   (milcore's dasher measures the flattened Bézier length slightly differently).
