// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// XSETTINGS (freedesktop.org): the settings an X11 desktop's settings manager publishes on its selection window
/// (GNOME's gsd-xsettings, also for XWayland; Xfce; KDE's xsettingsd). The X11 backend watches them; the SDL backend
/// reads <c>Gtk/EnableAnimations</c> from them (<see cref="DesktopMotion"/>).
/// </summary>
internal static class XSettings
{
    /// <summary>
    /// Parses the XSETTINGS property (<c>_XSETTINGS_SETTINGS</c>): byte order, serial, then each setting's type,
    /// name and integer, string or color value. Returns an empty dictionary for malformed data.
    /// </summary>
    internal static Dictionary<string, object> Parse(ReadOnlySpan<byte> data)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        if (data.Length < 12)
        {
            return result;
        }

        bool big = data[0] == 1;
        uint count = Read32(data, 8, big);
        int offset = 12;
        for (uint i = 0; i < count; i++)
        {
            if (offset + 4 > data.Length)
            {
                break;
            }

            byte type = data[offset];
            int nameLength = Read16(data, offset + 2, big);
            offset += 4;
            if (offset + nameLength > data.Length)
            {
                break;
            }

            string name = Encoding.UTF8.GetString(data.Slice(offset, nameLength));
            offset += Pad4(nameLength) + 4; // name, last-change serial
            switch (type)
            {
                case 0:
                    if (offset + 4 > data.Length)
                    {
                        return result;
                    }

                    result[name] = (int)Read32(data, offset, big);
                    offset += 4;
                    break;

                case 1:
                {
                    if (offset + 4 > data.Length)
                    {
                        return result;
                    }

                    int length = (int)Read32(data, offset, big);
                    offset += 4;
                    if (length < 0 || offset + length > data.Length)
                    {
                        return result;
                    }

                    result[name] = Encoding.UTF8.GetString(data.Slice(offset, length));
                    offset += Pad4(length);
                    break;
                }

                case 2:
                    if (offset + 8 > data.Length)
                    {
                        return result;
                    }

                    // Red, blue, green, alpha (16 bits each).
                    result[name] = new Rgb((byte)(Read16(data, offset, big) >> 8), (byte)(Read16(data, offset + 4, big) >> 8), (byte)(Read16(data, offset + 2, big) >> 8));
                    offset += 8;
                    break;

                default:
                    return result;
            }
        }

        return result;
    }

    /// <summary>
    /// Reads the settings of the display named by <c>DISPLAY</c> once (a connection of its own through libX11): null when
    /// there is no display, no libX11, or no settings manager.
    /// </summary>
    internal static unsafe Dictionary<string, object>? Read()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) || !NativeLibrary.TryLoad("libX11.so.6", out IntPtr library))
        {
            return null;
        }

        try
        {
            var open = (delegate* unmanaged<byte*, IntPtr>)NativeLibrary.GetExport(library, "XOpenDisplay");
            var close = (delegate* unmanaged<IntPtr, int>)NativeLibrary.GetExport(library, "XCloseDisplay");
            var defaultScreen = (delegate* unmanaged<IntPtr, int>)NativeLibrary.GetExport(library, "XDefaultScreen");
            var internAtom = (delegate* unmanaged<IntPtr, byte*, int, IntPtr>)NativeLibrary.GetExport(library, "XInternAtom");
            var getOwner = (delegate* unmanaged<IntPtr, IntPtr, IntPtr>)NativeLibrary.GetExport(library, "XGetSelectionOwner");
            var getProperty = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint, nint, int, IntPtr, IntPtr*, int*, nuint*, nuint*, byte**, int>)NativeLibrary.GetExport(library, "XGetWindowProperty");
            var free = (delegate* unmanaged<void*, int>)NativeLibrary.GetExport(library, "XFree");
            IntPtr display = open(null);
            if (display == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                byte[] selection = Encoding.ASCII.GetBytes($"_XSETTINGS_S{defaultScreen(display)}\0");
                byte[] property = Encoding.ASCII.GetBytes("_XSETTINGS_SETTINGS\0");
                IntPtr owner, atom;
                fixed (byte* s = selection)
                {
                    owner = getOwner(display, internAtom(display, s, 0));
                }

                fixed (byte* p = property)
                {
                    atom = internAtom(display, p, 0);
                }

                if (owner == IntPtr.Zero)
                {
                    return null;
                }

                IntPtr type;
                int format;
                nuint items, after;
                byte* data;
                if (getProperty(display, owner, atom, 0, 1 << 22, 0, IntPtr.Zero /* AnyPropertyType */, &type, &format, &items, &after, &data) != 0 || data is null)
                {
                    return null;
                }

                try
                {
                    return format == 8 ? Parse(new ReadOnlySpan<byte>(data, (int)items)) : null;
                }
                finally
                {
                    free(data);
                }
            }
            finally
            {
                close(display);
            }
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    private static int Pad4(int length) => (length + 3) & ~3;

    private static uint Read32(ReadOnlySpan<byte> data, int offset, bool big) =>
        big ? BinaryPrimitives.ReadUInt32BigEndian(data[offset..]) : BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    private static int Read16(ReadOnlySpan<byte> data, int offset, bool big) =>
        big ? BinaryPrimitives.ReadUInt16BigEndian(data[offset..]) : BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
