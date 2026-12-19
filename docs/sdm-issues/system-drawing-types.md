# SDM: System.Drawing.Common types and members it does not define

**Status:** fixed upstream: SDM `96a4d518` defines all 33 types below (`fb891126`, `cdfc269f`: `Imaging.Effects`;
`8e075f3f`: `Interop.LOGFONT` and the handle members) and `Graphics.FromHwnd`/`FromHdc` (compatibility members,
warning SDM0002; `FromHwnd(IntPtr.Zero)` measures at the screen's resolution). The facades of WPF NT's Windows Forms
add-on forward what the SDM build it runs with defines (`eng/WPF-NT/tools/WinFormsFacades`); that is winforms-nt's SDM,
not WPF NT's pin, so the list in `docs/COMPATIBILITY.md` changes when that build moves to SDM 4.2 at `96a4d518` or later
(not re-run here).

The text below describes the state at `13703dc`.

## Need

WPF NT's Windows Forms add-on lets applications built for Windows run on winforms-nt and SDM: facades with Microsoft's
assembly names forward every public type that winforms-nt or SDM defines (`docs/COMPATIBILITY.md`, "Facades"). A type
neither defines is left out, so a reference to it throws `TypeLoadException` (a missing member,
`MissingMethodException`) when the code that uses it runs.

## Where in SDM (13703dc)

Of `System.Drawing.Common` 10.0's public types, 33 have no counterpart in SDM (`docs/COMPATIBILITY.md`,
"System.Drawing.Common types SDM lacks"; re-checked by name in SDM's sources at `13703dc`, none is defined):

| Types | Count |
|---|---|
| `System.Drawing.Imaging.Effects.*` (the GDI+ 1.1 effects: `Effect`, `BlurEffect`, `SharpenEffect`, `TintEffect`, …) | 23 |
| `System.Drawing.Imaging.CachedBitmap` | 1 |
| `System.Drawing.Imaging.ColorMode`, `DitherType`, `PaletteFlags`, `PaletteType` | 4 |
| `System.Drawing.Interop.LOGFONT` | 1 |
| `System.Drawing.StringUnit` | 1 |
| `System.Drawing.BitmapSuffixInSameAssemblyAttribute`, `BitmapSuffixInSatelliteAssemblyAttribute` | 2 |
| `System.Drawing.Design.CategoryNameCollection` | 1 |

Members: `Graphics.FromHwnd(IntPtr)` is not defined (found by the audit of LINQPad's results grid,
`docs/COMPATIBILITY.md`), nor is `Graphics.FromHdc`; `NET/System/Drawing/Graphics.DeviceContext.cs`, line 135, says
`FromHdc` is not supported.

## What WPF NT does instead

Nothing: `eng/WPF-NT/tools/WinFormsFacades` leaves the types out of the facade and lists them in the runtime's report
(`<runtime>/doc/winforms-facades.md`); `WinFormsFacades --audit <app.dll>` lists the ones an application references.

## Proposed change

Most of these are cheap to add without the behaviour behind them, which turns a load failure into a working call or a
clear exception at the point of use:

- the enums and attributes (`ColorMode`, `DitherType`, `PaletteFlags`, `PaletteType`, `StringUnit`, the two
  `BitmapSuffix…` attributes) and `CategoryNameCollection`: plain declarations;
- `Interop.LOGFONT` and the `Font` members that take it, over the existing face name, height, weight, italic,
  underline, strike-out and charset;
- `CachedBitmap`: a `Bitmap` snapshot in the device format, drawn with `Graphics.DrawCachedBitmap`;
- `Graphics.FromHwnd(IntPtr.Zero)`: a screen-compatible measuring `Graphics` (96 dpi or the host's), the common use in
  applications that only measure text; other handles `PlatformNotSupportedException` unless a host registers a
  resolver;
- the `Effects` classes: the colour adjustments (brightness and contrast, colour balance, curves, lookup table, colour
  matrix, hue/saturation/lightness, levels, tint) are per-pixel operations like those SDM already applies for
  `ImageAttributes`; blur, sharpen and red-eye correction need a convolution (see
  [layers-and-blur.md](layers-and-blur.md)).
