// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using MS.Internal.WpfNt.Imaging;
using MS.Internal.WpfNt.Interop;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// The render target behind <c>RenderTargetBitmap</c> (milcore's <c>IMILRenderTargetBitmap</c>): a bitmap that
    /// composition renders into and that PresentationCore reads back as a WIC bitmap.
    /// </summary>
    internal sealed class BitmapRenderTarget : NativeObject
    {
        internal BitmapRenderTarget(int width, int height, double dpiX, double dpiY)
        {
            Bitmap = new WicBitmap(width, height, WicPixelFormats.Pbgra32, 32, dpiX, dpiY);
            Surface = new RenderSurface(Bitmap.Pixels, width, height, Bitmap.Stride);
        }

        /// <summary>A target rendering into an existing premultiplied BGRA bitmap (the target takes a reference).</summary>
        internal BitmapRenderTarget(WicBitmap bitmap)
        {
            bitmap.AddRef();
            Bitmap = bitmap;
            Surface = new RenderSurface(bitmap.Pixels, bitmap.Width, bitmap.Height, bitmap.Stride);
        }

        internal WicBitmap Bitmap { get; }

        internal RenderSurface Surface { get; }

        internal void Clear() => Array.Clear(Bitmap.Pixels);

        protected override void OnFinalRelease() => Bitmap.Release();
    }
}
