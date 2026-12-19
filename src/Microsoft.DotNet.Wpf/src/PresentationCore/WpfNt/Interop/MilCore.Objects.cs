// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace MS.Internal.WpfNt.Interop
{
    // IUnknown-style reference counting for the managed stand-ins of native objects.
    internal static partial class MilCore
    {
        internal static uint MILAddRef(SafeMILHandle pIUnkown) => NativeObject.FromPointer(pIUnkown.DangerousGetHandle()).AddRef();

        internal static uint MILAddRef(SafeReversePInvokeWrapper pIUnknown) => NativeObject.FromPointer(pIUnknown.DangerousGetHandle()).AddRef();

        internal static int MILRelease(IntPtr pIUnkown)
        {
            if (pIUnkown != IntPtr.Zero)
            {
                NativeObject.FromPointer(pIUnkown).Release();
            }

            return HResult.Ok;
        }

        internal static int MILQueryInterface(IntPtr pIUnknown, ref Guid guid, out IntPtr ppvObject)
        {
            NativeObject result = NativeObject.FromPointer(pIUnknown).QueryInterface(guid);
            if (result is null)
            {
                ppvObject = IntPtr.Zero;
                return HResult.NoInterface;
            }

            result.AddRef();
            ppvObject = result.Pointer;
            return HResult.Ok;
        }

        internal static int MILQueryInterface(SafeMILHandle pIUnknown, ref Guid guid, out IntPtr ppvObject) =>
            MILQueryInterface(pIUnknown.DangerousGetHandle(), ref guid, out ppvObject);

        /// <summary>Creates a safe handle of type <typeparamref name="T"/> owning one reference to <paramref name="obj"/>.</summary>
        internal static T ToSafeHandle<T>(T handle, NativeObject obj) where T : SafeHandle
        {
            Marshal.InitHandle(handle, obj.Pointer);
            return handle;
        }
    }
}
