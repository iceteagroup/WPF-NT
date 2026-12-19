// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// Drags content out of a WPF NT window with OLE (<see cref="IPlatformWindow.DoDragDrop"/>, from WPF's
/// <c>DragDrop.DoDragDrop</c>): <c>DoDragDrop</c> with an <c>IDropSource</c> that raises WPF's
/// <c>QueryContinueDrag</c> and <c>GiveFeedback</c> and an <c>IDataObject</c> holding the content in Windows' formats
/// (<see cref="Formats"/>), both hand-made COM objects (vtables of unmanaged function pointers, no built-in COM interop:
/// trimming- and NativeAOT-safe). The shell's drag image helper (<c>IDragSourceHelper</c>) shows a thumbnail of an
/// image, or its default image, under the pointer; the data object keeps what the helper and drop targets store in it
/// (<c>SetData</c>).
/// </summary>
internal static unsafe class WindowsDragSource
{
    /// <summary>A format that marks data dragged out of WPF NT (the process id): targets read its named formats too.</summary>
    internal const string MarkerFormat = "WpfNt.DragSource";

    private const ushort CF_TEXT = 1;
    private const ushort CF_DIB = 8;
    private const ushort CF_UNICODETEXT = 13;
    private const ushort CF_HDROP = 15;
    private const ushort CF_DIBV5 = 17;

    private static readonly Guid s_iidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid s_iidDropSource = new("00000121-0000-0000-C000-000000000046");
    private static readonly Guid s_iidDataObject = new("0000010E-0000-0000-C000-000000000046");
    private static readonly Guid s_iidEnumFormatEtc = new("00000103-0000-0000-C000-000000000046");
    private static readonly Guid s_clsidDragDropHelper = new("4657278A-411B-11D2-839A-00C04FD918D0");
    private static readonly Guid s_iidDragSourceHelper = new("DE5BF786-477A-11D2-839D-00C04FD918D0");

    private static readonly IntPtr* s_dropSourceVtable = CreateDropSourceVtable();
    private static readonly IntPtr* s_dataObjectVtable = CreateDataObjectVtable();
    private static readonly IntPtr* s_enumVtable = CreateEnumVtable();

    /// <summary>
    /// Runs OLE's drag loop from <paramref name="window"/> until the content is dropped or the drag is canceled; returns
    /// the drop target's effect, or null when OLE is not available on this thread (WPF NT then drags between its own
    /// windows).
    /// </summary>
    internal static PlatformDragEffects? Run(WindowsWindow window, PlatformClipboardContent content, PlatformDragEffects allowed, IPlatformDragSource source)
    {
        if (!WindowsDropTargets.EnsureOle())
        {
            return null;
        }

        var data = new DragData(Formats(content));
        IntPtr dataObject = CreateDataObject(data);
        IntPtr dropSource = CreateComObject(s_dropSourceVtable, source);
        try
        {
            SetDragImage(window, content, dataObject);
            uint effect = 0;
            int hr = Ole32.DoDragDrop(dataObject, dropSource, (uint)allowed & 7, &effect);
            NativeWindow.ThrowPendingException();
            return hr == Ole32.DRAGDROP_S_DROP ? (PlatformDragEffects)(effect & 7) & allowed : PlatformDragEffects.None;
        }
        finally
        {
            Release(dropSource);
            Release(dataObject);
        }
    }

    /// <summary>
    /// The content in Windows' formats, preferred first: Unicode and ANSI text, CF_HTML, files (<c>CF_HDROP</c>, with
    /// "FileNameW"), links ("UniformResourceLocatorW"/"UniformResourceLocator", the text when there is none), images
    /// ("PNG", <c>CF_DIBV5</c>, <c>CF_DIB</c>), the named formats, and <see cref="MarkerFormat"/>. A standard format has
    /// its number and no name; a registered one its name.
    /// </summary>
    internal static List<(ushort Standard, string? Name, byte[] Data)> Formats(PlatformClipboardContent content)
    {
        var formats = new List<(ushort, string?, byte[])>();
        string? text = content.Text ?? (content.Uris is { Count: > 0 } links ? string.Join("\r\n", links) : null);
        if (text is not null)
        {
            formats.Add((CF_UNICODETEXT, null, Utf16Bytes(text)));
            formats.Add((CF_TEXT, null, AnsiBytes(text)));
        }

        if (content.Html is { } html)
        {
            formats.Add((0, "HTML Format", ClipboardFormats.EncodeHtml(html)));
        }

        if (content.Files is { Count: > 0 } files)
        {
            formats.Add((CF_HDROP, null, ClipboardFormats.EncodeFileDrop(files)));
            formats.Add((0, "FileNameW", Utf16Bytes(files[0])));
        }

        if (content.Uris is { Count: > 0 } uris)
        {
            formats.Add((0, "UniformResourceLocatorW", Utf16Bytes(uris[0])));
            formats.Add((0, "UniformResourceLocator", AnsiBytes(uris[0])));
        }

        if (content.Png is { } png)
        {
            formats.Add((0, "PNG", png));
            if (ClipboardFormats.PngToDibV5(png) is { } dibV5)
            {
                formats.Add((CF_DIBV5, null, dibV5));
                formats.Add((CF_DIB, null, ClipboardFormats.DibV5ToDib(dibV5)));
            }
        }

        if (content.CustomFormats is { } custom)
        {
            foreach (KeyValuePair<string, byte[]> format in custom)
            {
                if (format.Key is { Length: > 0 } && format.Value is not null && format.Key != MarkerFormat)
                {
                    formats.Add((0, format.Key, format.Value));
                }
            }
        }

        formats.Add((0, MarkerFormat, Utf16Bytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        return formats;
    }

    /// <summary>Creates the data object of a drag (a reference for the caller); exposed for tests.</summary>
    internal static IntPtr CreateDataObject(PlatformClipboardContent content) => CreateDataObject(new DragData(Formats(content)));

    private static IntPtr CreateDataObject(DragData data) => CreateComObject(s_dataObjectVtable, data);

    /// <summary>Releases a COM object (any).</summary>
    internal static void Release(IntPtr unknown)
    {
        if (unknown != IntPtr.Zero)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(IntPtr**)unknown)[2])(unknown);
        }
    }

    internal static byte[] Utf16Bytes(string text)
    {
        byte[] bytes = new byte[(text.Length + 1) * 2];
        Encoding.Unicode.GetBytes(text, bytes);
        return bytes;
    }

    // The system's ANSI code page (CF_TEXT), with a null character.
    private static byte[] AnsiBytes(string text)
    {
        if (!OperatingSystem.IsWindows() || text.Length == 0)
        {
            return Encoding.Latin1.GetBytes(text + "\0");
        }

        fixed (char* wide = text)
        {
            int length = Win32.WideCharToMultiByte(0, 0, wide, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
            byte[] bytes = new byte[length + 1];
            fixed (byte* multiByte = bytes)
            {
                Win32.WideCharToMultiByte(0, 0, wide, text.Length, multiByte, length, IntPtr.Zero, IntPtr.Zero);
            }

            return bytes;
        }
    }

    // The shell's drag image: a thumbnail of the dragged image, else its default image for the data (the window does
    // not answer DI_GETDRAGIMAGE). Optional: without the helper the cursors alone show the drag.
    private static void SetDragImage(WindowsWindow window, PlatformClipboardContent content, IntPtr dataObject)
    {
        if (Environment.GetEnvironmentVariable("WPFNT_DRAG_IMAGE") == "0")
        {
            return;
        }

        IntPtr helper = IntPtr.Zero;
        try
        {
            Guid clsid = s_clsidDragDropHelper, iid = s_iidDragSourceHelper;
            if (Ole32.CoCreateInstance(&clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, &iid, &helper) < 0 || helper == IntPtr.Zero)
            {
                return;
            }

            IntPtr* vtable = *(IntPtr**)helper;
            if (content.Png is { } png && Thumbnail(png) is { } image)
            {
                // InitializeFromBitmap (slot 3) owns the bitmap when it succeeds.
                if (((delegate* unmanaged[Stdcall]<IntPtr, Ole32.SHDRAGIMAGE*, IntPtr, int>)vtable[3])(helper, &image, dataObject) < 0)
                {
                    Win32.DeleteObject(image.Bitmap);
                }

                return;
            }

            // InitializeFromWindow (slot 4): the default image.
            Win32.GetCursorPos(out Win32.POINT point);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Win32.POINT*, IntPtr, int>)vtable[4])(helper, window.Hwnd, &point, dataObject);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine("WPF NT drag image: " + e.Message);
        }
        finally
        {
            Release(helper);
        }
    }

    // A thumbnail of at most 128 pixels as a 32-bit premultiplied bottom-up DIB section, the pointer at its center.
    private static Ole32.SHDRAGIMAGE? Thumbnail(byte[] png)
    {
        if (ClipboardFormats.DecodePng(png) is not (byte[] rgba, int width, int height) || width <= 0 || height <= 0)
        {
            return null;
        }

        double scale = Math.Min(1.0, 128.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        var header = new Win32.BITMAPINFOHEADER { BiSize = (uint)sizeof(Win32.BITMAPINFOHEADER), BiWidth = w, BiHeight = h, BiPlanes = 1, BiBitCount = 32 };
        void* bits;
        IntPtr bitmap = Win32.CreateDIBSection(IntPtr.Zero, &header, 0, &bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero || bits == null)
        {
            return null;
        }

        var pixels = new Span<byte>(bits, w * h * 4);
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(height - 1, (int)(y / scale));
            Span<byte> row = pixels.Slice((h - 1 - y) * w * 4, w * 4);
            for (int x = 0; x < w; x++)
            {
                int s = ((sy * width) + Math.Min(width - 1, (int)(x / scale))) * 4;
                int a = rgba[s + 3];
                row[x * 4] = (byte)(rgba[s + 2] * a / 255);
                row[(x * 4) + 1] = (byte)(rgba[s + 1] * a / 255);
                row[(x * 4) + 2] = (byte)(rgba[s] * a / 255);
                row[(x * 4) + 3] = (byte)a;
            }
        }

        return new Ole32.SHDRAGIMAGE { Width = w, Height = h, OffsetX = w / 2, OffsetY = h / 2, Bitmap = bitmap, ColorKey = 0xFFFFFFFF };
    }

    // --- COM objects: a vtable, a reference count and a handle to the managed state --------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct ComObject
    {
        public IntPtr* Vtable;
        public int RefCount;
        public IntPtr State;
    }

    private static IntPtr CreateComObject(IntPtr* vtable, object state)
    {
        var self = (ComObject*)NativeMemory.AllocZeroed((nuint)sizeof(ComObject));
        self->Vtable = vtable;
        self->RefCount = 1;
        self->State = GCHandle.ToIntPtr(GCHandle.Alloc(state));
        return (IntPtr)self;
    }

    private static T State<T>(ComObject* self) where T : class => (T)GCHandle.FromIntPtr(self->State).Target!;

    private static int QueryInterface(ComObject* self, Guid* iid, IntPtr* result, Guid own)
    {
        if (*iid == s_iidUnknown || *iid == own)
        {
            Interlocked.Increment(ref self->RefCount);
            *result = (IntPtr)self;
            return Ole32.Success;
        }

        *result = IntPtr.Zero;
        return Ole32.E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static uint AddRef(ComObject* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static uint ReleaseThunk(ComObject* self)
    {
        uint count = (uint)Interlocked.Decrement(ref self->RefCount);
        if (count == 0)
        {
            GCHandle.FromIntPtr(self->State).Free();
            NativeMemory.Free(self);
        }

        return count;
    }

    // --- IDropSource ------------------------------------------------------------------------------------------------

    private static IntPtr* CreateDropSourceVtable()
    {
        var vtable = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 5));
        vtable[0] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Guid*, IntPtr*, int>)&DropSourceQueryInterface;
        vtable[1] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&AddRef;
        vtable[2] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&ReleaseThunk;
        vtable[3] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, int, uint, int>)&QueryContinueDrag;
        vtable[4] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint, int>)&GiveFeedback;
        return vtable;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DropSourceQueryInterface(ComObject* self, Guid* iid, IntPtr* result) => QueryInterface(self, iid, result, s_iidDropSource);

    /// <summary>The answer of <c>IDropSource::QueryContinueDrag</c> for the application's decision.</summary>
    internal static int QueryContinueResult(PlatformDragContinuation next) => next switch
    {
        PlatformDragContinuation.Drop => Ole32.DRAGDROP_S_DROP,
        PlatformDragContinuation.Cancel => Ole32.DRAGDROP_S_CANCEL,
        _ => Ole32.Success,
    };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int QueryContinueDrag(ComObject* self, int escapePressed, uint keyState)
    {
        try
        {
            IPlatformDragSource source = State<IPlatformDragSource>(self);
            PlatformDragContinuation next = source.QueryContinueDrag(escapePressed != 0, WindowsDropTargets.Modifiers(keyState), (keyState & 0x1) != 0, (keyState & 0x10) != 0, (keyState & 0x2) != 0);
            return QueryContinueResult(next);
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.DRAGDROP_S_CANCEL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int GiveFeedback(ComObject* self, uint effect)
    {
        try
        {
            return State<IPlatformDragSource>(self).GiveFeedback((PlatformDragEffects)(effect & 7)) ? Ole32.Success : Ole32.DRAGDROP_S_USEDEFAULTCURSORS;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.DRAGDROP_S_USEDEFAULTCURSORS;
        }
    }

    // --- IDataObject ------------------------------------------------------------------------------------------------

    /// <summary>The formats of a dragged data object, and those drop targets and the drag image helper store in it.</summary>
    private sealed class DragData
    {
        private readonly List<(uint Format, byte[] Data)> _formats = new();

        internal DragData(List<(ushort Standard, string? Name, byte[] Data)> formats)
        {
            foreach ((ushort standard, string? name, byte[] data) in formats)
            {
                uint format = standard != 0 ? standard : Win32.RegisterClipboardFormat(name!);
                if (format != 0 && Find(format) < 0)
                {
                    _formats.Add((format, data));
                }
            }
        }

        internal int Count => _formats.Count;

        internal uint FormatAt(int index) => _formats[index].Format;

        internal byte[]? Get(uint format) => Find(format) is int index and >= 0 ? _formats[index].Data : null;

        internal void Set(uint format, byte[] data)
        {
            int index = Find(format);
            if (index >= 0)
            {
                _formats[index] = (format, data);
            }
            else
            {
                _formats.Add((format, data));
            }
        }

        internal uint[] Snapshot()
        {
            uint[] result = new uint[_formats.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = _formats[i].Format;
            }

            return result;
        }

        private int Find(uint format)
        {
            for (int i = 0; i < _formats.Count; i++)
            {
                if (_formats[i].Format == format)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    private static IntPtr* CreateDataObjectVtable()
    {
        var vtable = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 12));
        vtable[0] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Guid*, IntPtr*, int>)&DataObjectQueryInterface;
        vtable[1] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&AddRef;
        vtable[2] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&ReleaseThunk;
        vtable[3] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, Ole32.STGMEDIUM*, int>)&GetData;
        vtable[4] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, Ole32.STGMEDIUM*, int>)&GetDataHere;
        vtable[5] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, int>)&QueryGetData;
        vtable[6] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, Ole32.FORMATETC*, int>)&GetCanonicalFormatEtc;
        vtable[7] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, Ole32.STGMEDIUM*, int, int>)&SetData;
        vtable[8] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint, IntPtr*, int>)&EnumFormatEtc;
        vtable[9] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Ole32.FORMATETC*, uint, IntPtr, uint*, int>)&DAdvise;
        vtable[10] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint, int>)&DUnadvise;
        vtable[11] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, IntPtr*, int>)&EnumDAdvise;
        return vtable;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DataObjectQueryInterface(ComObject* self, Guid* iid, IntPtr* result) => QueryInterface(self, iid, result, s_iidDataObject);

    private static int Check(ComObject* self, Ole32.FORMATETC* format, out byte[]? data)
    {
        data = null;
        if (format == null)
        {
            return Ole32.E_INVALIDARG;
        }

        if ((format->Tymed & Ole32.TYMED_HGLOBAL) == 0)
        {
            return Ole32.DV_E_TYMED;
        }

        if (format->DwAspect != Ole32.DVASPECT_CONTENT)
        {
            return Ole32.DV_E_DVASPECT;
        }

        data = State<DragData>(self).Get(format->CfFormat);
        return data is null ? Ole32.DV_E_FORMATETC : Ole32.Success;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int GetData(ComObject* self, Ole32.FORMATETC* format, Ole32.STGMEDIUM* medium)
    {
        try
        {
            *medium = default;
            int hr = Check(self, format, out byte[]? data);
            if (hr != Ole32.Success)
            {
                return hr;
            }

            IntPtr handle = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)Math.Max(1, data!.Length));
            void* bytes = handle != IntPtr.Zero ? Win32.GlobalLock(handle) : null;
            if (bytes == null)
            {
                if (handle != IntPtr.Zero)
                {
                    Win32.GlobalFree(handle);
                }

                return Ole32.E_OUTOFMEMORY;
            }

            data.CopyTo(new Span<byte>(bytes, data.Length));
            Win32.GlobalUnlock(handle);
            medium->Tymed = Ole32.TYMED_HGLOBAL;
            medium->HGlobal = handle;
            medium->PUnkForRelease = IntPtr.Zero;
            return Ole32.Success;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.E_OUTOFMEMORY;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int GetDataHere(ComObject* self, Ole32.FORMATETC* format, Ole32.STGMEDIUM* medium) => Ole32.E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int QueryGetData(ComObject* self, Ole32.FORMATETC* format)
    {
        try
        {
            return Check(self, format, out _);
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.DV_E_FORMATETC;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int GetCanonicalFormatEtc(ComObject* self, Ole32.FORMATETC* format, Ole32.FORMATETC* result)
    {
        if (result != null)
        {
            *result = format != null ? *format : default;
            result->Ptd = IntPtr.Zero;
        }

        return Ole32.DATA_S_SAMEFORMATETC;
    }

    // Drop targets ("Performed DropEffect") and the drag image helper store formats: kept as bytes (HGLOBAL only).
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int SetData(ComObject* self, Ole32.FORMATETC* format, Ole32.STGMEDIUM* medium, int release)
    {
        try
        {
            if (format == null || medium == null)
            {
                return Ole32.E_INVALIDARG;
            }

            if (medium->Tymed != Ole32.TYMED_HGLOBAL || medium->HGlobal == IntPtr.Zero || format->DwAspect != Ole32.DVASPECT_CONTENT)
            {
                return Ole32.E_NOTIMPL;
            }

            void* bytes = Win32.GlobalLock(medium->HGlobal);
            if (bytes == null)
            {
                return Ole32.E_INVALIDARG;
            }

            byte[] data;
            try
            {
                data = new ReadOnlySpan<byte>(bytes, (int)Math.Min(Win32.GlobalSize(medium->HGlobal), int.MaxValue)).ToArray();
            }
            finally
            {
                Win32.GlobalUnlock(medium->HGlobal);
            }

            State<DragData>(self).Set(format->CfFormat, data);
            if (release != 0)
            {
                Ole32.ReleaseStgMedium(medium);
            }

            return Ole32.Success;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.E_OUTOFMEMORY;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumFormatEtc(ComObject* self, uint direction, IntPtr* result)
    {
        *result = IntPtr.Zero;
        if (direction != 1 /* DATADIR_GET */)
        {
            return Ole32.E_NOTIMPL;
        }

        try
        {
            *result = CreateComObject(s_enumVtable, new FormatEnumerator(State<DragData>(self).Snapshot()));
            return Ole32.Success;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            return Ole32.E_OUTOFMEMORY;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DAdvise(ComObject* self, Ole32.FORMATETC* format, uint flags, IntPtr sink, uint* connection) => Ole32.OLE_E_ADVISENOTSUPPORTED;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DUnadvise(ComObject* self, uint connection) => Ole32.OLE_E_ADVISENOTSUPPORTED;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumDAdvise(ComObject* self, IntPtr* result)
    {
        *result = IntPtr.Zero;
        return Ole32.OLE_E_ADVISENOTSUPPORTED;
    }

    // --- IEnumFORMATETC ---------------------------------------------------------------------------------------------

    private sealed class FormatEnumerator(uint[] formats)
    {
        internal uint[] Formats { get; } = formats;

        internal int Index { get; set; }
    }

    private static IntPtr* CreateEnumVtable()
    {
        var vtable = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 7));
        vtable[0] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, Guid*, IntPtr*, int>)&EnumQueryInterface;
        vtable[1] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&AddRef;
        vtable[2] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint>)&ReleaseThunk;
        vtable[3] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint, Ole32.FORMATETC*, uint*, int>)&EnumNext;
        vtable[4] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, uint, int>)&EnumSkip;
        vtable[5] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, int>)&EnumReset;
        vtable[6] = (IntPtr)(delegate* unmanaged[Stdcall]<ComObject*, IntPtr*, int>)&EnumClone;
        return vtable;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumQueryInterface(ComObject* self, Guid* iid, IntPtr* result) => QueryInterface(self, iid, result, s_iidEnumFormatEtc);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumNext(ComObject* self, uint count, Ole32.FORMATETC* formats, uint* fetched)
    {
        FormatEnumerator state = State<FormatEnumerator>(self);
        uint n = 0;
        while (n < count && state.Index < state.Formats.Length)
        {
            formats[n] = new Ole32.FORMATETC { CfFormat = (ushort)state.Formats[state.Index], DwAspect = Ole32.DVASPECT_CONTENT, Lindex = -1, Tymed = Ole32.TYMED_HGLOBAL };
            state.Index++;
            n++;
        }

        if (fetched != null)
        {
            *fetched = n;
        }

        return n == count ? Ole32.Success : Ole32.SuccessFalse;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumSkip(ComObject* self, uint count)
    {
        FormatEnumerator state = State<FormatEnumerator>(self);
        int target = (int)Math.Min((long)state.Index + count, state.Formats.Length);
        bool all = state.Index + (long)count <= state.Formats.Length;
        state.Index = target;
        return all ? Ole32.Success : Ole32.SuccessFalse;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumReset(ComObject* self)
    {
        State<FormatEnumerator>(self).Index = 0;
        return Ole32.Success;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int EnumClone(ComObject* self, IntPtr* result)
    {
        FormatEnumerator state = State<FormatEnumerator>(self);
        *result = CreateComObject(s_enumVtable, new FormatEnumerator(state.Formats) { Index = state.Index });
        return Ole32.Success;
    }
}
