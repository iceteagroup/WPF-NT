// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Windows.Media;
using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// The managed stand-in for COM's <c>IStream</c> and WIC's <c>IWICStream</c>: over PresentationCore's
    /// <see cref="StreamDescriptor"/> (a managed <see cref="Stream"/> behind delegates), over memory, or over a copy of
    /// another stream.
    /// </summary>
    internal sealed class WicStream : NativeObject
    {
        private Stream _stream;
        private StreamDescriptor _descriptor;
        private bool _hasDescriptor;

        /// <summary>Gets the stream (null until initialized).</summary>
        internal Stream Stream => _stream;

        internal void InitializeFromDescriptor(ref StreamDescriptor descriptor)
        {
            _descriptor = descriptor;
            _hasDescriptor = true;
            _stream = new DescriptorStream(this);
        }

        internal unsafe void InitializeFromMemory(IntPtr buffer, uint size)
        {
            _stream = new UnmanagedMemoryStream((byte*)buffer, size, size, FileAccess.ReadWrite);
        }

        /// <summary>Copies the rest of another stream into memory (WIC's <c>InitializeFromIStream</c> as WPF uses it).</summary>
        internal void InitializeFromStream(WicStream other)
        {
            var memory = new MemoryStream();
            other.Stream.CopyTo(memory);
            memory.Position = 0;
            _stream = memory;
        }

        /// <summary>Reads everything from the current position to the end.</summary>
        internal byte[] ReadToEnd()
        {
            if (_stream is MemoryStream memory && memory.Position == 0 && memory.TryGetBuffer(out ArraySegment<byte> segment) && segment.Offset == 0 && segment.Count == memory.Length)
            {
                return segment.Array.Length == segment.Count ? segment.Array : segment.ToArray();
            }

            var copy = new MemoryStream();
            _stream.CopyTo(copy);
            return copy.ToArray();
        }

        protected override void OnFinalRelease()
        {
            if (_hasDescriptor)
            {
                _descriptor.pfnDispose?.Invoke(ref _descriptor);
                _hasDescriptor = false;
            }
        }

        /// <summary>A <see cref="Stream"/> calling the descriptor's delegates (the managed stream behind it).</summary>
        private sealed class DescriptorStream : Stream
        {
            private readonly WicStream _owner;

            internal DescriptorStream(WicStream owner)
            {
                _owner = owner;
            }

            private ref StreamDescriptor Descriptor => ref _owner._descriptor;

            public override bool CanRead => true;

            public override bool CanSeek
            {
                get
                {
                    Descriptor.pfnCanSeek(ref Descriptor, out bool canSeek);
                    return canSeek;
                }
            }

            public override bool CanWrite
            {
                get
                {
                    Descriptor.pfnCanWrite(ref Descriptor, out bool canWrite);
                    return canWrite;
                }
            }

            public override long Length
            {
                get
                {
                    long position = Position;
                    long length = Seek(0, SeekOrigin.End);
                    Position = position;
                    return length;
                }
            }

            public override long Position
            {
                get => Seek(0, SeekOrigin.Current);
                set => Seek(value, SeekOrigin.Begin);
            }

            public override void Flush()
            {
                Descriptor.pfnCommit?.Invoke(ref Descriptor, 0);
            }

            public override unsafe int Read(byte[] buffer, int offset, int count)
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + count, buffer.Length);
                fixed (byte* p = buffer)
                {
                    Check(Descriptor.pfnRead(ref Descriptor, (IntPtr)(p + offset), (uint)count, out uint read));
                    return (int)read;
                }
            }

            public override unsafe long Seek(long offset, SeekOrigin origin)
            {
                long position;
                Check(Descriptor.pfnSeek(ref Descriptor, offset, (uint)origin, &position));
                return position;
            }

            public override void SetLength(long value) => Check(Descriptor.pfnSetSize(ref Descriptor, value));

            public override void Write(byte[] buffer, int offset, int count)
            {
                byte[] data = buffer;
                if (offset != 0)
                {
                    data = new byte[count];
                    Array.Copy(buffer, offset, data, 0, count);
                }

                Check(Descriptor.pfnWrite(ref Descriptor, data, (uint)count, out uint written));
                if (written != count)
                {
                    throw new IOException("WPF NT: short write.");
                }
            }

            private static void Check(int hr)
            {
                if (hr < 0)
                {
                    System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
                }
            }
        }
    }
}
