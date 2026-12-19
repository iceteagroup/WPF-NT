// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

//  ABOUT THIS FILE:
//   -- This file contains native methods which are deemed NOT SAFE in the sense that any usage of them
//      must be carefully reviewed.   FXCop will flag callers of these for review.
//   -- These methods DO have the SuppressUnmanagedCodeSecurity attribute which means stalk walks for unmanaged
//      code will stop with the immediate caler.
//   -- Put methods in here when a stack walk is innappropriate due to performance concerns

using System.Runtime.InteropServices;
using MS.Internal;
using System.Text;
using System.Windows.Media.Composition;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

namespace MS.Win32.PresentationCore
{
    internal static partial class UnsafeNativeMethods
    {
        internal static class MilCoreApi
        {
            // WPF NT: managed replacement of a native entry point.
            internal static void EnterCompositionEngineLock() => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_EnterCompositionEngineLock();

            // WPF NT: managed replacement of a native entry point.
            internal static void ExitCompositionEngineLock() => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_ExitCompositionEngineLock();

            // WPF NT: managed replacement of a native entry point.
            internal static void EnterMediaSystemLock() => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_EnterMediaSystemLock();

            // WPF NT: managed replacement of a native entry point.
            internal static void ExitMediaSystemLock() => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_ExitMediaSystemLock();

            // WPF NT: managed replacement of a native entry point.
            internal static int MilVersionCheck(
                uint uiCallerMilSdkVersion
             ) => global::MS.Internal.WpfNt.Interop.MilCore.MilVersionCheck(uiCallerMilSdkVersion);
 
            // WPF NT: managed replacement of a native entry point.
            internal static bool WgxConnection_ShouldForceSoftwareForGraphicsStreamClient() => global::MS.Internal.WpfNt.Interop.MilCore.WgxConnection_ShouldForceSoftwareForGraphicsStreamClient();

            // WPF NT: managed replacement of a native entry point.
            internal static int WgxConnection_Create(
            	bool requestSynchronousTransport,
				out IntPtr ppConnection) => global::MS.Internal.WpfNt.Interop.MilCore.WgxConnection_Create(requestSynchronousTransport, out ppConnection);

            // WPF NT: managed replacement of a native entry point.
            internal static int WgxConnection_Disconnect(IntPtr pTranspManager) => global::MS.Internal.WpfNt.Interop.MilCore.WgxConnection_Disconnect(pTranspManager);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ MILCreateStreamFromStreamDescriptor(ref System.Windows.Media.StreamDescriptor pSD, out IntPtr ppStream) => global::MS.Internal.WpfNt.Interop.MilCore.MILCreateStreamFromStreamDescriptor(ref pSD, out ppStream);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe void MilUtility_GetTileBrushMapping(
                D3DMATRIX* transform,
                D3DMATRIX* relativeTransform,
                Stretch stretch,
                AlignmentX alignmentX,
                AlignmentY alignmentY,
                BrushMappingMode viewPortUnits,
                BrushMappingMode viewBoxUnits,
                Rect* shapeFillBounds,
                Rect* contentBounds,
                ref Rect viewport,
                ref Rect viewbox,
                out D3DMATRIX contentToShape,
                out int brushIsEmpty
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_GetTileBrushMapping(transform, relativeTransform, stretch, alignmentX, alignmentY, viewPortUnits, viewBoxUnits, shapeFillBounds, contentBounds, ref viewport, ref viewbox, out contentToShape, out brushIsEmpty);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilUtility_PathGeometryBounds(
                MIL_PEN_DATA *pPenData,
                double *pDashArray,
                MilMatrix3x2D* pWorldMatrix,
                FillRule fillRule,
                byte* pPathData,
                UInt32 nSize,
                MilMatrix3x2D* pGeometryMatrix,
                double rTolerance,
                bool fRelative,
                bool fSkipHollows,
                MilRectD* pBounds) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_PathGeometryBounds(pPenData, pDashArray, pWorldMatrix, fillRule, pPathData, nSize, pGeometryMatrix, rTolerance, fRelative, fSkipHollows, pBounds);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilUtility_PathGeometryCombine(
                MilMatrix3x2D* pMatrix,
                MilMatrix3x2D* pMatrix1,
                FillRule fillRule1,
                byte* pPathData1,
                UInt32 nSize1,
                MilMatrix3x2D* pMatrix2,
                FillRule fillRule2,
                byte* pPathData2,
                UInt32 nSize2,
                double rTolerance,
                bool fRelative,
                PathGeometry.AddFigureToListDelegate addFigureCallback,
                GeometryCombineMode combineMode,
                out FillRule resultFillRule) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_PathGeometryCombine(pMatrix, pMatrix1, fillRule1, pPathData1, nSize1, pMatrix2, fillRule2, pPathData2, nSize2, rTolerance, fRelative, addFigureCallback, combineMode, out resultFillRule);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilUtility_PathGeometryWiden(
                MIL_PEN_DATA *pPenData,
                double *pDashArray,
                MilMatrix3x2D* pMatrix,
                FillRule fillRule,
                byte* pPathData,
                UInt32 nSize,
                double rTolerance,
                bool fRelative,
                PathGeometry.AddFigureToListDelegate addFigureCallback,
                out FillRule widenedFillRule) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_PathGeometryWiden(pPenData, pDashArray, pMatrix, fillRule, pPathData, nSize, rTolerance, fRelative, addFigureCallback, out widenedFillRule);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilUtility_PathGeometryOutline(
                MilMatrix3x2D* pMatrix,
                FillRule fillRule,
                byte* pPathData,
                UInt32 nSize,
                double rTolerance,
                bool fRelative,
                PathGeometry.AddFigureToListDelegate addFigureCallback,
                out FillRule outlinedFillRule) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_PathGeometryOutline(pMatrix, fillRule, pPathData, nSize, rTolerance, fRelative, addFigureCallback, out outlinedFillRule);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilUtility_PathGeometryFlatten(
                MilMatrix3x2D* pMatrix,
                FillRule fillRule,
                byte* pPathData,
                UInt32 nSize,
                double rTolerance,
                bool fRelative,
                PathGeometry.AddFigureToListDelegate addFigureCallback,
                out FillRule resultFillRule) => global::MS.Internal.WpfNt.Interop.MilCore.MilUtility_PathGeometryFlatten(pMatrix, fillRule, pPathData, nSize, rTolerance, fRelative, addFigureCallback, out resultFillRule);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphCache_BeginCommandAtRenderTime(
                IntPtr pMilSlaveGlyphCacheTarget,
                byte* pbData,
                uint cbSize,
                uint cbExtra
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphCache_BeginCommandAtRenderTime(pMilSlaveGlyphCacheTarget, pbData, cbSize, cbExtra);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphCache_AppendCommandDataAtRenderTime(
                IntPtr pMilSlaveGlyphCacheTarget,
                byte* pbData,
                uint cbSize
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphCache_AppendCommandDataAtRenderTime(pMilSlaveGlyphCacheTarget, pbData, cbSize);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphCache_EndCommandAtRenderTime(
                IntPtr pMilSlaveGlyphCacheTarget
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphCache_EndCommandAtRenderTime(pMilSlaveGlyphCacheTarget);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphRun_SetGeometryAtRenderTime(
                IntPtr pMilGlyphRunTarget,
                byte* pCmd,
                uint cbCmd
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphRun_SetGeometryAtRenderTime(pMilGlyphRunTarget, pCmd, cbCmd);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphRun_GetGlyphOutline(
                IntPtr pFontFace,
                ushort glyphIndex, 
                bool sideways, 
                double renderingEmSize,
                out byte* pPathGeometryData,
                out UInt32 pSize,
                out FillRule pFillRule
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphRun_GetGlyphOutline(pFontFace, glyphIndex, sideways, renderingEmSize, out pPathGeometryData, out pSize, out pFillRule);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int MilGlyphRun_ReleasePathGeometryData(
                byte* pPathGeometryData
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MilGlyphRun_ReleasePathGeometryData(pPathGeometryData);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe /*HRESULT*/ int MilCreateReversePInvokeWrapper(
                IntPtr pFcn, 
                out IntPtr reversePInvokeWrapper) => global::MS.Internal.WpfNt.Interop.MilCore.MilCreateReversePInvokeWrapper(pFcn, out reversePInvokeWrapper);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe void MilReleasePInvokePtrBlocking(
                IntPtr reversePInvokeWrapper) => global::MS.Internal.WpfNt.Interop.MilCore.MilReleasePInvokePtrBlocking(reversePInvokeWrapper);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe void RenderOptions_ForceSoftwareRenderingModeForProcess(
                bool fForce) => global::MS.Internal.WpfNt.Interop.MilCore.RenderOptions_ForceSoftwareRenderingModeForProcess(fForce);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe bool RenderOptions_IsSoftwareRenderingForcedForProcess() => global::MS.Internal.WpfNt.Interop.MilCore.RenderOptions_IsSoftwareRenderingForcedForProcess();

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe void WpfGfx_SetDisableBoundsCheckProtection(bool value) => global::MS.Internal.WpfNt.Interop.MilCore.WpfGfx_SetDisableBoundsCheckProtection(value);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe void RenderOptions_EnableHardwareAccelerationInRdp(bool value) => global::MS.Internal.WpfNt.Interop.MilCore.RenderOptions_EnableHardwareAccelerationInRdp(value);                 

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int /* HRESULT */ CreateCWICWrapperBitmap(
                BitmapSourceSafeMILHandle /* IWICBitmapSource */ pIWICBitmapSource,
                out BitmapSourceSafeMILHandle /* CWICWrapperBitmap as IWICBitmapSource */ pCWICWrapperBitmap) => global::MS.Internal.WpfNt.Interop.MilCore.MilResource_CreateCWICWrapperBitmap(pIWICBitmapSource, out pCWICWrapperBitmap);
        }

        internal static class WICComponentInfo
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetCLSID(
                System.Windows.Media.SafeMILHandle /* IWICComponentInfo */ THIS_PTR,
                out Guid pclsid) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentInfo_GetCLSID_Proxy(THIS_PTR, out pclsid);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetAuthor(
                System.Windows.Media.SafeMILHandle /* IWICComponentInfo */ THIS_PTR,
                UInt32 cchAuthor,
                StringBuilder wzAuthor,
                out UInt32 pcchActual) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentInfo_GetAuthor_Proxy(THIS_PTR, cchAuthor, wzAuthor, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetVersion(
                System.Windows.Media.SafeMILHandle /* IWICComponentInfo */ THIS_PTR,
                UInt32 cchVersion,
                StringBuilder wzVersion,
                out UInt32 pcchActual) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentInfo_GetVersion_Proxy(THIS_PTR, cchVersion, wzVersion, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetSpecVersion(
                System.Windows.Media.SafeMILHandle /* IWICComponentInfo */ THIS_PTR,
                UInt32 cchSpecVersion,
                StringBuilder wzSpecVersion,
                out UInt32 pcchActual) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentInfo_GetSpecVersion_Proxy(THIS_PTR, cchSpecVersion, wzSpecVersion, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetFriendlyName(
                System.Windows.Media.SafeMILHandle /* IWICComponentInfo */ THIS_PTR,
                UInt32 cchFriendlyName,
                StringBuilder wzFriendlyName,
                out UInt32 pcchActual) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentInfo_GetFriendlyName_Proxy(THIS_PTR, cchFriendlyName, wzFriendlyName, out pcchActual);
        }

        internal static class WICBitmapCodecInfo
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetContainerFormat(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                out Guid pguidContainerFormat) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_GetContainerFormat_Proxy(THIS_PTR, out pguidContainerFormat);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetDeviceManufacturer(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                UInt32 cchDeviceManufacturer,
                StringBuilder wzDeviceManufacturer,
                out UInt32 pcchActual
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_GetDeviceManufacturer_Proxy(THIS_PTR, cchDeviceManufacturer, wzDeviceManufacturer, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetDeviceModels(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                UInt32 cchDeviceModels,
                StringBuilder wzDeviceModels,
                out UInt32 pcchActual
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_GetDeviceModels_Proxy(THIS_PTR, cchDeviceModels, wzDeviceModels, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMimeTypes(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                UInt32 cchMimeTypes,
                StringBuilder wzMimeTypes,
                out UInt32 pcchActual
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_GetMimeTypes_Proxy(THIS_PTR, cchMimeTypes, wzMimeTypes, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetFileExtensions(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                UInt32 cchFileExtensions,
                StringBuilder wzFileExtensions,
                out UInt32 pcchActual
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_GetFileExtensions_Proxy(THIS_PTR, cchFileExtensions, wzFileExtensions, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ DoesSupportAnimation(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                out bool pfSupportAnimation
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_DoesSupportAnimation_Proxy(THIS_PTR, out pfSupportAnimation);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ DoesSupportLossless(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                out bool pfSupportLossless
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_DoesSupportLossless_Proxy(THIS_PTR, out pfSupportLossless);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ DoesSupportMultiframe(
                System.Windows.Media.SafeMILHandle /* IWICBitmapCodecInfo */ THIS_PTR,
                out bool pfSupportMultiframe
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapCodecInfo_DoesSupportMultiframe_Proxy(THIS_PTR, out pfSupportMultiframe);
}

        internal static class WICMetadataQueryReader
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetContainerFormat(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryReader */ THIS_PTR,
                out Guid pguidContainerFormat) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryReader_GetContainerFormat_Proxy(THIS_PTR, out pguidContainerFormat);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetLocation(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryReader */ THIS_PTR,
                UInt32 cchLocation,
                StringBuilder wzNamespace,
                out UInt32 pcchActual
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryReader_GetLocation_Proxy(THIS_PTR, cchLocation, wzNamespace, out pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataByName(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryReader */ THIS_PTR,
                String wzName,
                ref System.Windows.Media.Imaging.PROPVARIANT propValue
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryReader_GetMetadataByName_Proxy(THIS_PTR, wzName, ref propValue);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ ContainsMetadataByName(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryReader */ THIS_PTR,
                String wzName,
                IntPtr propVar
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryReader_GetMetadataByName_Proxy(THIS_PTR, wzName, propVar);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetEnumerator(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryReader */ THIS_PTR,
                out System.Windows.Media.SafeMILHandle /* IEnumString */ enumString
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryReader_GetEnumerator_Proxy(THIS_PTR, out enumString);
        }

        internal static class WICMetadataQueryWriter
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetMetadataByName(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryWriter */ THIS_PTR,
                String wzName,
                ref System.Windows.Media.Imaging.PROPVARIANT propValue
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryWriter_SetMetadataByName_Proxy(THIS_PTR, wzName, ref propValue);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ RemoveMetadataByName(
                System.Windows.Media.SafeMILHandle /* IWICMetadataQueryWriter */ THIS_PTR,
                String wzName
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataQueryWriter_RemoveMetadataByName_Proxy(THIS_PTR, wzName);
        }

        internal static class WICFastMetadataEncoder
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Commit(
                System.Windows.Media.SafeMILHandle /* IWICFastMetadataEncoder */ THIS_PTR
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICFastMetadataEncoder_Commit_Proxy(THIS_PTR);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataQueryWriter(
                System.Windows.Media.SafeMILHandle /* IWICFastMetadataEncoder */ THIS_PTR,
                out SafeMILHandle /* IWICMetadataQueryWriter */ ppIQueryWriter
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICFastMetadataEncoder_GetMetadataQueryWriter_Proxy(THIS_PTR, out ppIQueryWriter);
        }

        internal static class EnumString
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Next(
                System.Windows.Media.SafeMILHandle /* IEnumString */ THIS_PTR,
                Int32 celt,
                ref IntPtr rgElt,
                ref Int32 pceltFetched
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IEnumString_Next_WIC_Proxy(THIS_PTR, celt, ref rgElt, ref pceltFetched);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Reset(
                System.Windows.Media.SafeMILHandle /* IEnumString */ THIS_PTR
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IEnumString_Reset_WIC_Proxy(THIS_PTR);
        }

        internal static class IPropertyBag2
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Write(
                System.Windows.Media.SafeMILHandle /* IPropertyBag2 */ THIS_PTR,
                UInt32 cProperties,
                ref System.Windows.Media.Imaging.PROPBAG2 propBag,
                ref System.Windows.Media.Imaging.PROPVARIANT propValue
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IPropertyBag2_Write_Proxy(THIS_PTR, cProperties, ref propBag, ref propValue);
        }

        internal static class WICBitmapSource
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetSize(
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ THIS_PTR,
                out UInt32 puiWidth,
                out UInt32 puiHeight) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapSource_GetSize_Proxy(THIS_PTR, out puiWidth, out puiHeight);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetPixelFormat(
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ THIS_PTR,
                out Guid pPixelFormatEnum) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapSource_GetPixelFormat_Proxy(THIS_PTR, out pPixelFormatEnum);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetResolution(
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ THIS_PTR,
                out double pDpiX,
                out double pDpiY) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapSource_GetResolution_Proxy(THIS_PTR, out pDpiX, out pDpiY);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CopyPalette(
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IMILPalette */ pIPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapSource_CopyPalette_Proxy(THIS_PTR, pIPalette);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CopyPixels(
                SafeMILHandle /* IWICBitmapSource */ THIS_PTR,
                ref Int32Rect prc,
                UInt32 cbStride,
                UInt32 cbBufferSize,
                IntPtr /* BYTE* */ pvPixels) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapSource_CopyPixels_Proxy(THIS_PTR, ref prc, cbStride, cbBufferSize, pvPixels);
        }

        internal static class WICBitmapDecoder
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetDecoderInfo(
                SafeMILHandle THIS_PTR,
                out SafeMILHandle /* IWICBitmapDecoderInfo */ ppIDecoderInfo) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetDecoderInfo_Proxy(THIS_PTR, out ppIDecoderInfo);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CopyPalette(
                SafeMILHandle /* IWICBitmapDecoder */ THIS_PTR,
                SafeMILHandle /* IMILPalette */ pIPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_CopyPalette_Proxy(THIS_PTR, pIPalette);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetPreview(
                SafeMILHandle THIS_PTR,
                out IntPtr /* IWICBitmapSource */ ppIBitmapSource
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetPreview_Proxy(THIS_PTR, out ppIBitmapSource);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetColorContexts(
                SafeMILHandle THIS_PTR,
                uint count,
                IntPtr[] /* IWICColorContext */ ppIColorContext,
                out uint pActualCount
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetColorContexts_Proxy(THIS_PTR, count, ppIColorContext, out pActualCount);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetThumbnail(
                SafeMILHandle /* IWICBitmapDecoder */ THIS_PTR,
                out IntPtr /* IWICBitmapSource */ ppIThumbnail
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetThumbnail_Proxy(THIS_PTR, out ppIThumbnail);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataQueryReader(
                SafeMILHandle /* IWICBitmapDecoder */ THIS_PTR,
                out IntPtr /* IWICMetadataQueryReader */ ppIQueryReader
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetMetadataQueryReader_Proxy(THIS_PTR, out ppIQueryReader);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetFrameCount(
                SafeMILHandle THIS_PTR,
                out uint pFrameCount
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetFrameCount_Proxy(THIS_PTR, out pFrameCount);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetFrame(
                SafeMILHandle /* IWICBitmapDecoder */ THIS_PTR,
                UInt32 index,
                out IntPtr /* IWICBitmapFrameDecode */ ppIFrameDecode
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapDecoder_GetFrame_Proxy(THIS_PTR, index, out ppIFrameDecode);
        }

        internal static class WICBitmapFrameDecode
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetThumbnail(
                SafeMILHandle /* IWICBitmapFrameDecode */ THIS_PTR,
                out IntPtr /* IWICBitmap */ ppIThumbnail
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameDecode_GetThumbnail_Proxy(THIS_PTR, out ppIThumbnail);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataQueryReader(
                SafeMILHandle /* IWICBitmapFrameDecode */ THIS_PTR,
                out IntPtr /* IWICMetadataQueryReader */ ppIQueryReader
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameDecode_GetMetadataQueryReader_Proxy(THIS_PTR, out ppIQueryReader);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetColorContexts(
                SafeMILHandle /* IWICBitmapFrameDecode */ THIS_PTR,
                uint count,
                IntPtr[] /* IWICColorContext */ ppIColorContext,
                out uint pActualCount
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameDecode_GetColorContexts_Proxy(THIS_PTR, count, ppIColorContext, out pActualCount);
}

        internal static class MILUnknown
        {
            // WPF NT: managed replacement of a native entry point.
            internal static UInt32 AddRef(SafeMILHandle pIUnkown) => global::MS.Internal.WpfNt.Interop.MilCore.MILAddRef(pIUnkown);

            // WPF NT: managed replacement of a native entry point.
            internal static UInt32 AddRef(SafeReversePInvokeWrapper pIUnknown) => global::MS.Internal.WpfNt.Interop.MilCore.MILAddRef(pIUnknown);

            // WPF NT: managed replacement of a native entry point.
            internal static int Release(IntPtr pIUnkown) => global::MS.Internal.WpfNt.Interop.MilCore.MILRelease(pIUnkown);

            internal static void ReleaseInterface(ref IntPtr ptr)
            {
                if (ptr != IntPtr.Zero)
                {
                    // Return value ignored on purpose.
                    UnsafeNativeMethods.MILUnknown.Release(ptr);
                    ptr = IntPtr.Zero;
                }
            }

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ QueryInterface(
                IntPtr pIUnknown,
                ref Guid guid,
                out IntPtr ppvObject) => global::MS.Internal.WpfNt.Interop.MilCore.MILQueryInterface(pIUnknown, ref guid, out ppvObject);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ QueryInterface(
                SafeMILHandle pIUnknown,
                ref Guid guid,
                out IntPtr ppvObject) => global::MS.Internal.WpfNt.Interop.MilCore.MILQueryInterface(pIUnknown, ref guid, out ppvObject);
        }

        internal static class WICStream
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ InitializeFromIStream(
                IntPtr pIWICStream,
                IntPtr pIStream) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICStream_InitializeFromIStream_Proxy(pIWICStream, pIStream);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ InitializeFromMemory(
                IntPtr pIWICStream,
                IntPtr pbBuffer,
                uint cbSize) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICStream_InitializeFromMemory_Proxy(pIWICStream, pbBuffer, cbSize);
        }

        internal static class WindowsCodecApi
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmapFromSection(
                UInt32 width,
                UInt32 height,
                ref Guid pixelFormatGuid,
                IntPtr hSection,
                UInt32 stride,
                UInt32 offset,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICCreateBitmapFromSection(width, height, ref pixelFormatGuid, hSection, stride, offset, out ppIBitmap);
        }

        internal static class WICBitmapFrameEncode
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR,
                SafeMILHandle /* IPropertyBag2* */ pIEncoderOptions) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_Initialize_Proxy(THIS_PTR, pIEncoderOptions);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Commit(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_Commit_Proxy(THIS_PTR);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetSize(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR,
                int width,
                int height) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_SetSize_Proxy(THIS_PTR, width, height);

           // WPF NT: managed replacement of a native entry point.
           internal static int /* HRESULT */ SetResolution(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR,
                double dpiX,
                double dpiY) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_SetResolution_Proxy(THIS_PTR, dpiX, dpiY);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ WriteSource(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR,
                SafeMILHandle /* IWICBitmapSource* */ pIBitmapSource,
                ref Int32Rect /* MILRect* */ r) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_WriteSource_Proxy(THIS_PTR, pIBitmapSource, ref r);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetThumbnail(SafeMILHandle /* IWICBitmapFrameEncode*  */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource* */ pIThumbnail) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_SetThumbnail_Proxy(THIS_PTR, pIThumbnail);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataQueryWriter(
                SafeMILHandle /* IWICBitmapFrameEncode */ THIS_PTR,
                out SafeMILHandle /* IWICMetadataQueryWriter */ ppIQueryWriter
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_GetMetadataQueryWriter_Proxy(THIS_PTR, out ppIQueryWriter);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetColorContexts(SafeMILHandle /* IWICBitmapEncoder*  */ THIS_PTR,
                    uint nIndex,
                    IntPtr[] /* IWICColorContext */ ppIColorContext
                    ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFrameEncode_SetColorContexts_Proxy(THIS_PTR, nIndex, ppIColorContext);
}

        internal static class WICBitmapEncoder
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(SafeMILHandle /* IWICBitmapEncoder* */ THIS_PTR,
                IntPtr /* IStream */ pStream,
                WICBitmapEncodeCacheOption option) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_Initialize_Proxy(THIS_PTR, pStream, option);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetEncoderInfo(SafeMILHandle /* IWICBitmapEncoder* */ THIS_PTR,
                out SafeMILHandle /* IWICBitmapEncoderInfo ** */ ppIEncoderInfo
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_GetEncoderInfo_Proxy(THIS_PTR, out ppIEncoderInfo);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateNewFrame(SafeMILHandle /* IWICBitmapEncoder* */ THIS_PTR,
                out SafeMILHandle /* IWICBitmapFrameEncode ** */ ppIFramEncode,
                out SafeMILHandle /* IPropertyBag2 ** */ ppIEncoderOptions
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_CreateNewFrame_Proxy(THIS_PTR, out ppIFramEncode, out ppIEncoderOptions);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetThumbnail(SafeMILHandle /* IWICBitmapEncoder*  */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource* */ pIThumbnail) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_SetThumbnail_Proxy(THIS_PTR, pIThumbnail);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetPalette(SafeMILHandle /* IWICBitmapEncoder*  */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICPalette* */ pIPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_SetPalette_Proxy(THIS_PTR, pIPalette);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetMetadataQueryWriter(
                SafeMILHandle /* IWICBitmapEncoder */ THIS_PTR,
                out SafeMILHandle /* IWICMetadataQueryWriter */ ppIQueryWriter
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_GetMetadataQueryWriter_Proxy(THIS_PTR, out ppIQueryWriter);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Commit(SafeMILHandle /* IWICBitmapEncoder* */ THIS_PTR) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapEncoder_Commit_Proxy(THIS_PTR);
        }

        internal static class WICPalette
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ InitializePredefined(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                WICPaletteType ePaletteType,
                bool fAddTransparentColor) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_InitializePredefined_Proxy(THIS_PTR, ePaletteType, fAddTransparentColor);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ InitializeCustom(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                IntPtr /* MILColor* */ pColors,
                int colorCount) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_InitializeCustom_Proxy(THIS_PTR, pColors, colorCount);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ InitializeFromBitmap(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource* */ pISurface,
                int colorCount,
                bool fAddTransparentColor) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_InitializeFromBitmap_Proxy(THIS_PTR, pISurface, colorCount, fAddTransparentColor);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ InitializeFromPalette(IntPtr /* IWICPalette */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICPalette */ pIWICPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_InitializeFromPalette_Proxy(THIS_PTR, pIWICPalette);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetType(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                out WICPaletteType pePaletteType) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_GetType_Proxy(THIS_PTR, out pePaletteType);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetColorCount(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                out int pColorCount) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_GetColorCount_Proxy(THIS_PTR, out pColorCount);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetColors(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                int colorCount,
                IntPtr /* MILColor* */ pColors,
                out int pcActualCount) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_GetColors_Proxy(THIS_PTR, colorCount, pColors, out pcActualCount);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ HasAlpha(System.Windows.Media.SafeMILHandle /* IWICPalette */ THIS_PTR,
                   out bool pfHasAlpha) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPalette_HasAlpha_Proxy(THIS_PTR, out pfHasAlpha);
        }

        internal static class WICImagingFactory
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateDecoderFromStream(
                IntPtr pICodecFactory,
                IntPtr /* IStream */ pIStream,
                ref Guid guidVendor,
                UInt32 metadataFlags,
                out IntPtr /* IWICBitmapDecoder */ ppIDecode) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateDecoderFromStream_Proxy(pICodecFactory, pIStream, ref guidVendor, metadataFlags, out ppIDecode);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateDecoderFromFileHandle(
                IntPtr pICodecFactory,
                Microsoft.Win32.SafeHandles.SafeFileHandle  /*ULONG_PTR*/ hFileHandle,
                ref Guid guidVendor,
                UInt32 metadataFlags,
                out IntPtr /* IWICBitmapDecoder */ ppIDecode) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateDecoderFromFileHandle_Proxy(pICodecFactory, hFileHandle, ref guidVendor, metadataFlags, out ppIDecode);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateComponentInfo(
                IntPtr pICodecFactory,
                ref Guid clsidComponent,
                out IntPtr /* IWICComponentInfo */ ppIComponentInfo) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateComponentInfo_Proxy(pICodecFactory, ref clsidComponent, out ppIComponentInfo);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreatePalette(
                IntPtr pICodecFactory,
                out SafeMILHandle /* IWICPalette */ ppIPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreatePalette_Proxy(pICodecFactory, out ppIPalette);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateFormatConverter(
                IntPtr pICodecFactory,
                out BitmapSourceSafeMILHandle /* IWICFormatConverter */ ppFormatConverter) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateFormatConverter_Proxy(pICodecFactory, out ppFormatConverter);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateBitmapScaler(
                IntPtr pICodecFactory,
                out BitmapSourceSafeMILHandle /* IWICBitmapScaler */ ppBitmapScaler) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapScaler_Proxy(pICodecFactory, out ppBitmapScaler);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateBitmapClipper(
                IntPtr pICodecFactory,
                out BitmapSourceSafeMILHandle /* IWICBitmapClipper */ ppBitmapClipper) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapClipper_Proxy(pICodecFactory, out ppBitmapClipper);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateBitmapFlipRotator(
                IntPtr pICodecFactory,
                out BitmapSourceSafeMILHandle /* IWICBitmapFlipRotator */ ppBitmapFlipRotator) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapFlipRotator_Proxy(pICodecFactory, out ppBitmapFlipRotator);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateStream(
                IntPtr pICodecFactory,
                out IntPtr /* IWICBitmapStream */ ppIStream) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateStream_Proxy(pICodecFactory, out ppIStream);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateEncoder(
                IntPtr pICodecFactory,
                ref Guid guidContainerFormat,
                ref Guid guidVendor,
                out SafeMILHandle /* IUnknown** */ ppICodec) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateEncoder_Proxy(pICodecFactory, ref guidContainerFormat, ref guidVendor, out ppICodec);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmapFromSource(
                IntPtr THIS_PTR,
                SafeMILHandle /* IWICBitmapSource */ pIBitmapSource,
                WICBitmapCreateCacheOptions options,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapFromSource_Proxy(THIS_PTR, pIBitmapSource, options, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmapFromMemory(
                IntPtr THIS_PTR,
                UInt32 width,
                UInt32 height,
                ref Guid pixelFormatGuid,
                UInt32 stride,
                UInt32 cbBufferSize,
                IntPtr /* BYTE* */ pvPixels,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapFromMemory_Proxy(THIS_PTR, width, height, ref pixelFormatGuid, stride, cbBufferSize, pvPixels, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmap(
                IntPtr THIS_PTR,
                UInt32 width,
                UInt32 height,
                ref Guid pixelFormatGuid,
                WICBitmapCreateCacheOptions options,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmap_Proxy(THIS_PTR, width, height, ref pixelFormatGuid, options, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmapFromHBITMAP(
                IntPtr THIS_PTR,
                IntPtr hBitmap,
                IntPtr hPalette,
                WICBitmapAlphaChannelOption options,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapFromHBITMAP_Proxy(THIS_PTR, hBitmap, hPalette, options, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateBitmapFromHICON(
                IntPtr THIS_PTR,
                IntPtr hIcon,
                out BitmapSourceSafeMILHandle /* IWICBitmap */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateBitmapFromHICON_Proxy(THIS_PTR, hIcon, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateFastMetadataEncoderFromDecoder(
                IntPtr THIS_PTR,
                SafeMILHandle /* IWICBitmapDecoder */ pIDecoder,
                out SafeMILHandle /* IWICFastMetadataEncoder */ ppIFME) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateFastMetadataEncoderFromDecoder_Proxy(THIS_PTR, pIDecoder, out ppIFME);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateFastMetadataEncoderFromFrameDecode(
                IntPtr THIS_PTR,
                BitmapSourceSafeMILHandle /* IWICBitmapFrameDecode */ pIFrameDecode,
                out SafeMILHandle /* IWICFastMetadataEncoder */ ppIBitmap) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateFastMetadataEncoderFromFrameDecode_Proxy(THIS_PTR, pIFrameDecode, out ppIBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateQueryWriter(
                IntPtr THIS_PTR,
                ref Guid metadataFormat,
                ref Guid guidVendor,
                out IntPtr /* IWICMetadataQueryWriter */ queryWriter
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateQueryWriter_Proxy(THIS_PTR, ref metadataFormat, ref guidVendor, out queryWriter);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateQueryWriterFromReader(
                IntPtr THIS_PTR,
                SafeMILHandle /* IWICMetadataQueryReader */ queryReader,
                ref Guid guidVendor,
                out IntPtr /* IWICMetadataQueryWriter */ queryWriter
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICImagingFactory_CreateQueryWriterFromReader_Proxy(THIS_PTR, queryReader, ref guidVendor, out queryWriter);
        }

        internal static class WICComponentFactory
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateMetadataWriterFromReader(
                IntPtr pICodecFactory,
                SafeMILHandle pIMetadataReader,
                ref Guid guidVendor,
                out IntPtr metadataWriter
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentFactory_CreateMetadataWriterFromReader_Proxy(pICodecFactory, pIMetadataReader, ref guidVendor, out metadataWriter);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateQueryWriterFromBlockWriter(
                IntPtr pICodecFactory,
                IntPtr pIBlockWriter,
                ref IntPtr ppIQueryWriter
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICComponentFactory_CreateQueryWriterFromBlockWriter_Proxy(pICodecFactory, pIBlockWriter, ref ppIQueryWriter);
        }

        internal static class WICMetadataBlockReader
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ GetCount(
                IntPtr pIBlockReader,
                out UInt32 count
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataBlockReader_GetCount_Proxy(pIBlockReader, out count);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ GetReaderByIndex(
                IntPtr pIBlockReader,
                UInt32 index,
                out SafeMILHandle /* IWICMetadataReader* */ pIMetadataReader
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICMetadataBlockReader_GetReaderByIndex_Proxy(pIBlockReader, index, out pIMetadataReader);
        }

        internal static class WICPixelFormatInfo
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ GetBitsPerPixel(
                IntPtr /* IWICPixelFormatInfo */ pIPixelFormatInfo,
                out UInt32 uiBitsPerPixel
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPixelFormatInfo_GetBitsPerPixel_Proxy(pIPixelFormatInfo, out uiBitsPerPixel);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ GetChannelCount(
                IntPtr /* IWICPixelFormatInfo */ pIPixelFormatInfo,
                out UInt32 uiChannelCount
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPixelFormatInfo_GetChannelCount_Proxy(pIPixelFormatInfo, out uiChannelCount);

            // WPF NT: managed replacement of a native entry point.
            internal static unsafe int /*HRESULT*/ GetChannelMask(
                IntPtr /* IWICPixelFormatInfo */ pIPixelFormatInfo,
                UInt32 uiChannelIndex,
                UInt32 cbMaskBuffer,
                byte *pbMaskBuffer,
                out UInt32 cbActual
            ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICPixelFormatInfo_GetChannelMask_Proxy(pIPixelFormatInfo, uiChannelIndex, cbMaskBuffer, pbMaskBuffer, out cbActual);
        }

        internal static class WICBitmapClipper
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(
                System.Windows.Media.SafeMILHandle /* IWICBitmapClipper */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ source,
                ref Int32Rect prc) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapClipper_Initialize_Proxy(THIS_PTR, source, ref prc);
        }

        internal static class WICBitmapFlipRotator
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(
                System.Windows.Media.SafeMILHandle /* IWICBitmapFlipRotator */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ source,
                WICBitmapTransformOptions options) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapFlipRotator_Initialize_Proxy(THIS_PTR, source, options);
        }

        internal static class WICBitmapScaler
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(
                System.Windows.Media.SafeMILHandle /* IWICBitmapScaler */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ source,
                uint width,
                uint height,
                WICInterpolationMode mode) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapScaler_Initialize_Proxy(THIS_PTR, source, width, height, mode);
        }

        internal static class WICFormatConverter
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(
                System.Windows.Media.SafeMILHandle /* IWICFormatConverter */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ source,
                ref Guid dstFormat,
                DitherType dither,
                System.Windows.Media.SafeMILHandle /* IWICBitmapPalette */ bitmapPalette,
                double alphaThreshold,
                WICPaletteType paletteTranslate
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICFormatConverter_Initialize_Proxy(THIS_PTR, source, ref dstFormat, dither, bitmapPalette, alphaThreshold, paletteTranslate);
        }
        internal static class IWICColorContext
        {
            internal enum WICColorContextType : uint 
            {
                WICColorContextUninitialized  = 0,
                WICColorContextProfile        = 1,
                WICColorContextExifColorSpace = 2
            };
            
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ InitializeFromMemory(
                SafeMILHandle THIS_PTR,
                byte[] pbBuffer,
                uint cbBufferSize
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICColorContext_InitializeFromMemory_Proxy(THIS_PTR, pbBuffer, cbBufferSize);

            // We import the following functions from MilCore because WindowsCodecs does not have 
            // them built-in
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetProfileBytes(
                SafeMILHandle THIS_PTR,
                uint cbBuffer,
                /* inout */ byte[] pbBuffer,
                out uint pcbActual
                ) => global::MS.Internal.WpfNt.Interop.MilCore.IWICColorContext_GetProfileBytes_Proxy(THIS_PTR, cbBuffer, pbBuffer, out pcbActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetType(
                SafeMILHandle THIS_PTR,
                out WICColorContextType pType
                ) => global::MS.Internal.WpfNt.Interop.MilCore.IWICColorContext_GetType_Proxy(THIS_PTR, out pType);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetExifColorSpace(
                SafeMILHandle THIS_PTR,
                out uint pValue
                ) => global::MS.Internal.WpfNt.Interop.MilCore.IWICColorContext_GetExifColorSpace_Proxy(THIS_PTR, out pValue);
        }

        internal static class WICColorTransform
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Initialize(
                System.Windows.Media.SafeMILHandle /* IWICColorTransform */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IWICBitmapSource */ source,
                System.Windows.Media.SafeMILHandle /* IWICColorContext */ pIContextSource,
                System.Windows.Media.SafeMILHandle /* IWICColorContext */ pIContextDest,
                ref Guid pixelFmtDest
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICColorTransform_Initialize_Proxy(THIS_PTR, source, pIContextSource, pIContextDest, ref pixelFmtDest);
        }

        internal static class WICBitmap
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ Lock(
                System.Windows.Media.SafeMILHandle /* IWICBitmap */ THIS_PTR,
                ref Int32Rect prcLock,
                LockFlags flags,
                out SafeMILHandle /* IWICBitmapLock* */ ppILock) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmap_Lock_Proxy(THIS_PTR, ref prcLock, flags, out ppILock);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetResolution(
                System.Windows.Media.SafeMILHandle /* IWICBitmap */ THIS_PTR,
                double dpiX,
                double dpiY) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmap_SetResolution_Proxy(THIS_PTR, dpiX, dpiY);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ SetPalette(
                System.Windows.Media.SafeMILHandle /* IWICBitmap */ THIS_PTR,
                System.Windows.Media.SafeMILHandle /* IMILPalette */ pIPalette) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmap_SetPalette_Proxy(THIS_PTR, pIPalette);
        }

        internal static class WICBitmapLock
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetStride(
                SafeMILHandle /* IWICBitmapLock */ pILock,
                ref uint pcbStride
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapLock_GetStride_Proxy(pILock, ref pcbStride);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ GetDataPointer(
                SafeMILHandle /* IWICBitmapLock */ pILock,
                ref uint pcbBufferSize,
                ref IntPtr ppbData
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.IWICBitmapLock_GetDataPointer_STA_Proxy(pILock, ref pcbBufferSize, ref ppbData);
        }

        internal static class WICCodec
        {
            // When updating this value be sure to update milrender.h's version
            // Reserve the number by editing and resubmitting SDKVersion.txt
            internal const int WINCODEC_SDK_VERSION = 0x0236;

            // WPF NT: managed replacement of a native entry point.
            internal static int CreateImagingFactory(
                UInt32 SDKVersion,
                out IntPtr ppICodecFactory
                ) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICCreateImagingFactory_Proxy(SDKVersion, out ppICodecFactory);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ WICConvertBitmapSource(
                ref Guid dstPixelFormatGuid,
                SafeMILHandle /* IWICBitmapSource */ pISrc,
                out BitmapSourceSafeMILHandle /* IWICBitmapSource* */ ppIDst) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICConvertBitmapSource(ref dstPixelFormatGuid, pISrc, out ppIDst);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ WICSetEncoderFormat(
                SafeMILHandle /* IWICBitmapSource */ pSourceIn,
                SafeMILHandle /* IMILPalette */ pIPalette,
                SafeMILHandle /* IWICBitmapFrameEncode*  */ pIFrameEncode,
                out SafeMILHandle /* IWICBitmapSource**  */ ppSourceOut) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICSetEncoderFormat_Proxy(pSourceIn, pIPalette, pIFrameEncode, out ppSourceOut);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ WICMapGuidToShortName(
                ref Guid guid,
                uint cchName,
                StringBuilder wzName,
                ref uint pcchActual) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICMapGuidToShortName(ref guid, cchName, wzName, ref pcchActual);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ WICMapShortNameToGuid(
                String wzName,
                ref Guid guid) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICMapShortNameToGuid(wzName, ref guid);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateColorTransform(
                out BitmapSourceSafeMILHandle  /* IWICColorTransform */ ppWICColorTransform) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICCreateColorTransform_Proxy(out ppWICColorTransform);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateColorContext(
                IntPtr pICodecFactory,
                out System.Windows.Media.SafeMILHandle /* IWICColorContext */ ppColorContext) => global::MS.Internal.WpfNt.Interop.WindowsCodecs.WICCreateColorContext_Proxy(pICodecFactory, out ppColorContext);

            [DllImport("ole32.dll")]
            internal static extern int /* HRESULT */ CoInitialize(
                    IntPtr reserved);

            [DllImport("ole32.dll")]
            internal static extern void CoUninitialize();
}

        internal static class Mscms
        {
            [DllImport(DllImport.Mscms, EntryPoint = "CreateMultiProfileTransform")]
            internal static extern ColorTransformHandle /* HTRANSFORM */ CreateMultiProfileTransform(IntPtr[] /* PHPROFILE */ pahProfiles, UInt32 nProfiles, UInt32[] padwIntent, UInt32 nIntents, UInt32 dwFlags, UInt32 indexPreferredCMM);

            [DllImport(DllImport.Mscms, EntryPoint = "DeleteColorTransform", SetLastError = true)]
            internal static extern bool DeleteColorTransform(IntPtr /* HTRANSFORM */ hColorTransform);

            [DllImport(DllImport.Mscms, EntryPoint = "TranslateColors")]
            internal static extern int /* HRESULT */ TranslateColors(ColorTransformHandle /* HTRANSFORM */ hColorTransform, IntPtr paInputColors, UInt32 nColors, UInt32 ctInput, IntPtr paOutputColors, UInt32 ctOutput);

            [DllImport(DllImport.Mscms, EntryPoint = "OpenColorProfile")]
            internal static extern SafeProfileHandle /* HANDLE */ OpenColorProfile(ref MS.Win32.UnsafeNativeMethods.PROFILE pProfile, UInt32 dwDesiredAccess, UInt32 dwShareMode, UInt32 dwCreationMode);

            [DllImport(DllImport.Mscms, EntryPoint = "CloseColorProfile", SetLastError = true)]
            internal static extern bool CloseColorProfile(IntPtr /* HANDLE */ phProfile);

            [DllImport(DllImport.Mscms, EntryPoint = "GetColorProfileHeader", SetLastError = true)]
            internal static extern bool GetColorProfileHeader(SafeProfileHandle /* HANDLE */ phProfile, out MS.Win32.UnsafeNativeMethods.PROFILEHEADER pHeader);

            [DllImport(DllImport.Mscms, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern int /* HRESULT */ GetColorDirectory(IntPtr pMachineName, StringBuilder pBuffer, out uint pdwSize);

            [DllImport(DllImport.Mscms, CharSet = CharSet.Auto, BestFitMapping = false)]
            internal static extern int /* HRESULT */ GetStandardColorSpaceProfile(IntPtr pMachineName, uint dwProfileID, StringBuilder pProfileName, out uint pdwSize);

            [DllImport(DllImport.Mscms, EntryPoint = "GetColorProfileFromHandle", SetLastError = true)]
            internal static extern bool GetColorProfileFromHandle(SafeProfileHandle /* HANDLE */ hProfile, byte[] pBuffer, ref uint pdwSize);
        }

        internal static class MILFactory2
        {
            // WPF NT: managed replacement of a native entry point.
            internal static int CreateFactory(
                out IntPtr ppIFactory,
                UInt32 SDKVersion
                ) => global::MS.Internal.WpfNt.Interop.MilCore.MILCreateFactory(out ppIFactory, SDKVersion);

            // WPF NT: managed replacement of a native entry point.
            internal static int /*HRESULT*/ CreateMediaPlayer(
                IntPtr THIS_PTR,
                SafeMILHandle /* CEventProxy */ pEventProxy,
                bool canOpenAllMedia,
                out SafeMediaHandle /* IMILMedia */ ppMedia) => global::MS.Internal.WpfNt.Interop.MilCore.MILFactoryCreateMediaPlayer(THIS_PTR, pEventProxy, canOpenAllMedia, out ppMedia);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateBitmapRenderTarget(
                IntPtr THIS_PTR,
                UInt32 width,
                UInt32 height,
                PixelFormatEnum pixelFormatEnum,
                float dpiX,
                float dpiY,
                MILRTInitializationFlags dwFlags,
                out SafeMILHandle /* IMILRenderTargetBitmap */ ppIRenderTargetBitmap) => global::MS.Internal.WpfNt.Interop.MilCore.MILFactoryCreateBitmapRenderTarget(THIS_PTR, width, height, pixelFormatEnum, dpiX, dpiY, dwFlags, out ppIRenderTargetBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int /* HRESULT */ CreateBitmapRenderTargetForBitmap(
                IntPtr THIS_PTR,
                BitmapSourceSafeMILHandle /* IWICBitmap */ pIBitmap,
                out SafeMILHandle /* IMILRenderTargetBitmap */ ppIRenderTargetBitmap) => global::MS.Internal.WpfNt.Interop.MilCore.MILFactoryCreateSWRenderTargetForBitmap(THIS_PTR, pIBitmap, out ppIRenderTargetBitmap);
        }

        internal static class InteropDeviceBitmap
        {
            internal delegate void FrontBufferAvailableCallback(bool lost, uint version);
            
            // WPF NT: managed replacement of a native entry point.
            internal static int Create(
                IntPtr d3dResource,
                double dpiX,
                double dpiY,
                uint version,
                FrontBufferAvailableCallback pfnCallback,
                bool isSoftwareFallbackEnabled,
                out SafeMILHandle ppInteropDeviceBitmap,
                out uint pixelWidth,
                out uint pixelHeight
                ) => global::MS.Internal.WpfNt.Interop.MilCore.InteropDeviceBitmap_Create(d3dResource, dpiX, dpiY, version, pfnCallback, isSoftwareFallbackEnabled, out ppInteropDeviceBitmap, out pixelWidth, out pixelHeight);

            // WPF NT: managed replacement of a native entry point.
            internal static void Detach(
                SafeMILHandle pInteropDeviceBitmap
                ) => global::MS.Internal.WpfNt.Interop.MilCore.InteropDeviceBitmap_Detach(pInteropDeviceBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int AddDirtyRect(

                int x, 
                int y, 
                int w, 
                int h,
                SafeMILHandle pInteropDeviceBitmap
                ) => global::MS.Internal.WpfNt.Interop.MilCore.InteropDeviceBitmap_AddDirtyRect(x, y, w, h, pInteropDeviceBitmap);

            // WPF NT: managed replacement of a native entry point.
            internal static int GetAsSoftwareBitmap(SafeMILHandle pInteropDeviceBitmap, out BitmapSourceSafeMILHandle pIWICBitmapSource) => global::MS.Internal.WpfNt.Interop.MilCore.InteropDeviceBitmap_GetAsSoftwareBitmap(pInteropDeviceBitmap, out pIWICBitmapSource);
        }
    }
}

