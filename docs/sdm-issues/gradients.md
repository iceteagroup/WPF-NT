# SDM: no radial gradient and no padded linear gradient in the engine

**Status:** SDM missing feature (engine). No patch proposed. WPF NT has its own gradient paint sources; SDM's SVG
library has the same features privately.

## Need

WPF's `RadialGradientBrush` (an ellipse with a separate `GradientOrigin`, the focus) and the `Pad` spread method of
both gradient brushes, which is the default (`GradientSpreadMethod.Pad`: the end colours continue outside the
gradient). Also colour interpolation in linear scRGB (`ColorInterpolationMode.ScRgbLinearInterpolation`). The same
features are needed by SVG, CSS and any 2D API newer than GDI+.

## Where in SDM (13703dc)

The engine's paint sources are GDI+'s (`NET/System/Drawing/Engine/Paint`):

- `LinearGradientDescription.WrapMode` (lines 98-111) rejects `PaintWrapMode.Clamp` ("GDI+ does not support it for
  linear gradients and returns InvalidParameter"), so a linear gradient always tiles or flips: there is no pad.
- `PathGradientDescription`/`PathGradientPaint` are GDI+'s path gradient (a boundary polygon, a centre colour and
  focus scales), with `Clamp` meaning a single copy; it is not a two-point (focal) radial gradient, and it paints
  nothing outside its boundary (`PathGradientDescription.cs`, line 37), where a padded radial gradient continues
  with its last colour.
- There is no other gradient paint.

The SVG library already has both, as engine paint sources (`IPaintSource`), but internal to SVG:

- `Shared/System/Drawing/Svg/Paint/SvgSpanShader.cs`: `SvgLinearGradientShader` (line 156, pad at line 188) and
  `SvgRadialGradientShader` (line 209, "a two-circle radial gradient with a focal circle (SVG 1.1 / SVG 2 `fr`) and
  spreadMethod"), over `SvgGradientLut`;
- `Shared/System/Drawing/Svg/Paint/SvgGradient.cs`: `SvgSpreadMethod` (line 10: pad, reflect, repeat) and a float
  path (`RadialShader`, line 595).

## What WPF NT does instead

`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Rendering/GradientPaint.cs`: an `IPaintSource` base with a
1024-entry premultiplied ramp (stops in sRGB or scRGB interpolation, opacity folded in), Pad/Reflect/Repeat, and
`LinearGradientPaint` (line 153) and `RadialGradientPaint` (line 171, ellipse with origin). It samples each pixel
centre through a `Matrix` in double precision (no incremental stepping, no SIMD).

## Proposed change

Promote the SVG shaders to the engine as general paint sources, for example `Engine/Paint/RadialGradientPaint`
(two circles: focal centre and radius, end centre and radius, with a matrix for ellipses) and a linear gradient paint
with a spread mode `Pad | Reflect | Repeat`, both over a shared colour ramp built from stops (with an option for linear
interpolation of the stops). `LinearGradientDescription` can keep rejecting `Clamp` at the GDI+ API surface while the
engine paint supports pad; SVG then uses the engine classes. WPF NT would keep only the WPF-specific mapping (stop
colours from scRGB, `MappingMode`, `GradientOrigin` as the focal point with radius 0).
