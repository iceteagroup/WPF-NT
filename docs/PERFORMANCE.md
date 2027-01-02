# Performance

How WPF NT's renderer keeps interaction fast, how to measure it, and the latest numbers. Plan: [PLAN.md](PLAN.md)
sections 4.4 and 8.4; status: [FEATURES.md](FEATURES.md), Quality.

**Try applications in Release builds.** A Debug build of WPF NT runs WPF's assertions; WPF NT's own assemblies are
compiled optimized in Debug too (`WpfNtOptimizeDebug`, see [Debug and Release](#debug-and-release)), but the
application's code and WPF's checks are not. Use `dotnet build -c Release` (or the `Release` configuration in Visual
Studio) to judge how an application feels.

## How a frame is rendered

WPF NT renders on the CPU, on the composition thread (the managed counterpart of milcore, `Composition/`), into a
back buffer per window, and presents it to the platform surface (`IPlatformSurface`).

- **Dirty regions** (milcore's `CDirtyRegion2`, `Composition/DirtyRegions.cs`): the partition records the resources
  each frame's commands changed. A change reaches the visuals that draw with the resource: through the resources that
  resolved it while processing commands (a pen's brush, a visual's transform, clip, effect, content or children) and
  the visuals whose drawing looked it up (render data handles, animated values, media players), transitively, and
  through visual brushes up the tree. A damage pass records every visual's device bounds (clipped by its ancestors);
  for each changed visual, where it was in the last frame and where it is now are redrawn. Changes under an effect
  grow by what the effect reaches (a blur's radius, a shadow's offset; shader effects redraw the whole element).
  Rectangles whose union covers little more than they do are merged, then the cheapest pairs until at most six remain
  (a thin strip along a scroll bar does not turn a viewport and the bar into their bounding box); each is cleared and
  the whole tree is walked clipped to it (culling skips what is outside). SDM's rasterizer accumulates coverage in
  fixed point (SDM `2f6c71e2`), so a rectangle cut through a slanted or curved edge (rounded corners, ellipses, paths,
  rounded clips) draws the pixels of a whole redraw. (Before SDM `96a4d518`, its float covers rounded such rows one
  level differently, and rectangles were drawn from left of those shapes: `docs/sdm-issues/rasterizer-left-fold.md`.)
  Text WPF NT rasterizes from outlines itself (`GlyphRasterizer`, runs not drawn from the glyph cache) is still drawn
  again from further left when it crosses a rectangle's left side (`RenderSurface.EdgeNeeded`; `WPFNT_DIRTY_EDGES=0`
  turns this off). Rectangles that overlap are drawn as one when their union is no larger than both (every rectangle
  walks the whole tree). The rest of the back buffer is kept. A frame is drawn whole the first time, after a resize, when
  the root or clear color changes, when a frame was skipped (a hidden or minimized window), when the dirty area
  exceeds half of the window, counted as the rectangles are drawn (from further left) (drawing through a clip mask
  costs more per pixel than
  drawing unclipped, so a large partial frame is not cheaper than a whole one), and with `WPFNT_DIRTY_REGIONS=0`. When 64 or more
  rectangles changed, whether they cover more than half of the window is found out before merging them, whose time grows
  with the square of their number (`DirtyRegions.CoverMoreThanHalf`: a grid whose 600 cells all change). `RenderTargetBitmap` always renders whole.
  A target without content (a closed popup's, between its root's release and its deletion) shows its clear color
  once and draws nothing more. Hidden and minimized windows are not rendered (on Windows too since this change:
  `WM_SIZE` minimized and `Hide` stop rendering, showing or restoring resumes it with a whole frame).
- **What changed** (`DirtyRegions.FindDirty`): a visual whose offset or transform changed *moved*; one whose children
  changed is not redrawn itself (WPF removes and inserts all children when one changes: the new and old lists are
  compared, new children and those that left the longest run kept in order are dirty, removed ones are redrawn where
  they were); one that got new render data is compared with the last record by record (`RenderDataDiff`): records are
  equal when their bytes are, under equal pushes, and the handles they name are the same or name resources that draw
  the same (a glyph run, brush, pen, transform or geometry made again with equal values: controls make them anew on
  every `OnRender`). Only the records that differ redraw, where they were (their handles resolved as they were at the
  last render) and where they are. A board that draws all its cards in `OnRender` and moves one card redraws that
  card's old and new places and the cards that moved, not the board (`KanbanBoard` now draws each lane into a visual
  of its own, whose container moves when the board scrolls sideways: see Results). Hidden and collapsed elements (opacity 0) are
  skipped by the damage pass and by culling bounds.
- **Scrolling** (`DirtyRegions.ChooseScroll`, `RenderWalker.Damage.cs`): when visuals that only moved, by the same
  whole number of device pixels, lie under the same clipping ancestor whose clip is an axis-aligned rectangle (a
  `ScrollContentPresenter`, a `VirtualizingStackPanel`'s rows), the pixels inside the clip are shifted in the back buffer
  (a memmove) and a second pass collects what the shifted pixels do not show correctly: the strip the move uncovers,
  the clip's partly covered edge pixels, everything that changed (recycled rows, a hover highlight, the scroll bar:
  where it was except where shifted pixels land, where those pixels went, where it is), and everything that does not
  move with the content but draws differently across the viewport (an overlay or adorner above it, a gradient or image
  behind it: where it is among the shifted pixels and where its shifted pixels went). Content behind the viewport
  that fills it with one solid color (backgrounds, borders' interiors, as snapped; an outline of a pixel or more whose
  inner edge is at or outside the viewport's edge, such as a DataGrid's border) needs nothing; the edges are taken as
  drawing places them (rounded to 1/256 pixel from the whole pixel of the transform's origin, then snapped), so a
  background that ends a fraction of a pixel past a pixel boundary and snaps onto the viewport's edge fills it. A
  rectangle or straight line (no rounded corners, round joins or caps, dashes) whose exact device rectangle, as drawn,
  misses the viewport needs nothing either, although its conservative bounds (pen and antialiasing margins) reach a
  pixel or two into it (a header's bottom line, a scroll bar's track). The place where something that changed was
  needs no redraw inside the viewport: every pixel there is shifted or in the uncovered strip. Moved content that
  is not exact under a whole-pixel move (gradients, images, effects, 3D) redraws where it lands. The frame presents the
  redrawn rectangles and the rectangle the shifted pixels landed in. A move by a fraction of a pixel, an effect or
  opacity mask above the viewport, or a non-rectangular clip draws as before; the scroll is used only when it redraws
  less. Horizontal moves use scroll layers as vertical ones do (before SDM's fixed-point covers they redrew the rows of
  shapes crossing the viewport's left side and used no layer). To make shifted pixels equal a redraw, device polygons are flattened relative to the whole pixel at their
  transform's origin and rounded to 1/256 pixel (`RenderWalker.ToDevice`; exact in single precision, so a shape moved by
  whole pixels gives the same polygon moved), guideline snapping offsets are computed in double precision and rounded
  likewise, text is placed from its whole pixel with the fraction computed in double precision, and text drawn from
  outlines (not from the glyph cache) is rasterized relative to its mask's left pixel (`GlyphRasterizer`).
  `WPFNT_TRACE_SCROLL=1` prints each scroll's viewport, move and damage.
  - Item scrolling (`CanContentScroll`, a `VirtualizingStackPanel` or `StackPanel` scrolling by items, as a `DataGrid`,
    `ListBox` or `ListView` does by default): the panel stays and arranges each row container at its new place, so
    every row moved by itself, by the same whole rows. They are candidates of the same clipping ancestor and move: the
    viewport scrolls as with pixel scrolling, its layer holds the panel's children (recycled containers with new
    data are changed content, redrawn where they are or copied from the layer where it painted them). Rows whose
    heights are not whole device pixels (a fractional scale) move by fractions and are drawn without the shift.
    `ScrollLayerTests.ItemScrolling_ShiftsRowsAndCopiesFromTheLayer` (a DataGrid and a ListBox with recycling and
    standard virtualization, an ItemsControl with a StackPanel; wheel steps and a thumb drag) checks that every frame
    that moved the rows by whole pixels shifted them and that the steps copy from the layer.
  - Content released before the render that replaces it: a layout pass outside a render (a `VirtualizingStackPanel`'s
    `InitializeViewport`, which arranges a standard-virtualized DataGrid's rows again) closes new content
    (`UIElement.RenderClose`), which releases the old content and the resources only it used (the rows' shared window
    brush), and the new content goes out with the next render; the commit made when the last frame is presented can
    fall in between. Like milcore, the visual holds its content and the render data the resources its records named
    when it arrived (`RenderDataResource`'s bindings, read through `Channel.Reading`), so that frame draws the old
    content as it was. Before, it drew the rows without their background for a frame (verification mode found it on
    Linux CI, run 44928416044, when the frames were slow); `ScrollLayerTests.ContentReleasedByALayoutPass_IsDrawnUntilTheNewContentArrives`
    makes that commit itself.
- **Scroll layers** (`Composition/ScrollLayer.cs`, WinForms NT's `NTScrollLayer` adapted to the composition tree): a
  viewport that scrolled gets a layer, a bitmap of its scrolled content (the children of the visual whose children
  moved, inside the `ScrollContentPresenter`'s clip) covering the viewport and one viewport above and below it (left
  and right for a horizontal scroll); a quarter of a viewport for the mouse wheel of the remote and browser backends
  (they note it, `ScrollInput.NoteWheel`: a wheel step uncovers a few lines, and every session or tab pays for the
  layer), widened to a finger's when a finger then pans that viewport (`ScrollInput.NoteTouchPan`: the layer is
  replaced, `ScrollLayerRelease.Widened`). A scroll step still shifts the pixels that stay visible; the strip it uncovers is
  copied from the layer where the layer holds it, and only what the layer cannot hold is drawn: what is drawn over the
  content (adorners, overlays, the scroll bar, later siblings of the content's ancestors: where they are in the
  copied strip), what changed in the frame, and moved content that does not draw the same pixels when moved by whole
  pixels (gradients, images, effects: where they land in the strip). The layer is filled in two ways: each complete
  frame gives it what the viewport shows (the tiles nothing is drawn over), and while the composition thread is idle it
  paints bands (rows of 16-pixel tiles, nearest to the viewport first, on the side the content last moved towards
  first; about 2 ms each, sized from the measured cost, so a frame that comes meanwhile waits little) by drawing the
  whole tree clipped to the viewport with the scrolled children moved so that the band is in the viewport, stopping
  after them (nothing drawn over the content is in the layer), from further left when shapes with slanted edges cross
  the band's left side (as frames are). The
  content's position is tracked in whole device pixels, so a copy lands where a redraw would draw. The layer follows
  the viewport: when the viewport comes within half a margin of an end, the layer moves by whole tiles, keeping what it
  holds of its new extent.
  - What is behind the content (backgrounds) is drawn where it is, the content moved over it: the layer is exact for
    backgrounds that fill the viewport with one color (the case the pixel shift already requires); a background that
    does not (a gradient) is drawn again where it is in the copied strips. Decision: compose the layer with the
    background drawn in (not a transparent layer composited over a fresh background, which rounds antialiased edges
    differently from a whole redraw).
  - Changes: content that changed (render data that draws differently, a recycled row, a hover highlight, rows realized
    in the cache) makes the tiles where it was and where it is unpainted, also outside the viewport (the damage pass
    records the content's bounds unclipped by the viewport); a change behind the content inside the viewport, a child
    of the panel that does not scroll, a resize or move of the viewport make all of it unpainted or release it. A
    removed child unpaints where it was. Render data that draws the same as before (controls render again after
    layout) changes nothing, and neither does a guideline set equal to the last (`MilCmdVisualSetGuidelineCollection`).
  - Rows beyond the viewport: WPF realizes `VirtualizingPanel.CacheLength` before and after the viewport, at
    background priority after layout; its default unit is a page, but `ItemsControl` coerces it to an item for flat
    lists. WPF NT keeps a page (with scroll layers on, outside Win32), so a virtualizing list or `DataGrid` has a page
    of rows realized above and below the viewport for the layer to paint.
  - One layer per window (the last viewport that scrolled), released 10 s after its last scroll, when the viewport
    moves, resizes or disappears, and when changes are not tracked (a whole redraw). Memory: the layer is at most
    48 MB (`WPFNT_SCROLL_LAYER_MB`; the margins shrink to fit), plus a window-sized buffer the bands are drawn in while
    bands are painted (10.9 MB and 6.4 MB for the Northwind orders grid at 1600x1000; a full-screen list on a
    1080x2400 phone: about 3 x 10 MB). `WPFNT_SCROLL_LAYER=0` turns layers off (and the page cache default);
    `WPFNT_SCROLL_LAYER_CACHE=0` keeps WPF's item cache with layers on (measured: the wheel burst and the fling find
    fewer of their strips in the layer: recycled rows enter the viewport unpainted).
  - Exactness: frames that copy from the layer are partial frames, so `WPFNT_DIRTY_REGIONS_VERIFY=1` compares them with
    a whole redraw like every other.
- **Bitmap caches** (WPF's `UIElement.CacheMode = new BitmapCache { RenderAtScale, SnapsToDevicePixels }`, milcore's
  cached visual surfaces; `Composition/BitmapCaches.cs`, `RenderWalker.Cache.cs`): a visual with a bitmap cache renders
  its content and descendants (clipped by its clip) once into a bitmap of its local space scaled by `RenderAtScale`
  times its parent's device scale, and later frames composite that bitmap through its transform, opacity, effect and
  opacity mask (an opacity alone needs no layer: the bitmap is drawn with it). The bitmap's pixel grid is aligned with
  the device's where the visual is at rest (its offset in its parent, without its own transform): composited there it
  is a whole-pixel copy and draws the same pixels as drawing the visual directly; moved by a fraction of a pixel,
  scaled, rotated or projected it is sampled bilinearly (`CachePaint`; `SnapsToDevicePixels` rounds an unscaled copy to
  whole pixels). The damage pass treats the cache as a unit: a change of a visual inside it (render data, a resource it
  draws with, a child added, removed or moved) does not damage the window where that visual is, it marks the cache out
  of date and redraws the cached visual where it was and where it is (the cache is rendered again when it is drawn);
  a change of the cached visual's own offset, transform or opacity damages where it was and is and keeps the cache.
  Its content, clip and children changing, its scale changing, or a move of its rest position by a fraction of a pixel
  render it again; a hidden cached visual, one the damage pass did not reach and a frame whose changes are not tracked
  (a whole redraw) drop or invalidate caches. Scrolling treats a cached visual like one with an effect (redrawn where
  its shifted pixels land), and a scroll layer whose viewport is inside a cache is released (its bands could not be
  painted moved). Memory: the caches of a window are bounded to 64 MB (`WPFNT_BITMAP_CACHE_MB`), least recently used
  dropped first; a visual whose bitmap would exceed the budget or 8192 pixels a side is drawn directly; caches of
  visuals that lost their cache mode, were deleted or left the tree are dropped after each frame.
  A visual with a cache mode is drawn directly until a frame changes only its own transform, offset or opacity
  (`BitmapCacheStore.Promote`, before the damage pass; it is redrawn whole then anyway): a cache costs a render
  into the bitmap and a composite, which a visual that does not move, or an animation of one or two frames, never
  pays back; with a projection or a `RenderAtScale` other than 1 (which only a cache draws) it is cached at once.
  `WPFNT_BITMAP_CACHE=0` draws cached visuals directly (as before). Windows only: `RenderTargetBitmap` and visual brushes
  draw them directly. `WPFNT_TRACE_CACHE=1` prints each cache rendered; `RenderStatistics.BitmapCacheRenders`,
  `BitmapCacheComposites`, `BitmapCacheEvictions`, `BitmapCacheBytes`. Motion sets a bitmap cache on an element while
  it animates (docs/MODERN.md#motion), so a view's fade-in or a hover pulse composites instead of drawing the content.
  - Projections: a WPF NT projection transform (Motion's 3D flips) carries a 3x3 projective matrix; a cached visual
    with one is composited through the homography (per pixel, bilinear), its bounds those of the projected plane, its
    back face hidden unless asked for; without a cache it draws as its affine fallback.
  - Exactness: WPF renders cached content as a bitmap too (differently from drawing it), so the reference of
    `WPFNT_DIRTY_REGIONS_VERIFY=1` is a whole redraw that composites the same caches: partial frames stay equal to it.
    At rest a cached visual draws the same pixels as without a cache (`BitmapCacheTests`).
- **Exactness**: a partial frame is pixel-identical to a whole redraw. `WPFNT_DIRTY_REGIONS_VERIFY=1` renders every
  partial frame a second time whole, compares every byte, reports differences on stderr and presents the whole redraw
  instead (`RendererPerformanceTests` turns it on; see below for the runs over all tests and the Northwind views).
- **Partial presentation**: `IPlatformSurface.Present(pixels, width, height, stride, dirty)` gets the dirty
  rectangles (empty: the whole frame). The Windows backend copies only them into its DIB section and `BitBlt`s only
  them (popups: `UpdateLayeredWindowIndirect` with the dirty rectangle); X11 copies and `XShmPutImage`s (or
  `XPutImage`s) the rectangles; SDL blits them and calls `SDL_UpdateWindowSurfaceRects`; the headless surface copies
  them into its frame. Surfaces accumulate the rectangles of frames presented before their thread showed them
  (`FrameDamage`); other surfaces (Android, iOS) present whole frames.
- **Culling**: subtrees whose conservative bounds (cached per render data and content epoch) miss the surface and
  its clip are not walked: a long list or document costs what is on screen.
- **Measured lines** (`TextBlockCache`): a `TextBlock` draws the lines it formatted to measure itself (WPF formats every
  line twice), kept from the measure pass to the next drawing. Only for plain text, left-aligned, read from left to right
  and not trimmed, whose lines do not depend on the final width, and for the first 64 lines of a text.
- **Glyph cache** (`Rendering/GlyphCache.cs`, milcore's `CGlyphCache`): the hinted grayscale coverage of each glyph,
  keyed by face, glyph, size, scale, simulations, hinting mode and the glyph's position within its pixel (16 steps).
  Bounded (16 MB by default, least recently used dropped first, `WPFNT_GLYPH_CACHE_MB`), thread-safe (the composition
  thread and `RenderTargetBitmap` on UI threads share it). `WPFNT_GLYPH_CACHE=0` rasterizes each run's outlines at
  once, as before the cache. Cached text is deterministic (every frame, partial or whole, draws it the same), but it
  is not bit-identical to the uncached path: glyphs whose ink overlaps add their coverage instead of uniting it, and
  positions are quantized to 1/16 pixel. In the Northwind snapshots 0.16% of the pixels differ, by at most 86 of 255
  (single antialiasing pixels where letters touch); the fidelity score is unchanged (99.84).
- **Shaped text** (`TextAnalyzer.ShapedCache`): the glyphs, clusters and positions in font units of the texts a thread
  shaped last, by font, features and text. A line is formatted to measure it and again to draw it, and a line cut at a
  break is shaped again. Bounded (two halves of 64 K characters, about 4 MB when full). Texts under 32 characters are
  not kept: thousands of small results that live for a few frames made a grid of 600 changing cells slower than shaping
  them again does, with stalls of 110 ms at garbage collections on a machine where .NET lets 250 MB gather first.
- **Simple primitives** (`Rendering/RenderSurface.cs`, `WPFNT_RENDER_FAST_PATHS=0` turns them off for comparisons):
  what the general paths would draw, with less work. A polygon that is one axis-aligned rectangle with its sides on
  whole pixels (a snapped background, border side, grid line, selection) is filled as runs (SDM's
  `Compositor.FillAxisRectangle`: no edges built, sorted and swept); the outline a pen strokes around such a
  rectangle (an outer and an inner rectangle wound against each other) as its four strips. A clip that is such a
  rectangle (a `ScrollViewer`'s, a dirty rectangle, a band) is a region, without a coverage mask (before, every clip
  allocated a mask of its size, rasterized it, and every span drawn through it was multiplied by it: 255 inside, 0
  outside); a glyph run's mask is still computed a pixel beyond it, as far as a mask's bounds reached. A solid brush
  is drawn as a color (opaque runs filled, translucent ones blended by SDM's vectorized color paths) instead of a
  paint whose spans are fetched and blended; text in a solid color through a rectangular clip is blended by SDM's
  vectorized mask blend. The glyph cache's coverage is added to a run's a vector at a time. The resources a visual
  looks up while drawing are recorded as its users without a lock (a concurrent set; the last user is remembered:
  before, a lock and a set insertion per handle drawn were 15-27% of a frame), and geometries cache their figures
  in one immutable object read without a lock. Every Northwind snapshot (24 views and dialogs, at 1.0 with Inter and at 1.5
  with TrueType fallback fonts) is byte for byte the same as before.
- **Bands on several threads** (`WindowRenderTargetResource.RenderBands`; `WPFNT_RENDER_THREADS`, default the
  processors up to 8, `1` draws on the composition thread alone): a whole frame (the first, after a resize, a view
  drawn whole) is cut into horizontal bands, one per thread (at least 64 rows and 64,000 pixels each), drawn in
  parallel by the composition thread and the thread pool; a large dirty rectangle (a strip a scroll uncovers, a view
  fading in) likewise, each band drawn from further left where its own rows need it. Each band walks the tree
  clipped to its rows, as a dirty rectangle the window's width is drawn: the rasterizers draw rows independently, so
  the pixels are those of one walk (`WPFNT_DIRTY_REGIONS_VERIFY=1` also compares every banded whole frame with one
  walk). The culling bounds are computed once before (`RenderWalker.PrecomputeBounds`) and the bands only read them;
  bitmap caches are rendered and composited one band at a time (their store is shared); resources that realize
  something lazily (image textures, video frames, combined geometries, snapping frames) do it once under a lock or
  publish an immutable object. Effects and layers are computed whole in each band that shows part of them (as for
  dirty rectangles).
- **Presentation on Windows**: a top-level window's frame is copied into its DIB section and blitted by the
  composition thread itself (GDI draws into another thread's window), no longer by a message posted to the window's
  thread, which waited while that thread laid out the next input or sat in a live resize. Popups (layered windows)
  are still updated on their thread. `WPFNT_WINDOWS_PRESENT_ON_UI=1` restores the posted presentation.
- **Live resize on Windows** (`WindowsWindow.OnSize`, `PlatformWindowTarget.RenderNow`): while the user drags a
  border, Windows' modal sizing loop sends a `WM_SIZE` per pointer move and shows the window at its new size when the
  message returns. Each `WM_SIZE` in the loop (between `WM_ENTERSIZEMOVE` and `WM_EXITSIZEMOVE`) lays out, renders and
  waits until the composition thread presented the frame of that size (`MediaContext.Resize` and `CompleteRender`, as
  `HwndTarget` renders in `WM_SIZE`): one layout and one frame per step, never the last frame stretched or next to an
  unpainted strip; what a frame does not cover (a `WM_PAINT` before it) is filled with its bottom right pixel's color
  (the window's background, mostly) instead of the system's window color. A step is synchronous only while it fits
  a frame's time (`LiveResizePacer`, 16 ms): the cost of the last synchronous step per pixel, times the window's pixels
  now, predicts it. A window too large for that (Northwind at 1920x1080 and more: a whole layout and frame per pointer
  move blocked the sizing loop, and the border fell far behind the pointer) leaves its steps to the render the resize
  posted, which the sizing loop runs before the next move without waiting for the frame; when the drag ends on a size
  so left, that size is rendered at once (`WM_EXITSIZEMOVE`). The cost carries over to the next drag, decaying by a
  tenth per drag so that one slow measurement does not keep a window asynchronous for good.
  `WPFNT_WINDOWS_ASYNC_RESIZE=1` renders every step asynchronously. Pixels of the last frame are not reused on a
  resize (the frame is drawn whole, in bands): the window's background and most of the Northwind layout change with
  the width. The back buffer (`WindowRenderTargetResource.BackBuffer`), the Windows DIB section and the headless
  surface are kept while they hold the new size and are not more than twice too large (grown with an eighth more
  room): a new 8 MB buffer per resize frame at 1920x1080 is gone.
- **Pacing** (interlocked presentation, milcore's `SetVBlankSyncMode`): the UI thread commits a frame and waits for
  its `Presented` notification before it renders the next, so it never queues frames faster than the composition
  thread draws them. Input is processed as it arrives (on Windows, the system coalesces `WM_MOUSEMOVE`); each frame
  shows the latest state. The engine does not know when the display refreshes, and WPF then waits 10 ms after every
  presented frame before the next one. WPF NT waits what is left of a 60th of a second since the last frame started, at
  least 1 ms and at most those 10 ms (`MediaContext.NextFrameDelay`): short frames keep their pace, a frame that is late
  already is not made later, and input and background work still get their turn between late frames. A sweep
  of 60 pointer moves at 250 Hz over the Northwind sidebar produces about 20 frames.
- **One frame per input**: after layout WPF re-evaluates what is under the pointer at input priority, after the frame
  is rendered, so a wheel step under a still pointer took two frames (the scrolled list, then the hover highlight of
  the row now under the pointer). WPF NT runs that re-evaluation once in the render pass, after layout and before the
  frame is rendered (`MediaContext`, `InputManager.SynchronizeHitTestNow`): the hover change is in the same frame. Once
  per frame, so an element that hides itself on hover cannot loop. `WPFNT_HOVER_IN_FRAME=0` turns it off.
- **Flings** (touch, `ScrollViewer.PanningMode`): WPF's inertia advanced from a 15 ms `DispatcherTimer`, not tied to
  the frames; outside Win32 it advances once per frame from `CompositionTarget.Rendering` with the frame's time
  (`ManipulationLogic`), so every frame shows where the motion is at that frame, and the frames copy from the scroll
  layer. The frames are WPF's, paced by interlocked presentation; how they follow the display on Android and iOS is
  not measured yet.

## Blurs and shadows

Gaussian blurs of a radius of 6 device pixels or more (`BlurEffect`, `DropShadowEffect`) use SDM's blur (`Rendering/Acceleration.cs`),
and the bands of a frame share the finished layer (`Rendering/SharedDrawings.cs`): the first band that needs it draws it. Before,
each band blurred the whole layer again with a slower blur, which smaller radii and `KernelType.Box` still use. Against that
blur the mean difference is about one level of 255 or less, the largest 8 levels.

Median time of a frame, 1920x1080, headless, 4 cores, no GPU:

| Element | Before | Now |
|---|---|---|
| 1600x900, `BlurEffect`, radius 30 | 692 to 705 ms | 13 to 22 ms |
| 1600x900, `DropShadowEffect`, radius 30 | 727 ms | 12 to 21 ms |
| 300x200, `DropShadowEffect`, radius 12 | 14 to 17 ms | 1.5 to 1.6 ms |
| 80x30, `DropShadowEffect`, radius 8 | 1.3 to 1.4 ms | 0.8 to 1.0 ms |

## GPU package

SDM's optional package `IceTeaGroup.SystemDrawing-NT.Gpu` (Windows with Direct3D 12, Linux with Vulkan) can do a few large
operations of a frame on the GPU. WPF NT does not reference it; an application adds the package and turns it on before its
first window:

```csharp
System.Drawing.GpuAcceleration.Mode = System.Drawing.GpuMode.Auto;
```

The package measures the computer and uses the GPU only where it expects it to be faster
([its README](https://github.com/iceteagroup/System.Drawing.Managed/tree/main/Gpu)). It takes these over
(`Rendering/Acceleration.cs`), from 65,536 pixels on:

| Operation | Goes to the package | Stays with WPF NT's renderer |
|---|---|---|
| `BlurEffect` | Gaussian, a radius of 6 device pixels or more | smaller radii, `KernelType.Box` |
| `DropShadowEffect` | the blur, a `BlurRadius` of 6 device pixels or more | the color, the offset and the blending |
| Images, image brushes, video | rotated or skewed | upright images, tiled brushes, `NearestNeighbor`, the area averaging of `HighQuality` reductions |

Everything else (text, shapes, gradients, layout of the frame) is drawn on the CPU as without it, unless the window is
[shown from the GPU](#windows-shown-from-the-gpu).

- While the package is on, these operations use SDM's algorithms on the CPU too, so a frame looks the same wherever it was
  drawn (`GpuPackageTests`). While it is off, blurs and shadows use SDM's blur as well, and rotated images are drawn by
  WPF NT's renderer.
- The bands of a frame share the sampled images as they share the layers of blurs and shadows
  (`Rendering/SharedDrawings.cs`): the GPU does one operation at a time, and bands that each did the same one would wait for
  the slowest one on the CPU.
- While the package is on, a rotated image keeps a second copy of its pixels in memory while its texture lives.

### Windows shown from the GPU

While SDM keeps a window's picture on the GPU (`GpuMode.Full`, or `Auto` where it finds the GPU faster), the frame is drawn
there and shown from there, without a copy to memory: text, shapes, gradients, images, tiled brushes, layers, opacity masks,
effects and bitmap caches.

- `RenderSurface.Open` asks SDM for each frame whether the redrawn area goes to the GPU; a small one (a caret) stays where
  the picture is. Such a frame is one walk (no bands) and has no scroll layer: a scroll moves the pixels on the GPU.
- The composition thread shows the frame: `IPlatformGpuSurface.Present(Bitmap)`, which the Windows, macOS, X11 and Wayland
  backends implement with SDM's `WindowPresenter`. Popups on Windows and macOS, windows with an opacity or a glass frame on
  Windows, and transparent windows on macOS get their pixels in memory.
- Anything that reads the pixels (a screenshot, `WPFNT_DUMP_FRAMES`) brings them back to memory first. If the driver fails,
  the frame is drawn again in memory and the CPU goes on.
- With the package off, everything is as without it.

## Startup

**Windows, run 44780631451 (ababbed, windows-latest, native backend, Release).** The "Startup, Release, Windows" block
(three alternating starts each): first frame **1.61-1.65 s** with the startup work, 1.86-1.96 s without it (the font
index built off the UI thread in 39-105 ms, the font collection ready when the first text asks, 1.6-3.6 ms). The very
first start on a fresh runner (cold disk cache, no startup profile yet) took 4.3 s: the system font index took 2.8 s
(reading `C:\Windows\Fonts` cold) and the first text waited 1.5 s for it, the layout 2.4 s. The font index is now kept
between runs (Installed fonts, below): only the first start after installing WPF NT or a font reads the font files.
**Font index cache on Windows, run 44844011296 (61e09fd, windows-latest, native backend, Release).** The "First starts"
block: the first start on the fresh runner built the index from the font files in **2,226 ms** (writing the cache 7.5 ms)
and showed its first frame at 4.42 s; the second start read the cache in **4.3 ms** (index 10.1 ms) and showed its first
frame at 3.20 s. Later starts with the cache: index 20 ms (read 3.4 ms), first frame 2.79 s; the measured Northwind
runs: index 35-45 ms (Release), 161 ms (Debug).


From the process start to the first frame of the first window, an application runs: the runtime and its `Main` until
`Application` is created; its resources (`App.xaml`, the theme dictionaries it merges); the first window's
construction (its XAML, the view models and data it binds); the window's first layout (styles and templates applied,
text formatted and shaped); the first render pass on the UI thread (`OnRender`, render data committed); and the
composition thread drawing and presenting the whole first frame. `WPFNT_TRACE_STARTUP=1` prints these steps
(`runtime`, `window`, `layout`, `render`, `first_frame`; applications add their own, the Northwind Dashboard
`app_resources` and `main_window`) and the work timed inside them (`WpfNt.Platform.Diagnostics.StartupTrace`):

```
[startup] summary (ms from the process start; step = since the previous mark):
[startup]   runtime                         108.7    108.7
[startup]   app_resources                   337.8    229.1
[startup]   main_window                     827.9    490.0
[startup]   window                          832.1      4.3
[startup]   layout                         1461.5    629.3
[startup]   render                         1689.3    227.8
[startup]   first_frame                    1883.3    194.0
[startup]   (inside) platform_init           30.4
[startup]   (inside) system_font_index       87.1
[startup]   (inside) classification_tables    174.6
[startup]   (inside) theme_dictionaries      60.0
[startup]   (inside) system_font_collection      1.7
[startup]   (inside) first_frame_render     178.9
...
```

(One fast run of the Northwind Dashboard, headless, Release, abridged; `(inside)` work can run on other threads: the
classification tables and the font index are built on the thread pool. The summary ends with the GC pauses until the
first frame, `gc_pause`, and the number of collections.)

What WPF NT does so that this is short (`MS.Internal.WpfNt.StartupWarmup`, started by the `Application`
constructor, or by the first window of an application without one; none of it changes what is computed):

- **Startup JIT profile.** WPF NT's assemblies are compiled by the JIT as they run (no ReadyToRun in the package,
  see Results). .NET's multicore JIT (`System.Runtime.ProfileOptimization`) records the methods compiled during a
  start in a file and, on the next start, compiles them on a background thread before the UI thread calls them. The
  file is per application folder, in the user's cache folder (`~/.cache/wpf-nt/startup` or `$XDG_CACHE_HOME`,
  `%LOCALAPPDATA%\WpfNt\Startup`, `~/Library/Caches/WpfNt/Startup`; about 170 KB for the Northwind Dashboard); the
  runtime ignores what it recorded for an assembly that changed since. `WPFNT_STARTUP_PROFILE=0` or the AppContext
  switch `WpfNt.DisableStartupProfile` turns it off (an application that calls `ProfileOptimization` itself should),
  `WPFNT_STARTUP_PROFILE=<folder>` keeps the files elsewhere. Not with NativeAOT (nothing is compiled at run time)
  nor on Android and iOS. The first start of an application (no profile yet) is as before.
- **Unicode classification tables** (`ClassificationTables`, the character classes WPF's text formatting reads: upstream
  a table generated into PresentationNative): built for all 1.1 million code points when the first text is formatted,
  on the UI thread, in 380 ms (a dictionary keyed by a struct with default equality, which boxes). Now a plane per
  thread pool work item with 8-byte keys, the same tables (classes numbered in code point order as before), 30-60 ms of
  CPU, started on the thread pool when the application starts: done long before the first text.
- **Installed fonts.** The index of the system's fonts (SDM's `SystemFonts.Index`, every font file's names and style:
  45 ms for 421 files here, more with the hundreds of fonts of a Windows installation, 2.8 s on a fresh Windows runner
  reading `C:\Windows\Fonts` from a cold disk) is built on the thread pool at startup instead of when the first text
  needs the system font collection; the first text waits 1-7 ms for the collection (`system_font_collection`), the
  index being ready.
- **Font index cache** (`MS.Internal.WpfNt.Text.FontIndexCache`). The index is kept in a file in the user's cache
  folder (`$XDG_CACHE_HOME/wpfnt` or `~/.cache/wpfnt`, `~/Library/Caches/wpfnt`, `%LOCALAPPDATA%\WpfNt\Cache`, the
  application's cache folder on Android and iOS; `font-index-<key>.bin`, one per WPF NT version, SDM build and format
  version). The file lists every font file with its size and last write time and the faces read from it (names,
  style, PANOSE; strings stored once), behind a checksum. A start lists the font folders as SDM does (same files, same
  order; one directory listing per folder gives the sizes and times), takes the faces of unchanged files from the
  file and reads only new and changed ones (several at a time); when something changed the file is written again
  (a temporary file renamed over it: readers and concurrent writers see a whole file, the last writer wins). A
  missing, damaged or other-version file, or a folder that cannot be written, means the index is built as without the
  cache. System.Drawing's installed fonts (SDM's `InstalledFontCollection`) share the same index. Not kept: a face's
  whole name table (`FontFaceInfo.Names`), which nothing reads from the index. `WPFNT_FONT_CACHE=0` (or the AppContext
  switch `WpfNt.DisableFontCache`) turns it off, `WPFNT_FONT_CACHE=<folder>` keeps the file elsewhere;
  `WPFNT_TRACE_STARTUP=1` shows `font_index_cache_read` and `font_index_cache_write`.
  Measured here (Linux, 143 font files, 145 faces, the files in the OS disk cache, so reading them is not slow to begin
  with; a 27 KB cache file): after the JIT (`FontIndexCacheTests.Timing_InstalledFonts`), SDM's index 7.4 ms, the
  first run (no cache, writing it) 10.4 ms, with a valid cache 1.9-2.4 ms, with one font added 7.2 ms. At startup
  (the Northwind Dashboard headless, Release, 7 alternating series on a busy 4-core machine, load 5-10, so the
  numbers spread): `system_font_index` 37-112 ms with a valid cache (median 67; reading the file 3.6-37 ms), 79-185
  ms without the cache (`WPFNT_FONT_CACHE=0`, median 113), 84-195 ms for the run that writes it (median 169). The
  rest of a warm start's index time is finding the folders (on Linux, parsing fontconfig's files) and compiling the
  code. Where the font files are not in the disk cache (the 2.8 s above) the gain is larger; not measured yet.
- **Configuration file.** WPF reads its compatibility preferences from `ConfigurationManager.AppSettings` when its
  first types are initialized; setting up the configuration system to find out that there are none took 90-125 ms.
  Without the application's `.config` file and the runtime's `machine.config` (`WpfNt.Platform.ApplicationConfiguration`)
  WPF NT uses an empty collection, which is what `AppSettings` returns then.
- The rest is the application's (XAML, data, layout of its first view) and the drawing of the first frame. The
  Northwind Dashboard loads its data (a JSON resource, about 120 ms) on the thread pool at the start of `Main`, while
  WPF loads its theme and window.

Not done, measured: the composition thread's drawing of the first frame (400-550 ms for the dashboard's 1600x1000
frame headless) runs the JIT's first, unoptimized code of the rasterizers (SDM's and WPF NT's glyph rasterizer);
compiling loops optimized at once (`DOTNET_TC_QuickJitForLoops=0`) halves it but makes everything else compile slower
(the first frame comes 0.5 s later), and `MethodImplOptions.AggressiveOptimization` on WPF NT's glyph rasterizer did not
measurably change it (SDM's polygon rasterizer and the glyph outlines are as large a part). ReadyToRun images of
WPF NT's assemblies would remove it (Results, below). A warm-up of the rasterizers on the composition thread before the
first frame does not help either: the JIT replaces first code by optimized code only after a quiet period without new
methods to compile, which does not come during startup.

## Data binding

WPF NT's binding engine was Microsoft's until this change, with its costs: on one Windows runner (run 53221887452)
both allocated the same bytes per binding and took the same time within the noise of most scenarios. The slow cases of
Microsoft's [article](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/optimizing-performance-data-binding)
are not slow any more: 1,000 TextBlocks bound to one object of 1,000 properties took 7 ms (950 ms in the article), to
1,000 objects 16 ms (115 ms), before the change. Profiles of the engine (Linux `perf`, Release) showed where the time
went instead, and what it did not go to:

- **Removing a listener searched and shifted an array.** Elements that share a source (a data context inherited by a
  window's content) left it in time that grew with the square of their number. Listeners and dependents are now in a
  `WeakSlotList`, which finds them by hash once there are more than 32.
- **Every notification looked up its source in one table per thread**: two or three reads from main memory once there are
  thousands of sources, 40% of an update. Each source's handler now knows its listeners.
- **About a dozen weak references, a closure, a delegate and several boxed keys per binding.** A binding shares its weak
  references with its worker and the lists it is in, listens as an `IWeakEventListener`, and the tables have struct keys.
- **Each lock of the listener table, free or not, replaced the synchronization context** and allocated. A free lock is now
  just taken.
- **Every new listener asked for a pass over the whole table** when the dispatcher was idle next. The pass now waits for
  a garbage collection, before which it can find nothing.
- Not worth changing: **reflection** (.NET's `PropertyInfo.GetValue` is under 3% of an update, so compiled accessors would
  gain nothing measurable, and would need a second path for ahead-of-time compilation); **parsing paths** (under 3% of
  creating a binding; the bindings a template makes share the parsed path already); **batching** (an application can read
  the target right after it sets the source, so an update can't be put off without being noticed; a `MultiBinding` is
  deferred, as in WPF); **layout** (updates invalidate it, and it runs once, after all of them).

Nothing here depends on the platform or generates code, so it holds for ahead-of-time compilation and WebAssembly (not
measured there).

Microseconds and allocated bytes per binding, before and after (x64 Linux container, 4 cores at 2.1 GHz, .NET 10.0.14;
the better of two rounds of 15 repetitions):

| 10,000 bindings | before | after | | before | after |
|---|---|---|---|---|---|
| create, to a notifying object | 2.50 | 1.72 | | 2,112 B | 1,496 B |
| create, path of three levels | 5.21 | 3.57 | | 4,200 B | 2,400 B |
| detach | 0.95 | 0.58 | | 464 B | 80 B |
| update a property | 0.68 | 0.39 | | 136 B | 72 B |
| update, with conversion | 0.82 | 0.44 | | 192 B | 128 B |
| update the last of three levels | 0.90 | 0.54 | | 136 B | 72 B |
| update the first of three levels | 5.76 | 2.89 | | 2,376 B | 664 B |
| update one object that all bind to | 0.34 | 0.29 | | 48 B | 48 B |
| write back to the source | 0.86 | 0.50 | | 136 B | 72 B |
| replace a shared data context | 29.3 | 1.43 | | 685 B | 197 B |

With 100,000 bindings (`--bindings`, other sources and elements, not comparable with the table above): an update 0.88 to
0.52, creating a nested binding 20.5 to 7.5, and replacing the data context more than 1,300 (stopped after 130 s; 485 on
the Windows runner) to 2.4. Creating bindings to converted and to dependency properties did not get faster there
(4.7 and 4.5 to 5.7 and 5.6, two repetitions).

### The short way for simple bindings

After these changes a third of an update went into `InvalidateProperty`, which asks every possible origin of a value
again, and an eighth into the look for data errors, though most bindings have neither a competing value nor errors.

- `DependencyObject.InvalidateExpressionValue` stores the binding's value directly when the binding is the local value
  and nothing is on top of it: no animation, coercion, `SetCurrentValue` or deferred value, and a property that holds a
  string or a value type (others can hold a `Freezable`, which a storyboard may have replaced by a clone). Validation
  callbacks and change notifications happen as before, in the same order. Everything else takes the old way.
- A source and a value without `INotifyDataErrorInfo`, and a binding without validation rules, skip the look for errors
  unless there is one to remove.

Microseconds per binding (same machine; the better of two rounds), with Avalonia's compiled bindings beside it:

| | 1,000 before | after | Avalonia | 10,000 before | after | Avalonia |
|---|---|---|---|---|---|---|
| update a string | 0.37 | 0.25 | 0.20 | 0.38 | 0.33 | 0.40 |
| update a number | 0.41 | 0.27 | 0.25 | 0.41 | 0.33 | 0.42 |
| update, with conversion | 0.42 | 0.31 | 0.25 | 0.44 | 0.36 | 0.42 |
| update the last of three levels | 0.48 | 0.32 | 0.33 | 0.56 | 0.46 | 0.51 |
| update one object that all bind to | 0.30 | 0.21 | 0.15 | 0.27 | 0.24 | 0.31 |

Allocations, creating and detaching did not change. The engine before and after made the same calls with the same values
in 3,692 random scenarios (bindings of all kinds and modes with converters, validation, styles, triggers, coercion and
changes from within callbacks).

Measure with `WpfNt.Perf --bindings [--counts 1000,10000,100000] [--repetitions n] [--out folder] [--label name]
[scenario...]` (tests/WPF-NT/Perf/Runner; `Reference` is the same for Microsoft's WPF, on Windows). It reports time,
processor time, allocated and kept bytes and collections; only the `window-update` scenarios include layout, which
they report apart. Their layout time varies with where a garbage collection falls: with `DOTNET_GCgen0size=40000000`
the layout of 10,000 TextBlocks takes the same 133 ms before and after. `BindingEngineTests` holds the engine to what an
application can observe: the calls it makes, their order, and what it keeps alive, as recorded from the engine before.

## Measuring

- `NorthwindDashboard --perf <file>` (any platform; `WPFNT_PLATFORM=Headless` for the headless one) writes
  `name=value` lines: the first frame, every view switch (first time and again; with `switch_*_layout_ms`, the UI
  thread's part until layout is done, and `switch_*_render_ms`, the composition thread's), and interactions injected through
  the window's input path in device pixels: `hover_sidebar` (the pointer moves between the navigation buttons),
  `hover_burst` (60 moves at 250 Hz), `datagrid_select` (clicks on rows of the orders grid), `datagrid_scroll`
  (wheel notches over it), `kanban_drag` (a card of the fulfillment board dragged across the next lane and back, a
  pointer move per step). For each: `latency_ms` (median input-to-first-presented-frame), `latency_max_ms`,
  `main_latency_ms` and `main_latency_max_ms` (to the first frame of the main window: a step that changes nothing
  there, whose first frame is a tooltip shown a second later, is left out and counted in `steps_without_main_frame`;
  with `WPFNT_TRACE_RENDER` or `WPFNT_TRACE_SCROLL` each step's latencies are printed as `[perf] <name> step <i>`),
  `frames`, `full_frames`, `frame_render_ms` (composition thread per frame: damage pass, drawing), `frame_present_ms`,
  `render_alloc_kb` (what the composition thread allocated per frame), `gen0_collections`, `redrawn_percent`,
  `layer_frames` (frames that copied from a scroll layer), why frames were drawn whole (`full_untracked`,
  `full_resized`, `full_large`) and `frame_area_kpx` (the average size of the windows presented: a small window drawn
  whole every frame, such as a popup, lowers it). Two bursts follow the wheel steps: `datagrid_wheel_burst` (30 wheel
  notches 16 ms apart, down then up, input handled as it comes) and `datagrid_fling` (a touch flick of the grid with
  panning on, lifted while moving; the inertia runs on), each after a pause of 500 ms: `frames`, `duration_ms` (first
  input to last frame), `latency_ms` (median input to first frame after it), `frame_render_ms`, `redrawn_percent`,
  `layer_frames`, `layer_percent` (the share of the pixels redrawn or copied that came from the layer), `layer_bands`
  and `layer_band_ms` (bands painted at idle meanwhile, and their time). On the native Windows backend the system
  cursor is moved with the injected pointer (`SetCursorPos`).
- Where the frames come from (every interaction and burst, from `RenderStatistics.FramesSince`, a log of the last
  4096 frames): `main_frames` (the largest window's), `main_frames_per_step` (per input step), `other_window_frames`
  (popups, tooltips, a closed popup's target), `windows`, `main_full_frames`; the other reasons for whole frames,
  `full_first` (a window's first frame: a popup each time it opens), `full_skipped` (after a frame not rendered: a
  hidden or minimized window), `full_requested` (a render request for everything) and `full_no_root` (a target without
  content); `scroll_candidates` (frames in which a viewport's content moved by whole pixels) against `scrolled_frames`
  (frames that shifted pixels: the others were drawn without the shift because it would not redraw less, or whole);
  `layer_unpainted` (a scroll layer forgot everything: something behind the content changed) and
  `layer_released_<reason>` (`changes_not_tracked`, `bitmap_cache`, `viewport_changed`, `expired`,
  `window_not_rendered`); `cache_renders` and `cache_composites` (bitmap caches); `window_resized`, `window_exposed`,
  `window_shown`, `window_hidden` (what the platform reported). The first lines give the window as shown
  (`window_width_px`, `window_height_px`, `window_scale`, `window_profile`: a screen smaller than `--size` makes the
  window smaller, and its width chooses the dashboard's layout). `--scale S` (headless; the
  `WPFNT_HEADLESS_SCALE` environment variable, `HeadlessWindowing.Scale`) gives the headless windows S device pixels per
  logical unit, as a high-DPI screen does: `--size` stays logical, so the default 1600x1000 at 2.0 is a window of
  3200x2000 pixels (Windows at 200%).
- Whole frames and resizing (`NorthwindDashboard --perf`, before the interactions; `WPFNT_PERF_ONLY=whole` measures only
  these): for each view the window is narrowed by one logical unit and widened back five times, and each step's whole
  frame is timed: `whole_<view>_render_ms` (the composition thread's time for the frame, median), `whole_<view>_step_ms`
  (from the resize to the frame presented, layout included), `whole_render_ms` and `whole_step_ms` (the views'
  average). Then `resize_*` (through the same measurements as the interactions): a resize drag of 20 steps of 24
  logical units, narrower and back (`resize_latency_ms`: from the size change to its first frame). On the native
  Windows backend also `resize_live_*`: the same drag inside Windows' sizing loop (`WM_ENTERSIZEMOVE`, as a border
  drag), where every step presents its frame before the size change returns. The steps start from the size the window
  has (`ActualWidth`/`ActualHeight`), not from `Width`/`Height` as asked: Windows limits a window to its screen (on the
  runner's 1024x768 screen 1600x1000 becomes a 1028x749 client area), and a step from an asked 1600 to 1599 does not
  change the window at all. A step whose first frame does not come within 3 s is given up and counted
  (`whole_missed_steps`, `resize_missed_steps`, `resize_live_missed_steps`; `<interaction>_missed_steps` for every
  interaction, which wait up to 10 s) and left out of `settle_ms`.
- `WpfNt.Perf` (`tests/WPF-NT/Perf/Runner`): the scenes of `tests/WPF-NT/Perf/Shared` (text, DataGrid and items
  scrolling, animation, hover, typing) in a window, startup of applications to their first frame, and
  `--northwind <NorthwindDashboard.dll>` (at 1600x1000 and at 1028x749, the Tablet profile the Windows runner's
  1024x768 screen gives: `northwind` and `northwind-1028x749`; `--size` for one size; `--scale S` for headless windows
  at a high DPI, scenarios named `-x<S>`); results in `artifacts/perf` (`results.json`, `report.md`). `WpfNt.Perf.Reference`
  runs the same scenes on Microsoft's WPF (Windows, by hand).
- `wpfnt-windows.yml` with `perf_only`: the Northwind measurements on windows-latest with the native Windows backend
  and headless, Release and Debug, dirty regions and glyph cache on and off, headless at 1028x749 too (Release,
  `HeadlessTablet`: the window the native backend gets on the runner's screen), headless at 1600x1000 at scale 2.0
  (Release, `HeadlessHiDpi`: 3200x2000 pixels), and one traced Release run per
  platform (`Release-{Windows,Headless,HeadlessTablet,HeadlessHiDpi}-trace.err`: `WPFNT_TRACE_RENDER=1` and `WPFNT_TRACE_SCROLL=1`); results in the run
  summary and the `windows-perf` artifact.
- `WPFNT_TRACE_STARTUP=1` prints the steps from the process start to the first frame as they end and a summary at
  the first frame (`WpfNt.Platform.Diagnostics.StartupTrace`, see [Startup](#startup)); `NorthwindDashboard --perf`
  writes them as `startup_<step>_ms` (the step's time), `startup_<step>_at_ms` (when it ended),
  `startup_work_<name>_ms` (work timed inside the steps) and `startup_gc_collections`. Applications add steps of their
  own with `StartupTrace.Mark`.
- **Where traces go** (`WpfNt.Platform.Diagnostics.TraceOutput`): every trace below (`WPFNT_TRACE_RENDER`,
  `WPFNT_TRACE_STARTUP`, `WPFNT_TRACE_SCROLL`, `WPFNT_TRACE_CACHE`, `WPFNT_TRACE_INPUT`, ...) is written to standard
  error and, with `WPFNT_TRACE_FILE=<path>`, appended to that file, flushed line by line. A switch is on when its
  variable is set to anything but empty, `0`, `false` or `off` (spaces around the value do not count: cmd's
  `set WPFNT_TRACE_RENDER=1 && app` sets `1 `). A Windows GUI application (`WinExe`, as the Northwind Dashboard) started
  without a console and without a redirection has no standard error: without `WPFNT_TRACE_FILE` its traces go to
  `%TEMP%\wpfnt-trace-<process id>.txt`. To capture a trace on Windows, from cmd:

  ```bat
  set WPFNT_TRACE_RENDER=1
  set WPFNT_TRACE_STARTUP=1
  set WPFNT_TRACE_FILE=%CD%\trace.txt
  dotnet NorthwindDashboard.dll
  ```

  (or `NorthwindDashboard.exe`, or F5 in Visual Studio with the variables in the project's debug launch profile;
  PowerShell: `$env:WPFNT_TRACE_FILE = "$PWD\trace.txt"`). `dotnet app.dll 2> trace.txt` works too (the `dotnet` host
  is a console program); a `WinExe` started from Explorer or Visual Studio needs the file.
- `WPFNT_TRACE_RENDER=1` prints each frame: the window (its target's number) and size, whole (and why) or the
  rectangles and pixels redrawn, the scroll and the strips copied from the layer, and the time of the damage pass and
  of drawing; scrolls drawn without the shift (the pixels to redraw with and without it), scroll layers released or
  unpainted, and the window events (resized, exposed, shown, hidden). With `[perf] <interaction>` markers from
  `NorthwindDashboard --perf`.
- `WPFNT_TRACE_SCROLL=1` prints each scroll (viewport, move, damage), each render data comparison, the rectangles
  drawn from further left, and the scroll layers: created, moved, what changed in them, bands painted, pixels taken from
  frames, released (and why); for each scroll, what does not stay with the shifted pixels: `not invariant` (drawn
  behind or over the viewport, not one solid color there: the record, its rectangle, brush and pen) and `moved whole` or
  `moved not exact` (scrolled content redrawn where it lands: an effect, mask, 3D or cache; a gradient or image).
- `RenderStatistics.ScrollLayerFrames`, `ScrollLayerPixels`, `ScrollLayerBands`, `ScrollLayerBandTicks` and
  `FullFramesFor(FullFrameReason)`.
- `WpfNt.Platform.Diagnostics.RenderStatistics`: frames, whole frames, render and present time, pixels redrawn,
  bytes the composition thread allocated, glyph cache hits and misses, and `FirstPresentAfter(timestamp)` for
  latencies.

## Results

Northwind Dashboard, 1600x1000 window, headless platform, Linux container (4 cores). Other builds were running on the
machine during every measurement (load average 4 to 13), so absolute numbers vary by up to a factor of two between
runs; the ratios are stable. Before and after were run alternately, three times each; the ranges are over the runs.
Frame render is the composition thread's time per frame; latency the median time from the input to the first frame
presented.

**Whole frames, resizing, Debug builds** (this work; before: main at ababbed. Release, headless, Linux container with 4
cores shared with other builds: load average 14 to 22 during every run, so absolute times are 2 to 4 times those of an
idle machine and vary by up to 2x between runs; before and after alternated. Fonts as on Windows: Inter, the
dashboard's font, hidden, so text falls back to a hinted TrueType font drawn from the glyph cache, as Segoe UI is on
Windows. `whole_render_ms`: the composition thread's time for a whole frame, the views' average, two runs each.)

What a whole frame cost, profiled (`dotnet-trace`, the composition thread's render pass at 1920x1080, before): 27%
recording the resources each visual looks up as its users (a lock and a set insertion per handle drawn: theme brushes
are shared by hundreds of visuals and every frame looked each up again); 29% SDM's polygon rasterizer, much of it for
rectangles on whole pixels; 14% building a coverage mask for every clip (rectangular ones too) and 13% multiplying
spans by it; 11% the damage pass; 8% text; 4% fetching solid paints as spans; 6% clearing and 4% copying the frame to
the window. After the single-thread changes (fast paths for simple primitives, no clip masks for rectangles, lock-free
user recording and geometry caches): the rasterizer 23% (rounded shapes, borders off the pixel grid), rectangles as runs
11%, text 13%, the damage pass and culling bounds 26%, bitmap cache composites 12%, clearing and the copy 17%. Then the
bands share the drawing among the cores.

| Whole frame, `whole_render_ms` (Release) | Before | Fast paths only (one thread) | After (bands, 4 cores) |
|---|---:|---:|---:|
| 1920x1080 at 1.0 (a 1920x1080 screen at 100%) | 110-111 ms | 72 ms | **35-36 ms** |
| 1600x1000 at 1.0 | 76-93 ms | | **33-69 ms** |
| 1600x1000 at 1.5 (2400x1500) | 149-176 ms | | **53-58 ms** |
| 1600x1000 at 2.0 (3200x2000) | 146-206 ms | | **69-73 ms** |
| The Overview alone at 1920x1080 | 160-165 ms | 112-137 ms | **82-86 ms** |

| 1920x1080, one run each (Release) | Before | After |
|---|---:|---:|
| Resize drag: step to frame (`resize_latency_ms`) | 97-117 ms | **60-94 ms** |
| Resize drag: composition per frame | 44-58 ms | **18-23 ms** |
| Row selection: input to frame | 16.0 ms | **9.8 ms** |
| Wheel step: input to frame, composition per frame | 36.9 ms, 25.2 ms | **24.3 ms, 15.9 ms** |
| Card drag: input to frame | 22.8 ms | **15.2 ms** |
| Sidebar hover: input to frame | 2.1 ms | 2.1 ms |

- The targets set for this work (a whole 1600x1000 frame under 8 ms, 3200x2000 under 25 ms) are not reached on this
  shared machine; on Windows the `perf_only` run's `whole_*` lines measure them (the runner drew whole 1028x749 frames in
  19-38 ms before; its 4 cores are not shared). The remaining serial part of a whole frame is the damage pass (it
  records every visual's bounds for the next frame) and computing the culling bounds; the bands scale with the cores
  beyond that.
- A resize step is now mostly layout (the UI thread): cells and labels of the modern controls formatted their text
  again on every step, and ellipsized by formatting prefixes; `ModernDraw` keeps the single-line texts it formats
  (per thread, by text, font, size, color, DPI and culture), so a step formats only what changed.
- View switches are unchanged within the noise (`switch_again_ms` 86-145 ms against 142 ms; the frames of the view's
  fade-in composite its bitmap cache, prepared one band at a time).
- Exactness: every Northwind snapshot is byte for byte the same as before (24 views and dialogs, at 1.0 with Inter and
  at 1.5 with the TrueType fallback; two dialog and view snapshots taken during their animations differ from run to
  run, before as after); `NorthwindDashboard --perf` with `WPFNT_DIRTY_REGIONS_VERIFY=1` (now also comparing every
  banded whole frame with one walk) at 1600x1000 with TrueType fonts and at 2.0 with Inter: no difference; all 466
  modern tests in Release and Debug with verification pass (the one difference reported, in `MediaPlayerViewTests`,
  is a video frame changing between the partial frame and its verification redraw: main before this work reports it
  too).

**Debug builds** (the same machine, 1920x1080, one run each; before: this work's Debug build with
`WpfNtOptimizeDebug=false`, WPF NT's assemblies unoptimized as before; after: the default, WPF NT's assemblies
compiled optimized in Debug, WPF's assertions on):

| Northwind, Debug | Unoptimized (before) | Optimized (after) | Release |
|---|---:|---:|---:|
| Whole frame | 107.5 ms | **36.8 ms** | 41.0 ms |
| Resize drag: step to frame | 167.5 ms | **60.6 ms** | 59.7 ms |
| View switch again | 775.5 ms | **145.4 ms** | 86-260 ms |
| Row selection: input to frame | 31.7 ms | **14.5 ms** | 9.8 ms |
| Wheel step: input to frame | 68.4 ms | **36.6 ms** | 24.3 ms |
| Card drag: input to frame | 45.8 ms | **20.9 ms** | 15.2 ms |
| First frame | 4.7 s | 4.4 s | 2.7-4.1 s |

**Kanban drag at every size, high DPI, startup** (earlier work; before: main at deaced8; Release, headless, Linux
container with 4 cores, `NorthwindDashboard --perf`, one run before and two after at each size: ranges). The board
(`KanbanBoard`) drew all its lanes in one `OnRender`. At the Tablet size (1028x749, the window the Windows runner's
screen gives) the board is narrower than its lanes and scrolls sideways under the dragged card, 12 pixels per step: every
record of the board moved, the record comparison gave up and 11 of the 23 frames were drawn whole (57% redrawn; on the
runner 12.8 ms input to frame in Release, 126.9 ms in Debug). Now:

- Each lane draws into a `DrawingVisual` of its own, in the strip's coordinates (the board's when it is not scrolled
  sideways, so the board's snapshots are byte for byte the same), inside a container whose offset is the sideways scroll; the
  horizontal scroll bar, the dragged card and the disabled veil have a visual each, below the card templates as before.
  The board renders them again with every change, as before: lanes that did not change draw what they drew (their new
  render data compares equal record by record, nothing is redrawn), and a sideways scroll only moves the container, so
  the auto-scroll shifts the lanes' pixels. The dragged card moving is a change of its own visual (where it was, where
  it is).
- A shape that ends left of a dirty rectangle no longer makes it drawn from further left, and a tall rectangle that
  needs it only in a few rows is split into bands. The drag at 1600x1000 drew the card's old and new places from the
  first lane's cards (14.6% of the window per frame): now 5.8%. The strip a sideways scroll uncovers crossed the rounded
  bottom corners of the card around the board in its last rows only: it was drawn from the window's left edge.
- Horizontal scrolls are exact now (verification found them not to be, by one or two levels in a few pixels per
  frame): they redraw the rows where shapes with slanted edges cross the viewport's left side, use no scroll layer (see
  Scrolling above), and text drawn from outlines (not from the glyph cache: sizes that are not grid-fitted, 26 pixels
  per em at a scale of 2.0) is rasterized relative to its mask's left pixel (`GlyphRasterizer`): the crossings were
  computed at the absolute position, whose float rounding changes across 1024 pixels. This changes the rounding of such
  text by one or two levels in a few pixels (34 pixels of the 1600x1000 Fulfillment snapshot, in headings); the fidelity
  score is unchanged (99.84).

| Kanban card drag (Release, headless) | 1028x749 before | 1028x749 after | 1600x1000 before | 1600x1000 after | 3200x2000 (scale 2.0) before | after |
|---|---:|---:|---:|---:|---:|---:|
| Whole frames (of 23) | 11 | **0** | 0 | 0 | 0 | 0 |
| Frames that shifted the lanes (candidates) | 0 (0) | **7 (7)** | - | - | - | - |
| Redrawn per frame | 57.2% | **13.0%** | 14.6% | **5.8%** | 15.6% | **5.5%** |
| Composition per frame | 18.3 ms | **11.3-12.3 ms** | 11.8 ms | **8.3-10.2 ms** | 35.2 ms | **18.5-26.0 ms** |
| Input to frame | 26.7 ms | **19.7-20.4 ms** | 16.8 ms | **13.5-14.3 ms** | 32.4 ms | **22.9-24.3 ms** |

At scale 1.5 (2400x1500): 15.7% redrawn before, 5.6% after, 23.5 against 13.5 ms per frame. At 1028x749 and scales 1.5
and 2.0 the drag also has no whole frame and every sideways step shifts (12.7-14.1% redrawn). The other interactions are
unchanged (wheel steps 20 of 20 shifted at both sizes). Debug, after (one run, same machine): the drag at 1028x749 87 ms
input to frame and 57 ms composition per frame, no whole frame, 7 of 7 sideways steps shifted; at 1600x1000 65 and 52 ms
(the runner's Debug run before, run 44688774556: 126.9 ms at 1028x749 on the native backend).

**High DPI** (headless, `--scale`, the dashboard at 1600x1000 logical units; Release, after this work, two runs each).
Whole frames are counted with their reasons; the two or three of hover and selection, at every scale and before this
work too, are the last frames of the view shown before the interaction (a trace shows every step's frame partial), and
they make the composition per frame of those two vary from run to run:

| Interaction (Release) | 1.0 (1600x1000) | 1.5 (2400x1500) | 2.0 (3200x2000) |
|---|---:|---:|---:|
| Sidebar hover: input to frame, composition per frame, redrawn | 3.7-7.4 ms, 7.0-14.1 ms, 7.7% | 2.9-4.9 ms, 3.3-7.3 ms, 0.9-10.8% | 3.3-3.6 ms, 7.5-8.1 ms, 7.7% |
| Row selection: input to frame, composition per frame, redrawn | 10.0-10.8 ms, 7.6-16.2 ms, 8.8-25.1% | 13.7-14.3 ms, 20.0-22.7 ms, 19.7% | 17.8-19.5 ms, 16.8-23.4 ms, 8.6-19.6% |
| Wheel step: input to frame, composition per frame, redrawn | 15.9-19.8 ms, 12.2-16.2 ms, 10.1-10.6% | 23.1-28.7 ms, 21.4-25.5 ms, 10.6-10.9% | 37.0-38.7 ms, 32.8-34.4 ms, 12.7-12.9% |
| Wheel step: shifted, from the scroll layer (of 20) | 20, 18-19 | 20, 18 | 20, 14-15 |
| Card drag: input to frame, composition per frame, redrawn, whole | 13.5-14.3 ms, 8.3-10.2 ms, 5.8%, 0 | 17.9-20.2 ms, 13.5 ms, 5.6%, 0 | 22.9-24.3 ms, 18.5-26.0 ms, 5.5%, 0 |

Nothing falls back to whole frames at a high scale: the shares redrawn stay the same, partial frames cost about 1.5 to
2.5 times as much at 2.0 (4 times the pixels), and whole frames about 4 times (the Overview drawn whole: 70-140 ms at
2.0 in a trace). The wheel steps copy fewer
strips from the scroll layer at 2.0 (14-16 of 20; before this work 16): its bands take 4 times as long to paint at idle
and the steps come every 35 ms or so.

**Startup: where the time to the first frame goes** (this work, see [Startup](#startup); before: main at d48a4b4.
Release, headless (`WPFNT_PLATFORM=Headless`), Linux container with 4 cores and other builds running (load average 4
to 9), the warm OS file cache; `WPFNT_PERF_FIRST_FRAME`, 9 rounds alternating the four columns, medians; steps from
`WPFNT_TRACE_STARTUP=1`. "Without the startup work" is this build with `WPFNT_STARTUP_PROFILE=0
WPFNT_STARTUP_PREFETCH=0`: the faster classification tables (on the UI thread), the skipped configuration system and
the Northwind data on the thread pool are in it. "First start" has no startup JIT profile yet (a new folder each run);
"after" is every later start.)

Before this work, a sampling profile of the same start (`dotnet-trace`, UI thread) put 380 ms in the Unicode
classification tables (built at the first text measured, inside the first layout), 90-125 ms in setting up the
configuration system for `AppSettings` (in `App`'s constructor, through `BaseCompatibilityPreferences`), 105-120 ms in
the Northwind data, 45 ms in the font index, 70-110 ms in the theme dictionary (Aero2's BAML), and more than half of
the UI thread's samples in native code (the JIT, type loading).

| Northwind Dashboard, 1600x1000 | Before | Without the startup work | First start | After |
|---|---:|---:|---:|---:|
| **First frame** | **3333 ms** | 3170 ms | 3011 ms | **2392 ms** |
| `runtime`: process start to `Application` | | 161 | 157 | 142 |
| `app_resources`: `App.InitializeComponent` (the Northwind theme) | | 233 | 344 | 326 |
| `main_window`: `MainWindow` and its Overview view (XAML, data, bindings) | | 782 | 773 | 526 |
| `window`: until the platform window is created | | 10 | 8 | 4 |
| `layout`: the window's first measure and arrange | | 1194 | 985 | 582 |
| `render`: the UI thread's render pass until the frame is committed | | 231 | 242 | 224 |
| `first_frame`: the composition thread draws and presents it | | 571 | 496 | 513 |
| inside: Unicode classification tables (UI thread / thread pool) | (380, UI) | 178 (UI) | 274 (pool) | 278 (pool) |
| inside: the first text waits for the installed fonts | | 38 | 5 | 3 |
| inside: font index (thread pool) | | | 98 | 129 |
| inside: theme dictionaries | | 83 | 90 | 65 |
| inside: GC pauses until the first frame | | 21 | 15 | 8 |

The first frame comes 0.9 s (28%) sooner: 0.6 s from the startup JIT profile (about what ReadyToRun saved, below: the
JIT's work moves to a background thread; `main_window` and `layout` shrink most), 0.15-0.3 s from the tables built
elsewhere, about 0.1 s each from the configuration system and the data loaded in the background. A first start (no profile yet) gains 0.3 s. Runs: before 2751-3792 ms, after
1812-3007 ms.

A minimal application (`WpfNt.Perf --startup-hello`: a window with a text block, a text box and a button; to
`ContentRendered`, the frame committed): before 1486 ms, without the startup work 1404, first start 1305, after
1242 (medians of 9; a quieter series 1591, 1378, 1242, 993). Its steps: 155-175 ms to `Application`, 600-780 ms
until the window is created (the static constructors of the elements, `FrameworkElement`'s first, and the Aero2 theme
dictionary, 180-190 ms), 250-310 ms its first layout (550 without the startup work: the classification tables), 60-75
ms the render pass. The framework's part of the Northwind start is therefore about 1 s; the rest is the dashboard's
XAML, data and first view, and drawing its 1600x1000 first frame.

A cold OS file cache (`echo 3 > /proc/sys/vm/drop_caches` before each run, 3 runs each): before 3.5-4.3 s, after
2.5-3.3 s (0.4-1.3 s more than with a warm cache, reading the assemblies). A persistent cache of the font index would
not shorten the first frame there: the index is built on the thread pool and ready before the first text (the first
text waits 3-5 ms for the font collection). It is kept now anyway (Font index cache, above), for slower disks and
Windows' larger font folder.

**Startup, ReadyToRun** (earlier; process start to the first frame, `WPFNT_PERF_FIRST_FRAME`, NorthwindDashboard
headless, Release, 5 runs alternating after a warm-up, medians; the JIT build is the build output as is, the others
the same folder with assemblies compiled ReadyToRun by crossgen2 for linux-x64):

| Build | First frame |
|---|---:|
| JIT (as built: `dotnet build`, `dotnet run`, F5) | 2872-2987 ms |
| WPF NT's assemblies ReadyToRun (PresentationCore, PresentationFramework, WindowsBase, System.Xaml, WpfNt.*, themes, ...), the application JIT | 2380-2420 ms |
| Everything ReadyToRun (the application and the package's System.* too) | 2324 ms |
| Everything ReadyToRun, `DOTNET_TieredPGO=0` | 2127 ms |
| JIT without tiered compilation (`DOTNET_TieredCompilation=0`) | 5196 ms |

ReadyToRun takes 0.5-0.7 s (17-25%) off the first frame; the remaining 2.1-2.4 s are not JIT (creating the window and
the Overview, XAML, data, fonts, the first frames). Decision: not in the package for now. ReadyToRun code is specific to
an operating system and architecture while the package's `lib/net10.0` serves win-x64, linux-x64 and osx-x64 with one
set of images: it would need a set per RID (WPF NT's assemblies grow from 17 to 29 MB, 6.7 to 12.4 MB compressed, per
RID; six desktop RIDs would add about 70 MB to the 25 MB package) and the SDK picking it by `RuntimeIdentifier`.
Applications can publish ReadyToRun today: `dotnet publish -c Release -p:PublishReadyToRun=true` compiles WPF NT's
assemblies with the application's (they are ordinary references). Next: per-RID ReadyToRun images in the package for
win-x64 first (the native Windows backend); where the rest of the first frame goes is above.

**Bitmap caches** (before: the same build with `WPFNT_BITMAP_CACHE=0`, which draws visuals with a cache mode
directly as the renderer did before; Release, headless, 4 cores, load average below 1.5, alternating runs).

| Measurement (Release) | Caches off | Caches on |
|---|---:|---:|
| A 1300x860 view of 160 cards with text and gradients slid and faded in over 20 frames (`BitmapCacheTests.Cache_FadeInOfAViewComposites`, warm, 3 runs): composition per frame | 45.2-49.1 ms | 9.2-9.9 ms (one cache render, then composites) |
| Northwind, view switch again (`switch_again_ms`, 4 runs) | 17.6-130.0 ms | 79.3-120.9 ms |
| Northwind, view switch again, composition thread (`switch_again_render_ms`) | 55.3-173.3 ms | 123.9-164.3 ms |
| Northwind, view switch the first time, composition thread | 366.7-415.1 ms | 320.4-422.0 ms |
| Northwind, sidebar hover, composition per frame | 10.6-20.7 ms | 19.5-23.8 ms |
| Northwind, DataGrid row selection, wheel steps, card drag: composition per frame | 14.4-17.3, 15.8-18.5, 22.9-25.6 ms | 13.2-20.3, 16.0-23.0, 22.2-26.8 ms |

- The composition of an element that only moves and fades drops by about 5x on this machine (a bilinear composite of
  the cache, a whole-pixel copy at rest, instead of drawing every card, gradient and glyph again).
- The Northwind view switches are unchanged within the noise here: the view's 220 ms `fade-in-up` takes one or two
  frames on this container (frames of the whole view take 50-150 ms), so the view is drawn directly (a cache is only
  made from the second frame of an animation, and then a direct redraw follows when the animation ends and Motion
  removes the cache). An earlier version that cached from the first frame made switches slower here (a cache render
  plus a composite in the first frame, 25 ms for the view's 1.25 megapixels before the fractional-translation fast
  path of `CachePaint`). The sidebar hover is not a Motion animation in the dashboard (WPF triggers); its numbers
  include the frames of the Overview's fade-in at its start. Where frames are fast (Windows Release: about 5 ms per
  whole frame, 88 ms of composition over a view switch's frames in run 44482226959), the fade's frames composite;
  not measured on Windows yet.
- Exactness: `NorthwindDashboard --perf` with `WPFNT_DIRTY_REGIONS_VERIFY=1` (11 caches of views rendered and
  composited, verification slows frames down) and all modern tests in Release and Debug with verification: no difference from whole redraws, which
  composite the same caches.

**Scroll layers, one frame per wheel step** (before: the same build with `WPFNT_SCROLL_LAYER=0 WPFNT_HOVER_IN_FRAME=0`,
that is main at 4cc01a6 except that a guideline set equal to the last no longer counts as a change; after: both on; alternating runs, three each in Release, two in
Debug; the machine was shared with other builds). Wheel steps are the 20 notches of `datagrid_scroll`; the burst is
30 notches 16 ms apart; the fling is a touch flick of the orders grid whose inertia runs on (its length depends on the
speed measured from the injected touches, which varies from run to run, so compare per frame).

| Interaction (Release) | Before | After |
|---|---:|---:|
| Wheel step: frames for 20 notches | 39-40 | 21 |
| Wheel step: input to first frame | 19.6-26.0 ms | 17.0-20.3 ms |
| Wheel step: input to last frame (scroll and hover shown) | 26.2-32.5 ms | 17.0-20.3 ms |
| Wheel step: composition per frame | 11.5-12.9 ms | 16.3-21.8 ms (the scroll and the hover change in one frame) |
| Wheel step: frames copying from the layer | 0 | 18-19 of 21 |
| Wheel step: redrawn per frame | 12.0-12.3% | 10.6-11.2% |
| Burst: frames copying from the layer, share of pixels from it | 0 | 8-11 of 23-30, 14-17% |
| Burst: composition per frame | 15.8-21.8 ms | 17.0-22.2 ms |
| Fling: frames copying from the layer, share of pixels from it | 0 | all, 87% |
| Fling: redrawn per frame | 5.8-5.9% | 0.7% (the scroll bar) |
| Fling: composition per frame | 5.3-7.4 ms | 6.0-7.5 ms |
| Card drag, hover, selection | unchanged | unchanged (26% redrawn for the drag) |

| Interaction (Debug) | Before | After |
|---|---:|---:|
| Wheel step: frames for 20 notches | 33-40 | 21 |
| Wheel step: input to first frame | 86.8-91.8 ms | 114.5-117.3 ms (the first frame now holds the hover change) |
| Wheel step: input to last frame | 127.5-131.6 ms | 114.5-117.3 ms |
| Burst: frames shown, composition per frame | 5, 193-211 ms | 12, 104-112 ms |
| Burst: input to first frame | 100-115 ms | 61-74 ms |
| Fling: composition per frame, redrawn | 36.3 ms, 6.4% | 16.9-22.6 ms, 1.2-3.4% |

- A frame copying a strip from the layer redraws only the rows whose hover state changed, the scroll bar and what
  changed (11 thousand pixels when the pointer is outside the grid, 150 thousand with the hover change of two rows of
  the orders grid; 380 thousand when the strip is drawn).
- Continuous scrolling (the burst) on this machine leaves the composition thread little idle time (each frame takes
  about as long as the 16 ms between notches): the layer gives the first steps, taken from the viewport and bands
  painted before, then the strips are drawn as before. A frame that copies is cheaper, which leaves more idle time,
  so a faster machine (or Release on Windows, 2 ms per frame) keeps the layer ahead longer. A fling uses the layer for
  all its frames: its steps are shorter and it slows down.
- Layer bands cost 1-4 ms each in Release (6-12 ms in Debug), 2 ms of budget per idle step; the orders grid's layer
  (1298x2096 pixels, 10.9 MB) is painted in about 60 ms of idle time.
- Exactness: `NorthwindDashboard --perf` with `WPFNT_DIRTY_REGIONS_VERIFY=1` (18 wheel frames, 3 burst frames and 16
  fling frames copied from the layer), all modern tests in Release and Debug (446; `ScrollLayerTests` scroll plain rows
  with an overlay over the viewport and gradients in the rows, change rows outside the viewport before scrolling them
  in, scroll a recycling `ListBox` and a `DataGrid`, and fling with a finger) and the fidelity check (99.84 over 144
  scenes): no difference from whole redraws.

**Scrolling, render data comparison, hidden subtrees** (before: main at 6782747, the dirty regions below; after: this
work):

| Interaction (Release) | Before: frame render | After: frame render | Before: latency | After: latency | Before: redrawn | After: redrawn |
|---|---:|---:|---:|---:|---:|---:|
| Hover over the sidebar | 3.7-8.3 ms | 2.7-5.3 ms | 4.4-7.1 ms | 2.8-3.3 ms | 1.4% | 1.4% |
| DataGrid row selection | 8.0-16.5 ms | 7.4-9.0 ms | 9.6-14.1 ms | 9.6-11.3 ms | 8.8% | 8.8% |
| DataGrid scrolling (wheel) | 31.8-48.7 ms | 11.9-15.6 ms | 38.3-56.4 ms | 21.4-32.4 ms | 98-100% | 15-17% |
| Dragging a card of the fulfillment board | 28.6-43.6 ms | 21.8-24.7 ms | 33.2-48.2 ms | 20.4-25.7 ms | 48% | 27% |
| View switch, again (to the last frame) | 141-149 ms | 139-143 ms | | | | |

- Scrolling: each wheel notch moves the orders grid's rows by 162 pixels; the frame shifts the 536 rows of the
  viewport that stay visible and draws the 162 uncovered rows, the scroll bar and the two rows whose hover highlight
  changed (the next frame, when the pointer's row changes). All 20 notches scroll; one of the 40 frames is drawn
  whole (there, a hover change and the strip exceed half of the window). The remaining time is the
  uncovered strip itself (rows recycled with new text and avatars) and the composition thread's share of the
  dispatcher's two frames per notch.
- Dragging a card: the board draws all its cards in one `OnRender`; before, every move redrew the whole board (48% of
  the window). Now the records that differ (the dragged card, the placeholder and the cards that move aside) redraw,
  from left of the rounded cards that cross the left side of their rectangles (27%; 7% without that extension, which
  exact antialiasing needs, see above).
- Hover and selection got faster because hidden views (opacity 0, kept by the dashboard) are no longer walked by the
  damage pass: about 1 ms instead of 3 ms per frame.

**Dirty regions** (6782747; before: `WPFNT_DIRTY_REGIONS=0 WPFNT_GLYPH_CACHE=0`, a whole redraw per frame, every glyph
rasterized every frame, as on main before; culling stays on):

| Interaction (Release) | Before: frame render | After: frame render | Before: latency | After: latency | Redrawn per frame |
|---|---:|---:|---:|---:|---:|
| Hover over the sidebar | 40-81 ms | 7-12 ms | 40-74 ms | 6-13 ms | 1.4% |
| DataGrid row selection | 45-53 ms | 8-13 ms | 45-56 ms | 10-16 ms | 8.8% |
| DataGrid scrolling (wheel) | 38-65 ms | 39-40 ms | 40-57 ms | 47-50 ms | whole window |
| View switch, again (to the last frame) | 128-250 ms | 83-194 ms | | | |
| Pointer sweep, 60 moves at 250 Hz | 6-9 frames | 20 frames | | | |

**Allocations on the composition thread** (`render_alloc_kb`, `gen0_collections`; after the Motion animations of
0123ff3, which animate the sidebar's hover and fade views in). An allocation profile (EventPipe allocation ticks) showed
the glyph rasterizer's edge lists and closures, the paths built to transform every shape before flattening, layers
and effect buffers on top. Glyph rasterization now reuses its lists per thread and removes ended edges without a
closure, shapes are flattened through their transform directly (`WpfPath.ToPolygon(tolerance, matrix)`, the same
points), layers (pixels, surface and rasterizer buffers) are reused by size (`Layer.Rent`, up to 64 MB kept) and
effects take their buffers from `ArrayPool`. Release, headless, alternating runs:

| Interaction (Release) | Before: allocated per frame | After | Before: frame render | After |
|---|---:|---:|---:|---:|
| Hover over the sidebar (animated) | 2.5 MB | 1.5-1.7 MB | 16-18 ms | 15-16 ms |
| DataGrid row selection | 7.6 MB | 2.4-2.8 MB | 16-20 ms | 16-20 ms |
| DataGrid scrolling (wheel) | 5.3-5.5 MB | 2.6 MB | 11-12 ms | 10 ms |
| Dragging a card of the board | 7.2-7.7 MB | 3.8 MB | 23-24 ms | 17 ms |

Gen0 collections over the 24 drag steps: 3 before, 2 after. What remains is mostly the polygons themselves (a point
array per contour and shape), paints, glyph masks of text not in the glyph cache (animated scales) and clip masks.

**View switches** (`switch_*_layout_ms`: `ShowView` and `UpdateLayout` on the UI thread; `switch_*_render_ms`: the
composition thread's frames until the view is still). A view shown again takes 5-8 ms of layout; the rest (about 90 ms
to the last frame) is the fade-in animation the dashboard plays, whose frames redraw the view's area (an opacity
animation of the whole content: about 150 ms of drawing over its frames). A view shown the first time takes 225-290
ms of layout (creating the view from XAML, data binding, measuring) and 290 ms of drawing over its frames.

Exactness: with `WPFNT_DIRTY_REGIONS_VERIFY=1`, all 430 modern tests in Debug and in Release (among them
`Scrolling_ShiftsPixelsAndEqualsWholeRedraw`: solid and gradient rows, text, an overlay above the viewport, a gradient
behind it, a recycling `ListBox`, a DataGrid with a frozen column and row headers scrolled both ways, a fractional
move; and `DirtyRegions_RenderDataComparedRecordByRecord`), `NorthwindDashboard --perf` (hover, selection, view
switches, 20 scroll steps that shift pixels, the board drag) and `NorthwindDashboard --snapshot` (every view at
three sizes) produce no difference from whole redraws. The fidelity check is unchanged (99.84 over 144 scenes): the
rounding of device coordinates to 1/256 pixel changes no scene.

### Debug and Release

WPF NT's own assemblies (everything under `src/`: WPF's assemblies as WPF NT builds them, the renderer, SDM, the
platforms, the modern controls) are compiled optimized in the Debug configuration as well (`eng/WPF-NT/WpfNt.targets`;
`-p:WpfNtOptimizeDebug=false` compiles them unoptimized, to step through their sources with every local visible). An
application run from Visual Studio in Debug builds them from source in its configuration, and unoptimized
rasterizers, composition and layout made its frames 2 to 5 times slower than Release (table above); WPF's assertions
still run (`DEBUG` stays defined), the application's own code is unoptimized as usual, and the package (`lib/net10.0`)
has always held Release builds. Earlier measurements, before this change:

A Debug build (WPF's `Debug.Assert`s and WPF NT's checks, no JIT optimization of the WPF assemblies) on the same
machine. "Before" is 6782747 as measured then (another session, same machine):

| Interaction (Debug) | Before: frame render | After: frame render | Before: latency | After: latency |
|---|---:|---:|---:|---:|
| Hover over the sidebar | 15-16 ms | 3.4-4.9 ms | 16 ms | 5.4-7.2 ms |
| DataGrid row selection | 50 ms | 37-38 ms | 56-59 ms | 39-41 ms |
| DataGrid scrolling (wheel) | 142 ms | 52-54 ms | 82 ms | 75-80 ms |
| Dragging a card of the board | not measured | 141-144 ms | not measured | 116-119 ms |
| View switch, again | 233-276 ms | 190-203 ms | | |

Before dirty regions (6782747's own "before"), a Debug build took about 190 ms per hover frame and 142 ms per scroll
frame. Debug is several times slower than Release, most of all for the board drag (the render data comparison and
WPF's checks run unoptimized). Use Release builds to try applications.

### Windows (native backend)

**Run 44716101451 (1bb4425, Kanban lanes as visuals): no whole frames left in the measured interactions.** windows-latest,
native backend at 1028x749 (Tablet profile), medians of the first pass, against the same build with a whole redraw per
frame:

| Interaction | Whole redraw (Release) | Native backend, Release | Native backend, Debug |
|---|---|---|---|
| Kanban card drag: input to frame / redrawn / whole frames of 23 | 24.5 ms / 100% / 23 | **7.8 ms / 12.9% / 0** (7 of 7 sideways steps shifted) | 45.8 ms / 12.9% / 0 |
| DataGrid wheel step: input to frame / redrawn / from the layer | 20.1 ms / 100% / 0 | **9.2 ms / 14.1% / 19 of 20** | 43.5 ms / 14.9% / 19 |
| Row selection | 18.3 ms | **6.2 ms** | 26.7 ms |
| Sidebar hover | 47.0 ms | **2.2 ms** | 4.5 ms |

Headless in the same job: 1600x1000 drag 7.5 ms (5.8% redrawn), wheel 15.9 ms (10.0%); at scale 2.0 (3200x2000 device
pixels, `HeadlessHiDpi`) drag 13.7 ms (5.5%), wheel 24.7 ms (10.2%, 18 of 20 from the layer), selection 12.5 ms, hover
2.7 ms, no whole frames. No step logged "not shifted".

**Live resize paced, back buffers kept across sizes (this work; before: main at cd804a2).** The owner saw a resize
drag of the Northwind Dashboard at 1920x1080 on Windows (Release, native backend) "almost lock" the application.
Not a regression of the commits since run 44844011296: Linux headless and X11 show none from 988d891 to cd804a2
(headless 1600x1000: whole frame 23.3 vs 21.7 ms, resize step 42.6 vs 36.1 ms, render 10.3 vs 10.3 ms; 1920x1080
and 2560x1440 alike within the noise), and the native Windows backend is unchanged since 527e5a6. The cause is
92bd8d5's live resize: every `WM_SIZE` of the sizing loop laid out and drew a whole frame and waited for its
presentation, which run 44844011296 measured only at 1028x749 (19 ms a step); at 1920x1080 a step is several times
that (headless here: 34-66 ms from the resize to the frame, layout included; the overview view 166 ms), once per
pointer move. Now a step blocks the sizing loop only when it is predicted to fit 16 ms (`LiveResizePacer`, above);
`LiveResizeTests` check it with a clock of their own (a storm of 60 steps faster than a frame on a window whose frame
costs 40 ms: at most one synchronous step, the last size rendered when the drag ends; a cheap window: every step
synchronous; a real headless window with `RenderNow`: 2 synchronous renders of 40 steps, the last frame of the final
size). The second frame per resize step is not a second render of the resize (`MediaContext.Resize` aborts the posted
render): it is the dashboard's own change after the first layout (the orders grid's horizontal offset, 4 rectangles).

Headless at 1920x1080, Release, `NorthwindDashboard --perf`, two alternating runs each (load average 2 to 9):

| Measurement | Before (cd804a2) | After |
|---|---|---|
| Resize: composition thread allocation per frame | 9054-9159 KB | **1749-1958 KB** |
| Resize: gen0 collections during the 20 steps | 7-8 | **4** |
| Resize: latency / frame render | 37.7-37.9 ms / 9.7-10.2 ms | 34.8-37.3 ms / 10.5-10.9 ms |
| Whole frame (views' average) | 17.8-20.9 ms | 18.1-19.9 ms |
| Wheel / Kanban drag / selection / hover latency | 15.3-15.9 / 9.9-10.8 / 6.5-6.6 / 2.5-2.6 ms | 14.3-14.9 / 10.4 / 5.7-6.4 / 2.3-2.4 ms |

X11 (Xvfb, 1920x1050, `WPFNT_PERF_ONLY=whole`, four runs each on a machine with load average up to 9): resize
allocation 5575-6423 KB to 1969-2186 KB per frame, gen0 collections 7-8 to 4; resize latency 57-62 ms before, 62-77
ms after, frame render 19-25 ms before, 17-24 ms after (within this machine's noise). What only Windows can show: the
`resize_live_*` steps at 1028x749 (cheap, so still synchronous: as run 44844011296) and a border drag at 1920x1080
(steps asynchronous, the sizing loop following the pointer).

**Run 44844011296 (61e09fd: whole frames in bands, fast paths, live resize, resize steps from the actual size): whole
frames and resizing on the native backend.** windows-latest, 1028x749, dirty regions on, two runs each:

| Measurement | Release | Debug | Release, whole redraw per frame |
|---|---|---|---|
| Whole frame of a view (7 views, median) | **8.6-9.1 ms** (4.6-13.7 ms per view) | 9.5 ms | 24.4 ms |
| Resize step (`SetWindowPos`), input to frame / frame render | **38-39 ms / 8.4-8.7 ms** (20 frames, 40 resizes, 0 missed) | 43.6 ms / 8.1 ms | 44.3 ms / 10.7 ms |
| Live resize (sizing loop), input to frame / render / present | **18.7-19.2 ms / 5.8-5.9 ms / 1.0-1.1 ms** (40 frames, 2 per step, 0 missed) | 21.1 ms / 6.0 ms / 1.4 ms | 26.2 ms / 9.8 ms / 1.0 ms |
| Kanban drag / DataGrid wheel frame render | 6.2-6.5 ms / 3.7-4.2 ms | 7.2 ms / 4.2 ms | 17.2 ms / 16.8 ms |

The live resize renders and presents a frame within each `WM_SIZE` of the sizing loop (92bd8d5), verified here for the
first time: no step without a frame. Debug is now within 10% of Release (WPF NT's assemblies optimized in Debug).
Headless at 1920x1080 (`HeadlessFullHd`): whole frame 44.1 ms, resize 40.9 ms; at scale 2.0 (`HeadlessHiDpi`, 3200x2000):
whole frame 30.7 ms, resize 59.0 ms (render 20.5 ms).


**Run 44688774556 (b84c7d4, after the item-scrolled grid fix e945e86): wheel scrolling shifts on Windows.** windows-latest,
native backend, Northwind at 1028x749 (the runner's screen; Tablet profile), medians of the first pass:

| Interaction (Release) | Whole redraw per frame | Before the fix (run 44668414750) | Now |
|---|---|---|---|
| DataGrid wheel scroll: steps shifted / from the scroll layer | 0 / 0 | 0 of 20 / 0 | **20 of 20 / 19** |
| DataGrid wheel scroll: redrawn per step | 100% | 46.5% | **14.1%** |
| DataGrid wheel scroll: input to frame | 23.6 ms | 14.2 ms | **10.4 ms** |
| DataGrid wheel scroll: render per frame | 19.3 ms | 13.1 ms | **7.6 ms** |
| Sidebar hover: input to frame (max) | 71.0 (117.9) ms | 4.8 (1041.7) ms | **2.1 (16.8) ms** |
| Row selection: input to frame | 21.8 ms | 6.4 ms | 6.7 ms |
| Kanban card drag: input to frame / redrawn / whole frames of 23 | 29.6 ms / 100% / 23 | 11.1 ms / 61.1% / 7 | 12.8 ms / 57.2% / 11 |

Debug on the same runner: wheel scroll 65.4 ms input to frame (83.7 whole), 20 of 20 steps shifted; the card drag 126.9
ms (169.2 whole). The headless runs of the same job agree (1600x1000: 20 of 20 shifted, 19 from the layer, 10.0%
redrawn; 1028x749: 14.1%), and no step logged "not shifted". Still open on Windows: the Kanban board at the Tablet size
(the board scrolls sideways under the card and draws its lanes in one `OnRender`), and nothing measured at high DPI or on
a large window.


**Run 44668414750 at 9381c32: why wheel steps did not shift on Windows.** The traced runs (`Release-*-trace.err`)
show it for the Northwind orders grid, native at 1028x749 (Tablet profile) and headless at 1600x1000 alike:
`scroll_candidates=20, scrolled_frames=0, layer_frames=0`, 46.5% (native) and 95.2% (headless, whole frames) redrawn.
Every step was recognized as a scroll of the rows' viewport by 162 pixels (three rows of 54: the grid scrolls by
items, its `VirtualizingStackPanel` arranging each row container at its new place; each row is a candidate of the
same clipping ancestor, which the scroll handles like a content that moves as one), but `WPF NT scroll: viewport
93,275,894,414 by (0, -162) not shifted: 375990 px to redraw with the shift against 375990 px without`: the grid's
background (`MilDrawRectangle` 906x454.37 at 93,235, solid, snapped) was `not invariant` over the viewport, so the
whole shifted area was redrawn. Its bottom, 689.37, snaps onto 689, the viewport's last whole pixel; drawing gets
exactly 689 (the point is rounded to 1/256 pixel, 689.37109, and the snapping offset too, -0.37109), but the check
used the point unrounded, 689.37 - 0.37109 = 688.9989, short of 689 by more than its 1/1024 tolerance. The layout is
fractional on the runner because Inter, the dashboard's font, is not installed there (Segoe UI's metrics instead);
on Linux, with Inter, the viewport is 415 pixels high and the bottoms differ, so 18-19 of 20 steps copied from the
layer here all along. Fixed: the check rounds the edges as drawing does (`RenderWalker.FillsUniformly`, `DeviceEdge`).
`ScrollLayerTests.ItemScrolling_ShiftsRowsAndCopiesFromTheLayer` reproduces it on Linux (a background ending 0.37
pixels past a pixel boundary at the viewport's edge): before, 0 of 13 DataGrid frames that moved the rows shifted
them; now every one does, for a DataGrid and a ListBox with recycling and standard virtualization and an
ItemsControl with a StackPanel, with wheel steps and a thumb drag, and the steps copy from the layer.

Also from the trace, and changed:

- Header lines, column separators and the scroll bar's track were `not invariant` too: their conservative bounds
  (pen and antialiasing margins) reach 1 to 6 pixels into the viewport, although they end where it starts. Cheap
  (strips of 0 to 2 pixels), but now a rectangle or straight line whose exact device rectangle as drawn misses the
  viewport is not counted.
- What changed during a scroll was redrawn where it had been when that was in the strip the move uncovers (a row
  whose hover highlight went on as it scrolled up from the strip): every pixel of the viewport is shifted or in the
  strip (drawn or copied whole), so only what lies outside the viewport is redrawn there now. A wheel step under a
  still pointer: 160,000 to 108,000 pixels at 1028x749 (Linux).
- The board drag (Tablet profile, 7 of 23 frames whole, 61% redrawn on Windows): the frames drawn whole are the
  board's horizontal auto-scroll (the card reaches the right margin of the narrower board; the board draws its lanes
  in `OnRender`, so every record moves and the comparison gives up at 256 changed records): a true whole-board change.
  The partial frames were large because the dragged card's old and new places are each drawn from left of the first
  lane's rounded cards (exact antialiasing, above) and overlapped: two rectangles of about 105,000 pixels for a card of
  33,000. Overlapping rectangles are now drawn as one, and a frame whose rectangles, so extended, cover more than half
  of the window is drawn whole (cheaper: 17 ms whole against 24-68 ms for three such rectangles in the trace).
- The hover's 1041 ms maximum: confirmed to be the tooltip's show delay, not a stall. With the trace's per-step
  latencies, step 0 (the pointer onto the selected view's button, which shows no hover) had no frame of the main
  window; its first frame was the button's tooltip after its initial delay. The pointer now starts on the last button,
  so the first step ends that hover like every later round, and `main_latency_*` and `steps_without_main_frame` report
  the main window's frames.

Headless on Linux without the Inter font (hidden in a mount namespace, as on the Windows runner; the layout still
differs from the runner's, whose bottoms are fractional), Release, `--perf`, one run each, before (9381c32's renderer
with this harness) and after:

| Measurement | 1028x749 before | 1028x749 after | 1600x1000 before | 1600x1000 after |
|---|---|---|---|---|
| Wheel steps: candidates / shifted / from the layer | 20 / 20 / 19 | 20 / 20 / 19 | 20 / 20 / 18 | 20 / 20 / 19 |
| Wheel steps: redrawn | 20.4% | **14.1%** | 11.2% | **10.0%** |
| Wheel burst: redrawn (from the layer) | 20.5% (47%) | **16.2%** (49%) | 22.6% (15%) | **14.4%** (36%) |
| Board drag: whole frames, redrawn, render per frame | 7, 61.1%, 16.0 ms | 11, 57.2%, **11.5 ms** | 2, 32.7%, 20.4 ms | **0, 14.6%, 8.8 ms** |
| Hover: latency max | 35.4 ms | 7.9 ms | 35.0 ms | 48.0 ms |

On the Windows runner (run 44668414750, before): wheel steps 0 shifted of 20 candidates, 46.5% (native) and 95.2%
(headless) redrawn. The next `perf_only` run should show `datagrid_scroll_scrolled_frames` equal to
`scroll_candidates` (20) and `layer_frames` of 18-19 on the native backend and headless, about 10-20% redrawn, and
the new `HeadlessTablet` runs at 1028x749 alike; if not, its traced runs say why (`not shifted`, `not invariant`).

**Run 44643702544 at 1723f24** ("as slow as before" on the owner's PC; Release, dirty regions on, run 1 of 2, the
second agrees). What its files show and what changed since:

| Interaction (Release) | Windows: frames (whole) | Headless on the same runner: frames (whole) | Headless here (Linux) |
|---|---|---|---|
| Sidebar hover, 28 steps | 63 (28 "resized") | 29 (4) | 29 (3) |
| DataGrid row selection, 16 steps | 32 (16 "untracked") | 17 (3) | 17 (3) |
| DataGrid wheel, 20 notches | 59 (38 "untracked"), 46.8% redrawn, 0 from the layer | 21 (20 "large"), 95.2% redrawn, 0 from the layer | 21 (0), 10.8% redrawn, 19 from the layer |
| Kanban drag, 24 steps | 46 (23 "untracked", 7 "large") | 23 (0) | 23 (0) |

- **The window was not 1600x1000.** windows-latest has a 1024x768 screen: Windows shrank the window to the screen
  (about 771 kpx per main-window frame against 1600 headless), so the dashboard ran in its Tablet profile, where the
  sidebar's buttons have tooltips and the board spans more of the window (its 7 "large" frames are the Tablet
  layout's: headless at 1024x740 shows them too). `--perf` now writes the window's size, scale and profile
  (`window_*`).
- **One extra frame per input: a closed tooltip's target.** Each tooltip is a popup window with its own composition
  target. When the popup closed, the target's root was released on the channel, but its deletion on the out-of-band
  channel (where the target is created) waited for that channel's next commit, which comes when the next window is
  created. Meanwhile the target stayed in the partition without a root and drew a whole frame (its clear color) with
  every frame of the main window: the 16, 38 and 23 "untracked" frames (tiny, so the redrawn share stayed low), which
  also made `latency_ms` measure the popup's frame in some steps. Now the release is committed at once
  (`PlatformWindowTarget.ReleaseUCEResources`, as the creation is), and a target without a root draws its clear color
  once (`full_no_root`), never again (`RendererPerformanceTests.ClosedPopup_DrawsNoFramesWithTheMainWindow`). The
  hover's 28 "resized" frames were the tooltips' first frames (a new popup per button: legitimately whole, small),
  now counted as `full_first`. The hover's 1043 ms maximum latency is most likely the step whose pointer was already
  over its button: no hover change, so the first frame after it was the tooltip, after its initial delay.
- **Wheel scrolling never shifted pixels on Windows**, headless as well as native: every notch redrew the grid's
  viewport (95.2% headless: whole frames; 46.8% native: the viewport is under half of the smaller window). It is not
  a regression of the bitmap caches (cd1c872): 34684ba's 18-19 frames from the layer were measured on Linux, where this
  build still copies 18-19 of 21 (and every frame of the fling), and Motion's cache on the entering view is removed when the
  animation ends (`ScrollLayerTests.ScrollLayer_UsedInAViewThatEnteredWithMotion`). Select, hover and drag redraw
  exactly the same share on Windows as on Linux (25.1%, 14.6%, 27.1%), so layout and data are the same; what differs
  on Windows is the fonts (Inter falls back to Segoe UI), the timers and the clock. The cause was not established
  here (it was the fonts' fractional layout: run 44668414750, above). One way a viewport is redrawn whole on every scroll was found and fixed: a 1-pixel outline (a border) whose inner
  edge is at the viewport's edge counted as drawing into it whenever the viewport's edges lay on whole pixels (a pixel
  of margin for pens), so the viewport was redrawn whole and the layer never used (the test above, a DataGrid in a
  `Border` with padding, failed this way). The next Windows run tells the rest: `datagrid_scroll_scroll_candidates`
  against `datagrid_scroll_scrolled_frames` (no candidate: the rows did not move by whole pixels; candidates but no
  shift: the shift would not redraw less), `layer_released_*`, `layer_unpainted`, `cache_*`, and in
  `Release-Headless-trace.err` the lines after `[perf] datagrid_scroll` (`WPF NT scroll: viewport ... not shifted`,
  `not invariant: ...`, `moved whole/not exact: ...`, `layer: changed behind ...`).
- **What a whole frame costs on a large screen.** A window of 2560x1600 device pixels (a 1600x1000 window at 160%) has
  2.6 times the pixels of the headless 1600x1000 one, and whole frames cost in proportion; partial frames cost what
  changed. Whole frames are now reported with their reason, per window, per interaction.

Run 44482226959 at 1e4653e (`wpfnt-windows.yml` with `perf_only`, windows-latest, Northwind in a real window on the
native Windows backend, 1600x1000), with scrolling that shifts pixels and render data compared record by record.
"Full" is the same build with `WPFNT_DIRTY_REGIONS=0` (a whole redraw per frame). Medians of the first pass; the
second pass agrees within 1 ms in Release and 3 ms in Debug. This runner was faster than the one of the earlier run
(44436789970 at 6782747, kept below), so compare within a table.

| Interaction | Release full | Release dirty regions | Debug full | Debug dirty regions |
|---|---|---|---|---|
| Sidebar hover, input to frame | 8.9 ms | **1.5 ms** | 47.6 ms | **3.4 ms** |
| Sidebar hover, render per frame | 4.3 ms | **0.5 ms** (0.6% redrawn) | 53.7 ms | **1.1 ms** |
| DataGrid row selection, input to frame | 12.7 ms | **4.5 ms** | 34.1 ms | **21.7 ms** |
| DataGrid row selection, render per frame | 4.8 ms | **0.9 ms** (12% redrawn) | 29.7 ms | **6.1 ms** |
| DataGrid wheel scroll, input to frame | 14.7 ms | **10.1 ms** | 39.6 ms | 50.7 ms |
| DataGrid wheel scroll, render per frame | 5.2 ms | **2.2 ms** (32% redrawn) | 31.9 ms | **14.7 ms** |
| Kanban card drag, input to frame | 18.7 ms | **8.8 ms** | 76.9 ms | **54.9 ms** |
| Kanban card drag, render per frame | 8.8 ms | **3.5 ms** (61% redrawn) | 74.0 ms | **29.2 ms** |
| Allocated per frame (hover / scroll / drag) | 1.3 / 1.5 / 1.8 MB | 0.3 / 0.8 / 1.1 MB | 2.8 / 2.9 / 3.6 MB | 0.3 / 0.8 / 1.1 MB |
| View switch again (layout / composition) | 2.6 / 105 ms | 2.8 / 88 ms | 3.7 / 134 ms | 3.9 / 194 ms |
| First frame after start | 1.9 s | 3.6 s (2.0 s second pass) | 2.3 s | 2.3 s |

What the artifacts of this run show (the `windows-perf` files): on the native backend every interaction had about
twice the frames of the headless run (hover 56 against 27, row selection 60 against 16, wheel 80 against 50, the drag
46 against 23), and about half of them were drawn whole, while the share redrawn of the hover stayed at 0.6% (so those
whole frames were of a small window). The runner's real cursor stays where the window opened (centered, under the
cursor) and the system reports it to the window between the injected moves (when the capture or the window under the
cursor changes), so WPF most likely saw the pointer jump between the injected point and the real cursor: hover went
on and off, and the dragged card went back and forth between the two places, often more than half of the window apart
(61% redrawn, frames drawn whole). In Debug the wheel took four frames per notch with dirty regions (80 for 20
notches: the scroll, the hover change of the row under the pointer, and the same for the real cursor) but two with
whole redraws (40: slow frames let the changes join): the UI thread laid out and rendered twice as many frames per
notch, which, rather than the render data comparison (on the composition thread), is the most likely cause. Now:
`--perf` moves the system cursor with the injected pointer (`SetCursorPos`), a wheel step is one frame, and the
measurements report why frames were drawn whole and the average window size presented (`full_untracked`,
`full_resized`, `full_large`, `frame_area_kpx`). Not verified on Windows yet: the next `perf_only` run shows whether
the drag redraws its headless 27% there. A view shown again spends most of its time in its fade-in animation (Motion),
which redraws the view every frame until the renderer caches it (`BitmapCache`).

Earlier run 44436789970 at 6782747 (before scrolling shifted pixels):

| Interaction | Release full | Release dirty regions | Debug full | Debug dirty regions |
|---|---|---|---|---|
| Sidebar hover, input to frame | 23.1 ms | **5.0 ms** | 113.2 ms | **14.6 ms** |
| DataGrid row selection, input to frame | 26.8 ms | **10.3 ms** | 19.9 ms | 57.0 ms |
| DataGrid wheel scroll, input to frame | 31.2 ms | 23.1 ms | 17.4 ms | 47.2 ms |
| DataGrid wheel scroll, render per frame | 12.2 ms | 7.5 ms (48% redrawn) | 81.9 ms | 60.6 ms |

Presenting (copying to the window) takes under 0.3 ms.

## Next

- Windows: run 44826782156 got no frame from any resize step because the steps started from the asked 1600x1000, which
  the runner's screen had limited to 1028x749 (a measurement error); run 44844011296, with the steps from the actual
  size, has every whole-frame and resize step framed (numbers above). The trace-file check line was not reviewed yet.
- Whole frames: the damage pass and the culling bounds run on one thread before the bands (about a quarter of a whole
  frame); a resize could keep the last frame's pixels where the layout did not change (today it is drawn whole: the
  window's background and most of a star-sized layout change with the width).
- SDM: a rasterizer entry for axis-aligned rectangles off the pixel grid with exact-area coverage (today
  `FillAxisRectangle` declines them and they go through the polygon sweep: unsnapped backgrounds, borders at fractional
  scales), and for rounded rectangles (a rectangle's runs with only the corners swept); `BlendMask` taking a clip
  rectangle and a solid color without the caller cutting the mask; and the exact-area rasterizer folding what lies
  left of the clip onto a column outside it (as a coverage mask's margin did) so that rectangular clips need no
  "drawn from further left" redraws.
- Presenting without the copy: rendering into the DIB section on Windows (the frame is copied into it, 8 MB at
  1920x1080) once presentation and drawing no longer overlap.

- Windows: the next `perf_only` run should show the board drag without whole frames on the native backend and
  `HeadlessTablet` (`kanban_drag_full_frames=0`, `kanban_drag_scrolled_frames` equal to `kanban_drag_scroll_candidates`,
  about 7, 10-15% redrawn) and about 6% redrawn at 1600x1000, and the first `HeadlessHiDpi` numbers (1600x1000 at 2.0);
  a real high-DPI monitor is not measured (the runner's screen is 1024x768 at 100%).
- Startup: the Windows `perf_only` run should show the `startup_*` steps of every run and, in its "Startup" block,
  the native backend's first frame with the startup work against without it (expected: 0.5-1 s sooner from the second
  Release run on, the first one recording the JIT profile). Then ReadyToRun images per RID in the package (win-x64
  first), which would also halve the composition thread's first frame (its rasterizers run the JIT's first code);
  the theme dictionary and the elements' static constructors (0.6-0.8 s before the first window of a minimal
  application).
- Scroll layers: measure flings on Android and iOS devices (frame callbacks there drive WPF's frames; the layer is
  shared code but unmeasured on a phone); paint bands while frames are being composed when a continuous scroll leaves
  no idle time (another thread would need a snapshot of the tree); more than one layer per window; a layer for a
  viewport before its first scroll.
- Allocations per frame: layers limited to the dirty rectangle (padded by the effect), pooled polygons, paints and
  glyph masks.
- Exact antialiasing without drawing rectangles from further left: an SDM rasterizer whose clipped rows round as
  unclipped ones (horizontal scrolls would then need no redraw where shapes cross the viewport's left side, and could
  copy from a scroll layer).
- An incremental damage pass (only the changed subtrees and their ancestors) instead of a walk over every visible
  visual (about 1 ms in the Northwind Dashboard now that hidden views are skipped).
- A glyph cache whose composition is bit-identical to rasterizing the run at once (coverage spans united per row).
- View switches: the first time, creating the view and its layout (225-290 ms on the UI thread).
- Bitmap caches: re-render only the part of a cache that changed (today a change inside renders the whole cache and
  redraws the cached visual); `BitmapCacheBrush`; caches in visual brushes and `RenderTargetBitmap`; compositing a
  projected cache with a prefilter when it is reduced a lot (bilinear only today).
