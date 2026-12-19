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
/// OLE drag and drop into WPF NT windows: each top-level window is registered (<c>RegisterDragDrop</c>) with an
/// <c>IDropTarget</c> written as a hand-made COM object (a vtable of unmanaged function pointers, no built-in COM
/// interop, so it works with trimming and NativeAOT). The dragged <c>IDataObject</c>'s files (<c>CF_HDROP</c>) and text
/// (<c>CF_UNICODETEXT</c>) are read through its vtable and reported as <see cref="FileDropEvent"/>s. OLE needs a
/// single-threaded apartment: windows of a thread where <c>OleInitialize</c> fails (an MTA thread) take no drops.
/// </summary>
internal sealed unsafe class WindowsDropTargets
{
    [ThreadStatic]
    private static int s_oleState; // 0 unknown, 1 initialized, 2 unavailable

    private static readonly Guid s_iidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid s_iidDropTarget = new("00000122-0000-0000-C000-000000000046");
    private static readonly IntPtr* s_vtable = CreateVtable();

    private readonly Dictionary<IntPtr, IntPtr> _targets = new();
    private readonly System.Threading.Lock _lock = new();

    /// <summary>Registers a window as a drop target (its thread).</summary>
    internal void Register(WindowsWindow window)
    {
        if (!EnsureOle())
        {
            return;
        }

        var target = (DropTarget*)NativeMemory.AllocZeroed((nuint)sizeof(DropTarget));
        target->Vtable = s_vtable;
        target->RefCount = 1;
        target->Window = GCHandle.ToIntPtr(GCHandle.Alloc(window, GCHandleType.Weak));
        if (Ole32.RegisterDragDrop(window.Hwnd, (IntPtr)target) != 0)
        {
            Release(target);
            return;
        }

        lock (_lock)
        {
            _targets[window.Handle] = (IntPtr)target;
        }
    }

    /// <summary>Revokes a window's registration (its thread, before it is destroyed).</summary>
    internal void Revoke(WindowsWindow window)
    {
        IntPtr target;
        lock (_lock)
        {
            if (!_targets.Remove(window.Handle, out target))
            {
                return;
            }
        }

        Ole32.RevokeDragDrop(window.Handle);
        Release((DropTarget*)target);
    }

    internal static bool EnsureOle()
    {
        if (s_oleState == 0)
        {
            int hr = Ole32.OleInitialize(IntPtr.Zero);
            s_oleState = hr >= 0 ? 1 : 2;
        }

        return s_oleState == 1;
    }

    /// <summary>
    /// Reads a dragged data object: files, text, HTML, a link and an image; and, when it was dragged out of WPF NT
    /// (<see cref="WindowsDragSource.MarkerFormat"/>), its other registered formats.
    /// </summary>
    internal static PlatformClipboardContent ReadContent(IntPtr dataObject, out bool fromWpfNt)
    {
        var content = new PlatformClipboardContent();
        fromWpfNt = false;
        if (dataObject == IntPtr.Zero)
        {
            return content;
        }

        if (GetData(dataObject, 15 /* CF_HDROP */) is { } drop && ClipboardFormats.DecodeFileDrop(drop) is { Count: > 0 } files)
        {
            content.Files = files;
        }

        if (GetData(dataObject, 13 /* CF_UNICODETEXT */) is { } unicode)
        {
            content.Text = Utf16(unicode);
        }

        if (GetData(dataObject, Registered("HTML Format")) is { } html)
        {
            content.Html = ClipboardFormats.DecodeHtml(html);
        }

        if (GetData(dataObject, Registered("UniformResourceLocatorW")) is { } url && Utf16(url) is { Length: > 0 } link)
        {
            content.Uris = new[] { link };
        }

        if (GetData(dataObject, Registered("PNG")) is { Length: > 0 } png)
        {
            content.Png = png;
        }
        else if ((GetData(dataObject, 17 /* CF_DIBV5 */) ?? GetData(dataObject, 8 /* CF_DIB */)) is { } dib)
        {
            content.Png = ClipboardFormats.DibToPng(dib);
        }

        fromWpfNt = GetData(dataObject, Registered(WindowsDragSource.MarkerFormat)) is not null;
        if (fromWpfNt)
        {
            content.CustomFormats = ReadNamedFormats(dataObject);
        }

        return content;
    }

    private static ushort Registered(string name) => (ushort)Win32.RegisterClipboardFormat(name);

    private static string Utf16(byte[] data)
    {
        string value = Encoding.Unicode.GetString(data, 0, data.Length & ~1);
        int nul = value.IndexOf('\0');
        return nul >= 0 ? value[..nul] : value;
    }

    // The registered formats of a data object (IDataObject::EnumFormatEtc, slot 8) that WPF NT does not share by kind.
    private static Dictionary<string, byte[]>? ReadNamedFormats(IntPtr dataObject)
    {
        IntPtr enumerator = IntPtr.Zero;
        var enumFormats = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*(IntPtr**)dataObject)[8];
        if (enumFormats(dataObject, 1 /* DATADIR_GET */, &enumerator) < 0 || enumerator == IntPtr.Zero)
        {
            return null;
        }

        Dictionary<string, byte[]>? result = null;
        try
        {
            var next = (delegate* unmanaged[Stdcall]<IntPtr, uint, Ole32.FORMATETC*, uint*, int>)(*(IntPtr**)enumerator)[3];
            Ole32.FORMATETC format;
            uint fetched;
            char* name = stackalloc char[256];
            for (int guard = 0; guard < 256 && next(enumerator, 1, &format, &fetched) == 0 && fetched == 1; guard++)
            {
                if (format.Ptd != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(format.Ptd);
                }

                if (format.CfFormat < 0xC000 || (format.Tymed & 1) == 0)
                {
                    continue;
                }

                int length = Win32.GetClipboardFormatName(format.CfFormat, name, 256);
                string formatName = length > 0 ? new string(name, 0, length) : string.Empty;
                if (formatName.Length == 0 || IsSharedFormat(formatName) || GetData(dataObject, format.CfFormat) is not { } data)
                {
                    continue;
                }

                (result ??= new Dictionary<string, byte[]>(StringComparer.Ordinal))[formatName] = data;
            }
        }
        finally
        {
            WindowsDragSource.Release(enumerator);
        }

        return result;
    }

    // Registered formats WPF NT shares by kind, or that the drag image helper and drop targets store.
    private static bool IsSharedFormat(string name) => name is "HTML Format" or "PNG" or "UniformResourceLocatorW" or "UniformResourceLocator" or "FileNameW"
        or "FileName" or WindowsDragSource.MarkerFormat or "DragImageBits" or "DragContext" or "DragSourceHelperFlags" or "DragWindow" or "IsShowingLayered"
        or "IsShowingText" or "IsComputingImage" or "UsingDefaultDragImage" or "DropDescription" or "DisableDragText" or "Shell IDList Array"
        or "Preferred DropEffect" or "Performed DropEffect" or "Paste Succeeded" or "Logical Performed DropEffect" or "TargetCLSID";

    // IDataObject::GetData (vtable slot 3) for an HGLOBAL.
    private static byte[]? GetData(IntPtr dataObject, ushort format)
    {
        if (format == 0)
        {
            return null;
        }

        var formatEtc = new Ole32.FORMATETC { CfFormat = format, DwAspect = 1, Lindex = -1, Tymed = 1 };
        Ole32.STGMEDIUM medium;
        var getData = (delegate* unmanaged[Stdcall]<IntPtr, Ole32.FORMATETC*, Ole32.STGMEDIUM*, int>)(*(IntPtr**)dataObject)[3];
        if (getData(dataObject, &formatEtc, &medium) < 0)
        {
            return null;
        }

        try
        {
            if (medium.Tymed != 1 || medium.HGlobal == IntPtr.Zero)
            {
                return null;
            }

            void* data = Win32.GlobalLock(medium.HGlobal);
            if (data == null)
            {
                return null;
            }

            try
            {
                return new ReadOnlySpan<byte>(data, (int)Math.Min(Win32.GlobalSize(medium.HGlobal), int.MaxValue)).ToArray();
            }
            finally
            {
                Win32.GlobalUnlock(medium.HGlobal);
            }
        }
        finally
        {
            Ole32.ReleaseStgMedium(&medium);
        }
    }

    /// <summary>The modifiers of OLE's key state (<c>MK_SHIFT</c>, <c>MK_CONTROL</c>, <c>MK_ALT</c>).</summary>
    internal static KeyModifiers Modifiers(uint keyState)
    {
        KeyModifiers result = KeyModifiers.None;
        if ((keyState & 0x4) != 0)
        {
            result |= KeyModifiers.Shift;
        }

        if ((keyState & 0x8) != 0)
        {
            result |= KeyModifiers.Control;
        }

        if ((keyState & 0x20) != 0)
        {
            result |= KeyModifiers.Alt;
        }

        return result;
    }

    /// <summary>
    /// The effect reported to the drag source: none when the target refused, else among the allowed effects copy
    /// (move with Shift alone, link with Control and Shift), as OLE targets choose by default.
    /// </summary>
    internal static uint Effect(bool accepted, uint allowed, uint keyState)
    {
        const uint Copy = 1, Move = 2, Link = 4;
        if (!accepted || allowed == 0)
        {
            return 0;
        }

        bool shift = (keyState & 0x4) != 0, control = (keyState & 0x8) != 0;
        uint wanted = shift && control ? Link : shift ? Move : Copy;
        if ((allowed & wanted) != 0)
        {
            return wanted;
        }

        return (allowed & Copy) != 0 ? Copy : (allowed & Move) != 0 ? Move : (allowed & Link) != 0 ? Link : 0;
    }

    private static IntPtr* CreateVtable()
    {
        var vtable = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 7));
        vtable[0] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, Guid*, IntPtr*, int>)&QueryInterface;
        vtable[1] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, uint>)&AddRef;
        vtable[2] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, uint>)&ReleaseThunk;
        vtable[3] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, IntPtr, uint, Win32.POINT, uint*, int>)&DragEnter;
        vtable[4] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, uint, Win32.POINT, uint*, int>)&DragOver;
        vtable[5] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, int>)&DragLeave;
        vtable[6] = (IntPtr)(delegate* unmanaged[Stdcall]<DropTarget*, IntPtr, uint, Win32.POINT, uint*, int>)&Drop;
        return vtable;
    }

    private static uint Release(DropTarget* target)
    {
        uint count = (uint)Interlocked.Decrement(ref target->RefCount);
        if (count == 0)
        {
            GCHandle.FromIntPtr(target->Window).Free();
            NativeMemory.Free(target);
        }

        return count;
    }

    private static WindowsWindow? Window(DropTarget* target) => GCHandle.FromIntPtr(target->Window).Target as WindowsWindow;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int QueryInterface(DropTarget* self, Guid* iid, IntPtr* result)
    {
        if (*iid == s_iidUnknown || *iid == s_iidDropTarget)
        {
            Interlocked.Increment(ref self->RefCount);
            *result = (IntPtr)self;
            return 0;
        }

        *result = IntPtr.Zero;
        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static uint AddRef(DropTarget* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static uint ReleaseThunk(DropTarget* self) => Release(self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DragEnter(DropTarget* self, IntPtr dataObject, uint keyState, Win32.POINT point, uint* effect)
    {
        try
        {
            PlatformClipboardContent content = ReadContent(dataObject, out bool fromWpfNt);
            self->HasData = !content.IsEmpty ? 1 : 0;
            self->FromWpfNt = fromWpfNt ? 1 : 0;
            self->Data = dataObject;
            uint chosen = Report(self, FileDropEventKind.Enter, keyState, point, *effect, content);
            *effect = self->HasData != 0 ? Effect(chosen != 0, chosen & *effect, keyState) : 0;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            *effect = 0;
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DragOver(DropTarget* self, uint keyState, Win32.POINT point, uint* effect)
    {
        try
        {
            uint chosen = Report(self, FileDropEventKind.Over, keyState, point, *effect, null);
            *effect = self->HasData != 0 ? Effect(chosen != 0, chosen & *effect, keyState) : 0;
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            *effect = 0;
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int DragLeave(DropTarget* self)
    {
        try
        {
            self->Data = IntPtr.Zero;
            Report(self, FileDropEventKind.Leave, 0, default, 0, null);
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int Drop(DropTarget* self, IntPtr dataObject, uint keyState, Win32.POINT point, uint* effect)
    {
        try
        {
            PlatformClipboardContent content = ReadContent(dataObject, out bool fromWpfNt);
            self->FromWpfNt = fromWpfNt ? 1 : 0;
            self->Data = IntPtr.Zero;
            uint chosen = Report(self, FileDropEventKind.Drop, keyState, point, *effect, content);
            *effect = Effect(chosen != 0, chosen & *effect, keyState);
        }
        catch (Exception e)
        {
            NativeWindow.KeepException(e);
            *effect = 0;
        }

        return 0;
    }

    // Reports a drag event to the window; returns the effects the element under the point chose (OLE's DROPEFFECT).
    // The allowed effects go to WPF for drags out of WPF NT (a DoDragDrop whose source chose them); other sources get
    // WPF NT's defaults (files copied or linked, text copied or moved).
    private static uint Report(DropTarget* self, FileDropEventKind kind, uint keyState, Win32.POINT screen, uint allowed, PlatformClipboardContent? content)
    {
        WindowsWindow? window = Window(self);
        if (window is null || window.Hwnd == IntPtr.Zero)
        {
            return 0;
        }

        Win32.POINT client = screen;
        Win32.ScreenToClient(window.Hwnd, ref client);
        PlatformDragEffects allowedEffects = self->FromWpfNt != 0 ? (PlatformDragEffects)(allowed & 7) : PlatformDragEffects.None;
        IReadOnlyList<string> files = content?.Files ?? Array.Empty<string>();
        var e = new FileDropEvent(kind, client.X, client.Y, files, Modifiers(keyState), content?.Text, allowedEffects, content);
        return (uint)window.Client.OnDragDrop(e) & 7;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DropTarget
    {
        public IntPtr* Vtable;
        public int RefCount;
        public int HasData;
        public int FromWpfNt;
        public IntPtr Window;
        public IntPtr Data;
    }
}
