// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// An in-memory bitmap: the managed stand-in for WIC's <c>IWICBitmap</c> (and the <c>IWICBitmapSource</c> every
    /// <c>BitmapSource</c> wraps).
    /// </summary>
    internal sealed class WicBitmap : WicBitmapSource
    {
        private double _dpiX;
        private double _dpiY;
        private WicPalette _palette;
        private int _version;

        internal WicBitmap(int width, int height, Guid pixelFormat, int bitsPerPixel, double dpiX, double dpiY)
        {
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (bitsPerPixel <= 0)
            {
                throw new NotSupportedException("WPF NT: unknown pixel format.");
            }

            Width = width;
            Height = height;
            PixelFormat = pixelFormat;
            BitsPerPixel = bitsPerPixel;
            Stride = checked(((width * bitsPerPixel) + 31) / 32 * 4);
            // Pinned (allocated on the pinned object heap) so the renderer can wrap it and locks can hand out pointers.
            Pixels = GC.AllocateArray<byte>(checked(Stride * height), pinned: true);
            _dpiX = dpiX;
            _dpiY = dpiY;
        }

        internal WicBitmap(int width, int height, Guid pixelFormat, double dpiX = 96, double dpiY = 96)
            : this(width, height, pixelFormat, WicPixelFormats.Info(pixelFormat).BitsPerPixel, dpiX, dpiY)
        {
        }

        internal override int Width { get; }

        internal override int Height { get; }

        internal override Guid PixelFormat { get; }

        internal int BitsPerPixel { get; }

        internal int Stride { get; }

        internal byte[] Pixels { get; }

        internal override double DpiX => _dpiX;

        internal override double DpiY => _dpiY;

        internal override WicPalette Palette => _palette;

        /// <summary>Gets a number that changes whenever the pixels may have changed (renderer caches compare it).</summary>
        internal int Version => Volatile.Read(ref _version);

        internal void Invalidate() => Interlocked.Increment(ref _version);

        internal void SetResolution(double dpiX, double dpiY)
        {
            _dpiX = dpiX;
            _dpiY = dpiY;
        }

        internal void SetPalette(WicPalette palette)
        {
            var copy = new WicPalette();
            copy.InitializeFrom(palette);
            _palette?.Release();
            _palette = copy;
        }

        internal override WicBitmap Realize() => this;

        /// <summary>Returns a pointer to the first byte of a pixel row (the array is pinned).</summary>
        internal unsafe IntPtr RowPointer(int y) => (IntPtr)Unsafe.AsPointer(ref Pixels[y * Stride]);

        /// <summary>Copies a rectangle of rows into <paramref name="buffer"/> (WIC <c>CopyPixels</c> semantics).</summary>
        internal override unsafe int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer)
        {
            if (x < 0 || y < 0 || width < 0 || height < 0 || x + width > Width || y + height > Height)
            {
                return HResult.InvalidArgument;
            }

            if (width == 0 || height == 0)
            {
                return HResult.Ok;
            }

            long rowBits = (long)width * BitsPerPixel;
            int rowBytes = checked((int)((rowBits + 7) / 8));
            if (stride < rowBytes || ((long)stride * (height - 1)) + rowBytes > bufferSize)
            {
                return unchecked((int)0x88982f8C); // WINCODEC_ERR_INSUFFICIENTBUFFER
            }

            fixed (byte* pixels = Pixels)
            {
                WicPixelConverter.CopyBits((byte*)buffer, stride, 0, pixels + ((long)y * Stride), Stride, (long)x * BitsPerPixel, height, rowBits);
            }

            return HResult.Ok;
        }

        protected override void OnFinalRelease()
        {
            _palette?.Release();
            base.OnFinalRelease();
        }
    }

    /// <summary>A lock on a rectangle of a <see cref="WicBitmap"/> (WIC's <c>IWICBitmapLock</c>).</summary>
    internal sealed class WicBitmapLock : NativeObject
    {
        internal WicBitmapLock(WicBitmap bitmap, System.Windows.Int32Rect rect, bool write)
        {
            bitmap.AddRef();
            Bitmap = bitmap;
            Rect = rect;
            IsWrite = write;
        }

        internal WicBitmap Bitmap { get; }

        internal System.Windows.Int32Rect Rect { get; }

        internal bool IsWrite { get; }

        internal IntPtr DataPointer => Bitmap.RowPointer(Rect.Y) + (Rect.X * Bitmap.BitsPerPixel / 8);

        internal uint DataSize => (uint)(((Rect.Height - 1) * Bitmap.Stride) + (((Rect.Width * Bitmap.BitsPerPixel) + 7) / 8));

        protected override void OnFinalRelease()
        {
            if (IsWrite)
            {
                Bitmap.Invalidate();
            }

            Bitmap.Release();
        }
    }
}
