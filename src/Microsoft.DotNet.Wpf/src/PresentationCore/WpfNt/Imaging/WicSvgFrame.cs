// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using MS.Internal.WpfNt.Rendering;
using MS.Internal.WpfNt.Svg;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// The frame of an SVG image (docs/SVG.md): a vector-backed bitmap source. Its size is the document's intrinsic
    /// size at 96 dpi, and everything that reads pixels (<c>CopyPixels</c>, converters, encoders, <c>WriteableBitmap</c>)
    /// gets a raster of that size in <c>Bgra32</c>. The renderer instead asks for a texture of the size the image covers
    /// on the device (<see cref="GetTexture"/>), rendered from the document, so an SVG image stays sharp when it is
    /// drawn larger, on high-DPI screens or under a scale transform.
    /// </summary>
    /// <remarks>
    /// A tinted variant (<see cref="WithTint"/>) shares the document; every painted pixel takes the tint colour (SDM's
    /// <c>SvgImage.TintColor</c>, with the tint's alpha as an opacity).
    /// The frame never changes, so caching it (<c>CreateBitmapFromSource</c>) returns the frame itself.
    /// </remarks>
    internal sealed class WicSvgFrame : WicBitmapSource
    {
        /// <summary>The textures kept per frame (the sizes the image was last drawn at).</summary>
        private const int TextureCacheSize = 4;

        /// <summary>The pixels the cached textures of a frame may hold together (16 megapixels, 64 MB).</summary>
        private const long TextureCachePixels = 1L << 24;

        /// <summary>The tinted variants kept per document.</summary>
        private const int TintCacheSize = 8;

        /// <summary>The largest texture side the renderer gets; larger draws are sampled up from it.</summary>
        private const int MaxTextureSide = 8192;

        private readonly SvgRaster _svg;
        private readonly WicSvgFrame _root;
        private readonly object _lock = new();
        private readonly List<(int Width, int Height, ImageTexture Texture)> _textures = new();
        private List<WicSvgFrame> _tinted;
        private WicBitmap _intrinsic;

        internal WicSvgFrame(SvgRaster svg)
            : this(svg, 0, null)
        {
        }

        private WicSvgFrame(SvgRaster svg, uint tint, WicSvgFrame root)
        {
            _svg = svg;
            Tint = tint;
            _root = root ?? this;
        }

        /// <summary>Gets the tint (0xAARRGGBB), or 0.</summary>
        internal uint Tint { get; }

        internal override int Width => _svg.Width;

        internal override int Height => _svg.Height;

        internal override Guid PixelFormat => WicPixelFormats.Bgra32;

        internal override double DpiX => 96;

        internal override double DpiY => 96;

        /// <summary>Returns the intrinsic-size raster (rendered once).</summary>
        internal override WicBitmap Realize()
        {
            lock (_lock)
            {
                return _intrinsic ??= RenderBitmap(Width, Height, 96, 96);
            }
        }

        internal override int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer) =>
            Realize().CopyPixels(x, y, width, height, stride, bufferSize, buffer);

        /// <summary>Renders the document to a new <c>Bgra32</c> bitmap of the given size (DecodePixelWidth, scalers).</summary>
        internal WicBitmap RenderBitmap(int width, int height, double dpiX, double dpiY)
        {
            byte[] pixels = _svg.Render(width, height, premultiplied: false, Tint);
            var bitmap = new WicBitmap(width, height, WicPixelFormats.Bgra32, dpiX, dpiY);
            int rowBytes = width * 4;
            for (int y = 0; y < height; y++)
            {
                pixels.AsSpan(y * rowBytes, rowBytes).CopyTo(bitmap.Pixels.AsSpan(y * bitmap.Stride, rowBytes));
            }

            return bitmap;
        }

        /// <summary>
        /// Returns a texture rendered from the document for a draw that covers <paramref name="deviceWidth"/> x
        /// <paramref name="deviceHeight"/> device pixels (rounded up; at most <see cref="MaxTextureSide"/> per side).
        /// The last few sizes are cached.
        /// </summary>
        internal ImageTexture GetTexture(double deviceWidth, double deviceHeight)
        {
            int width = TextureSide(deviceWidth), height = TextureSide(deviceHeight);
            double scale = Math.Min(1, Math.Sqrt((double)SvgRaster.MaxPixels / ((double)width * height)));
            if (scale < 1)
            {
                width = Math.Max(1, (int)(width * scale));
                height = Math.Max(1, (int)(height * scale));
            }

            lock (_lock)
            {
                for (int i = 0; i < _textures.Count; i++)
                {
                    if (_textures[i].Width == width && _textures[i].Height == height)
                    {
                        var hit = _textures[i];
                        _textures.RemoveAt(i);
                        _textures.Insert(0, hit);
                        return hit.Texture;
                    }
                }
            }

            ImageTexture texture = ImageTexture.FromPremultipliedBytes(_svg.Render(width, height, premultiplied: true, Tint), width, height);
            lock (_lock)
            {
                _textures.Insert(0, (width, height, texture));
                long pixels = 0;
                for (int i = 0; i < _textures.Count; i++)
                {
                    pixels += (long)_textures[i].Width * _textures[i].Height;

                    // The newest texture is always kept; older ones beyond the count or the pixel budget are dropped.
                    if (i > 0 && (i >= TextureCacheSize || pixels > TextureCachePixels))
                    {
                        _textures.RemoveRange(i, _textures.Count - i);
                        break;
                    }
                }
            }

            return texture;
        }

        /// <summary>Returns the variant of this image tinted with a colour (0xAARRGGBB; 0 for none), with a new reference.</summary>
        internal WicSvgFrame WithTint(uint tint)
        {
            WicSvgFrame root = _root;
            if (tint == 0)
            {
                root.AddRef();
                return root;
            }

            lock (root._lock)
            {
                root._tinted ??= new List<WicSvgFrame>();
                foreach (WicSvgFrame frame in root._tinted)
                {
                    if (frame.Tint == tint)
                    {
                        frame.AddRef();
                        return frame;
                    }
                }

                var tinted = new WicSvgFrame(_svg, tint, root);
                root._tinted.Insert(0, tinted);
                if (root._tinted.Count > TintCacheSize)
                {
                    root._tinted[^1].Release();
                    root._tinted.RemoveAt(root._tinted.Count - 1);
                }

                tinted.AddRef();
                return tinted;
            }
        }

        private static int TextureSide(double device)
        {
            if (!(device > 0) || double.IsNaN(device))
            {
                return 1;
            }

            // Within a hundredth of a pixel of a whole number is that number (no extra row for rounding noise).
            return (int)Math.Clamp(Math.Ceiling(device - 0.01), 1, MaxTextureSide);
        }

        protected override void OnFinalRelease()
        {
            _intrinsic?.Release();
            if (_tinted is not null)
            {
                foreach (WicSvgFrame frame in _tinted)
                {
                    frame.Release();
                }
            }

            base.OnFinalRelease();
        }
    }
}
