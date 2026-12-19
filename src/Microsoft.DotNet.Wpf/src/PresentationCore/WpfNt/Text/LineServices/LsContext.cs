// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using MS.Internal.TextFormatting;

namespace MS.Internal.WpfNt.Text.LineLayout
{
    /// <summary>
    /// A LineServices context (<c>PLSC</c>): the client's callbacks and text configuration, the inline object handler,
    /// the tab stops and the breaking strategy of the lines formatted with it.
    /// </summary>
    internal sealed unsafe class LsContext
    {
        /// <summary>The installed object id of the client's inline objects (TextStore.ObjectId.InlineObject).</summary>
        internal const ushort InlineObjectId = 1;

        /// <summary>The installed object id of LineServices' reverse object (TextStore.ObjectId.Reverse).</summary>
        internal const ushort ReverseObjectId = 0;

        /// <summary>The object id of text (TextStore.ObjectId.Text_chp).</summary>
        internal const ushort TextObjectId = 0xFFFF;

        private char* _buffer;
        private int _bufferLength;

        internal LsContext(LsContextInfo info, LscbkRedefined callbacks)
        {
            Info = info;
            Callbacks = callbacks;

            // The inline object handler (its format and draw callbacks), as LineServices gets it for each installed
            // object when the context is created.
            // From WPF's callbacks object directly: marshaling the delegates through a structure in native memory
            // (as the native LineServices needs) makes function pointers of them, which the WebAssembly interpreter
            // cannot (docs/WASM.md).
            if (info.pfnGetObjectHandlerInfo?.Target is LineServicesCallbacks owner)
            {
                InlineFormat = owner.InlineFormatDelegate;
                InlineDraw = owner.InlineDrawDelegate;
            }
            else if (info.pfnGetObjectHandlerInfo is not null)
            {
                int size = Marshal.SizeOf<InlineInit>();
                IntPtr block = Marshal.AllocHGlobal(size);
                try
                {
                    new Span<byte>((void*)block, size).Clear();
                    LsErr error = info.pfnGetObjectHandlerInfo(info.pols, InlineObjectId, (void*)block);
                    if (error != LsErr.None)
                    {
                        throw new LsException(error);
                    }

                    InlineInit init = Marshal.PtrToStructure<InlineInit>(block);
                    InlineFormat = init.pfnFormat;
                    InlineDraw = init.pfnDraw;
                }
                finally
                {
                    Marshal.FreeHGlobal(block);
                }
            }
        }

        ~LsContext()
        {
            if (_buffer != null)
            {
                NativeMemory.Free(_buffer);
                _buffer = null;
            }
        }

        internal LsContextInfo Info { get; }

        internal LscbkRedefined Callbacks { get; }

        internal InlineFormat InlineFormat { get; }

        internal InlineDraw InlineDraw { get; }

        internal int BreakingStrategy { get; set; }

        internal int IncrementalTab { get; set; }

        internal LsTbd[] Tabs { get; set; } = Array.Empty<LsTbd>();

        internal IntPtr Pols => Info.pols;

        /// <summary>Gets a fixed character buffer of at least <paramref name="length"/> characters (FetchRun's).</summary>
        internal char* Buffer(int length, out int capacity)
        {
            if (_bufferLength < length || _buffer == null)
            {
                if (_buffer != null)
                {
                    NativeMemory.Free(_buffer);
                }

                _bufferLength = Math.Max(length, Math.Max(256, _bufferLength * 2));
                _buffer = (char*)NativeMemory.Alloc((nuint)_bufferLength, sizeof(char));
            }

            capacity = _bufferLength;
            return _buffer;
        }
    }

    /// <summary>A LineServices error (a callback's error code, or the engine's own) that ends the current call.</summary>
    internal sealed class LsException : Exception
    {
        internal LsException(LsErr error)
            : base(error.ToString())
        {
            Error = error;
        }

        internal LsErr Error { get; }

        internal static void Check(LsErr error)
        {
            if (error != LsErr.None)
            {
                throw new LsException(error);
            }
        }
    }

    /// <summary>A break record: where the next line of a paragraph continues.</summary>
    internal sealed class LsBreakRecord
    {
        internal LsBreakRecord(int lscp)
        {
            Lscp = lscp;
        }

        internal int Lscp { get; }
    }
}
