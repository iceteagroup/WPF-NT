// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Windows.Native;

/// <summary>The OLE entry points of drag and drop (no built-in COM interop: interfaces are called through their vtables).</summary>
internal static unsafe partial class Ole32
{
    private const string Library = "ole32.dll";

    [StructLayout(LayoutKind.Sequential)]
    internal struct FORMATETC
    {
        public ushort CfFormat;
        public IntPtr Ptd;
        public uint DwAspect;
        public int Lindex;
        public uint Tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct STGMEDIUM
    {
        public uint Tymed;
        public IntPtr HGlobal;
        public IntPtr PUnkForRelease;
    }

    [LibraryImport(Library, EntryPoint = "OleInitialize")]
    internal static partial int OleInitialize(IntPtr reserved);

    [LibraryImport(Library, EntryPoint = "RegisterDragDrop")]
    internal static partial int RegisterDragDrop(IntPtr hwnd, IntPtr dropTarget);

    [LibraryImport(Library, EntryPoint = "RevokeDragDrop")]
    internal static partial int RevokeDragDrop(IntPtr hwnd);

    [LibraryImport(Library, EntryPoint = "ReleaseStgMedium")]
    internal static partial void ReleaseStgMedium(STGMEDIUM* medium);

    [LibraryImport(Library, EntryPoint = "DoDragDrop")]
    internal static partial int DoDragDrop(IntPtr dataObject, IntPtr dropSource, uint okEffects, uint* effect);

    [LibraryImport(Library, EntryPoint = "CoCreateInstance")]
    internal static partial int CoCreateInstance(Guid* clsid, IntPtr outer, uint context, Guid* iid, IntPtr* result);

    /// <summary>The drag image of a drag source (<c>SHDRAGIMAGE</c>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SHDRAGIMAGE
    {
        public int Width;
        public int Height;
        public int OffsetX;
        public int OffsetY;
        public IntPtr Bitmap;
        public uint ColorKey;
    }

    // HRESULTs of drag and drop and of data objects.
    internal const int Success = 0; // S_OK
    internal const int SuccessFalse = 1; // S_FALSE
    internal const int E_NOTIMPL = unchecked((int)0x80004001);
    internal const int E_NOINTERFACE = unchecked((int)0x80004002);
    internal const int E_INVALIDARG = unchecked((int)0x80070057);
    internal const int E_OUTOFMEMORY = unchecked((int)0x8007000E);
    internal const int DRAGDROP_S_DROP = 0x00040100;
    internal const int DRAGDROP_S_CANCEL = 0x00040101;
    internal const int DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    internal const int DATA_S_SAMEFORMATETC = 0x00040130;
    internal const int DV_E_FORMATETC = unchecked((int)0x80040064);
    internal const int DV_E_TYMED = unchecked((int)0x80040069);
    internal const int DV_E_DVASPECT = unchecked((int)0x8004006B);
    internal const int OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003);
    internal const uint TYMED_HGLOBAL = 1;
    internal const uint DVASPECT_CONTENT = 1;
}
