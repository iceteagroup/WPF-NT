# SDM: the stroker has no square dash cap

**Status:** SDM missing feature (engine), no patch proposed. WPF NT and SDM's own SVG renderer both work around it, in
different ways.

## Need

WPF's `Pen.DashCap = PenLineCap.Square` (and SVG's `stroke-linecap: square` on a dashed stroke) puts a square cap on
both ends of every dash: each dash extends by half the pen width along its direction at both ends. GDI+ has no such
dash cap (`DashCap` is Flat, Round or Triangle), so SDM's engine does not either, although its stroker already draws
square line caps.

## Where in SDM (13703dc)

- `NET/System/Drawing/Engine/Geometry/GeometryEnums.cs`, lines 88-98: `DashCapStyle` has `Flat = 0`, `Round = 2`,
  `Triangle = 3` ("same values as GDI+ `DashCap`").
- `NET/System/Drawing/Engine/Geometry/Stroker.cs`, lines 519-523: any other dash cap becomes `CapStyle.Flat`; the dash
  pieces are then outlined with that cap (`DashFigure`, from line 745) by the same code that draws `CapStyle.Square`
  line caps.
- SDM's SVG renderer works around the same gap: `Shared/System/Drawing/Svg/Rendering/ShapePainter.cs`, lines 224-228
  ("GDI+ has no square dash cap: cut the dashes here and give each one the square line caps"), flattens the curves and
  splits the path into one subpath per dash (`SplitDashes`, line 781), up to `MaxSplitDashes` = 20,000 dashes
  (line 975); beyond that the dashes get flat ends (`GetPenStyle`, line 503).

## What WPF NT does instead

`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Geometry/PenStroker.cs` (lines 61-101) strokes with flat dash caps
and lengthens every dash by one pen width into its gap (half at each end, the pattern starting half a width earlier);
dashes whose gap is shorter than a width join. Along straight lines this is the same outline; along curves the
extension follows the curve where a square cap would continue along the tangent, and at a dash that ends at a sharp
corner it turns the corner (with the join) where a cap would not.

## Proposed change

Add `Square = 1` to `DashCapStyle` (the value GDI+'s `DashCap` leaves unused, matching `CapStyle.Square`) and accept it
in the stroker:

```csharp
var dashCap = (CapStyle)this.pen.DashCap;
if (dashCap != CapStyle.Round && dashCap != CapStyle.Triangle && dashCap != CapStyle.Square)
{
	dashCap = CapStyle.Flat;
}
```

`Pen.DashCap` keeps validating GDI+'s three values, so System.Drawing's behaviour does not change. Zero-length dashes
need a direction for their cap (`FinishPiece` receives the segment direction `ux, uy`, which looks sufficient, but this
was not tested). SVG could then pass the square cap to the engine and drop `SplitDashes` and its dash limit; WPF NT
would drop the lengthening.
