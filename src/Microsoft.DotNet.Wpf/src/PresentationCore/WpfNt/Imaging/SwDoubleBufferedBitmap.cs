// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// The bitmap behind <c>WriteableBitmap</c> (milcore's <c>CSwDoubleBufferedBitmap</c>): the UI thread writes the
    /// back buffer; on commit the composition thread copies its dirty rectangles to the front buffer it renders.
    /// </summary>
    internal sealed class SwDoubleBufferedBitmap : NativeObject
    {
        private readonly object _lock = new();
        private readonly List<Int32Rect> _dirtyRects = new();

        internal SwDoubleBufferedBitmap(int width, int height, double dpiX, double dpiY, Guid format, WicPalette palette)
        {
            BackBuffer = new WicBitmap(width, height, format, dpiX, dpiY);
            FrontBuffer = new WicBitmap(width, height, format, dpiX, dpiY);
            if (palette is not null)
            {
                BackBuffer.SetPalette(palette);
                FrontBuffer.SetPalette(palette);
            }
        }

        internal WicBitmap BackBuffer { get; }

        internal WicBitmap FrontBuffer { get; }

        internal void AddDirtyRect(Int32Rect rect)
        {
            int x0 = Math.Max(0, rect.X), y0 = Math.Max(0, rect.Y);
            int x1 = Math.Min(BackBuffer.Width, rect.X + rect.Width), y1 = Math.Min(BackBuffer.Height, rect.Y + rect.Height);
            if (x1 <= x0 || y1 <= y0)
            {
                return;
            }

            rect = new Int32Rect(x0, y0, x1 - x0, y1 - y0);

            lock (_lock)
            {
                _dirtyRects.Add(rect);
            }
        }

        /// <summary>Copies the dirty rectangles of the back buffer to the front buffer (composition thread).</summary>
        internal unsafe void CopyForward()
        {
            Int32Rect[] rects;
            lock (_lock)
            {
                rects = _dirtyRects.ToArray();
                _dirtyRects.Clear();
            }

            if (rects.Length == 0)
            {
                return;
            }

            int bpp = BackBuffer.BitsPerPixel;
            fixed (byte* back = BackBuffer.Pixels)
            fixed (byte* front = FrontBuffer.Pixels)
            {
                foreach (Int32Rect rect in rects)
                {
                    long offset = (long)rect.Y * BackBuffer.Stride;
                    WicPixelConverter.CopyBits(front + offset, FrontBuffer.Stride, (long)rect.X * bpp, back + offset, BackBuffer.Stride, (long)rect.X * bpp, rect.Height, (long)rect.Width * bpp);
                }
            }

            FrontBuffer.Invalidate();
        }

        protected override void OnFinalRelease()
        {
            BackBuffer.Release();
            FrontBuffer.Release();
        }
    }
}
