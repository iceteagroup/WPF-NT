// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Engine.Pixels;
using System.Runtime.InteropServices;
using MS.Internal.WpfNt.Imaging;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// Premultiplied 0xAARRGGBB texels of an image the renderer samples (rows of <see cref="Width"/> texels), with a
    /// lazily built prefiltered (reduced) copy for high quality minification.
    /// </summary>
    internal sealed class ImageTexture
    {
        private readonly byte[] _bytes;
        private readonly uint[] _texels;
        private ImageTexture _prefiltered;
        private PixelBuffer _pixelBuffer;

        private ImageTexture(PixelBuffer pixels)
        {
            Width = pixels.Width;
            Height = pixels.Height;
            _pixelBuffer = pixels;
        }

        private ImageTexture(int width, int height, byte[] bytes, uint[] texels)
        {
            Width = width;
            Height = height;
            _bytes = bytes;
            _texels = texels;
        }

        internal int Width { get; }

        internal int Height { get; }

        internal bool IsOpaque { get; private init; }

        /// <summary>Gets the texels (a view of the bitmap's own pixels when it is premultiplied BGRA).</summary>
        internal ReadOnlySpan<uint> Texels => _texels ?? MemoryMarshal.Cast<byte, uint>(_bytes is null ? _pixelBuffer.Span : _bytes.AsSpan(0, Width * Height * 4));

        /// <summary>Creates the texture of a bitmap; premultiplied 32-bit bitmaps are used without a copy.</summary>
        internal static ImageTexture FromBitmap(WicBitmap bitmap)
        {
            if (bitmap.Format == PixelFormatEnum.Pbgra32 && bitmap.Stride == bitmap.Width * 4 && BitConverter.IsLittleEndian)
            {
                return new ImageTexture(bitmap.Width, bitmap.Height, bitmap.Pixels, null);
            }

            uint[] texels = ImageResampler.ReadPremultiplied(bitmap);
            bool opaque = !WicPixelFormats.Info(bitmap.PixelFormat).HasAlpha && !WicPixelFormats.Info(bitmap.PixelFormat).IsIndexed;
            return new ImageTexture(bitmap.Width, bitmap.Height, null, texels) { IsOpaque = opaque };
        }

        /// <summary>Creates a texture over premultiplied BGRA bytes (rows of <paramref name="width"/> texels, no padding).</summary>
        internal static ImageTexture FromPremultipliedBytes(byte[] bytes, int width, int height) => new(width, height, bytes, null);

        /// <summary>Creates a texture over the pixels of a surface, which may be on the GPU.</summary>
        internal static ImageTexture FromSurface(RenderSurface surface) => new(surface.Buffer);

        /// <summary>Creates a texture over premultiplied texels.</summary>
        internal static ImageTexture FromTexels(uint[] texels, int width, int height) => new(width, height, null, texels);

        /// <summary>
        /// Returns the image as SDM's pixel buffer, a copy made once: SDM's sampler reads its own buffers in place, and would
        /// copy any other memory for every draw (<see cref="Acceleration.Resample"/>).
        /// </summary>
        internal PixelBuffer GetPixelBuffer()
        {
            PixelBuffer buffer = System.Threading.Volatile.Read(ref _pixelBuffer);
            if (buffer is null)
            {
                buffer = new PixelBuffer(Width, Height, PixelLayout.Format32bppPArgb);
                Texels.CopyTo(MemoryMarshal.Cast<byte, uint>(buffer.Span));
                System.Threading.Volatile.Write(ref _pixelBuffer, buffer);
            }

            return buffer;
        }

        /// <summary>
        /// Returns the image reduced to <paramref name="width"/> x <paramref name="height"/> by area averaging (WIC's Fant
        /// scaler, which milcore prefilters with); the last size asked for is kept.
        /// </summary>
        internal ImageTexture Prefiltered(int width, int height)
        {
            ImageTexture cached = _prefiltered;
            if (cached is not null && cached.Width == width && cached.Height == height)
            {
                return cached;
            }

            uint[] texels = ImageResampler.Resize(Texels.ToArray(), Width, Height, width, height, area: true);
            cached = new ImageTexture(width, height, null, texels) { IsOpaque = IsOpaque };
            _prefiltered = cached;
            return cached;
        }
    }
}
