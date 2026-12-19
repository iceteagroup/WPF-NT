# SDM: no boolean operations on paths

**Status:** SDM missing feature (engine), low priority, no patch proposed. WPF NT implements them on flattened polygons.

## Need

Union, intersection, exclusion and xor of two filled paths giving a path: WPF's `CombinedGeometry`,
`Geometry.Combine`, `GetOutlinedPathGeometry`, area and containment tests between geometries
(`Geometry.FillContainsWithDetail`). SVG 2 (`clip-path` of shapes), PDF export and most vector editors need the same.

## Where in SDM (13703dc)

- `NET/System/Drawing/Engine/Geometry/PathGeometry.Operations.cs`: bounds, `Flatten`, `Reverse`, `Warp`, `Widen`,
  `IsVisible`, `IsOutlineVisible`; no combination of two paths.
- `NET/System/Drawing/Engine/Raster/ScanRegion.cs`, line 142: `Combine(ScanRegion, CombineMode)` combines device-space
  scan regions (whole pixels), which is what GDI+'s `Region` needs; the result is not a path.
- SDM's SVG renderer clips with coverage masks (`Shared/System/Drawing/Svg/Rendering/ClipMaskBuilder.cs`), not with
  vector clipping.

## What WPF NT does instead

In `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Geometry`:

- `PolygonOutline.cs`: boolean operations on flattened polygons that return the result's boundary (edges split where
  they meet, pieces kept when the result covers exactly one side, linked into contours); used for `CombinedGeometry`
  (`Composition/Resources/GeometryResources.cs`, line 266) and milcore's combine and outline exports
  (`Interop/MilCore.Geometry.cs`, lines 251 and 283).
- `PolygonBoolean.cs`: a scanline sweep that returns trapezoids, exact in area; used for areas and the geometry
  relation tests (`Interop/MilCore.Paths.cs`, lines 249-256).

Both work on flattened polygons, so curves come back as polylines.

## Proposed change

A `PathGeometry`/`Polygon` combine in SDM's geometry layer (for example `Polygon.Combine(Polygon, Polygon,
CombineMode)` with the fill rule of each operand, returning closed contours with outer contours and holes in opposite
directions). WPF NT's `PolygonOutline` (MIT, 390 lines; compared with WPF in the fidelity scene
`tests/WPF-NT/Fidelity/Scenes/shapes/combined-geometry.xaml`) can be the starting point. Robustness on nearly
coincident edges is the part that needs the most testing.
