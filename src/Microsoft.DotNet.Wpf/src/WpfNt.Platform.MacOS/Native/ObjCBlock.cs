// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.MacOS.Native;

/// <summary>
/// Objective-C blocks without bindings (the WKWebView engine's completion handlers): calls blocks the system hands
/// over, and makes one-shot blocks whose <c>invoke</c> is an <c>UnmanagedCallersOnly</c> function. A made block is a
/// "global" block (copying it returns it unchanged), so its memory is the caller's: it is freed when the block runs
/// (<see cref="TakeState"/>).
/// </summary>
internal static unsafe class ObjCBlock
{
    private const int BlockIsGlobal = 1 << 28;

    private static nint s_globalBlockClass;
    private static BlockDescriptor* s_descriptor;
    private static delegate* unmanaged<nint, nint> s_blockCopy;
    private static delegate* unmanaged<nint, void> s_blockRelease;

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public BlockDescriptor* Descriptor;
        public nint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
    }

    private static void EnsureLoaded()
    {
        if (s_descriptor is not null)
        {
            return;
        }

        nint system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
        s_globalBlockClass = NativeLibrary.GetExport(system, "_NSConcreteGlobalBlock");
        s_blockCopy = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(system, "_Block_copy");
        s_blockRelease = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(system, "_Block_release");
        var descriptor = (BlockDescriptor*)NativeMemory.Alloc((nuint)sizeof(BlockDescriptor));
        descriptor->Reserved = 0;
        descriptor->Size = (nuint)sizeof(BlockLiteral);
        s_descriptor = descriptor;
    }

    /// <summary>Makes a one-shot block: <paramref name="invoke"/> receives the block first, then the block's arguments.</summary>
    internal static nint Create(void* invoke, object state)
    {
        EnsureLoaded();
        var block = (BlockLiteral*)NativeMemory.Alloc((nuint)sizeof(BlockLiteral));
        block->Isa = s_globalBlockClass;
        block->Flags = BlockIsGlobal;
        block->Reserved = 0;
        block->Invoke = (nint)invoke;
        block->Descriptor = s_descriptor;
        block->State = GCHandle.ToIntPtr(GCHandle.Alloc(state));
        return (nint)block;
    }

    /// <summary>In a made block's <c>invoke</c>: takes its state and frees the block.</summary>
    internal static object? TakeState(nint block)
    {
        var literal = (BlockLiteral*)block;
        GCHandle handle = GCHandle.FromIntPtr(literal->State);
        object? state = handle.Target;
        handle.Free();
        NativeMemory.Free(literal);
        return state;
    }

    /// <summary>Copies a block the system handed over, to call it later.</summary>
    internal static nint Copy(nint block)
    {
        EnsureLoaded();
        return s_blockCopy(block);
    }

    /// <summary>Releases a copied block.</summary>
    internal static void Release(nint block) => s_blockRelease(block);

    /// <summary>The <c>invoke</c> function of a block.</summary>
    internal static void* InvokeOf(nint block) => (void*)((BlockLiteral*)block)->Invoke;
}
