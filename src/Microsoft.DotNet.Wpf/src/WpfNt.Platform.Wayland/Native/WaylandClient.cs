// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Wayland.Native;

/// <summary>
/// libwayland-client: the display connection, and the generic proxy API every protocol goes through
/// (<c>wl_proxy_marshal_array_flags</c> sends a request, <c>wl_proxy_add_dispatcher</c> receives a proxy's events in
/// one callback with their arguments as an array). The core protocol's interface tables are libwayland-client's own
/// (<c>wl_surface_interface</c>, ...); the others are built by <see cref="Protocols"/>.
/// </summary>
internal static unsafe partial class Wl
{
    internal const string Library = "libwayland-client.so.0";

    /// <summary>Makes <c>wl_proxy_marshal_array_flags</c> destroy the proxy after the request (destructors).</summary>
    internal const uint MarshalFlagDestroy = 1;

    private static IntPtr s_handle;

    /// <summary>Gets libwayland-client's handle; throws <see cref="DllNotFoundException"/> when it is not installed.</summary>
    internal static IntPtr Handle
    {
        get
        {
            if (s_handle == IntPtr.Zero)
            {
                s_handle = NativeLibrary.Load(Library, typeof(Wl).Assembly, null);
            }

            return s_handle;
        }
    }

    /// <summary>Gets one of libwayland-client's interface tables (<c>wl_surface</c>: <c>wl_surface_interface</c>).</summary>
    internal static WlInterface* CoreInterface(string name) => (WlInterface*)NativeLibrary.GetExport(Handle, name + "_interface");

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr wl_display_connect(string? name);

    [LibraryImport(Library)]
    internal static partial void wl_display_disconnect(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_get_fd(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_dispatch_pending(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_prepare_read(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_read_events(IntPtr display);

    [LibraryImport(Library)]
    internal static partial void wl_display_cancel_read(IntPtr display);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int wl_display_flush(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_roundtrip(IntPtr display);

    [LibraryImport(Library)]
    internal static partial int wl_display_get_error(IntPtr display);

    [LibraryImport(Library)]
    internal static partial IntPtr wl_proxy_marshal_array_flags(IntPtr proxy, uint opcode, WlInterface* @interface, uint version, uint flags, WlArgument* args);

    [LibraryImport(Library)]
    internal static partial int wl_proxy_add_dispatcher(IntPtr proxy, delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, WlArgument*, int> dispatcher, IntPtr implementation, IntPtr data);

    [LibraryImport(Library)]
    internal static partial void wl_proxy_destroy(IntPtr proxy);

    [LibraryImport(Library)]
    internal static partial uint wl_proxy_get_version(IntPtr proxy);

    [LibraryImport(Library)]
    internal static partial uint wl_proxy_get_id(IntPtr proxy);

    [LibraryImport(Library)]
    internal static partial IntPtr wl_proxy_get_user_data(IntPtr proxy);

    /// <summary>A fixed-point value (24.8) of the protocol as a double.</summary>
    internal static double FromFixed(int value) => value / 256.0;

    /// <summary>A double as a 24.8 fixed-point value of the protocol.</summary>
    internal static int ToFixed(double value) => (int)Math.Round(value * 256.0);
}

/// <summary>A request or event argument (<c>union wl_argument</c>).</summary>
[StructLayout(LayoutKind.Explicit, Size = 8)]
internal struct WlArgument
{
    [FieldOffset(0)]
    public int I;

    [FieldOffset(0)]
    public uint U;

    [FieldOffset(0)]
    public IntPtr P;

    internal static WlArgument Int(int value) => new() { I = value };

    internal static WlArgument Uint(uint value) => new() { U = value };

    internal static WlArgument Ptr(IntPtr value) => new() { P = value };

    internal static WlArgument Object(WlObject? value) => new() { P = value?.Handle ?? IntPtr.Zero };

    internal static WlArgument NewId => default;

    /// <summary>The argument as a string (<c>s</c>, UTF-8), or null.</summary>
    internal readonly string? String => P == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(P);
}

/// <summary><c>struct wl_message</c>: a request or event, its signature and the interfaces of its object arguments.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlMessage
{
    public byte* Name;
    public byte* Signature;
    public WlInterface** Types;
}

/// <summary><c>struct wl_interface</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlInterface
{
    public byte* Name;
    public int Version;
    public int MethodCount;
    public WlMessage* Methods;
    public int EventCount;
    public WlMessage* Events;
}

/// <summary><c>struct wl_array</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlArray
{
    public nuint Size;
    public nuint Alloc;
    public void* Data;
}

/// <summary>The C library calls of the backend: poll, an eventfd wake-up, shared memory files and pipes.</summary>
internal static unsafe partial class LibC
{
    private const string Library = "libc";

    internal const short POLLIN = 0x001;
    internal const short POLLOUT = 0x004;
    internal const short POLLERR = 0x008;
    internal const short POLLHUP = 0x010;
    internal const int EFD_CLOEXEC = 0x80000;
    internal const int EFD_NONBLOCK = 0x800;
    internal const int O_CLOEXEC = 0x80000;
    internal const int O_NONBLOCK = 0x800;
    internal const uint MFD_CLOEXEC = 1;
    internal const uint MFD_ALLOW_SEALING = 2;
    internal const int PROT_READ = 1;
    internal const int PROT_WRITE = 2;
    internal const int MAP_SHARED = 1;
    internal const int MAP_PRIVATE = 2;
    internal const int F_SETFL = 4;
    internal const int F_GETFL = 3;
    internal const int EAGAIN = 11;
    internal const int EINTR = 4;

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int poll(PollFd* fds, nuint count, int timeout);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int eventfd(uint initial, int flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint read(int fd, void* buffer, nuint count);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint write(int fd, void* buffer, nuint count);

    [LibraryImport(Library)]
    internal static partial int close(int fd);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int pipe2(int* fds, int flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int fcntl(int fd, int command, int argument);

    [LibraryImport(Library, SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int memfd_create(string name, uint flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int ftruncate(int fd, long length);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial void* mmap(void* address, nuint length, int protection, int flags, int fd, long offset);

    [LibraryImport(Library)]
    internal static partial int munmap(void* address, nuint length);
}

/// <summary><c>struct pollfd</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    public int Fd;
    public short Events;
    public short Revents;
}
