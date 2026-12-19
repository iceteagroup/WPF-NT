// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing.Engine.Codecs;
using System.Drawing.Engine.Codecs.Bmp;
using System.Drawing.Engine.Codecs.Gif;
using System.Drawing.Engine.Codecs.Ico;
using System.Drawing.Engine.Codecs.Jpeg;
using System.Drawing.Engine.Codecs.Png;
using System.Drawing.Engine.Codecs.Tiff;
using System.Drawing.Engine.Codecs.WebP;
using System.Drawing.Engine.Pixels;
using System.IO;
using System.Windows.Media;
using MS.Internal.WpfNt.Interop;
using MS.Internal.WpfNt.Svg;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>The image file formats WPF NT reads and writes (on SDM's codecs).</summary>
    internal enum WicContainer
    {
        Bmp,
        Png,
        Ico,
        Jpeg,
        Gif,
        Tiff,
        WebP,

        /// <summary>SVG and gzip-compressed SVG (decoding only; a vector-backed frame, docs/SVG.md).</summary>
        Svg,
    }

    /// <summary>WIC's component info for a codec (<c>IWICBitmapCodecInfo</c>/<c>IWICBitmapDecoderInfo</c>).</summary>
    internal sealed class WicCodecInfo : NativeObject
    {
        private static readonly Guid s_webPContainer = new(0xe094b0e2, 0x67f2, 0x45b3, 0xb0, 0xea, 0x11, 0x53, 0x37, 0xca, 0x7c, 0xf3);
        private static readonly Guid s_webPDecoder = new(0x7693e886, 0x51c9, 0x4070, 0x84, 0x19, 0x9f, 0x70, 0x73, 0x8e, 0xc8, 0xfa);

        // WIC has no SVG codec: WPF NT's own identifiers.
        private static readonly Guid s_svgContainer = new("773fccbd-c4fe-4a39-98cc-bc9b9c5df2be");
        private static readonly Guid s_svgDecoder = new("42be1c2f-d681-433f-bae9-36c0054f6630");

        private WicCodecInfo(WicContainer container, bool encoder)
        {
            Container = container;
            IsEncoder = encoder;
        }

        internal WicContainer Container { get; }

        internal bool IsEncoder { get; }

        internal Guid ContainerFormat => Container switch
        {
            WicContainer.Bmp => MILGuidData.GUID_ContainerFormatBmp,
            WicContainer.Png => MILGuidData.GUID_ContainerFormatPng,
            WicContainer.Ico => MILGuidData.GUID_ContainerFormatIco,
            WicContainer.Jpeg => MILGuidData.GUID_ContainerFormatJpeg,
            WicContainer.Gif => MILGuidData.GUID_ContainerFormatGif,
            WicContainer.Tiff => MILGuidData.GUID_ContainerFormatTiff,
            WicContainer.Svg => s_svgContainer,
            _ => s_webPContainer,
        };

        internal Guid Clsid => (Container, IsEncoder) switch
        {
            (WicContainer.Bmp, false) => MILGuidData.CLSID_WICBmpDecoder,
            (WicContainer.Png, false) => MILGuidData.CLSID_WICPngDecoder,
            (WicContainer.Ico, false) => MILGuidData.CLSID_WICIcoDecoder,
            (WicContainer.Jpeg, false) => MILGuidData.CLSID_WICJpegDecoder,
            (WicContainer.Gif, false) => MILGuidData.CLSID_WICGifDecoder,
            (WicContainer.Tiff, false) => MILGuidData.CLSID_WICTiffDecoder,
            (WicContainer.WebP, false) => s_webPDecoder,
            (WicContainer.Svg, false) => s_svgDecoder,
            (WicContainer.Bmp, true) => MILGuidData.CLSID_WICBmpEncoder,
            (WicContainer.Png, true) => MILGuidData.CLSID_WICPngEncoder,
            (WicContainer.Jpeg, true) => MILGuidData.CLSID_WICJpegEncoder,
            (WicContainer.Gif, true) => MILGuidData.CLSID_WICGifEncoder,
            (WicContainer.Tiff, true) => MILGuidData.CLSID_WICTiffEncoder,
            _ => Guid.Empty,
        };

        internal string FriendlyName => $"WPF NT {Container.ToString().ToUpperInvariant()} {(IsEncoder ? "Encoder" : "Decoder")}";

        internal string MimeTypes => Container switch
        {
            WicContainer.Bmp => "image/bmp",
            WicContainer.Png => "image/png",
            WicContainer.Ico => "image/ico,image/x-icon",
            WicContainer.Jpeg => "image/jpeg,image/jpe,image/jpg",
            WicContainer.Gif => "image/gif",
            WicContainer.Tiff => "image/tiff,image/tif",
            WicContainer.Svg => "image/svg+xml",
            _ => "image/webp",
        };

        internal string FileExtensions => Container switch
        {
            WicContainer.Bmp => ".bmp,.dib,.rle",
            WicContainer.Png => ".png",
            WicContainer.Ico => ".ico,.icon",
            WicContainer.Jpeg => ".jpeg,.jpe,.jpg,.jfif,.exif",
            WicContainer.Gif => ".gif",
            WicContainer.Tiff => ".tiff,.tif",
            WicContainer.Svg => ".svg,.svgz",
            _ => ".webp",
        };

        internal bool SupportsAnimation => Container is WicContainer.Gif or WicContainer.WebP;

        internal bool SupportsLossless => Container != WicContainer.Jpeg;

        internal bool SupportsMultiframe => Container is WicContainer.Gif or WicContainer.Tiff or WicContainer.Ico or WicContainer.WebP;

        internal static WicCodecInfo Create(WicContainer container, bool encoder) => new(container, encoder);

        /// <summary>Returns the container an encoder container format GUID names, or null.</summary>
        internal static WicContainer? FromContainerFormat(Guid format)
        {
            foreach (WicContainer container in Enum.GetValues<WicContainer>())
            {
                if (new WicCodecInfo(container, false).ContainerFormat == format)
                {
                    return container;
                }
            }

            return null;
        }

        /// <summary>Identifies an image file from its first bytes, or null.</summary>
        internal static WicContainer? Detect(ReadOnlySpan<byte> data)
        {
            if (PngDecoder.IsPng(data))
            {
                return WicContainer.Png;
            }

            if (JpegDecoder.IsJpeg(data))
            {
                return WicContainer.Jpeg;
            }

            if (GifDecoder.IsGif(data))
            {
                return WicContainer.Gif;
            }

            if (BmpDecoder.IsBmp(data))
            {
                return WicContainer.Bmp;
            }

            if (WebPDecoder.IsWebP(data))
            {
                return WicContainer.WebP;
            }

            if (TiffDecoder.IsTiff(data))
            {
                return WicContainer.Tiff;
            }

            if (IcoDecoder.IsIco(data))
            {
                return WicContainer.Ico;
            }

            return null;
        }
    }

    /// <summary>A decoder (WIC's <c>IWICBitmapDecoder</c>): the file is decoded by SDM's codecs when it is created.</summary>
    internal sealed class WicDecoder : NativeObject
    {
        private readonly List<WicBitmapSource> _frames = new();

        private WicDecoder(WicContainer container)
        {
            Container = container;
        }

        internal WicContainer Container { get; }

        internal IReadOnlyList<WicBitmapSource> Frames => _frames;

        /// <summary>Decodes a file; returns an HRESULT (WINCODEC_ERR_COMPONENTNOTFOUND for unknown formats).</summary>
        internal static int Create(byte[] data, out WicDecoder decoder)
        {
            decoder = null;
            WicContainer? container = WicCodecInfo.Detect(data);
            if (container is null)
            {
                // SVG is recognized by content after the raster signatures, as by SDM's Image.FromStream.
                return SvgRaster.IsSvg(data) ? CreateSvg(data, out decoder) : unchecked((int)0x88982f50); // WINCODEC_ERR_COMPONENTNOTFOUND
            }

            DecodedImage image;
            try
            {
                image = Decode(container.Value, data);
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or IndexOutOfRangeException or NotSupportedException or OverflowException)
            {
                return unchecked((int)0x88982f60); // WINCODEC_ERR_BADIMAGE
            }

            if (image is null || image.Frames.Count == 0)
            {
                return unchecked((int)0x88982f62); // WINCODEC_ERR_FRAMEMISSING
            }

            decoder = new WicDecoder(container.Value);
            foreach (DecodedFrame frame in image.Frames)
            {
                decoder._frames.Add(new WicFrameDecode(ToBitmap(frame.Pixels)));
            }

            return HResult.Ok;
        }

        /// <summary>Loads an SVG document (SDM's safe defaults and limits) as one vector-backed frame.</summary>
        private static int CreateSvg(byte[] data, out WicDecoder decoder)
        {
            decoder = null;
            SvgRaster svg;
            try
            {
                svg = SvgRaster.Load(data);
            }
            catch (Exception e) when (e is ArgumentException or InvalidDataException or FormatException or NotSupportedException or OverflowException)
            {
                return unchecked((int)0x88982f60); // WINCODEC_ERR_BADIMAGE
            }

            decoder = new WicDecoder(WicContainer.Svg);
            decoder._frames.Add(new WicSvgFrame(svg));
            return HResult.Ok;
        }

        private static DecodedImage Decode(WicContainer container, byte[] data)
        {
            switch (container)
            {
                case WicContainer.Png:
                    return PngDecoder.Decode(data, PngDecoderOptions.Default);
                case WicContainer.Jpeg:
                    return JpegDecoder.Decode(data);
                case WicContainer.Gif:
                    return GifDecoder.Decode(data);
                case WicContainer.Tiff:
                    return TiffDecoder.Decode(data);
                case WicContainer.WebP:
                    return WebPDecoder.Decode(data);
                case WicContainer.Ico:
                    return IcoDecoder.Decode(data).Image;
                default:
                {
                    DibDecodeResult result = BmpDecoder.Decode(data);
                    return result.Embedded switch
                    {
                        DibEmbeddedFormat.Jpeg => JpegDecoder.Decode(result.EmbeddedPayload.Span),
                        DibEmbeddedFormat.Png => PngDecoder.Decode(result.EmbeddedPayload, PngDecoderOptions.Default),
                        _ => result.Image,
                    };
                }
            }
        }

        /// <summary>Converts SDM pixels to a bitmap in the closest WPF pixel format.</summary>
        internal static WicBitmap ToBitmap(PixelBuffer pixels)
        {
            PixelFormatEnum format;
            PixelBuffer source = pixels;
            uint[] palette = null;
            switch (pixels.Layout)
            {
                case PixelLayout.Format1bppIndexed:
                case PixelLayout.Format4bppIndexed:
                case PixelLayout.Format8bppIndexed:
                    palette = pixels.Palette ?? Array.Empty<uint>();
                    format = pixels.Layout switch
                    {
                        PixelLayout.Format1bppIndexed => IsGrayRamp(palette, 2) ? PixelFormatEnum.BlackWhite : PixelFormatEnum.Indexed1,
                        PixelLayout.Format4bppIndexed => IsGrayRamp(palette, 16) ? PixelFormatEnum.Gray4 : PixelFormatEnum.Indexed4,
                        _ => IsGrayRamp(palette, 256) ? PixelFormatEnum.Gray8 : PixelFormatEnum.Indexed8,
                    };
                    break;
                case PixelLayout.Format16bppRgb555:
                    format = PixelFormatEnum.Bgr555;
                    break;
                case PixelLayout.Format16bppRgb565:
                    format = PixelFormatEnum.Bgr565;
                    break;
                case PixelLayout.Format24bppRgb:
                    format = PixelFormatEnum.Bgr24;
                    break;
                case PixelLayout.Format32bppRgb:
                    format = PixelFormatEnum.Bgr32;
                    break;
                case PixelLayout.Format32bppArgb:
                    format = PixelFormatEnum.Bgra32;
                    break;
                case PixelLayout.Format32bppPArgb:
                    format = PixelFormatEnum.Pbgra32;
                    break;
                case PixelLayout.Format48bppRgb:
                    source = PixelOperations.ConvertTo(pixels, PixelLayout.Format24bppRgb);
                    format = PixelFormatEnum.Bgr24;
                    break;
                default:
                    source = PixelOperations.ConvertTo(pixels, PixelLayout.Format32bppArgb);
                    format = PixelFormatEnum.Bgra32;
                    break;
            }

            var bitmap = new WicBitmap(source.Width, source.Height, WicPixelFormats.FromEnum(format), source.DpiX > 0 ? source.DpiX : 96, source.DpiY > 0 ? source.DpiY : 96);
            if (palette is not null && WicPixelFormats.Info(format).IsIndexed)
            {
                var wicPalette = new WicPalette();
                wicPalette.InitializeCustom(palette);
                bitmap.SetPalette(wicPalette);
                wicPalette.Release();
            }

            // SDM's rows are the pixels' bytes only, without the stride's padding (a 600-pixel 1bpp row is 75 bytes, its
            // stride 76): copy what each row has.
            for (int y = 0; y < source.Height; y++)
            {
                Span<byte> row = source.Row(y);
                int rowBytes = Math.Min(bitmap.Stride, row.Length);
                row[..rowBytes].CopyTo(bitmap.Pixels.AsSpan(y * bitmap.Stride, rowBytes));
            }

            return bitmap;
        }

        private static bool IsGrayRamp(uint[] palette, int count)
        {
            if (palette.Length != count)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                uint v = (uint)(i * 255 / (count - 1));
                if (palette[i] != (0xFF000000 | (v << 16) | (v << 8) | v))
                {
                    return false;
                }
            }

            return true;
        }

        protected override void OnFinalRelease()
        {
            foreach (WicBitmapSource frame in _frames)
            {
                frame.Release();
            }
        }
    }

    /// <summary>A decoded frame (WIC's <c>IWICBitmapFrameDecode</c>).</summary>
    internal sealed class WicFrameDecode : WicBitmapSource
    {
        private readonly WicBitmap _bitmap;

        internal WicFrameDecode(WicBitmap bitmap)
        {
            _bitmap = bitmap;
        }

        internal override int Width => _bitmap.Width;

        internal override int Height => _bitmap.Height;

        internal override Guid PixelFormat => _bitmap.PixelFormat;

        internal override double DpiX => _bitmap.DpiX;

        internal override double DpiY => _bitmap.DpiY;

        internal override WicPalette Palette => _bitmap.Palette;

        internal override WicBitmap Realize() => _bitmap;

        internal override int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer) =>
            _bitmap.CopyPixels(x, y, width, height, stride, bufferSize, buffer);

        protected override void OnFinalRelease()
        {
            _bitmap.Release();
            base.OnFinalRelease();
        }
    }

    /// <summary>An encoder (WIC's <c>IWICBitmapEncoder</c>): frames are collected and written by SDM's encoders on commit.</summary>
    internal sealed class WicEncoder : NativeObject
    {
        private readonly List<WicFrameEncode> _frames = new();
        private WicStream _stream;

        internal WicEncoder(WicContainer container)
        {
            Container = container;
        }

        internal WicContainer Container { get; }

        internal void Initialize(WicStream stream)
        {
            stream.AddRef();
            _stream?.Release();
            _stream = stream;
        }

        internal WicFrameEncode CreateFrame()
        {
            var frame = new WicFrameEncode(this);
            frame.AddRef();
            _frames.Add(frame);
            return frame;
        }

        internal int Commit()
        {
            if (_stream?.Stream is null)
            {
                return unchecked((int)0x88982f0C); // WINCODEC_ERR_NOTINITIALIZED
            }

            var pages = new List<(PixelBuffer Pixels, WicFrameEncode Frame)>();
            foreach (WicFrameEncode frame in _frames)
            {
                if (frame.Pixels is not null)
                {
                    pages.Add((ToPixelBuffer(frame.Pixels, frame.DpiX, frame.DpiY), frame));
                }
            }

            if (pages.Count == 0)
            {
                return unchecked((int)0x88982f62); // WINCODEC_ERR_FRAMEMISSING
            }

            Stream output = _stream.Stream;
            PixelBuffer first = pages[0].Pixels;
            switch (Container)
            {
                case WicContainer.Png:
                    PngEncoder.Encode(first, output);
                    break;
                case WicContainer.Jpeg:
                {
                    var options = new JpegEncoderOptions();
                    if (pages[0].Frame.Options.TryGetValue("ImageQuality", out object quality) && quality is float q)
                    {
                        options.Quality = Math.Clamp((int)Math.Round(q * 100), 1, 100);
                    }

                    JpegEncoder.Encode(first.Layout is PixelLayout.Format24bppRgb or PixelLayout.Format8bppIndexed ? first : PixelOperations.ConvertTo(first, PixelLayout.Format24bppRgb), output, options);
                    break;
                }

                case WicContainer.Bmp:
                    BmpEncoder.Encode(first, output);
                    break;
                case WicContainer.Gif:
                {
                    var frames = new List<GifEncoderFrame>();
                    foreach ((PixelBuffer pixels, _) in pages)
                    {
                        frames.Add(new GifEncoderFrame(pixels));
                    }

                    GifEncoder.Encode(output, frames, new GifEncoderOptions { PreserveTransparency = true });
                    break;
                }

                case WicContainer.Tiff:
                {
                    var frames = new List<TiffEncoderFrame>();
                    foreach ((PixelBuffer pixels, _) in pages)
                    {
                        frames.Add(new TiffEncoderFrame(pixels));
                    }

                    TiffEncoder.Encode(frames, output);
                    break;
                }

                default:
                    WebPEncoder.Encode(first, output, new WebPEncoderOptions { Lossless = true });
                    break;
            }

            output.Flush();
            return HResult.Ok;
        }

        /// <summary>Converts a bitmap to SDM pixels the encoders accept.</summary>
        private static PixelBuffer ToPixelBuffer(WicBitmap bitmap, double dpiX, double dpiY)
        {
            PixelLayout layout;
            WicBitmap source = bitmap;
            uint[] palette = null;
            switch (bitmap.Format)
            {
                case PixelFormatEnum.Indexed1:
                case PixelFormatEnum.BlackWhite:
                    layout = PixelLayout.Format1bppIndexed;
                    palette = bitmap.Palette?.Colors ?? new uint[] { 0xFF000000, 0xFFFFFFFF };
                    break;
                case PixelFormatEnum.Indexed4:
                    layout = PixelLayout.Format4bppIndexed;
                    palette = bitmap.Palette?.Colors;
                    break;
                case PixelFormatEnum.Indexed8:
                    layout = PixelLayout.Format8bppIndexed;
                    palette = bitmap.Palette?.Colors;
                    break;
                case PixelFormatEnum.Gray8:
                    layout = PixelLayout.Format8bppIndexed;
                    palette = new uint[256];
                    for (uint i = 0; i < 256; i++)
                    {
                        palette[i] = 0xFF000000 | (i << 16) | (i << 8) | i;
                    }

                    break;
                case PixelFormatEnum.Bgr24:
                    layout = PixelLayout.Format24bppRgb;
                    break;
                case PixelFormatEnum.Bgr32:
                    layout = PixelLayout.Format32bppRgb;
                    break;
                case PixelFormatEnum.Bgra32:
                    layout = PixelLayout.Format32bppArgb;
                    break;
                default:
                {
                    bool alpha = WicPixelFormats.Info(bitmap.Format).HasAlpha || WicPixelFormats.Info(bitmap.Format).IsIndexed;
                    source = WicFormatConverter.Convert(bitmap, alpha ? WicPixelFormats.Bgra32 : WicPixelFormats.FromEnum(PixelFormatEnum.Bgr24), null);
                    layout = alpha ? PixelLayout.Format32bppArgb : PixelLayout.Format24bppRgb;
                    break;
                }
            }

            var pixels = new PixelBuffer(source.Width, source.Height, layout)
            {
                DpiX = (float)dpiX,
                DpiY = (float)dpiY,
            };
            if (palette is not null)
            {
                pixels.Palette = palette;
            }

            int rowBytes = Math.Min(pixels.Stride, source.Stride);
            for (int y = 0; y < source.Height; y++)
            {
                source.Pixels.AsSpan(y * source.Stride, rowBytes).CopyTo(pixels.Row(y));
            }

            if (source != bitmap)
            {
                source.Release();
            }

            return pixels;
        }

        protected override void OnFinalRelease()
        {
            foreach (WicFrameEncode frame in _frames)
            {
                frame.Release();
            }

            _stream?.Release();
        }
    }

    /// <summary>A frame being encoded (WIC's <c>IWICBitmapFrameEncode</c>).</summary>
    internal sealed class WicFrameEncode : NativeObject
    {
        internal WicFrameEncode(WicEncoder encoder)
        {
            Encoder = encoder;
        }

        internal WicEncoder Encoder { get; }

        internal WicPropertyBag Options { get; } = new();

        internal int Width { get; set; }

        internal int Height { get; set; }

        internal double DpiX { get; set; } = 96;

        internal double DpiY { get; set; } = 96;

        /// <summary>Gets the pixels written (a copy, owned by the frame).</summary>
        internal WicBitmap Pixels { get; private set; }

        internal int WriteSource(WicBitmapSource source, System.Windows.Int32Rect rect)
        {
            if (rect.IsEmpty || rect.Width == 0 || rect.Height == 0)
            {
                rect = new System.Windows.Int32Rect(0, 0, source.Width, source.Height);
            }

            WicBitmap copy;
            if (rect.X == 0 && rect.Y == 0 && rect.Width == source.Width && rect.Height == source.Height)
            {
                copy = source.Realize();
                copy.AddRef();
            }
            else
            {
                var clipper = new WicClipper();
                int hr = clipper.Initialize(source, rect);
                if (hr < 0)
                {
                    clipper.Release();
                    return hr;
                }

                copy = clipper.Realize();
                copy.AddRef();
                clipper.Release();
            }

            Pixels?.Release();
            Pixels = copy;
            return HResult.Ok;
        }

        protected override void OnFinalRelease()
        {
            Pixels?.Release();
            Options.Release();
        }
    }

    /// <summary>Encoder options (COM's <c>IPropertyBag2</c>): names and values.</summary>
    internal sealed class WicPropertyBag : NativeObject
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

        internal void Set(string name, object value) => _values[name] = value;

        internal bool TryGetValue(string name, out object value) => _values.TryGetValue(name, out value);
    }
}
