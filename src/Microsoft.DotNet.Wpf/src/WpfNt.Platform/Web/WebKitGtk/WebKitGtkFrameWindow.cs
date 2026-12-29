// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using static WpfNt.Platform.Web.WebKitGtk.WebKitApi;

namespace WpfNt.Platform.Web.WebKitGtk;

/// <summary>
/// The window a <c>WebKitWebView</c> renders into: GTK's <c>GtkOffscreenWindow</c> under another type. WebKit looks for
/// that type and takes its page for one in no window, where audio and video never load. This one has the same class
/// functions and is a plain <c>GtkWindow</c> to WebKit. GTK thread.
/// </summary>
internal static unsafe class WebKitGtkFrameWindow
{
    private static nuint s_type;
    private static nuint s_classSize;

    /// <summary>Creates the window, with the view in it, and shows both.</summary>
    internal static nint Create(nint view)
    {
        if (s_type == 0)
        {
            GTypeQuery size;
            g_type_query(gtk_offscreen_window_get_type(), &size);
            s_classSize = size.ClassSize;
            fixed (byte* name = "WpfNtFrameWindow\0"u8)
            {
                s_type = g_type_register_static_simple(gtk_window_get_type(), name, size.ClassSize, (nint)(delegate* unmanaged<nint, nint, void>)&InitClass, size.InstanceSize, 0, 0);
            }
        }

        nint window = g_object_new_with_properties(s_type, 0, null, null);
        // WebKit asks which monitor the window is on, and an offscreen one is on none: GDK would write that to the error output.
        fixed (byte* domain = "Gdk\0"u8)
        {
            uint quiet = g_log_set_handler(domain, 1 << 3 /* G_LOG_LEVEL_CRITICAL */, &Ignore, 0);
            gtk_container_add(window, view);
            gtk_widget_show_all(window);
            g_log_remove_handler(domain, quiet);
        }

        return window;
    }

    /// <summary>Gets the cairo surface with the window's pixels (not referenced), or 0.</summary>
    internal static nint GetSurface(nint window)
        => gtk_widget_get_window(window) is not 0 and var drawn ? gdk_offscreen_window_get_surface(drawn) : 0;

    // The class starts as a copy of GtkWindow's; its own type is the first field.
    [UnmanagedCallersOnly]
    private static void InitClass(nint type, nint data)
    {
        nint offscreen = g_type_class_ref(gtk_offscreen_window_get_type());
        NativeMemory.Copy((void*)(offscreen + sizeof(nuint)), (void*)(type + sizeof(nuint)), s_classSize - (nuint)sizeof(nuint));
    }

    [UnmanagedCallersOnly]
    private static void Ignore(byte* domain, int level, byte* message, nint data)
    {
    }
}
