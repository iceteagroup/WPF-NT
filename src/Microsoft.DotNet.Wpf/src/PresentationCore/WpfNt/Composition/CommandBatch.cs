// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers;
using System.Runtime.InteropServices;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A sealed sequence of commands sent by one channel. Each command is stored as a 4-byte length followed by the
    /// command bytes (a <c>MILCMD_*</c> struct, plus its extra data), padded to 8 bytes.
    /// </summary>
    internal sealed class CommandBatch
    {
        private byte[] _buffer;
        private int _length;
        private int _openCommand = -1;

        internal CommandBatch(int capacity = 1024)
        {
            _buffer = ArrayPool<byte>.Shared.Rent(capacity);
        }

        internal bool IsEmpty => _length == 0;

        internal bool HasOpenCommand => _openCommand >= 0;

        internal unsafe void Add(byte* data, int size)
        {
            Begin(data, size);
            End();
        }

        internal unsafe void Begin(byte* data, int size)
        {
            if (HasOpenCommand)
            {
                throw new InvalidOperationException("WPF NT: a command is already open.");
            }

            Ensure(4 + size);
            _openCommand = _length;
            _length += 4;
            new ReadOnlySpan<byte>(data, size).CopyTo(_buffer.AsSpan(_length));
            _length += size;
        }

        internal unsafe void Append(byte* data, int size)
        {
            if (!HasOpenCommand)
            {
                throw new InvalidOperationException("WPF NT: no open command.");
            }

            Ensure(size);
            new ReadOnlySpan<byte>(data, size).CopyTo(_buffer.AsSpan(_length));
            _length += size;
        }

        internal void End()
        {
            if (!HasOpenCommand)
            {
                throw new InvalidOperationException("WPF NT: no open command.");
            }

            int size = _length - _openCommand - 4;
            MemoryMarshal.Write(_buffer.AsSpan(_openCommand), in size);
            int padded = (_length + 7) & ~7;
            Ensure(padded - _length);
            _buffer.AsSpan(_length, padded - _length).Clear();
            _length = padded;
            _openCommand = -1;
        }

        /// <summary>Calls <paramref name="handler"/> for each command, in order.</summary>
        internal unsafe void ForEach(CommandHandler handler)
        {
            fixed (byte* start = _buffer)
            {
                int offset = 0;
                while (offset < _length)
                {
                    int size = *(int*)(start + offset);
                    handler(start + offset + 4, size);
                    offset = (offset + 4 + size + 7) & ~7;
                }
            }
        }

        internal void Return()
        {
            if (_buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = null;
            }
        }

        private void Ensure(int additional)
        {
            if (_length + additional <= _buffer.Length)
            {
                return;
            }

            byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(_buffer.Length * 2, _length + additional));
            _buffer.AsSpan(0, _length).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }

        internal unsafe delegate void CommandHandler(byte* command, int size);
    }
}
