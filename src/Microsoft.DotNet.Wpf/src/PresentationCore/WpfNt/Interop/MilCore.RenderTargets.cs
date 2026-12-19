// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Imaging;
using MS.Internal.WpfNt.Composition;
using MS.Internal.WpfNt.Imaging;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's factory and the RenderTargetBitmap target.
    internal static partial class MilCore
    {
        internal static int MILCreateFactory(out IntPtr ppIFactory, uint SDKVersion)
        {
            ppIFactory = new MilFactory().Pointer;
            return HResult.Ok;
        }

        internal static int MILFactoryCreateBitmapRenderTarget(
            IntPtr THIS_PTR,
            uint width,
            uint height,
            PixelFormatEnum pixelFormatEnum,
            float dpiX,
            float dpiY,
            MILRTInitializationFlags dwFlags,
            out SafeMILHandle ppIRenderTargetBitmap)
        {
            if (pixelFormatEnum != PixelFormatEnum.Pbgra32 && pixelFormatEnum != PixelFormatEnum.Default)
            {
                ppIRenderTargetBitmap = null;
                return HResult.NotImplemented;
            }

            var target = new BitmapRenderTarget(checked((int)width), checked((int)height), dpiX, dpiY);
            ppIRenderTargetBitmap = ToSafeHandle(new SafeMILHandle(), target);
            return HResult.Ok;
        }

        /// <summary>A render target drawing into an existing bitmap (<c>RenderTargetBitmap</c>'s clones).</summary>
        internal static int MILFactoryCreateSWRenderTargetForBitmap(IntPtr THIS_PTR, BitmapSourceSafeMILHandle pIBitmap, out SafeMILHandle ppIRenderTargetBitmap)
        {
            ppIRenderTargetBitmap = null;
            if (NativeObject.FromPointer<WicBitmapSource>(pIBitmap.DangerousGetHandle()) is not { } source)
            {
                return HResult.InvalidArgument;
            }

            WicBitmap bitmap = source.Realize();
            if (bitmap.PixelFormat != WicPixelFormats.Pbgra32)
            {
                // milcore renders only into premultiplied BGRA bitmaps (RenderTargetBitmap's format).
                return HResult.NotImplemented;
            }

            ppIRenderTargetBitmap = ToSafeHandle(new SafeMILHandle(), new BitmapRenderTarget(bitmap));
            return HResult.Ok;
        }

        internal static int MILRenderTargetBitmapGetBitmap(SafeMILHandle THIS_PTR, out BitmapSourceSafeMILHandle ppIBitmap)
        {
            BitmapRenderTarget target = NativeObject.FromPointer<BitmapRenderTarget>(THIS_PTR.DangerousGetHandle());
            target.Bitmap.AddRef();
            ppIBitmap = ToSafeHandle(new BitmapSourceSafeMILHandle(), target.Bitmap);
            return HResult.Ok;
        }

        internal static int MILRenderTargetBitmapClear(SafeMILHandle THIS_PTR)
        {
            NativeObject.FromPointer<BitmapRenderTarget>(THIS_PTR.DangerousGetHandle()).Clear();
            return HResult.Ok;
        }

        /// <summary>milcore's <c>IMILFactory2</c>.</summary>
        private sealed class MilFactory : NativeObject
        {
        }
    }
}
