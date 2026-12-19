# SDM: decoders deliver only GDI+ pixel layouts (16-bit samples on GDI+'s linear scale)

**Status:** SDM API gap, low priority, no patch proposed. WPF NT converts what SDM delivers to the nearest WPF format
and has its own converters for the formats GDI+ does not have.

## Need

WPF's decoders (WIC) report an image in its own format: a 16-bit PNG or TIFF is `Rgb48`, `Rgba64` or `Gray16`, a CMYK
JPEG or TIFF is `Cmyk32`, and `BitmapSource.Format` and `CopyPixels` return those samples unchanged. WPF also has 26
pixel formats in all (`PixelFormats`: `Gray2/4/8/16`, `Gray32Float`, `Bgr101010`, the 128-bit float formats,
`Indexed2`, …).

## Where in SDM (13703dc)

- `NET/System/Drawing/Engine/Pixels/PixelLayout.cs`, lines 9-25: GDI+'s formats only (1/4/8 bpp indexed, 16 bpp grey,
  555, 565, 1555, 24/32 bpp, 48 bpp RGB, 64 bpp ARGB/PARGB).
- `NET/System/Drawing/Engine/Codecs/Png/PngDecoder.cs`, line 27 and lines 566-581 (the non-GDI+ layouts): 16-bit grey
  and truecolour become `Format48bppRgb`, 16-bit with alpha `Format64bppArgb`, "converted to the GDI+ linear 0-8192
  scale" by `Codecs/Common/WideSamples.cs` (`One = 8192`, `Gamma = 2.2`, lines 19-22): the 16-bit gamma-encoded
  samples are linearized and quantized to 13 bits, so the original values cannot be recovered (dark values lose the
  most).
- `NET/System/Drawing/Engine/Codecs/Tiff/TiffPage.cs`, line 22: the same for 16-bit TIFF.
- `NET/System/Drawing/Engine/Codecs/Jpeg/JpegColorConverter.cs`, line 308: CMYK and YCCK JPEGs are converted to BGR
  (24 bpp), with no option to keep the CMYK samples.

This is right for System.Drawing, whose `Bitmap` exposes exactly these layouts.

## What WPF NT does instead

- `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Imaging/WicCodecs.cs`, `ToBitmap` (lines 274-318): indexed
  layouts with a grey ramp become `BlackWhite`/`Gray4`/`Gray8`, the others map to `Bgr555`, `Bgr565`, `Bgr24`, `Bgr32`,
  `Bgra32`, `Pbgra32`; `Format48bppRgb` is converted to `Bgr24` and everything else (64 bpp) to `Bgra32`. A 16-bit
  image therefore decodes as an 8-bit one in WPF NT, and a CMYK JPEG as `Bgr24`, where WPF reports `Rgb48`/`Rgba64`/
  `Gray16` and `Cmyk32`.
- `Imaging/WicPixelFormats.cs` and `Imaging/WicPixelConverter.cs`: WPF NT's own table and converters for all 26 WPF
  formats (WPF channel order and gamma), used for format conversion.

## Proposed change

A decoder option that keeps the file's samples, next to the existing `GdiPlusLayouts` switch of `PngDecoderOptions`:
16-bit samples as stored (big-endian order resolved, gamma-encoded, 0-65535), 16-bit grey kept as grey (8-bit grey
already comes as an indexed grey ramp), and CMYK kept as CMYK, in buffer layouts outside GDI+'s list (for example
`Rgb48Raw`, `Rgba64Raw`, `Gray16Raw`, `Cmyk32`, internal to the engine). The System.Drawing layer would keep converting
to GDI+'s layouts; WPF NT would map the raw layouts to WPF's formats directly. Low priority: few WPF applications depend
on 16-bit or CMYK sources.
