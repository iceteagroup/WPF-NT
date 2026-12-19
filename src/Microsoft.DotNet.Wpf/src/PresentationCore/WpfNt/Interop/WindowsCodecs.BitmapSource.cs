// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using MS.Internal.WpfNt.Imaging;

namespace MS.Internal.WpfNt.Interop
{
    // WIC's IWICBitmapSource on the managed bitmap sources.
    internal static partial class WindowsCodecs
    {
        internal static int IWICBitmapSource_GetSize_Proxy(SafeMILHandle THIS_PTR, out uint puiWidth, out uint puiHeight)
        {
            WicBitmapSource source = SourceFrom(THIS_PTR);
            puiWidth = (uint)source.Width;
            puiHeight = (uint)source.Height;
            return HResult.Ok;
        }

        internal static int IWICBitmapSource_GetPixelFormat_Proxy(SafeMILHandle THIS_PTR, out Guid pPixelFormatEnum)
        {
            pPixelFormatEnum = SourceFrom(THIS_PTR).PixelFormat;
            return HResult.Ok;
        }

        internal static int IWICBitmapSource_GetResolution_Proxy(SafeMILHandle THIS_PTR, out double pDpiX, out double pDpiY)
        {
            WicBitmapSource source = SourceFrom(THIS_PTR);
            pDpiX = source.DpiX;
            pDpiY = source.DpiY;
            return HResult.Ok;
        }

        internal static int IWICBitmapSource_CopyPixels_Proxy(SafeMILHandle THIS_PTR, ref Int32Rect prc, uint cbStride, uint cbBufferSize, IntPtr pvPixels)
        {
            WicBitmapSource source = SourceFrom(THIS_PTR);
            Int32Rect rect = prc.IsEmpty ? new Int32Rect(0, 0, source.Width, source.Height) : prc;
            return source.CopyPixels(rect.X, rect.Y, rect.Width, rect.Height, cbStride, cbBufferSize, pvPixels);
        }

        internal static WicBitmapSource SourceFrom(SafeMILHandle handle) => NativeObject.FromPointer<WicBitmapSource>(handle.DangerousGetHandle());
    }
}
