# SDM: offscreen layers and blur exist only inside the SVG renderer

**Status:** SDM missing feature (engine), low priority, no patch proposed. WPF NT has its own layers and blur, and would
keep WPF-specific parts (milcore's kernel weights) even with an engine version. Since `96a4d518` SDM's engine has a
Gaussian blur shared with the SVG renderer (`Engine/Pixels/GaussianBlur.cs`, `578d5f9b`) and the GDI+ effects
(`Imaging.Effects`, `cdfc269f`); offscreen layers are still the SVG renderer's own. WPF NT does not use the engine blur.

## Need

A retained 2D renderer needs to draw content into an offscreen buffer, process it, and composite it back: group opacity,
opacity masks, effects (blur, drop shadow), bitmap caches. A separable blur with caller-given weights is the most
common processing step.

## Where in SDM (13703dc)

The engine has none of this (`NET/System/Drawing/Engine`: no layer type, no blur; the compositor draws into one
`PixelBuffer`). SDM's SVG renderer has its own, internal to SVG:

- `Shared/System/Drawing/Svg/Rendering/SvgLayer.cs`, line 15: "An offscreen layer: an 8-bit premultiplied ARGB bitmap
  … Group opacity, clip and mask coverage are applied in place … composited with a whole-pixel DrawImage";
- `Shared/System/Drawing/Svg/Rendering/LayerCompositor.cs`, line 15: filter, clip-path, mask and group opacity through
  offscreen layers;
- `Shared/System/Drawing/Svg/Filters/FilterBlur.cs` (line 19), `FastBoxBlur.cs`, `IntegerBlur.cs`: `feGaussianBlur` as
  three box blurs (Filter Effects 1) or a true Gaussian below a deviation of 2, separable, on float or 16-bit
  fixed-point buffers.

## What WPF NT does instead

- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Rendering/Layer.cs`: a pooled premultiplied layer with its own
  `RenderSurface` (released layers kept by size, up to 64 MB), composited by `LayerPaint` (line 153);
  `Rendering/SaturatingLayerPaint.cs` composites layers whose texels carry more colour than alpha (3D lighting, pixel
  shaders) as Direct3D's saturating source-over does.
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Composition/Resources/EffectResources.cs`: `BlurEffect` and
  `DropShadowEffect` with milcore's sampling weights (`CalculateSamplingWeights`: Gaussian with a deviation of a third
  of the radius, or a box) and milcore's radius rounding and limit, separable, rows and columns in parallel.

WPF's blur is not SVG's (different kernel for the same nominal radius), so SDM's `FilterBlur` could not be used as is.

## Proposed change

Only if SDM wants these as engine services (for SVG, for a future System.Drawing extension, and for hosts like WPF NT):

- an engine layer: a pooled premultiplied `PixelBuffer` for a device rectangle with a compositor bound to it, and a
  composite-back operation with opacity, an optional coverage mask and a clip (what `SvgLayer` and WPF NT's `Layer`
  both do);
- a separable convolution on premultiplied pixels with caller-given weights (a kernel half-width and weights), plus
  SVG's box-blur fast path. WPF NT would pass milcore's weights; SVG would keep its deviation-to-box mapping.

Until then the duplication is small and harmless; this item is listed for completeness of `docs/PLAN.md`'s gap list.
