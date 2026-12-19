// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// Reads the screen back (<see cref="IPlatformScreenCapture"/>): <c>XGetImage</c> of the root window, on a connection of
/// its own so that it can be called from any thread. TrueColor visuals of 32 bits per pixel (what X servers use for
/// depth 24 and 32).
/// </summary>
internal static unsafe partial class X11ScreenCapture
{
    internal static bool TryCapture(PixelRect area, out byte[]? pixels)
    {
        pixels = null;
        if (area.Width <= 0 || area.Height <= 0)
        {
            return false;
        }

        IntPtr display = Xlib.XOpenDisplay(null);
        if (display == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            IntPtr root = Xlib.XRootWindow(display, Xlib.XDefaultScreen(display));
            IntPtr image = XGetImage(display, root, area.X, area.Y, (uint)area.Width, (uint)area.Height, ulong.MaxValue, Xlib.ZPixmap);
            if (image == IntPtr.Zero)
            {
                return false;
            }

            var head = (XImage*)image;
            try
            {
                if (head->BitsPerPixel != 32 || head->Data == null)
                {
                    return false;
                }

                int width = head->Width, height = head->Height;
                byte[] result = new byte[width * height * 4];
                for (int y = 0; y < height; y++)
                {
                    uint* row = (uint*)(head->Data + (y * head->BytesPerLine));
                    for (int x = 0; x < width; x++)
                    {
                        uint value = row[x];
                        int i = ((y * width) + x) * 4;
                        result[i] = (byte)(((value & head->BlueMask) * 255) / Math.Max(1, head->BlueMask));
                        result[i + 1] = (byte)(((value & head->GreenMask) * 255) / Math.Max(1, head->GreenMask));
                        result[i + 2] = (byte)(((value & head->RedMask) * 255) / Math.Max(1, head->RedMask));
                        result[i + 3] = 255;
                    }
                }

                pixels = result;
                return true;
            }
            finally
            {
                Xlib.XFree(head->Data);
                Xlib.XFree((void*)image);
            }
        }
        finally
        {
            Xlib.XCloseDisplay(display);
        }
    }

    [System.Runtime.InteropServices.LibraryImport(Xlib.Library)]
    private static partial IntPtr XGetImage(IntPtr display, IntPtr drawable, int x, int y, uint width, uint height, ulong planeMask, int format);
}
