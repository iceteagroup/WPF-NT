// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>WIC's <c>IWICFormatConverter</c>: converts a source to another pixel format.</summary>
    internal sealed class WicFormatConverter : WicComputedSource
    {
        private Guid _format;
        private WicPalette _palette;

        internal override int Width => Source?.Width ?? 0;

        internal override int Height => Source?.Height ?? 0;

        internal override Guid PixelFormat => _format;

        internal override WicPalette Palette => _palette;

        /// <summary>Returns whether a conversion between two formats is supported.</summary>
        internal static bool CanConvert(Guid from, Guid to) =>
            WicPixelFormats.Info(from).BitsPerPixel > 0 && WicPixelFormats.Info(to).BitsPerPixel > 0;

        internal int Initialize(WicBitmapSource source, Guid format, WicPalette palette, WICPaletteType paletteType)
        {
            if (!CanConvert(source.PixelFormat, format))
            {
                return unchecked((int)0x88982f80); // WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT
            }

            _format = format;
            SetSource(source);
            _palette?.Release();
            _palette = null;
            PixelFormatInfo info = WicPixelFormats.Info(format);
            if (info.IsIndexed)
            {
                _palette = new WicPalette();
                if (palette is not null && palette.Colors.Length > 0)
                {
                    _palette.InitializeFrom(palette);
                }
                else if (source.Palette is { } sourcePalette && WicPixelFormats.Info(source.PixelFormat).IsIndexed)
                {
                    _palette.InitializeFrom(sourcePalette);
                }
                else if (paletteType != WICPaletteType.WICPaletteTypeCustom && paletteType != WICPaletteType.WICPaletteTypeOptimal)
                {
                    _palette.InitializePredefined(paletteType, false);
                }
                else
                {
                    WicBitmap pixels = Convert(source.Realize(), WicPixelFormats.Bgra32, null);
                    var argb = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels.Pixels.AsSpan());
                    _palette.InitializeFromPixels(argb, 1 << info.BitsPerPixel, false);
                    pixels.Release();
                }
            }

            return Interop.HResult.Ok;
        }

        protected override WicBitmap Compute() => Convert(Source.Realize(), _format, _palette);

        /// <summary>Converts a bitmap to a format; returns a new bitmap (the caller owns it).</summary>
        internal static WicBitmap Convert(WicBitmap source, Guid format, WicPalette palette)
        {
            var result = new WicBitmap(source.Width, source.Height, format, source.DpiX, source.DpiY);
            if (palette is not null)
            {
                result.SetPalette(palette);
            }

            if (source.PixelFormat == format && (palette is null || source.Palette is null || palette.Colors.AsSpan().SequenceEqual(source.Palette.Colors)))
            {
                for (int y = 0; y < source.Height; y++)
                {
                    source.Pixels.AsSpan(y * source.Stride, source.Stride).CopyTo(result.Pixels.AsSpan(y * result.Stride, result.Stride));
                }

                return result;
            }

            PixelFormatEnum from = source.Format;
            PixelFormatEnum to = result.Format;
            uint[] sourcePalette = source.Palette?.Colors;
            var row = new uint[source.Width];
            for (int y = 0; y < source.Height; y++)
            {
                WicPixelConverter.ReadRow(from, source.Pixels.AsSpan(y * source.Stride, source.Stride), 0, sourcePalette, row);
                WicPixelConverter.WriteRow(to, row, result.Pixels.AsSpan(y * result.Stride, result.Stride), result.Palette);
            }

            return result;
        }
    }

    /// <summary>WIC's <c>IWICBitmapClipper</c>: a rectangle of a source.</summary>
    internal sealed class WicClipper : WicComputedSource
    {
        private Int32Rect _rect;

        internal override int Width => _rect.Width;

        internal override int Height => _rect.Height;

        internal override Guid PixelFormat => Source?.PixelFormat ?? Guid.Empty;

        internal override WicPalette Palette => Source?.Palette;

        internal int Initialize(WicBitmapSource source, Int32Rect rect)
        {
            if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0 || rect.X + rect.Width > source.Width || rect.Y + rect.Height > source.Height)
            {
                return Interop.HResult.InvalidArgument;
            }

            _rect = rect;
            SetSource(source);
            return Interop.HResult.Ok;
        }

        internal override int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer)
        {
            if (Source is null)
            {
                return unchecked((int)0x88982f0C);
            }

            if (x < 0 || y < 0 || x + width > _rect.Width || y + height > _rect.Height)
            {
                return Interop.HResult.InvalidArgument;
            }

            return Source.CopyPixels(_rect.X + x, _rect.Y + y, width, height, stride, bufferSize, buffer);
        }

        protected override unsafe WicBitmap Compute()
        {
            var result = new WicBitmap(Width, Height, PixelFormat, DpiX, DpiY);
            if (Palette is { } palette)
            {
                result.SetPalette(palette);
            }

            fixed (byte* pixels = result.Pixels)
            {
                int hr = Source.CopyPixels(_rect.X, _rect.Y, _rect.Width, _rect.Height, (uint)result.Stride, (uint)result.Pixels.Length, (IntPtr)pixels);
                System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
            }

            return result;
        }
    }

    /// <summary>WIC's <c>IWICBitmapFlipRotator</c>: rotation by multiples of 90 degrees and flips.</summary>
    internal sealed class WicFlipRotator : WicComputedSource
    {
        private WICBitmapTransformOptions _options;

        private bool Swaps => ((int)_options & 1) != 0;

        internal override int Width => Source is null ? 0 : Swaps ? Source.Height : Source.Width;

        internal override int Height => Source is null ? 0 : Swaps ? Source.Width : Source.Height;

        internal override double DpiX => Source is null ? 96 : Swaps ? Source.DpiY : Source.DpiX;

        internal override double DpiY => Source is null ? 96 : Swaps ? Source.DpiX : Source.DpiY;

        internal override Guid PixelFormat => Source?.PixelFormat ?? Guid.Empty;

        internal override WicPalette Palette => Source?.Palette;

        internal int Initialize(WicBitmapSource source, WICBitmapTransformOptions options)
        {
            _options = options;
            SetSource(source);
            return Interop.HResult.Ok;
        }

        protected override unsafe WicBitmap Compute()
        {
            WicBitmap source = Source.Realize();
            var result = new WicBitmap(Width, Height, PixelFormat, DpiX, DpiY);
            if (Palette is { } palette)
            {
                result.SetPalette(palette);
            }

            int rotation = (int)_options & 3;
            bool flipX = ((int)_options & 8) != 0;
            bool flipY = ((int)_options & 16) != 0;
            int bpp = source.BitsPerPixel;
            int w = result.Width, h = result.Height, sw = source.Width, sh = source.Height;
            fixed (byte* src = source.Pixels)
            fixed (byte* dst = result.Pixels)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        // Destination pixel -> source pixel: undo the flips (applied after the rotation), then the rotation.
                        int dx = flipX ? w - 1 - x : x;
                        int dy = flipY ? h - 1 - y : y;
                        (int sx, int sy) = rotation switch
                        {
                            1 => (dy, sh - 1 - dx),
                            2 => (sw - 1 - dx, sh - 1 - dy),
                            3 => (sw - 1 - dy, dx),
                            _ => (dx, dy),
                        };
                        WicPixelConverter.CopyBits(dst + ((long)y * result.Stride), 0, (long)x * bpp, src + ((long)sy * source.Stride), 0, (long)sx * bpp, 1, bpp);
                    }
                }
            }

            return result;
        }
    }

    /// <summary>
    /// WIC's <c>IWICBitmapScaler</c>: resamples a source to another size. Nearest neighbor copies pixels; the other
    /// modes filter premultiplied colors (bilinear when enlarging, area averaging when reducing, as Fant does).
    /// </summary>
    internal sealed class WicScaler : WicComputedSource
    {
        private int _width;
        private int _height;
        private WICInterpolationMode _mode;

        internal override int Width => _width;

        internal override int Height => _height;

        internal override double DpiX => Source is null ? 96 : Source.DpiX * _width / Source.Width;

        internal override double DpiY => Source is null ? 96 : Source.DpiY * _height / Source.Height;

        internal override Guid PixelFormat => Source is null ? Guid.Empty : OutputFormat(Source.PixelFormat, _mode);

        internal override WicPalette Palette => _mode == WICInterpolationMode.NearestNeighbor ? Source?.Palette : null;

        internal int Initialize(WicBitmapSource source, int width, int height, WICInterpolationMode mode)
        {
            if (width <= 0 || height <= 0)
            {
                return Interop.HResult.InvalidArgument;
            }

            _width = width;
            _height = height;
            _mode = mode;
            SetSource(source);
            return Interop.HResult.Ok;
        }

        /// <summary>Filtering keeps 8-bit color formats and turns the others into (premultiplied) BGRA.</summary>
        private static Guid OutputFormat(Guid source, WICInterpolationMode mode)
        {
            PixelFormatEnum format = WicPixelFormats.ToEnum(source);
            if (mode == WICInterpolationMode.NearestNeighbor)
            {
                return source;
            }

            return format switch
            {
                PixelFormatEnum.Bgra32 or PixelFormatEnum.Pbgra32 or PixelFormatEnum.Bgr32 or PixelFormatEnum.Bgr24
                    or PixelFormatEnum.Rgb24 or PixelFormatEnum.Gray8 => source,
                _ => WicPixelFormats.Info(format).HasAlpha || WicPixelFormats.Info(format).IsIndexed ? WicPixelFormats.Bgra32 : WicPixelFormats.Bgr32,
            };
        }

        protected override unsafe WicBitmap Compute()
        {
            if (Source is WicSvgFrame svg)
            {
                // An SVG image scaled (DecodePixelWidth, TransformedBitmap) is rendered at that size.
                return svg.RenderBitmap(_width, _height, DpiX, DpiY);
            }

            WicBitmap source = Source.Realize();
            if (_mode == WICInterpolationMode.NearestNeighbor)
            {
                var nearest = new WicBitmap(_width, _height, source.PixelFormat, DpiX, DpiY);
                if (source.Palette is { } palette)
                {
                    nearest.SetPalette(palette);
                }

                int bpp = source.BitsPerPixel;
                fixed (byte* src = source.Pixels)
                fixed (byte* dst = nearest.Pixels)
                {
                    for (int y = 0; y < _height; y++)
                    {
                        int sy = (int)(((y + 0.5) * source.Height) / _height);
                        for (int x = 0; x < _width; x++)
                        {
                            int sx = (int)(((x + 0.5) * source.Width) / _width);
                            WicPixelConverter.CopyBits(dst + ((long)y * nearest.Stride), 0, (long)x * bpp, src + ((long)sy * source.Stride), 0, (long)sx * bpp, 1, bpp);
                        }
                    }
                }

                return nearest;
            }

            uint[] texels = ImageResampler.ReadPremultiplied(source);
            uint[] scaled = ImageResampler.Resize(texels, source.Width, source.Height, _width, _height, _mode != WICInterpolationMode.Linear);
            var result = new WicBitmap(_width, _height, PixelFormat, DpiX, DpiY);
            PixelFormatEnum format = result.Format;
            var row = new uint[_width];
            for (int y = 0; y < _height; y++)
            {
                if (format == PixelFormatEnum.Pbgra32)
                {
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(scaled.AsSpan(y * _width, _width)).CopyTo(result.Pixels.AsSpan(y * result.Stride));
                    continue;
                }

                for (int x = 0; x < _width; x++)
                {
                    row[x] = WicPixelConverter.Unpremultiply(scaled[(y * _width) + x]);
                }

                WicPixelConverter.WriteRow(format, row, result.Pixels.AsSpan(y * result.Stride, result.Stride), null);
            }

            return result;
        }
    }
}
