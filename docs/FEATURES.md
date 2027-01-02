# What WPF NT supports

This file lists what WPF NT supports, platform by platform. It is written to be copied into web pages: each section stands on its own.

## Summary

WPF NT is the Windows Presentation Foundation (WPF) rebuilt from the MIT-licensed sources of
[dotnet/wpf](https://github.com/dotnet/wpf) so that it runs on Windows, Linux, macOS, iOS/iPadOS and Android, and in web browsers (WebAssembly). The
public WPF code (XAML, layout, controls, styles and templates, data binding, commands, animation, documents) is
upstream code, kept almost unchanged. What WPF needs from Windows (the native composition engine milcore/Direct3D,
DirectWrite, the Windows Imaging Component, LineServices and PTS for text and documents, and Win32 windowing) is
replaced by managed C# code and a thin platform layer with one backend per operating system. Rendering is done on the
CPU by a managed engine. Applications are ordinary .NET 10 projects: the same XAML and C# compile for every platform,
and WPF libraries built for Microsoft's WPF load unchanged as long as they do not call Win32 directly.

### Platforms

| Platform | Backend used today | Status | How it is tested | Versions |
|---|---|---|---|---|
| Windows | Native Win32 backend (`WpfNt.Platform.Windows`), referenced by desktop applications by default. SDL3 is still shipped next to the application (`SDL3.dll` for x64 is in the repository and in the packages): `WPFNT_PLATFORM=Sdl` selects it, `-p:WpfNtWindowsBackend=false` leaves the native backend out. | Working. | Windows workflow, started by hand: builds with `dotnet build` and with Visual Studio's MSBuild, runs the modern-control tests (Debug), renders the Northwind Dashboard headless, and runs HelloWindow and the Northwind Dashboard on the native backend with real mouse and keyboard input, the clipboard, popups, a modal dialog, maximize and restore, and a UI Automation client, with screenshots. | x64 and arm64 packages; Windows versions supported by .NET 10. |
| Linux (X11) | Native X11 backend (`WpfNt.Platform.X11`: Xlib windows, MIT-SHM frames, XInput 2, XIM input methods, RandR, XSETTINGS, the clipboard and primary selections, drag and drop both ways), referenced by desktop applications by default and used on X11 sessions. SDL3 is still shipped next to the application: `WPFNT_PLATFORM=Sdl` selects it, `-p:WpfNtX11Backend=false` leaves the native backend out. | Working. | CI, started by hand (Ubuntu 24.04): Release build, modern-control tests, fidelity check against Microsoft's WPF references, NativeAOT build of the Northwind Dashboard, and HelloWindow and the Northwind Dashboard on the X11 backend under Xvfb with a window manager, driven by real input (XTest) with screenshots. Local runs (`eng/WPF-NT/x11-desktops.sh`) under Xfce, KDE's KWin, GNOME's Mutter and openbox, at 144 and 192 DPI, on two monitors and with the IBus and Fcitx 5 input methods (Pinyin). | x64 and arm64. |
| Linux (Wayland) | Native Wayland backend (`WpfNt.Platform.Wayland`: xdg-shell toplevels and popups, server-side decorations where the compositor offers them and WPF NT's own title bar elsewhere (GNOME), `wl_shm` frames paced by frame callbacks, fractional or integer scales, xkbcommon keys, text-input-v3, the clipboard and primary selection, drag and drop both ways with a drag icon, cursor files, pen tablets, window icons and opacity where the compositor has the staging protocols, an idle inhibitor while video plays), referenced by desktop applications by default and picked first when `WAYLAND_DISPLAY` is set; a compositor it cannot use falls back to X11 through XWayland, then SDL3 (X11 is the backend verified on desktops: drag and drop both ways, XIM input methods, several window managers and monitors; SDL's Wayland clipboard and drops are not verified and it has no drag source). `WPFNT_PLATFORM=Sdl` or `X11` selects another, `-p:WpfNtWaylandBackend=false` leaves it out. | Working: verified under Weston and Sway. | Locally under Weston 13: its headless backend (`WaylandPlatformTests`, the Wayland section of `tests/mcp/run.sh`) and its X11 backend under Xvfb with real input (XTest): the Northwind Dashboard and McpProbe with menus, a combo box, a dialog, typing, maximize, the clipboard and a drag between two processes; integer scale 2. Screenshots in `docs/images/wayland`. Headless Sway 1.9 (`WaylandPlatformTests`): activation, cursor files and the drag icon on screen (virtual pointer, `grim`), the idle inhibitor (`swaymsg`), the tablet seat. | x64 and arm64. |
| macOS | Native macOS backend (`WpfNt.Platform.MacOS`: AppKit windows and panels, CALayer frames, native input and input methods, the pasteboard, drag and drop both ways, VoiceOver), referenced by desktop applications by default. SDL3 is still shipped next to the application: `WPFNT_PLATFORM=Sdl` selects it, `-p:WpfNtMacOSBackend=false` leaves the native backend out. | Working. | CI on Apple silicon, started by hand: build, modern-control tests, NativeAOT build of the Northwind Dashboard. The macOS workflow (`wpfnt-macos.yml`, by hand) runs HelloWindow, the Northwind Dashboard and MediaProbe on the native backend with real input posted to the window server (clicks, typing, Command shortcuts, wheel and precise scrolling, a tooltip, a combo box, a menu, a modal dialog, minimize, full screen), the pasteboard with `pbcopy`/`pbpaste`, drags between two processes and into Finder, the accessibility tree VoiceOver reads (AXUIElement) and video through AVFoundation, with screenshots. | arm64 and x64. |
| iOS and iPadOS | Native UIKit backend (`WpfNt.Platform.iOS`) | Working: the Northwind Dashboard runs its scripted tour. | iOS workflow (on iOS changes or by hand): iPhone 17 Pro and iPad Pro 11-inch simulators with iOS 26.2, a screenshot per step; XCUITest input tests on the iPhone (touch, soft keyboard, tap outside, accessibility tree); the device build (full AOT) compiles. | Minimum iOS 15.0 (`SupportedOSPlatformVersion`); verified on iOS 26.2 simulators. |
| Android | Native backend (`WpfNt.Platform.Android`): Activity, SurfaceView | Working: the Northwind Dashboard runs on phones and tablets. | CI (started by hand) builds the trimmed, AOT-compiled APK; started by hand, it runs that APK on Android 14 and 16 emulators with real input (touch, keyboard, Back, rotation, clipboard, TalkBack). Earlier runs on API 28 emulators (phone and tablet) were done by hand. Screenshots in `docs/images/android/`. | Minimum API 24 (Android 7.0); verified on API 28, 34 and 36. |
| Browser (WebAssembly) | `WpfNt.Platform.Browser`: .NET's `browser-wasm` runtime (the interpreter; optionally the hot assemblies compiled ahead of time), a `<canvas>` per window composed by the page, DOM input, one thread. With JavaScript Promise Integration (Chrome and Edge 137 and later) blocking calls work; without it applications use the asynchronous calls ([WASM.md](WASM.md)). | Working: HelloWasm and the Northwind Dashboard run in Chromium; the main window is the page; applications are built from the `IceTeaGroup.WPF-NT` package with the `RuntimeIdentifier` `browser-wasm`. | WebAssembly workflow, started by hand: HelloWasm's smoke test in headless Chromium with and without JavaScript Promise Integration; locally also the Northwind scenario and the modern tests in the page. | Chromium 153 |

A headless platform (no display, frames kept in memory) runs on every operating system. The tests use it, and
applications can use it to render windows to PNG files (`--snapshot` in the samples).

### Status values used below

- **Supported**: implemented and covered by a test or a verified run.
- **Partial**: works with limits named in the note, or implemented but not yet verified on that platform.
- **Planned**: not implemented yet; listed in the roadmap. No dates.
- **Not supported**: decided against, or not possible on that platform.
- **n/a**: does not apply to that platform.

Rendering, text layout, documents, imaging and controls are the same managed code on every platform. They are tested
headless on Linux (and on Windows and macOS when those workflows run), and the Northwind Dashboard exercises them on
Android and iOS. Where a row says Supported on every platform, that is the reason.

## Compatibility

### What works unchanged

- **XAML and C#.** `App.xaml` and the other `.xaml` files are compiled by WPF's own markup compiler (BAML, `x:Class`,
  code-behind), as in a WPF project on Windows. Control composition (styles, control and data templates, lookless
  custom controls, `UserControl`s, triggers, resources) and data binding (two-way, `INotifyPropertyChanged`,
  `ObservableCollection`, `ICommand`, converters, `MultiBinding`, `ICollectionView` filtering and sorting, validation
  with `IDataErrorInfo`, `ElementName`/`RelativeSource`/`TemplateBinding`, `DataTrigger`s) are upstream WPF code. The
  `MvvmDemo` test application exercises them.
- **Assembly identity.** The assemblies keep dotnet/wpf's names (`WindowsBase`, `PresentationCore`,
  `PresentationFramework`, `System.Xaml`, ...), versions and public keys. Compared with Microsoft's WPF 10 assemblies,
  the public API surface has no missing members (checked by `eng/WPF-NT/tools/ApiParity`); the only gaps are 131
  compiler-generated members of the `System.Printing` stub.
- **Third-party WPF packages.** Packages built for Microsoft's WPF restore their Windows assemblies and bind to WPF NT.
  The `IceTeaGroup.WPF-NT` project SDK removes their `Microsoft.WindowsDesktop.App.WPF` framework reference, which would otherwise fail off
  Windows. Verified: MahApps.Metro 2.4.11 and Microsoft.Xaml.Behaviors.Wpf 1.1.135 from nuget.org build in a WPF NT
  application on Linux; Microsoft.Xaml.Behaviors compiled from its sources runs (triggers, actions, behaviors).
  Every WPF type and member referenced by MahApps.Metro, ControlzEx, Microsoft.Xaml.Behaviors.Wpf and
  Extended.Wpf.Toolkit (with AvalonDock) resolves in WPF NT. Running these packages' downloaded binaries is not yet
  verified.
- **.NET.** .NET 10 (LTS): `net10.0` for desktops, `net10.0-android` and `net10.0-ios` for mobile. x64 and arm64 only.
  Android and iOS run on Mono, the production .NET runtime there.
- **NativeAOT and trimming.** WPF NT code produces no trimming or AOT warnings; the remaining 23 come from upstream
  WPF and the base class library and are safe under the trimming roots WPF NT sets (WPF finds types by reflection, so
  the WPF assemblies, the application and its themes are kept whole). The Northwind Dashboard as a NativeAOT Linux
  executable renders all its snapshots pixel-identical to the JIT build; as an Android APK it is trimmed and
  AOT-compiled; the iOS device build is compiled fully ahead of time. Applications should avoid reflection-based JSON
  serialization (use the System.Text.Json source generator). Class libraries with XAML built on the IceTeaGroup.WPF-NT SDK are kept
  whole too (an embedded `ILLink.Descriptors.xml`), so types only their XAML names survive NativeAOT, and their
  markup-compiled code builds without trimming warnings under `IsAotCompatible` (docs/PACKAGING.md, "Class libraries";
  `tests/WPF-NT/Packaging/Libraries`, verified with a win-x64 NativeAOT publish).

### What is not supported

| Area | Status |
|---|---|
| JPEG XR (`WmpBitmapDecoder`) | Not supported (decided): throws `NotSupportedException`. |
| Printing (`System.Printing`, `PrintDialog`) | A stub with the full API surface; nothing prints. A PDF export through XPS may come later. |
| Win32 interop (`HwndHost`, `HwndSource` and other HWND APIs) | Creating visible HWNDs (`HwndHost`, `CreateWindowEx`) is not supported off Windows; `new HwndSource(...)` off Windows is a message window of the Win32 compatibility layer (a handle, `FindWindow`, `SendMessage`/`PostMessage` to its hooks; never shown). A platform window's presentation source is an `HwndSource` on every platform: casts of `PresentationSource.FromVisual`, `HwndSource.FromHwnd`, `AddHook` (synthesized window messages), `CompositionTarget` (an `HwndTarget`) work ([COMPATIBILITY.md](COMPATIBILITY.md), "HwndSource"). |
| `D3DImage`, `InteropBitmap` | Not supported. |
| `WebBrowser` (Internet Explorer ActiveX), XBAP, Rights Management | Not supported. |
| UI Automation client API (`UIAutomationClient`) | The assembly is built and shipped (applications that reference it load), but its client API needs Windows' UIAutomationCore and fails elsewhere. The provider side (automation peers) is supported. |
| Libraries that P/Invoke into Windows (user32, DWM, ...) | Applications built with the `IceTeaGroup.WPF-NT` package for Linux and macOS, and unmodified Windows applications on the WPF NT desktop runtime, get the Win32 compatibility layer, which answers the UI-related calls (see "Interop", [COMPATIBILITY.md](COMPATIBILITY.md) and [MIGRATION.md](MIGRATION.md)); calls it does not implement return documented defaults. `Microsoft.Win32.Registry` is an emulated registry and `Microsoft.Win32.SystemEvents` works off Windows there. |
| Windows Forms interop | Through winforms-nt, the managed Windows Forms, not the Windows `WindowsFormsIntegration`; a prototype (see "Interop" below). Applications built with the `IceTeaGroup.WPF-NT` package get it for `UseWindowsForms`: the SDK adds the newest IceTeaGroup.WinForms-NT package from nuget.org (never pinned) (packages that need Microsoft's Windows Forms framework warn, WPFNT1001, without `UseWindowsForms`); applications compiled against Microsoft's `System.Windows.Forms` run on the WPF NT desktop runtime, which carries winforms-nt under Microsoft's assembly names (see "Interop" and [COMPATIBILITY.md](COMPATIBILITY.md), "Windows Forms"). |

## Features by area

### Rendering

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| 2D drawing: shapes, geometries, pens and dashes, solid and gradient brushes, transforms, clips | Supported | Supported | Supported | Supported | Supported |
| Image, drawing and visual brushes (tiling, stretch, alignment); `DrawingImage` | Supported | Supported | Supported | Supported | Supported |
| Animations, including transform sub-properties in templates and path animations | Supported | Supported | Supported | Supported | Supported |
| Opacity masks; `BlurEffect`; `DropShadowEffect` | Supported | Supported | Supported | Supported | Supported |
| Group opacity (`Opacity` on a visual without an effect or mask) | Partial | Partial | Partial | Partial | Partial |
| `BitmapCache` (`UIElement.CacheMode`: rendered once, composited through transform and opacity, `RenderAtScale`, `SnapsToDevicePixels`) | Supported | Supported | Supported | Supported | Supported |
| `BitmapCacheBrush` | Planned | Planned | Planned | Planned | Planned |
| `RenderTargetBitmap`, `WriteableBitmap` | Supported | Supported | Supported | Supported | Supported |
| Geometry operations: combine (`CombinedGeometry`, all four modes, filled and stroked), widen, outlines of text, point at length, geometry hit testing | Supported | Supported | Supported | Supported | Supported |
| Pixel snapping: `SnapsToDevicePixels`, `GuidelineSet`, text baseline guidelines | Supported | Supported | Supported | Supported | Supported |
| `ShaderEffect`: pixel shaders (`ps_2_0` and `ps_3_0` bytecode) run by a managed interpreter, with padding, constant registers, extra brush inputs and sampling modes | Supported | Supported | Supported | Supported | Supported |
| 3D (`Viewport3D`): cameras, models, lights, materials, textures (image, gradient and visual brushes), `Viewport2DVisual3D`, hit testing | Supported | Supported | Supported | Supported | Supported |
| Grayscale text as WPF renders it: DirectWrite's natural mode (vertical grid fitting with the font's TrueType instructions, one sample per pixel row, dropout control), milcore's contrast enhancement, `TextOptions.TextRenderingMode` (aliased, grayscale) and `TextFormattingMode` (display text on whole pixels) | Supported | Supported | Supported | Supported | Supported |
| ClearType (subpixel) text | Planned | Planned | Planned | Planned | Planned |
| GPU rendering | Planned | Planned | Planned | Planned | Planned |

Notes:
- Rendering runs on the CPU with the System.Drawing.Managed (SDM) engine, using WPF's own stroker, brush and effect
  rules so the output follows WPF's pixel model.
- Group opacity multiplies each primitive's alpha instead of compositing the visual as one layer, which differs from
  WPF where children overlap.
- `CacheMode = new BitmapCache()` renders the element's content and descendants once into a bitmap at its scale times
  `RenderAtScale` and composites it in later frames through the element's transform and opacity (bilinear when scaled
  or rotated, a whole-pixel copy at rest, where it equals drawing directly); a change inside renders it again. Windows
  only: `RenderTargetBitmap` and visual brushes draw cached elements directly. Bounded to 64 MB per window, least
  recently used first (`WPFNT_BITMAP_CACHE_MB`); `WPFNT_BITMAP_CACHE=0` turns caches off. `EnableClearType` changes
  nothing (text is grayscale). A `BitmapCacheBrush` draws nothing. See [PERFORMANCE.md](PERFORMANCE.md).
- Text is drawn with grayscale antialiasing, the way WPF draws it into a `RenderTargetBitmap`: glyphs up to 100 pixels
  per em are grid-fitted vertically and rasterized one sample per pixel row with WPF's contrast enhancement, so small
  text has WPF's weight and crisp horizontal stems (measured against Microsoft's WPF: the ink of 7-48 px text within
  1-2%); larger text is drawn as outlines. `ClearType` is drawn as grayscale.
- `ShaderEffect` runs the shader's bytecode in managed code (no code generation, so it works with NativeAOT and on
  iOS), with the semantics of WPF's software renderer. Unlike WPF's software renderer, `ps_3_0` shaders are applied
  (WPF applies them only on the GPU). Effects on rotated or skewed elements are computed on the element's
  device-aligned bounds.
- 3D is drawn by a software rasterizer that follows WPF's lighting and material rules; edges are multisampled in windows
  and aliased in `RenderTargetBitmap`, as in WPF. Textures have no mipmaps.
- A GPU backend is optional and will be decided after performance measurements. Large blurs, shadows and rotated images can
  run on the GPU with SDM's optional GPU package ([PERFORMANCE.md](PERFORMANCE.md), "GPU package").

### Text

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| System fonts, font fallback for missing characters | Supported | Supported | Supported | Supported | Supported |
| TrueType and OpenType fonts (TTF, OTF, TTC, WOFF, WOFF2) | Supported | Supported | Supported | Supported | Supported |
| Full text layout (managed LineServices): runs with different formatting, `Hyperlink`, access keys, `InlineUIContainer`, tabs, justification, trimming, hit testing and caret stops by cluster | Supported | Supported | Supported | Supported | Supported |
| OpenType features: kerning, ligatures, `Typography` properties | Supported | Supported | Supported | Supported | Supported |
| Number substitution (native digits) | Supported | Supported | Supported | Supported | Supported |
| Right-to-left and bidirectional text; Arabic and Hebrew shaping | Supported | Supported | Supported | Supported | Supported |
| Other complex scripts (Indic, Thai, ...) | Partial | Partial | Partial | Partial | Partial |
| Variable fonts: named instances as faces of their family (a family's Bold, Light, Condensed, ...) | Supported | Supported | Supported | Supported | Supported |
| Colour fonts (emoji) | Planned | Planned | Planned | Planned | Planned |
| Hyphenation | Planned | Planned | Planned | Planned | Planned |
| Spell checking | Planned | Planned | Planned | Planned | Planned |
| Optimal (Knuth–Plass) paragraph breaking, tab leaders, East Asian line breaking rules, vertical text | Planned | Planned | Planned | Planned | Planned |
| Input method (IME) compositions shown in place | Supported | Supported | Partial | Partial | Supported |
| Soft keyboard | n/a | n/a | n/a | Supported | Supported |
| Tapping outside a text box takes the focus away and closes the soft keyboard (switch `WpfNt.Input.UnfocusEditorOnTapOutside`, on by default on mobile) | n/a | n/a | n/a | Supported | Supported |
| Touch text selection (handles, floating toolbar) | n/a | n/a | n/a | Planned | Partial |

Notes:
- Bold and italic text in a family without such faces is synthesized like DirectWrite does (emboldened and oblique
  simulated faces).
- Windows UI font names (Segoe UI and others) map to fonts present on the platform: Liberation Sans or another
  installed family on Linux, Helvetica Neue on macOS and iOS, Roboto on Android.
- Complex scripts other than Arabic and Hebrew go through the same OpenType shaper but are not yet covered by tests.
  Text conformance against Microsoft's WPF (line breaks, widths, caret positions) is not yet measured.
- Variable fonts: each named instance is a face of the family, drawn at its axis values (outlines, advances and metrics
  from `gvar`, `HVAR` and `MVAR`, or CFF2's blend), so `FontWeight="Bold"` picks the Bold instance rather than a
  simulated bold. Weights between named instances take the nearest instance. Verified with a test font in the
  modern-control tests (Linux); the installed variable fonts of Windows and Apple's platforms are not yet checked.
- Emoji are drawn in one colour from fonts with outlines (Segoe UI Emoji and Segoe UI Symbol, Noto Emoji, DejaVu Sans,
  Symbola, GNU Unifont Upper, ...). Bitmap-only colour fonts (Noto Color Emoji, Apple Color Emoji) are listed in
  `Fonts.SystemFontFamilies` but cover no characters: their characters, also where such a family is asked for by name,
  fall back to an installed font with outlines that has them.
- IME: on Android the input connection's composing text is a WPF composition, verified on the emulator. On the SDL
  backend (Windows, Linux, macOS) compositions come from SDL3's text editing events; they were driven with simulated
  events on Linux. On Linux the X11 backend talks XIM to the input method: with IBus 1.5 and ibus-pinyin the
  composition is shown in place (on-the-spot) with IBus's candidate window at the caret, and space commits it; with
  Fcitx 5 and its Pinyin engine the preedit and candidates are in Fcitx's window at the caret (over-the-spot, Fcitx's
  XIM default; `UseOnTheSpot=True` puts it in place), verified with typed keys (XTest) under Xvfb
  (`x11-probe.py --part ime`). Japanese and Korean engines have not been run. The native Windows backend uses TSF (IMM32 as the fallback): Microsoft Pinyin (你好) and Microsoft Japanese IME
  (日本語) composed in place and committed through TSF on the Windows runner (run 44436794587).
  On iOS the soft keyboard was driven by XCUITest in the simulator (keys typed into a text box); marked text is
  implemented but not yet exercised (the simulator's Japanese keyboard could not be enabled from the command line);
  the UI tests now also drive the text input view's `setMarkedText:selectedRange:`/`unmarkText` (the calls UIKit makes
  for a kana keyboard): marked text (かな) committed into the text box in run 44482238422; a real kana keyboard could
  not be selected there (one keyboard only). On
  Android 16 with the current Gboard, taps on the keyboard committed each letter at once instead of composing the word
  (Android 14's Gboard composes it in place), because WPF NT showed the input method no text around the caret. The
  input connection now shows the focused `TextBox`'s text and selection to the input method (`getTextBeforeCursor`,
  `getExtractedText`, `setComposingRegion` to recompose a word, `setSelection`, exact `deleteSurroundingText`,
  selection updates after every edit), and a focus change restarts the input method once instead of twice (the second
  restart could drop the first letter typed). In run 44482235081 typing and pasting are right on Android 16, but on
  Android 14 letters typed after a composed word came out of order ("hello" became "hlloe", "world" "wrldo"): Gboard
  answers each reported letter by recomposing the word before the caret (`setComposingRegion`), and that answer could
  arrive after the next letter, when WPF NT selected the stale region and so moved the caret back into the word. Now,
  as in Android's editors, marking a region never moves the caret: a region around WPF's caret becomes the
  composition, a region away from it is only remembered (the next composing or committed text replaces it, a key
  forgets it), and a region whose text no longer matches WPF's is ignored; the editor state tells the input method
  when WPF did not take a region. Fixed and covered by `AndroidImeTests` (the Android 14 orders replayed on a headless
  text box); verified on the Android 14 and 16 emulators (run 44643721776: "hello" and "world" typed in order, paste right). Password boxes and rich text boxes still show the input method no text.
- Tapping outside a text box: a press that no control handles, outside the focused `TextBox`, `RichTextBox` or
  `PasswordBox`, clears the focus, and the soft keyboard (which follows the focus) closes; buttons, list items and
  other text boxes keep their usual behavior. Verified with real taps on the Android 14 and 16 emulators and the iOS
  26.2 simulator (focus cleared, keyboard gone, the window back to full height) besides the headless test
  (`TapOutsideEditorTests`).
  Applications turn it off with `<RuntimeHostConfigurationOption Include="WpfNt.Input.UnfocusEditorOnTapOutside" Value="false" />`.
- Touch text selection on Android covers `TextBox` (verified on the emulators: long press selects the word, the
  floating toolbar's Copy and Paste go through the system clipboard). `RichTextBox` (word selection, handles, the
  toolbar) and `PasswordBox` (the toolbar with Paste and Select all, no Copy or Cut, as Android's password fields) are
  implemented and in the emulator script, not yet run.
- Mobile input is exercised on every manual run of the CI workflows: `eng/WPF-NT/android-input-test.sh` drives the
  input test page (`samples/NorthwindDashboard.Android/InputTestWindow.cs`) on Android 14 and 16 emulators with adb
  (`wpfnt-ci.yml`, "Android emulator input tests"), and the XCUITest UI tests in `tests/WPF-NT/iOSUITests` drive it in
  the iOS Simulator (`wpfnt-ios.yml`). Screenshots: `docs/images/android/input-*.png`, `docs/images/ios/input-*.png`.

### Documents

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| `FlowDocument`: paragraphs, lists, sections, columns, page and column breaks | Supported | Supported | Supported | Supported | Supported |
| `FlowDocumentScrollViewer`, `FlowDocumentPageViewer`, `FlowDocumentReader`, document paginator | Supported | Supported | Supported | Supported | Supported |
| `RichTextBox` editing: typing, formatting commands, lists, tables, undo, selection, rich copy and paste | Supported | Supported | Supported | Supported | Supported |
| Tables | Supported | Supported | Supported | Supported | Supported |
| Figures and floaters | Partial | Partial | Partial | Partial | Partial |
| Column balancing | Planned | Planned | Planned | Planned | Planned |
| XPS: `DocumentViewer`, `FixedDocument`, `XpsDocument` | Partial | Partial | Partial | Partial | Partial |
| Printing | Not supported | Not supported | Not supported | Not supported | Not supported |

Notes:
- Flow documents are laid out by a managed reimplementation of PTS behind WPF's unchanged `PtsHost`. Typing in a long
  `RichTextBox` document reformats only the changed paragraphs.
- Figures and floaters are placed beside a single line and do not move to the next column or page.
- The XPS code is upstream WPF and builds, but is not covered by tests yet.
- The Android, iOS, Bootstrap, Breeze and Neumorphic themes do not style `DocumentViewer` and `FlowDocumentReader` (they keep the Aero2 look).

### Imaging

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Decoding PNG (including 16-bit and indexed), JPEG, GIF, BMP, TIFF, ICO, WebP | Supported | Supported | Supported | Supported | Supported |
| Encoding PNG, JPEG (`QualityLevel`), BMP, GIF, TIFF | Supported | Supported | Supported | Supported | Supported |
| SVG images (`.svg`, `.svgz`) like PNG: `Image`, `BitmapImage`, `BitmapFrame`, `BitmapDecoder`, pack URIs, `ImageBrush`, `Window.Icon`; sharp at any size, transform and DPI | Supported | Supported | Supported | Partial | Partial |
| Tinting images (`WpfNt.Imaging.Svg`: `TintColor`, `Tint` bound to a foreground, `TintWithForeground`; SVG tinted by SDM's `SvgImage.TintColor`) | Supported | Supported | Supported | Partial | Partial |
| All 26 WPF pixel formats and conversions; scaling (`DecodePixelWidth`), cropping, rotation | Supported | Supported | Supported | Supported | Supported |
| `BitmapScalingMode` (nearest neighbor, linear, high quality with milcore's Fant prefiltering) | Supported | Supported | Supported | Supported | Supported |
| Metadata (`BitmapMetadata`: EXIF, XMP, IPTC) | Planned | Planned | Planned | Planned | Planned |
| Colour profiles (`ColorConvertedBitmap`, embedded ICC profiles) | Planned | Planned | Planned | Planned | Planned |
| GIF and WebP animation metadata | Planned | Planned | Planned | Planned | Planned |
| JPEG XR | Not supported | Not supported | Not supported | Not supported | Not supported |

Notes: 16-bit images are reduced to 8 bits per channel when decoded. Images are decoded by managed codecs (SDM)
behind a managed version of the Windows Imaging Component, so `BitmapImage`, `BitmapDecoder` and the encoders work
unchanged.

SVG images ([SVG.md](SVG.md)) are rendered by SDM's SVG engine: recognized by content (not by extension), sized at
their intrinsic size at 96 dpi, redrawn from the document at the device resolution of each draw, with SDM's safe
defaults (no external resources or entities, size limits). The APIs that read pixels get the intrinsic-size raster;
SVG is decode-only. On iOS and Android the same code runs but has not been verified in an AOT device build yet.

### Audio and video

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| `MediaElement`, `MediaPlayer`: open, play, pause, stop, seek, speed, volume, mute; `MediaOpened`, `MediaEnded`, `MediaFailed`, buffering events; `LoadedBehavior`/`UnloadedBehavior` | Supported | Supported | Supported | Partial | Partial |
| Video frames drawn by WPF NT's renderer: `MediaElement` (stretch, transforms, opacity, clips), `VideoDrawing` in a `DrawingBrush`, `VisualBrush`, `RenderTargetBitmap` | Supported | Supported | Supported | Partial | Partial |
| Audio-only media | Partial | Supported | Partial | Partial | Partial |
| `MediaTimeline` and storyboards (`MediaClock`) | Supported | Supported | Partial | Partial | Partial |
| Balance | Partial | Supported | Not supported | Not supported | Partial |
| `SoundPlayerAction` | Partial | Supported | Partial | Partial | Partial |
| Media markers as `ScriptCommand` events | Planned | Planned | Planned | Planned | Planned |
| System sounds: `System.Media.SystemSounds` and user32's `MessageBeep` in applications built for Windows, WPF's own beeps (Ribbon key tips, menu mode), Windows Forms in WPF | Supported | Partial | Partial | Not supported | Not supported |
| `MediaPlayerView`: a ready-made player (transport controls, seek bar, volume, speed menu, full screen, poster, compact audio layout, keyboard shortcuts, automation) | Supported | Supported | Supported | Partial | Partial |
| The display kept awake while video plays (no screen blanking or idle lock) | Not supported | Partial | Not supported | Not supported | Not supported |

Notes ([MEDIA.md](MEDIA.md)): while a `MediaPlayer` plays video, WPF NT asks the platform to keep the display awake
(`PlatformMedia.KeepDisplayAwake`, `IWindowingPlatform.SetKeepDisplayAwake`); only the Wayland backend does it so far
(an idle inhibitor on a shown window, where the compositor has idle-inhibit: verified under headless Sway, not
offered by headless Weston). WPF's media classes are upstream code; the decoding is the operating system's through
the platform layer: Media Foundation's Media Engine on Windows, GStreamer 1.x on Linux, AVFoundation on macOS and iOS,
`android.media.MediaPlayer` on Android. WPF NT copies the decoded frames into its renderer, so video composes like any
image. Formats are the system's codecs (on Linux the installed GStreamer plugins: base and good for WebM and Ogg,
`gstreamer1.0-libav` for H.264/AAC); without GStreamer, `MediaFailed` reports a `NotSupportedException` naming the
packages to install. Linux is verified by tests that decode generated clips (WebM VP8/Vorbis, WAV) and check the
colour bars in the window's frame, and by a run in a real X11 window (Xvfb). The headless platform has a deterministic
fake player for tests. Windows is verified by the Windows workflow (`media_only`, run 44095995833): the Media Foundation test decodes `bars.mp4` (H.264 + AAC) and checks the bars, and MediaProbe plays it in a native Win32 window ([screenshot](images/media/windows-mediaprobe.png)); audio-only media and balance are not yet exercised there. macOS is verified by the macOS workflow (run 44418750921): the AVFoundation test decodes `bars.mp4` and checks the bars, and MediaProbe plays it to the end in a native macOS window ([screenshot](images/macos/mediaprobe.png)). iOS and Android compile and are not run yet; the mobile input test page now plays `bars.mp4` and `tone.wav` ("Play
media": opened, the bars checked in a rendering of the `MediaElement`, played to the end, then audio only), driven by
the Android emulator script and the iOS UI tests. In runs 44482235081 and 44482238422 the clip opened on both (size,
duration, video and audio reported); on Android no frame arrived and the end was not reached, on iOS the clip played to
the end but the bars in the rendering were wrong, and audio-only media were reported as failed on both. Fixed and verified in runs 44643721776 (Android 14 and 16 emulators: frame bars checked, played to the end,
audio-only played) and 44643727145 (iOS 26.2 simulator: bars, end, audio only): Android decodes into a `SurfaceTexture` read back with OpenGL ES (most likely the emulator's decoders give
no frames a YUV `ImageReader` can read, and the reader's error in a player callback ended the process, so the clip
never ended and the audio clip never started; the run kept no logcat), and errors in player callbacks are now reported as media failures; on iOS
the check itself was wrong (a `RenderTargetBitmap` of the `MediaElement` draws it at its offset in its row, outside
the bitmap; the page now samples a rendering of the window, as `MediaTests` checks headless), and the audio clip did
play to the end but the accessibility tree the UI test reads was not refreshed (now refreshed when it is asked after
half a second). `SoundPlayerAction` uses
`System.Media.SoundPlayer` on Windows and the media backend elsewhere. `MediaPlayerView` ([MODERN.md](MODERN.md#mediaplayerview))
is a modern control over `MediaElement`, tested with injected input on the headless fake player; its platform status
follows `MediaElement`'s.

System sounds (`WpfNt.Platform.PlatformSounds`, `IPlatform.PlaySystemSound`): WPF's beeps (an unhandled
character in `HwndSource`'s exclusive menu mode, a Ribbon key tip that matches nothing or names a disabled control,
winforms-nt's beep in `WindowsFormsHost`) and the Win32 compatibility layer's `MessageBeep`, which
`System.Media.SystemSounds.*.Play()` calls, ask the platform for the sound of the `MB_*` type (`PlatformSystemSound`:
beep, hand, question, exclamation, asterisk). On the native Windows backend that is user32's `MessageBeep` (the sound
scheme; a backend on Windows that has no sounds of its own gets the same); on X11 the server's bell (`XBell`: one bell
for every sound, a sound or a visual bell as the desktop is set up); on macOS the user's alert sound (`NSBeep`: one
sound); in a web page, the WebAssembly backend's or the remote backend's (docs/REMOTE.md), a short WebAudio tone per
sound (wpf-nt.js `playSystemSound`; silent until the user has interacted with the page); the headless platform records
them (`HeadlessPlatform.SoundsPlayed`, `SystemSoundsTests`). Wayland (no bell in the core protocols), SDL3, iOS and
Android have none (silent). Windows, the mapping, the compatibility layer, the remote backend's call to its page and
the headless platform are covered by tests; X11 and macOS are implemented and not yet verified on a real desktop. `SystemSounds` needs the compatibility layer (the desktop runtime `wpf-nt`, and
applications built with the `IceTeaGroup.WPF-NT` package for a Linux or macOS RID): without it (projects built from the source
tree with `WpfNtApp.targets`, NativeAOT, mobile, a web page) its user32 import is not found and `Play()` throws
`DllNotFoundException`; code of the application calls `PlatformSounds.Play` instead. Navigation sounds
(`Application`'s clicks when a `Frame` or `NavigationWindow` navigates: winmm `PlaySound` of the Explorer sound scheme
read from the registry) play on Windows only: there is no such scheme elsewhere, and they are not system sounds
(reading it failed navigation outside Windows with a `NullReferenceException` before). `System.Media.SoundPlayer` is
winmm's and not routed; `SoundPlayerAction` plays through the media backend (above).

### Controls and themes

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| WPF's controls (buttons, text boxes, lists, `TreeView`, `TabControl`, `DataGrid`, menus, `ComboBox`, `Calendar`/`DatePicker`, ...) | Supported | Supported | Supported | Supported | Supported |
| Aero2 theme (WPF's default) | Supported | Supported | Supported | Supported | Supported |
| Fluent theme (`ThemeMode` `System`, `Light`, `Dark`) | Partial | Partial | Partial | Partial | Partial |
| Android theme (Material 3; `ThemeMode="Android"`, `Android.Light`, `Android.Dark`) | Supported | Supported | Supported | Supported | Supported |
| iOS theme (`ThemeMode="iOS"`, `iOS.Light`, `iOS.Dark`) | Supported | Supported | Supported | Supported | Supported |
| Bootstrap theme (Bootstrap 5.3; `ThemeMode="Bootstrap"`, `Bootstrap.Light`, `Bootstrap.Dark`) | Partial | Partial | Partial | Partial | Partial |
| Breeze theme (KDE Plasma; `ThemeMode="Breeze"`, `Breeze.Light`, `Breeze.Dark`; the user's KDE color scheme) | Partial | Partial | Partial | Partial | Partial |
| Neumorphic theme (soft UI; `ThemeMode="Neumorphic"`, `Neumorphic.Light`, `Neumorphic.Dark`) | Partial | Partial | Partial | Partial | Partial |
| `ThemeMode="Native"` (Android on Android, iOS on iOS, Breeze on KDE Plasma, Fluent elsewhere) | Supported | Supported | Supported | Supported | Supported |
| Classic, Aero, AeroLite, Luna and Royale themes | Partial | Partial | Partial | Partial | Partial |
| Ribbon (`System.Windows.Controls.Ribbon`: `Ribbon`, `RibbonWindow`, galleries, quick access toolbar) | Partial | Partial | Partial | Partial | Partial |
| Modern controls (charts, gauges, KPI panels, Kanban, Gantt, scheduler, org chart, map, command palette, media player, data grid columns, ...) | Supported | Supported | Supported | Supported | Supported |
| Animations: Motion, CSS-style enter, exit, hover, press and focus animations for any element or window (`Motion.Enter="fade-in-up 400ms ease-out"`), 44 presets modelled on animate.css, keyframes, CSS easings (Béziers, steps, springs), transitions, `await element.AnimateAsync("shake")`, the system's reduced-motion setting | Supported | Supported | Supported | Supported | Supported |

Notes:
- Fluent: the theme loads and styles the controls. Where the Segoe Fluent Icons font is not installed (outside
  Windows 11), its icons (check marks, chevrons, carets, ...) come from a bundled stand-in built from Microsoft's Fluent
  UI System Icons (MIT); outside Windows the accent colors come from the platform's accent (macOS `controlAccentColor`, X11 XSETTINGS or KDE's `AccentColor`) with derived shades, else Windows 11's default blue palette. An application sets its own accent, live, with
  `WpfNt.Theming.Accent.Color` (null: the system's; docs/themes/README.md, "Accent color"; tests `AccentTests`). The Fluent theme is not yet covered by snapshot tests.
- Bootstrap, Breeze and Neumorphic: WPF NT additions, usable on any platform, sharing one set of control styles
  (`Themes/DesktopShared`). Partial: covered by the headless gallery and theme-mode tests only, not yet checked on a
  real KDE Plasma session; Breeze reads the user's color scheme when the theme is applied, not when it changes later.
  Screenshots: `docs/images/themes/`.
- The Android and iOS themes are WPF NT additions and can be used on any platform. Both follow the system's light or
  dark setting unless a `.Light` or `.Dark` mode is chosen. Screenshots: `docs/images/themes/`.
- Layout additions (docs/MODERN.md, "Layout"): spacing and padding on `StackPanel`, `WrapPanel`, `DockPanel`,
  `UniformGrid` and `Grid` (`m:Layout.Spacing`, `RowSpacing`, `ColumnSpacing`, `LineSpacing`, `Padding`), the grid
  row/column shorthand (`m:Layout.Rows`, `Columns`), clipping a `Border` to its corners, and the `AutoLayout` panel.
  Unset, WPF's panels lay out unchanged. Verified by headless tests (`LayoutTests`, `AutoLayoutTests`) on Windows; the
  layout code is the same on every platform.
- Adaptive visual states (docs/MODERN.md, "Adaptive visual states"): `m:Adaptive.StateTriggers` (`AdaptiveTrigger` by
  window size, bindable `StateTrigger`) and `m:Adaptive.Setters` on WPF's `VisualState`, precedence per group, values
  restored on leaving; the `MinWidths` / `States` short form. Verified by headless tests (`AdaptiveTests`: window
  resizes, bound triggers, templates, unload and reload) on Windows; rotation and browser viewports reach it as window
  size changes, not tested on those platforms.
- Navigation controls (docs/MODERN.md, "Navigation"): `NavigationShell` (side pane, compact rail, minimal, bottom bar
  by width; sections with their own back histories; back button, `BrowseBack`, footer, settings, floating action
  button), `SplitView`, `NavigationBar`, `TabBar`, `Navigator`, in the Fluent (light, dark), Aero2, Material 3 and iOS
  looks. Verified by headless tests (`NavigationTests`) on Windows. Android's Back button goes back in the application
  (`WpfNt.Platform.Input.SystemBack`): not yet verified on a device; browser history is not connected.
- Feedback, dialogs and flyouts (docs/MODERN.md, "Feedback, dialogs and flyouts"): icons (`PathIcon`, `SymbolIcon`,
  `FontIcon`, `BitmapIcon`, `ImageIcon`), `ProgressRing`, `ContentDialog` (`ShowAsync` without a nested loop),
  `OverlayHost`, `InfoBar`, `NotificationHost`, `Snackbar`, `Flyout` and `MenuFlyout` on buttons and context requests, in
  the Fluent, Aero2, Material 3 and iOS looks. Verified by headless tests (`FeedbackTests`) on Windows.
- wpf-nt-import (docs/MIGRATION.md, "Converting other XAML projects"): converts WinUI 3, UWP, Uno
  Platform and Avalonia projects (and other XAML dialects with selector styles) to WPF-NT projects (XAML tree
  rewrite, Roslyn C# rewrite, project, report with markers in the files), with analyzers of the silent differences (WPFNT1001 to WPFNT1007 in XAML, WPFNT2001 to
  WPFNT2003 in C#). Verified by headless tests (`ImportTests`) on Windows: a WinUI and a selector-style project are
  converted, their XAML loads and shows in WPF NT, their C# compiles except at the marked left items; the tool package
  installs and runs as a .NET tool.
- Inputs and content (docs/MODERN.md, "Inputs and content"): `ToggleSwitch`, `NumericUpDown`, `ColorPicker` and
  `ColorPickerButton`, `RatingControl`, `PersonPicture`, `TransitioningContentControl` (fade, cross-fade, slides on
  WPF NT's Motion), with keyboard, pointer and UI Automation, in the Fluent (light, dark), Aero2, Material 3 and iOS
  looks. Verified by headless tests (`InputsTests`) on Windows.
- Styling helpers, converters and services (docs/MODERN.md, "Styling helpers, converters and services"): style classes
  (`m:Classes.Names`), `m:Visible.IsVisible`, `ResourceAliases` (dynamic, following theme changes; a color as a brush), `ThemeDictionaries` (light and dark), value converters,
  `BindingProxy`, `FuncDataTemplate`, `CodeDataTemplateSelector`, `ViewLocator`, `ThemeService`, `PackageFiles`,
  `JsonWritableOptions<T>` (kept in the application data folder; in memory only in a web page). Verified by headless
  tests (`HelpersTests`) on Windows.
- Placeholder text on `TextBox`, `PasswordBox`, editable `ComboBox` and `DatePicker`: `WpfNt.Windows.Controls.TextInput.Placeholder`
  (docs/themes/README.md, "Placeholder text"), also the UI Automation help text. Verified in Aero2, Fluent (light and
  dark), Android and iOS (tests `PlaceholderTests`: shown while empty and focused, hidden with text and during an input
  method's composition); the Classic family draws it the same way as Aero2 (not covered by tests).
- Android theme: fully rounded buttons and focus rings are stadiums (pills) at any width, with the attached property
  `MaterialShape.Full` (docs/themes/ANDROID.md, "Color roles"); a large `CornerRadius` gives an ellipse in WPF.
- Classic, Aero, AeroLite, Luna and Royale are built from the upstream sources and shipped in the prebuilt folder and
  the IceTeaGroup.WPF-NT package (applications compiled for Windows load them by name); they are not referenced by applications
  built in this repository and are not tested.
- Ribbon: `System.Windows.Controls.Ribbon` is built from the upstream sources and shipped in the prebuilt folder and the
  package, so compiled XAML of Windows applications, which loads every assembly of the WPF XAML namespace, no longer
  fails with a `XamlParseException`. Its Win32 calls (monitor bounds for popup placement, double-click time, beep,
  capture, display bit depth for the window icon) use the platform layer outside Windows. Not tested beyond loading:
  `RibbonWindow`'s glass caption (DWM) is not drawn outside Windows, key tips and the ribbon's popups follow WPF NT's
  general support.
- The PresentationFramework-System* extension assemblies (SystemCore, SystemData, SystemDrawing, SystemXml,
  SystemXmlLinq) and `System.Windows.Presentation` are shipped too (WPF loads them on demand for data binding to those
  types).
- The modern controls (assembly `WpfNt.Modern`) are built-in WPF NT controls in the default XAML namespace, ported from
  the Wisej.NET 4.2 modern controls: 26 controls and 6 data grid columns, each with a default style, light and dark
  palettes, UI Automation peers and right-to-left layout, plus `MediaPlayerView`, a WPF NT media player over
  `MediaElement` (video and compact audio layouts, full screen, Android, iOS and Fluent looks). See [MODERN.md](MODERN.md).
- Animations: WPF's own animation system (storyboards, key frames, easing functions, triggers) is upstream code and
  works everywhere. Motion (in `WpfNt.Modern`, default XAML namespace) adds CSS-style animations on top of it: attached
  properties (`Motion.Enter`, `Exit`, `Hover`, `Press`, `Focus`, `Animation` with a `Trigger`, `Transition`) that take
  a shorthand like `"pulse 600ms infinite"` or keyframes, presets (fades, slides, zooms, attention seekers such as
  `shake` and `tada`, `window-open`, `dialog-in`, `sheet-in`, 3D flips in perspective), exits that hold a collapsed
  element or a closing window until they end and that play on a snapshot when other code removes the element, and the
  operating system's reduced-motion setting (Windows, macOS, iOS, Android, GNOME/X11, also with the SDL backend).
  Motion animates render transforms and opacity only, so layout never runs for it; the renderer composites the
  animated element from its bitmap cache and redraws only where it was and is. See [MODERN.md](MODERN.md#motion).
- Larger controls of business applications are in a package of their own, `IceTeaGroup.WPF-NT.Suite` (assembly
  `WpfNt.Suite`): `DockWorkspace`, tool panes around tabbed documents that the user drags to other places, into windows of
  their own or behind the edges, with documents from a view model and a saved arrangement, `TreeDataGrid`, a grid
  whose rows can have children, with ordering, filtering, editing, dragging of rows and templates, and `LookupBox`, a field
  that searches in a list with columns or a tree and takes one or several items. See [SUITE.md](SUITE.md).

### Input

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Mouse (buttons, wheel, capture, double click) | Partial | Supported | Supported | n/a | n/a |
| Keyboard (hardware keys, shortcuts, access keys) | Partial | Supported | Supported | Partial | Supported |
| Touch as WPF touch events (`TouchDown`/`Move`/`Up`) | Planned | Planned | Planned | Supported | Supported |
| Touch gestures: tap, double tap, drag to scroll with fling, long press for context menus | Planned | Planned | Planned | Supported | Supported |
| Scroll chaining: a scroller at its end passes the wheel or a pan to the one around it, as the platform does natively (a behaviour change from WPF, switchable; docs/WASM.md "Scroll hand-over per platform") | Supported (wheel; touch through WPF's manipulation, handed over at the edge as DirectManipulation) | Supported (wheel) | Supported (wheel) | Supported (touch: latched, as UIKit) | Supported (touch: handed over at the edge, pan and fling, as AndroidX) |
| Manipulations (pinch, rotate, pan, inertia) | Partial | Planned | Planned | Partial | Supported |
| Pen and stylus (pressure, eraser, barrel button) | Partial | Partial | Not supported | Partial | Supported |
| `InkCanvas` (ink with pressure, erasing) | Partial | Supported | Partial | Partial | Supported |
| Pen gestures (flicks, press and hold), ink gesture recognition | Not supported | Not supported | Not supported | Not supported | Not supported |
| Cursors | Supported | Partial | Partial | n/a | n/a |

Notes:
- Mouse and keyboard on Linux were verified with real X11 input (XTest), on SDL3 and on the X11 backend (which also has
  smooth scrolling from XInput 2, mouse buttons 4 and 5 as XButton1/2, and keys of non-Latin layouts by position). On
  Windows, the native backend is driven with
  real input by a script on the Windows workflow (clicks, double click, wheel, typing, Ctrl+A/C/V, Alt+F4, menus and a
  combo box). On macOS the native backend is driven with real input posted to the window server by the macOS workflow
  (CGEvent: clicks, double click, the wheel and precise pixel scrolling, typing on the US layout, Command+A/C/V as
  Control+A/C/V; run 44418750921). Command and Control both act as Control; Option is Alt; a trackpad pinch reaches
  WPF as Control+wheel (not yet as a manipulation, and not run on a trackpad). Input method compositions use
  `NSTextInputClient` (marked text with its clauses) and are unit-tested, not yet run with a real input method.
- On Windows, the native backend reports touch (`WM_POINTER`) as WPF touch events; in run 44436794587 an injected
  tap clicked a button and a one-finger drag moved an element (a manipulation), while the two-finger pinch did not
  scale it: `InjectTouchInput` failed with `ERROR_INVALID_PARAMETER` for some frames and one finger landed at the
  window's edge, away from the element. With the fingers placed from the element's position, every frame is injected
  (run 44482226959); the pinch of that run never reached the element: the probe script's `$parts` variable was its
  `[string]$Parts` parameter (PowerShell names are case-insensitive), so the pinch's center became the characters
  'A' and 'R' (client point 65,82, another element), and the scale 1.00 it read was the earlier drag's. Fixed in the
  script; the backend reports each contact's `WM_POINTER` message with its own pointer id, and two fingers pinching
  and rotating through the same shared code (`PlatformTouchInput`) are tested headless (scale, rotation, both
  report orders). Verified on the Windows runner (run 44643702544): two injected fingers on the element scale it
  (manipulation scale 3.00). The SDL backend does not forward touch or
  pen events as WPF touch or stylus input.
- Pen input on Linux comes through the Wayland backend's tablet-v2 (`zwp_tablet_seat_v2`: proximity, tip, pressure,
  tilt, the eraser tool, stylus buttons as the barrel button). Tested with a tool's event sequence on a real window and
  Sway's tablet seat bound; no tablet has sent events yet (none here, and wlroots has no virtual tablet). The X11 and
  SDL backends have no pen input.
- Android and iOS touch were driven with real input in CI (Android 14 and 16 emulators with adb and raw multi-touch
  events; the iOS 26.2 simulator with XCUITest, runs 44124204222 and 44131905766): taps, double tap (word selection),
  drag to scroll and fling, long press (Android's selection UI; WPF's context menu on iOS), combo box popups,
  rotation. A double tap on a text box (whose press is held back for a pan or a long press) is counted from when the
  fingers went down, on all three touch-first backends (`TouchTaps`): on iOS, the second release of a double tap
  arrived late behind the soft keyboard the first tap opened, and counted from the releases it was no double click
  (run 44953850071; `TouchTextBoxTests`, touch.js). Flings on Android and iOS (the platform pans scroll viewers itself) slow down as WPF's inertia slows a
  panned `ScrollViewer` (its `PanningDeceleration`, by default 0.001 units/ms², constant along the release direction):
  the position follows the time since the lift and is stepped once per frame from `CompositionTarget.Rendering`, so the
  distance (speed² / (2 · deceleration)) does not depend on the frame rate or on late frames (headless tests at 30, 60
  and 120 frames per second, against WPF's `InertiaProcessor2D`). Before, a fling decayed by a fixed factor per 16 ms
  step with steps clamped to 100 ms: it went a fraction of WPF's distance, proportional to the release speed, so a
  swipe the emulator delivered slower flung less (Android 16, run 44643721776: 375 dp for a 292 dp swipe, under the
  test's 1.5 times; verified on the Android 14 and 16 emulators in run 44669614013 and on the iOS simulator in run
  44669617684: 439 pt for a 262 pt swipe). A finger that rests more than 100 ms before it is lifted does not fling.
  A two-finger pinch scales an element on Android; on iOS both fingers reach the element (`TouchDown`) and
  manipulate it (run 44482238422: 61 moves, 288 manipulation deltas), but XCUITest's pinch did not scale it (1.0).
  iOS reports the fingers as Android does (same touch code, one id per `UITouch`, every finger's position in each
  move); the likely cause is WPF's own minimum scale radius (`ManipulationProcessor2D.MinimumScaleRotateRadius`: fingers
  closer than 20 units to their center do not scale, as in WPF on Windows) with XCUITest keeping its fingers inside
  the 90x44 card. The card is now 120x96 and the test reports the fingers' distance: in run 44643727145 XCUITest's fingers stayed
  10 to 28 pt apart, under WPF's 40-unit minimum. A pinch area over the whole page (302x746 pt, `withScale: 3`, run
  44669617684) did not help: the fingers stayed 8 to 41 pt apart, so XCUITest's pinch keeps its fingers close in the
  simulator whatever the element's size (the test gesture, not WPF NT). XCUITest has no public API for two-finger
  paths, so the iOS pinch check now injects the fingers at the backend's touch entry point
  (`IosHostView.InjectTouch`: the path UIKit's touches take, below UIKit; the Android script injects raw multi-touch
  events likewise): a tap on the card makes the test page run a pinch that goes down 80 pt apart and spreads to 260
  pt, and the check requires a scale above 1.3. XCUITest's own pinch (`withScale: 8`) is still tried first and
  reported (SKIP while it stays under 1.3). WPF's minimum stays as in Microsoft's WPF. Verified in run 44687503638 (iOS 26.2 simulator): the
  injected pinch and XCUITest's pinch at scale 8 (fingers up to 113 pt apart) both scale the card, and with the
  hit-test fix the long press context menu, copy and paste, the paste from another app and the hardware keyboard
  pass again (the card returns to its size after the gesture, so later taps reach the page).
  The pinch area of run 44669617684 also broke the long press there: a collapsed element keeps its visuals and the
  drawings of its last render (WPF only makes it transparent), and the backends' own hit test (a plain
  `VisualTreeHelper.HitTest`, used to decide before WPF sees the press whether a press is a long press for a context
  menu, a pan of a scroll viewer, or Android's text selection) still found the closed area over the page: no context
  menu on the text boxes, so the clipboard and hardware keyboard scenarios after it failed too. The backends now skip
  what WPF's input hit test skips (elements that are not visible or not hit test visible; shared code in
  `WpfNt.Platform.Mobile/TouchHitTest.cs`, headless test `TouchTargetTests`), and the test page has no overlay any more.
  The first finger's timing rules (pan or drag, long press, fling velocity, no fling after a rest) are one shared class
  (`TouchPress`, headless test `TouchFlingTests.LongPress_OpensTheMenuWithoutFling_SwipeFlings`). A hardware keyboard
  on iOS (`pressesBegan`, Command as Control) is in the UI tests (Command+A, a letter; verified in run 44643727145; it
  failed in run 44669617684 only because the paste before it did).
- Scroll chaining (docs/WASM.md, "Scroll chaining"; `ScrollChaining` in PresentationFramework, headless tests
  `ScrollChainingTests`): a wheel notch that the scroll viewer under the pointer cannot use (at its end, or not
  scrollable vertically) scrolls the one around it, on every platform (WPF marks it handled: the AppContext switch
  `WpfNt.Input.WheelScrollChaining=false` restores that); a touch pan chains as the platform's own nested scrolling
  does (table "Scroll hand-over per platform" in docs/WASM.md, chosen by the platform layer:
  `ISystemSettings.TouchScrollChaining`): in the browser (every OS) and on iOS it is latched per axis to the innermost
  element that can scroll that way (Chrome, Safari, UIKit), so a list at its end or a horizontal list passes the pan to
  the page and the next pan chains; on Android (AndroidX nested scrolling) and on Windows touch screens
  (DirectManipulation chaining, through WPF's manipulation) a pan that reaches a list's end goes on in the page in the
  same pan, and a fling goes on there with the rest of its velocity. Every scroll viewer pans unless the application
  restricted its `PanningMode`; `ScrollChaining.TouchPolicyOverride` or the runtime option
  `WpfNt.Input.TouchScrollHandOver` replace the platform's policy, `ScrollChaining.IsVerticalScrollChainingEnabled=false`
  keeps pans and the wheel in an element (`overscroll-behavior: contain`), and `WpfNt.Input.TouchScrollChaining=false`
  restores WPF's manipulation.
  Text boxes pan on the touch-first backends (they used to block panning), and the modern controls that scroll
  themselves take part.
- Pen input on Windows comes through `WM_POINTER` messages on the native backend only. On iOS the Apple Pencil
  (pressure, tilt) is implemented but not yet exercised: the iOS Simulator has no Pencil input, and XCUITest cannot
  synthesize one. On Android it was verified on the emulator with injected pen
  and eraser strokes.
- `InkCanvas` runs WPF's pointer stylus stack on every platform; without a pen it draws with the mouse.
- Cursors: the standard system cursors (on the X11 backend from the user's cursor theme, XSETTINGS' theme and size,
  larger on scaled desktops), every one of WPF's `Cursors`
  included. Cursor files (`new Cursor(stream or file)`: `.cur`, `.ico`, animated `.ani`) work on the native Windows
  backend: verified on the Windows runner (run 44421718622: a `.cur` file with its hot spot and image, `Cursors.Help`;
  `docs/images/windows-native`), and on the Wayland backend (decoded and drawn by WPF NT, animated `.ani` frames;
  verified under headless Sway with a virtual pointer and a screenshot). They are not yet supported on the SDL, X11
  and macOS backends (the arrow is shown).
- Touch on the X11 backend arrives as the X server's pointer emulation, not as WPF touch events.
- Wayland backend: pointer (buttons, click counts, high-resolution wheels through `axis_value120`, smooth touchpad
  scrolling), keyboard through xkbcommon (layouts, dead keys through compose sequences, the compositor's key repeat)
  verified under Weston with real XTest input and with keymaps in the tests (US, German, Russian); touch is delivered
  as WPF touch events (not run). Cursors: the compositor's shapes (`wp_cursor_shape_v1`) or the cursor theme; cursor
  files (`.cur`, `.ico`, `.ani`) drawn at the window's scale on a cursor surface of their own (`wl_pointer.set_cursor`,
  verified under headless Sway). Pen tablets through tablet-v2 (see above). text-input-v3 (input methods on GNOME, KDE and Sway) is implemented, not run (Weston has only
  text-input v1).

### Windowing

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Top-level windows with system decorations, title, resize, minimize and maximize | Partial | Supported | Supported | n/a | n/a |
| `WindowChrome`: a custom title bar and frame (caption drag, double click and window menu, resize border, buttons in the caption, `SystemCommands`, glass, Windows 11 snap layouts) | Supported | Partial | Partial | n/a | n/a |
| `Window.DragMove` (a borderless window moved by its own caption) | Supported | Supported | Partial | n/a | n/a |
| Whole-window opacity (`Window.Opacity` without `AllowsTransparency`; Motion's `window-open`/`window-close`) | Supported | Supported | Supported | n/a | n/a |
| Owned windows and modal dialogs (`ShowDialog`) | Partial | Supported | Supported | Supported | Supported |
| `Window.ShowDialogAsync()` (a modal dialog without a nested message loop) | Supported | Supported | Supported | Supported | Supported |
| Popups: menus, combo box lists, tooltips, context menus | Partial | Supported | Supported | Supported | Supported |
| `MessageBox` | Partial | Supported | Partial | Partial | Partial |
| File dialogs: `OpenFileDialog`, `SaveFileDialog`, `OpenFolderDialog` | Partial | Supported | Partial | Partial | Partial |
| High DPI scaling | Partial | Supported | Partial | Supported | Supported |
| Safe areas (status bar, notch, home indicator) and soft keyboard insets | n/a | n/a | n/a | Supported | Supported |
| Mobile app lifecycle (pause, resume, background, low memory, rotation) | n/a | n/a | n/a | Partial | Supported |
| Back button: closes the soft keyboard, a popup, a dialog, then leaves the app (Android 16's predictive back included) | n/a | n/a | n/a | n/a | Supported |

Notes:
- Whole-window opacity: `Window.Opacity` of a window without `AllowsTransparency` is the platform window's opacity
  (Win32 layered window alpha, AppKit `alphaValue`, `_NET_WM_WINDOW_OPACITY` under a compositing window manager,
  `SDL_SetWindowOpacity`), so the frame fades with the content. Covered by the headless tests and by the desktop
  probes' `opacity` part (HelloWindow's OpacityProbe: a blue window at 0.5, 0.25, 1 and 0.5 over a red one, Motion's
  `window-open` and `window-close` stretched to 3 seconds and sampled frame by frame, a popup with half-transparent
  content). X11: verified under xfwm4 with its compositor, KWin and Mutter (the property's value, removed at full
  opacity; the screen's blend, frame included; the animation's opacities rising and falling on the screen; the window
  closing after its exit) and under openbox without a compositor (the property only, the window unblended), on the X11
  backend and on SDL3 (`eng/WPF-NT/x11-desktops.sh Release opacity`, run locally on Xvfb; picom is used when
  installed). The SDL backend applies the opacity again once the window has its surface: SDL recreates the X window
  for its framebuffer without carrying the opacity over, so an opacity set before the window was shown was lost.
  Screenshots: `docs/images/x11-desktops/opacity-*.png`. Windows (`windows-native-probe.ps1 -Parts opacity`: the
  layered window's alpha, not layered once opaque, the caption fading and repainted opaque; the backend repaints
  the frame with `RedrawWindow(RDW_FRAME)` when the layered style changes): runner 44757076652 confirmed the alpha
  at 0.5 (128) and 0.25 (64), not layered once opaque; its screen and animation checks did not run (the probe's
  screen reads failed: `CopyFromScreen` rejects `SourceCopy | CaptureBlt`; it now uses `BitBlt` with
  `SRCCOPY | CAPTUREBLT`, and a failed read fails its check). macOS (`macos-probe.py --part opacity`:
  `kCGWindowAlpha` and the screen, title bar included): runner 44757081752 confirmed 0.5 (alpha, screen and title
  bar blended) and window-close sampled frame by frame; its later phases failed because the probe (a process per
  pixel read, 4 s per screenshot) fell behind the timed phases and measured later ones (the alpha it read at "0.25"
  was the 0.5 of the phase after; at "opaque" the window was already closed), not because `alphaValue` was not
  applied. The probes now hold each phase until they have measured it (`HELLO_OPACITY_SYNC`: the application prints
  `WAIT name` and goes on when the probe appends the name to the file). Verified with them: Windows run 44771815387
  (all 31 checks: alpha 128 and 64, the screen blends (127,0,128) and (191,0,64), the caption blended and repainted
  opaque, window-open sampled from alpha 90 rising to opaque and no longer layered, window-close falling, the popup
  blended) and macOS run 44771837706 (all 30: kCGWindowAlpha 0.5, 0.25, 1, 0.5, the screen and title bar blends,
  window-open rising from 0.38, window-close falling, the popup blended); X11 in CI run 44757088300 (xfwm4, KWin,
  Mutter, openbox and picom, all checks; the SDL3 session needs SDL3 in the CI build and is skipped there). Motion's
  `window-open` used to start on Loaded, after the platform window was shown: the window showed at full opacity for
  a moment (measured on X11: mapped some 50 ms before its opacity property; a white frame on macOS). A window whose
  enter holds its end frame (the presets do) now takes the enter's first opacity as it becomes visible, before the
  platform window is shown, and gets its own opacity (local value) back when the enter ends or stops. Wayland
  (SDL3) is not verified. CI run 44757088300 passed the X11 opacity sessions (xfwm4, KWin, Mutter, openbox,
  picom); CI has no SDL3 library, so x11-desktops.sh skips the SDL3 session there (it passes locally under KWin).
  Mobile windows have no opacity of their own.
- On iOS and Android an application has one full-screen main window; owned windows (dialogs) are shown over a dimmed
  backdrop and popups are separate platform windows. WPF runs on its own UI thread, so `ShowDialog`,
  `MessageBox.Show` and `Dispatcher.PushFrame` work without blocking the system's main thread.
- Windows: windows, dialogs and popups are covered by the headless tests (shared code) and the workflow's scripted
  runs on the native backend: a tooltip, a combo box list, a menu with a submenu, a modal dialog with its disabled
  owner, maximize and restore with the system's window state; fewer checks than Linux. The native backend is
  per-monitor DPI aware (v2) and follows `WM_DPICHANGED`: verified on the Windows runner by changing the display scale
  while a window is open (100 to 150 and 125 %: the window keeps its logical size, `Window.DpiChanged` is raised), a
  window started at 150 %, maximize and restore at 150 % (run 44421718622; 200 % is above the runner's 1024x768 screen's
  range); several monitors have not been tried. `Window.Icon` (an SVG or bitmap) is the window's big and small icon
  at the sizes of the window's DPI (`WM_SETICON`), verified on the runner. A window without `WindowChrome` keeps
  Windows' own frame: DWM draws the title bar, its buttons, the accent color or Mica as for native windows. The
  process is per-monitor aware (v2) from the start: before, PresentationCore made it system aware and only its
  threads per-monitor aware, and on a monitor whose scale differed from the system DPI the title bar was taller than
  a native window's (reported on Windows 11). Verified on the Windows runner (run 44482226959,
  `windows-native-probe.ps1` part `caption`): the process is per-monitor aware (v2), and the title bar and its buttons
  are a native window's at 100, 125 and 150 % (31, 38 and 45 px high; buttons 146x30, 185x37 and 220x44).
  `SystemParameters.WindowCaptionHeight` (`WindowChrome`'s default `CaptionHeight`) and the other caption and frame
  metrics are Windows' own at the system DPI (`GetSystemMetricsForDpi`); they were fixed 100 % values. The SDL
  backend uses SDL's display scale. `WindowChrome` is supported on the native backend (see below). On Linux (SDL3) the display scale comes from SDL3 and has not been verified on high-DPI screens.
- Linux, X11 backend (local runs under Xvfb, `eng/WPF-NT/x11-desktops.sh`, screenshots in `docs/images/x11-desktops`):
  under Xfce (xfwm4 with its panel), KDE's KWin (Breeze decorations, compositing), GNOME's Mutter (compositing) and
  openbox the window manager's decorations, activation, minimize and restore, maximize to the monitor's work area and
  moves reach WPF; menus, combo box lists and tooltips open where they belong without taking the activation; a modal
  dialog is centered on its owner, which is disabled, and Enter reaches its default button; `WindowChrome` moves and
  resizes through the window manager (`_NET_WM_MOVERESIZE`). The scale is the desktop's (XSETTINGS `Xft/DPI`, else
  `Xft.dpi`): verified at 1.5 and 2, layout, text, popups and dialogs; a scale changed while the application runs
  reaches the windows. Several monitors: windows placed on, moved to and maximized on the second monitor, their
  popups on it (two RandR monitors on Xvfb, two Xinerama screens on Xephyr). One scale for all monitors (X11 has no
  per-monitor scale); not yet run on physical monitors.
- `WindowChrome` (the platform window gets custom chrome and asks WPF what is under the pointer, as WPF's
  `WindowChromeWorker` does with `WM_NCHITTEST`): on the native Windows backend the client area covers the frame
  (`WM_NCCALCSIZE`, `NonClientFrameEdges` kept), `CaptionHeight` and `ResizeBorderThickness` are hit-tested by WPF,
  elements with `IsHitTestVisibleInChrome` get the input, a maximize button bound to `SystemCommands` is reported as
  `HTMAXBUTTON` (Windows 11 shows its snap layouts while the pointer rests on it), `GlassFrameThickness` extends the DWM
  frame (-1 is a sheet of glass), right click on the caption and Alt+Space open the window menu, and a maximized window
  keeps its client area on the monitor's work area (Microsoft's WPF lets it overhang the screen by the resize border).
  Verified on the Windows runner (run 44421718622): hit tests of the caption, borders, the maximize and close buttons,
  moving by the caption, resizing by the right border, maximize and restore with the custom button and by double
  clicks on the caption, snap layouts, the window menu (screenshots in `docs/images/windows-chrome`, `windows-*.png`). `SystemCommands`
  (close, maximize, minimize, restore) act on platform windows on every backend. The X11 backend removes the
  decorations and starts the window manager's move or resize (`_NET_WM_MOVERESIZE`) from the caption and the border;
  verified under Xvfb with openbox (`x11-probe.py` part `chrome`, also in the Linux CI job; `x11-*.png`). The SDL backend uses `SDL_SetWindowHitTest` (not yet run).
  The native macOS backend makes a window with `WindowChrome` a full-size-content window
  (`NSWindowStyleMaskFullSizeContentView`, a transparent title bar without its title): WPF draws the whole window,
  title bar area included, and the WPF window's `Width` and `Height` are the whole window; rounded corners and the
  shadow stay macOS's. The close, minimize and zoom buttons stay, centered in a caption taller than the title bar,
  unless the window has no system frame (`WindowStyle="None"` with `WindowChrome`: the window gets a hidden title bar,
  so it still resizes from its edges and zooms) or the chrome does not use the system's caption buttons
  (`UseAeroCaptionButtons="False"`, read when the chrome is applied). A left press where WPF's hit test says caption
  (not an element with `IsHitTestVisibleInChrome`) moves the window with the pointer until the button is released
  (the backend's own tracking loop: the frame moves by as much as the pointer, its top stays below the menu bar,
  Escape puts it back); a double click there follows the system setting "Double-click a window's title bar to"
  (`AppleActionOnDoubleClick`: zoom, also for "Fill", minimize or nothing). The top resize border counts as caption; AppKit resizes from the
  window's edges itself (WPF gets the new size), and presses on WPF's side and bottom resize borders or on a
  `ResizeGripDirection` element go to WPF (AppKit has no call that starts a resize). `SystemCommands` maximize is
  zoom (not full screen); a transparent window (`AllowsTransparency`) stays borderless, its caption dragged the same
  way, and maximizes to full screen as other borderless windows. A window without `WindowChrome` keeps the normal
  title bar. Covered by `MacOSPlatformTests` (style mask, hit-test mapping, double-click setting, button layout; on
  macOS real `NSWindow`s) and `macos-probe.py` part `chrome` (caption drag, double click zoom and restore, the
  "Minimize" setting, the custom maximize and close buttons, edge resize, the traffic lights kept). Run 44643712108
  (macos-latest): the transparent full-size title bar, double click zoom and restore, the "Minimize" setting, the
  custom maximize, restore and close buttons, edge resize and the traffic lights passed; a caption drag moved the
  window horizontally but not vertically (40,40 to 120,40) through AppKit's `performWindowDragWithEvent:`, which hands
  the drag to the window server asynchronously. The caption drag now moves the window itself, synchronously, from the
  press's position on the screen (`MacWindowChrome.DragOrigin`, tested in `MacOSPlatformTests`): verified in run 44669610559 (macos-latest).
  macOS's tiling by dragging a window to a screen edge is not offered for a custom caption.
- `Window.DragMove` (a window without a system title bar, such as `WindowStyle="None"`, moved by an element's
  `MouseLeftButtonDown`): the platform's own move. On the native Windows backend Windows' move loop (`SC_MOVE` from the
  caption, as WPF on Win32), so Aero Snap, snap layouts and Aero Shake work as for native windows; on X11 the window
  manager's move (`_NET_WM_MOVERESIZE`); on macOS the backend's own move loop (the custom caption's, above), so
  `DragMove` returns once the button is released, as on Win32. Where the
  platform has no system move (SDL, the headless platform) WPF NT moves the window by the pointer's movement until the
  button is released (Escape puts it back). As on Win32, `DragMove` throws when the left button is up, does nothing for
  a maximized window, and the window gets the button's release afterwards. Verified with the headless tests and under
  Xvfb with openbox on the X11 and SDL backends (`x11-probe.py` part `dragmove`), and on the Windows runner (run
  44482226959, `windows-native-probe.ps1` part `dragmove`: dragging the element moves the window through Windows' move
  loop, WPF gets the new `Left` and `Top`, `DragMove` returns with the button released; the Aero Snap check was
  skipped because the runner's screen did not snap). On macOS (run 44643712108, `macos-probe.py` part `dragmove`) the
  window moved, WPF got `Left` and `Top`, `DragMove` returned and a second drag worked, but through
  `performWindowDragWithEvent:` the window moved less than the pointer on one axis (60,60 to 110,130 for a drag of
  110,70); now the backend's move loop: verified in run 44669610559.
- macOS, native backend: `NSWindow` windows (owned windows are child windows; `ShowDialog` disables the owner, whose
  clicks bring the dialog forward), non-activating borderless `NSPanel`s for popups, menus and tooltips; minimize,
  zoom and full screen with the system's buttons reach `Window.WindowState`; frames are the contents of a
  layer-hosting view, at the screen's backing scale. Verified by the macOS workflow (run 44418750921): a tooltip, a
  combo box list, a menu with a submenu, a modal dialog with its disabled owner, minimize and restore, the Northwind
  Dashboard in full screen and back, closing with the close button. Only scale 1 (the runner's display) has run, not
  Retina. The application menu has About, Hide, Hide Others, Show All and Quit (Quit asks WPF to close the windows;
  Command+Q did not quit in runs 44418750921 and 44436802796; Command key-downs now go to the menu first, and
  Command+Q asks the windows to close itself when the menu does not take it; the probe now activates the application
  before the shortcut (Finder was active after the drag into it); verified in run 44482231027: Command+Q quits
  through WPF's `Closing`, exit code 0);
  the menu bar shows the process name (`dotnet` for `dotnet app.dll`) unless the application is an app bundle.
- Linux, Wayland backend (`docs/images/wayland`): xdg toplevels with the compositor's maximize, full screen and
  minimize, owned windows and dialogs parented to their owner, sizes and states configured by the compositor reaching
  WPF; decorations by the compositor where it offers xdg-decoration (KDE, Sway), else WPF NT's own title bar (GNOME,
  Weston: the title drawn by WPF, minimize, maximize and close buttons, light and dark, a resize border, double click
  and right click on the title); `WindowChrome` and `Window.DragMove` through `xdg_toplevel.move` and `resize`. Popups,
  menus and tooltips are xdg popups where WPF placed them (menus grab; a click in another application closes them).
  Wayland does not tell clients their windows' positions or let them place them: `Window.Left` and `Top` are what the
  application set, and the compositor places the window. Whole-window opacity through alpha-modifier-v1 and
  `Window.Icon` through xdg-toplevel-icon-v1 (both staging protocols: wlroots 0.18, KWin 6, Mutter 47) are implemented
  and untested against a compositor (neither headless Weston 13 nor Sway 1.9 has them); without them `SetOpacity`
  returns false (WPF draws the opacity into the window's frame) and the desktop file's icon is shown. Not available:
  reading the screen back. Activation through xdg-activation-v1: `Window.Activate`
  asks the compositor for the focus, a closing dialog (or any active owned window) hands it back to its owner, and a
  launcher's `XDG_ACTIVATION_TOKEN` activates the first window; compositors decide (Sway, with
  `focus_on_window_activation focus`, focuses the window; by default it only marks it urgent), and compositors without
  the protocol (Weston) do neither. Verified under Weston 13 (headless and on X11 with XTest input) and headless Sway
  1.9 (activation, with a virtual keyboard for input serials); not yet run under GNOME or KDE.
- Linux, X11 backend: windows follow ICCCM and EWMH (title, class, process id, close through the window manager,
  dialogs transient for their owner and typed as dialogs, modal and topmost states, maximize, minimize and restore
  with the window manager's states, no decorations for `WindowStyle.None`, `Window.Icon`); popups, menus and tooltips
  are override-redirect windows that never take the focus. Verified under Xvfb with openbox: a tooltip, a combo box
  list, a menu with a submenu, a modal dialog with its disabled owner, the Northwind Dashboard maximized and restored.
  The scale comes from XSETTINGS or `Xft.dpi`; only 96 DPI and one monitor have run. With a compositing manager,
  windows with `AllowsTransparency` and transparent popups show their alpha (ARGB visuals, checked with xcompmgr);
  without one they are opaque.
- `MessageBox` and the file dialogs go through a platform dialog interface (docs/PLAN.md 7.6): the system's dialogs
  where there are some, WPF NT's own drawn by WPF where there are none. They are modal as on Win32: the thread's
  windows take no input, the dispatcher and rendering keep running while they are open, and the choice goes through
  WPF's checks (extension added, file must exist, replace prompt, `FileOk`). Headless tests script their answers
  (`PlatformDialogTests`).
  - Linux (supported): the file dialogs are the desktop's file chooser through the XDG desktop portal (GNOME, KDE, GTK
    elsewhere; also in Flatpak and Snap), WPF NT's own file dialog when no portal is running, and the message box is
    WPF NT's own. Verified on the X11 backend under Xvfb with xdg-desktop-portal and its GTK backend, driven by
    xdotool (`tests/WPF-NT/Apps/DialogProbe/scripts/x11-dialogs.sh`: open, save with the extension added, a folder,
    cancel; WPF NT's message box answered by its access key, its file dialog with two files, the replace prompt and a
    folder; the window's timer kept ticking while each dialog was open). Screenshots: [portal open](images/dialogs/x11-portal-open.png),
    [portal save](images/dialogs/x11-portal-save.png), [portal folder](images/dialogs/x11-portal-folder.png),
    [message box](images/dialogs/x11-messagebox.png), [WPF NT's file dialog](images/dialogs/x11-wpf-open.png),
    [replace prompt](images/dialogs/x11-wpf-overwrite.png). The SDL backend uses the same portal (without placing the
    dialog over its owner); it has not been run.
  - Windows (native backend): user32's `MessageBox` and the shell's `IFileOpenDialog`/`IFileSaveDialog` through their
    vtables (NativeAOT-safe). Implemented and compiled, not yet run (the Windows workflow, `wpfnt-windows.yml`, would
    show them). Without a platform backend, upstream's Win32 dialogs are used.
  - macOS: `NSAlert`, `NSOpenPanel` and `NSSavePanel`, as sheets on the owner window; the panels offer the types of the
    filter selected first (no list of types). Implemented and compiled, not yet run (`wpfnt-macos.yml`).
  - Android: `AlertDialog` (up to three buttons) and the Storage Access Framework's document picker: opened documents
    are copied into the application's cache (readable paths); a saved document is written with
    `SaveFileDialog.OpenFile()` (its `FileName` is a placeholder in the cache); a folder gives its path on shared
    storage. Implemented and compiled, not yet run (`wpfnt-ci.yml` with `android_input`).
  - iOS: `UIAlertController` and `UIDocumentPickerViewController` (opened documents are copies; a save exports a file
    the user places, written with `OpenFile()`). Implemented, not yet built or run (`wpfnt-ios.yml`).
  - Not supported outside Win32: `CustomPlaces`, `ClientGuid`, `ShowReadOnly`, `ForcePreviewPane`.
- `ShowDialogAsync` is a WPF NT extension (`using WpfNt.Windows;`).

### Clipboard and drag and drop

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Plain text with other applications | Partial | Supported | Supported | Supported | Supported |
| HTML, web links, files and images (PNG) with other applications | Partial | Supported | Partial | Partial | Supported |
| RTF, XAML and custom formats | Partial | Partial | Partial | Partial | Partial |
| X11 primary selection (middle-click paste) | n/a | Partial | n/a | n/a | n/a |
| Dropping files from other applications | Partial | Supported | Supported | Planned | Planned |
| Dropping text from other applications | Partial | Supported | Partial | Planned | Planned |
| Dragging out of WPF NT windows to other applications | Supported | Partial | Supported | Planned | Planned |
| Dragging between the application's own windows (`DragDrop.DoDragDrop`) | Partial | Supported | Supported | Partial | Partial |

Notes:
- Linux: text, HTML, two files and a PNG image were exchanged between two processes on X11 (through SDL3's
  clipboard). Android: verified on the emulator. macOS (native backend, `NSPasteboard`: text, HTML, file URLs, PNG and
  TIFF images, named formats under types of their own): text crossed both ways with `pbcopy`/`pbpaste` (Command+C and
  Command+V in a text box), and a data object with text, HTML, a file, an image and a custom format was dragged from
  one WPF NT process into another and a file into Finder, which copied it (run 44418750921;
  [screenshot](images/macos/dnd-into-finder.png)); `GiveFeedback` is not raised during a macOS drag (AppKit does not
  tell the source the target's operation while dragging). iOS
  (`UIPasteboard`): copy and paste through the system pasteboard verified in the simulator; text another application
  copies while WPF NT stays in the foreground is now seen (the change count is checked on each touch and key), and
  WPF reads another application's content only when it pastes, not when it checks whether it could (iOS asks the
  user "Allow Paste" on every such read): verified in the simulator (run 44149680557: text the UI test runner copied
  pasted through the long-press menu, after iOS's prompt), and headless (`PeekingClipboard_ReadsOnlyWhenDataIsAskedFor`).
  In run 44482238422 such a paste left the main thread busy for good (the pasteboard read ran on the main thread and
  waited for the data, which the UI test runner was to provide while it waited on the app's main thread; XCUITest
  then failed with "main thread busy for 30.0s"): the content is now read on WPF's UI thread, so the main thread
  stays free during the prompt and the transfer (the runner's wait also keeps its run loop running); verified in
  run 44643727145 (the external paste, rotation and hardware keyboard scenarios ran to the end). The native Windows
  backend (text, HTML, files, links, PNG and DIB images) exchanged plain text with another process in both directions
  on the Windows workflow; the other formats are unit-tested.
- RTF, XAML and custom formats work inside the application; other applications do not see them yet, except other
  WPF NT applications on the X11 backend (named formats in the selections and XDND).
- File drops through SDL3 carry the file names only at the drop: during the drag, `DataFormats.FileDrop` is present but
  empty. The native Windows backend receives OLE drops.
- Linux, Wayland backend: the clipboard through `wl_data_device` in the X11 backend's types (text, HTML, files,
  links, PNG, named formats), written to the compositor's pipe in the background; a 300 KB image and every type
  crossed through Weston in the tests. The primary selection through `zwp_primary_selection_v1` where the compositor
  has it (not Weston). Drops of files, text, HTML, images and named formats from other applications (files and text
  during the drag), and drags out (`wl_data_device.start_drag`): text and HTML dragged from one process into another
  under Weston with XTest input. The drag shows an icon next to the pointer: a thumbnail of a dragged image, else a
  small page WPF NT draws (verified under headless Sway with a virtual pointer and a screenshot).
- Linux, X11 backend (`WPFNT_PLATFORM=X11`): its own `CLIPBOARD` and `PRIMARY` selections (text, HTML, files, links,
  PNG, large data in increments) and XDND. Text and an image of 3 MB crossed between two connections in the tests;
  text went both ways with xclip. Text selected in a text box becomes the primary selection, and the middle button
  pastes another application's; this backend only. Drops carry the file names during the drag. Dragging out works with
  XDND (the first backend that can): text was dragged out of one WPF NT process into another's text box; inside the
  application a drag keeps the original data object with every format. Between processes, drops and the clipboard
  carry text, HTML, files, links, PNG images and named formats (custom formats under their own names, listed by
  WPF NT in `application/x-wpfnt-formats`; other applications' private types are not read): a data object with text,
  HTML, a file, an image and a custom format dragged from one X11-backend process into another arrived whole (CI
  script), and a named format crossed the clipboard in the tests.
- `DragDrop.DoDragDrop` on platforms without a system drag (SDL3 on Linux and macOS, Android, iOS, the headless
  platform) drags between the application's own windows, as OLE's modal loop does: the pointer and the keys go to the
  drag, the window under the pointer gets DragEnter, DragOver, DragLeave and Drop with the original data object (every
  format) and the allowed effects, the source gets `QueryContinueDrag` and `GiveFeedback` (default cursors: no-drop
  where the drop is refused), Escape cancels, and the target's effect is returned. Verified with the headless tests
  (`DragSourceTests`: inside a window, between windows, a text box's text into another text box, Escape, cancels from
  `QueryContinueDrag`, refusing targets, effects with Shift) and on SDL3 with XTest under Xvfb (a data object with
  text, HTML, a file, an image and a custom format dropped inside a window). macOS, Android and iOS run the same code,
  not yet exercised there ([screenshot of the SDL3 run](images/dragdrop/sdl-drag-over.png)).
- Windows (native backend): `DragDrop.DoDragDrop` runs OLE's `DoDragDrop` with `QueryContinueDrag` and
  `GiveFeedback` raised as in WPF, offering text, HTML, files, links, images (PNG and DIB) and the data object's other
  formats (byte arrays, streams and strings, such as RTF or an application's own format), with the shell's drag image.
  Verified on the Windows workflow with real mouse input (run 44137310489, `dnd_only`): a data object with text,
  HTML, a file, an image and a custom format dragged into another WPF NT process (every format arrived, the source got
  Copy) and into a Windows Forms window (OLE: text, HTML, the file, the DIB image and the custom format); a text box's
  selected text moved into another process's text box; the file dragged into an Explorer folder was copied. Drops
  into WPF NT: from Explorer (a file) verified (run 44643707781). From a Windows Forms source (`dnd-source.ps1`) the
  drop failed in runs 44436798438 and 44643707781 because the probe's helper PowerShell opened its console window over
  WPF NT's drop target (the drag ended on the console, the source got None; the WPF NT target saw no drag at all, the
  DROP line in the report was the first drag's): the probe now moves windows covering the drop point away and reports
  only a drop of that drag; with that, the drop from a Windows Forms source into WPF NT passed (run 44669607052). Not run: Notepad (none on the runner), drags between
  windows of one process on Windows.

![Text dragged out of one WPF NT process into another on Windows](images/dragdrop/windows-two-processes.png)
![A file dragged out of a WPF NT window into Explorer](images/dragdrop/windows-explorer.png)

### Accessibility and screen readers

WPF's automation peers are unchanged. Each platform has a bridge that exposes them to the system's accessibility API.

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Accessibility API bridge | Supported (UI Automation) | Supported (AT-SPI2) | Supported (NSAccessibility) | Supported (UIAccessibility) | Supported (`AccessibilityNodeProvider`) |
| Screen reader | Partial (Narrator) | Partial (Orca) | Partial (VoiceOver) | Partial (VoiceOver) | Supported (TalkBack) |
| Names, roles, states, bounds, actions (invoke, toggle, select, expand, set value) | Supported | Supported | Partial | Partial | Supported |
| Reading and editing text | Partial | Supported | Supported | Partial | Partial |
| Events: focus, state and value changes, live regions and announcements | Partial | Supported | Partial | Partial | Supported |
| Automation peers for the modern controls and their drawn parts | Supported | Supported | Partial | Partial | Supported |

Notes:
- Windows: the window answers `WM_GETOBJECT` with WPF's own UI Automation providers, on the native and on the SDL
  backend. The Windows workflow checks both with a UI Automation client (the tree, bounds and an Invoke). Focus
  changes and live region changes (with the element's name) reach a UI Automation client on the native backend (run
  44436794587), and the live region's `LiveSetting` (polite) is read through `UiaGetPropertyValue` (run 44482226959).
  Narrator runs with the window, and the application stays responsive with it running: a live region announced again
  (run 44482226959). What Narrator speaks has not been checked.
- Linux: WPF NT's own managed D-Bus client registers the application with the AT-SPI2 registry, on the SDL3, the
  X11 and the Wayland backend (the bridge is started the same way; on Wayland not yet run with at-spi2-core). Tested in-process over D-Bus and end to end with at-spi2-core and pyatspi (the library Orca uses) under
  Xvfb. Orca 46 was run on a small form (X11, Xvfb; its log read, without sound): it reads the label, role and value or
  state of a text box, combo box, check box, slider and button as Tab reaches them. It says the new item when the
  arrow keys change a combo box, closed or open. Not yet: text attributes (fonts, colours), the Hypertext, Document and Collection interfaces.
- Android: verified with `uiautomator dump` and `uiautomator events` (including a live region), and with TalkBack on
  the Android 14 and 16 emulators: a touch puts TalkBack's focus on a WPF button without clicking it, a double tap
  activates it. Automation ids are the nodes' view ids (`resource-id`). Setting text is supported; text navigation is
  limited.
- iOS: elements, traits, actions and announcements are implemented. XCUITest reads the tree in the simulator (what
  VoiceOver gets): elements by automation id (`accessibilityIdentifier`), button and static text traits, a text box's
  label and value. Text boxes, rich text boxes and documents are read, selected and edited by character, word and line
  (a text input responder and reading content), and VoiceOver's three-finger swipe scrolls. VoiceOver itself (gestures, rotor, activate) has not run: it cannot be driven in the simulator.
- macOS (native backend): WPF's peers become NSAccessibility elements under each window's content view (roles,
  labels, values, frames, press, increment/decrement, value, focus and selection; notifications for focus, value,
  title, structure changes and announcements). The macOS workflow reads the tree with AXUIElement, the API VoiceOver
  uses (buttons, check box with its state, text field with its value, slider, list, menu items, pop-up button:
  [tree](images/macos/hello-ax-tree.txt)), presses a button through it and opens a Northwind Dashboard view through it.
  Text is read by character, word and line through the text attributes (the string, formatting, frame and line of a
  range, the character at a position, the selection, also set from outside). VoiceOver itself has not been run. SDL3 windows on macOS have no accessibility.
- `WPFNT_ACCESSIBILITY=0` turns the desktop bridge off. Details: [ACCESSIBILITY.md](ACCESSIBILITY.md).

### Dispatcher and threading

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| `Dispatcher`, priorities, `DispatcherTimer`, `async`/`await` on the UI thread | Supported | Supported | Supported | Supported | Supported |
| Nested message loops (`Dispatcher.PushFrame`, `ShowDialog`, `DispatcherOperation.Wait`) | Supported | Supported | Supported | Supported | Supported |
| UI that stays responsive while WPF is busy (WPF on its own thread, the system's main thread free) | n/a | n/a | n/a | Supported | Supported |

Notes: every blocking call has an asynchronous form that works on all platforms and runs no nested loop
(`Application.RunAsync`, `Window.ShowDialogAsync`, `MessageBox.ShowAsync`, `Dispatcher.PushFrameAsync` and
`DoEventsAsync`, `DragDrop.DoDragDropAsync`, the file dialogs' `ShowDialogAsync`), for code that also runs in a
browser without JavaScript Promise Integration ([WASM.md](WASM.md)); the headless platform's "no nested loops" mode
tests that. The dispatcher is upstream WPF code; only the wake-up, timers and message loop are per platform. Upstream's
WindowsBase tests (about 21,000) and System.Xaml tests pass on Linux, apart from out-of-scope areas (Rights
Management, OLE compound files) and a few IME tests.

### Browser (WebAssembly)

One column: what was run in a page (headless Chromium 153; the interpreter unless said), from [WASM.md](WASM.md).
Everything not listed here is unverified in a page.

| Feature | Browser |
|---|---|
| Windows, XAML, layout, styles, data binding, text, vector rendering, SVG and bitmap images from resources | Supported (HelloWasm, Northwind Dashboard: all seven views) |
| Fonts | Supported: fonts served by the application (`BrowserApplication.LoadFontsAsync`); no system fonts in a page |
| Mouse, wheel, keyboard, text entry and editing keys | Supported (smoke test) |
| Menus, combo box drop-downs, popups | Supported (smoke test); as elements of the page above the window |
| The main window | Supported: `Application.MainWindow` is the page (fills the viewport, no frame, cannot be hidden, minimized, moved or closed by the user; `Close()` ends the page; `beforeunload` raises `Closing`; a reassigned `MainWindow` moves the role). `BrowserApplication.MainWindowIsPage = false` makes it a window. Page mode test in Chromium, `PageModeTests` headless |
| Owned windows and dialogs | Supported: floating, with a title bar drawn by the page (move, close); not resizable by the user |
| `Application.RunAsync`, `Window.ShowDialogAsync`, `MessageBox.ShowAsync` | Supported with and without JavaScript Promise Integration (smoke test in both modes) |
| `Application.Run`, `Window.ShowDialog`, `MessageBox.Show`, nested `Dispatcher.PushFrame` | Supported with JavaScript Promise Integration (Chrome, Edge 137+); without it they throw `PlatformNotSupportedException` naming the asynchronous form |
| `DispatcherTimer`, animations while a dialog is open | Supported (smoke test) |
| The modern controls (charts, gauges, `DataGridView`, Kanban, ...) | Supported: the dashboard, and the modern tests run in the page |
| Clipboard | Partial: text (copy through the Clipboard API, paste from the page's paste event) |
| High-DPI pages | Supported: `devicePixelRatio` 2 and 3 in Chromium's emulation (device-pixel canvases, layout in CSS pixels) |
| Touch | Supported: WPF touch events, taps, panning with flings and scroll chaining, long press, the soft keyboard (docs/WASM.md, "Touch and the soft keyboard") |
| Input methods | Supported: a composition through Chromium's input method interface (preedit text, commit, cancel) in a `TextBox` |
| Pen | Partial: implemented as pointer input, not run |
| File dialogs | Supported: `OpenFileDialog` through the browser's file picker (the picked files are copied into the page's in-memory file system); `SaveFileDialog` as a download of the file written afterwards, or through the browser's save picker where it has one (run with a stand-in for the picker: headless Chromium cannot show it); folders and the fallback: WPF NT's own dialog over the in-memory file system |
| System sounds | Partial: `PlatformSounds` and the beeps of WPF play a short WebAudio tone per sound (wpf-nt.js `playSystemSound`, recorded in its `soundLog()`), silent before the user's first interaction with the page; implemented, not run in a page yet |
| `Frame` navigation by URI, `XmlDataProvider.Source`, http(s) image URIs | Not supported yet (they need `System.Net.WebRequest`) |
| AOT compilation | Partial: `RunAOTCompilation=true` compiles the hot assemblies (renderer, text and layout core, platform layer, modern controls); both samples run that way in both modes. Compiling every assembly builds but does not start |
| Applications from the `IceTeaGroup.WPF-NT` package | Supported: `Sdk="IceTeaGroup.WPF-NT"` with `RuntimeIdentifier` `browser-wasm` (`tests/WPF-NT/Packaging/BrowserApp`, run in both modes) |
| Accessibility, media, WebView2, printing, drag and drop with the desktop, Windows Forms interop, Win32 compatibility layer | Not supported in a page (accessibility, media and web views are planned) |

### Interop

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| Windows Forms controls in WPF (`WindowsFormsHost`, with winforms-nt) | Partial | Partial | Partial | n/a | n/a |
| WPF content in Windows Forms (`ElementHost`, with winforms-nt) | Partial | Partial | Partial | n/a | n/a |
| HWND interop (`HwndHost`, creating an `HwndSource`) | Not supported | Not supported | Not supported | Not supported | Not supported |
| A platform window's source as `HwndSource` (cast, `FromHwnd`, `AddHook` with window messages, `HwndTarget`) | Supported (real messages) | Supported | Supported | Supported | Supported |
| Unmodified Windows WPF applications (the runner `wpf-nt`: WPF NT as `Microsoft.WindowsDesktop.App`; [RUNNER.md](RUNNER.md)) | n/a | Partial (x64 verified; arm64 packed, not run) | Partial (osx-arm64 verified in CI, run 44887005328: installed archive and .NET tool, 58 checks; osx-x64 packed, not run) | n/a | n/a |
| The runner installed from its archive (`install.sh`) and as the .NET tool `IceTeaGroup.WPF-NT.Runner`; `wpf-nt --info`, `wpf-nt check`; messages for .NET Framework, self-contained, single-file and native programs, a missing .NET runtime or display | n/a | Supported (x64) | Supported (osx-arm64, run 44887005328) | n/a | n/a |
| Win32 compatibility layer for applications' user32/kernel32/gdi32/shcore/dwmapi/imm32/shell32/ntdll calls (`WpfNt.Win32Compat`) | n/a | Partial | Partial (osx-arm64: Win32CompatProbe 82 checks with a window) | n/a | n/a |
| Windows .NET executables (apphost `.exe`) started with `Process.Start` by an application on the desktop runtime: run as `dotnet exec Name.dll` | n/a | Supported | Supported (osx-arm64: ProcessLaunchProbe 13 checks) | n/a | n/a |
| WebView2 (`Microsoft.Web.WebView2.Wpf`/`.Core` with the SDK's names and key) on the platform's web engine: WebKitGTK, WKWebView, Android's WebView | n/a | Partial | Partial | Partial | Partial |
| Windows Forms for applications built for Windows (the runner's Windows Forms add-on, not in its downloads: winforms-nt as `System.Windows.Forms`, facades for `System.Windows.Forms.Primitives`, `System.Drawing.Common`, ...; forms as WPF NT windows) | n/a | Partial | Not verified | n/a | n/a |
| `WindowInteropHelper.Handle` of a shown window (the platform window's handle, a pseudo HWND) | Supported | Supported | Supported | Supported | Supported |

Notes: the Windows Forms interop is a prototype built on [winforms-nt](https://github.com/iceteagroup/WinForms-NT), the
managed Windows Forms. Hosted controls are ordinary WPF content (no airspace problem): they compose with opacity,
clipping and transforms. 26 tests pass headless on Linux (buttons, text boxes, `DataGridView`, combo box dropdowns as
WPF popups, context menus, Tab navigation in both directions, nesting both ways). It compiles against the
official IceTeaGroup.WinForms-NT package (nuget.org, the version `eng/WPF-NT/WpfNt.props` pins; WPF NT never builds or ships its own
copy of winforms-nt), and has not been run on Windows or macOS. In a WPF NT application the bridge installs itself when
winforms-nt is loaded, so `MessageBox`, `Form.Show` and `Screen` calls without a `WindowsFormsHost` are WPF NT windows
(AppContext switch `WpfNt.WindowsForms.DisableAutomaticBridge` to turn it off). CI builds and runs it against the package. Not yet: IME, drag and
drop and rich clipboard across the boundary, DPI change notifications, accessibility of hosted controls. Details:
[INTEROP.md](INTEROP.md).

Unmodified Windows applications: the runner `wpf-nt` ([RUNNER.md](RUNNER.md); `eng/WPF-NT/pack-runner.sh` packs it
per RID as an archive with an install script and as the .NET tool `IceTeaGroup.WPF-NT.Runner`) carries WPF NT as the
`Microsoft.WindowsDesktop.App` shared framework. Verified on Linux x64 from the packed archive and the packed tool,
installed into an empty home folder (`tests/WPF-NT/Runner/test-runner.sh`, 59 checks: the probes below, `--info`,
`check`, and the refusals of .NET Framework, self-contained, single-file and native programs), and with ILSpy's
official 10.1.1 release started by the installed runner. Its Win32 compatibility layer resolves the Win32
imports of application assemblies (never the runtime's or WPF NT's) to a generated native library: 231 exports, 177
implemented on the platform layer (monitors, DPI, metrics, `SystemParametersInfo`, input state, the window functions
on WPF NT windows through shared pseudo handles with the system frame in the window rectangle, `SendMessage` and
`PostMessage` to `HwndSource` hooks, activation, `FlashWindowEx`, foreground WinEvents, IMM32 on the platform's input
method, GDI memory bitmaps and cursors, module probes, power status), the rest documented defaults (DWM attributes
accepted without effect, `CreateWindowEx` fails, ...). Verified on Linux x64: `tests/WPF-NT/Apps/Win32CompatProbe`
(a Windows-built WPF application, 82 checks) and LINQPad 9 under X11: main window, editor (typing, selection, input
method compositions), its dark theme, samples and demo database, and queries (F5) with HTML results (its Windows
Forms `WebBrowser`, drawn by WebKitGTK through the WPF/WinForms bridge) and results in data grids. Windows .NET
executables an application starts with `Process.Start` (LINQPad's query processes) run as `dotnet exec Name.dll`: the
Process assembly's `libSystem.Native` imports go through jump stubs of the layer's native library
(`tests/WPF-NT/Apps/ProcessLaunchProbe`, 13 checks). Applications that read a running .NET process with ClrMD
(LINQPad's queries over a database connection ended its GUI so) get the runtime's data access library's faults as
failed calls, as on Windows (`tests/WPF-NT/Apps/ClrMdProbe`; Linux). macOS: the `runner` part of the macOS
workflow packs the runner on a Mac (Apple silicon), installs it from its archive and as the .NET tool and runs the
probes: run 44887005328 passed (test-runner 58 checks, Win32CompatProbe 82 with a window, ProcessLaunchProbe 13).
osx-x64 is packed, not run; no real application (ILSpy, LINQPad) has been run on a Mac yet. Linux arm64: packed, not run. Details: [COMPATIBILITY.md](COMPATIBILITY.md).

Windows Forms (phase 3): the runner's Windows Forms add-on (in the runner's downloads) carries the IceTeaGroup.WinForms-NT package's
`System.Windows.Forms` (1.0.0.0; the startup hook binds Microsoft's 4.0.0.0 to 10.0.0.0 references to it) plus generated facades with Microsoft's identities (`eng/WPF-NT/tools/WinFormsFacades`; `System.Drawing.Common`
forwards to System.Drawing.Managed), and the runtime's startup hook makes Windows Forms applications' forms WPF NT
windows; `tests/WPF-NT/Apps/WinFormsCompatProbe` (a Windows-built Windows Forms application: DataGridView bound to a
list, MenuStrip, ToolStrip, TabControl, SplitContainer, RichTextBox, MessageBox, clipboard, DrawToBitmap) passes 23/23
headless and on X11; LINQPad's results panels (`WebBrowser` controls) are winforms-nt from it, with WPF NT's web
engine as their web view. Details: [COMPATIBILITY.md](COMPATIBILITY.md).

WebView2: `Microsoft.Web.WebView2.Core`, `.Wpf` and `.WinForms` with the names and public key of Microsoft's WebView2
SDK (version 1.0.60000.0, so they are bound instead of the SDK's; the desktop runtime carries them) over the
platform's web engine. Linux: WebKitGTK rendered off screen, the page drawn by WPF (it composes with WPF content) and
WPF's input replayed into it; `tests/WPF-NT/Apps/WebViewProbe` passes under Xvfb on the X11 backend (NavigateToString,
script round trips, a custom scheme serving HTML, CSS, script and JSON through `WebResourceRequested` with deferrals,
messages both ways, the events in WebView2's order, canceling, 404, history, cookies, zoom, typing, clicks and a
`<select>` list through xdotool, the rendered page). macOS and iOS (WKWebView) and Android (Android's WebView): the
engine's native view over the control: macOS compiled, iOS and Android not compiled here; none run. Not supported: host objects, the DevTools protocol (except
two methods), virtual host mappings, printing, `http`/`https` requests in `WebResourceRequested`, input method
compositions into the page. Details: [WEBVIEW.md](WEBVIEW.md).

### Packaging and tooling

| Feature | Windows | Linux | macOS | iOS | Android |
|---|---|---|---|---|---|
| One NuGet package, `IceTeaGroup.WPF-NT`, as the project SDK (`<Project Sdk="IceTeaGroup.WPF-NT">`) | Partial | Supported | Partial | Partial | Partial |
| Class libraries (`Sdk="IceTeaGroup.WPF-NT"` with XAML, or `<PackageReference Include="IceTeaGroup.WPF-NT">` for code) | Supported | Supported | Supported | Supported | Supported |
| `dotnet build`, `dotnet run`, `dotnet publish` | Supported | Supported | Supported | Supported | Supported |
| NativeAOT / full AOT | Partial | Supported | Partial | Partial | Supported |
| Building and running the WPF NT solution in Visual Studio (2022 17.13 or later) | Supported | n/a | n/a | n/a | n/a |
| Projects made for Microsoft's WPF switched by their Sdk line (`Sdk="IceTeaGroup.WPF-NT/<version>"`: `-windows` target frameworks, `UseWPF`, `UseWindowsForms`, their packages; [MIGRATION.md](MIGRATION.md)) | Partial | Supported | Partial | n/a | n/a |
| Win32 compatibility layer, emulated registry, `SystemEvents`, WebView2 stand-in next to applications built with the package | n/a | Supported | Partial | n/a | n/a |
| Windows Forms (`UseWindowsForms`: the IceTeaGroup.WinForms-NT package from nuget.org) | Partial | Supported | Partial | n/a | n/a |
| macOS application bundle on `dotnet publish -r osx-*` | n/a | n/a | Partial | n/a | n/a |
| Building WPF NT applications in Visual Studio (Build, F5; the package's .NET Framework markup compiler) | Partial | n/a | n/a | n/a | n/a |
| XAML designer of Visual Studio for WPF NT projects | Not supported | n/a | n/a | n/a | n/a |
| `dotnet new` templates | Planned | Planned | Planned | Planned | Planned |

Notes:
- WPF NT is one NuGet package, `IceTeaGroup.WPF-NT`, used as the MSBuild project SDK: no `-windows` target framework, no
  `UseWPF`, no other package. It holds the markup compiler, the WPF NT assemblies for x64 and arm64 (themes, modern
  controls, accessibility), every backend (SDL3 with SDL3 for linux-x64, linux-arm64, osx, win-x64, win-arm64;
  Android; iOS; the native Windows backend), and maps third-party WPF packages to WPF NT. Class libraries use the
  same SDK, or the same package as a `PackageReference`. Built by the packages workflow when started by hand, as the run's artifact (CI
  versions `0.1.0-ci.<date>...`; releases go to nuget.org), every version with every backend (the iOS backend compiled on Linux against the iOS
  reference assembly, or built on macOS in manual runs). Verified on Linux with every published version:
  `samples/HelloSdk` runs headless and as NativeAOT, class libraries, a third-party package build, an Android build.
  Not yet tried from the package on Windows and macOS, nor an iOS application. Details: [PACKAGING.md](PACKAGING.md).
- NativeAOT: verified on Linux (Northwind Dashboard, HelloSdk). macOS publishes in the manual CI run. Not verified on
  Windows. Android: a trimmed, Mono AOT-compiled APK runs on the emulator. iOS: the device build compiles; the
  simulator build used in CI runs on Mono's interpreter.
- Visual Studio: the solution (`WPF-NT.slnx`) builds inside the IDE (Build Solution, F5 with `NorthwindDashboard` as
  the startup project, `Debug|x64`) and with Visual Studio's MSBuild. The Windows workflow checks it with
  `devenv WPF-NT.slnx /build "Debug|x64"` on a clean checkout, after a restore (a command-line `devenv /build` cannot
  restore SDK-style projects by itself; the IDE restores when it opens the solution). Applications made with the
  package: the package carries the markup compiler for Visual Studio's .NET Framework MSBuild (`tools/net472`, built
  from the same sources as the .NET one); a Visual Studio build of such an application has not been run yet.
- A visual XAML designer is a separate project (iceteagroup/WPF-NT-Designer) and is not part of this repository.
  Visual Studio's designer runs Microsoft's WPF: `WpfNtMicrosoftWpf=true` builds a switched project with Microsoft's WPF
  while designing (docs/MIGRATION.md, "Visual Studio").
- Projects made for Microsoft's WPF (docs/MIGRATION.md): verified on Linux x64 (X11) with open-source applications
  switched by their Sdk line only (`tests/WPF-NT/Compat/SdkSwitch/apps.json`): microsoft/WPF-Samples' Calculator and WPF
  Gallery, the MSBuild Structured Log Viewer (opens a binlog) and MahApps' IconPacks Browser run; WPF UI's MVVM demo
  builds and stops at a winforms-nt gap (`Bitmap.GetHicon`); MahApps.Metro's own sources do not build for .NET 10 (with
  Microsoft's WPF either). `tests/WPF-NT/Packaging/WindowsProject` (a `net472;net8.0-windows;net6.0-windows` project with
  `UseWPF`, `UseWindowsForms` and Windows RIDs) checks the mapping, the compatibility layer, the registry, SystemEvents
  and Windows Forms when it runs. On Windows and macOS the check builds them (`wpfnt-packages.yml`, input
  `sdk_switch_apps`); not yet run there, nor in Visual Studio. The macOS bundle is made and its `Info.plist` checked on
  Linux; not yet started on a Mac.

## Samples and showcases

| Sample | What it shows | Screenshots |
|---|---|---|
| [Northwind Dashboard](../samples/NorthwindDashboard) | A business dashboard with compiled XAML and MVVM: sidebar shell, 7 views (Overview, Sales, Orders, Fulfillment, Products, Customers, Team), a modal order dialog, a Ctrl+K command palette, charts, gauges and a data grid; responsive layouts for phone, tablet and desktop; right to left with Hebrew or Arabic labels (`--rtl --lang he` or `--rtl --lang ar`). | `docs/images/modern/northwind-*.png`, `docs/images/text/northwind-rtl-*.png` |
| [Northwind Dashboard for Android](../samples/NorthwindDashboard.Android) | The same XAML and C# as an Android app: edge to edge with safe areas, soft keyboard, touch, pinch, pen ink, text selection, clipboard, live regions. | `docs/images/android/` |
| [Northwind Dashboard for iOS](../samples/NorthwindDashboard.iOS) | The same XAML and C# as an iPhone and iPad app, with a scripted tour run in the simulators. | `docs/images/ios/` |
| [HelloWasm](../samples/HelloWasm) | A WPF NT application in a web page (WebAssembly): compiled XAML, a menu, text box, combo box, a modal dialog and message boxes, with the asynchronous and the blocking calls side by side. | `docs/images/wasm/` |
| [Northwind Dashboard for the browser](../samples/NorthwindDashboard.Browser) | The same XAML and C# as a web page: all seven views and the order dialog in Chromium. | `docs/images/wasm/` |
| [AnimatedDialog](../samples/AnimatedDialog) | A checkout dialog in which everything that moves is an animation: a card that turns over in 3D (Motion), a button that becomes a spinner, a check mark and confetti (WPF animations). | |
| [HelloSdk](../samples/HelloSdk) | The smallest WPF NT application made with the `IceTeaGroup.WPF-NT` package only; runs in a window, headless, or as NativeAOT. | |
| [WinFormsInWpf](../samples/WinFormsInWpf) | A WPF window hosting a Windows Forms order panel (winforms-nt) that itself hosts WPF content. | `docs/images/interop/` |
| [IosProbe](../samples/IosProbe) | A minimal UIKit app (no WPF) that checks the iOS toolchain and simulator loop. | |

Test applications in `tests/WPF-NT/Apps` are also useful demonstrations: `HelloWindow` (a window with common
controls, a gallery of menus, trees, tabs and tooltips with `HELLO_XAML=Gallery.xaml`, and the accessibility and
input method checks), `MvvmDemo` (a task board exercising data binding, validation, commands and custom controls) and
`ClipboardProbe` (clipboard between processes).

Other screenshots: the modern controls in `docs/images/modern/` (visual, workflow, planning and grid groups; right to
left; command palette), the Android and iOS themes in `docs/images/themes/`, bidirectional text samplers in
`docs/images/text/`, and early rendering, imaging and effects scenes in `docs/status/images/`.

## Quality

- **Modern-control and core tests** (`tests/WPF-NT/Modern`): about 290 tests that run controls in real WPF windows on
  the headless platform and inject mouse, wheel, keyboard, text, pen, file drop and input method events through
  WPF's whole input stack. 141 of them cover WPF NT core behavior: rendering, managed LineServices, flow documents and
  `RichTextBox`, bidirectional text, compositions, pen, rich clipboard, `ShowDialogAsync`, UI Automation peers,
  the AT-SPI2 bridge over an in-process D-Bus, themes and the native Windows backend's logic. Many tests save
  snapshots (the frames WPF NT presented, in light and dark), uploaded by CI for review.
- **Media tests** (`MediaTests` in `tests/WPF-NT/Modern`): `MediaPlayer`, `MediaElement`, `VideoDrawing`, `MediaTimeline` and
  `SoundPlayerAction` on the headless fake player, and real decoding with GStreamer (Linux) and Media Foundation
  (Windows); `tests/WPF-NT/Apps/MediaProbe` plays a clip in a real window and checks its colour bars.
  `MediaPlayerViewTests` drive the `MediaPlayerView` control with injected input on the fake player.
- **Interop tests** (`tests/WPF-NT/Interop`): 26 tests of `WindowsFormsHost` and `ElementHost`, of the automatic bridge and of the idle modal loop.
- **Upstream tests**: dotnet/wpf's System.Xaml and WindowsBase test suites run on Linux (2,393 of 2,394 and 20,932 of
  21,016 passed when last recorded).
- **Smoke and spike tests**: every public `DependencyObject` type with a parameterless constructor is created (432 of
  440; the rest are out of scope or need IME and ink services); a binary-compatibility spike loads third-party WPF
  libraries; imaging, XAML rendering and markup compilation spikes.
- **CI workflows**: `wpfnt-ci.yml` (Linux, started by hand: Release build, tests, fidelity check, NativeAOT; Android APK
  build; macOS on demand), `wpfnt-fidelity.yml` (fidelity references from Microsoft's WPF on Windows and the
  comparison, on demand), `wpfnt-ios.yml` (iOS simulators), `wpfnt-windows.yml` (Windows on demand: Debug build with the .NET SDK and
  with Visual Studio's MSBuild, tests, UI Automation check, native backend run), `wpfnt-packages.yml` (packs, checks
  and publishes the NuGet packages, including a NativeAOT run of HelloSdk and the third-party package build).
- **End-to-end scripts**: AT-SPI2 with at-spi2-core and pyatspi under Xvfb; UI Automation on Windows; clipboard between
  two processes; real X11 input through XTest; the Android and iOS sample tours.
- **Fidelity against Microsoft's WPF** ([FIDELITY.md](FIDELITY.md)): a golden corpus of 144 XAML scenes (shapes,
  brushes, opacity, clips, transforms, images, tile brushes, effects, shader effects, 3D, text, Aero2 and Fluent
  controls, layout, flow documents) is rendered by Microsoft's WPF on a Windows runner (`RenderTargetBitmap`, 96 DPI; the reference images
  are committed) and by WPF NT's headless renderer on Linux, with the same bundled fonts on both sides. Each scene is
  scored by structural similarity (SSIM) and the share of pixels that differ beyond a small tolerance; the overall
  score is the mean SSIM x 100. **Score: 99.84** (106 of 144 scenes within 1% differing pixels; every category
  above 99.6, text 99.71, Aero2 controls 99.92, Fluent controls 99.90). Text conformance: 25 `FormattedText` probes (widths,
  line heights, baselines, every character's position, line breaks, trimming, alignment) match WPF exactly. Every
  push checks per-scene thresholds, so rendering regressions fail CI. Known differences, such as a few hinted glyph heights
  and list bullets, are listed in FIDELITY.md.

- **Performance** ([PERFORMANCE.md](PERFORMANCE.md)): whole frames (the first, a resize, a view drawn whole) are drawn in
  horizontal bands on several threads, with fast paths for rectangles on whole pixels, rectangular clips without
  masks and solid colors, all giving the same pixels (Northwind at 1920x1080 headless on a shared 4-core machine: 110 to
  35 ms per whole frame, 3200x2000: 146-206 to 69-73 ms); on Windows a live resize renders and presents one frame per
  size step while that fits a frame's time (larger windows coalesce the steps) and frames are presented by the composition thread; WPF NT's assemblies are optimized in Debug builds too
  (Northwind Debug frames 2 to 5 times faster); traces go to `WPFNT_TRACE_FILE` as well (GUI applications without a
  console). Windows redraw only their dirty regions (exactly the pixels of a
  whole redraw; `WPFNT_DIRTY_REGIONS_VERIFY=1` checks every partial frame byte for byte, run over all modern tests and
  the Northwind views), present only the dirty rectangles (Windows `BitBlt` and `UpdateLayeredWindowIndirect`, X11
  `XShmPutImage`, SDL `SDL_UpdateWindowSurfaceRects`), cull what is off screen and draw text from a bounded glyph
  cache; frames are paced by interlocked presentation. Scrolling by whole device pixels shifts the pixels that stay
  visible and draws only the uncovered strip and what changed; a control that draws everything in `OnRender` redraws
  only the records that differ from its last render data; hidden views are not walked. Northwind Dashboard,
  1600x1000, Release, headless: hovering the sidebar 3-5 ms per frame, selecting a DataGrid row 7-9 ms, scrolling the
  DataGrid 12-16 ms (15-17% of the window redrawn; 32-49 ms whole before), dragging a card of the fulfillment board
  8-10 ms per frame (6% redrawn; 29-44 ms and 48% before dirty regions). The board draws each lane into a visual of its
  own, so its sideways auto-scroll under a dragged card shifts pixels: at the Tablet size (1028x749) the drag has no
  whole frame (11 of 23 before) and redraws 13% (57%); at a scale of 2.0 (3200x2000 pixels) it redraws 5.5% (16%), 19-26
  ms per frame (35 ms). High-DPI windows are measured headless (`--scale`; PERFORMANCE.md). A viewport that scrolled keeps a pre-painted scroll layer (its
  content one viewport above and below, painted at idle and taken from frames): scroll steps and touch flings copy the
  strip they uncover instead of drawing it (every such frame equals a whole redraw in verification mode), virtualizing
  lists keep a page of rows realized on each side, and the hover change under a still pointer is in the same frame as
  the wheel step (one frame per notch instead of two). Headless numbers are in PERFORMANCE.md; touch flings on Android
  and iOS devices are not measured yet. On Windows (runs 44643702544, 44668414750) wheel steps did not shift pixels
  (the grid's viewport was redrawn every notch, headless too; not on Linux): with the fonts there the grid's
  background ends a fraction of a pixel past the viewport's edge and was wrongly taken not to fill it; fixed
  (item-scrolled DataGrid, ListBox and StackPanel covered by a test); verified on Windows in run 44688774556 (20 of 20 wheel
  steps shifted, 19 from the scroll layer, 14% redrawn, 10.4 ms input to frame). Startup: a startup JIT profile
(.NET's multicore JIT, kept per application in the user's cache folder), the Unicode classification tables and the font
index built on other cores (the font index kept between runs in the user's cache folder, re-reading only changed font
files; `WPFNT_FONT_CACHE=0` turns that off), and no configuration system without a configuration file bring the Northwind Dashboard's
first frame from 3.3 to 2.4 s headless (a minimal window from 1.5 to 1.0-1.2 s); `WPFNT_TRACE_STARTUP=1` prints where
the time goes (PERFORMANCE.md, Startup). Compiling WPF NT's assemblies ReadyToRun takes about 0.5 s more off; not in
the package yet. Not yet: allocation-free frames (1.5-4 MB per frame).
  Measured by `NorthwindDashboard --perf`, `tests/WPF-NT/Perf` and `wpfnt-windows.yml` (`perf_only`, native Windows
  backend, run 44482226959, Release, input to frame against a whole redraw per frame: hover 8.9 -> 1.5 ms, row
  selection 12.7 -> 4.5 ms, scrolling 14.7 -> 10.1 ms, card drag 18.7 -> 8.8 ms; see PERFORMANCE.md). Debug builds are several times slower: try
  applications in Release.

## Planned

From [ROADMAP.md](ROADMAP.md), in the order of work; no dates.

Still open in wave 2:
- Fidelity: references at 144 and 192 DPI, control states (hover, pressed, focused), non-Latin scripts, and the
  renderer differences the corpus found (FIDELITY.md).
- Accessibility: AT-SPI2 text attributes and the Hypertext, Document and Collection
  interfaces.
- Packaging: the designer on `IceTeaGroup.WPF-NT`; `dotnet new` templates.
- The native Windows backend as a complete alternative to SDL3.

Wave 3:
- Media: done on Linux (GStreamer), Windows (Media Foundation) and the headless platform ([MEDIA.md](MEDIA.md)); macOS (AVFoundation, macOS workflow); iOS (AVFoundation) and Android (`MediaPlayer`, frames through OpenGL ES) implemented; the first emulator and simulator runs found failures, fixed, not yet rerun.
- Native desktop backends: X11 is the default on X11 sessions; Wayland (`WpfNt.Platform.Wayland`) is the default on
  Wayland sessions, verified under Weston and headless Sway, still to run under GNOME and KDE, with fractional scales
  and an input method; then dmabuf presentation. SDL3 remains the fallback. macOS: the native backend is the default (Retina, several displays, input methods
  and VoiceOver itself still to run).
- Mobile: iOS touch, keyboard, VoiceOver and Apple Pencil exercised in the simulator; native text selection on iOS;
  iPad full screen. Android: TalkBack; selection handles for `RichTextBox` and `PasswordBox`.
- Desktop clipboard and drag and drop: dragging out of WPF NT windows under GNOME, KDE and Sway (the Wayland backend
  drags out under Weston; X11, Windows and macOS done); RTF
  and custom formats with other applications.

Also planned (PLAN.md): hyphenation, spell checking, optimal paragraph breaking, variable and colour fonts, subpixel
text, colour management and image metadata, and an optional GPU backend.

## Keeping this file current

Every change that adds, completes or removes a user-visible feature updates this file in the same commit: the row's
status, its note, and the "Planned" list. Mark a feature Supported only when a test or a verified run covers it on that
platform.
