# Phase 0 status

Updated as phase 0 progresses (docs/PLAN.md, section 10).

## Build

`dotnet build WPF-NT.slnx -c Release -p:Platform=x64` builds every managed upstream project on Linux with 0 errors:
WindowsBase, System.Xaml, PresentationCore, PresentationFramework, PresentationUI, ReachFramework, the UI Automation
assemblies, Ribbon, the seven themes (XAML markup compilation included), PresentationBuildTasks, the extensions, the
cycle-breakers and reference assemblies. The assemblies keep Microsoft's names, versions and public key tokens.

## Upstream tests on Linux

| Suite | Passed | Total | Remaining failures |
|---|---|---|---|
| System.Xaml.Tests | 2,393 | 2,394 | `XamlAccessLevel` → `System.Windows.Extensions` throws outside Windows |
| WindowsBase.Tests | 20,932 | 21,016 (44 skipped) | Rights Management / msdrm (33, out of scope), IME / `InputMethod` (4), OLE compound files (3) |

Dispatcher, `DispatcherTimer`, `DispatcherSynchronizationContext` and the weak-event tests run on the WPF NT platform
loop (`WpfNt.Platform`, headless platform).

Run them with:

```sh
dotnet build WPF-NT.slnx -c Release -p:Platform=x64
dotnet artifacts/bin/System.Xaml.Tests/x64/Release/net10.0/System.Xaml.Tests.dll
dotnet artifacts/bin/WindowsBase.Tests/x64/Release/net10.0-windows/WindowsBase.Tests.dll
```

## Spike S3: rendering through PresentationCore on the managed engine — passed

`tests/WPF-NT/Spikes/RenderRectangle` draws a red rectangle with a `DrawingVisual`, renders it with
`RenderTargetBitmap` and reads the pixels back with `CopyPixels`, headless on Linux. Every step runs unchanged
PresentationCore code down to the DUCE boundary, then the WPF NT engine:

1. `DrawingContext` records render data; `Visual.Render` and `RenderData.MarshalToDUCE` send `MILCMD_*` commands.
2. `MS.Internal.WpfNt.Interop.MilCore` (the managed milcore API) batches them per channel and commits them to a
   partition (same-thread for the synchronous channel `RenderTargetBitmap` uses, a composition thread otherwise).
3. The partition applies the batches to server-side resources (visuals, render data, brushes, transforms, the
   bitmap render target) and renders the targets with a render walk.
4. `CopyPixels` goes through `MS.Internal.WpfNt.Interop.WindowsCodecs` to the managed bitmap.

Result: inside `0xFFFF0000`, outside `0x00000000` — PASS. Drawing goes through the SDM engine's compositor
(`WpfNt.Sdm`, compiled unchanged from the `external/sdm` submodule): exact-area antialiasing, WPF's pixel model.

A second scene (192 DPI, a rotated rectangle at 60 % opacity, a child visual with an offset):

![S3 scene](images/s3-scene.png)

Not rendered yet: geometries other than rectangles, pens, gradients, images, text, clips, effects. Geometry
bounds use a simple implementation until the WpfGfx geometry port.

## Spike S1: binary compatibility — passed

WPF NT's assemblies keep Microsoft's names, versions and public keys, so libraries compiled against Microsoft's WPF
bind to them unchanged.

**API surface** (`eng/WPF-NT/tools/ApiParity surface`, against Microsoft.WindowsDesktop.App.Runtime 10.0.14):

| Assembly | Public/protected APIs | Missing in WPF NT |
|---|---|---|
| WindowsBase | 3,525 | 0 |
| System.Xaml | 1,191 | 0 |
| PresentationCore | 15,280 | 0 |
| PresentationFramework | 14,174 | 0 |
| UIAutomationTypes / UIAutomationProvider | 1,471 / 175 | 0 / 0 |
| ReachFramework | 1,039 | 0 |
| System.Windows.Controls.Ribbon | 2,668 | 0 |
| PresentationUI | 33 | 0 |
| System.Printing (C# stub of the C++/CLI assembly) | 996 | 131 — compiler-generated members of C++/CLI types, and `PrintQueue.Name`'s setter |

**Third-party libraries** (`ApiParity refs`): every WPF type and member they reference resolves in WPF NT.

| Library | WPF type refs | WPF member refs | Unresolved |
|---|---|---|---|
| MahApps.Metro 2.4.10 | 1,563 | 1,131 | 0 |
| ControlzEx 5.0.2 | 529 | 378 | 0 |
| Microsoft.Xaml.Behaviors.Wpf 1.1.122 | 554 | 402 | 0 |
| Extended.Wpf.Toolkit 4.6.1 (incl. AvalonDock) | 2,104 | 1,559 | 0 |

**At run time** (`tests/WPF-NT/Spikes/BinaryCompat`, Linux): the four libraries load against WPF NT; 77 of their
246 public `DependencyObject` types are created. 163 of the others stop at `user32.dll`: the first call every
control makes is `GetSystemMetrics` (from `InputMethod`'s static constructor, through `FrameworkElement`), i.e. the
system-settings part of the platform layer.

**Packaging finding:** these NuGet packages declare `<frameworkReference name="Microsoft.WindowsDesktop.App.WPF"/>`.
The WPF NT SDK must replace that framework reference with WPF NT's assemblies (phase 1, packaging).

## Platform layer: system settings, screens, fonts

`WpfNt.Platform` now also defines `ISystemSettings` (double-click, caret, keyboard repeat, wheel lines, animations,
high contrast, dark theme, accent color, fonts, system colors — Windows' values by default), `IScreens` and the
system font directories. In WindowsBase, `GetSystemMetrics`, `SystemParametersInfo`, `GetSysColor`,
`GetDoubleClickTime`, `GetCaretBlinkTime`, `RegisterWindowMessage`, `IsProcessDPIAware` and `LoadCursor` go to
`MS.Internal.WpfNt.Interop.User32` (`src/Microsoft.DotNet.Wpf/src/Shared/WpfNt/Interop`): Win32 on Windows, the platform layer elsewhere,
with Windows' defaults for Windows-only metrics. The system DPI and the system font directory come from the
platform; STA checks apply only on Windows (apartments are a COM concept).

**Smoke test** (`tests/WPF-NT/Smoke/CreateTypes`): every public `DependencyObject` type of WindowsBase,
PresentationCore and PresentationFramework with a parameterless constructor is created on Linux:

| Step | Created |
|---|---|
| Before the platform layer work | 287 / 440 |
| + system metrics and parameters | 318 / 440 |
| + font directory, DPI, STA checks | 324 / 440 |
| + double-click/caret time, window messages, cursors | **432 / 440** |

Remaining: keyboard layout / IME (`PasswordBox`, `TextBox`, `RichTextBox`), ink (`InkCanvas`, `InkPresenter`,
`GestureRecognizer`), `MediaElement`, `WebBrowser` (out of scope).

## XAML scenes rendered on Linux

`tests/WPF-NT/Visual/XamlRender` parses XAML with the real PresentationFramework (Aero2 theme), lays it out and renders
it through the managed composition engine (geometries, pens with dashes, linear/radial gradients, clips, glyph runs
from the SDM OpenType reader) into a PNG.

![shapes](images/xaml-01-basics.png) ![controls](images/xaml-02-controls.png)

Known gaps: `ShaderEffect`, boolean geometry ops (combined geometries other than union),
ClearType (text is grayscale), kerning/shaping (managed LineServices pending).

## A real Window on Linux (SDL3 platform)

`tests/WPF-NT/Apps/HelloWindow` runs `Application.Run(window)` with a `Window` loaded from XAML. Outside Win32 the
window is hosted by `PlatformWindowHost` (PresentationFramework) → `PlatformPresentationSource` and
`PlatformWindowTarget` (PresentationCore, WPF NT's `HwndSource`/`HwndTarget`) → the platform's `IPlatformWindow`.
The composition engine's window render target presents frames to the window's `IPlatformSurface`; the SDL3 backend
(`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Sdl`, SDL 3.2 built from source by `eng/WPF-NT/build-sdl3.sh`) blits them and turns SDL
events into WPF raw mouse, keyboard and text input.

![window](images/hello-window-sdl.png)

Interaction, driven by real X11 input (XTest, `tests/WPF-NT/Apps/HelloWindow/scripts/xinput.py`): three button
clicks, CheckBox, typing into the TextBox, dragging the Slider (the bound ProgressBar follows), RadioButton:

![interaction](images/hello-window-interaction.png)

Popups are platform popup windows owned by their window (SDL popup menus), with Win32's capture semantics (the
capturing window receives the mouse input) and hit testing across windows. ComboBox drop-down open → hover → select:

![combobox](images/hello-window-combobox.png)

Geometry boolean operations (`Geometry.Combine`, used by layout clipping) run on a scanline polygon clipper
(`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Geometry/PolygonBoolean.cs`); widen/flatten/outline produce flattened figures.

Under a window manager (openbox in Xvfb) windows get the system's frame and title (from `Window.Title`) and can be
resized (the content reflows). `HELLO_XAML=Gallery.xaml` shows a larger window: Menu with a drop-down, TreeView,
TabControl, ListBox, GroupBox, Expander with wrapped text, PasswordBox, multi-line TextBox, shapes, StatusBar, and a
ToolTip (its own popup window, extending past the main window):

![gallery](images/gallery.png)

![menu and tooltip](images/gallery-menu-tooltip.png)

Text wrapping without LineServices: until the managed LineServices exists (plan S2), the simple text line wraps at
break opportunities and keeps unsupported features on the simple path (complex scripts are drawn unshaped).

Not yet: IME, clipboard, drag and drop, DPI changes, `Window` properties after creation (state, position events),
keyboard focus visuals, managed LineServices.

## Control composition and MVVM (goal 7)

`tests/WPF-NT/Apps/MvvmDemo`: a task board. View models with `INotifyPropertyChanged`, an `ObservableCollection`
behind a filtered and sorted `ICollectionView`, `ICommand`s with `CanExecute` (Add enables as you type, Complete all
disables when nothing is left), `IDataErrorInfo` validation with an error style, `IValueConverter`, `MultiBinding`,
`StringFormat`, `ElementName`/`RelativeSource`/`TemplateBinding`, implicit `DataTemplate`s with `DataTrigger`s,
master-detail editing, and two lookless custom controls (`Card`, `PriorityBadge`) styled entirely by templates.
Typing a task and Add; clearing the title (validation, live update in the list); filtering; Complete all:

![mvvm](images/mvvm-interaction.png)

![all done](images/mvvm-all-done.png)

## Imaging

`System.Windows.Media.Imaging` runs unchanged on a managed WIC (`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Imaging`, behind the
`WindowsCodecs` entry points): imaging factory, streams over PresentationCore's `StreamDescriptor` (the managed
`Stream`) or memory, decoders on SDM's codecs (PNG including 16-bit and indexed, JPEG, GIF, BMP, TIFF, WebP, ICO) with
WIC's container formats, MIME types and extensions, so WPF picks `PngBitmapDecoder`, `JpegBitmapDecoder`, ... (WebP
comes as `UnknownBitmapDecoder`), all 26 WPF pixel formats with a format converter (indexed with palettes, gray,
16-bit, scRGB floats, CMYK), scaler (`DecodePixelWidth`, `TransformedBitmap`; Fant is exact area averaging),
clipper (`CroppedBitmap`), flip-rotator, bitmaps with locks, palettes, and encoders (PNG, JPEG with `QualityLevel`, BMP,
GIF, TIFF). Thumbnails, metadata, color contexts and previews answer with the WIC error codes WPF tolerates.
`WriteableBitmap` runs on a managed double-buffered bitmap: dirty rectangles are copied forward on the composition
thread, which then releases the UI thread's back buffer.

The composition engine draws `BitmapSource`s, `WriteableBitmap`s and `DrawingImage`s (`DrawImage`, `Image`,
`ImageDrawing`), and the tile brushes with WPF's tile brush mapping (Viewport/Viewbox and units, Stretch, alignment,
TileMode with flips, Transform/RelativeTransform, Opacity): `ImageBrush` samples the bitmap directly, `DrawingBrush`
and `VisualBrush` render their content into an offscreen tile first. `RenderOptions.BitmapScalingMode` is honored:
nearest neighbor, bilinear (`Linear`, the default) and trilinear mipmaps for `HighQuality` reductions.

`tests/WPF-NT/Spikes/Imaging` (every step prints `ok`): decoding of every format, conversions, crops/rotations,
encode round trips (lossless formats exact), a 3000x2000 JPEG (encoded in ~50 ms, decoded in ~90 ms, also to 300 px with
`DecodePixelWidth`), `WriteableBitmap` updates through `RenderTargetBitmap` and in a (headless) window on the
asynchronous channel, scaling modes, and this scene: `Image`; `ImageBrush` with `UniformToFill` in a rounded border,
tiled, `FlipXY`, `Uniform` aligned to the bottom, as a pen and rotated at 40 % opacity; nearest/linear/high quality
enlarging a checkerboard and reducing fine stripes; a tiled `DrawingBrush`; a `DrawingImage`; a `VisualBrush` with
`FlipY`; an alpha WebP over a checkerboard; a `WriteableBitmap`; `TransformedBitmap`, `CroppedBitmap` and a `Gray8`
`FormatConvertedBitmap`:

![imaging](images/imaging.png)

**Effects and opacity masks:** a visual with an `Effect` or an `OpacityMask`, a `DrawingContext.PushOpacityMask`
scope and a `DrawingGroup.OpacityMask` are rendered into an offscreen layer covering their device bounds (grown by the
effect's reach), masked by the alpha of the mask brush painted over their content bounds, processed, and composited
back within the clip below. `BlurEffect` (Gaussian with a standard deviation of a third of the radius, or box, the
radius scaled to the device as milcore does) and `DropShadowEffect` (the content over its blurred, offset, colored
silhouette) follow WpfGfx's `BlurEffect.cpp`/`DropShadowEffect.cpp`. Blurs of 10 (Gaussian, box); drop shadows
under a rounded border and text; linear and radial opacity masks on images; `PushOpacityMask`;
`DrawingGroup.OpacityMask`; a shadowed semi-transparent border around a blurred ellipse:

![effects](images/effects.png)

Not yet: `ShaderEffect` (plan 4.7), legacy `BitmapEffect`s, `RenderingBias`; group opacity (`Opacity` on a visual
without an effect or mask) still multiplies each primitive instead of compositing a layer.

Not yet (imaging): metadata (`BitmapMetadata`), color profiles (`ColorConvertedBitmap`, embedded ICC profiles are ignored),
JPEG XR (`WmpBitmapDecoder`), GIF/WebP animation metadata, `InteropBitmap`, `BitmapCacheBrush`; 16-bit sources are
reduced to 8 bits per channel when decoded; JPEG `DecodePixelWidth` decodes the full image before scaling.

## Next

- Rendering: geometries and pens (WpfGfx geometry and stroker port), gradients, images, clips, layers.
- mcg C# generator for the server resources (all 98 resource types).
- Platform layer: windowing (`IPlatformWindow`, `HwndSource` replacement) and input, toward a first window on X11.
- Spikes S2 (managed LineServices), S4 (NativeAOT).
- PAL interfaces beyond the dispatcher; golden harness skeleton.
