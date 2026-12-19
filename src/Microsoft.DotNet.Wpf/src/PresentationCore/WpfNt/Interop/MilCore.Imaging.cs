// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE0060 // unused parameters of the native signatures

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Imaging;
using MS.Internal.WpfNt.Composition;
using MS.Internal.WpfNt.Imaging;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's imaging entry points: streams over managed streams, bitmap sources on the channel, WriteableBitmap's
    // double-buffered bitmap and pixel buffer copies.
    internal static unsafe partial class MilCore
    {
        internal static int MILCreateStreamFromStreamDescriptor(ref StreamDescriptor pSD, out IntPtr ppStream)
        {
            var stream = new WicStream();
            stream.InitializeFromDescriptor(ref pSD);
            ppStream = stream.Pointer;
            return HResult.Ok;
        }

        internal static int MILIStreamWrite(IntPtr pStream, byte[] buffer, uint cb, out uint cbWritten)
        {
            NativeObject.FromPointer<WicStream>(pStream).Stream.Write(buffer, 0, checked((int)cb));
            cbWritten = cb;
            return HResult.Ok;
        }

        internal static int MilResource_CreateCWICWrapperBitmap(BitmapSourceSafeMILHandle pIWICBitmapSource, out BitmapSourceSafeMILHandle pCWICWrapperBitmap)
        {
            // The renderer reads the managed bitmap sources directly: the wrapper is the source itself.
            NativeObject source = NativeObject.FromPointer<WicBitmapSource>(pIWICBitmapSource.DangerousGetHandle());
            source.AddRef();
            pCWICWrapperBitmap = ToSafeHandle(new BitmapSourceSafeMILHandle(), source);
            return HResult.Ok;
        }

        internal static int MilResource_SendCommandBitmapSource(DUCE.ResourceHandle handle, BitmapSourceSafeMILHandle pBitmapSource, IntPtr pChannel)
        {
            var channel = NativeObject.FromPointer<Channel>(pChannel);
            WicBitmapSource source = NativeObject.FromPointer<WicBitmapSource>(pBitmapSource.DangerousGetHandle());

            // The command carries a reference, which the bitmap source resource takes over.
            source.AddRef();
            var command = new BitmapSourceCommand
            {
                Type = MILCMD.MilCmdBitmapSource,
                Handle = (uint)handle,
                Source = source.Pointer,
            };
            return channel.SendCommand((byte*)&command, (uint)sizeof(BitmapSourceCommand), separateBatch: false);
        }

        internal static int MILSwDoubleBufferedBitmapCreate(uint width, uint height, double dpiX, double dpiY, ref Guid pixelFormatGuid, SafeMILHandle pPalette, out SafeMILHandle ppSwDoubleBufferedBitmap)
        {
            if (WicPixelFormats.Info(pixelFormatGuid).BitsPerPixel == 0)
            {
                ppSwDoubleBufferedBitmap = new SafeMILHandle();
                return unchecked((int)0x88982f80); // WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT
            }

            WicPalette palette = pPalette is null || pPalette.IsInvalid ? null : NativeObject.FromPointer<WicPalette>(pPalette.DangerousGetHandle());
            var bitmap = new SwDoubleBufferedBitmap(checked((int)width), checked((int)height), dpiX, dpiY, pixelFormatGuid, palette);
            ppSwDoubleBufferedBitmap = ToSafeHandle(new SafeMILHandle(), bitmap);
            return HResult.Ok;
        }

        internal static void MILSwDoubleBufferedBitmapGetBackBuffer(SafeMILHandle THIS_PTR, out BitmapSourceSafeMILHandle pBackBuffer, out uint pBackBufferSize)
        {
            WicBitmap back = NativeObject.FromPointer<SwDoubleBufferedBitmap>(THIS_PTR.DangerousGetHandle()).BackBuffer;
            back.AddRef();
            pBackBuffer = ToSafeHandle(new BitmapSourceSafeMILHandle(), back);
            pBackBufferSize = (uint)back.Pixels.Length;
        }

        internal static void MILSwDoubleBufferedBitmapAddDirtyRect(SafeMILHandle THIS_PTR, ref Int32Rect dirtyRect) =>
            NativeObject.FromPointer<SwDoubleBufferedBitmap>(THIS_PTR.DangerousGetHandle()).AddDirtyRect(dirtyRect);

        internal static int MILSwDoubleBufferedBitmapProtectBackBuffer(SafeMILHandle THIS_PTR) => HResult.Ok;

        internal static void MilUtility_GetTileBrushMapping(D3DMATRIX* transform, D3DMATRIX* relativeTransform, Stretch stretch, AlignmentX alignmentX, AlignmentY alignmentY, BrushMappingMode viewPortUnits, BrushMappingMode viewBoxUnits, Rect* shapeFillBounds, Rect* contentBounds, ref Rect viewport, ref Rect viewbox, out D3DMATRIX contentToShape, out int brushIsEmpty)
        {
            Matrix brushTransform, brushRelativeTransform;
            MILUtilities.ConvertFromD3DMATRIX(transform, &brushTransform);
            MILUtilities.ConvertFromD3DMATRIX(relativeTransform, &brushRelativeTransform);
            Rendering.TileBrushMapping mapping = Rendering.TileBrushMapping.Calculate(
                *shapeFillBounds, *contentBounds, viewport, viewPortUnits, viewbox, viewBoxUnits, stretch, alignmentX, alignmentY, brushTransform, brushRelativeTransform);
            brushIsEmpty = mapping.IsEmpty ? 1 : 0;
            Matrix result = mapping.IsEmpty ? Matrix.Identity : mapping.ContentToShape;
            D3DMATRIX d3d;
            MILUtilities.ConvertToD3DMATRIX(&result, &d3d);
            contentToShape = d3d;
        }

        internal static void MilUtility_CopyPixelBuffer(byte* pOutputBuffer, uint outputBufferSize, uint outputBufferStride, uint outputBufferOffsetInBits, byte* pInputBuffer, uint inputBufferSize, uint inputBufferStride, uint inputBufferOffsetInBits, uint height, uint copyWidthInBits)
        {
            if (height == 0 || copyWidthInBits == 0)
            {
                return;
            }

            ulong outputEnd = ((ulong)outputBufferStride * (height - 1)) + ((outputBufferOffsetInBits + copyWidthInBits + 7) / 8);
            ulong inputEnd = ((ulong)inputBufferStride * (height - 1)) + ((inputBufferOffsetInBits + copyWidthInBits + 7) / 8);
            if (outputEnd > outputBufferSize || inputEnd > inputBufferSize)
            {
                throw new ArgumentException("WPF NT: pixel buffer copy out of range.");
            }

            WicPixelConverter.CopyBits(pOutputBuffer, outputBufferStride, outputBufferOffsetInBits, pInputBuffer, inputBufferStride, inputBufferOffsetInBits, (int)height, copyWidthInBits);
        }
    }

    /// <summary>milcore's <c>MILCMD_BITMAP_SOURCE</c>: a bitmap source resource's pixels (a referenced source pointer).</summary>
    [StructLayout(LayoutKind.Explicit, Pack = 1)]
    internal struct BitmapSourceCommand
    {
        [FieldOffset(0)]
        public MILCMD Type;

        [FieldOffset(4)]
        public uint Handle;

        [FieldOffset(8)]
        public IntPtr Source;
    }
}
