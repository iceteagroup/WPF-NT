// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// The managed stand-in for WIC's <c>IWICBitmapSource</c>: what every <c>BitmapSource</c> wraps. Bitmaps, decoded
    /// frames, format converters, scalers and clippers derive from it.
    /// </summary>
    internal abstract class WicBitmapSource : NativeObject
    {
        internal abstract int Width { get; }

        internal abstract int Height { get; }

        internal abstract Guid PixelFormat { get; }

        internal abstract double DpiX { get; }

        internal abstract double DpiY { get; }

        /// <summary>Gets the palette of an indexed source, or null.</summary>
        internal virtual WicPalette Palette => null;

        internal PixelFormatEnum Format => WicPixelFormats.ToEnum(PixelFormat);

        /// <summary>Copies the pixels of a rectangle (WIC <c>CopyPixels</c> semantics); returns an HRESULT.</summary>
        internal abstract int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer);

        private WicBitmap _realized;

        /// <summary>
        /// Returns the pixels as an in-memory bitmap: the bitmap itself, or a copy cached by this source. The caller
        /// does not own a reference (it stays valid while this source is alive).
        /// </summary>
        internal virtual unsafe WicBitmap Realize()
        {
            if (_realized is not null)
            {
                return _realized;
            }

            var bitmap = new WicBitmap(Width, Height, PixelFormat, DpiX, DpiY);
            if (Palette is { } palette)
            {
                bitmap.SetPalette(palette);
            }

            fixed (byte* pixels = bitmap.Pixels)
            {
                int hr = CopyPixels(0, 0, Width, Height, (uint)bitmap.Stride, (uint)bitmap.Pixels.Length, (IntPtr)pixels);
                if (hr < 0)
                {
                    bitmap.Release();
                    System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
                }
            }

            return _realized = bitmap;
        }

        protected override void OnFinalRelease()
        {
            _realized?.Release();
        }
    }

    /// <summary>
    /// A source computed from another one on first use (format converter, scaler, clipper, flip-rotator): the result
    /// is an in-memory bitmap, so the work happens once (WIC computes per call; the results are the same).
    /// </summary>
    internal abstract class WicComputedSource : WicBitmapSource
    {
        private readonly object _lock = new();
        private WicBitmap _result;

        /// <summary>Gets the source (holds a reference).</summary>
        protected WicBitmapSource Source { get; private set; }

        internal override double DpiX => Source?.DpiX ?? 96;

        internal override double DpiY => Source?.DpiY ?? 96;

        protected void SetSource(WicBitmapSource source)
        {
            source.AddRef();
            Source?.Release();
            Source = source;
            lock (_lock)
            {
                _result?.Release();
                _result = null;
            }
        }

        /// <summary>Computes the result (called once).</summary>
        protected abstract WicBitmap Compute();

        internal override WicBitmap Realize()
        {
            lock (_lock)
            {
                if (_result is null)
                {
                    if (Source is null)
                    {
                        throw new InvalidOperationException("WPF NT: the bitmap source is not initialized.");
                    }

                    _result = Compute();
                }

                return _result;
            }
        }

        internal override int CopyPixels(int x, int y, int width, int height, uint stride, uint bufferSize, IntPtr buffer)
        {
            if (Source is null)
            {
                return unchecked((int)0x88982f0C); // WINCODEC_ERR_NOTINITIALIZED
            }

            return Realize().CopyPixels(x, y, width, height, stride, bufferSize, buffer);
        }

        protected override void OnFinalRelease()
        {
            Source?.Release();
            _result?.Release();
            base.OnFinalRelease();
        }
    }
}
