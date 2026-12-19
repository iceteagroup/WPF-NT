// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Text;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>What the backend's tests read back from the X server (WpfNt.Modern.Tests, X11PlatformTests).</summary>
internal static unsafe partial class X11TestHooks
{
    /// <summary>Reads a pixel of a window from the server (0xRRGGBB).</summary>
    internal static uint ReadPixel(IPlatformWindow window, int x, int y)
    {
        var w = (X11Window)window;
        IntPtr image = XGetImage(w.Connection.Display, w.XWindow, x, y, 1, 1, ulong.MaxValue, Xlib.ZPixmap);
        if (image == IntPtr.Zero)
        {
            return 0;
        }

        var head = (XImage*)image;
        uint pixel = *(uint*)head->Data;
        Xlib.XFree(head->Data);
        Xlib.XFree((void*)image);
        return pixel;
    }

    /// <summary>Gets the depth of a window's visual (32 for ARGB windows).</summary>
    internal static int Depth(IPlatformWindow window)
    {
        var w = (X11Window)window;
        XWindowAttributes attributes;
        Xlib.XGetWindowAttributes(w.Connection.Display, w.XWindow, &attributes);
        return attributes.Depth;
    }

    /// <summary>Gets the EWMH window type of a window.</summary>
    internal static string? WindowType(IPlatformWindow window) => ((X11Window)window).WindowTypeName;

    /// <summary>Gets the <c>_NET_WM_NAME</c> of a window.</summary>
    internal static string? Title(IPlatformWindow window)
    {
        var w = (X11Window)window;
        byte[]? bytes = w.Connection.GetBytesProperty(w.XWindow, w.Connection.Atoms["_NET_WM_NAME"], w.Connection.Atoms["UTF8_STRING"]);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Gets whether a window is override-redirect.</summary>
    internal static bool IsOverrideRedirect(IPlatformWindow window)
    {
        var w = (X11Window)window;
        XWindowAttributes attributes;
        Xlib.XGetWindowAttributes(w.Connection.Display, w.XWindow, &attributes);
        return attributes.OverrideRedirect != 0;
    }

    /// <summary>Gets a window's origin on the root window, from the server.</summary>
    internal static PixelPoint RootPosition(IPlatformWindow window)
    {
        var w = (X11Window)window;
        Xlib.XTranslateCoordinates(w.Connection.Display, w.XWindow, w.Connection.Root, 0, 0, out int x, out int y, out _);
        return new PixelPoint(x, y);
    }

    /// <summary>Starts selections on a connection of their own (another application, for clipboard tests).</summary>
    internal static X11Selections NewSelections() => X11Selections.Start() ?? throw new InvalidOperationException("no display");

    [System.Runtime.InteropServices.LibraryImport(Xlib.Library)]
    private static partial IntPtr XGetImage(IntPtr display, IntPtr drawable, int x, int y, uint width, uint height, ulong planeMask, int format);
}
