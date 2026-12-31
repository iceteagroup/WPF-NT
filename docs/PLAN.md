# WPF NT — Plan

WPF "New Technology": the Windows Presentation Foundation running on **Linux, macOS, Windows, iOS and Android**, built
from the MIT sources of [dotnet/wpf](https://github.com/dotnet/wpf) with every native, Windows-only dependency replaced
by managed code and a thin platform layer.

This document is the master plan. It is based on a survey of dotnet/wpf (commit `dabd8c3` of `main`, November 2026; the import base is `release/10.0`,
section 9.1) and of System.Drawing.Managed (SDM 4.2, read-only). Facts and numbers quoted below
come from that survey; section 12 lists where to find them.

---

## 1. Goals and non-goals

### Goals

1. **Source compatibility.** An existing WPF application (XAML + C#) compiles against WPF NT with no code changes and
   runs on Linux, macOS and Windows; on iOS and Android it runs with an app-model shim (section 9.6).
2. **Binary compatibility (target).** Same assembly names (`WindowsBase`, `PresentationCore`, `PresentationFramework`,
   `System.Xaml`, …), namespaces and public API surface, so third-party WPF control libraries compiled against
   Microsoft's WPF load unchanged as long as they do not P/Invoke Win32. Validated by a spike in phase 0 (section 10,
   decision D3).
3. **Same pixels.** Rendering, layout and text match Microsoft WPF closely enough that a pixel diff against real WPF on
   Windows is the primary test oracle (section 8).
4. **Fully managed.** No native binaries of our own on any platform. The only native code we call is the operating
   system's own windowing, input, clipboard, accessibility and media APIs. This keeps NativeAOT, trimming, iOS and
   Android straightforward.
5. **Fast.** CPU rendering with dirty-region tracking on SDM's engine (which matches or beats SkiaSharp on the CPU in
   our benchmarks), parallel tile rendering, and a GPU path kept open behind an interface.
6. **Track upstream.** Changes to dotnet/wpf code stay small and documented, so fixes from Microsoft can be merged.
7. **The full WPF programming model.** Control composition (styles, control and data templates, lookless custom
   controls, `UserControl`s, content model, triggers, resources and themes) and advanced MVVM data binding (two-way
   and `UpdateSourceTrigger`, `INotifyPropertyChanged`/`INotifyCollectionChanged`, `ICommand`, converters and
   `MultiBinding`, `ICollectionView` filtering/sorting/grouping, validation with `IDataErrorInfo`/
   `INotifyDataErrorInfo` and error templates, `ElementName`/`RelativeSource`/`TemplateBinding`, `DataTrigger`s)
   work unchanged, because they are upstream WPF code above the layers WPF NT replaces. They are acceptance criteria
   with a dedicated test app (`tests/WPF-NT/Apps/MvvmDemo`).

### Non-goals (v1)

- The Visual Studio XAML designer and anything designer-related.
- `WindowsFormsHost` / `ElementHost` (WinForms interop) with the HWND-based upstream `WindowsFormsIntegration` (a
  prototype on top of winforms-nt, the managed Windows Forms, replaces it: see "WPF/WinForms interop" below and
  docs/INTEROP.md), `WebBrowser` (IE ActiveX), XBAP and PresentationHost,
  Rights Management (MsDrm), UI Automation **client** assemblies (`UIAutomationClient`,
  `UIAutomationClientSideProviders`), the WISP/PenImc stylus stack (the pointer stack is kept).
- `HwndHost`, `HwndSource` and other HWND APIs off Windows: they exist (for binary compatibility) and throw
  `PlatformNotSupportedException`.
- Real printing in v1 (`System.Printing` becomes a managed stub; XPS documents are kept).

---

## 2. How WPF is built today (what we are replacing)

```
PresentationFramework  controls, templates, layout, documents (PTS), editing (TSF)   738k lines C#
PresentationCore       visuals, DrawingContext, input, text formatting (LS), imaging  465k lines C#
WindowsBase            DependencyObject, Dispatcher, KeyInterop, packaging             78k lines C#
System.Xaml            XAML reader/writer — no native dependency                       42k lines C#
──────────────────────────────── native boundary ────────────────────────────────
wpfgfx_cor3.dll (WpfGfx, milcore)   composition engine + D3D9 + software rasterizer   ~390k lines C++ (MIT, dotnet/wpf)
DirectWriteForwarder                C++/CLI wrapper over DirectWrite                   ~24k lines C++/CLI (MIT, dotnet/wpf)
PresentationNative_cor3.dll         LineServices (LS) + PTS page layout + NL hyphen    CLOSED SOURCE, not in repo
WindowsCodecs (WIC), mscms          imaging and colour                                 Windows
user32/gdi32/imm32/msctf/ole32/…    windows, input, IME, clipboard, DnD, dialogs       Windows
UIAutomationCore                    accessibility                                      Windows
```

Key facts from the survey:

- **Rendering is not OpenGL.** It is D3D9 (plus a software rasterizer) inside milcore. PresentationCore talks to it only
  through the **DUCE channel**: 143 `MILCMD_*` command ids, 98 resource types, fixed-layout `Pack=1` structs
  (`Common/Graphics/Generated/wgx_commands.cs`), batched and committed to a render thread. All animations are evaluated
  on the UI thread; the render thread only receives values. This protocol is the seam we keep.
- **mcg** (MilCodeGen, `WpfGfx/codegen/mcg` in dotnet/wpf, `eng/WPF-NT/tools/mcg` here; ~30k lines of C#) generates both the managed resource classes and the
  native server's unmarshal/dispatch code from `Resource.xml`. We extend it to generate a C# server.
- **Text has two closed engines.** LineServices formats every wrapped, bidi or non-trivial line of `TextBlock` /
  `TextBox` (27 `Lo*` entry points, 31 callbacks into managed code); PTS lays out `FlowDocument` / `RichTextBox`
  (73 `Fs*` entry points, ~138 callback delegate types, ~150 callback implementations in `PtsHost`). Neither is in the
  repository. Even the managed `SimpleTextLine` fast path needs DirectWrite metrics and PresentationNative's Unicode
  classification tables.
- **Imaging is WIC all the way down.** Every `BitmapSource` is an `IWICBitmapSource*`; 109 WIC P/Invokes, mostly
  vtable thunks (`IWICxxx_Method_Proxy`), all in `UnsafeNativeMethodsMilCoreApi.cs`.
- **Win32 is concentrated.** The Win32 layer is in `Shared/MS/Win32/*`, compiled into WindowsBase and shared through
  `InternalsVisibleTo`. Top hotspots: `Window.cs` (8k lines), `KeyInterop.cs`, `HwndTarget.cs`, `SystemParameters.cs`,
  `HwndSource.cs`, `InputMethod.cs`, `TextStore.cs` (TSF), `Popup.cs`, `HwndMouseInputProvider.cs`.
- **Already portable:** System.Xaml (0 P/Invokes), BAML reader/writer, `System.Windows.Input.Manipulations`, the
  Dispatcher's priority queue, InputManager and devices, the whole layout/templating/binding system, and
  PresentationBuildTasks (the XAML markup compiler already runs on Linux inside the .NET SDK).

---

## 3. Core strategy

Four principles drive every design choice:

### 3.1 Keep the managed WPF sources; replace what is below them

All 1.3M lines of managed WPF stay. We replace the native components underneath and add a platform layer.

### 3.2 Shim at the P/Invoke boundary wherever the boundary is narrow

Where WPF calls a native component through a well-defined, narrow API, we **reimplement that API in C# with the same
signatures**, instead of changing its callers:

| Native component | Boundary kept | Managed replacement |
|---|---|---|
| milcore channel/resources | `MilChannel_*`, `MilResource_*`, `MilComposition_*`, `WgxConnection_*` + the DUCE byte stream | `WpfNt.Composition` (section 4) |
| milcore geometry utilities | `MilUtility_PathGeometryCombine/Widen/Outline/HitTest/…`, `ArcToBezier`, `GetTileBrushMapping`, `MIL3DCalcProjected2DBounds` | `WpfNt.Geometry`, ported from `WpfGfx/core/geometry` (section 4.6) |
| DirectWriteForwarder | the `MS.Internal.Text.TextInterface` classes (`Factory`, `FontCollection`, `Font`, `FontFace`, `TextAnalyzer`, …) | `WpfNt.Text` on SDM's OpenType/shaping engine (section 5.1) |
| PresentationNative LineServices | the 27 `Lo*` functions and the LS callback contract | managed line engine (section 5.2) |
| PresentationNative PTS | the 73 `Fs*` functions and the PTS callback contract | managed page/flow engine (section 5.3) |
| PresentationNative misc | `MILGetClassificationTables`, `Nl*` hyphenation | generated Unicode tables; TeX-pattern hyphenator |
| WIC / mscms | the `UnsafeNativeMethods.WIC*` static methods (same names, now dispatching to managed objects) | `WpfNt.Imaging` on SDM's codecs (section 6) |

Raw native pointers that cross these boundaries (`IDWriteFont*` in `MILCMD_GLYPHRUN_CREATE`, `IWICBitmapSource*`,
HWNDs in `MILCMD_HWNDTARGET_CREATE`, …) become `GCHandle` values: they fit the same pointer-sized fields, so **the DUCE
struct layouts do not change**.

The result: PresentationCore's composition, text and imaging code (hundreds of files) compiles and runs nearly unchanged.

### 3.3 Go above Win32 where the boundary is wide

Win32 windowing, input, IME and shell calls are too broad and too semantic to emulate. There we insert a **platform
abstraction layer (PAL)** of ~10 small interfaces (section 7) and rewrite the Win32-facing classes (`HwndSource`,
`HwndTarget`, the `Hwnd*InputProvider`s, `Window`, `Popup`, `SystemParameters`, …) against it. On Windows, a Win32 PAL
backend implements the same interfaces, so there is one code path everywhere.

### 3.4 Port WPF semantics from WpfGfx; use SDM for raw speed

dotnet/wpf is MIT: we read and port any of it. SDM is **read-only** for this project: we compile its engine sources from
a pinned commit and never modify them (section 11). The C++ is not kept in this repository (deleted in `c8afae0`
once ported): `WpfGfx/...` and `DirectWriteForwarder/...` in this document are paths under
`src/Microsoft.DotNet.Wpf/src/` of dotnet/wpf at tag `v10.0.15` (commit `5961b581c906478ff6de63dc83090bbd4e9a5d9e`,
branch `release/10.0`), the commit WPF NT's sources were imported from (section 13 has the links). Division of work:

- **From WpfGfx (ported to C# in WPF NT):** everything that defines *WPF behaviour*: composition, precompute and dirty
  regions, the render walk, geometry operations (Combine, Widen, Outline, area, hit test), the WPF stroker, brush span
  semantics (radial gradients with focus, spread methods, tile brush mapping), layers and opacity masks, BitmapCache,
  VisualBrush realization, Blur/DropShadow effects, glyph contrast/gamma tables.
- **From SDM (consumed as is):** the hot raster primitives: scanline coverage rasterizer (exact-area AA and aliased),
  8-bit premultiplied SIMD compositor, coverage masks, image sampling, pixel conversions, all codecs, OpenType parsing,
  TrueType hinting, GSUB/GPOS shaping, Unicode bidi/line-break/segmentation, glyph mask cache, memory pools.
- Where SDM lacks something (radial gradients, pad spread, layers, blur, vector booleans, some pixel formats, variable
  fonts, subpixel text), WPF NT implements it, ported from WpfGfx or written fresh, through SDM's extension contracts
  (`IPaintSource`, `ICoverageSink`, `IPathSink`, `PixelBuffer`).

---

## 4. Rendering: the managed composition engine

### 4.1 Architecture

```mermaid
flowchart TB
    subgraph ui ["UI thread"]
        vt["Visual tree"]
        rd["RenderData<br/>MILCMD_DRAW_* / PUSH_*"]
        anim["Animation clocks<br/>→ value resources"]
        duce["DUCE batch"]
        vt -- "Render()" --> duce
        rd --> duce
        anim --> duce
    end
    subgraph rt ["Render thread (per partition)"]
        comp["<b>WpfNt.Composition</b><br/>handle table → resource<br/>objects (mcg-generated<br/>C#), visual tree mirror"]
        pre["<b>Precompute</b><br/>bounds, dirty regions<br/>(port of uce/precompctx,<br/>dirtyregion)"]
        walk["<b>Render walk</b><br/>port of<br/>uce/drawingcontext"]
        backend["<b>IRenderBackend</b>"]
        sdm["<b>SdmBackend</b> (CPU,<br/>default)<br/>WPF stroker/brushes →<br/>SDM<br/>rasterizer/compositor"]
        gpu["<b>GPU backend</b><br/>later"]
        present["<b>IPlatformSurface.Present</b><br/>dirty rects (PAL)"]
        comp --> pre --> walk --> backend
        backend --> sdm --> present
        backend -.-> gpu -.-> present
    end
    duce -- Commit --> comp
```

### 4.2 Channel and transport

- Reimplement in C#: `MilConnection`, `MilChannel` (BeginCommand/AppendCommandData/EndCommand, CloseBatch, Commit,
  SyncFlush), the master/slave handle tables (`htmaster`/`htslave`), `CMilChannel`/`CMilConnection`, cross-thread and
  same-thread composition (`crossthreadcomposition.cpp`, `samethreadcomposition.cpp`), partitions and the partition
  thread, and the back channel (`MilMessage`: Caps, Presented, PartitionIsZombie, SyncModeStatus, BadPixelShader).
- Command structs are read in place from the batch buffer (`Unsafe.ReadUnaligned<T>` over the same `Pack=1` structs that
  PresentationCore writes) — zero copy, no serializer.
- Sync channels (used by `RenderTargetBitmap`) execute on the calling thread, exactly as `samethreadcomposition` does.
- Present throttling: the engine posts `Presented` messages paced by the platform's vsync source (PAL `IFrameClock`:
  CVDisplayLink/CADisplayLink, Android Choreographer, Wayland frame callbacks, X11 Present extension or a timer, DWM on
  Windows). `MediaContext`'s interlock logic is unchanged.

### 4.3 Resources: generated by mcg

- Add a C# server generator to mcg, alongside the existing C++ ones (`marshal_generated.cpp`,
  `generated_process_message.inl`, `generated_resource_factory.cpp`), producing:
  one class per resource type with `ProcessUpdate(command)`, handle resolution, change notification to dependents,
  and the dispatch switch.
- Hand-written behaviour (realization of brushes, geometry caches, effect math) lives in partial classes next to the
  generated ones, ported from `WpfGfx/core/resources` (201 files, 49k lines; port selectively).
- mcg and its template preprocessor `csp` are C#: make them run cross-platform with `dotnet run`.

### 4.4 Precompute, dirty regions and rendering

- Port `uce/precompctx.cpp`, `dirtyregion.cpp`, `graphwalker`, `RenderDataBounder`, `clipstack`: bounds, dirty region
  accumulation (WPF uses a small fixed number of dirty rectangles and merges them), and the decision to re-render.
- Port the render walk `uce/drawingcontext.cpp` (6k lines) and `resources/renderdata.cpp`: executes RenderData
  instructions (25 instructions: DrawLine/Rectangle/RoundedRectangle/Ellipse/Geometry/Image/GlyphRun/Drawing/Video,
  Push{Clip, OpacityMask, Opacity, Transform, GuidelineSet, Effect}, Pop, and the animated variants) against
  `IRenderBackend`.
- Guidelines and pixel snapping (`PushGuidelineSet`, `UseLayoutRounding`, `SnapsToDevicePixels`): port exactly; they
  matter for crisp WPF output.
- Status: dirty regions are implemented without a port of `precompctx`/`dirtyregion.cpp`
  (`Composition/DirtyRegions.cs`): changed resources reach the visuals that draw them (resolved references and
  lookups recorded while drawing), a damage pass records device bounds and transforms per visual, a few merged
  rectangles are redrawn clipped, effects grow them, large or uncertain changes redraw whole; partial frames are
  verified byte-identical to whole redraws (`WPFNT_DIRTY_REGIONS_VERIFY=1`) and presented partially. Changed children
  lists are compared with the last (only new, removed and reordered children redraw), new render data is compared
  record by record with the last (`RenderDataDiff`: only the records that differ redraw), and visuals that moved by
  whole device pixels inside a rectangular clip are scrolled: their pixels are shifted and only the uncovered strip
  and what changed or does not move with them is drawn (device polygons and snapping are rounded to 1/256 pixel
  relative to whole pixels so that shifted pixels equal a redraw). Culling and a glyph cache bound the cost of a
  frame by what is on screen and what changed. See [PERFORMANCE.md](PERFORMANCE.md).
  A transform's values (animated values, a `TransformGroup`'s members) record the transform as their dependent rather
  than the visual being drawn as their user, so an animated transform redraws only the transformed visual's old and new
  bounds, not its parent (Motion's hover animations, docs/MODERN.md#motion). `CacheMode`/`BitmapCache` (done): the
  visual's content and descendants are rendered once into a bitmap and composited while only its transform or opacity
  changes; changes inside it make the damage pass mark the cache out of date (redrawn where the visual was and is)
  instead of damaging the window; verification compares with a whole redraw that composites the same caches. A WPF
  NT projection transform carries a projective matrix for cached visuals (Motion's 3D flips). See
  [PERFORMANCE.md](PERFORMANCE.md).

### 4.5 The SDM backend (CPU)

`IRenderBackend` is a small immediate-mode interface: `FillGeometry`, `StrokeGeometry`, `DrawGlyphRun`, `DrawBitmap`,
`PushLayer(opacity, opacityMask, clip, bounds)`, `PopLayer`, `PushClip`, `SetTransform`, `Clear`. The SDM
implementation:

- **Geometry → polygons:** WPF flattening and **WPF's own stroker** (ported from `geometry/strokefigure.cpp`,
  `cpen`) so stroke output (dash phase, caps on each dash, line joins, miter limit) matches WPF exactly; the resulting
  polygons go to SDM's `Rasterizer` (exact-area AA; aliased for `EdgeMode.Aliased`).
- **Brushes → `IPaintSource`:** solid; linear and radial gradients with `GradientOrigin`, `SpreadMethod`
  Pad/Reflect/Repeat, `ColorInterpolationMode` sRGB/ScRGB, `MappingMode` (ported from WpfGfx `sw/brushspan` and the
  gradient realizer); `ImageBrush`/`DrawingBrush`/`VisualBrush` via tile brush mapping (`TileBrushUtils`,
  `MilUtility_GetTileBrushMapping`) over SDM's `TexturePaint`/`ImageSampler`; `BitmapScalingMode` mapped to SDM
  interpolation modes (Fant ≈ high-quality area averaging).
- **Layers:** group opacity, opacity masks and geometry clips as pooled premultiplied layers sized to the visible
  dirty area; coverage masks from SDM's `CoverageMask`/`RasterClip`.
- **Effects:** `BlurEffect` (Gaussian and Box kernels, `KernelType`, `RenderingBias`) and `DropShadowEffect` ported from
  WpfGfx `resources/BlurEffect.cpp` and `DropShadowEffect.cpp`; `ShaderEffect` in section 4.7.
- **Caches:** `BitmapCache` (done: `Composition/BitmapCaches.cs`, `RenderWalker.Cache.cs`, a managed counterpart of
  `uce/VisualCache*`), `BitmapCacheBrush` (open), VisualBrush intermediates (port of `BrushIntermediateRealizer`).
- **Parallelism:** dirty regions are split into tiles rendered in parallel, each worker with its own SDM context (SDM's
  contract is one buffer per thread; its fonts and caches are thread-safe for reads).
- **Present:** the window's back buffer is a `PixelBuffer` the PAL can copy out without conversion (XShm / `wl_shm` /
  `CALayer.contents` via IOSurface / `ANativeWindow_lock` / DIB section + `UpdateLayeredWindow` or swap chain on
  Windows), only for dirty rectangles. `AllowsTransparency` windows use per-pixel alpha presentation where the platform
  supports it.

### 4.6 Geometry utilities (managed `MilUtility_*`)

Port `WpfGfx/core/geometry` (60 files, 42k lines of pure algorithms) to `WpfNt.Geometry`: flattening
(`bezierflattener`), widening (`strokefigure`), boolean operations (`scanner`, `Boolean`, `ExactArithmetic`,
`LineSegmentIntersection`), area, point-at-length (`AnimationPath`), bounds, hit testing, arc-to-Bézier. These back
`Geometry.Widen/Combine/GetOutlinedPathGeometry/GetArea/FillContains/StrokeContains/Bounds`, path animations and the
renderer itself, with WPF-identical results (hit testing and bounds depend on them).

### 4.7 ShaderEffect

WPF shader effects carry D3D `ps_2_0`/`ps_3_0` bytecode. Plan:

1. A bytecode decoder plus a SIMD interpreter (`Vector128/256<float>`, one span of pixels per call) — runs everywhere,
   including iOS NativeAOT where there is no JIT.
2. A translator from bytecode to IL (`DynamicMethod`) for JIT platforms.
3. A GPU translation (to SPIR-V/MSL) only if a GPU backend is added.

WpfGfx's `fxjit` (x86 code emitter) is a reference for semantics only.

**Status (November 17, 2026): step 1 done.** `Rendering/Shaders/ShaderProgram.cs` decodes the token stream (version,
instruction, destination/source parameter, comment and `dcl` tokens; `def`/`defi`/`defb`; swizzles, write masks,
source modifiers, saturate, relative addressing `c[aL + n]`, predication) for `ps_2_0`, `ps_2_x` and `ps_3_0`;
`ShaderInterpreter.cs` runs it over blocks of 16 pixels (8 x 2, so `dsx`/`dsy` are differences within 2x2 quads), each
instruction evaluated for the whole block with `Vector<float>`, dynamic flow control (`if`/`ifc`/`else`, `loop`/`rep`
with `aL`, `break`/`breakc`/`breakp`, `call`/`callnz`/`ret`, `setp`, predicated writes) with per-pixel execution masks,
`texkill`, `texld`/`texldp`/`texldb`/`texldl`/`texldd` (no mipmaps: lod and gradients do not change the sample). No code
is generated at run time, so the same path runs under NativeAOT and on iOS; the IL translator (step 2) is not needed
for correctness and is not written.

`Composition/Resources/ShaderEffectResources.cs` holds `PixelShader`, `ImplicitInputBrush` and `ShaderEffect`
(milcore's `CMilShaderEffectDuce`): the effect's intermediate is the visual's content bounds grown by the per-side
padding, never cut to the visible area (texture coordinates span it); float, int and bool registers come from the
dependency properties, `DdxUvDdyUvRegisterIndex` receives (1/width, 0, 0, 1/height); sampler `s#` is the implicit input
or a brush (`ImageBrush`, `VisualBrush`) rendered over the intermediate; constants defined in the shader win. The
semantics are milcore's software path (fxjit, what `RenderTargetBitmap` uses): texture coordinates at each pixel's
top-left corner, nearest-neighbor sampling for `Auto` and `NearestNeighbor` (rounding to the nearest texel), bilinear for
`Bilinear`, clamped addressing, the output clamped and rounded to bytes and composited premultiplied (saturating when
the shader outputs more color than alpha). An invalid shader draws the content without the effect. Differences from
WPF: `ps_3_0` shaders also run where milcore's software path skips them (WPF renders them only on the GPU), and
`ShaderRenderMode` is ignored; the effect is applied in device space, so under a rotation or skew the texture
coordinates follow the device-aligned bounds (milcore applies effects in the visual's scaled local space). Tests:
`EffectsAnd3DTests.ShaderEffect_*`; fidelity scenes `shadereffect-*` (section 8.1).

### 4.8 3D (`Viewport3D`)

A software triangle rasterizer (perspective-correct texturing with WPF's brush-as-material model, Gouraud lighting
matching WPF's fixed-function lights, z-buffer, edge antialiasing as WPF does). Late phase; the GPU backend, if built,
would take this over.

**Status (November 17, 2026): done.** `Composition/Resources/Media3DResources.cs` holds the 3D resources (`Visual3D`,
`Model3DGroup`, `GeometryModel3D`, `MeshGeometry3D`, ambient/directional/point/spot lights, diffuse/specular/emissive
materials and `MaterialGroup`, perspective/orthographic/matrix cameras, translate/scale/rotate/matrix 3D transforms and
groups, axis-angle and quaternion rotations, animated `Point3D`/`Vector3D`/`Quaternion` values); `Viewport3DVisual`
commands go to `VisualResource`. `Composition/Viewport3DRenderer.cs` follows milcore's software 3D path (its 3D
reaches Direct3D's RGB rasterizer with WPF's own lighting): per-vertex lighting on the CPU in camera space as
`CMILLightData::GetLightContribution` (sRGB colors, N.L with reflected normals for back faces, range and attenuation
`1 / max(a0 + a1 d + a2 d², 1)`, spot cones with cos(angle / 2), specular half vectors toward the camera), normals
generated per vertex when the mesh has none, 8-bit vertex colors interpolated with perspective correction, materials as
passes (the back material first, then the front one, a group flattened in order; diffuse passes blended over, specular
and emissive added, saturating), brushes realized as textures over the bounding box of the texture coordinates (an
image brush at the image's resolution, others at the mesh's projected size) and sampled bilinearly, a depth buffer,
near/far clipping in camera space (homogeneous for a `MatrixCamera`), pixel centers and the top-left fill rule. Like
WPF, `RenderTargetBitmap` renders 3D aliased (milcore's software path has no multisampling) and windows multisample it
4x (WPF on the GPU). `Viewport2DVisual3D` draws its visual through the visual brush PresentationCore puts on the
material; 3D hit testing (`VisualTreeHelper.HitTest` with a point on a `Viewport3D` or `RayHitTestParameters`) is
upstream's managed code and works. Not yet: transparency sorting is the order of the models (as in WPF), no mipmaps
(minified textures alias as in WPF's software path), `RenderOptions.EdgeMode` does not turn multisampling off. Tests:
`EffectsAnd3DTests.Viewport3D_*`, `Viewport2DVisual3D_*`; fidelity scenes `viewport3d-*`.

### 4.9 GPU backend (optional, later)

Not required for v1. The design keeps the door open: `IRenderBackend` is backend-neutral, and BitmapCache layers map
naturally to GPU textures (CPU-rasterize content, GPU-composite layers, as browsers do). A decision is taken after phase
3 using real frame-time measurements at 4K (section 8.4).

**Status (rendering fixes, ROADMAP wave 1).** Tests: `tests/WPF-NT/Modern/Core/RenderingFixesTests.cs`.
- Animated transforms: a transform resource keeps its command and computes its matrix when read, from the value
  resources its `h*Animations` handles name (the UI thread updates only those every frame), so storyboard animations of
  `RenderTransform.(TranslateTransform.X)`, `(RotateTransform.Angle)`, `(ScaleTransform.ScaleX)`, skew and matrix
  transforms are drawn, in templates and in transform groups. The render data instructions of `DrawingContext`'s
  overloads with animation clocks (`DrawLine/Rectangle/RoundedRectangle/Ellipse` animate) are drawn too.
- Hit testing through effects: elements with a `DropShadowEffect` (buttons, template parts with a shared frozen
  effect, cards in transparent popups) receive clicks; the failure seen while building the mobile themes did not
  reproduce, and the tests guard it.
- Glyph outlines: `MilGlyphRun_GetGlyphOutline` decomposes the glyph with SDM's `OpenTypeFace.DecomposeGlyph` into
  serialized path data (bold and oblique simulations as the renderer draws them; sideways glyphs rotated with vertical
  metrics, centered across the baseline), so `GlyphRun.BuildGeometry`, `FormattedText.BuildGeometry` and
  `GlyphTypeface.GetGlyphOutline` work.
- Geometry: `MilUtility_GetPointAtLengthFraction` (milcore's `CAnimationPath` semantics: figures' lengths add up, closed
  figures include their closing segment, Bézier arc length by Gauss–Legendre quadrature, analytic tangents) behind
  `PathGeometry.GetPointAtFractionLength` and the `*AnimationUsingPath` classes; `MilUtility_PathGeometryHitTestPathGeometry`
  (areas of both fills and of their intersection, exact on the flattened polygons) behind
  `FillContainsWithDetail`/`StrokeContainsWithDetail` and `VisualTreeHelper.HitTest` with `GeometryHitTestParameters`.
- `MILFactoryCreateSWRenderTargetForBitmap`: `RenderTargetBitmap.Clone()` renders into the cloned bitmap.
- `MIL3DCalcProjected2DBounds` (the box's edges clipped to the near and far planes, as milcore does): a `Viewport3D`'s
  2D bounds and `GeneralTransform3DTo2D.TransformBounds`, so windows with 3D content lay out and hit-test (3D content
  is drawn by the software rasterizer of section 4.8).
- Media (`MILMedia*`, `MILFactoryCreateMediaPlayer`, `MILCreateEventProxy`, `MilResource_SendCommandMedia`): a
  managed media player over the platform layer's `IPlatformMedia` (`Interop/MilCore.Media.cs`, `Media/MilMediaPlayer.cs`);
  the composition draws its frames (`TYPE_MEDIAPLAYER`, `TYPE_VIDEODRAWING`, `MilDrawVideo`). See docs/MEDIA.md.
- Entry points still stubbed (`Interop/MilCore.Stubs.cs`, 17), none reachable from ordinary 2D apps:
  `InteropDeviceBitmap_*` (`D3DImage`) and `MilVisualTarget_*Hwnd`, `MILUpdateSystemParametersInfo` (Win32 `HwndTarget`
  only); the render-time glyph cache commands
  (`MilGlyphCache_*AtRenderTime`, `MilGlyphRun_SetGeometryAtRenderTime`) and `MilCreateReversePInvokeWrapper`/
  `MilReleasePInvokePtrBlocking`, which no PresentationCore code calls; the `IWICColorContext` getters (WPF NT creates
  no color contexts yet: `WICCreateColorContext` is a stub, so `BitmapFrame.ColorContexts` is empty).

---

## 5. Text

### 5.1 Fonts and shaping: replace DirectWriteForwarder

Reimplement the `MS.Internal.Text.TextInterface` types (about 20 classes: `Factory`, `FontCollection`, `FontFamily`,
`Font`, `FontFace`, `FontFile`, `FontFileLoader`, `LocalizedStrings`, `TextAnalyzer`, `ItemProps`, metrics structs and
enums) with the same shapes, so its 25 consumers in PresentationCore stay unchanged. Built on SDM's engine:

| Need | Source |
|---|---|
| Font files, collections, TTC/WOFF/WOFF2, tables, cmap, metrics, names | SDM `Text/OpenType` |
| Glyph outlines (`GlyphTypeface.GetGlyphOutline`, `MilGlyphRun_GetGlyphOutline`) | SDM `OpenTypeFace.DecomposeGlyph` → WPF geometry |
| Hinting for `TextFormattingMode.Display` / GDI-compatible metrics | SDM TrueType interpreter |
| Itemization (scripts, number substitution) | SDM `ScriptRuns` + WPF's own `ItemizerHelper` logic |
| Shaping (`GetGlyphs`, `GetGlyphPlacements`) | SDM `TextShaper` (GSUB/GPOS, Arabic, Hebrew, Indic, USE) |
| Bidi | already managed in WPF (`TextFormatting/Bidi.cs`) |
| Font fallback | already managed in WPF (composite fonts, `TypefaceMap`) — needs new per-platform `.CompositeFont` maps |
| System font discovery | SDM `FontDirectories` (fontconfig dirs, macOS, Windows), plus iOS/Android directories |
| Unicode classification tables (`MILGetClassificationTables`) | generated from UCD (tooling like SDM's table generators, written in WPF NT) |
| Font subsetting (`GlyphTypeface.ComputeSubset`, XPS) | port DWF's `TrueTypeSubsetter` (C++ → C#) |

Glyph rendering: `MILCMD_GLYPHRUN_CREATE` carries a `GCHandle` to our font face. The renderer draws glyph runs through
SDM's `GlyphMaskCache` (grayscale AA, subpixel-position buckets) with WPF's text contrast/gamma tables
(`common/` in WpfGfx). `TextRenderingMode.ClearType` renders grayscale in v1; subpixel ClearType-style rendering is a
later work item (it only applies to opaque, axis-aligned text, as in WPF).

Gaps to fill in WPF NT (SDM read-only): variable font instances (gvar/HVAR/CFF2 blend), colour fonts (COLR/CPAL —
needed for emoji), and any shaping gaps the conformance tests reveal.

### 5.2 Line layout: a managed LineServices

`TextBlock`, `TextBox`, `FormattedText` and every flow-document line go through `TextFormatter` →
`FullTextLine` → LineServices. We **keep** `FullTextLine`, `TextStore`, `LineServicesCallbacks` (3.5k lines) and the
callback contract, and implement the 27 `Lo*` entry points in managed code:

1. Line formatting: run fetching through `FetchRunRedefined`, glyph formatting through `GetGlyphsRedefined` /
   `GetGlyphPositions`, breaking (UAX #14 via SDM's `LineBreaker`, plus WPF's break rules), tabs, inline objects
   (`InlineFormat`/`InlineDraw`), bidi reordering, break records, cp↔point queries, `EnumLine`, `DisplayLine`.
2. Justification (compression/expansion callbacks) and hyphenation hooks.
3. Optimal paragraph breaking (`LoCreateBreaks`, penalty module; Knuth–Plass style) — used by flow documents.

The contract is fully visible in the C# declarations (`LineServices.cs`, structs and delegates) and in the callbacks'
behaviour. LS internals are closed, so the semantics are derived from the contract and verified against real WPF
(line breaks, widths, caret positions; section 8.3). A phase-0 spike validates this approach on a subset before the
full investment. Fallback, if the contract proves too opaque: extend `SimpleTextLine` into a complete managed
`TextLine` and bypass LS.

**Status.** The managed LineServices exists (`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/LineServices/`, the `Lo*` imports of
`LineServices.cs` forward to it). Lines go through WPF's own routing again: `SimpleTextLine` for what it handles
upstream, `FullTextLine` + `TextStore` + `LineServicesCallbacks` (unchanged) over the managed engine for the rest:

- Formatting (`LsLine`): runs fetched with `FetchRunRedefined` (text, tabs, inline objects, hidden text, reverse-object
  escapes for bidi levels, paragraph and line separators); unshaped runs measured with `GetRunCharWidths`, glyph-based
  runs shaped in groups (`FInterruptShaping`) with `GetGlyphsRedefined`/`GetGlyphPositions`; inline objects formatted
  at their pen position (`InlineFormat`); left, right, center, decimal and incremental tabs (`LoSetTabs`).
- Breaking: UAX #14 opportunities (SDM's `LineBreaker`) over the line's text, inline objects' break conditions, the
  last opportunity that fits without trailing spaces; wrap with overflow (`fFmiForceBreakAsNext`), emergency breaks at
  cluster boundaries, `BreakAlways` (character trimming), `MinMax`, forced line lengths (`ccpLim`); a glyph run cut by
  the break is shaped again. Inter-word justification (`fJustify`) of lines that end at a break opportunity.
- Bidi: TextStore's levels (WPF's bidi analysis, now applying directional controls in the text) become nested reverse
  objects (sublines in the opposite direction); display, enumeration (`EnumText`/`EnumTab`, `GetIndexedGlyphRuns`) and
  the queries (`LoQueryLineCpPpoint`/`LoQueryLinePointPcp`: sublines and text cells, a cell per glyph cluster) follow
  LineServices' conventions (positions at each run's logical start, x growing leftwards in right-to-left lines), so
  hit testing, caret stops by cluster, `GetTextBounds` and selection work through WPF's code.
- Display: `DrawGlyphs`/`DrawTextRun`, `InlineDraw`, then underline and strikethrough per run (not under trailing spaces).
- Shaping (`TextAnalyzer.GetGlyphs`/`GetGlyphPlacements` over `OpenTypeShaper`, SDM's shaping engine with a feature
  list): DirectWrite's default features (`liga`, `clig`, `calt`, `rclt`, `kern`, `dist` plus the script's), or the run's
  `Typography` features when it has them; mirrored glyphs at odd levels; clusters never split a grapheme cluster.
  Number substitution: runs with digits get the number culture's native digits (Traditional/NativeNational).
- Font fallback on the full path: `TypefaceMap` sends characters no family has to `FontFallback` (installed fonts).
- Optimal paragraph (`LoCreateParaBreakingSession`/`LoCreateBreaks`): one greedy break per call (no Knuth–Plass yet).

Tests: `tests/WPF-NT/Modern/Core/LineServicesTests.cs` (inlines, hyperlink click, access keys, InlineUIContainer, tabs,
multi-run hit testing, combining marks, kerning, ligatures, number substitution, justification, wrapping, trimming) and
the bidi tests. The relaxed simple line (`SimpleTextLine.Bidi.cs`, `ShapedText.cs`) stays behind the AppContext switch
`WpfNt.Text.DisableManagedLineServices`.

Autonumbering markers (`fFmiAnm`, list bullets and numbers of flow documents) are formatted from `LscpFirstMarker` at
the line's left, the main text starting at the tab stop after them. Trimming: `FullTextLine.Collapse` reformats over
the engine (`BreakAlways` for character ellipsis) and reports `HasCollapsed` and the collapsed range, as
PresentationFramework's callers assert.

Not yet: hyphenation (`Hyphenate`/`GetPrev/NextHyphenOpp` are never called), tab leaders, optimal (Knuth–Plass)
paragraph breaking and the compression/expansion callbacks (`lskjFullMixed`), East Asian breaking rules beyond UAX #14 (kinsoku), vertical
text; bidi levels come from WPF's analysis (resolved from the line start with look-ahead, no isolates), as with
Microsoft's WPF. Text conformance against real WPF (section 8.3) is still to be measured.

### 5.3 Flow documents: a managed PTS

PTS powers `FlowDocument`, `RichTextBox`, `FlowDocumentScrollViewer/Reader/PageViewer` and tables, figures, floaters.
Same approach: keep the 40k-line `PtsHost` client and implement the `Fs*` API in managed code (pages, sections,
tracks, columns, subpages, floats and obstacles, break records, incremental update, bottomless pages, column
balancing, table and figure handlers). This is the largest single text item; it is scheduled after the core controls
(phase 4). `RichTextBox` is common in business applications, so it is not optional for v1.0.

Status: the managed PTS is in `src/Microsoft.DotNet.Wpf/src/PresentationFramework/WpfNt/PtsHost` (`MS.Internal.WpfNt.Interop.Pts`; `Pts.cs`
forwards the 61 `Fs*` entry points to it). It formats bottomless pages (FlowDocumentScrollViewer, RichTextBox) and
finite pages with break records (FlowDocumentPageViewer, FlowDocumentReader, the document paginator): sections,
columns, tracks of paragraphs, page and column breaks, text paragraphs line by line through the client's `FormatLine`
(WPF's TextFormatter), margin collapsing through the client's margin collapsing states, container paragraphs (Section,
List, ListItem) as subtracks, BlockUIContainer as an in-flow floater, tables (the client's table handler: rows and
cells as subtracks, breaks between rows), floaters and figures as page obstacles that following lines wrap around. It
answers the page/section/track/paragraph/line queries the client renders and hit-tests with. Updating a one-column
bottomless page keeps the result of the unchanged paragraphs (moved when the ones above change height) and formats
only the changed ones, so typing in a long RichTextBox document stays fast; other updates format the page again.
Simplified: floaters and figures are placed on a single line's obstacle (no tight wrap, no move to the next column or
page), no column balancing, no optimal paragraph (LineServices' penalty module). Without the managed LineServices, list
markers are drawn by `ListMarkers` and decorated inlines are flattened into their text runs. Tests:
`tests/WPF-NT/Modern/Core/FlowDocumentTests.cs`, `RichTextBoxTests.cs` (snapshots under
`artifacts/snapshots/modern/FlowDocument` and `RichTextBox`).

### 5.4 Other text services

- **Hyphenation:** TeX hyphenation patterns (permissively licensed sets per language).
- **Spell checking:** PAL `ISpellChecker` — Hunspell (managed port or `WeCantSpell.Hunspell`, MIT) on Linux,
  `NSSpellChecker` on macOS, `UITextChecker` on iOS, `SpellCheckerSession` on Android, Windows spell checker on Windows.
- **Find (NLS):** `FindNLSString`/`GetStringTypeEx` → `CompareInfo` and .NET's globalization (ICU).

### 5.5 Text input (IME) and editing

`TextBox`/`RichTextBox`/`PasswordBox` draw everything themselves (caret, selection, composition underline) — no native
controls. The bridge is input only: PAL `ITextInputMethod` (section 7) is driven by a new platform-neutral
`TextInputHost` in PresentationFramework that replaces `TextStore` (TSF `ITextStoreACP`) and `ImmComposition` (IMM32)
off Windows, reusing their editing logic: composition start/update/commit, surrounding text, caret and candidate
rectangle, input scope. Backends: IBus/Fcitx (D-Bus) and XIM on X11, `text-input-v3` on Wayland,
`NSTextInputClient` on macOS, `UITextInput` on iOS, `InputConnection` on Android, TSF on Windows (existing code).
Mobile adds soft-keyboard show/hide with scroll-into-view, and selection handles/magnifier drawn by WPF as adorners.

---

## 6. Imaging

Keep `System.Windows.Media.Imaging` and replace WIC underneath by keeping the call shape:

- `UnsafeNativeMethods.WICBitmapSource.CopyPixels(handle, …)`, `WICImagingFactory.CreateBitmapFromMemory(…)`,
  `WICFormatConverter.Initialize(…)` and the other ~110 static entry points stay, but now dispatch to managed objects
  behind the `SafeMILHandle` (a `GCHandle`), implementing a managed mirror of the WIC object model:
  `ManagedBitmapSource` (CopyPixels, GetSize, GetPixelFormat, GetResolution, GetPalette), `Bitmap` + lock,
  `FormatConverter`, `Scaler`, `Clipper`, `FlipRotator`, `ColorTransform`, `Palette`, decoders/encoders, metadata
  query reader/writer, component info.
- **Codecs:** SDM's BMP, PNG, JPEG, GIF, TIFF, ICO, WebP decoders/encoders. WPF's `WmpBitmapDecoder` (JPEG XR) is
  missing — decide (D9): drop or write a JPEG XR decoder.
- **SVG (done, [SVG.md](SVG.md)):** SVG and SVGZ decode like PNG through every WPF path (recognized by content after
  the raster formats), with SDM's SVG engine and `SvgImage` (SDM's library layer, from the SystemDrawing-NT package). The frame is vector-backed: `PixelWidth`/`Height` are the intrinsic size at 96 dpi and pixel
  reads get that raster, while the renderer redraws the document at the device size of each draw (cached per size), so
  SVG stays sharp under any transform and DPI. Tinting (`WpfNt.Imaging.Svg`) of SVG images is SDM's
  (`SvgImage.TintColor`; WPF NT applies the tint's alpha as opacity), of raster images WPF NT's. SDM's safe defaults apply (no external
  resources or entities, `SvgLimits`).
- **Pixel formats:** all 26 WPF `PixelFormats`. SDM covers the 8-bit ones; WPF NT adds converters for Rgb24, Gray2/4/8,
  BlackWhite, Gray16, Gray32Float, Rgb48/Rgba64/Prgba64 (WPF channel order and gamma), the 128-bit float formats,
  Cmyk32, Bgr101010, Indexed2. `PixelFormat.cs` gets a managed format table instead of `WICPixelFormatInfo`.
- **Metadata:** `BitmapMetadata` query language over EXIF/XMP/IPTC (SDM provides EXIF property items; XMP/IPTC
  parsing added in WPF NT).
- **Colour management:** v1 is sRGB pass-through with embedded profiles preserved; a managed ICC engine (matrix/TRC and
  LUT profiles) for `ColorConvertedBitmap` and `Color.FromProfile` follows.
- **Other:** `WriteableBitmap` (replace `MILSwDoubleBufferedBitmap` with a managed double buffer + dirty rects),
  `RenderTargetBitmap` (sync channel + SDM backend), `BitmapImage` downloads (`HttpClient` + a managed cache instead of
  WinInet), `InteropBitmap` (Windows only).

---

## 7. Platform abstraction layer (PAL)

### 7.1 Interfaces

A new assembly `WpfNt.Platform.Abstractions` (public types, `EditorBrowsable(Never)`), referenced by WindowsBase,
PresentationCore and PresentationFramework:

| Interface | Replaces | Contents |
|---|---|---|
| `IPlatformDispatcher` | message-only HWND, `PostMessage`, `SetTimer`, `MsgWaitForMultipleObjectsEx`, `GetMessage` loop | run loop, nested frames, `Wake(foreground)`, one-shot deadline timer, `IsInputPending`, native event pre-filter hook (replaces `ComponentDispatcher`/`MSG`), async-modal capability flag |
| `IWindowingPlatform` / `IPlatformWindow` | `HwndSource`, `HwndWrapper`, `Window`'s Win32 calls, `Popup` windows | create (top-level, popup/menu/tooltip, dialog, owner), bounds in device/logical units, state, show/activate, decorations or custom chrome with hit-test callback, move/resize drag, transparency, whole-window opacity (`SetOpacity`: `Window.Opacity` without `AllowsTransparency`, Motion's window animations), title/icon, events (resize, move, activate, close, DPI change, expose) |
| `IPlatformSurface` + `IFrameClock` | `HwndTarget`, milcore present, DWM timing | back buffer, present dirty rects, vsync ticks |
| `IScreens` | `MonitorFrom*`, `GetMonitorInfo`, DPI utilities | monitors, work areas, scale factors, change events |
| `IInputSource` | `Hwnd{Mouse,Keyboard,Pointer,Stylus,AppCommand}InputProvider`, `KeyInterop` | raw mouse/keyboard/text/pointer/touch/pen reports (WPF's `Raw*InputReport` shapes), per-platform key-code → `Key` maps, capture |
| `ICursorFactory` | `Cursor` (LoadCursor/LoadImage) | standard cursors, cursors from .cur/.ani/png, set, position |
| `ITextInputMethod` | TSF, IMM32 | section 5.5 |
| `IClipboard`, `IDragDrop` | OLE clipboard, `DoDragDrop`, `RegisterDragDrop` (`System.Private.Windows.Core`) | formats bag (text, HTML, RTF, PNG/bitmap, files, custom MIME), async, drag source/target |
| `IPlatformDialogs` (done: section 7.6) | `IFileDialog`, `MessageBox` | open/save/folder pickers, message box; task-based (a nested frame runs while they are open) |
| `ISystemSettings` | `SystemParameters`, `SystemColors`, `SystemFonts`, uxtheme, registry theme keys | metrics, colours (incl. accent), fonts, light/dark/high contrast, animation/reduced motion (`ReduceMotion`, read by Motion), change events |
| `IPlatformMedia` (`WpfNt.Platform.Media`, done: docs/MEDIA.md) | WMP/EVR (milcore's media), winmm for `SoundPlayerAction` | Media Foundation (Windows), GStreamer (Linux), AVFoundation (Apple), `android.media.MediaPlayer` (Android), a fake player (headless); `IPlatform.Media`, `PlatformMedia` selection |
| `IPlatform.PlaySystemSound` (done: docs/FEATURES.md, "System sounds") | user32's `MessageBeep` (`System.Media.SystemSounds`, menu mode, Ribbon key tips, Windows Forms in WPF) | `PlatformSystemSound` (beep, hand, question, exclamation, asterisk: the `MB_*` types), false where the platform has none; WPF and the Win32 compatibility layer call `PlatformSounds.Play`/`MessageBeep` |
| Optional: `IAccessibilityBridge`, `ISpellChecker`, `IShellIntegration` | UIA provider side, Windows speller, taskbar/jump lists | per platform; no-op where unsupported |

### 7.2 Backends

| Backend | Windowing / input | Surface | Text input | Clipboard / DnD | Notes |
|---|---|---|---|---|---|
| **Headless** | virtual | in-memory | scripted | in-memory | tests, CI, server-side rendering |
| **X11** (`WpfNt.Platform.X11`, **working**, the default on X11 sessions) | Xlib via `LibraryImport` (ICCCM/EWMH top-level windows, override-redirect popups), one X connection and poll loop per dispatcher thread; XInput 2 (smooth scrolling) and core input; RandR monitors, XSETTINGS | MIT-SHM `XShmPutImage` (`XPutImage` without it); Present later | XKB keys; XIM (IBus/Fcitx through their XIM frontends, or Xlib's compose), on-the-spot compositions shown in place | `CLIPBOARD` and `PRIMARY` (text, HTML, URI lists, PNG, `INCR`); XDND drops in and drags out | next to every desktop application and picked first on X11 sessions (below); on Wayland sessions after the Wayland backend and SDL3 (XWayland) |
| **Wayland** (`WpfNt.Platform.Wayland`, **working**, the default on Wayland sessions) | `libwayland-client` via `LibraryImport`, the protocols' interface tables written in C# (no wayland-scanner): `xdg-shell` toplevels and popups (positioners, grabs for menus, `reposition`), `xdg-decoration` (server-side where offered, else WPF NT's own title bar on a subsurface: GNOME, Weston), one connection and poll loop per dispatcher thread; `wl_seat` pointer (frames, `axis_value120`), keyboard (xkbcommon, compose, `repeat_info`), touch and tablet-v2 pens; cursor files on a cursor surface; `wl_output` + `xdg-output` screens; settings from the XDG desktop portal | `wl_shm` buffers written from the render thread, committed with their damage when the frame callback came; `wp_fractional_scale_v1` + `wp_viewporter`, else integer buffer scales (later dmabuf) | `text-input-v3` (pre-edit shown in place) | `wl_data_device` (text, HTML, URI lists, PNG, named formats), `zwp_primary_selection_v1`, drops in and drags out (`start_drag` with a drag icon) | next to every desktop application, picked first when `WAYLAND_DISPLAY` is set (an unreachable compositor or a missing required global falls back to X11 through XWayland, then SDL3); verified under Weston (headless and on X11) and headless Sway, not yet on GNOME or KDE; below |
| **macOS** (`WpfNt.Platform.MacOS`, **working**, the macOS default) | AppKit through the Objective-C runtime (`objc_msgSend` with exact signatures through function pointers, classes defined at run time with `UnmanagedCallersOnly` methods; no bindings, NativeAOT-safe); `NSApplication`'s queue is the main thread's dispatcher loop, a `CFRunLoopSource` wakes it from other threads; `NSWindow` top-level windows (owned windows as child windows, dialogs disable their owners), non-activating borderless `NSPanel`s for popups, menus and tooltips; full screen, miniaturize, zoom; `NSScreen` screens; appearance, accent color and fonts | frames into a layer-hosting view's `CALayer` contents (`CGImage`), `contentsScale` from the backing scale (Retina) | `NSTextInputClient` (marked text with clauses, `insertText:`), hardware key codes mapped to Win32 virtual keys | `NSPasteboard` (text, HTML, file URLs, PNG/TIFF, named formats); `NSDraggingDestination` drops in, `NSDraggingSession` drags out | menus: WPF menus in-window plus a minimal application menu (Hide, Quit through WPF's `Closing`); Dock icon from `Window.Icon`; VoiceOver through `WpfNt.Accessibility`'s NSAccessibility elements; verified on demand by `.github/workflows/wpfnt-macos.yml` (run 44418750921: HelloWindow, drags between processes and into Finder, the Northwind Dashboard and MediaProbe with real CGEvent input, AXUIElement and the pasteboard); next to every desktop application and picked first on macOS (`-p:WpfNtMacOSBackend=false` leaves it out, `WPFNT_PLATFORM=Sdl` selects SDL3); `WindowChrome` as a full-size-content window with a transparent title bar (the caption WPF hit-tests moves the window with the pointer, double click per `AppleActionOnDoubleClick`, traffic lights kept or hidden; implemented, not yet run); open: Command+Q through the application menu (fixed, not yet rerun), Retina and several displays, a real input method, VoiceOver itself, trackpad gestures as manipulations |
| **Windows** (`WpfNt.Platform.Windows`, **working**) | Win32 windows and one Win32 message loop per dispatcher thread; per-monitor DPI v2 | DIB section + `BitBlt`; popups are layered windows (`UpdateLayeredWindow`, per-pixel alpha); DXGI later | `WM_CHAR` + IMM32 compositions shown in place (TSF later) | Win32 clipboard (text, HTML, files, links, PNG/DIB); OLE drops in and drags out | same stack everywhere; enables side-by-side comparison with real WPF. The Windows default: desktop applications reference it unless `-p:WpfNtWindowsBackend=false` |
| **iOS** | UIKit (`net10.0-ios`) | `CAMetalLayer`/`CALayer` contents | `UITextInput` | `UIPasteboard` | section 9.6 |
| **SDL3** (Wayland sessions, fallback elsewhere) | SDL3 windows and events (`WpfNt.Platform.Sdl`) | SDL surface | SDL text input and IME composition | SDL3 MIME clipboard (`SdlClipboard`): X11 selections, `wl_data_device`, `NSPasteboard`; drops of files and text from other applications; no dragging out | chosen on Linux and macOS when no native backend is present and a display is available (`WPFNT_PLATFORM=Sdl` forces it) |
| **Android** | Activity + `SurfaceView` (`net10.0-android`) | `ANativeWindow` | `InputConnection` | `ClipboardManager` | section 9.6 |

Backends are selected at startup (environment and OS detection, overridable with an `AppContext` switch). A default
candidate whose constructor throws `PlatformNotSupportedException` (X11 without a reachable display) is skipped.

SDL3 clipboard and drag and drop (Linux, macOS): `Clipboard` goes through `SdlClipboard` (`IPlatformClipboard`),
which offers what WPF NT places as `text/plain;charset=utf-8` (and `text/plain`, `UTF8_STRING`, `TEXT`), `text/html`,
`text/uri-list` (files and links; `x-special/gnome-copied-files` for file managers) and `image/png`, encoded once
and handed to SDL on request; a private `application/x-wpfnt-token` type tells whether the clipboard still holds what
WPF NT placed. Reading asks for each type directly (X11 reports the offered types only after an XFixes notification,
which a process that just started has not seen). Verified on Xvfb with two processes (`tests/WPF-NT/Apps/ClipboardProbe`:
`copy` in one, `paste` in the other): text, HTML, two files and a PNG image cross. Text dropped from another
application (SDL `DROP_TEXT`) reaches WPF as `UnicodeText`/`Text` with copy or move allowed
(`PlatformTextDropTests`); dragging out of a WPF NT window to other applications needs the native backends (XDND,
`wl_data_source`, `NSDraggingSession`). `DragDrop.DoDragDrop` on SDL (and on Android, iOS and the headless platform,
whose windows return null from `IPlatformWindow.DoDragDrop`) drags between the application's own windows:
`PlatformDragSource` runs OLE's modal loop itself (a dispatcher frame; `PlatformPresentationSource` hands it the
pointer and key events of the thread's windows while it runs; the window under the pointer, `FromScreenPoint`, gets
the drag through its `PlatformDropTarget` with the original data object; `QueryContinueDrag`/`GiveFeedback` after each
event; Escape and released buttons end it as OLE's default `QueryContinueDrag` does). Tests: `DragSourceTests`; a
scripted SDL run under Xvfb dropped a data object with text, HTML, a file, an image and a custom format inside a window. Not yet: the X11 primary selection (middle-click paste), RTF and other formats beyond the shared
ones (they stay in the process), macOS verified only through CI on demand.

Native Windows backend (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Windows`): not upstream's `HwndSource`/`HwndTarget` path (which
needs milcore, and was removed with `PlatformServices.UsesWin32`) but a PAL backend like SDL, picked first on Windows
(`DefaultCandidates` `Windows`, `Sdl`; `WPFNT_PLATFORM=Windows` or `Sdl` forces one). It is next to every desktop
application by default (`WpfNtWindowsBackend`, true for `WinExe` projects in the repository and for desktop
applications of the `IceTeaGroup.WPF-NT` package; `false` leaves it out), with SDL3 beside it as the fallback. All native calls are `LibraryImport`s,
function pointers and a hand-written `IDropTarget` vtable (no built-in COM interop), so it is trimming- and
NativeAOT-safe; it compiles on every OS.
- Windows: top-level windows (`WS_OVERLAPPEDWINDOW`, or `WS_POPUP` for `WindowStyle.None`; `Topmost`), owned by their
  owner's window; `ShowDialog` disables the other windows with `EnableWindow` (`IPlatformWindow.SetEnabled`); popups,
  menus and tooltips are `WS_POPUP` layered windows with `WS_EX_NOACTIVATE`/`MA_NOACTIVATE` and topmost; windows with
  `AllowsTransparency` are layered windows too (`UpdateLayeredWindow`: per-pixel alpha); native
  minimize/maximize (`IPlatformWindow.SetState`, the user's changes reach `Window.WindowState` through
  `IPlatformWindowClient.OnStateChanged`); per-monitor DPI v2 set per thread (PresentationCore's module initializer may
  already have made the process system aware), `WM_DPICHANGED` resizes to the suggested rectangle; cursors, title, the
  executable's icon; `WM_CLOSE` asks WPF (`Closing`). Frames are copied into a top-down 32-bit DIB section from the
  render thread and shown on the window's thread (a coalesced posted message); `WM_PAINT` repaints the last frame.
- Dispatcher: a message-only window per dispatcher thread (the first one is a hidden top-level window that receives
  the broadcasts and clipboard notifications), a coalesced posted "process queue" message, `SetTimer` for the two
  timers, `MsgWaitForMultipleObjectsEx(QS_INPUT, MWMO_INPUTAVAILABLE)` for `IsInputPending`; `RunOnce` is one
  `GetMessage`/`TranslateMessage`/`DispatchMessage`. Exceptions in window procedures are kept and rethrown by the loop
  after `DispatchMessage`, so `Dispatcher.UnhandledException` sees them.
- Input: mouse (enter/leave with `TrackMouseEvent`, capture with `SetCapture`, wheel and horizontal wheel, Win32 click
  counting), keys with left/right Shift/Control/Alt and hardware scan codes as `HwndKeyboardInputProvider` reports them,
  system keys kept from Win32's menu mode (Alt+F4 and Alt+Space go on), `WM_CHAR` text with surrogate pairs, IMM32
  compositions (`GCS_COMPSTR` with clauses from `GCS_COMPATTR`, caret, `GCS_RESULTSTR`; the IME's composition window is
  hidden, its candidate window follows `SetTextInputArea`), pen through `WM_POINTER` (pressure, tilt, eraser, barrel);
  touch is promoted to the mouse by Windows.
- Screens (`EnumDisplayMonitors`, effective DPI per monitor, refreshed on `WM_DISPLAYCHANGE`), system settings
  (`SystemParametersInfo`, `GetSysColor`, non-client fonts at 96 DPI, high contrast, dark app mode and accent color from
  the registry; `Changed` on `WM_SETTINGCHANGE`/`WM_SYSCOLORCHANGE`/`WM_THEMECHANGED`), UI Automation through
  `PlatformAccessibility.Win32GetObject` (`WM_GETOBJECT`, shared with the SDL backend).
- Clipboard: `CF_UNICODETEXT`, CF_HTML, `CF_HDROP` (+ "Preferred DropEffect"), "UniformResourceLocatorW", "PNG" and
  `CF_DIBV5` (a bitmap from another application is read as PNG), a private token format;
  `AddClipboardFormatListener` raises `Changed`.
- Drag and drop: OLE drops into windows (`IDropTarget`) read files, text, HTML, links and images, and, from WPF NT
  sources (the `WpfNt.DragSource` format), their named formats (`FileDropEvent.Content`); the effect is the one the
  WPF element chose (`IPlatformWindowClient.OnDragDrop`). Dragging out (`IPlatformWindow.DoDragDrop`,
  `WindowsDragSource`): OLE `DoDragDrop` with a hand-written `IDropSource` (WPF's `QueryContinueDrag` and
  `GiveFeedback`) and `IDataObject`/`IEnumFORMATETC` (`CF_UNICODETEXT`, `CF_TEXT`, CF_HTML, `CF_HDROP` with
  "FileNameW", "UniformResourceLocatorW"/"UniformResourceLocator", "PNG", `CF_DIBV5`, `CF_DIB`, the data object's
  named formats as registered clipboard formats (`PlatformClipboardContent.CustomFormats`: byte arrays, streams, strings
  such as RTF), `SetData` kept for drop targets and the drag image helper); the shell's `IDragSourceHelper` shows a
  thumbnail of a dragged image, or its default image (`WPFNT_DRAG_IMAGE=0` turns it off). Scripted run:
  `scripts/windows-dnd-probe.ps1` (workflow input `dnd_only`): two WPF NT processes, a Windows Forms target, Notepad
  and Explorer, with real mouse input and screenshots. Run 44137310489: every check passes (two WPF NT processes with
  every format and a text box's text moved between processes, Windows Forms with text, HTML, file, DIB and the custom
  format, Explorer copies the file); Notepad is not on the runner.
  Run 44436798438: drops from Explorer and from WPF NT pass, but the drag from the Windows Forms source
  (`dnd-source.ps1`) reached no WPF NT drop target (no drag enter, the source told None). The Explorer folder window
  of the step before stayed where that source opens (it is hosted by the shell's process, so the move by process
  did not find it): it is now moved by its handle, and the probe prints the windows under the drag's start and end,
  and the source's feedback (GiveFeedback effects, QueryContinueDrag count) to tell a target refusal from a drag
  that never reached it. Run 44643707781 showed why: the drag ended on the console window of the helper PowerShell
  (`CASCADIA_HOSTING_WINDOW_CLASS`, opened over WPF NT's drop target), not on WPF NT, whose target saw no drag (the
  failure's DROP line was the first drag's). The probe now moves windows that cover a drag's start or end
  (`Dnd.Uncover`) and reports a drop only when the drag added one; the drop target itself is unchanged (not yet
  rerun).
- Tests: `WindowsPlatformTests` (pure logic, any OS: keys, clicks, wheel, IME clauses, CF_HTML, DROPFILES, DIB/PNG,
  monitor scales, settings conversions, drop effects, styles; decorations and modal disabling through the headless
  platform). On Windows, `.github/workflows/wpfnt-windows.yml` (input `windows_backend_only`) runs
  `tests/WPF-NT/Apps/HelloWindow` with `Probe.xaml` and NorthwindDashboard with `WPFNT_PLATFORM=Windows`, drives them with
  real input (`scripts/windows-probe.ps1`: clicks, tooltip, typing, clipboard both ways, combo box popup, wheel, double
  click, menus with a submenu, a modal dialog with its disabled owner, Alt+F4, Northwind maximized and navigated) and
  uploads desktop screenshots. The applications run in a job object (memory and processor time capped, ended with
  the script), keys go only to the application's window when it is in the foreground (keys typed into the runner's
  console once froze the runner), and the progress is posted as commit statuses (`windows-probe/<part>`), since a run
  that takes the runner down leaves no log. Run 44065565910 (applications built without the property, so with the backend by default): all 20 checks (Northwind
  maximized, navigated to Sales from the sidebar and restored included) and the UI Automation check pass.
- `WindowChrome` (done, run 44421718622): `WindowChromeWorker` hands the chrome to `PlatformWindowChrome`
  (PresentationFramework), which gives the platform window custom chrome (`IPlatformWindow.SetChrome`) and answers its
  hit tests like `WindowChromeWorker._HitTestNca`. The backend removes the frame in `WM_NCCALCSIZE` (the resize border
  kept on `NonClientFrameEdges`; maximized, the client area is the work area), answers `WM_NCHITTEST` from WPF
  (`HTMAXBUTTON` for a maximize button bound to `SystemCommands`: Windows 11's snap layouts; its clicks forwarded to
  WPF), extends the DWM frame for `GlassFrameThickness`, and shows the window menu on a right click on the caption and
  on Alt+Space. `SystemCommands` act on platform windows (posted to the dispatcher). Scripted in
  `scripts/windows-native-probe.ps1` (workflow input `native_only`, part `chrome`): hit tests, move by the caption,
  resize by the border, maximize and restore by the button and by double clicks, snap layouts, the window menu, with
  screenshots (`docs/images/windows-chrome`).
- Title bars: windows without `WindowChrome` keep the DWM frame (no `WM_NCCALCSIZE`/`WM_NCHITTEST` handling, no frame
  extension). PresentationCore's module initializer makes the process per-monitor aware (v2) when a platform backend
  is used (it was system aware, its threads per-monitor aware: a title bar taller than a native window's was reported
  on a monitor whose scale differed from the system DPI). The caption and frame metrics `SystemParameters` reads
  (`SM_CYCAPTION`, `SM_CXSIZE`, `SM_CXFRAME`, ...) come from `GetSystemMetricsForDpi` at the system DPI on Windows.
  `windows-native-probe.ps1` part `caption` measures a WPF NT window against a Windows Forms form through DWM
  (`DWMWA_EXTENDED_FRAME_BOUNDS`, `DWMWA_CAPTION_BUTTON_BOUNDS`) at 100, 125 and 150 % (the system DPI stays 96) and
  checks the processes' awareness (not yet run).
- `Window.DragMove` (`IPlatformWindow.BeginMove`): `ReleaseCapture` and `WM_SYSCOMMAND SC_MOVE | HTCAPTION`, Windows'
  modal move loop with snapping, as WPF's `DragMove` on Win32; afterwards WPF gets the left button's release.
  `PlatformPresentationSource.DragMove` falls back to a managed move (the window follows the pointer, captured, until
  the release; Escape restores it) on platforms without a system move. Scripted in `windows-native-probe.ps1` (part
  `dragmove`: `DragMove.xaml`, a borderless window like Northwind's `OrderDialog`; not yet run).
- `Window.Icon` (`WindowsIcons`: big and small icons from the image at the window's DPI, made again on
  `WM_DPICHANGED`), cursor files (`PlatformCursorImage` from `Cursor.LoadFromStream`, `CreateIconIndirect`, `.ani`
  frames) and every standard cursor (the pen, panning and CD cursors from user32's resources), and per-monitor DPI
  changes at 125 and 150 %: verified by `windows-native-probe.ps1` (parts `icon`, `cursor`, `dpi`; run 44421718622).
- Not yet: TSF, DXGI presentation, touch as WPF touch input; runs on several monitors (the runner has one screen) and
  at 200 %, drops from Explorer and IME with a real input method were not exercised.

Native X11 backend (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.X11`): a PAL backend like the Windows one. libX11, libXext (MIT-SHM),
libXi, libXrandr, libXcursor and libXfixes are bound with `LibraryImport` and loaded at run time (trimming- and
NativeAOT-safe; the assembly loads where X11 is missing and the platform is then not selected). It is next to every
desktop application (`WpfNtX11Backend`, true for `Exe`/`WinExe` projects in the repository and desktop applications of
the `IceTeaGroup.WPF-NT` package; `false` leaves it out) and is WPF NT's platform on X11 sessions: `DefaultCandidates` lists `X11`
before `Sdl` when only `DISPLAY` is set, and `Wayland`, `X11` (XWayland), then `Sdl` when `WAYLAND_DISPLAY` is set (the
native Wayland backend below). X11 before SDL: the X11 backend is the one verified on desktops (drag and drop both
ways, XIM input methods, several window managers and monitors), while SDL's Wayland clipboard and drops are not verified and it has no drag source
(WinForms-NT orders them the same way). `WPFNT_PLATFORM=Wayland`, `Sdl` or `X11` forces one.
- Windows: top-level windows with `WM_NAME`/`_NET_WM_NAME`, `WM_CLASS` (the entry assembly), `_NET_WM_PID`,
  `WM_CLIENT_MACHINE`, `WM_DELETE_WINDOW` (WPF's `Closing`) and `_NET_WM_PING`, `WM_TRANSIENT_FOR` the owner,
  `_NET_WM_WINDOW_TYPE` (normal, dialog for owned and `ShowDialog` windows, utility for `WindowStyle.ToolWindow`;
  `PlatformWindowOptions.Role`), `_NET_WM_STATE` (modal, above for `Topmost`, maximized; fullscreen for a maximized
  `WindowStyle.None` window, as WPF covers the whole screen there), minimize with `XIconifyWindow` and the window
  manager's state changes back to `WindowState` (`IPlatformWindowClient.OnStateChanged`), `_MOTIF_WM_HINTS` without
  decorations or resizing, size hints (static gravity, so positions are the client area's; minimum and maximum sizes),
  `_NET_WM_ICON` from `Window.Icon` (`IPlatformWindow.SetIcon`), `_NET_WM_USER_TIME` and `_NET_ACTIVE_WINDOW` to
  activate (`XSetInputFocus` without a window manager). Popups, menus and tooltips are override-redirect windows that
  never take the keyboard focus, typed as tooltip, popup/dropdown menu or combo (`IPlatformWindow.SetRole`, decided by
  the popup's content). Resizes from code are reported at once (as Win32's `WM_SIZE`) and the server's
  `ConfigureNotify` for them is not reported again, so size to content does not turn into a user resize. Frames are
  copied by the render thread into a System V shared memory segment and put with `XShmPutImage` (then `XSync`) on the
  window's thread; `XPutImage` when the server refuses MIT-SHM (remote displays). Expose repaints the last frame. With a
  compositing manager (`_NET_WM_CM_S`n owned, `IWindowingPlatform.SupportsTransparency`), windows with
  `AllowsTransparency` and transparent popups get a 32-bit ARGB visual (WPF's premultiplied BGRA is its pixel format)
  and are cleared with transparent; without one they are opaque and transparent popups are cleared with the color
  below them, as on SDL3. A window positioned before it is shown (`WindowStartupLocation`) gets `USPosition`, so the
  window manager keeps the position.
- Dispatcher: each dispatcher thread opens its own X connection (`XInitThreads`); the loop polls the connection's fd and
  an eventfd (posted work, timers, frames presented from the render thread); `IsInputPending` is `XPending`. The first
  thread's connection also watches the desktop: RandR changes, `_NET_WORKAREA`, `RESOURCE_MANAGER` and the XSETTINGS
  manager. X errors are traced (`WPFNT_X11_TRACE=1`) instead of ending the process.
- Input: XInput 2.1+ pointer events (sub-pixel positions, smooth scrolling from scroll valuators in notches; their
  emulated wheel buttons are dropped) and core events (during core grabs, and on servers without XInput 2); buttons 8/9
  as XButton1/2; click counting with XSETTINGS' double-click time and distance; `SetCapture` is a pointer grab (Win32
  semantics: every event to the window). Keys: XKB detectable auto-repeat (repeats are told from presses), virtual keys
  from the level-0 keysym (letters of the active layout), the keypad from the effective keysym (NumLock), the US
  position of the evdev keycode for non-Latin layouts, left/right modifiers, set-1 scan codes. Text through XIM: the
  server named by `XMODIFIERS` (IBus, Fcitx), else Xlib's own (dead keys, compose); on-the-spot preedit callbacks become
  WPF composition events (clauses from XIM feedback, the caret), over-the-spot and root styles otherwise
  (`WPFNT_X11_IM_STYLE`); the caret position is the spot location. Cursors from the cursor theme (libXcursor, CSS then
  classic names), else the core cursor font. Touch reaches WPF as the server's pointer emulation (no WPF touch events).
- Screens: RandR 1.5 monitors (the primary first), Xinerama's heads when RandR describes fewer (Xephyr with several
  screens); work areas per monitor from `_GTK_WORKAREAS_D`n (Mutter, KWin), else `_NET_WORKAREA` cut to each monitor;
  the scale is XSETTINGS `Xft/DPI`, else `Xft.dpi` from the resource database, in steps of 1/4 (`WPFNT_X11_SCALE`
  overrides), re-read when either changes (the XSETTINGS manager's window is watched). Cursors follow XSETTINGS
  `Gtk/CursorThemeName` and `Gtk/CursorThemeSize`, and are 24 pixels times the scale when libXcursor's own size is
  smaller.
  System settings from XSETTINGS: double-click time and distance, drag threshold, caret blink, dark theme names and
  `Gtk/ApplicationPreferDarkTheme`, high contrast, animations, the UI font (`Gtk/FontName`).
- Selections: a thread with its own connection owns WPF NT's selections and serves `TARGETS`, `TIMESTAMP` and the
  data (`UTF8_STRING`, `text/plain;charset=utf-8`, `text/plain`, `TEXT`, Latin-1 `STRING`, `text/html`,
  `text/uri-list`, `x-special/gnome-copied-files`, `image/png`, the private token type, and named formats under their
  own names, listed in `application/x-wpfnt-formats`), `INCR` for large data both
  ways; reads ask for `TARGETS` then each type (WPF NT's own selection without a round trip); XFixes raises `Changed`.
  `PRIMARY`: text selected in a `TextBox`/`RichTextBox` is offered, and the middle button pastes it at the pointer
  (`IPlatform.PrimarySelection`, `PrimarySelectionEditor`). An empty clipboard is an empty data object, as OLE's.
- Drag and drop (XDND 5): top-level windows are `XdndAware`; drops read text, HTML, `text/uri-list`, PNG and listed
  named formats once, at the first position (so `DataFormats.FileDrop` is filled during the drag; the whole content
  reaches WPF's data object, `FileDropEvent.Content`), and answer `XdndStatus`/`XdndFinished` with the
  effect the element under the pointer chose (`IPlatformWindowClient.OnDragDrop`). Dragging out
  (`IPlatformWindow.DoDragDrop`, from `DragDrop.DoDragDrop` through `PlatformDragSource`): the data is offered as
  `XdndSelection`, a nested loop follows the pointer (the press's XInput 2 or core grab), finds the XDND-aware window
  under it (through window manager frames, `XdndProxy`), sends enter/position/leave/drop, raises WPF's
  `QueryContinueDrag` and `GiveFeedback`, and returns the target's action. Drags between WPF NT windows carry the
  original data object (every format) and the allowed effects.
- Accessibility: the AT-SPI2 bridge starts with the first window (`PlatformAccessibility.EnsureDesktopBridge`), as on
  SDL.
- Tests: `X11PlatformTests` (pure logic on every OS: keys, modifiers, wheel and valuators, text filtering, clicks,
  XSETTINGS and resources, screens, selection encodings, XDND actions, XIM styles and compositions, icons, window
  states, and the layout of every native structure against Xlib's and libXi's headers; with a server: a window's frame
  read back with `XGetImage`, resizes, window types, an override-redirect popup, an ARGB window keeping a frame's alpha
  when a compositing manager runs, and the clipboard and primary selection
  across two connections with a 3 MB `INCR` image). The Linux CI job runs them on Xvfb with openbox and xcompmgr, then
  `tests/WPF-NT/Apps/HelloWindow/scripts/x11-probe.py` drives HelloWindow (`Probe.xaml`) and the Northwind Dashboard
  with `WPFNT_PLATFORM=X11` and XTest input: 23 + 4 checks (ICCCM/EWMH properties, clicks, a tooltip window typed as
  one, typing, clipboard and primary selection both ways with xclip, check box, combo box popup, wheel, double click,
  menu with a submenu, a modal transient dialog with its disabled owner, text dragged out of one process into another,
  close through the window manager, a data object with text, HTML, a file, an image and a custom format dragged
  between two processes (`DragDrop.xaml`); Northwind maximized through `_NET_WM_STATE`, navigated to Sales, restored,
  closed), with screenshots (artifact `x11-probe`; run 44131905876: the 14 tests and all 27 checks pass, the NativeAOT
  Northwind publish includes the backend). `eng/WPF-NT/atspi/atspi-e2e.sh` passes with `WPFNT_PLATFORM=X11`.
- Comparison with SDL3 on the same script (local Xvfb run with openbox, SDL3 built by `eng/WPF-NT/build-sdl3.sh`; CI
  has no SDL3 for Linux): the X11 backend passes all 27 checks (28 with the
  rich drag added later); SDL3 passes 16 of the 22 that apply to it. It has no
  primary selection and cannot drag out (by design), its paste of xclip's text failed, and the script's
  window-manager maximize of the Northwind window did not take effect on SDL's window (not investigated). A drag out of
  an X11-backend window into an SDL3 window (SDL's own XDND target) drops the text.
- Desktop sessions (`eng/WPF-NT/x11-desktops.sh` runs them all under Xvfb; local runs, screenshots in
  `docs/images/x11-desktops`; the CI workflow's `x11_desktops` input runs the script, by hand): `x11-probe.py`
  (every part) passes under Xfce 4.18 (xfwm4, xfce4-panel, xfsettingsd),
  KDE Plasma 5.27's KWin (`kwin_x11`, Breeze decorations, OpenGL compositing), GNOME 46's Mutter (`mutter --x11`,
  compositing) and openbox. Its `desktop` part checks what the window manager does: decorations
  (`_NET_FRAME_EXTENTS`), activation (`_NET_ACTIVE_WINDOW` and WPF's `Activated`), combo box lists, menus and tooltips
  shown where they belong without taking the activation, a dialog centered on its owner, active, closed by Enter (its
  default button), the owner active again with the keyboard focus back, minimize (`_NET_WM_STATE_HIDDEN`, WPF's
  `WindowState`) and restore by activation, maximize filling the monitor's work area (panels excluded) and restore to
  the size, a move by the window manager followed by WPF (popups open at the new place), close through
  `_NET_CLOSE_WINDOW`. HiDPI: `Xft.dpi: 144` (xrdb) and XSETTINGS `Xft/DPI` 192 (xsettingsd): scales 1.5 and 2, layout,
  text, popups, menus, the dialog and maximize at the right device pixels. Several monitors: two RandR monitors
  on Xvfb (`xrandr --setmonitor`, openbox) and two Xinerama screens on Xephyr (openbox; Xephyr's RandR reports only
  the first, so WPF NT reads Xinerama's heads there): a window placed on the right monitor, moved there, its popups
  on it, maximized to it (xfwm4 under Xvfb does not see `--setmonitor` monitors, so it was not used for these).
  A scale changed while the application runs (xsettingsd's `Xft/DPI` from 192 to 144 and back) reaches WPF
  (`Window.DpiChanged`); the windows keep their pixel size. Input methods: IBus 1.5.29 with ibus-pinyin (on-the-spot: the preedit in place, the candidate
  window at the caret, space commits 你好) and Fcitx 5.1.7 with its Pinyin engine (over-the-spot, its XIM default: the
  preedit and candidates in Fcitx's window at the caret; with `UseOnTheSpot=True` the preedit is in place, the
  candidates at the caret). The same scripts on SDL3:
  10 of the desktop part's checks and 9 of the others fail (a dialog not centered on its owner, Enter not reaching the
  default button, window manager state changes and maximize not reported to WPF, no primary selection, no drag out).
- Found by these runs: an activated window gave the keyboard focus to nothing, so Enter did not reach a dialog's
  default button (fixed in `PlatformKeyboardInputProvider` as Win32's `WM_SETFOCUS`, for every backend; the test
  `PlatformWindows_ActivationFocusesTheWindow_AndRestoresTheFocusedElement`). Fixed: Fcitx 5 (over-the-spot only) got no input context
  (Xlib requires a font set for `XIMPreeditPosition`; the root style is the fallback); the input method's spot followed
  the caret only during compositions (now on every caret move, as `ImmComposition`); a changed `Xft/DPI` or theme in
  XSETTINGS never reached WPF (the manager's window was not watched); `ResizeMode.NoResize` windows offered minimize
  (`PlatformWindowOptions.Minimizable`: no minimize function or button in `_MOTIF_WM_HINTS`, no `WS_MINIMIZEBOX` on
  Windows); a panel on one monitor shrank every monitor's work area.
- Default: the X11 backend is the default on X11 sessions (`DefaultCandidates` `X11`, `Sdl`); HelloWindow, MvvmDemo and the
  Northwind Dashboard no longer force SDL3 (WinFormsInWpf, which needs winforms-nt, still does: not rerun). On Wayland sessions the native Wayland backend
  comes first, then X11 through XWayland, then SDL3.
- `WindowChrome`: no decorations (`_MOTIF_WM_HINTS`), a press on the caption or the resize border starts
  `_NET_WM_MOVERESIZE`, a double click on the caption maximizes or restores; checked by `x11-probe.py` (part
  `chrome`) under Xvfb with openbox. The SDL backend uses `SDL_SetWindowHitTest` (not yet run).
- `Window.DragMove`: `_NET_WM_MOVERESIZE_MOVE` at the pointer (the press's grab released first); checked by
  `x11-probe.py` (part `dragmove`) under Xvfb with openbox, and on SDL (no system move: WPF NT's managed move).
- Not yet: the Present extension, WPF touch and stylus events from XInput 2 (touch arrives as the server's pointer
  emulation), custom cursors, per-monitor scales (X11 has one scale; a changed scale keeps the windows' pixel sizes),
  other applications' private formats, the `XdndActionAsk` menu; runs on real GPUs and physical monitors (only Xvfb
  and Xephyr so far), full GNOME Shell and Plasma sessions (their window managers ran alone), and Japanese or Korean
  engines (Anthy, Mozc, Hangul).

Native Wayland backend (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Wayland`): the X11 backend's design on Wayland.
libwayland-client, libwayland-cursor and libxkbcommon are bound with `LibraryImport` and loaded at run time (the assembly
loads where Wayland is missing). Requests go through `wl_proxy_marshal_array_flags` and each proxy's events through one
dispatcher (`wl_proxy_add_dispatcher`) that gets them as an argument array, so the protocols beyond the core one need
only their interface tables, written in C# from the protocols' XML (`Native/Protocols.cs`: xdg-shell, xdg-decoration,
viewporter, fractional-scale, cursor-shape, xdg-activation, text-input-v3, primary-selection, xdg-output, tablet-v2,
idle-inhibit, xdg-toplevel-icon, alpha-modifier; wlr-virtual-pointer for the tests); the core interfaces are
libwayland's own. It is next to every desktop application (`WpfNtWaylandBackend`, as `WpfNtX11Backend`) and WPF NT's
platform on Wayland sessions; the constructor throws `PlatformNotSupportedException` when the compositor cannot be
reached (the socket of `WAYLAND_DISPLAY` as .NET sees it) or has no `wl_compositor`, `wl_shm` or `xdg_wm_base`, and
`PlatformServices` picks X11 through XWayland, then SDL3.
- Loop: one `wl_display` connection per dispatcher thread (the first one also serves the outputs, the clipboard and the
  settings); `poll` on the display's socket and an eventfd (posted work, frames from the render thread, key repeats)
  with `wl_display_prepare_read`/`read_events`/`dispatch_pending`, a full socket waited for with `POLLOUT`. An
  exception in a handler is thrown again after the dispatch (it never unwinds through libwayland).
- Windows: xdg toplevels (title, app id from the entry assembly, `set_parent` for owned windows and dialogs, minimum and
  maximum sizes, maximize, full screen for a maximized `WindowStyle.None` window, minimize), configure/ack with the
  compositor's sizes and states (activated, maximized, full screen, tiled) back to WPF, close through `OnCloseRequested`.
  Wayland has no global positions: a toplevel's position is the one WPF asked for, so that WPF's popup placement stays
  consistent. Decorations: `zxdg_toplevel_decoration_v1` server side where offered (KDE, Sway, wlroots); elsewhere (GNOME,
  Weston) WPF NT's own title bar: a subsurface below the content with the title drawn by WPF's text rendering
  (`DecorationText`, set by PresentationCore), minimize, maximize/restore and close buttons, light and dark colors from
  the portal's color scheme, an invisible resize border, `xdg_toplevel.move`/`resize`/`show_window_menu`, a double click
  maximizes; the window geometry includes the title bar. `WindowChrome` and `WindowStyle.None` ask for client-side
  decorations and draw none; the chrome's caption and border start the compositor's move and resize, and
  `Window.DragMove` is `xdg_toplevel.move`.
- Popups: menus, combo box lists and tooltips are xdg popups on their owner (a submenu on its menu) placed by a
  positioner at the offset WPF computed (sliding when off screen); menus grab with the serial of the press that opened
  them; moves and resizes while shown use `xdg_popup.reposition`; `popup_done` (a click in another application)
  reaches WPF as a click outside the popup, as the X11 backend's pointer grab does; the popups of a window are unmapped
  before it.
- Frames: the renderer copies its frame (or only the dirty rectangles into the frame not committed yet) into a free
  `wl_shm` buffer of the window's pixel size from its own thread; the window's thread attaches it with
  `damage_buffer` when the previous frame's callback came (or did not in 100 ms: a hidden window), so frames follow the
  compositor's refresh. Transparent popups use ARGB buffers. HiDPI: `wp_fractional_scale_v1` with a `wp_viewport`
  (buffers in device pixels, the destination in logical units), else the surface's `preferred_buffer_scale` or the
  largest scale of its outputs as `set_buffer_scale`. `WPFNT_WAYLAND_SCALE` forces a scale.
- Input: pointer events per frame (`axis_value120` or `axis_discrete` notches, else smooth scrolling at 10 units a
  notch), click counting with the desktop's double-click time, the window that captured the pointer gets the events of
  every surface of the connection in its own coordinates; keys through xkbcommon (the compositor's keymap, modifiers,
  layouts; keysyms and evdev codes to virtual keys as on X11, `Input/Keysyms.cs`; compose sequences for dead keys),
  key repeat from `repeat_info` on the loop's clock; touch as WPF touch; cursors with `wp_cursor_shape_v1`, else the
  cursor theme through libwayland-cursor. Keys go to the toplevel the keyboard focus is in (popups never take it from
  WPF's point of view).
- Text input: `zwp_text_input_v3` enabled while a window has the text-input focus, the caret rectangle from
  `SetTextInputArea`, pre-edit text as WPF NT's composition shown in place, committed text as its result.
- Clipboard: `wl_data_device` selections in the types the X11 backend uses (`Desktop/MimeContent.cs`), data written to
  the compositor's pipe in the background and read from another application's with a timeout; the primary selection
  with `zwp_primary_selection_v1`; drops of files, text, HTML, images and named formats (`wl_data_offer` with actions);
  `DoDragDrop` out of a window is the compositor's drag (`wl_data_device.start_drag` with the serial of the press, the
  allowed actions, the target's type and action as `GiveFeedback`), its own loop dispatching the connection until the
  drop finishes or is cancelled; a drop on the application's own windows reads the data from memory.
- Settings: the XDG desktop portal's `org.freedesktop.portal.Settings` (`Desktop/PortalSettings.cs`: color scheme,
  accent color, contrast, GNOME's font, caret blinking, animations, cursor theme and size, double-click time; changes
  followed), else XSETTINGS through XWayland. Screens: one per output (xdg-output's logical bounds times the output's
  scale); Wayland tells neither work areas nor the primary output (the first one is). Accessibility: the AT-SPI2 bridge
  (`EnsureDesktopBridge`) as with SDL and X11.
- Verified under Weston 13 (headless, and on its X11 backend under Xvfb for a seat with real XTest input): windows,
  frames, the client-side title bar, popups with grabs, keys and text, the clipboard through the compositor, a drag
  from one process into another (text and HTML), integer scale 2 (`WaylandPlatformTests`, `tests/mcp/run.sh`, the Northwind Dashboard and McpProbe with screenshots in
  `docs/images/wayland`), and headless Sway 1.9 for activation. Not run: GNOME (Mutter), KDE (KWin), a full Sway
  session, fractional scales,
  text-input-v3 with a real input method (Weston has only text-input v1), touch, physical monitors.
- Activation (xdg-activation-v1): `Window.Activate` on a shown window asks for a token (the focused window's surface,
  the seat's last input serial) and activates with it; an active owned window that closes or hides does the same for
  its owner, before its surface goes; a launcher's `XDG_ACTIVATION_TOKEN` activates the first window and is not passed
  on. The compositor decides: Sway focuses only for tokens with a seat (an input serial) and with
  `focus_on_window_activation focus`; Weston has no xdg-activation, so there a dialog's owner keeps no focus.
  `WPFNT_WAYLAND_ACTIVATION=0` turns it off. Verified under headless Sway 1.9 (`WaylandPlatformTests`).
- Each of the following binds its global when the compositor offers it and does nothing without it. Of the compositors
  here, headless Weston 13 offers none of them, headless Sway 1.9 (wlroots 0.17) offers cursor-shape, tablet-v2 and
  idle-inhibit, and neither offers xdg-toplevel-icon or alpha-modifier (wlroots 0.18, KWin 6 and Mutter 47 do; none of
  those could run here).
  - Cursor files (`new Cursor(stream)`, `IPlatformWindow.SetCursor(PlatformCursorImage)`): the `.cur`/`.ico`/`.ani`
    images are decoded in managed code (`Windowing/CursorPixels.cs`: DIBs of 1 to 32 bits with their AND masks, PNG
    images; an animation's `seq ` and `rate`), drawn at the window's scale into `wl_shm` buffers (the image nearest
    the size when the cursor scales with the DPI; a viewport, else an integer buffer scale) on a cursor surface of
    their own and set with `wl_pointer.set_cursor` and the hot spot; this overrides cursor-shape, and the next named
    cursor goes back to `set_shape`. Animated cursors step on the loop's clock. Pixels the AND mask inverts cannot be
    shown and are black. Verified under headless Sway with a virtual pointer (`zwlr_virtual_pointer_v1`): the file's
    pixels on screen at the hot spot (a `grim -c` screenshot), the `.ani` steps, the switch back to a shape
    (`Compositor_WindowCursorFiles_ShowOnTheirOwnSurface_AndAnimate`); the drawing at scale 2 under Weston `--scale=2`.
  - Drag image: WPF has no drag image API, so the icon surface of `start_drag` is a thumbnail of a dragged PNG (at most
    128 units, centered on the pointer, as the Windows backend's shell image) or a small page WPF NT draws (lines for
    text, a second page for several files) below and right of the pointer, as the macOS and Windows backends show a
    default image; its offset is committed after `start_drag` (compositors place the icon's corner at the pointer
    until then). `WPFNT_DRAG_IMAGE=0` drags without one. Verified under headless Sway: a drag started with a virtual
    pointer's press shows the page next to the pointer (a `grim` screenshot, `Compositor_WindowDragOut_ShowsADragIcon`).
  - Window icons (`SetIcon`): `xdg_toplevel_icon_v1` with a square premultiplied `wl_shm` buffer per size (the sizes
    the compositor names with `icon_size`, else the image's own up to 256), set on the toplevel and again when it is
    shown again. Untested against a compositor (none here offers xdg-toplevel-icon): the requests' signatures and the
    buffers are tested, and the path without the protocol (no buffers, no requests).
  - Whole-window opacity (`SetOpacity`): a `wp_alpha_modifier_surface_v1` multiplier on the content and the
    client-side decorations, applied with the next commit; false without alpha-modifier, so WPF draws the tree with the
    opacity. Untested against a compositor (none here offers alpha-modifier): the signatures, the multipliers and the
    `false` path are tested (`Compositor_WindowIcon_AndOpacity_WhereTheCompositorHasThem`).
  - Pen input: `zwp_tablet_seat_v2` of the seat; each tool's proximity, tip down and up, motion, pressure, tilt and
    stylus buttons are gathered per `frame` and delivered as `IPlatformWindowClient.OnPen` (Enter, Down, Move, Up,
    Leave; the eraser tool is WPF's inverted stylus, a stylus button the barrel button, 0.5 pressure without pressure
    reports); the tool gets the window's cursor shape on proximity where cursor-shape exists; pads are released, their
    buttons, rings and strips ignored. `WPFNT_WAYLAND_TABLET=0` turns it off. Verified: Sway's tablet seat is bound,
    and a tool's event sequence becomes the right pen events on a real window (`Compositor_WindowPenTools_DeliverPenEvents`);
    no real or virtual tablet sends events here (wlroots has no virtual tablet protocol), so a compositor's tool
    events are untested.
  - Idle inhibition: WPF NT had no hook to keep the display awake, so there is one now: `MediaPlayer` (`MilMediaPlayer`)
    counts itself in `PlatformMedia.KeepDisplayAwake` while video plays (open, not at its end, a rate above zero), and
    the count's first and last request call `IWindowingPlatform.SetKeepDisplayAwake` (a no-op by default; only the
    Wayland backend implements it). Each dispatcher thread's connection then puts a `zwp_idle_inhibitor_v1` on its
    first shown toplevel (moved when that window hides, removed when playback stops). Verified under headless Sway
    (`swaymsg -t get_tree` shows the application's inhibitor on the window,
    `Compositor_WindowVideoPlayback_KeepsTheDisplayAwake`) and the media side with the headless player
    (`MediaPlayer_PlayingVideo_KeepsTheDisplayAwake`).
- Not yet: dmabuf/GPU presentation, reading the screen back (Wayland lets no client read the screen:
  `IPlatformScreenCapture` is not implemented and MCP's `source: screen` says so; `source: surface` reads WPF NT's own
  frames); keeping the display awake on the other backends (`SetKeepDisplayAwake` is Wayland's only).

### 7.3 Dispatcher

`Dispatcher.cs`'s managed queue, priorities, frames and `DispatcherOperation` stay. Only the Win32 wake-up, timer,
input-pending check and message loop move behind `IPlatformDispatcher`. Run loops: GLib-compatible epoll loop
(X11/Wayland), `CFRunLoop` (macOS/iOS), `Looper` (Android), Win32 (Windows). `DispatcherSynchronizationContext.Wait`
uses the managed default off Windows.

### 7.4 Themes and system resources

- Theme selection replaces uxtheme: Aero2 by default, Fluent (light/dark/high contrast from `ISystemSettings`) when the
  app opts in with `ThemeMode`. All seven theme assemblies are kept.
- WPF NT adds native-looking themes for phones and tablets, selected with `ThemeMode` too: `Android` (Material 3,
  `PresentationFramework.Android`), `iOS` (`PresentationFramework.iOS`) and `Native` (Android on Android, iOS on iOS,
  Breeze on KDE Plasma, Fluent elsewhere); see [themes/README.md](themes/README.md). Two desktop themes share one set
  of control styles: `Bootstrap` (`PresentationFramework.Bootstrap`) and `Breeze` (`PresentationFramework.Breeze`,
  which takes the user's KDE color scheme).
- Fonts: Segoe UI, Segoe Fluent Icons, Segoe MDL2 Assets and Verdana are not redistributable. Per platform,
  `GlobalUserInterface.CompositeFont` and friends are re-authored to map to the system UI font (fontconfig default,
  SF Pro, Roboto) plus Noto for coverage. For Fluent's icon font, build a font from Microsoft's MIT-licensed
  Fluent System Icons, remapped to the Segoe Fluent Icons code points the Fluent theme uses.
- `SystemParameters`/`SystemColors`/`SystemFonts`: values come from `ISystemSettings`; Windows-only metrics get
  sensible per-platform defaults.

### 7.5 Accessibility

`AutomationPeer` and the peer tree are portable. `UIAutomationTypes` and `UIAutomationProvider` are kept (with a managed
ID table instead of `UiaLookupId`); `IAccessibilityBridge` maps peers and patterns to AT-SPI2 (Linux, D-Bus),
NSAccessibility (macOS), UIAccessibility (iOS), `AccessibilityNodeProvider` (Android) and UIA (Windows, existing code).

Status ([ACCESSIBILITY.md](ACCESSIBILITY.md)): every bridge snapshots the peer tree on the UI thread and answers the
platform from the snapshot (the desktop model is `WpfNt.Accessibility`'s `AccessibilitySnapshot`). Desktop backends
without accessibility of their own (SDL) start the desktop bridge with `PlatformAccessibility.EnsureDesktopBridge`:

- **Linux, AT-SPI2** (done): WPF NT's own managed D-Bus client (unix/TCP transports, EXTERNAL/ANONYMOUS auth,
  marshalling) registers the application with the accessibility bus's registry; peers are Accessible, Component,
  Action, Text, EditableText, Value, Selection, Table and TableCell objects with roles and states mapped from WPF, and
  snapshot differences become AT-SPI events (focus, states, names, values, children, text, caret, selection, windows,
  announcements). Tested in-process over D-Bus (`AtSpiBridgeTests`, an in-process bus daemon and fake registry) and
  end to end with at-spi2-core and pyatspi under Xvfb (`eng/WPF-NT/atspi/atspi-e2e.sh`, passing).
- **Windows, UI Automation** (done, verified on demand by the Windows workflow): the SDL backend subclasses its windows
  and answers `WM_GETOBJECT` with WPF's root provider as `HwndTarget` does; UIA identifiers come from UIAutomationCore
  on Windows and `UIElementAutomationPeer` bounds are computed for platform windows.
- Android (TalkBack) and iOS (VoiceOver): section 9.6. macOS: not yet.

### 7.6 Dialogs

WPF's `MessageBox` and `Microsoft.Win32.OpenFileDialog`, `SaveFileDialog` and `OpenFolderDialog` keep their API; outside
Win32 they go through `IPlatformDialogs` (`WpfNt.Platform.Dialogs`, `IPlatform.Dialogs`) instead of user32's
`MessageBox` and the shell's `IFileDialog`:

- **Interface.** `ShowMessageBoxAsync` (title, text, buttons, icon, default button, right-aligned and right-to-left
  options, owner) and `ShowFileDialogAsync` (open, save or folder; title, initial folder, proposed name, filters parsed
  from WPF's filter string, filter index, default extension, multiselect, overwrite prompt, hidden files, owner). Both
  return tasks; a dialog the platform cannot show answers `Unavailable` and WPF NT shows its own.
- **WPF side** (`src/Microsoft.DotNet.Wpf/src/PresentationFramework/WpfNt/Dialogs`; upstream edits in PATCHES.md). `MessageBox.ShowCore` and
  `CommonItemDialog.RunDialog` call `PlatformDialogHost`: the thread's windows are disabled for input, a nested
  dispatcher frame runs until the task completes (rendering, timers and bindings keep running), then the windows are
  enabled and the owner activated. The choice goes through WPF's own checks, as with the Win32 dialog: extensions added
  (`AddExtension`, `DefaultExt`), files that must exist, the overwrite prompt (skipped when the platform already asked),
  and `FileOk`/`FolderOk`; a rejected choice shows the dialog again with it. `SaveFileDialog.OpenFile` writes through
  the platform when its location is not a path (mobile document pickers).
- **WPF NT's own dialogs**, drawn by WPF and styled by the application's theme: a message box with Win32's layout (icon,
  text, a band of buttons; default and cancel buttons, access keys, Ctrl+C copies it, it cannot be closed without a
  Cancel button) and a file dialog (places, location, the folder's entries with size and date, folders first, the file
  name with several quoted names, file types, hidden files). `WPFNT_DIALOGS=Nt` (or the `WpfNt.Dialogs` AppContext
  switch, `NativeUI.Dialogs`) selects them everywhere.
- **Backends.** Headless: answers scripted by tests (`HeadlessDialogs`: queued answers, handlers, the requests
  recorded). Linux and the BSDs (any backend): the XDG desktop portal's `org.freedesktop.portal.FileChooser` over the
  session bus with WPF NT's managed D-Bus client (moved from `WpfNt.Accessibility` to `WpfNt.Platform/DBus`), the
  owner passed as `x11:XID` on the X11 backend, case-insensitive glob filters; no portal, WPF NT's own file dialog;
  message boxes are WPF NT's own. Windows (native backend): user32's `MessageBox` and `IFileOpenDialog`/`IFileSaveDialog`
  called through their vtables (NativeAOT-safe; a multithreaded apartment shows them on an STA thread of their own).
  macOS: `NSAlert`, `NSOpenPanel` and `NSSavePanel` as sheets on the owner (completion handlers are Objective-C blocks
  built in managed code), `runModal` for an alert without owner. Android: `AlertDialog`; the Storage Access Framework's
  `ACTION_OPEN_DOCUMENT` (documents copied into the cache), `ACTION_CREATE_DOCUMENT` (written through `OpenFile`) and
  `ACTION_OPEN_DOCUMENT_TREE`. iOS: `UIAlertController` and `UIDocumentPickerViewController` (opened documents copied
  by the picker, a save exports a file the user places, folders kept security-scoped).
- **Tests.** `PlatformDialogTests` (headless: requests, scripted and late answers with the owner disabled and the
  dispatcher rendering, WPF's checks and re-shows, WPF NT's own dialogs driven by clicks and keys, snapshots);
  `tests/WPF-NT/Apps/DialogProbe/scripts/x11-dialogs.sh` (X11 backend under Xvfb with openbox, xdg-desktop-portal and
  its GTK backend, driven by xdotool: portal open, save, folder and cancel; WPF NT's message box and file dialogs).
- **Not yet.** Windows, macOS, Android and iOS have not run (the workflows that would show them are listed in
  FEATURES.md); macOS panels and the mobile pickers offer only the types of the filter selected first (no list of types); custom places
  (`CustomPlaces`) and `ClientGuid` are ignored outside Win32; `ShowReadOnly`, `ForcePreviewPane` are ignored.

### 7.7 Screen coordinates

WPF NT's screen coordinates are those of Microsoft's WPF: **device pixels** of the virtual desktop, the units of
`IScreens` (`Screen.Bounds`, `WorkArea`). `Visual.PointToScreen` and `PointFromScreen` (`PointUtil.ClientToScreen`:
the window's `IPlatformWindow.ScreenPosition` plus the client point times the window's scale), the screen positions of
input and drops (`ScreenToClient` of the backends) and the Win32 compatibility layer's `GetCursorPos`,
`ClientToScreen`, `GetMonitorInfo` are in device pixels. Device-independent units (1/96 inch) are, as in Microsoft's
WPF, `Window.Left`/`Top` (device pixels divided by the window's scale), `SystemParameters` (`PrimaryScreenWidth`,
`WorkArea`, `VirtualScreen*`: `GetSystemMetrics` divided by the system DPI) and positions relative to an element
(`Mouse.GetPosition`, `DragEventArgs.GetPosition`).

What a device pixel is, per backend: Windows, the physical pixels of the desktop (per-monitor DPI v2, as GDI); X11, the
pixels of the root window (`WPFNT_X11_SCALE` changes WPF's scale, not the pixels); macOS, points times the backing scale
of each screen (`MacScreens`: a point at (100, 50) of a Retina screen is (200, 100)); Wayland, the window's logical
position times its scale (Wayland has no global positions); SDL, SDL's window position times the window's pixel density
(pixels on Windows and X11, points times 2 on a Retina Mac); Android, iOS, the browser and the remote backend, the
pixels of their one screen (or page).

System.Drawing (SDM, SystemDrawing-NT 4.2.0-preview.5 or later) captures the screen (`Graphics.CopyFromScreen`) in the
window system's coordinates: physical pixels on Windows and X11, points on macOS, pixels of the portal screenshot on
Wayland. Where WPF NT's differ, WPF NT installs SDM's `ScreenCoordinateConverter.Current` when the platform is chosen
(`PlatformServices`; `PlatformScreenCoordinates`, from the backend's `IPlatformScreenCoordinates`), as soon as SDM is
loaded (WPF NT does not ship SDM: applications have it with the Windows Forms add-on or their own reference), so
`g.CopyFromScreen(element.PointToScreen(p), ...)` copies what is at `p`:

- **macOS**: the screens' device pixels to points, per monitor (a block keeps the scale of the monitor it starts on).
  Screens of different scales can overlap in device pixels (a 1x screen right of a Retina one starts at its width in
  points): there the monitor that contains the point first is used. Not yet run on a Mac.
- **Windows, X11**: none; WPF NT's device pixels are SDM's. Under Xvfb at 100, 150 and 200 %, `CopyFromScreen` at
  `PointToScreen` reads the right colors.
- **Wayland** (no mapping between the application's coordinates and the portal's screenshot), **SDL** (not mapped: on
  a Mac its device pixels would need the same mapping as the macOS backend), **Android, iOS, browser, remote** (no
  screen SDM can capture): none, and WPF NT's own converter is removed.

A converter the application (or winforms-nt) installed itself is kept. In Windows Forms code hosted by WPF NT
(docs/INTEROP.md), winforms-nt's screen coordinates are WPF's device-independent units (`BridgePlatform`), not device
pixels: `CopyFromScreen(Control.MousePosition, ...)` there is not converted. Tests: `ScreenCoordinatesTests`.

---

## 8. Testing and quality

### 8.1 Real WPF is the oracle

A **golden corpus** of small XAML scenes (one feature each, plus composite screens) is rendered by Microsoft WPF on a
Windows CI runner (`RenderTargetBitmap` and window capture, at 96/144/192 DPI) and by WPF NT's headless backend on
Linux, macOS and Windows. Each case is scored with a perceptual tolerance and tracked in a report; regressions block
merges. SDM's corpus harness (Windows golden job + Linux compare job) is the model.

Categories: shapes and strokes, brushes, transforms, clips, opacity and masks, effects, images and scaling, text
(per script, per formatting mode), every control in every theme and state, layout rounding/pixel snapping, DPI.

**Done** (first corpus, [FIDELITY.md](FIDELITY.md)): 125 scenes in `tests/WPF-NT/Fidelity/Scenes` (shapes, brushes,
opacity, clips, transforms, imaging, tile brushes, effects, text, Aero2 and Fluent controls, layout, flow documents)
with bundled Liberation fonts (OFL) so both sides use the same font files; a reference renderer on Microsoft's WPF
(`RenderTargetBitmap`) run by `wpfnt-fidelity.yml` on windows-latest, references committed under `References/96`;
`WpfNt.Fidelity` renders the corpus headless on Linux and reports differing pixels, channel deltas and SSIM per scene
plus FormattedText metrics (25 probes) against WPF's; per-scene thresholds in `baseline.json`, checked in CI (started by hand)
by `wpfnt-ci.yml`. First result: score 98.00 (mean SSIM x 100); text metrics identical to WPF's. Two renderer bugs
fixed with it (dash lengths scaled twice by the thickness; opacity of a visual applied per drawing instead of to its
content as a whole). Not yet: 144/192 DPI references; window-capture references; every control state (hover,
pressed, focused); non-Latin scripts; the known differences listed in FIDELITY.md (guidelines/pixel snapping,
`CombinedGeometry`, small-text gamma, bold/italic simulation, list markers, bitmap scaling filters, Fluent icon font).

### 8.2 Upstream tests

- System.Xaml.Tests and DrtXaml run on Linux first (System.Xaml has no native dependency).
- WindowsBase.Tests, PresentationCore.Tests, PresentationFramework.Tests: retargeted off `-windows`, run on all OSes.
- dotnet/wpf-test (Microsoft's broader UI suite) is evaluated for porting pieces later.

### 8.3 Text conformance

Line breaks, line widths, glyph advances, caret positions and hit-test results compared with real WPF on a multilingual
corpus (Latin, Cyrillic, Greek, Arabic, Hebrew, Devanagari and other Indic, Thai, CJK, emoji), for `TextBlock`,
`TextBox`, `FormattedText` and later `FlowDocument`.

### 8.4 Performance

Benchmarks per area (frame time for standard scenes at 1080p and 4K, full and dirty-region frames; text formatting;
layout; startup time; allocation per frame), compared with real WPF on the same Windows machine. Targets:

- Typical UI interaction (hover, typing, scrolling a list): ≤ 8 ms per frame at 1080p on 2 cores.
- Full-window repaint at 1080p: ≤ 16 ms; at 4K: measured, drives the GPU decision.
- No allocations per frame in steady state on the render thread.

Status ([PERFORMANCE.md](PERFORMANCE.md)): `tests/WPF-NT/Perf` (scenes, startup, comparison with Microsoft's WPF) and
`NorthwindDashboard --perf` (view switches, hover, row selection, scrolling, a board card drag, a fast pointer sweep,
render-thread allocations per frame), on the headless platform and on the native Windows backend
(`wpfnt-windows.yml`, `perf_only`: run 44436789970, before scrolling and render data comparison). In the Northwind Dashboard at 1600x1000, Release, headless:
hover 3-5 ms, row selection 7-9 ms and DataGrid scrolling 12-16 ms per frame meet the 8-16 ms range; dragging a board
card (22-25 ms) and view switches (about 140 ms, mostly layout and render data on the UI thread) do not yet; the
composition thread still allocates per frame (1.5-4 MB: polygons, paints, masks; halved by reusing layers, effect
buffers, rasterizer lists and flattening through transforms). A viewport that scrolled keeps a pre-painted scroll layer
(one viewport above and below, painted at idle and taken from frames, following the viewport; as WinForms NT's): wheel
steps and touch flings copy the strip they uncover from it, every such frame equal to a whole redraw; a wheel step is
one frame (the hover change under the pointer is in it); inertia advances once per frame. Flings on Android and iOS
devices are not measured yet.

### 8.5 Acceptance applications

`tests/WPF-NT/Apps/MvvmDemo` exercises control composition and MVVM data binding (goal 7) on every platform.

Microsoft's WPF Gallery and selected WPF samples (MIT, microsoft/WPF-Samples), plus open-source WPF libraries
(e.g. MahApps.Metro, Extended WPF Toolkit, CommunityToolkit.Mvvm-based apps) compiled against Microsoft WPF and loaded
unchanged (binary compatibility).

---

## 9. Engineering

### 9.1 Upstream base and tracking

- Base: dotnet/wpf `release/10.0` at the latest servicing tag (`v10.0.15` at the time of writing), matching the
  .NET 10 LTS target (decision D5). Servicing releases are imported as they ship; the base moves to `release/12.0` when
  .NET 12 LTS ships. Fixes from newer upstream branches are cherry-picked when needed.
- Import the managed sources with their paths under `src/` at a recorded upstream commit (`eng/upstream.json`).
  A branch `upstream` holds pristine imports; each new upstream release is imported there and merged into `main`.
- Changes to upstream files are minimal and recorded in `docs/PATCHES.md` (file, reason, kind). Large Win32-bound
  classes are split with partial classes so the platform-specific half is a new file rather than an edited one.
- Not built: WpfGfx C++, DirectWriteForwarder, PenImc, System.Printing C++/CLI, the designer, WindowsFormsIntegration.
  The sources WPF NT does not build (WpfGfx C++, the C++/CLI DirectWriteForwarder and the shared native headers, which
  stayed in the tree as the porting reference until `c8afae0`; PenImc, the native redist, System.Printing C++/CLI,
  UIAutomationClientSideProviders, WindowsFormsIntegration, Azure pipelines, `Documentation/`) are removed, listed in
  `docs/PATCHES.md` ("Removed upstream files") with the command that restores them. The porting reference is
  dotnet/wpf at the import commit (tag `v10.0.15`, commit `5961b581c906478ff6de63dc83090bbd4e9a5d9e`).

### 9.2 Build

- **Decision (phase 0):** keep dotnet/wpf's own Arcade-based build. It turned out to work on Linux and macOS with
  `dotnet build` once three things are handled (system Perl, case-insensitive item paths, native project
  references), all done in WPF NT's build hooks (`eng/WPF-NT/`) without editing upstream project files. This keeps
  upstream merges cheap and gives Microsoft's public-key signing (decision D3) for free.
- `WPF-NT.slnx` lists every managed project; `dotnet build WPF-NT.slnx -c Release -p:Platform=x64` builds them.
- Native projects (WpfGfx, PenImc, the native redist) are dropped; the two C++/CLI projects are replaced by C#
  projects with the same assembly names (`src/Microsoft.DotNet.Wpf/src/DirectWriteForwarder.Managed`, `src/Microsoft.DotNet.Wpf/src/System.Printing.Managed`).
- Generated sources stay checked in (mcg output, BAML known types, AvTrace); mcg/csp (`eng/WPF-NT/tools/mcg`,
  `eng/WPF-NT/tools/csp`) regenerate them, on Windows for now (csp runs on .NET Framework).
- Target framework: `net10.0` (LTS; + `net10.0-ios`, `net10.0-android` for mobile backends); move to `net12.0` (next
  LTS) when it ships (decision D5).
- API parity gate: `eng/WPF-NT/tools/ApiParity` compares the public surface with Microsoft's shipped assemblies
  (0 missing APIs today); the upstream ApiCompat targets are to be re-enabled as well.
- Strong naming: public-signed with Microsoft's public keys, same assembly names and versions (decision D3).

### 9.3 Packaging and app model

- One NuGet package that is also an MSBuild project SDK, `IceTeaGroup.WPF-NT` (`<Project Sdk="IceTeaGroup.WPF-NT">`), which wires the XAML
  markup compiler (PresentationBuildTasks, `Microsoft.WinFX.targets`), references, platform backends and RIDs, without
  the `-windows` TFM or `UseWPF`.
- **Status:** done for desktop, Android and iOS projects ([PACKAGING.md](PACKAGING.md)). One package, `IceTeaGroup.WPF-NT`, is
  the project SDK (`<Project Sdk="IceTeaGroup.WPF-NT">`) and holds everything: the markup compiler, the assemblies (x64 and arm64
  builds), the SDL3 backend with SDL3 per RID, the Android, iOS and native Windows backends; the SDK references
  them from its own folder by target framework, RID and architecture. Class libraries use the same SDK or the same
  package as a `PackageReference` (it declares the `MSBuildSdk` and `Dependency` package types). Packed by
  `eng/WPF-NT/pack-sdk.sh` and published to GitHub Packages by `.github/workflows/wpfnt-packages.yml` (next to the
  interim `WpfNt.Prebuilt`); it replaced `WpfNt.Sdk`, `WpfNt.Runtime` and `WpfNt.Platform.*`. Desktop applications are
  RID-specific by default. Packages built for Microsoft's WPF restore their `-windows` assets and their
  `Microsoft.WindowsDesktop.App.WPF` framework reference is dropped (MahApps.Metro and Microsoft.Xaml.Behaviors.Wpf
  build; Behaviors compiled from source runs). `samples/HelloSdk` builds from the packages alone, runs headless and
  as NativeAOT on Linux. Open: Visual Studio's .NET Framework MSBuild cannot load the net10.0 markup compiler; templates.
- `dotnet new wpfnt` templates for desktop, iOS and Android.
- Dependency on `System.Private.Windows.Core` (WinForms repo) for clipboard/DnD is removed in favour of the PAL.

### 9.4 NativeAOT and trimming

Required for iOS and recommended elsewhere for startup time. WPF depends on reflection (XAML/BAML, data binding,
`DependencyProperty` registration, resource lookup). Plan: run trimming/AOT analyzers early; annotate; a BAML
known-types path already avoids most reflection for framework types; user types are rooted by the markup compiler
(generate a rooting file). A phase-0 spike measures the gap.

### 9.5 Repository layout

```
src/Microsoft.DotNet.Wpf/      dotnet/wpf sources (imported at v10.0.15; edits listed in docs/PATCHES.md)
eng/                           dotnet/wpf build infrastructure (its Windows packaging projects are not kept)
eng/WPF-NT/                    WPF NT build hooks (WpfNt.props/.targets, PathCasing.targets, WpfNtApp.targets), tools, and the
                               NuGet packaging (sdk/WPF-NT, pack-sdk.sh; docs/PACKAGING.md)
src/Microsoft.DotNet.Wpf/src/  dotnet/wpf's projects, and WPF NT's beside them (files added after the import):
  WpfNt.Platform/              PAL interfaces, platform selection, headless platform
  WpfNt.Platform.{X11,MacOS,Windows,Sdl,iOS,Android}/       platform backends
  WpfNt.Modern/, WpfNt.Accessibility/                       modern controls, platform accessibility
  PresentationCore/WpfNt/      compiled INTO PresentationCore: managed milcore (composition engine, render walk,
                               geometry utilities), managed WIC, imaging, text
  PresentationFramework/WpfNt/, UIAutomation/UIAutomationTypes/WpfNt/    compiled into those assemblies
  Shared/WpfNt/                compiled into the WPF assemblies that need it (user32 shims)
  DirectWriteForwarder.Managed/  C# replacement of the C++/CLI assembly (text interface); the C++/CLI
                               DirectWriteForwarder/ it was ported from is in dotnet/wpf
  System.Printing.Managed/     C# replacement of the C++/CLI assembly (stub)
  WindowsFormsIntegration/     WPF NT's WinForms interop; Themes/PresentationFramework.{Android,iOS}/: mobile themes
tests/WPF-NT/                   spikes, smoke tests (and later the golden corpus, text conformance, benchmarks)
docs/                          this plan, PATCHES.md, status
```

`src/Microsoft.DotNet.Wpf/` keeps dotnet/wpf's layout and file names exactly, so the 6,400+ unmodified files are at
the same paths as upstream and merges of new dotnet/wpf releases conflict only where `docs/PATCHES.md` lists edits.
WPF NT's code sits in folders of its own inside that tree (`WpfNt.*` projects, `WpfNt` subfolders of the upstream
projects it is compiled into), which upstream never has (docs/PATCHES.md, "WPF NT code in the upstream tree").
dotnet/wpf's Windows packaging projects (`packaging/`), its solution, its C++ and the other files WPF NT neither
builds nor ships are not kept (it ships `WpfNt.*` packages and uses `WPF-NT.slnx`): the list is in
`docs/PATCHES.md`, "Removed upstream files".

The composition engine is compiled into PresentationCore rather than a separate assembly: it implements
PresentationCore's own native entry points and needs its internal types (`DUCE`, `SafeMILHandle`, command structs).

### 9.6 Mobile app model

- iOS: a `UIApplicationDelegate` hosts the WPF `Application`; one full-screen `Window` (others become modal sheets or
  in-window overlays); safe areas exposed as attached properties.
- Android: an `Activity` hosts the `Application`; lifecycle (pause/resume, low memory) mapped to WPF events.
- Nested blocking frames (`ShowDialog`, `MessageBox.Show`) cannot block the platform's main thread on iOS/Android: WPF
  runs on a UI thread of its own with a blocking loop (as on the desktop), the main thread keeps the platform's UI
  (Android: done, see below). For code that must not run a nested loop, `Window.ShowDialogAsync()` (an extension in
  `WpfNt.Windows.WindowExtensions`, PresentationFramework) shows a modal dialog without a nested frame on every platform
  window and returns a `Task<bool?>` completed when it closes (with Win32 windows it runs `ShowDialog` from a dispatcher
  callback). Prefer it in async handlers, in code that must not be re-entered while a dialog is open, and on mobile.
- Touch → WPF's pointer/touch/manipulation stack (`System.Windows.Input.Manipulations` is already managed).

**Status (Android).** `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android` (net10.0-android) is a working Android backend, verified with
the Northwind Dashboard (`samples/NorthwindDashboard.Android`) on API 28 emulators in software emulation, as a phone
(portrait, Phone profile) and a tablet (landscape, Tablet profile); screenshots in `docs/images/android/`.
- Threads: WPF (dispatcher, layout, input handling, rendering) runs on a thread of its own, the UI thread, with a
  blocking platform loop (`AndroidDispatcherLoop`, a `ManagedDispatcherLoop`: queued input and delayed actions are its
  platform events), so nested dispatcher frames work: `Window.ShowDialog` (the sample's order dialog is a real modal
  dialog again), `Dispatcher.PushFrame`, `DispatcherOperation.Wait`. Android's main thread keeps the activity, the view,
  the surface, input, the input method and accessibility: it queues input to the UI thread and never waits for it, so
  slow WPF work cannot make the app "not responding"; Android UI calls (soft keyboard, input method restarts, system bar
  icons, `Activity.Finish`) go back to the main thread (`AndroidPlatform.RunOnMainThread`). A compositor thread copies
  the windows' frames into the surface (`ANativeWindow`); `surfaceDestroyed` waits for a frame being copied.
- `WpfNtActivity` hosts the application: it creates the platform, starts the UI thread once the view has its size and
  calls the app there (`OnStartWpf`; no `Application.Run`), and handles Back. The application lives as long as the
  process: an activity created again (after Back) shows the same windows (`AndroidPlatform.AttachView`).
- Lifecycle: pause/resume raise `Window.Deactivated/Activated` on the active window and `Application.Deactivated/
  Activated` (`PlatformServices.ApplicationActivationChanged`, WPF NT's `WM_ACTIVATEAPP`); stop/start stop and resume
  rendering (`IPlatformWindowClient.OnVisibilityChanged`: the composition target's rendering is disabled, and enabled
  again with a full frame); `onTrimMemory`/`onLowMemory` drop the frame copies of hidden windows and collect garbage.
  Rotation and other configuration changes resize the windows without restarting the activity.
- Safe areas: the activity draws edge to edge (transparent status and navigation bars, `layoutInDisplayCutoutMode`
  short edges, `adjustResize`); the view's window insets give the system bars and display cutout
  (`AndroidPlatform.SafeAreaInsets`, dp) and the soft keyboard (`KeyboardInset`); ownerless windows fill the area inside
  them (the screen's work area), dialogs and popups stay inside it, the window's edge pixels continue under the bars,
  and the bars' icons turn dark or light with the colors under them. When the keyboard opens, the window shrinks above
  it and the focused element is brought into view (`InsetsChanged`).
- Windows: ownerless top-level windows fill the work area, owned windows (dialogs) keep their size above a dimmed
  backdrop and are modal for touch (and for accessibility), popups (combo boxes, menus, tooltips, the command palette)
  are separate platform windows at their bounds. `Scale` is the display density, so logical units are dp.
- Input: every finger is a WPF touch device (`AndroidTouchDevice`, a `TouchDevice`): TouchDown/Move/Up with capture,
  and manipulations on elements with `IsManipulationEnabled` (ManipulationStarting/Started/Delta/Completed with pinch
  scale, rotation and translation from two fingers, inertia). The first finger is also the left button unless its touch
  was handled or is manipulated: tap = click, two quick taps = double click, drag with capture; on a scroll viewer a
  drag pans it (with fling; a scroll viewer's own touch panning is released so it does not pan twice), a still press
  then move is a mouse drag; controls that scroll on the wheel get wheel notches; a long press on a text box selects the word under
  the finger with Android's selection UI (`TextSelectionUi`: teardrop handles in the theme's accent color, dragged with
  the finger, a WPF adorner; the native floating toolbar, `ActionMode.TYPE_FLOATING`, with Cut/Copy/Paste/Select all
  acting through WPF's commands; in empty text the caret's handle and Paste; `NativeUI.TextSelection = NativeUIMode.Nt`
  turns it off), a long press on another element with a `ContextMenu` opens it. The soft keyboard follows the keyboard
  focus (editable `TextBox`/`PasswordBox`); the input connection's composing text is a WPF composition
  (`IPlatformWindowClient.OnComposition`, below): `setComposingText` raises `TextInputStart`/`TextInputUpdate` and
  shows the word underlined in place, `finishComposingText` keeps it, `commitText` replaces it (`TextInput`) or is
  typed text; deletions go through `EditingCommands`; the input method's cut/copy/paste/select all map to
  Ctrl+X/C/V/A. Back sends Escape to an open popup, else closes the top dialog. Android 16 no longer calls
  `OnBackPressed` for applications that target it (predictive back): the activity also registers an
  `OnBackInvokedCallback` (API 33+), which Android 13 to 15 ignore unless the manifest opts in, so Back reaches WPF NT
  once on every version (before, Back with a popup open on Android 16 left the app).
- Verified with real input (CI runs 44114005689 and 44117004737; `wpfnt-ci.yml` started with "Android emulator input
  tests" from now on: the trimmed, AOT-compiled
  APK on Android 14 and 16 emulators, Pixel 6 profile, Gboard; `eng/WPF-NT/android-input-test.sh` drives
  `samples/NorthwindDashboard.Android/InputTestWindow.cs`, `--es test input`, with `adb shell input`, raw multi-touch
  events and `uiautomator`, and checks what the page logs): tap (click), focus and the soft keyboard showing, typing,
  a tap outside the text box (focus cleared, keyboard closed), moving between text boxes (keyboard stays), Gboard's
  composition underlined in place and committed by space (Android 14; Android 16's Gboard commits each letter, see
  below), Back closing the keyboard, then a combo box's popup (the app stays), then leaving the app, choosing a popup
  item, drag to scroll (447 dp for a 456 dp drag) and fling (1330 dp), a two-finger pinch (scale 3.7), a long press
  selecting a word with the floating toolbar, Copy and Paste through the system clipboard, rotation to landscape and
  back without restarting the activity, the uiautomator tree (names, automation ids as `resource-id`, bounds equal to
  WPF's), and TalkBack (a touch focuses a button without clicking, a double tap activates it). Screenshots:
  `docs/images/android/input-*.png`. Fixed on the way: Back on Android 16 (above) and the system font size on scaled
  screens (`SystemFonts.MessageFontSize` and the window's default `FontSize` were 2 units at Android's 2.625 scale:
  `User32.SystemParametersInfo` gave the LOGFONT heights at 96 dpi while WPF divides them by the system dpi).
- Pen: `TOOL_TYPE_STYLUS`/`TOOL_TYPE_ERASER` motion events (touching, hovering, batched samples) are WPF pen input
  (`IPlatformWindowClient.OnPen`, `PenInput`): WPF's own pointer stylus stack (`PointerLogic`, `PointerTabletDevice`,
  `PointerStylusDevice`, stylus plug-ins, `DynamicRenderer`) runs outside Win32 on WPF NT's managed WM_POINTER
  functions (`PlatformPointers`: one integrated pen, tip and eraser cursors, X/Y, tip pressure 0-1023, tip switch,
  barrel button), fed by `PlatformStylusInputProvider` (WPF NT's `HwndPointerInputProvider`); so StylusDown/Move/Up,
  InAirMove, InRange/OutOfRange with pressure, `Inverted` for the eraser and the barrel `StylusButton`, and the mouse
  promotion Windows does (`MouseEventArgs.StylusDevice` is the pen). `InkCanvas` draws with pressure and erases with
  the eraser end (verified on the emulator with `sendevent` pen strokes, `ABS_MT_TOOL_TYPE` pen and `ABS_MT_PRESSURE`;
  `--es test ink`). The stack runs on every platform outside Win32 (an `InkCanvas` failed without a stylus logic
  before), mouse-only platforms simply report no pen.
- Clipboard: `IPlatform.Clipboard` (`AndroidClipboard`, `ClipboardManager`): `System.Windows.Clipboard` outside Win32
  shares text, HTML (`DataFormats.Html` as CF_HTML ↔ `ClipData.newHtmlText`), web links (`UniformResourceLocatorW` ↔
  URI items), files (`DataFormats.FileDrop` ↔ content URIs of `ClipboardFileProvider`, a content provider registered
  by its attribute; pasted content URIs of other apps are copied to the cache directory, up to 64 MB) and images
  (`DataFormats.Bitmap` as PNG ↔ an `image/png` content URI; pasted images are decoded by Android) through
  `IPlatformClipboard.GetContent/SetContent`; the whole data object stays in the process while the system clipboard
  holds what it placed (a token in the clip's label), and the clipboard's change listener (`IPlatformClipboard.Changed`)
  invalidates what WPF NT read. WPF has no public clipboard-changed event; the hook is the platform interface.
- Accessibility: `AccessibilityBridge` exposes WPF's automation peers (`OnCreateAutomationPeer`) of the visible
  windows as virtual views of the host view (an `AccessibilityNodeProvider`): name, Android widget class from the
  control type, bounds clipped by scroll viewers, enabled/focused/checked/selected/password/editable/range state, and
  actions (click via Invoke, Toggle, SelectionItem or ExpandCollapse; expand/collapse; scroll forward/backward via
  Scroll or RangeValue; set text via Value; focus; accessibility focus; explore by touch). The UI thread snapshots the
  tree after frames (at most every 300 ms once a service asked); TalkBack and `uiautomator dump` read it on the main
  thread. The window's root peer is connected (given the window's handle, as `WM_GETOBJECT` does) so that peer
  providers (grid items, selections) exist; element bounds come from the visual tree (`TransformToAncestor`, clipped),
  the parts the modern controls draw report their own screen bounds; peers without an element or bounds (DataGrid cell
  items) pass their children to their parent. Verified with `uiautomator dump` (the dashboard's Orders view: header,
  period and status chips as selected list items, the search box, the grid's rows with order numbers, customers and
  amounts); the emulator image has no TalkBack, so the actions were not driven by a screen reader. Events: outside
  Win32 `AutomationPeer.RaiseAutomationEvent`, `RaisePropertyChangedEvent`, `RaiseNotificationEvent` and
  `ListenerExists` go to `PlatformServices.AutomationEvents` (`IPlatformAutomationEvents`, the bridge while an
  accessibility service is on): `AutomationProperties.LiveSetting` is the node's live region (polite/assertive);
  `LiveRegionChanged` (or a live region's text changing between snapshots) sends `TYPE_WINDOW_CONTENT_CHANGED` with
  `CONTENT_CHANGE_TYPE_TEXT` on that node; notifications are announcements; focus, invoke and selection events and
  property changes are the matching view events and content changes. The dashboard's period subtitle is a polite live
  region (verified with `adb shell uiautomator events`: `docs/images/android/phone-live-region-events.txt`).
- Fonts: `/system/fonts` (WPF NT's system font collection reads `IPlatform.FontDirectories` on Android); Segoe UI,
  Arial, Tahoma, Verdana, Calibri and unknown web fonts such as Inter map to Roboto, serif families to Noto Serif,
  monospace ones to Droid Sans Mono (`Fonts.cs`, Android only).
- Runtime: Mono, the production .NET runtime on Android and iOS (CoreCLR on mobile is experimental and has no iOS
  support). System.Xaml's CoreCLR-only constructor fast path (`XamlTypeInvoker`) is skipped outside Windows.
- Trimming and AOT (`eng/WPF-NT/WpfNt.Trimming.targets`): WPF finds types and members by reflection (XAML, bindings,
  type converters), so the WPF NT assemblies, the application and the BCL type-converter assemblies are kept whole
  (`TrimmerRootAssembly`, `RootMode="All"`); everything else is trimmed. WPF generates no code at run time.
  PresentationUI (WinForms-based XPS dialogs) is packaged on Android but not AOT-compiled (its WinForms references
  stop the AOT compiler; the theme's `DocumentViewer` style needs its types, so Mono JITs it), and interpreted on iOS (`MtouchInterpreter`). Verified: the Northwind Dashboard as a
  trimmed, Mono-AOT-compiled APK (`PublishTrimmed`, `RunAOTCompilation`, 35 MB) runs on the emulator (again after the
  UI-thread work: Orders, the modal order dialog, the accessibility dump), and as a
  NativeAOT Linux executable (`PublishAot`, the no-JIT model iOS imposes) renders all 24 snapshots (8 views x 3
  profiles) pixel-identical to the JIT build. Applications must avoid reflection-based JSON (the sample uses the
  System.Text.Json source generator).
- Trimming/AOT warnings (NativeAOT publish of the Northwind Dashboard): 59 before, 23 now, none from WPF NT code.
  Fixed in WPF NT: the platform selection (`WpfNtPlatformAttribute` and the platform type annotated with
  `DynamicallyAccessedMembers`), WpfNt.Modern (column and cell types annotated for `Clone`/`GenerateElement`;
  `CardTemplate`/`NodeTemplate` annotated, created through `TemplateTypes`; `QueryBuilder.ToJson` writes with
  `Utf8JsonWriter` instead of reflection-based `JsonSerializer`; every lookup of data members by name goes through
  `Common/DataMembers.cs`, the one audited place, justified like WPF bindings by the rooting below), the markup
  compiler's generated `_CreateDelegate` (`[DynamicDependency]` on the class's methods, docs/PATCHES.md) and the
  sample (`ResponsiveLayout` takes the container's annotated type; an `ObservableCollection` instead of the
  `BindingList` whose constructor requires unreferenced code). The 23 that remain are upstream or BCL and safe under
  the rooting of `WpfNt.Trimming.targets` (System.Xaml, WindowsBase, PresentationCore, PresentationFramework, the
  WPF NT assemblies, the application and the BCL type-converter assemblies kept whole):
  - IL2104 (8) and IL3053 (7) summarize each assembly's warnings (`-p:TrimmerSingleWarn=false` lists about 550):
    XAML/BAML object creation and property setting by name, type converters from attributes, bindings and
    `TypeDescriptor` (IL2026/IL2070/IL2072/IL2075/IL2080...), all on rooted assemblies whose members are kept;
    COM interop (IL2050, IL3052: spell checker, OLE, UI Automation client side, WinRT projections) and
    `Marshal.SizeOf`/function pointers, reached only with Win32; `DynamicMethodRuntime` (partial trust only, never
    used); `Enum.GetValues`, `ArrayList.ToArray(Type)`, `Array.CreateInstance` and `MakeArrayType` over reference or
    enum types (work under NativeAOT); `MakeGenericType`/`MakeGenericMethod` in System.Xaml for `x:TypeArguments`,
    `ICollection<T>.IsReadOnly` and dictionary writing (XAML writing; generic XAML types over value types would need
    their instantiations rooted by the application); System.Configuration.ConfigurationManager and
    System.Private.Windows.Core (type names from configuration files and BinaryFormatter-based clipboard formats, not
    used); UIAutomationProvider (COM).
  - IL3000 (3): `Assembly.Location` in single-file apps: `ContentFilePart` (pack `siteoforigin:` falls back to the
    application directory), WinRT (Windows only), `SerializerDescriptor` (XPS serializer plug-ins from the registry,
    Windows only). IL3002 (4): `Module.FullyQualifiedName`/`Marshal.GetHINSTANCE` in `TextRangeSerialization` (XAML
    clipboard format, the module name is informational) and `SplashScreen` (Win32 only).
  - IL2026 (1): `DesigntimeLicenseContextSerializer` (design-time licensing in the rooted
    System.ComponentModel.TypeConverter, never used at run time).
  The NativeAOT binary renders the 33 snapshots of `--snapshot` with `NW_SNAPSHOT_EXTRAS=1` pixel-identical to the
  JIT build (`compare -metric AE`: 0).
- iOS: see **Status (iOS)** below.
- Input method compositions (all platforms): `IPlatformWindowClient.OnComposition` (start; update with text, caret
  and input/converted/target clauses; commit; cancel; the default enters committed text) and
  `IPlatformWindow.SetTextInputArea`/`EndComposition`. In a text editor, `PlatformImeComposition` (WPF NT's
  `ImmComposition`) puts the composition into the text through WPF's `FrameworkTextComposition` path:
  PreviewTextInputStart/TextInputStart, PreviewTextInputUpdate/TextInputUpdate, then TextInput with the result, in one
  undo unit, underlined per clause by WPF's `CompositionAdorner` (thick under the clause being converted); cancel
  removes it; focus moving, the caret moving or the text changing from code end it as shown and tell the input method;
  elsewhere a core `TextComposition` raises the same events. Android's input connection and SDL3's
  `SDL_EVENT_TEXT_EDITING` (with `SDL_HINT_IME_IMPLEMENTED_UI=composition`, `SDL_SetTextInputArea` at the caret or the
  composition for the candidate window, `SDL_ClearComposition`) use it.
- Open (Android 16 emulator): the first letter typed right after a text box got the focus was lost in some runs (not
  on Android 14), and Gboard on Android 16 committed each letter at once instead of composing (it showed suggestions,
  but the editor showed it no text around the caret). Changed since (not yet run on the emulators): a focus change
  raised LostKeyboardFocus and GotKeyboardFocus, and both restarted the input method (the second restart replaces the
  connection the input method may already be typing into; calls on a replaced connection are dropped): it now
  restarts once. The input connection shows the focused `TextBox`'s text to the input method: `AndroidIme` sends the
  text, the selection and the number of the last applied edit (`EditorState`) to the main thread after every change;
  the connection is a full editor over a copy of it (`BaseInputConnection` with the view's `SpannableStringBuilder`),
  which the input method edits ahead of WPF and reads back (`getTextBeforeCursor`/`AfterCursor`, `getSelectedText`,
  `getExtractedText` with its monitor), each edit sent to WPF numbered; once WPF has applied every edit, a difference
  (keys, taps, code) replaces the copy and the input method gets `updateSelection`. `setComposingRegion` makes the
  range a WPF composition of its text, `setSelection` selects in the text box, `deleteSurroundingText` deletes exactly
  those code units around the selection (also in code points), and the selection and composing region are reported
  after every edit (once per batch edit). Password and rich text boxes keep the empty editor. The input connection's
  calls, restarts and connection numbers are traced (`setprop log.tag.WpfNt DEBUG`).
- Not yet: Android's selection UI is verified for `TextBox`; `RichTextBox` (symbol offsets of its document: word,
  handles, toolbar) and `PasswordBox` (the toolbar alone with Paste and Select all, no Copy or Cut) are implemented
  and in the emulator script, not yet run. It has no magnifier, a drag after the long press, or handle snapping by word; tilt of the pen is
  reported but WPF's pointer stack keeps only X, Y, pressure and buttons; the pen's interaction gestures (flicks,
  press-and-hold) need ninput.dll and are off outside Win32; images pasted from the clipboard in other formats than
  Android decodes are not read; SDL3's compositions were driven through SDL's event queue on X11 (Xvfb:
  `HELLO_IME=1` in `tests/WPF-NT/Apps/HelloWindow` pushes `SDL_EVENT_TEXT_EDITING`/`TEXT_INPUT` as an input method does;
  `docs/images/sdl-ime-session.txt`), not by a real IBus/Fcitx session here.

**Status (iOS).** `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS` (net10.0-ios, a plain SDK project like the Android one) is the iOS and
iPadOS backend, a port of the Android design, with the Northwind Dashboard as its sample
(`samples/NorthwindDashboard.iOS`) and a CI job that runs the dashboard's scripted tour in the iOS Simulator on a
macOS runner (`.github/workflows/wpfnt-ios.yml`: an iPhone in portrait, an iPad in landscape, a screenshot per step
for `docs/images/ios/`). iOS cannot be built on Linux; `eng/WPF-NT/ios-compile-check.sh` type-checks the backend (and
the sample's own code) against the iOS reference assembly from nuget.org there.
- Verified (CI, iOS 26.2 simulators, iPhone 17 Pro and iPad Pro 11-inch (M4)): the Northwind Dashboard renders and
  runs its whole tour on the iPad (run 43776156409; the simulator build runs on Mono's interpreter): the Overview, the
  scrolled Overview, Orders, the modal order dialog over the dimmed backdrop, and Sales
  (`docs/images/ios/northwind-ipad-*.png`, cropped to the app's window). So composition, fonts, text, charts, the
  DataGrid, scrolling and `ShowDialog` work on iOS. The platform starts, WPF's UI thread runs, the simulated system's
  fonts are found (300 families), the safe area is reported (iPhone: 186/102 px top/bottom at scale 3). Two runs before
  that the window stayed black: PresentationUI had been left out of the iOS app and the theme's `DocumentViewer` style
  needs its types (now interpreted, see below). The device build (ios-arm64, full AOT, trimmed) compiles. Open:
  - The iPhone renders too (run 43870838634, attempt 2): the whole tour, with the screenshots matching their steps
    (`docs/images/ios/northwind-iphone-*.png`, the phone layout: menu button, stacked cards, a narrower table). The
    view's presentation log is healthy at every step (app active, scene foreground-active, window key, layer
    contents set, every composed frame presented). Earlier iPhone runs were flaky: once nothing was printed, once
    every screenshot was white (the view not on screen) after iOS 26 refused a portrait request for a phone already
    in portrait. That request is now skipped when the orientation already fits, the tour waits for each screenshot
    (`--shot-ack`, a marker file in the app's temporary folder) since the simulator's console output can arrive a
    minute late, and the script relaunches a silent app once after 3 minutes. Whether the white screen came from the
    orientation request is not proven; watch for it.
  - The iPad (iPadOS 26) runs the app in a resizable window (the simulator's windowing mode), not full screen, and in
    portrait: `UIRequiresFullScreen` no longer forces full screen, so the landscape request is refused. Not a WPF NT
    issue, but the tour's landscape shot is still missing.
  - Input with XCUITest (`tests/WPF-NT/iOSUITests`, generated with XcodeGen on the runner; the iOS workflow's
    "Input UI tests" step, or a manual run with scope `input` for that step alone): touches synthesized by the
    simulator and the soft keyboard on the input test page (`--test input`). Verified (run 44114169183): a tap clicks,
    a tap on a text box focuses it and shows the keyboard, keys typed on the soft keyboard enter text, a tap outside
    clears the focus and hides the keyboard, moving between text boxes keeps it; the accessibility tree XCUITest
    reads (what VoiceOver gets): elements by automation id (`accessibilityIdentifier`), the button trait, a text
    box's label and value, static texts. Runs 44124204222 and 44131905766 added: the window back to full height once
    the keyboard is gone, drag to scroll (253 pt for a 262 pt drag), fling (409 pt), a combo box's popup and an item
    chosen by a tap, a double tap selecting a word, the long-press context menu's Copy and Paste through
    `UIPasteboard`, rotation to landscape and back with taps landing right. Open: XCUITest's pinch reaches the
    element with two touches but gives no manipulation; marked text (the simulator's Japanese keyboard could not be
    enabled from the command line); text copied by another application (the test runner) was not seen while the app
    stayed in the foreground, and reading it would show iOS's "Allow Paste" prompt as soon as a text box took the
    focus (WPF updates its Paste command): fixed since (change count checked on touches and keys; formats peeked with
    `IPlatformClipboard.PeekContent`, content read on paste) and verified by run 44149680557 (21 of 23 scenarios
    pass, pinch fails, marked text is skipped; the tour and the device build pass too). Next run (prepared, not yet
    run): the pinch's ManipulationCompleted came with no ManipulationDelta (scale 1.00), as when the moves reach WPF
    without a rendering frame between them (WPF's manipulation processor samples the fingers on
    `CompositionTarget.Rendering`, and a lifted finger is dropped before its last position is processed); the view
    now merges the moves the UI thread has not handled yet (Mono's interpreter runs the simulator build), and the page
    reports the touch moves and deltas it got. Marked text is driven through the text input view's
    `setMarkedText:selectedRange:`/`unmarkText` ("Compose" on the page) and with a Japanese keyboard in the app's
    `AppleKeyboards` launch defaults; a hardware keyboard through `XCUIElement.typeKey` (Command+A, a letter); media
    through "Play media"; the whole input test on the iPad with the workflow's scope `input-ipad` (iPadOS's windowed
    layout, the iPad keyboard; split view is not driven). Before those runs, the
    keyboards, the clipboard, VoiceOver and the Pencil were implemented and type-checked but not exercised
    (the tour drives the dashboard from code).
- Threads (as on Android): WPF runs on its own UI thread ("WPF NT UI", 16 MB stack) with a blocking loop
  (`IosDispatcherLoop`, a `ManagedDispatcherLoop` over queued input and delayed actions), so `ShowDialog`,
  `MessageBox.Show` and `Dispatcher.PushFrame` work; UIKit's main thread keeps the application, the view, input, the
  keyboard and accessibility, queues input to the UI thread (`IosPlatform.PostInput`) and never waits for it (except
  once for the first accessibility snapshot); UIKit calls go back to the main thread (`RunOnMainThread`, GCD's main
  queue). A compositor thread composes the visible windows (owned windows over a 45 % dimmed backdrop, popups on top)
  into a BGRA premultiplied buffer that is the layer's contents (`CGImage` over pooled native memory,
  `kCGImageAlphaPremultipliedFirst | ByteOrder32Little`, WPF's own pixel format: no conversion), set on the main thread.
- `WpfNtAppDelegate` hosts the application, with one window scene (`WpfNtSceneDelegate`; the SDK adds the scene manifest
  that the iOS 27 SDK requires, `WpfNtSceneManifest=false` leaves it out): it creates the
  `UIWindow`, `WpfNtViewController` and `IosHostView`, selects the platform, starts the UI thread once the view has its
  size and calls `OnStartWpf` there (no `Application.Run`). Launch arguments: `Arguments`.
- Screens: one screen, the view in device pixels; `Scale` is `UIScreen.Scale` (2 or 3), so WPF's logical units are iOS
  points. Fonts: the platform's font directories (`/System/Library/Fonts` with its subfolders; in the simulator the
  simulated system's below `IPHONE_SIMULATOR_ROOT`, not the Mac's), read by SDM: 300 families on the iOS 26.2
  simulator; Segoe UI and the other Windows and Linux UI families map to Helvetica Neue (`Fonts.cs`, Mac substitutes).
- Safe areas: the windows lay out inside `UIView.SafeAreaInsets` (status bar, sensor housing, home indicator) and
  above the soft keyboard (`UIKeyboardWillChangeFrame`): `IosPlatform.SafeAreaInsets`, `KeyboardInset` and
  `InsetsChanged` as on Android (points); the main window's edge pixels continue under the bars and the status bar's
  style follows the luminance under it (`WpfNtViewController.PreferredStatusBarStyle`); the focused text box is brought
  into view when the keyboard opens.
- Lifecycle: active/inactive (`OnActivated`/`OnResignActivation`) raise `Window.Activated/Deactivated` and
  `Application.Activated/Deactivated`; background/foreground stop and resume rendering (`OnVisibilityChanged`); a
  memory warning drops hidden windows' frames and collects garbage; the dark appearance is `PrefersDarkTheme`.
  Orientation: any; `WpfNtViewController.RequestOrientations` rotates (iOS 16+, needs full screen on iPads:
  `UIRequiresFullScreen` in the sample).
- Touch: every `UITouch` is a WPF touch device (`IosTouchDevice`: TouchDown/Move/Up, manipulations) and the first
  finger the mouse, with the Android state machine (`TouchInput`: tap, double tap, drag with capture, drag-to-scroll of
  scroll viewers with fling, wheel notches for controls that scroll on the wheel, long press on a text box or an element
  with a `ContextMenu` opens it). A press held back (over a scrollable area, a text box or an element with a context
  menu) goes to WPF with the time the finger went down, and double taps are counted from those times (`TouchTaps`,
  shared with Android and the browser); touch times are UIKit's (`UITouch.timestamp`), not when the main thread got
  them. Run 44953850071 lost the double tap's word selection: the first tap opened the soft keyboard, UIKit's main
  thread was busy bringing it up, the second release arrived 500 ms after the first, and the click count (then taken
  from the releases' arrival) made two single taps; no word, nothing to copy, and the clipboard and hardware keyboard
  checks that build on it failed. The Apple Pencil (`UITouchType.Stylus`) is WPF pen input (`PenInput`: coalesced
  samples, pressure from `force`, tilt from altitude and azimuth).
- Keyboard: the hardware keyboard's keys (`pressesBegan`/`pressesEnded`, HID usages → virtual keys, Command as
  Control so Command+C/V/X/A/Z work); while an editable `TextBox`/`PasswordBox` has the focus a hidden
  `IosTextInputView` is the first responder (UIKit shows the soft keyboard) and implements UIKeyInput/UITextInput: the
  document UIKit sees is only the marked text, which is a WPF composition (`OnComposition`: `setMarkedText` updates it
  with its caret, `unmarkText` keeps it, `insertText` commits it or types text, `deleteBackward` is
  `EditingCommands.Backspace`, Return is Enter); `SetTextInputArea` places the candidate bar at the caret,
  `EndComposition` resets the input method. Autocorrection, auto-capitalization and inline predictions are off (they
  need the text around the caret, which stays in WPF).
- Clipboard: `IosClipboard` over `UIPasteboard.General` (text, HTML, web links, file URLs, PNG images; the change count
  tells whether it still holds what WPF NT placed; changes are reported on the pasteboard's notification and when the
  app returns to the foreground).
- Accessibility: `AccessibilityBridge` (iOS) snapshots WPF's automation peers like the Android bridge and exposes them
  as `UIAccessibilityElement`s of the host view (`accessibilityElements`): label (name, or an icon button's tooltip),
  value (text box text, toggle state, range value), traits (button, link, static text, image, header, selected, not
  enabled, adjustable, search field), frame; activate (Invoke, Toggle, SelectionItem, ExpandCollapse, focus for text
  boxes), increment/decrement (RangeValue), scroll (three-finger swipe); text read, selected and edited by character,
  word and line (`AccessibilityText.cs`, ACCESSIBILITY.md); a dialog hides what is below it. Events: notifications and live regions
  are announcements, focus changes move VoiceOver's cursor, structure changes are layout changes, a dialog opening is a
  screen change. The tour logs the elements VoiceOver would get (Orders, the order dialog); neither that log nor
  VoiceOver has run yet.
- Runtime and build: Mono. The simulator build in CI uses Mono's interpreter (`UseInterpreter`: about 3 minutes); the
  default arm64-simulator build (Mono AOT, trimmed SdkOnly) passed the trimmer but did not finish in 20 minutes on
  the 3-core runner (it stopped after "IL stripping assemblies"; not diagnosed). The device build (`ios-arm64`,
  Release: full AOT, no JIT, trimmed with the roots of `WpfNt.Trimming.targets`, now also `WpfNt.Platform.iOS`) is
  not verified: with the 27.2 packs nuget.org installs by default, its managed registrar refused UIKit APIs newer than
  the runner's iOS 26.2 SDK (MT4162), so the workload is now pinned to the 26.2 packs
  (`eng/WPF-NT/ios-workload-rollback.json`) with Xcode 26.2; with those, the device build compiles (run 43762453941).
  That run also launched the dashboard in both simulators without the startup exception, but the window stayed black:
  PresentationUI (WinForms-based) had been left out on iOS, and the theme dictionary's DocumentViewer style needs its
  types (`DocumentViewer._findToolbar`), so the theme failed to load. It is now packaged and run by Mono's interpreter
  (`MtouchInterpreter`, everything else AOT-compiled; the simulator build interprets everything anyway). WPF NT itself (the prebuilt folder) is built on Linux for arm64 and
  handed to the macOS job.
- Not done on iOS: the native text selection UI (handles, the edit menu; a long press opens WPF's context menu),
  Apple Pencil hover and the pencil's double tap, autocorrection,
  multiple scenes/windows (Stage Manager windows, external displays), a Metal presentation (the layer gets a CPU image
  per frame), drag and drop with other apps.

---

## 10. Phases

What is still missing, and the order of work, is in [ROADMAP.md](ROADMAP.md).

Durations are indicative, assume several parallel AI workstreams with coordinator integration, and exclude human review.
Each phase has an exit criterion; a phase ends when its criterion is met, not when time runs out.

### Phase 0 — Foundations (3–4 weeks)

- Repository, build, CI (Linux, macOS, Windows); upstream import tooling and the `upstream` branch.
- Import WindowsBase, System.Xaml, PresentationCore, PresentationFramework, UIAutomationTypes/Provider,
  Input.Manipulations, themes; strip native projects; replace every native entry point with a stub that throws.
- **Milestone "compiles everywhere":** all managed WPF assemblies build on Linux.
- PAL interfaces (first draft) and the Headless backend.
- Golden harness skeleton: Windows job rendering the corpus with real WPF; Linux comparison job.
- Spikes (each with a written result in `docs/spikes/`):
  - S1 binary compatibility: load a third-party WPF library compiled against Microsoft's WPF.
  - S2 managed LineServices: format, break and hit-test a two-run bidi paragraph through the real LS callback contract.
  - S3 DUCE server: mcg generates C# for three resource types; a solid rectangle renders headless via the real
    PresentationCore → channel → SDM path.
  - S4 NativeAOT/trimming: measure warnings and size for a hello-world WPF app.
- **Exit:** System.Xaml and WindowsBase tests pass on Linux; spikes S1–S4 answered; plan adjusted.

### Phase 1 — First pixels on Linux (6–8 weeks)

- Composition engine core: channel, handle tables, all 2D resource types generated, visual tree, precompute, dirty
  regions, render walk; SDM backend for geometries, pens (WPF stroker), solid/linear/radial brushes, transforms, clips,
  opacity, layers.
- Geometry port (flatten, widen, bounds, hit test; Combine may follow in phase 2).
- Text: TextInterface replacement, classification tables, glyph rendering; `SimpleTextLine` path working.
- Dispatcher, windowing and input on the X11 and Headless backends; Aero2 theme with Linux composite fonts.
- **Exit:** a `Window` with `Grid`, `StackPanel`, `Border`, `Button`, `TextBlock`, `CheckBox`, `Slider` renders on X11,
  responds to mouse and keyboard, animates, and passes its golden cases.

### Phase 2 — Core controls, text and imaging (10–12 weeks)

- Managed LineServices (formatting, breaking, bidi, tabs, inline objects, hit testing; justification can trail).
- `TextBox`/`PasswordBox` editing, IME (IBus/Fcitx), clipboard, drag and drop, cursors, dialogs, system settings.
- Popups (`ComboBox`, `ContextMenu`, `Menu`, `ToolTip`), `ScrollViewer`, `ListBox`, `ListView`, `TreeView`, `DataGrid`,
  `TabControl`, `Expander`, `GroupBox`, `ProgressBar`, `Calendar`/`DatePicker`.
- Imaging: managed WIC mirror, codecs, pixel formats, `Image`, `ImageBrush`, `WriteableBitmap`, `RenderTargetBitmap`.
- `TileBrush`/`VisualBrush`/`DrawingBrush`, `BitmapCache`, `BlurEffect`, `DropShadowEffect`, geometry Combine.
- Fluent theme (light/dark) with the icon font substitute.
- **Exit:** a WPF Gallery subset (all common controls) runs on Linux; golden pass rate ≥ 95 % on covered categories;
  text conformance on the Latin/Cyrillic/Greek/Arabic/Hebrew corpus.

### Phase 3 — macOS, Windows, Wayland (8 weeks, partly parallel with phase 2)

- macOS backend (AppKit, IOSurface present, `NSTextInputClient`, pasteboard, accessibility later).
- Windows backend (WPF NT on Windows, side-by-side with real WPF for direct comparison).
- Wayland backend.
- Performance pass: parallel tiles, glyph cache tuning, 4K measurements → GPU backend decision (D6).
- **Exit:** the phase-2 application set runs on Linux (X11 and Wayland), macOS and Windows from the same packages;
  performance targets of 8.4 met at 1080p.

### Phase 4 — Documents (10–12 weeks)

- Managed PTS; `FlowDocument` viewers, `RichTextBox` (editing, IME, RTF/XAML clipboard), tables, figures, floaters.
- Optimal paragraph breaking and justification in the line engine; hyphenation; spell checking (PAL).
- XPS: `DocumentViewer`, `FixedDocument`, `XpsDocument` read/write, font subsetting; printing abstraction (stubs, or
  PDF export via the XPS pipeline — decision D8).
- **Exit:** RichTextBox-based editor sample and DocumentViewer sample pass golden and conformance tests.

### Phase 5 — Mobile (10–12 weeks)

- NativeAOT and trimming readiness; iOS and Android backends; app model; touch, gestures, manipulation; soft keyboard
  and text input; async modal APIs; safe areas.
- **Exit:** a sample business app (navigation, forms, lists, images) runs on iOS and Android devices with NativeAOT.

### Phase 6 — Completeness (ongoing)

- `ShaderEffect` interpreter and IL translator; `Viewport3D` software 3D; `MediaElement`/`MediaPlayer` via PAL
  (GStreamer, AVFoundation, Android MediaPlayer, Media Foundation; implemented, docs/MEDIA.md).
- Motion (done, docs/MODERN.md#motion): CSS-style enter/exit/hover/press/focus animations, presets, transitions and
  reduced motion for any element and window, compiled to WPF key-frame storyboards; whole-window opacity in the PAL;
  3D flips in perspective through the renderer's bitmap caches; exits of elements removed by other code on a snapshot;
  reduced motion read from the operating system under the SDL backend.
  Open: deferred removal without `RemoveAsync`, window position slides, a real bitmap cache, a desktop run of
  `SetOpacity` on the Windows, macOS, X11 and SDL backends.
- Accessibility bridges (AT-SPI2, UI Automation of SDL windows, UIAccessibility and Android done; NSAccessibility
  open); subpixel text; colour management;
  variable and colour fonts; Ribbon; optional GPU backend; `D3DImage` replacement for interop surfaces (as a
  platform-neutral `InteropSurface`).

### WPF/WinForms interop (prototype)

`src/Microsoft.DotNet.Wpf/src/WindowsFormsIntegration` (docs/INTEROP.md) hosts winforms-nt (github.com/iceteagroup/WinForms-NT) controls in
WPF NT (`WindowsFormsHost`) and WPF NT content in winforms-nt forms (`ElementHost`). The bridge is a winforms-nt platform
backend (`IPlatform`) whose surfaces are WPF elements, popups and windows; the WPF dispatcher drives the winforms-nt
work queue. It builds against the IceTeaGroup.WinForms-NT package from nuget.org (`eng/WPF-NT/WinFormsNt.targets`); tests in `tests/WPF-NT/Interop`, sample `samples/WinFormsInWpf`. Next: IME, drag and drop, clipboard formats,
DPI change notifications, accessibility, and the winforms-nt APIs listed in docs/INTEROP.md.

### Unmodified Windows applications (compatibility, phase 1)

WPF NT as the `Microsoft.WindowsDesktop.App` shared framework (`eng/WPF-NT/make-desktop-runtime.sh`, the launcher
`wpf-nt`) and the Win32 compatibility layer `WpfNt.Win32Compat` (a startup hook declared by the framework's
runtimeconfig; a `ResolvingUnmanagedDll` handler for application assemblies; a generated, freestanding C trampoline
library per RID; the pseudo handle table `WpfNt.Platform.Interop.Win32Handles` shared with WPF NT, whose
`WindowInteropHelper.Handle` is now the platform window's handle). Goal application: LINQPad 9, which reaches its main
window and editor on Linux X11 (docs/COMPATIBILITY.md). The runtime and its launcher are distributed as the runner
`wpf-nt` (archives per RID with an install script, the .NET tool `IceTeaGroup.WPF-NT.Runner`; docs/RUNNER.md). Next phases: 2, `HwndSource` compatibility for platform windows
(`FromHwnd`, `AddHook` with synthesized messages), IME and activation messages; 3, Windows Forms facades in the
runtime; 4, WebView2; and LINQPad's query host.

### Workstreams (parallel from phase 1)

| Stream | Scope |
|---|---|
| CORE | upstream import, build, patches ledger, API parity, packaging, SDK |
| COMP | composition engine, mcg C# generator, precompute/render walk |
| REND | SDM backend, WPF stroker, brushes, layers, effects, geometry port |
| TEXT | TextInterface replacement, line engine, later PTS, Unicode tables, fonts |
| IMG | managed WIC mirror, pixel formats, metadata, colour |
| PAL | interfaces, Headless, X11, then Wayland, macOS, Windows, mobile |
| INPUT | input providers, key maps, IME bridge, clipboard, DnD |
| QA | golden corpus and harness, text conformance, benchmarks, acceptance apps |

---

## 11. Decisions

Defaults are what this plan assumes; each needs owner confirmation.

| # | Decision | Default |
|---|---|---|
| D1 | Renderer | SDM's engine on the CPU (benchmark results: on par with or faster than SkiaSharp CPU); GPU optional later |
| D2 | SDM usage | **Read-only.** Since December 2026 the SystemDrawing-NT package from nuget.org (never pinned, `*-*`): SDM opens its engine to PresentationCore and DirectWriteForwarder with InternalsVisibleTo (WPF's key), and WPF NT has no copy of SDM's code. Before that: Pinned to a commit of SDM's `4.2` branch (now 96a4d518, November 2026, with fixed-point rasterizer covers, `SystemFonts.SetIndexFactory`, colour glyphs and CFF2 instances; before that 13703dc, with `SvgImage.TintColor`; before that 39d5e45, and before that an earlier SDM 4.2 branch): `eng/WPF-NT/pack-sdm.sh` packs that commit's `NET/System/Drawing/Engine` sources (with the word lists of its Thai, Lao, Khmer and Myanmar line breaking, embedded under SDM's resource names), and its library layer (System.Drawing API and SVG, for SVG images), into `WpfNt.Sdm.Engine.Sources` in the repository's local feed (`eng/packages`; the package records the commit), and WPF NT compiles them into its own assembly (as SDM's own engine tests do; the library's top-level types are made internal when compiled); never modified. Building needs no access to the SDM repository (CI on GitHub Actions); `-p:WpfNtSdmRoot=<sdm checkout>/` builds against a checkout instead. (Until November 2026 this was a git submodule, `external/sdm`.) Missing features are written in WPF NT. Updating the pin is a deliberate, tested change. |
| D3 | Assembly identity | **Decided.** Same assembly names; public-sign with Microsoft's public keys (as .NET open-source builds do) for binary compatibility. Spike S1 validates the loading mechanics only |
| D4 | WPF NT licence | **Decided.** MIT (keeping the dotnet/wpf notices; SDM stays under its own terms as a separate component) |
| D5 | Target framework | **Decided.** `net10.0` (LTS), based on dotnet/wpf `release/10.0`; next LTS (`net12.0`) when released |
| D6 | GPU backend | Decided after phase 3 measurements |
| D7 | First platform | Linux X11 (+ Headless), then macOS, Windows, Wayland, then mobile |
| D8 | Printing | Stubs in v1; possible PDF export through XPS later |
| D9 | JPEG XR (`WmpBitmapDecoder`) | Drop in v1 (throws `NotSupportedException`) |
| D10 | Name | **Decided.** "WPF NT". The project is intended for donation to the .NET Foundation, so it follows .NET Foundation conventions from the start (MIT, `CODE_OF_CONDUCT`, contribution guidelines, no proprietary code in the repository) |

| D11 | SDM licence | **Decided.** SDM's owner will release it under MIT. Until then the engine sources ship only inside the private WPF NT repository (the `eng/packages` source package); once it is MIT it can ship as a normal dependency (package or vendored engine sources) and the whole stack is open source |

---

## 12. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| LineServices/PTS semantics are closed; a managed reimplementation diverges | text layout differs from WPF | contract-first design, spike S2, text conformance against real WPF, fallback to a SimpleTextLine-based engine for LS |
| PTS size | delays RichTextBox/FlowDocument | scheduled after core controls; dedicated stream; reuse of the 40k-line PtsHost client |
| CPU rendering too slow for full-window animation at 4K | poor experience on high-DPI | dirty regions, parallel tiles, BitmapCache; GPU backend reserved |
| Binary compatibility: a library depends on Windows-only behaviour (P/Invoke, HWND APIs) | that library fails at run time off Windows | spike S1; clear `PlatformNotSupportedException` messages; compatibility list of tested libraries |
| SDM's MIT release slips past the donation | foundation cannot accept a repository that needs proprietary code | SDM kept outside the repository (decision D2), renderer behind `IRenderBackend`; MIT release of SDM scheduled before the donation (decision D11) |
| Reflection-heavy WPF under NativeAOT (iOS) | mobile delayed | spike S4; annotations; markup-compiler rooting |
| Wayland limitations (no global positioning, popups must be `xdg_popup`) | popups, menus, tooltips behave differently | popup kind in `IPlatformWindow`; X11 first, Wayland designed in from the start |
| Font metrics differ from Windows fonts | layout shifts vs Windows | metric-compatible fallbacks where they exist; golden tests use bundled test fonts for exact comparisons |
| Upstream drift | painful merges | minimal patches, partial-class splits, patch ledger, regular imports |
| SDM gaps (variable fonts, colour fonts, subpixel AA, some formats) and SDM is read-only | features missing or duplicated | implement in WPF NT through SDM's contracts; track a list of items that would be better upstream in SDM for its owners: [docs/sdm-issues/README.md](sdm-issues/README.md) |

---

## 13. Survey references

The survey was run on dotnet/wpf (`main` at `dabd8c3`, November 2026) and SDM 4.2 (`937500a`).
Main source locations, relative to `src/Microsoft.DotNet.Wpf/src/`:

- DUCE: `Common/Graphics/exports.cs`, `wgx_*.cs`, `Generated/wgx_commands.cs`; `PresentationCore/System/Windows/Media/{MediaContext,MediaSystem,ChannelManager,CompositionTarget,Visual,RenderData}.cs`; `PresentationCore/System/Windows/InterOp/HwndTarget.cs`.
- mcg: `eng/WPF-NT/tools/mcg` (`xml/Resource.xml`, `generators/`; `WpfGfx/codegen/mcg` in dotnet/wpf).
- Native server (not in this repository; dotnet/wpf at tag `v10.0.15`, commit
  `5961b581c906478ff6de63dc83090bbd4e9a5d9e`): `WpfGfx/core/{uce,resources,sw,geometry,glyph}`, that is
  `https://github.com/dotnet/wpf/tree/v10.0.15/src/Microsoft.DotNet.Wpf/src/WpfGfx/core`; the shared scan operations and
  effects are `WpfGfx/common` (`https://github.com/dotnet/wpf/tree/v10.0.15/src/Microsoft.DotNet.Wpf/src/WpfGfx/common`),
  the pixel shader JIT of section 4.7 `WpfGfx/core/fxjit`, the public headers `WpfGfx/include`.
- milcore P/Invokes: `PresentationCore/System/Windows/Media/{UnsafeNativeMethodsMilCoreApi,SafeNativeMethodsMilCoreApi}.cs`.
- Text: `DirectWriteForwarder/` (C++/CLI, not in this repository:
  `https://github.com/dotnet/wpf/tree/v10.0.15/src/Microsoft.DotNet.Wpf/src/DirectWriteForwarder`; its port is
  `DirectWriteForwarder.Managed/`), `PresentationCore/MS/internal/{Text/TextInterface,TextFormatting,Shaping,FontCache,FontFace}`, `PresentationCore/MS/internal/TextFormatting/LineServices.cs`, `PresentationFramework/MS/Internal/PtsHost/`.
- Win32: `Shared/MS/Win32/*`, `WindowsBase/System/Windows/Threading/Dispatcher.cs`, `PresentationCore/System/Windows/InterOp/Hwnd*.cs`, `PresentationFramework/System/Windows/{Window,SystemParameters,SystemResources}.cs`, `.../Controls/Primitives/Popup.cs`, `.../Documents/{TextStore,ImmComposition}.cs`.
- Imaging: `PresentationCore/System/Windows/Media/Imaging/`.
- SDM engine: `NET/System/Drawing/Engine/` (README there), `docs/rewrite/PLAN.md`, `samples/README.md`.
