// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Wayland.Native;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// A <c>wl_shm</c> buffer: a memfd mapped into the process, shared with the compositor through a pool, holding one
/// frame of 32-bit pixels (<c>ARGB8888</c> is WPF's premultiplied BGRA in memory; <c>XRGB8888</c> ignores the alpha
/// byte). The compositor reads it from the commit that attaches it until it sends <c>release</c>: it is
/// <see cref="Busy"/> in between and must not be written.
/// </summary>
internal sealed unsafe class WaylandBuffer : IDisposable
{
    internal const uint FormatArgb8888 = 0;
    internal const uint FormatXrgb8888 = 1;

    private readonly int _fd;
    private readonly nuint _length;
    private WlObject? _pool;
    private WlObject? _buffer;

    private WaylandBuffer(int width, int height, int fd, byte* data, nuint length, WlObject pool, WlObject buffer)
    {
        Width = width;
        Height = height;
        _fd = fd;
        Data = data;
        _length = length;
        _pool = pool;
        _buffer = buffer;
        buffer.Events = OnEvent;
    }

    internal int Width { get; }

    internal int Height { get; }

    internal int Stride => Width * 4;

    internal byte* Data { get; private set; }

    /// <summary>Gets or sets whether the compositor holds the buffer (attached and not released yet).</summary>
    internal bool Busy { get; set; }

    internal WlObject? Proxy => _buffer;

    /// <summary>Gets or sets what to do when the compositor releases the buffer (any lock the owner needs is its own).</summary>
    internal Action<WaylandBuffer>? Released { get; set; }

    internal Span<byte> Pixels => new(Data, (int)_length);

    /// <summary>Creates a buffer of a size; null when the memory cannot be had.</summary>
    internal static WaylandBuffer? Create(WlObject shm, int width, int height, uint format)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        nuint length = (nuint)width * (nuint)height * 4;
        int fd = LibC.memfd_create("wpfnt-wayland", LibC.MFD_CLOEXEC | LibC.MFD_ALLOW_SEALING);
        if (fd < 0)
        {
            return null;
        }

        if (LibC.ftruncate(fd, (long)length) != 0)
        {
            LibC.close(fd);
            return null;
        }

        void* data = LibC.mmap(null, length, LibC.PROT_READ | LibC.PROT_WRITE, LibC.MAP_SHARED, fd, 0);
        if (data == (void*)-1)
        {
            LibC.close(fd);
            return null;
        }

        WlObject? pool = shm.Create(Op.ShmCreatePool, "wl_shm_pool", [WlArgument.NewId, WlArgument.Int(fd), WlArgument.Int((int)Math.Min(length, int.MaxValue))]);
        WlObject? buffer = pool?.Create(Op.ShmPoolCreateBuffer, "wl_buffer", [WlArgument.NewId, WlArgument.Int(0), WlArgument.Int(width), WlArgument.Int(height), WlArgument.Int(width * 4), WlArgument.Uint(format)]);
        if (pool is null || buffer is null)
        {
            pool?.Destroy(Op.ShmPoolDestroy);
            LibC.munmap(data, length);
            LibC.close(fd);
            return null;
        }

        return new WaylandBuffer(width, height, fd, (byte*)data, length, pool, buffer);
    }

    private void OnEvent(uint opcode, WlArgument* args)
    {
        if (opcode == 0)
        {
            // release: the owner clears Busy (under its lock) and may dispose of the buffer.
            if (Released is { } released)
            {
                released(this);
            }
            else
            {
                Busy = false;
            }
        }
    }

    public void Dispose()
    {
        _buffer?.Destroy(Op.BufferDestroy);
        _buffer = null;
        _pool?.Destroy(Op.ShmPoolDestroy);
        _pool = null;
        if (Data != null)
        {
            LibC.munmap(Data, _length);
            Data = null;
            LibC.close(_fd);
        }
    }
}
