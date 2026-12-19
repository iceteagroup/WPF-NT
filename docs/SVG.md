# SVG images

In WPF NT an SVG file is an image like a PNG. Wherever WPF makes a bitmap from a URI, file, stream or download, an SVG
or gzip-compressed SVG (`.svgz`) document works and stays sharp at any size. The SVG engine is System.Drawing.Managed's
(SDM): its renderer and `SvgImage`, from the SystemDrawing-NT package (see "How it is built" below).

```xml
<Image Source="/Assets/save.svg" Width="16" Height="16" />
<Button>
  <Image Source="/Assets/save.svg" Width="16" Height="16" nt:Svg.TintWithForeground="True" />
</Button>
<Rectangle>
  <Rectangle.Fill><ImageBrush ImageSource="/Assets/pattern.svg" /></Rectangle.Fill>
</Rectangle>
<Window Icon="/Assets/app.svg" ... />
```

```csharp
var icon = new BitmapImage(new Uri("pack://application:,,,/Assets/save.svg"));   // or BitmapFrame.Create, BitmapDecoder.Create
var blue = Svg.Tinted(icon, Colors.RoyalBlue);                                    // WpfNt.Imaging.Svg
```

## What works

- **Every way WPF makes a bitmap:** `<Image Source="...">` in XAML (`ImageSourceConverter`), `BitmapImage`
  (`UriSource`, `StreamSource`, `DecodePixelWidth`/`Height`, downloads), `BitmapFrame.Create`, `BitmapDecoder.Create`
  (from a URI, file or stream), pack URIs to application resources (`<Resource Include="Assets/*.svg" />`),
  `ImageBrush`, `Window.Icon`, `ImageDrawing`.
- **Detected by content, never by extension:** like SDM's `Image.FromStream`, a document whose root element is `svg`
  (after the XML prolog, comments and doctype) is SVG, and gzip data whose content is such a document is SVGZ. The
  raster formats are checked first. A `.png` file that contains SVG is loaded as SVG; an `.svg` file that contains a
  PNG is loaded as PNG. The decoder's `CodecInfo` reports `image/svg+xml` and `.svg,.svgz`. SVG is decode-only (there
  is no SVG encoder).
- **Size:** `PixelWidth`/`PixelHeight` are the document's intrinsic size at 96 dpi (its `width` and `height` with
  their units, else its `viewBox`, else 300 x 150, rounded up), and `DpiX`/`DpiY` are 96, so `Image` lays it out at
  its natural size like a 96-dpi PNG. The pixel format is `Bgra32`.
- **Errors:** a document that is not well-formed, or that exceeds SDM's limits, fails like a broken PNG (the same
  exception, `FileFormatException`); data that is no image at all fails like any unknown format.

## Vector quality

An SVG image is a vector-backed `BitmapSource`. Its decoded frame keeps the document; caching it (`BitmapImage`'s
default cache option, `CachedBitmap`) keeps the frame itself rather than copying pixels. When the renderer draws it
(`DrawImage`, an `Image`, an `ImageBrush` tile), it asks for a texture of the size the image covers **on the device**,
computed from the full transform of that draw (layout size, `RenderTransform`, `LayoutTransform`, the window's DPI
scale, a `RenderTargetBitmap`'s DPI), and SDM renders the document at that size. The last four sizes per image
(at most 16 megapixels together) are cached, so steady redraws cost nothing; an animated size renders the document
again for every new size. An icon drawn at 16 px on a 200% screen is rendered at 32 x 32 device pixels;
the same icon scaled 8x by a transform has crisp edges, not a stretched 24-pixel bitmap (see the snapshot below).

The APIs that need pixels get the raster of the intrinsic size, rendered once: `CopyPixels`, `WriteableBitmap(source)`,
`FormatConvertedBitmap`, `CroppedBitmap`, encoders. A scaled bitmap (`DecodePixelWidth`/`Height`, a `TransformedBitmap`
with a scale) renders the document at the requested size instead of scaling the raster.

*Why not a `DrawingImage`?* Converting the SVG document to a WPF `Drawing` (as `VisualSvgIcon.ToDrawing` does for the
modern controls' icons) would lose most of SVG (filters, masks, patterns, CSS, text layout, markers) or need a second
renderer, and `BitmapImage`/`BitmapFrame`/`BitmapDecoder` must return a `BitmapSource`, so `Image` sources, window
icons and code that reads pixels could not use it. A bitmap source that the renderer redraws from the document gives
the full SDM renderer, keeps every WPF imaging API working, and is sharp everywhere.

## Tinting

`WpfNt.Imaging.Svg` (PresentationFramework) tints images; `xmlns:nt="clr-namespace:WpfNt.Imaging;assembly=PresentationFramework"`.
Tinting draws every painted pixel of the image in one colour, its alpha scaled by the colour's alpha (the usual icon
tint: shapes keep their antialiasing and transparency). An SVG image stays vector-backed when tinted; a raster image
is tinted pixel by pixel.

| API | Use |
|---|---|
| `nt:Svg.TintWithForeground="True"` (on an `Image`) | Tints with the inherited foreground (`TextElement.Foreground`): an icon in a button, menu item or list follows the control's foreground, including its hover and disabled looks. |
| `nt:Svg.Tint="{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}"` | A brush (a `SolidColorBrush`'s colour and opacity are used); bind it to any brush. Takes precedence over `TintColor`. |
| `nt:Svg.TintColor="#0078D4"` | A fixed colour (as SDM's `SvgImage.TintColor`; transparent, the default, does not tint). |
| `Svg.Tinted(ImageSource, Color)` | A tinted image for any other use: an `ImageBrush`, a window icon, a `DrawingContext`. Frozen and cached per source and colour. |
| `Svg.IsSvg(ImageSource)` | Whether a source is an SVG image. |

A local `Foreground` on a button wins over its template's disabled look, as in WPF; to have icons follow the disabled
state, let the theme or a style set the foreground.

An SVG image is tinted by SDM: WPF NT renders the document with SDM's `SvgImage.TintColor` (SDM's
`SvgRenderOptions.TintColor`), so the tint applies where each paint is resolved: fills, strokes, text, markers,
gradient stops, patterns, flood and lighting colours and `currentColor` take the tint's red, green and blue and keep
their own alpha; opacities still multiply; an embedded raster `<image>` becomes a silhouette in the tint; mask content
is not tinted (masks keep their shape); filters work on the tinted input. SDM uses only the red, green and blue of the
tint, so WPF NT applies the tint's alpha (a translucent tint colour, a brush's `Opacity`, a disabled foreground with
alpha) as an opacity on the rendered image; the result is the documented "colour with its alpha scaled". A tint stored
in the file (SDM's `<?sdm-tint #AARRGGBB?>` instruction, written when SDM saves a tinted `SvgImage`) is used when no
WPF NT tint is set. A raster image (PNG, JPEG, ...) is tinted by WPF NT pixel by pixel, with the same result.

For flat icons (opaque shapes, any number of colours, antialiased edges) the result is the same as tinting the
rendered pixels. It differs only where colours mix inside the document: a filter that changes colours
(`feColorMatrix`, `feComponentTransfer`, lighting) now works on the tinted colours, so its output need not be the
tint colour, where before every pixel of its output was recoloured.

## Security

Documents load with SDM's safe defaults (`SvgLoadOptions`): no external resources (an `<image href="other.png">`, a
`file:` or `http:` reference, an external style sheet are not fetched; `data:` URIs work), no external entities or
DTDs, and the `SvgLimits` defaults (32 MB input, 200,000 elements, nesting depth 256, entity expansion, `<use>`
instances, filter sizes, 64 megapixels per raster). A document wider or taller than 16,777,216 pixels does not load.
A rendered texture is at most 8192 pixels per side and 64 megapixels; a larger draw is sampled up from it.

## Snapshot

`tests/WPF-NT/Modern/Core/SvgImageTests.cs` (`Snapshot_SvgImages`) draws, from top to bottom: the icon at 16, 24, 48
and 96 pixels as SVG, then its 24-pixel raster stretched to the same sizes (blurred: what a PNG does); tinted with four
colours; in buttons with `TintWithForeground` (enabled and disabled); the SVGZ badge at 96 pixels, a tiled `ImageBrush`
of a tinted SVG, and the icon under a 4x `RenderTransform`.

![SVG images](images/svg/svg-images.png)

## How it is built

- PresentationCore references SDM, the SystemDrawing-NT package from nuget.org: its engine and its library layer (its
  System.Drawing API: `Graphics`, `Bitmap`, fonts, the SVG renderer and `SvgImage`). Applications get SDM at run time
  only, so its System.Drawing types do not reach their compile references (they can still reference System.Drawing.Common
  or SDM). SDM's code paths that
  interoperate with GDI+ reference System.Drawing.Common (through the extern alias `sdc`), which WPF NT applications
  now get as WPF applications on Windows do.
- `MS.Internal.WpfNt.Svg.SvgRaster` (PresentationCore) wraps `SvgImage`: detection (`SvgImageSniffer`), loading, rendering
  at a size, tinting (`SvgImage.TintColor`, then the tint's alpha as opacity).
- The managed WIC (`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Imaging`): `WicDecoder` recognizes SVG after the raster formats and
  makes a `WicSvgFrame`, a vector-backed `WicBitmapSource` (intrinsic raster for pixel reads, textures per device
  size for the renderer, tinted variants); `CreateBitmapFromSource` keeps it; `WicScaler` renders it at the scaled size.
- The renderer (`RenderWalker.DrawImage`, the `ImageBrush` resource) passes the device size of each draw to
  `BitmapImageResource.GetTexture`.
- `Image.OnRender` draws the tinted source when an `Svg` tint is set (docs/PATCHES.md).

Tests: `tests/WPF-NT/Modern/Core/SvgImageTests.cs` (pack URI, file, stream, XAML; sizes; sharpness against a stretched
raster under size, transforms, `DecodePixelWidth` and 192 dpi; pixels; `ImageBrush`; tinting with a colour, bound to a
foreground and following the disabled look; SVGZ; errors; external references; window icon).
