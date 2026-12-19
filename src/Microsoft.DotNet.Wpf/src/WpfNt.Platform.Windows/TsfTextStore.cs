// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// Text input through the Text Services Framework: a window's TSF document (a thread manager per UI thread, a document
/// manager per top-level window associated with its focus, one context) whose text store is a hand-written COM object
/// (<c>ITextStoreACP</c>, <c>ITfContextOwnerCompositionSink</c>, <c>ITfTextEditSink</c> as vtables of unmanaged
/// function pointers; no built-in COM interop, so it is trimming- and NativeAOT-safe). The store is transitory: it holds
/// only the composition (<see cref="TsfDocument"/>), whose text, caret and clauses (from the input method's display
/// attributes) become WPF NT composition events shown in place; the input method's windows are placed at the caret
/// (<c>GetTextExt</c>). Without TSF (it cannot be created, or <c>WPFNT_TSF=0</c>) the window uses IMM32.
/// </summary>
internal sealed unsafe class TsfTextStore : IDisposable
{
    // Interfaces.
    private static readonly Guid s_iidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid s_iidTextStoreACP = new("28888fe3-c2a0-483a-a3ea-8cb1ce51ff3d");
    private static readonly Guid s_iidTextStoreACPSink = new("22d44c94-a419-4542-a272-ae26093ececf");
    private static readonly Guid s_iidTfContextOwnerCompositionSink = new("5F20AA40-B57A-4F34-96AB-3576F377CC79");
    private static readonly Guid s_iidTfTextEditSink = new("8127d409-ccd3-4683-967a-b43d5b482bf7");
    private static readonly Guid s_iidTfThreadMgr = new("aa80e801-2021-11d2-93e0-0060b067b86e");
    private static readonly Guid s_iidTfSource = new("4ea48a35-60ae-446f-8fd6-e6a8d82459f1");
    private static readonly Guid s_iidTfRangeACP = new("057a6296-029b-4154-b79a-0d461d4ea94c");
    private static readonly Guid s_iidTfContextOwnerCompositionServices = new("86462810-593b-4916-9764-19c08e9ce110");
    private static readonly Guid s_iidTfCategoryMgr = new("c3acefb5-f69d-4905-938f-fcadcf4be830");
    private static readonly Guid s_iidTfDisplayAttributeMgr = new("8ded7393-5db1-475c-9e71-a39111b0ff67");
    private static readonly Guid s_clsidThreadMgr = new("529A9E6B-6587-4F23-AB9E-9C7D683E3C50");
    private static readonly Guid s_clsidCategoryMgr = new("A4B544A1-438D-4B41-9325-869523E2D6C7");
    private static readonly Guid s_clsidDisplayAttributeMgr = new("3CE74DE4-53D3-4d74-8B83-431B3828BA53");
    private static readonly Guid s_propAttribute = new("34b45670-7526-11d2-a147-00105a2799b5");

    // HRESULTs and flags of text stores.
    private const int Ok = 0;
    private const int E_INVALIDARG = unchecked((int)0x80070057);
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_UNEXPECTED = unchecked((int)0x8000FFFF);
    private const int CONNECT_E_ADVISELIMIT = unchecked((int)0x80040201);
    private const int CONNECT_E_NOCONNECTION = unchecked((int)0x80040200);
    private const int TS_E_INVALIDPOS = unchecked((int)0x80040200);
    private const int TS_E_NOLOCK = unchecked((int)0x80040201);
    private const int TS_E_SYNCHRONOUS = unchecked((int)0x80040205);
    private const int TS_E_NOLAYOUT = unchecked((int)0x80040206);
    private const int TS_S_ASYNC = 0x00040300;
    private const uint TS_LF_SYNC = 0x1;
    private const uint TS_LF_READ = 0x2;
    private const uint TS_LF_READWRITE = 0x6;
    private const uint TS_SS_TRANSITORY = 0x4;
    private const uint TS_SS_NOHIDDENTEXT = 0x8;
    private const uint TS_AS_TEXT_CHANGE = 0x1;
    private const uint TS_AS_SEL_CHANGE = 0x2;
    private const uint TS_AS_LAYOUT_CHANGE = 0x4;
    private const uint TS_IAS_NOQUERY = 0x1;
    private const uint TS_IAS_QUERYONLY = 0x2;
    private const uint TS_DEFAULT_SELECTION = 0xFFFFFFFF;
    private const int TS_AE_END = 2;
    private const int TS_LC_CHANGE = 1;
    private const int ViewCookie = 1;

    private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_TRACE_IME") is not null;
    private static readonly IntPtr* s_storeVtable = CreateStoreVtable();
    private static readonly IntPtr* s_compositionVtable = CreateCompositionVtable();
    private static readonly IntPtr* s_editVtable = CreateEditVtable();

    [ThreadStatic]
    private static ThreadState? s_thread;

    private readonly WindowsWindow _window;
    private readonly TsfDocument _document = new();
    private readonly Store* _store;
    private IntPtr _documentMgr;
    private IntPtr _context;
    private uint _editSinkCookie = uint.MaxValue;
    private IntPtr _sink;
    private uint _sinkMask;
    private uint _lockFlags;
    private uint _pendingLock;
    private bool _suppress;
    private PixelRect _area;
    private bool _hasArea;

    private TsfTextStore(WindowsWindow window)
    {
        _window = window;
        _store = (Store*)NativeMemory.AllocZeroed((nuint)sizeof(Store));
        _store->StoreVtable = s_storeVtable;
        _store->CompositionVtable = s_compositionVtable;
        _store->EditVtable = s_editVtable;
        _store->RefCount = 1;
        _store->Owner = GCHandle.ToIntPtr(GCHandle.Alloc(this, GCHandleType.Weak));
    }

    /// <summary>Gets whether TSF is used on this thread (false: IMM32).</summary>
    internal static bool Enabled => Environment.GetEnvironmentVariable("WPFNT_TSF") != "0";

    /// <summary>Gets whether the input method has a composition WPF was told of.</summary>
    internal bool Composing => _document.ComposingReported;

    // The COM object: three interface pointers (each a vtable pointer) on one reference count.
    [StructLayout(LayoutKind.Sequential)]
    private struct Store
    {
        public IntPtr* StoreVtable;
        public IntPtr* CompositionVtable;
        public IntPtr* EditVtable;
        public int RefCount;
        public IntPtr Owner;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TS_STATUS
    {
        public uint DynamicFlags;
        public uint StaticFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TS_SELECTION_ACP
    {
        public int Start;
        public int End;
        public int ActiveSelEnd;
        public int InterimChar;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TS_TEXTCHANGE
    {
        public int Start;
        public int OldEnd;
        public int NewEnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TS_RUNINFO
    {
        public uint Count;
        public int Type;
    }

    // Per UI thread: the activated thread manager and the managers of display attributes.
    private sealed class ThreadState
    {
        public IntPtr ThreadMgr;
        public uint ClientId;
        public IntPtr CategoryMgr;
        public IntPtr DisplayAttributeMgr;
        public bool Failed;
    }

    /// <summary>Creates the TSF document of a top-level window, or null when TSF is not available (IMM32 is used).</summary>
    internal static TsfTextStore? Create(WindowsWindow window)
    {
        if (!Enabled || !WindowsDropTargets.EnsureOle())
        {
            return null;
        }

        ThreadState thread = s_thread ??= new ThreadState();
        if (thread.Failed)
        {
            return null;
        }

        if (thread.ThreadMgr == IntPtr.Zero)
        {
            IntPtr threadMgr;
            Guid clsid = s_clsidThreadMgr, iid = s_iidTfThreadMgr;
            uint clientId = 0;
            if (Ole32.CoCreateInstance(&clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, &iid, &threadMgr) < 0 || threadMgr == IntPtr.Zero)
            {
                thread.Failed = true;
                return null;
            }

            // ITfThreadMgr::Activate: the input methods of the thread talk to TSF documents from now on.
            if (Call(threadMgr, 3, &clientId) < 0)
            {
                Release(threadMgr);
                thread.Failed = true;
                return null;
            }

            thread.ThreadMgr = threadMgr;
            thread.ClientId = clientId;
            clsid = s_clsidCategoryMgr;
            iid = s_iidTfCategoryMgr;
            IntPtr categoryMgr;
            if (Ole32.CoCreateInstance(&clsid, IntPtr.Zero, 1, &iid, &categoryMgr) >= 0)
            {
                thread.CategoryMgr = categoryMgr;
            }

            clsid = s_clsidDisplayAttributeMgr;
            iid = s_iidTfDisplayAttributeMgr;
            IntPtr displayAttributeMgr;
            if (Ole32.CoCreateInstance(&clsid, IntPtr.Zero, 1, &iid, &displayAttributeMgr) >= 0)
            {
                thread.DisplayAttributeMgr = displayAttributeMgr;
            }

            Trace($"thread manager activated, client {clientId}");
        }

        var store = new TsfTextStore(window);
        if (!store.Attach(thread))
        {
            store.Dispose();
            return null;
        }

        return store;
    }

    // ITfThreadMgr::CreateDocumentMgr, ITfDocumentMgr::CreateContext and Push, ITfSource::AdviseSink(ITfTextEditSink),
    // ITfThreadMgr::AssociateFocus(window).
    private bool Attach(ThreadState thread)
    {
        IntPtr documentMgr;
        if (Call(thread.ThreadMgr, 5, &documentMgr) < 0)
        {
            return false;
        }

        _documentMgr = documentMgr;
        IntPtr context;
        uint editCookie;
        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, IntPtr*, uint*, int>)Slot(_documentMgr, 3))(_documentMgr, thread.ClientId, 0, (IntPtr)(&_store->StoreVtable), &context, &editCookie) < 0)
        {
            return false;
        }

        _context = context;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(_documentMgr, 4))(_documentMgr, _context) < 0)
        {
            return false;
        }

        IntPtr source;
        if (QueryInterface(_context, s_iidTfSource, &source))
        {
            Guid iid = s_iidTfTextEditSink;
            uint cookie;
            if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr, uint*, int>)Slot(source, 3))(source, &iid, (IntPtr)(&_store->EditVtable), &cookie) >= 0)
            {
                _editSinkCookie = cookie;
            }

            Release(source);
        }

        IntPtr previous;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(thread.ThreadMgr, 9))(thread.ThreadMgr, _window.Hwnd, _documentMgr, &previous) >= 0 && previous != IntPtr.Zero)
        {
            Release(previous);
        }

        // The window may already have the focus: AssociateFocus applies at the next focus change.
        if (Win32.GetFocus() == _window.Hwnd)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(thread.ThreadMgr, 8))(thread.ThreadMgr, _documentMgr);
        }

        Trace($"document for window {_window.Hwnd} (edit sink {(_editSinkCookie != uint.MaxValue ? "advised" : "none")})");
        return true;
    }

    public void Dispose()
    {
        ThreadState? thread = s_thread;
        if (_context != IntPtr.Zero)
        {
            IntPtr source;
            if (_editSinkCookie != uint.MaxValue && QueryInterface(_context, s_iidTfSource, &source))
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(source, 4))(source, _editSinkCookie);
                Release(source);
            }
        }

        if (_documentMgr != IntPtr.Zero)
        {
            if (thread?.ThreadMgr is { } threadMgr && threadMgr != IntPtr.Zero && _window.Hwnd != IntPtr.Zero)
            {
                IntPtr previous;
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(threadMgr, 9))(threadMgr, _window.Hwnd, IntPtr.Zero, &previous) >= 0 && previous != IntPtr.Zero)
                {
                    Release(previous);
                }
            }

            // ITfDocumentMgr::Pop(TF_POPF_ALL).
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(_documentMgr, 5))(_documentMgr, 1);
        }

        if (_context != IntPtr.Zero)
        {
            Release(_context);
            _context = IntPtr.Zero;
        }

        if (_documentMgr != IntPtr.Zero)
        {
            Release(_documentMgr);
            _documentMgr = IntPtr.Zero;
        }

        if (_sink != IntPtr.Zero)
        {
            Release(_sink);
            _sink = IntPtr.Zero;
        }

        ReleaseStore(_store);
    }

    /// <summary>The caret or composition moved (client device pixels): the input method places its windows there.</summary>
    internal void SetArea(PixelRect area)
    {
        if (_hasArea && area == _area)
        {
            return;
        }

        _area = area;
        _hasArea = true;
        if (_sink != IntPtr.Zero && (_sinkMask & TS_AS_LAYOUT_CHANGE) != 0 && _lockFlags == 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, int, uint, int>)Slot(_sink, 5))(_sink, TS_LC_CHANGE, ViewCookie);
        }
    }

    /// <summary>
    /// The application ended the composition (WPF keeps its text as shown): the input method finishes it
    /// (<c>ITfContextOwnerCompositionServices::TerminateComposition</c>) and what it reports meanwhile is dropped.
    /// </summary>
    internal void EndComposition()
    {
        if (_context == IntPtr.Zero)
        {
            return;
        }

        _suppress = true;
        try
        {
            IntPtr services;
            if (QueryInterface(_context, s_iidTfContextOwnerCompositionServices, &services))
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(services, 7))(services, IntPtr.Zero);
                Release(services);
            }
        }
        finally
        {
            _suppress = false;
        }

        ResetDocument();
    }

    // Empties the document and tells the input method (no lock is held: the application changes its document).
    private void ResetDocument()
    {
        int oldLength = _document.Length;
        _document.Reset();
        NotifyReset(oldLength);
    }

    private void NotifyReset(int oldLength)
    {
        if (_sink == IntPtr.Zero || _lockFlags != 0)
        {
            return;
        }

        if ((_sinkMask & TS_AS_SEL_CHANGE) != 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(_sink, 4))(_sink);
        }

        if ((_sinkMask & TS_AS_TEXT_CHANGE) != 0 && oldLength > 0)
        {
            var change = new TS_TEXTCHANGE { Start = 0, OldEnd = oldLength, NewEnd = 0 };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, TS_TEXTCHANGE*, int>)Slot(_sink, 3))(_sink, 0, &change);
        }
    }

    // After a lock: the edits become composition events.
    private void Flush()
    {
        List<CompositionEvent> events = _document.Flush(out bool reset, out int oldLength);
        if (!_suppress)
        {
            foreach (CompositionEvent e in events)
            {
                Trace($"{e.Kind} '{e.Text}' caret {e.Caret} clauses {(e.Clauses is null ? "-" : string.Join(",", e.Clauses))}");
                _window.Client.OnComposition(e);
            }
        }

        if (reset)
        {
            NotifyReset(oldLength);
        }
    }

    // The composition's display attributes (ITfTextEditSink::OnEndEdit, with the session's read-only cookie): the
    // s_propAttribute property's ranges, their atoms' GUIDs (ITfCategoryMgr) and attributes
    // (ITfDisplayAttributeMgr), as clauses.
    private void ReadAttributes(IntPtr context, uint editCookie)
    {
        ThreadState? thread = s_thread;
        if (!_document.InComposition || thread is null || thread.CategoryMgr == IntPtr.Zero || thread.DisplayAttributeMgr == IntPtr.Zero)
        {
            return;
        }

        IntPtr property;
        Guid propertyGuid = s_propAttribute;
        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(context, 12))(context, &propertyGuid, &property) < 0)
        {
            return;
        }

        var ranges = new List<(int, int, int)>();
        try
        {
            IntPtr enumRanges;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, int>)Slot(property, 4))(property, editCookie, &enumRanges, IntPtr.Zero) < 0)
            {
                return;
            }

            try
            {
                while (true)
                {
                    IntPtr range;
                    uint fetched = 0;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, uint*, int>)Slot(enumRanges, 4))(enumRanges, 1, &range, &fetched) != Ok || fetched == 0)
                    {
                        break;
                    }

                    try
                    {
                        if (Extent(range) is not { } extent)
                        {
                            continue;
                        }

                        // A VARIANT (16 bytes on 32-bit, 24 on 64-bit) holding the attribute's GUID atom (VT_I4).
                        byte* variant = stackalloc byte[24];
                        new Span<byte>(variant, 24).Clear();
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, byte*, int>)Slot(property, 5))(property, editCookie, range, variant) < 0 || *(ushort*)variant != 3 /* VT_I4 */)
                        {
                            continue;
                        }

                        uint atom = *(uint*)(variant + 8);
                        if (Attribute(thread, atom) is { } attribute)
                        {
                            ranges.Add((extent.Start, extent.Length, attribute));
                        }
                    }
                    finally
                    {
                        Release(range);
                    }
                }
            }
            finally
            {
                Release(enumRanges);
            }
        }
        finally
        {
            Release(property);
        }

        _document.SetAttributes(ranges);
    }

    private static int? Attribute(ThreadState thread, uint atom)
    {
        Guid guid;
        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, int>)Slot(thread.CategoryMgr, 15))(thread.CategoryMgr, atom, &guid) < 0)
        {
            return null;
        }

        IntPtr info;
        Guid clsid;
        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, Guid*, int>)Slot(thread.DisplayAttributeMgr, 5))(thread.DisplayAttributeMgr, &guid, &info, &clsid) < 0 || info == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            // TF_DISPLAYATTRIBUTE: three TF_DA_COLORs (8 bytes), the line style and bold line (4 + 4); bAttr at 32.
            byte* attribute = stackalloc byte[40];
            if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(info, 5))(info, attribute) < 0)
            {
                return null;
            }

            return *(int*)(attribute + 32);
        }
        finally
        {
            Release(info);
        }
    }

    // ITfRangeACP::GetExtent of a range.
    private static (int Start, int Length)? Extent(IntPtr range)
    {
        IntPtr acp;
        if (range == IntPtr.Zero || !QueryInterface(range, s_iidTfRangeACP, &acp))
        {
            return null;
        }

        try
        {
            int start, length;
            return ((delegate* unmanaged[Stdcall]<IntPtr, int*, int*, int>)Slot(acp, 25))(acp, &start, &length) >= 0 ? (start, length) : null;
        }
        finally
        {
            Release(acp);
        }
    }

    // The composition view's range (ITfCompositionView::GetRange).
    private static (int Start, int Length)? ViewExtent(IntPtr view, IntPtr range)
    {
        if (range != IntPtr.Zero)
        {
            return Extent(range);
        }

        IntPtr viewRange;
        if (view == IntPtr.Zero || ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(view, 4))(view, &viewRange) < 0)
        {
            return null;
        }

        try
        {
            return Extent(viewRange);
        }
        finally
        {
            Release(viewRange);
        }
    }

    // Screen rectangle of the composition: the caret area WPF gave (client device pixels).
    private Win32.RECT TextRect()
    {
        PixelPoint origin = _window.ScreenPosition;
        if (!_hasArea)
        {
            return new Win32.RECT { Left = origin.X, Top = origin.Y, Right = origin.X + 1, Bottom = origin.Y + 1 };
        }

        return new Win32.RECT
        {
            Left = origin.X + _area.X,
            Top = origin.Y + _area.Y,
            Right = origin.X + _area.X + Math.Max(1, _area.Width),
            Bottom = origin.Y + _area.Y + Math.Max(1, _area.Height),
        };
    }

    private static void Trace(string message)
    {
        if (s_trace)
        {
            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine("WPF NT TSF: " + message);
        }
    }

    // COM helpers: calls through vtables.
    private static IntPtr Slot(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

    private static int Call(IntPtr obj, int index, void* argument) => ((delegate* unmanaged[Stdcall]<IntPtr, void*, int>)Slot(obj, index))(obj, argument);

    private static uint Release(IntPtr obj) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 2))(obj);

    private static uint AddRef(IntPtr obj) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 1))(obj);

    private static bool QueryInterface(IntPtr obj, Guid iid, IntPtr* result)
    {
        *result = IntPtr.Zero;
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(obj, 0))(obj, &iid, result) >= 0 && *result != IntPtr.Zero;
    }

    // The object behind an interface pointer: each interface is one pointer-sized slot of Store.
    private static Store* FromStore(IntPtr* self) => (Store*)self;

    private static Store* FromComposition(IntPtr* self) => (Store*)((byte*)self - sizeof(IntPtr));

    private static Store* FromEdit(IntPtr* self) => (Store*)((byte*)self - (2 * sizeof(IntPtr)));

    private static TsfTextStore? Owner(Store* store) => GCHandle.FromIntPtr(store->Owner).Target as TsfTextStore;

    private static uint ReleaseStore(Store* store)
    {
        uint count = (uint)Interlocked.Decrement(ref store->RefCount);
        if (count == 0)
        {
            GCHandle.FromIntPtr(store->Owner).Free();
            NativeMemory.Free(store);
        }

        return count;
    }

    private static int QueryStore(Store* store, Guid* iid, IntPtr* result)
    {
        if (*iid == s_iidUnknown || *iid == s_iidTextStoreACP)
        {
            *result = (IntPtr)(&store->StoreVtable);
        }
        else if (*iid == s_iidTfContextOwnerCompositionSink)
        {
            *result = (IntPtr)(&store->CompositionVtable);
        }
        else if (*iid == s_iidTfTextEditSink)
        {
            *result = (IntPtr)(&store->EditVtable);
        }
        else
        {
            *result = IntPtr.Zero;
            return E_NOINTERFACE;
        }

        Interlocked.Increment(ref store->RefCount);
        return Ok;
    }

    // A text store method: the owner, or an error when it is gone; exceptions become E_UNEXPECTED.
    private static int Guard(IntPtr* self, Func<TsfTextStore, int> body)
    {
        try
        {
            return Owner(FromStore(self)) is { } owner ? body(owner) : E_UNEXPECTED;
        }
        catch (Exception e)
        {
            Trace("text store failed: " + e);
            return E_UNEXPECTED;
        }
    }

    private bool CanRead => (_lockFlags & TS_LF_READ) != 0;

    private bool CanWrite => (_lockFlags & TS_LF_READWRITE) == TS_LF_READWRITE;

    // ITextStoreACP.
    private static IntPtr* CreateStoreVtable()
    {
        var v = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 29));
        v[0] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, Guid*, IntPtr*, int>)&StoreQueryInterface;
        v[1] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&StoreAddRef;
        v[2] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&StoreRelease;
        v[3] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, Guid*, IntPtr, uint, int>)&AdviseSink;
        v[4] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, IntPtr, int>)&UnadviseSink;
        v[5] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, int*, int>)&RequestLock;
        v[6] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, TS_STATUS*, int>)&GetStatus;
        v[7] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, int, uint, int*, int*, int>)&QueryInsert;
        v[8] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, uint, TS_SELECTION_ACP*, uint*, int>)&GetSelection;
        v[9] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, TS_SELECTION_ACP*, int>)&SetSelection;
        v[10] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, int, char*, uint, uint*, TS_RUNINFO*, uint, uint*, int*, int>)&GetText;
        v[11] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, int, int, char*, uint, TS_TEXTCHANGE*, int>)&SetText;
        v[12] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, int, IntPtr*, int>)&GetFormattedText;
        v[13] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, Guid*, Guid*, IntPtr*, int>)&GetEmbedded;
        v[14] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, Guid*, IntPtr, int*, int>)&QueryInsertEmbedded;
        v[15] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, int, int, IntPtr, TS_TEXTCHANGE*, int>)&InsertEmbedded;
        v[16] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, char*, uint, int*, int*, TS_TEXTCHANGE*, int>)&InsertTextAtSelection;
        v[17] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, IntPtr, int*, int*, TS_TEXTCHANGE*, int>)&InsertEmbeddedAtSelection;
        v[18] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, uint, Guid*, int>)&RequestSupportedAttrs;
        v[19] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, uint, Guid*, uint, int>)&RequestAttrsAtPosition;
        v[20] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, uint, Guid*, uint, int>)&RequestAttrsAtPosition;
        v[21] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, int, uint, Guid*, uint, int*, int*, int*, int>)&FindNextAttrTransition;
        v[22] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint, IntPtr, uint*, int>)&RetrieveRequestedAttrs;
        v[23] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int*, int>)&GetEndACP;
        v[24] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int*, int>)&GetActiveView;
        v[25] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, Win32.POINT*, uint, int*, int>)&GetACPFromPoint;
        v[26] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, int, int, Win32.RECT*, int*, int>)&GetTextExt;
        v[27] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, Win32.RECT*, int>)&GetScreenExt;
        v[28] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, int, IntPtr*, int>)&GetWnd;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int StoreQueryInterface(IntPtr* self, Guid* iid, IntPtr* result) => QueryStore(FromStore(self), iid, result);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint StoreAddRef(IntPtr* self) => (uint)Interlocked.Increment(ref FromStore(self)->RefCount);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint StoreRelease(IntPtr* self) => ReleaseStore(FromStore(self));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int AdviseSink(IntPtr* self, Guid* iid, IntPtr unknown, uint mask)
    {
        Guid riid = *iid;
        return Guard(self, owner =>
        {
            if (riid != s_iidTextStoreACPSink || unknown == IntPtr.Zero)
            {
                return E_INVALIDARG;
            }

            IntPtr sink;
            if (!QueryInterface(unknown, s_iidTextStoreACPSink, &sink))
            {
                return E_NOINTERFACE;
            }

            if (owner._sink != IntPtr.Zero)
            {
                bool same = owner._sink == sink;
                Release(sink);
                if (!same)
                {
                    return CONNECT_E_ADVISELIMIT;
                }

                owner._sinkMask = mask;
                return Ok;
            }

            owner._sink = sink;
            owner._sinkMask = mask;
            return Ok;
        });
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int UnadviseSink(IntPtr* self, IntPtr unknown) => Guard(self, owner =>
    {
        if (owner._sink == IntPtr.Zero)
        {
            return CONNECT_E_NOCONNECTION;
        }

        Release(owner._sink);
        owner._sink = IntPtr.Zero;
        owner._sinkMask = 0;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int RequestLock(IntPtr* self, uint flags, int* session)
    {
        try
        {
            if (Owner(FromStore(self)) is not { } owner || owner._sink == IntPtr.Zero)
            {
                *session = E_UNEXPECTED;
                return E_UNEXPECTED;
            }

            *session = owner.Lock(flags);
            return Ok;
        }
        catch (Exception e)
        {
            Trace("lock failed: " + e);
            *session = E_UNEXPECTED;
            return E_UNEXPECTED;
        }
    }

    // A lock: granted now (OnLockGranted) unless one is held; an asynchronous request is granted after it.
    private int Lock(uint flags)
    {
        if (_lockFlags != 0)
        {
            if ((flags & TS_LF_SYNC) != 0)
            {
                return TS_E_SYNCHRONOUS;
            }

            _pendingLock |= flags & TS_LF_READWRITE;
            return TS_S_ASYNC;
        }

        int result = Grant(flags & TS_LF_READWRITE);
        while (_pendingLock != 0)
        {
            uint pending = _pendingLock;
            _pendingLock = 0;
            Grant(pending);
        }

        return result;
    }

    private int Grant(uint flags)
    {
        _lockFlags = flags;
        int result;
        try
        {
            result = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(_sink, 8))(_sink, flags);
        }
        finally
        {
            _lockFlags = 0;
        }

        if ((flags & TS_LF_READWRITE) == TS_LF_READWRITE)
        {
            Flush();
        }

        return result;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetStatus(IntPtr* self, TS_STATUS* status)
    {
        status->DynamicFlags = 0;
        status->StaticFlags = TS_SS_TRANSITORY | TS_SS_NOHIDDENTEXT;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int QueryInsert(IntPtr* self, int start, int end, uint count, int* resultStart, int* resultEnd) => Guard(self, owner =>
    {
        int e = end;
        if (!owner._document.ValidRange(start, ref e))
        {
            return E_INVALIDARG;
        }

        *resultStart = start;
        *resultEnd = e;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetSelection(IntPtr* self, uint index, uint count, TS_SELECTION_ACP* selection, uint* fetched) => Guard(self, owner =>
    {
        *fetched = 0;
        if (!owner.CanRead)
        {
            return TS_E_NOLOCK;
        }

        if (index != 0 && index != TS_DEFAULT_SELECTION)
        {
            return E_INVALIDARG;
        }

        if (count > 0)
        {
            selection->Start = owner._document.SelectionStart;
            selection->End = owner._document.SelectionEnd;
            selection->ActiveSelEnd = TS_AE_END;
            selection->InterimChar = 0;
            *fetched = 1;
        }

        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int SetSelection(IntPtr* self, uint count, TS_SELECTION_ACP* selection) => Guard(self, owner =>
    {
        if (!owner.CanWrite)
        {
            return TS_E_NOLOCK;
        }

        if (count != 1)
        {
            return E_INVALIDARG;
        }

        return owner._document.SetSelection(selection->Start, selection->End) ? Ok : TS_E_INVALIDPOS;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetText(IntPtr* self, int start, int end, char* text, uint textCount, uint* textFetched, TS_RUNINFO* runs, uint runCount, uint* runsFetched, int* next) => Guard(self, owner =>
    {
        *textFetched = 0;
        *runsFetched = 0;
        if (!owner.CanRead)
        {
            return TS_E_NOLOCK;
        }

        int e = end;
        if (!owner._document.ValidRange(start, ref e))
        {
            return TS_E_INVALIDPOS;
        }

        int length = (int)Math.Min((uint)(e - start), textCount);
        owner._document.Text.AsSpan(start, length).CopyTo(new Span<char>(text, length));
        *textFetched = (uint)length;
        if (runCount > 0 && length > 0)
        {
            runs->Count = (uint)length;
            runs->Type = 0; // TS_RT_PLAIN
            *runsFetched = 1;
        }

        *next = start + length;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int SetText(IntPtr* self, uint flags, int start, int end, char* text, uint count, TS_TEXTCHANGE* change) => Guard(self, owner =>
    {
        if (!owner.CanWrite)
        {
            return TS_E_NOLOCK;
        }

        int e = end;
        if (!owner._document.ValidRange(start, ref e))
        {
            return TS_E_INVALIDPOS;
        }

        string value = new string(text, 0, (int)count);
        owner._document.SetText(start, e, value);
        change->Start = start;
        change->OldEnd = e;
        change->NewEnd = start + value.Length;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetFormattedText(IntPtr* self, int start, int end, IntPtr* dataObject) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetEmbedded(IntPtr* self, int position, Guid* service, Guid* iid, IntPtr* unknown) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int QueryInsertEmbedded(IntPtr* self, Guid* service, IntPtr format, int* insertable)
    {
        *insertable = 0;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int InsertEmbedded(IntPtr* self, uint flags, int start, int end, IntPtr dataObject, TS_TEXTCHANGE* change) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int InsertTextAtSelection(IntPtr* self, uint flags, char* text, uint count, int* start, int* end, TS_TEXTCHANGE* change) => Guard(self, owner =>
    {
        if ((flags & TS_IAS_QUERYONLY) != 0)
        {
            if (!owner.CanRead)
            {
                return TS_E_NOLOCK;
            }

            if (start != null)
            {
                *start = owner._document.SelectionStart;
            }

            if (end != null)
            {
                *end = owner._document.SelectionEnd;
            }

            return Ok;
        }

        if (!owner.CanWrite)
        {
            return TS_E_NOLOCK;
        }

        int oldEnd = owner._document.SelectionEnd;
        (int s, int e) = owner._document.InsertAtSelection(new string(text, 0, (int)count));
        if ((flags & TS_IAS_NOQUERY) == 0)
        {
            if (start != null)
            {
                *start = s;
            }

            if (end != null)
            {
                *end = e;
            }
        }

        if (change != null)
        {
            change->Start = s;
            change->OldEnd = oldEnd;
            change->NewEnd = e;
        }

        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int InsertEmbeddedAtSelection(IntPtr* self, uint flags, IntPtr dataObject, int* start, int* end, TS_TEXTCHANGE* change) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int RequestSupportedAttrs(IntPtr* self, uint flags, uint count, Guid* attributes) => Ok;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int RequestAttrsAtPosition(IntPtr* self, int position, uint count, Guid* attributes, uint flags) => Ok;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int FindNextAttrTransition(IntPtr* self, int start, int halt, uint count, Guid* attributes, uint flags, int* next, int* found, int* foundOffset)
    {
        *next = halt;
        *found = 0;
        *foundOffset = 0;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int RetrieveRequestedAttrs(IntPtr* self, uint count, IntPtr values, uint* fetched)
    {
        *fetched = 0;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetEndACP(IntPtr* self, int* end) => Guard(self, owner =>
    {
        if (!owner.CanRead)
        {
            return TS_E_NOLOCK;
        }

        *end = owner._document.Length;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetActiveView(IntPtr* self, int* view)
    {
        *view = ViewCookie;
        return Ok;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetACPFromPoint(IntPtr* self, int view, Win32.POINT* point, uint flags, int* acp) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetTextExt(IntPtr* self, int view, int start, int end, Win32.RECT* rect, int* clipped) => Guard(self, owner =>
    {
        if (!owner.CanRead)
        {
            return TS_E_NOLOCK;
        }

        if (view != ViewCookie)
        {
            return E_INVALIDARG;
        }

        if (!owner._hasArea)
        {
            return TS_E_NOLAYOUT;
        }

        *rect = owner.TextRect();
        *clipped = 0;
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetScreenExt(IntPtr* self, int view, Win32.RECT* rect) => Guard(self, owner =>
    {
        PixelPoint origin = owner._window.ScreenPosition;
        PixelSize size = owner._window.ClientSize;
        *rect = new Win32.RECT { Left = origin.X, Top = origin.Y, Right = origin.X + size.Width, Bottom = origin.Y + size.Height };
        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int GetWnd(IntPtr* self, int view, IntPtr* hwnd) => Guard(self, owner =>
    {
        *hwnd = owner._window.Hwnd;
        return Ok;
    });

    // ITfContextOwnerCompositionSink.
    private static IntPtr* CreateCompositionVtable()
    {
        var v = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 6));
        v[0] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, Guid*, IntPtr*, int>)&CompositionQueryInterface;
        v[1] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&CompositionAddRef;
        v[2] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&CompositionRelease;
        v[3] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, IntPtr, int*, int>)&OnStartComposition;
        v[4] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, IntPtr, IntPtr, int>)&OnUpdateComposition;
        v[5] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, IntPtr, int>)&OnEndComposition;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int CompositionQueryInterface(IntPtr* self, Guid* iid, IntPtr* result) => QueryStore(FromComposition(self), iid, result);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint CompositionAddRef(IntPtr* self) => (uint)Interlocked.Increment(ref FromComposition(self)->RefCount);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint CompositionRelease(IntPtr* self) => ReleaseStore(FromComposition(self));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int OnStartComposition(IntPtr* self, IntPtr view, int* ok)
    {
        *ok = 1;
        return Guard((IntPtr*)FromComposition(self), owner =>
        {
            (int start, int length) = ViewExtent(view, IntPtr.Zero) ?? (owner._document.SelectionStart, 0);
            Trace($"composition starts at {start} ({length})");
            owner._document.SetComposition(start, length);
            return Ok;
        });
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int OnUpdateComposition(IntPtr* self, IntPtr view, IntPtr range) => Guard((IntPtr*)FromComposition(self), owner =>
    {
        if (ViewExtent(view, range) is { } extent)
        {
            owner._document.SetComposition(extent.Start, extent.Length);
        }

        return Ok;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int OnEndComposition(IntPtr* self, IntPtr view) => Guard((IntPtr*)FromComposition(self), owner =>
    {
        Trace("composition ends");
        owner._document.EndComposition();

        // A composition ended outside an edit session (the application terminated it): report now.
        if (owner._lockFlags == 0)
        {
            owner.Flush();
        }

        return Ok;
    });

    // ITfTextEditSink.
    private static IntPtr* CreateEditVtable()
    {
        var v = (IntPtr*)NativeMemory.Alloc((nuint)(sizeof(IntPtr) * 4));
        v[0] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, Guid*, IntPtr*, int>)&EditQueryInterface;
        v[1] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&EditAddRef;
        v[2] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, uint>)&EditRelease;
        v[3] = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr*, IntPtr, uint, IntPtr, int>)&OnEndEdit;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int EditQueryInterface(IntPtr* self, Guid* iid, IntPtr* result) => QueryStore(FromEdit(self), iid, result);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint EditAddRef(IntPtr* self) => (uint)Interlocked.Increment(ref FromEdit(self)->RefCount);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static uint EditRelease(IntPtr* self) => ReleaseStore(FromEdit(self));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int OnEndEdit(IntPtr* self, IntPtr context, uint editCookie, IntPtr record) => Guard((IntPtr*)FromEdit(self), owner =>
    {
        owner.ReadAttributes(context, editCookie);
        return Ok;
    });
}
