// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MS.Internal.WpfNt.Interop
{
    /// <summary>
    /// A managed object standing in for a native COM object of milcore or WIC. PresentationCore holds these as raw
    /// pointers (<see cref="IntPtr"/>, usually inside a <see cref="System.Windows.Media.SafeMILHandle"/>), sends them
    /// across the composition channel and releases them through <c>MILRelease</c>: the pointer is a
    /// <see cref="GCHandle"/> to this object, and the reference count follows COM rules.
    /// </summary>
    internal abstract class NativeObject
    {
        private readonly GCHandle _handle;
        private int _refCount = 1;

        protected NativeObject()
        {
            _handle = GCHandle.Alloc(this, GCHandleType.Normal);
        }

        /// <summary>Gets the pointer that represents this object (valid while the reference count is positive).</summary>
        internal IntPtr Pointer => GCHandle.ToIntPtr(_handle);

        /// <summary>Gets the object a pointer stands for.</summary>
        internal static NativeObject FromPointer(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
            {
                throw new ArgumentNullException(nameof(pointer));
            }

            return (NativeObject)GCHandle.FromIntPtr(pointer).Target!;
        }

        /// <summary>Gets the object a pointer stands for, as <typeparamref name="T"/>.</summary>
        internal static T FromPointer<T>(IntPtr pointer) where T : class
        {
            return FromPointer(pointer) as T ?? throw new InvalidCastException($"WPF NT: native object is not a {typeof(T).Name}.");
        }

        internal uint AddRef() => (uint)Interlocked.Increment(ref _refCount);

        internal uint Release()
        {
            int count = Interlocked.Decrement(ref _refCount);
            if (count == 0)
            {
                OnFinalRelease();
                _handle.Free();
            }

            return (uint)Math.Max(count, 0);
        }

        /// <summary>Returns this object if it implements the interface <paramref name="iid"/>, or <see langword="null"/>.</summary>
        internal virtual NativeObject QueryInterface(Guid iid) => this;

        /// <summary>Releases resources when the last reference goes away.</summary>
        protected virtual void OnFinalRelease()
        {
        }
    }

    internal static class HResult
    {
        internal const int Ok = 0;
        internal const int False = 1;
        internal const int NoInterface = unchecked((int)0x80004002);
        internal const int InvalidArgument = unchecked((int)0x80070057);
        internal const int Fail = unchecked((int)0x80004005);
        internal const int NotImplemented = unchecked((int)0x80004001);
        internal const int MalformedPacket = unchecked((int)0x88980400);
    }
}
