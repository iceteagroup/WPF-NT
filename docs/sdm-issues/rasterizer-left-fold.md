# SDM: antialiased coverage depends on where the raster bounds start

**Status:** fixed upstream in SDM `2f6c71e2` (covers in fixed point, 1/16384 pixel; in WPF NT's pin since `96a4d518`).
WPF NT's workaround is removed: `EdgeFor`, `FoldDamage`/`AddFold`, the widened and split dirty rectangles
(`AddExtended`) and edge tracking of SDM's polygon fills and clips are gone, and horizontal scrolls use scroll layers.
Checked with the partial-redraw tests (`RendererPerformanceTests`, `ScrollLayerTests`, `KanbanBoardTests`,
`BitmapCacheTests`, `MotionTests`: five runs, all equal to whole redraws; with the SDM of `13703dc` and the workaround
off, `DirtyRegions_RenderDataComparedRecordByRecord` finds two frames that differ) and `NorthwindDashboard --perf` with
`WPFNT_DIRTY_REGIONS_VERIFY=1` (no frame differs). `RenderSurface.EdgeNeeded` remains for text WPF NT rasterizes from
outlines itself (`GlyphRasterizer`), which SDM's change does not concern.

The text below describes the state at `13703dc`.

## Symptom

The same shape drawn twice, once with raster bounds (the compositor's clip) that start at its left and once with
bounds that start inside it, gives antialiased pixels that differ by one coverage level in the rows where a slanted or
curved edge lies left of the bounds. Vertical edges are exact. A shape that ends left of the bounds draws nothing
inside them either way.

For a retained-mode renderer this matters whenever part of a frame is redrawn: a dirty rectangle that cuts through a
rounded card, an ellipse or a path redraws its rows one level off from the pixels around it, and pixels shifted by a
scroll no longer equal a redraw. WPF NT's dirty-region verification (`WPFNT_DIRTY_REGIONS_VERIFY=1`) compares a partial
frame byte for byte with a whole one, which is how it was found (`docs/PERFORMANCE.md`, "dirty regions" and
"Scrolling").

## Where in SDM (13703dc)

`NET/System/Drawing/Engine/Raster/Rasterizer.cs`:

- `AddAreaSegment` (summary at lines 226-228, code from line 230): segments are clipped to the bounds; "parts left of
  the bounds become vertical at the left bound (they still change the winding of every pixel to their right)"
  (`PushEdge(l, …, l, …, sign)`, lines 276 and 330). Mathematically the folded edge contributes the same winding to the
  pixels on its right.
- `RowSegment` (from line 571) turns each piece into cells whose `Cover` and `Area` are `float` (`float cover =
  (float)((ye - ys) * sign)`), and the sweeps (sparse cells: lines 852-868; dense buffer: lines 789-794) sum them per
  cell and run a `float acc` along the row.

So a slanted edge left of the bounds is accumulated as one vertical cell at the bound, while the same edge drawn with
wider bounds is accumulated as many partial covers (one per column it crosses), summed in single precision in another
order. The totals differ by rounding, and `Coverage(acc)` rounds some of them to the next level. (This reading of
the cause is from the code; the observed one-level difference is from WPF NT's measurements.)

## What WPF NT does instead

It cannot change the rasterizer, so it makes every partial redraw accumulate the same rows as a whole redraw:

- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Composition/RenderWalker.Damage.cs`: `EdgeFor` (line 857)
  finds the leftmost column of shapes with non-vertical edges crossing a dirty rectangle's left side, and `FoldDamage`
  (line 948) adds the rows such shapes cross to the damage of a horizontal scroll.
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Rendering/RenderSurface.cs`:
  `TrackEdges`/`EdgeNeeded`/`TrackEdge` (lines 45-94) catch, while drawing, a crossing shape `EdgeFor` missed, and the
  rectangle is drawn again.
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Composition/Resources/RenderTargetResources.cs`:
  `PrepareRectangles`/`AddExtended` (from line 627) widen dirty rectangles, split them into bands so that only the
  affected rows are widened, and merge them again.
- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Composition/DirtyRegions.cs`: `AddFold` (line 760); scroll layers
  are not used when a shape crosses the viewport's left side.

The cost is code in these four files and pixels: dirty rectangles are drawn from the left edge
of every rounded shape in their rows (a card drag in the Northwind board redrew 211,000 pixels for a 33,000-pixel card
before rectangles were merged).

## Proposed change

Make the accumulation independent of how an edge is split, so that folding is exact for every edge:

- accumulate `Cover` (and the row's running sum) in integers of a fixed-point y (for example 1/256 pixel, as FreeType's
  cells do): the covers of the pieces of one edge then telescope exactly to the cover of the whole edge, whatever
  columns it is cut at; or
- at least accumulate `Cover`/`acc` in `double`, which makes a different rounding very unlikely but not impossible.

The area term (`Area`) only affects the cell it is in, which lies inside the bounds in both cases, so it does not need
to change. The dense buffer (`denseCover`, line 59) needs the same change. A patch is not proposed here: the
rasterizer is SDM's hottest loop, and the change needs SDM's corpus and benchmarks to validate.

With such a change WPF NT could drop `EdgeFor`, `EdgeNeeded`, `FoldDamage` and the widened rectangles.
