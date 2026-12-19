// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE0060 // unused parameters of the native signatures

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;
using MS.Internal.WpfNt.Imaging;

namespace MS.Internal.WpfNt.Interop
{
    // WIC's imaging factory, streams, codecs, palettes and bitmap transforms on the managed imaging objects
    // (src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Imaging).
    internal static unsafe partial class WindowsCodecs
    {
        private const int WincodecErrWrongState = unchecked((int)0x88982f04);
        private const int WincodecErrNotInitialized = unchecked((int)0x88982f0C);
        private const int WincodecErrCodecNoThumbnail = unchecked((int)0x88982f44);
        private const int WincodecErrPaletteUnavailable = unchecked((int)0x88982f45);
        private const int WincodecErrComponentNotFound = unchecked((int)0x88982f50);
        private const int WincodecErrUnsupportedOperation = unchecked((int)0x88982f81);
        private const int WincodecErrInsufficientBuffer = unchecked((int)0x88982f8C);

        private static T Get<T>(SafeMILHandle handle) where T : class => NativeObject.FromPointer<T>(handle.DangerousGetHandle());

        private static T Get<T>(IntPtr pointer) where T : class => NativeObject.FromPointer<T>(pointer);

        /// <summary>Hands out a new reference to <paramref name="obj"/> as a pointer.</summary>
        private static IntPtr AddRefPointer(NativeObject obj)
        {
            obj.AddRef();
            return obj.Pointer;
        }

        /// <summary>WIC's string getters: the length (with the terminator) is returned; the text is copied if it fits.</summary>
        private static int CopyString(string value, uint capacity, StringBuilder buffer, out uint actual)
        {
            actual = (uint)value.Length + 1;
            if (buffer is null || capacity == 0)
            {
                return HResult.Ok;
            }

            buffer.Clear();
            buffer.Append(value, 0, (int)Math.Min(value.Length, capacity - 1));
            return capacity < actual ? WincodecErrInsufficientBuffer : HResult.Ok;
        }

        // ---------------------------------------------------------------- factory

        internal static int WICCreateImagingFactory_Proxy(uint SDKVersion, out IntPtr ppICodecFactory)
        {
            ppICodecFactory = new WicImagingFactory().Pointer;
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateStream_Proxy(IntPtr pICodecFactory, out IntPtr ppIStream)
        {
            ppIStream = new WicStream().Pointer;
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateDecoderFromStream_Proxy(IntPtr pICodecFactory, IntPtr pIStream, ref Guid guidVendor, uint metadataFlags, out IntPtr ppIDecode)
        {
            ppIDecode = IntPtr.Zero;
            WicStream stream = Get<WicStream>(pIStream);
            if (stream.Stream is null)
            {
                return WincodecErrNotInitialized;
            }

            int hr = WicDecoder.Create(stream.ReadToEnd(), out WicDecoder decoder);
            if (hr >= 0)
            {
                ppIDecode = decoder.Pointer;
            }

            return hr;
        }

        internal static int IWICImagingFactory_CreateDecoderFromFileHandle_Proxy(IntPtr pICodecFactory, SafeFileHandle hFileHandle, ref Guid guidVendor, uint metadataFlags, out IntPtr ppIDecode)
        {
            ppIDecode = IntPtr.Zero;
            byte[] data;
            try
            {
                long length = RandomAccess.GetLength(hFileHandle);
                data = new byte[checked((int)length)];
                int read = 0;
                while (read < data.Length)
                {
                    int n = RandomAccess.Read(hFileHandle, data.AsSpan(read), read);
                    if (n <= 0)
                    {
                        break;
                    }

                    read += n;
                }
            }
            catch (IOException e)
            {
                return e.HResult < 0 ? e.HResult : HResult.Fail;
            }

            int hr = WicDecoder.Create(data, out WicDecoder decoder);
            if (hr >= 0)
            {
                ppIDecode = decoder.Pointer;
            }

            return hr;
        }

        internal static int IWICImagingFactory_CreateComponentInfo_Proxy(IntPtr pICodecFactory, ref Guid clsidComponent, out IntPtr ppIComponentInfo)
        {
            PixelFormatEnum format = WicPixelFormats.ToEnum(clsidComponent);
            if (format == PixelFormatEnum.Default)
            {
                ppIComponentInfo = IntPtr.Zero;
                return WincodecErrComponentNotFound;
            }

            ppIComponentInfo = new WicPixelFormatInfo(clsidComponent).Pointer;
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreatePalette_Proxy(IntPtr pICodecFactory, out SafeMILHandle ppIPalette)
        {
            var palette = new WicPalette();
            ppIPalette = MilCore.ToSafeHandle(new SafeMILHandle(), palette);
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateFormatConverter_Proxy(IntPtr pICodecFactory, out BitmapSourceSafeMILHandle ppFormatConverter)
        {
            ppFormatConverter = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), new WicFormatConverter());
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmapScaler_Proxy(IntPtr pICodecFactory, out BitmapSourceSafeMILHandle ppBitmapScaler)
        {
            ppBitmapScaler = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), new WicScaler());
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmapClipper_Proxy(IntPtr pICodecFactory, out BitmapSourceSafeMILHandle ppBitmapClipper)
        {
            ppBitmapClipper = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), new WicClipper());
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmapFlipRotator_Proxy(IntPtr pICodecFactory, out BitmapSourceSafeMILHandle ppBitmapFlipRotator)
        {
            ppBitmapFlipRotator = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), new WicFlipRotator());
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateEncoder_Proxy(IntPtr pICodecFactory, ref Guid guidContainerFormat, ref Guid guidVendor, out SafeMILHandle ppICodec)
        {
            WicContainer? container = WicCodecInfo.FromContainerFormat(guidContainerFormat);
            if (container is null or WicContainer.Ico or WicContainer.Svg)
            {
                ppICodec = new SafeMILHandle();
                return WincodecErrComponentNotFound;
            }

            ppICodec = MilCore.ToSafeHandle(new SafeMILHandle(), new WicEncoder(container.Value));
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmapFromSource_Proxy(IntPtr THIS_PTR, SafeMILHandle pIBitmapSource, WICBitmapCreateCacheOptions options, out BitmapSourceSafeMILHandle ppIBitmap)
        {
            WicBitmapSource source = Get<WicBitmapSource>(pIBitmapSource);
            if (source is WicSvgFrame)
            {
                // An SVG frame never changes and stays vector-backed (the renderer draws it at device resolution).
                source.AddRef();
                ppIBitmap = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), source);
                return HResult.Ok;
            }

            WicBitmap realized = source.Realize();
            WicBitmap result;
            if (source is WicBitmap)
            {
                // A bitmap can change (locks): copy it, as WIC does.
                result = WicFormatConverter.Convert(realized, realized.PixelFormat, realized.Palette);
            }
            else
            {
                // Decoded frames and transform results do not change: share them.
                realized.AddRef();
                result = realized;
            }

            ppIBitmap = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), result);
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmapFromMemory_Proxy(IntPtr THIS_PTR, uint width, uint height, ref Guid pixelFormatGuid, uint stride, uint cbBufferSize, IntPtr pvPixels, out BitmapSourceSafeMILHandle ppIBitmap)
        {
            ppIBitmap = new BitmapSourceSafeMILHandle();
            PixelFormatInfo info = WicPixelFormats.Info(pixelFormatGuid);
            if (info.BitsPerPixel == 0)
            {
                return unchecked((int)0x88982f80); // WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT
            }

            var bitmap = new WicBitmap(checked((int)width), checked((int)height), pixelFormatGuid);
            long rowBits = (long)width * info.BitsPerPixel;
            if (((long)stride * (height - 1)) + ((rowBits + 7) / 8) > cbBufferSize || stride < (rowBits + 7) / 8)
            {
                bitmap.Release();
                return HResult.InvalidArgument;
            }

            fixed (byte* pixels = bitmap.Pixels)
            {
                WicPixelConverter.CopyBits(pixels, bitmap.Stride, 0, (byte*)pvPixels, stride, 0, (int)height, rowBits);
            }

            ppIBitmap = MilCore.ToSafeHandle(ppIBitmap, bitmap);
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateBitmap_Proxy(IntPtr THIS_PTR, uint width, uint height, ref Guid pixelFormatGuid, WICBitmapCreateCacheOptions options, out BitmapSourceSafeMILHandle ppIBitmap)
        {
            if (WicPixelFormats.Info(pixelFormatGuid).BitsPerPixel == 0)
            {
                ppIBitmap = new BitmapSourceSafeMILHandle();
                return unchecked((int)0x88982f80);
            }

            ppIBitmap = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), new WicBitmap(checked((int)width), checked((int)height), pixelFormatGuid));
            return HResult.Ok;
        }

        internal static int IWICImagingFactory_CreateFastMetadataEncoderFromDecoder_Proxy(IntPtr THIS_PTR, SafeMILHandle pIDecoder, out SafeMILHandle ppIFME)
        {
            ppIFME = new SafeMILHandle();
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICImagingFactory_CreateFastMetadataEncoderFromFrameDecode_Proxy(IntPtr THIS_PTR, BitmapSourceSafeMILHandle pIFrameDecode, out SafeMILHandle ppIBitmap)
        {
            ppIBitmap = new SafeMILHandle();
            return WincodecErrUnsupportedOperation;
        }

        // ---------------------------------------------------------------- streams

        internal static int IWICStream_InitializeFromIStream_Proxy(IntPtr pIWICStream, IntPtr pIStream)
        {
            Get<WicStream>(pIWICStream).InitializeFromStream(Get<WicStream>(pIStream));
            return HResult.Ok;
        }

        internal static int IWICStream_InitializeFromMemory_Proxy(IntPtr pIWICStream, IntPtr pbBuffer, uint cbSize)
        {
            Get<WicStream>(pIWICStream).InitializeFromMemory(pbBuffer, cbSize);
            return HResult.Ok;
        }

        // ---------------------------------------------------------------- decoders

        internal static int IWICBitmapDecoder_GetDecoderInfo_Proxy(SafeMILHandle THIS_PTR, out SafeMILHandle ppIDecoderInfo)
        {
            ppIDecoderInfo = MilCore.ToSafeHandle(new SafeMILHandle(), WicCodecInfo.Create(Get<WicDecoder>(THIS_PTR).Container, encoder: false));
            return HResult.Ok;
        }

        internal static int IWICBitmapDecoder_CopyPalette_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIPalette) => WincodecErrPaletteUnavailable;

        internal static int IWICBitmapDecoder_GetPreview_Proxy(SafeMILHandle THIS_PTR, out IntPtr ppIBitmapSource)
        {
            ppIBitmapSource = IntPtr.Zero;
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICBitmapDecoder_GetColorContexts_Proxy(SafeMILHandle THIS_PTR, uint count, IntPtr[] ppIColorContext, out uint pActualCount)
        {
            pActualCount = 0;
            return HResult.Ok;
        }

        internal static int IWICBitmapDecoder_GetThumbnail_Proxy(SafeMILHandle THIS_PTR, out IntPtr ppIThumbnail)
        {
            ppIThumbnail = IntPtr.Zero;
            return WincodecErrCodecNoThumbnail;
        }

        internal static int IWICBitmapDecoder_GetMetadataQueryReader_Proxy(SafeMILHandle THIS_PTR, out IntPtr ppIQueryReader)
        {
            ppIQueryReader = IntPtr.Zero;
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICBitmapDecoder_GetFrameCount_Proxy(SafeMILHandle THIS_PTR, out uint pFrameCount)
        {
            pFrameCount = (uint)Get<WicDecoder>(THIS_PTR).Frames.Count;
            return HResult.Ok;
        }

        internal static int IWICBitmapDecoder_GetFrame_Proxy(SafeMILHandle THIS_PTR, uint index, out IntPtr ppIFrameDecode)
        {
            WicDecoder decoder = Get<WicDecoder>(THIS_PTR);
            if (index >= decoder.Frames.Count)
            {
                ppIFrameDecode = IntPtr.Zero;
                return HResult.InvalidArgument;
            }

            ppIFrameDecode = AddRefPointer(decoder.Frames[(int)index]);
            return HResult.Ok;
        }

        internal static int IWICBitmapFrameDecode_GetThumbnail_Proxy(SafeMILHandle THIS_PTR, out IntPtr ppIThumbnail)
        {
            ppIThumbnail = IntPtr.Zero;
            return WincodecErrCodecNoThumbnail;
        }

        internal static int IWICBitmapFrameDecode_GetMetadataQueryReader_Proxy(SafeMILHandle THIS_PTR, out IntPtr ppIQueryReader)
        {
            ppIQueryReader = IntPtr.Zero;
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICBitmapFrameDecode_GetColorContexts_Proxy(SafeMILHandle THIS_PTR, uint count, IntPtr[] ppIColorContext, out uint pActualCount)
        {
            pActualCount = 0;
            return HResult.Ok;
        }

        // ---------------------------------------------------------------- component info

        internal static int IWICComponentInfo_GetCLSID_Proxy(SafeMILHandle THIS_PTR, out Guid pclsid)
        {
            pclsid = NativeObject.FromPointer(THIS_PTR.DangerousGetHandle()) switch
            {
                WicCodecInfo codec => codec.Clsid,
                WicPixelFormatInfo format => format.Format,
                _ => Guid.Empty,
            };
            return HResult.Ok;
        }

        internal static int IWICComponentInfo_GetAuthor_Proxy(SafeMILHandle THIS_PTR, uint cchAuthor, StringBuilder wzAuthor, out uint pcchActual) =>
            CopyString("WPF NT", cchAuthor, wzAuthor, out pcchActual);

        internal static int IWICComponentInfo_GetVersion_Proxy(SafeMILHandle THIS_PTR, uint cchVersion, StringBuilder wzVersion, out uint pcchActual) =>
            CopyString("1.0.0.0", cchVersion, wzVersion, out pcchActual);

        internal static int IWICComponentInfo_GetSpecVersion_Proxy(SafeMILHandle THIS_PTR, uint cchSpecVersion, StringBuilder wzSpecVersion, out uint pcchActual) =>
            CopyString("1.0.0.0", cchSpecVersion, wzSpecVersion, out pcchActual);

        internal static int IWICComponentInfo_GetFriendlyName_Proxy(SafeMILHandle THIS_PTR, uint cchFriendlyName, StringBuilder wzFriendlyName, out uint pcchActual) =>
            CopyString(NativeObject.FromPointer(THIS_PTR.DangerousGetHandle()) is WicCodecInfo codec ? codec.FriendlyName : "WPF NT pixel format", cchFriendlyName, wzFriendlyName, out pcchActual);

        internal static int IWICBitmapCodecInfo_GetContainerFormat_Proxy(SafeMILHandle THIS_PTR, out Guid pguidContainerFormat)
        {
            pguidContainerFormat = Get<WicCodecInfo>(THIS_PTR).ContainerFormat;
            return HResult.Ok;
        }

        internal static int IWICBitmapCodecInfo_GetDeviceManufacturer_Proxy(SafeMILHandle THIS_PTR, uint cchDeviceManufacturer, StringBuilder wzDeviceManufacturer, out uint pcchActual) =>
            CopyString(string.Empty, cchDeviceManufacturer, wzDeviceManufacturer, out pcchActual);

        internal static int IWICBitmapCodecInfo_GetDeviceModels_Proxy(SafeMILHandle THIS_PTR, uint cchDeviceModels, StringBuilder wzDeviceModels, out uint pcchActual) =>
            CopyString(string.Empty, cchDeviceModels, wzDeviceModels, out pcchActual);

        internal static int IWICBitmapCodecInfo_GetMimeTypes_Proxy(SafeMILHandle THIS_PTR, uint cchMimeTypes, StringBuilder wzMimeTypes, out uint pcchActual) =>
            CopyString(Get<WicCodecInfo>(THIS_PTR).MimeTypes, cchMimeTypes, wzMimeTypes, out pcchActual);

        internal static int IWICBitmapCodecInfo_GetFileExtensions_Proxy(SafeMILHandle THIS_PTR, uint cchFileExtensions, StringBuilder wzFileExtensions, out uint pcchActual) =>
            CopyString(Get<WicCodecInfo>(THIS_PTR).FileExtensions, cchFileExtensions, wzFileExtensions, out pcchActual);

        internal static int IWICBitmapCodecInfo_DoesSupportAnimation_Proxy(SafeMILHandle THIS_PTR, out bool pfSupportAnimation)
        {
            pfSupportAnimation = Get<WicCodecInfo>(THIS_PTR).SupportsAnimation;
            return HResult.Ok;
        }

        internal static int IWICBitmapCodecInfo_DoesSupportLossless_Proxy(SafeMILHandle THIS_PTR, out bool pfSupportLossless)
        {
            pfSupportLossless = Get<WicCodecInfo>(THIS_PTR).SupportsLossless;
            return HResult.Ok;
        }

        internal static int IWICBitmapCodecInfo_DoesSupportMultiframe_Proxy(SafeMILHandle THIS_PTR, out bool pfSupportMultiframe)
        {
            pfSupportMultiframe = Get<WicCodecInfo>(THIS_PTR).SupportsMultiframe;
            return HResult.Ok;
        }

        internal static int IWICPixelFormatInfo_GetBitsPerPixel_Proxy(IntPtr pIPixelFormatInfo, out uint uiBitsPerPixel)
        {
            uiBitsPerPixel = (uint)Get<WicPixelFormatInfo>(pIPixelFormatInfo).Info.BitsPerPixel;
            return HResult.Ok;
        }

        internal static int IWICPixelFormatInfo_GetChannelCount_Proxy(IntPtr pIPixelFormatInfo, out uint uiChannelCount)
        {
            uiChannelCount = (uint)Get<WicPixelFormatInfo>(pIPixelFormatInfo).Info.Channels.Length;
            return HResult.Ok;
        }

        internal static int IWICPixelFormatInfo_GetChannelMask_Proxy(IntPtr pIPixelFormatInfo, uint uiChannelIndex, uint cbMaskBuffer, byte* pbMaskBuffer, out uint cbActual)
        {
            PixelFormatInfo info = Get<WicPixelFormatInfo>(pIPixelFormatInfo).Info;
            if (uiChannelIndex >= info.Channels.Length)
            {
                cbActual = 0;
                return HResult.InvalidArgument;
            }

            byte[] mask = WicPixelFormats.ChannelMask(info, (int)uiChannelIndex);
            cbActual = (uint)mask.Length;
            if (pbMaskBuffer != null)
            {
                if (cbMaskBuffer < mask.Length)
                {
                    return WincodecErrInsufficientBuffer;
                }

                mask.AsSpan().CopyTo(new Span<byte>(pbMaskBuffer, mask.Length));
            }

            return HResult.Ok;
        }

        // ---------------------------------------------------------------- bitmap sources, bitmaps and locks

        internal static int IWICBitmapSource_CopyPalette_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIPalette)
        {
            WicPalette palette = Get<WicBitmapSource>(THIS_PTR).Palette;
            if (palette is null)
            {
                return WincodecErrPaletteUnavailable;
            }

            Get<WicPalette>(pIPalette).InitializeFrom(palette);
            return HResult.Ok;
        }

        internal static int IWICBitmap_Lock_Proxy(SafeMILHandle THIS_PTR, ref Int32Rect prcLock, LockFlags flags, out SafeMILHandle ppILock)
        {
            WicBitmap bitmap = Get<WicBitmap>(THIS_PTR);
            Int32Rect rect = prcLock.IsEmpty ? new Int32Rect(0, 0, bitmap.Width, bitmap.Height) : prcLock;
            if (rect.X < 0 || rect.Y < 0 || rect.Width <= 0 || rect.Height <= 0 || rect.X + rect.Width > bitmap.Width || rect.Y + rect.Height > bitmap.Height
                || (rect.X * bitmap.BitsPerPixel) % 8 != 0)
            {
                ppILock = new SafeMILHandle();
                return HResult.InvalidArgument;
            }

            ppILock = MilCore.ToSafeHandle(new SafeMILHandle(), new WicBitmapLock(bitmap, rect, (flags & LockFlags.MIL_LOCK_WRITE) != 0));
            return HResult.Ok;
        }

        internal static int IWICBitmap_SetResolution_Proxy(SafeMILHandle THIS_PTR, double dpiX, double dpiY)
        {
            Get<WicBitmap>(THIS_PTR).SetResolution(dpiX, dpiY);
            return HResult.Ok;
        }

        internal static int IWICBitmap_SetPalette_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIPalette)
        {
            Get<WicBitmap>(THIS_PTR).SetPalette(Get<WicPalette>(pIPalette));
            return HResult.Ok;
        }

        internal static int IWICBitmapLock_GetStride_Proxy(SafeMILHandle pILock, ref uint pcbStride)
        {
            pcbStride = (uint)Get<WicBitmapLock>(pILock).Bitmap.Stride;
            return HResult.Ok;
        }

        internal static int IWICBitmapLock_GetDataPointer_STA_Proxy(SafeMILHandle pILock, ref uint pcbBufferSize, ref IntPtr ppbData)
        {
            WicBitmapLock bitmapLock = Get<WicBitmapLock>(pILock);
            pcbBufferSize = bitmapLock.DataSize;
            ppbData = bitmapLock.DataPointer;
            return HResult.Ok;
        }

        // ---------------------------------------------------------------- transforms

        internal static int IWICBitmapClipper_Initialize_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle source, ref Int32Rect prc) =>
            Get<WicClipper>(THIS_PTR).Initialize(Get<WicBitmapSource>(source), prc);

        internal static int IWICBitmapFlipRotator_Initialize_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle source, WICBitmapTransformOptions options) =>
            Get<WicFlipRotator>(THIS_PTR).Initialize(Get<WicBitmapSource>(source), options);

        internal static int IWICBitmapScaler_Initialize_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle source, uint width, uint height, WICInterpolationMode mode) =>
            Get<WicScaler>(THIS_PTR).Initialize(Get<WicBitmapSource>(source), checked((int)width), checked((int)height), mode);

        internal static int IWICFormatConverter_Initialize_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle source, ref Guid dstFormat, DitherType dither, SafeMILHandle bitmapPalette, double alphaThreshold, WICPaletteType paletteTranslate)
        {
            WicPalette palette = bitmapPalette is null || bitmapPalette.IsInvalid ? null : Get<WicPalette>(bitmapPalette);
            return Get<WicFormatConverter>(THIS_PTR).Initialize(Get<WicBitmapSource>(source), dstFormat, palette, paletteTranslate);
        }

        internal static int WICConvertBitmapSource(ref Guid dstPixelFormatGuid, SafeMILHandle pISrc, out BitmapSourceSafeMILHandle ppIDst)
        {
            var converter = new WicFormatConverter();
            int hr = converter.Initialize(Get<WicBitmapSource>(pISrc), dstPixelFormatGuid, null, WICPaletteType.WICPaletteTypeOptimal);
            if (hr < 0)
            {
                converter.Release();
                ppIDst = new BitmapSourceSafeMILHandle();
                return hr;
            }

            ppIDst = MilCore.ToSafeHandle(new BitmapSourceSafeMILHandle(), converter);
            return HResult.Ok;
        }

        // ---------------------------------------------------------------- palettes

        internal static int IWICPalette_InitializePredefined_Proxy(SafeMILHandle THIS_PTR, WICPaletteType ePaletteType, bool fAddTransparentColor) =>
            Get<WicPalette>(THIS_PTR).InitializePredefined(ePaletteType, fAddTransparentColor);

        internal static int IWICPalette_InitializeCustom_Proxy(SafeMILHandle THIS_PTR, IntPtr pColors, int colorCount)
        {
            if (colorCount < 0 || colorCount > 256 || (colorCount > 0 && pColors == IntPtr.Zero))
            {
                return HResult.InvalidArgument;
            }

            Get<WicPalette>(THIS_PTR).InitializeCustom(new ReadOnlySpan<uint>((void*)pColors, colorCount));
            return HResult.Ok;
        }

        internal static int IWICPalette_InitializeFromBitmap_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pISurface, int colorCount, bool fAddTransparentColor)
        {
            WicBitmap pixels = WicFormatConverter.Convert(Get<WicBitmapSource>(pISurface).Realize(), Imaging.WicPixelFormats.Bgra32, null);
            Get<WicPalette>(THIS_PTR).InitializeFromPixels(MemoryMarshal.Cast<byte, uint>(pixels.Pixels.AsSpan()), colorCount, fAddTransparentColor);
            pixels.Release();
            return HResult.Ok;
        }

        internal static int IWICPalette_InitializeFromPalette_Proxy(IntPtr THIS_PTR, SafeMILHandle pIWICPalette)
        {
            Get<WicPalette>(THIS_PTR).InitializeFrom(Get<WicPalette>(pIWICPalette));
            return HResult.Ok;
        }

        internal static int IWICPalette_GetType_Proxy(SafeMILHandle THIS_PTR, out WICPaletteType pePaletteType)
        {
            pePaletteType = Get<WicPalette>(THIS_PTR).Type;
            return HResult.Ok;
        }

        internal static int IWICPalette_GetColorCount_Proxy(SafeMILHandle THIS_PTR, out int pColorCount)
        {
            pColorCount = Get<WicPalette>(THIS_PTR).Colors.Length;
            return HResult.Ok;
        }

        internal static int IWICPalette_GetColors_Proxy(SafeMILHandle THIS_PTR, int colorCount, IntPtr pColors, out int pcActualCount)
        {
            uint[] colors = Get<WicPalette>(THIS_PTR).Colors;
            pcActualCount = Math.Min(colorCount, colors.Length);
            colors.AsSpan(0, pcActualCount).CopyTo(new Span<uint>((void*)pColors, pcActualCount));
            return HResult.Ok;
        }

        internal static int IWICPalette_HasAlpha_Proxy(SafeMILHandle THIS_PTR, out bool pfHasAlpha)
        {
            pfHasAlpha = Get<WicPalette>(THIS_PTR).HasAlpha;
            return HResult.Ok;
        }

        // ---------------------------------------------------------------- encoders

        internal static int IWICBitmapEncoder_Initialize_Proxy(SafeMILHandle THIS_PTR, IntPtr pStream, WICBitmapEncodeCacheOption option)
        {
            Get<WicEncoder>(THIS_PTR).Initialize(Get<WicStream>(pStream));
            return HResult.Ok;
        }

        internal static int IWICBitmapEncoder_GetEncoderInfo_Proxy(SafeMILHandle THIS_PTR, out SafeMILHandle ppIEncoderInfo)
        {
            ppIEncoderInfo = MilCore.ToSafeHandle(new SafeMILHandle(), WicCodecInfo.Create(Get<WicEncoder>(THIS_PTR).Container, encoder: true));
            return HResult.Ok;
        }

        internal static int IWICBitmapEncoder_CreateNewFrame_Proxy(SafeMILHandle THIS_PTR, out SafeMILHandle ppIFramEncode, out SafeMILHandle ppIEncoderOptions)
        {
            WicFrameEncode frame = Get<WicEncoder>(THIS_PTR).CreateFrame();
            ppIFramEncode = MilCore.ToSafeHandle(new SafeMILHandle(), frame);
            frame.Options.AddRef();
            ppIEncoderOptions = MilCore.ToSafeHandle(new SafeMILHandle(), frame.Options);
            return HResult.Ok;
        }

        internal static int IWICBitmapEncoder_SetThumbnail_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIThumbnail) => WincodecErrUnsupportedOperation;

        internal static int IWICBitmapEncoder_SetPalette_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIPalette) => HResult.Ok;

        internal static int IWICBitmapEncoder_GetMetadataQueryWriter_Proxy(SafeMILHandle THIS_PTR, out SafeMILHandle ppIQueryWriter)
        {
            ppIQueryWriter = new SafeMILHandle();
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICBitmapEncoder_Commit_Proxy(SafeMILHandle THIS_PTR) => Get<WicEncoder>(THIS_PTR).Commit();

        internal static int IWICBitmapFrameEncode_Initialize_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIEncoderOptions) => HResult.Ok;

        internal static int IWICBitmapFrameEncode_Commit_Proxy(SafeMILHandle THIS_PTR) =>
            Get<WicFrameEncode>(THIS_PTR).Pixels is null ? WincodecErrWrongState : HResult.Ok;

        internal static int IWICBitmapFrameEncode_SetSize_Proxy(SafeMILHandle THIS_PTR, int width, int height)
        {
            WicFrameEncode frame = Get<WicFrameEncode>(THIS_PTR);
            frame.Width = width;
            frame.Height = height;
            return HResult.Ok;
        }

        internal static int IWICBitmapFrameEncode_SetResolution_Proxy(SafeMILHandle THIS_PTR, double dpiX, double dpiY)
        {
            WicFrameEncode frame = Get<WicFrameEncode>(THIS_PTR);
            frame.DpiX = dpiX;
            frame.DpiY = dpiY;
            return HResult.Ok;
        }

        internal static int IWICBitmapFrameEncode_WriteSource_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIBitmapSource, ref Int32Rect r) =>
            Get<WicFrameEncode>(THIS_PTR).WriteSource(Get<WicBitmapSource>(pIBitmapSource), r);

        internal static int IWICBitmapFrameEncode_SetThumbnail_Proxy(SafeMILHandle THIS_PTR, SafeMILHandle pIThumbnail) => WincodecErrUnsupportedOperation;

        internal static int IWICBitmapFrameEncode_GetMetadataQueryWriter_Proxy(SafeMILHandle THIS_PTR, out SafeMILHandle ppIQueryWriter)
        {
            ppIQueryWriter = new SafeMILHandle();
            return WincodecErrUnsupportedOperation;
        }

        internal static int IWICBitmapFrameEncode_SetColorContexts_Proxy(SafeMILHandle THIS_PTR, uint nIndex, IntPtr[] ppIColorContext) => WincodecErrUnsupportedOperation;

        internal static int IPropertyBag2_Write_Proxy(SafeMILHandle THIS_PTR, uint cProperties, ref PROPBAG2 propBag, ref PROPVARIANT propValue)
        {
            string name = Marshal.PtrToStringUni(propBag.pstrName);
            object value = (VarEnum)propValue.varType switch
            {
                VarEnum.VT_R4 => propValue.fltVal,
                VarEnum.VT_R8 => propValue.dblVal,
                VarEnum.VT_UI1 => propValue.bVal,
                VarEnum.VT_BOOL => propValue.boolVal != 0,
                VarEnum.VT_I4 or VarEnum.VT_INT => propValue.intVal,
                VarEnum.VT_UI4 or VarEnum.VT_UINT => propValue.uintVal,
                _ => null,
            };
            if (name is not null)
            {
                Get<WicPropertyBag>(THIS_PTR).Set(name, value);
            }

            return HResult.Ok;
        }

        internal static int WICSetEncoderFormat_Proxy(SafeMILHandle pSourceIn, SafeMILHandle pIPalette, SafeMILHandle pIFrameEncode, out SafeMILHandle ppSourceOut)
        {
            // The encoders accept every format (they convert while writing): the source is used as is.
            WicBitmapSource source = Get<WicBitmapSource>(pSourceIn);
            source.AddRef();
            ppSourceOut = MilCore.ToSafeHandle(new SafeMILHandle(), source);
            return HResult.Ok;
        }

        /// <summary>WIC's imaging factory (<c>IWICImagingFactory</c>, <c>IWICComponentFactory</c>).</summary>
        private sealed class WicImagingFactory : NativeObject
        {
        }

        /// <summary>WIC's <c>IWICPixelFormatInfo</c>.</summary>
        private sealed class WicPixelFormatInfo : NativeObject
        {
            internal WicPixelFormatInfo(Guid format)
            {
                Format = format;
                Info = WicPixelFormats.Info(format);
            }

            internal Guid Format { get; }

            internal PixelFormatInfo Info { get; }
        }
    }
}
