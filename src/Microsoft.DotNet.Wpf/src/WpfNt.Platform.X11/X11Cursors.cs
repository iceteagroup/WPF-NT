// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// The standard cursors of a connection: the user's cursor theme through libXcursor (the CSS names current themes
/// have, then the classic X names), else the core cursor font; an empty pixmap cursor for <see cref="PlatformCursor.None"/>.
/// </summary>
internal static unsafe class X11Cursors
{
    // Cursor font shapes (X11/cursorfont.h).
    private const uint XC_left_ptr = 68;
    private const uint XC_xterm = 152;
    private const uint XC_watch = 150;
    private const uint XC_hand2 = 60;
    private const uint XC_crosshair = 34;
    private const uint XC_sb_h_double_arrow = 108;
    private const uint XC_sb_v_double_arrow = 116;
    private const uint XC_bottom_right_corner = 14;
    private const uint XC_bottom_left_corner = 12;
    private const uint XC_fleur = 52;
    private const uint XC_X_cursor = 0;

    private static readonly Dictionary<(IntPtr, PlatformCursor), IntPtr> s_cursors = new();
    private static readonly HashSet<IntPtr> s_configured = new();
    private static string? s_theme;
    private static int s_size;
    private static double s_scale = 1;

    /// <summary>
    /// The desktop's cursor theme and size (XSETTINGS <c>Gtk/CursorThemeName</c> and <c>Gtk/CursorThemeSize</c>, as GTK
    /// applies them) and the user-interface scale: without a size, a scaled desktop gets 24 pixels times the scale when
    /// libXcursor's own default (<c>Xcursor.size</c>, else from <c>Xft.dpi</c>) is smaller. Cursors made after a change
    /// follow it.
    /// </summary>
    internal static void Configure(string? theme, int size, double scale)
    {
        lock (s_cursors)
        {
            if (theme == s_theme && size == s_size && scale == s_scale)
            {
                return;
            }

            s_theme = theme;
            s_size = size;
            s_scale = scale;
            s_configured.Clear();
            s_cursors.Clear();
        }
    }

    /// <summary>The cursor size to set on a display, or 0 to keep libXcursor's (pure logic).</summary>
    internal static int SizeFor(int themeSize, double scale, int libraryDefault)
    {
        if (themeSize > 0)
        {
            return themeSize;
        }

        int scaled = (int)Math.Round(24 * scale);
        return scale > 1 && libraryDefault < scaled * 3 / 4 ? scaled : 0;
    }

    private static void ApplyConfiguration(IntPtr display)
    {
        if (!s_configured.Add(display))
        {
            return;
        }

        if (s_theme is { Length: > 0 and < 120 } theme)
        {
            byte* name = stackalloc byte[128];
            int length = Encoding.UTF8.GetBytes(theme, new Span<byte>(name, 127));
            name[length] = 0;
            XCursor.XcursorSetTheme(display, name);
        }

        if (SizeFor(s_size, s_scale, XCursor.XcursorGetDefaultSize(display)) is int size and > 0)
        {
            XCursor.XcursorSetDefaultSize(display, size);
        }
    }

    /// <summary>The theme names to try for a cursor, best first.</summary>
    internal static string[] ThemeNames(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.IBeam => ["text", "xterm"],
        PlatformCursor.Wait => ["wait", "watch"],
        PlatformCursor.Hand => ["pointer", "hand2", "hand1"],
        PlatformCursor.Cross => ["crosshair", "cross"],
        PlatformCursor.SizeWE => ["ew-resize", "sb_h_double_arrow", "h_double_arrow"],
        PlatformCursor.SizeNS => ["ns-resize", "sb_v_double_arrow", "v_double_arrow"],
        PlatformCursor.SizeNWSE => ["nwse-resize", "size_fdiag", "bottom_right_corner"],
        PlatformCursor.SizeNESW => ["nesw-resize", "size_bdiag", "bottom_left_corner"],
        PlatformCursor.SizeAll => ["move", "fleur", "all-scroll"],
        PlatformCursor.No => ["not-allowed", "crossed_circle", "forbidden"],
        PlatformCursor.AppStarting => ["progress", "left_ptr_watch", "wait", "watch"],
        PlatformCursor.Help => ["help", "question_arrow", "left_ptr_help"],
        PlatformCursor.UpArrow => ["up-arrow", "center_ptr", "sb_up_arrow"],
        PlatformCursor.Pen => ["pencil", "draft"],
        PlatformCursor.ScrollNS => ["ns-resize", "sb_v_double_arrow"],
        PlatformCursor.ScrollWE => ["ew-resize", "sb_h_double_arrow"],
        PlatformCursor.ScrollAll => ["all-scroll", "fleur", "move"],
        PlatformCursor.ScrollN => ["n-resize", "top_side"],
        PlatformCursor.ScrollS => ["s-resize", "bottom_side"],
        PlatformCursor.ScrollW => ["w-resize", "left_side"],
        PlatformCursor.ScrollE => ["e-resize", "right_side"],
        PlatformCursor.ScrollNW => ["nw-resize", "top_left_corner"],
        PlatformCursor.ScrollNE => ["ne-resize", "top_right_corner"],
        PlatformCursor.ScrollSW => ["sw-resize", "bottom_left_corner"],
        PlatformCursor.ScrollSE => ["se-resize", "bottom_right_corner"],
        _ => ["default", "left_ptr"],
    };

    /// <summary>Gets the cursor of a shape on a display (created once).</summary>
    internal static IntPtr Get(IntPtr display, IntPtr root, PlatformCursor cursor)
    {
        lock (s_cursors)
        {
            if (s_cursors.TryGetValue((display, cursor), out IntPtr existing))
            {
                return existing;
            }

            IntPtr created = cursor == PlatformCursor.None ? CreateBlank(display, root) : Load(display, cursor);
            s_cursors[(display, cursor)] = created;
            return created;
        }
    }

    private static IntPtr Load(IntPtr display, PlatformCursor cursor)
    {
        try
        {
            ApplyConfiguration(display);
            byte* name = stackalloc byte[64];
            foreach (string theme in ThemeNames(cursor))
            {
                int length = Encoding.ASCII.GetBytes(theme, new Span<byte>(name, 63));
                name[length] = 0;
                IntPtr loaded = XCursor.XcursorLibraryLoadCursor(display, name);
                if (loaded != IntPtr.Zero)
                {
                    return loaded;
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // No libXcursor: the core cursor font.
        }

        uint shape = cursor switch
        {
            PlatformCursor.IBeam => XC_xterm,
            PlatformCursor.Wait => XC_watch,
            PlatformCursor.Hand => XC_hand2,
            PlatformCursor.Cross => XC_crosshair,
            PlatformCursor.SizeWE => XC_sb_h_double_arrow,
            PlatformCursor.SizeNS => XC_sb_v_double_arrow,
            PlatformCursor.SizeNWSE => XC_bottom_right_corner,
            PlatformCursor.SizeNESW => XC_bottom_left_corner,
            PlatformCursor.SizeAll => XC_fleur,
            PlatformCursor.No => XC_X_cursor,
            _ => XC_left_ptr,
        };
        return Xlib.XCreateFontCursor(display, shape);
    }

    private static IntPtr CreateBlank(IntPtr display, IntPtr root)
    {
        IntPtr pixmap = Xlib.XCreatePixmap(display, root, 1, 1, 1);
        IntPtr gc = Xlib.XCreateGC(display, pixmap, 0, null);
        Xlib.XSetForeground(display, gc, 0);
        Xlib.XFillRectangle(display, pixmap, gc, 0, 0, 1, 1);
        Xlib.XFreeGC(display, gc);
        XColor black = default;
        IntPtr cursor = Xlib.XCreatePixmapCursor(display, pixmap, pixmap, &black, &black, 0, 0);
        Xlib.XFreePixmap(display, pixmap);
        return cursor;
    }
}
