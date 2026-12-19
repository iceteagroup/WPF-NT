// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Wayland.Native;

/// <summary>libxkbcommon: the compositor's keymap, the keyboard state (modifiers, layout) and compose sequences (dead keys).</summary>
internal static unsafe partial class Xkb
{
    internal const string Library = "libxkbcommon.so.0";

    internal const int KeymapFormatTextV1 = 1;
    internal const int StateModsEffective = 1 << 3;
    internal const int ComposeNothing = 0;
    internal const int ComposeComposing = 1;
    internal const int ComposeComposed = 2;
    internal const int ComposeCancelled = 3;
    internal const int ComposeFeedAccepted = 1;

    [LibraryImport(Library)]
    internal static partial IntPtr xkb_context_new(int flags);

    [LibraryImport(Library)]
    internal static partial void xkb_context_unref(IntPtr context);

    [LibraryImport(Library)]
    internal static partial IntPtr xkb_keymap_new_from_string(IntPtr context, byte* text, int format, int flags);

    [LibraryImport(Library)]
    internal static partial IntPtr xkb_keymap_new_from_names(IntPtr context, XkbRuleNames* names, int flags);

    [LibraryImport(Library)]
    internal static partial void xkb_keymap_unref(IntPtr keymap);

    [LibraryImport(Library)]
    internal static partial int xkb_keymap_key_repeats(IntPtr keymap, uint key);

    [LibraryImport(Library)]
    internal static partial int xkb_keymap_key_get_syms_by_level(IntPtr keymap, uint key, uint layout, uint level, uint** syms);

    [LibraryImport(Library)]
    internal static partial IntPtr xkb_state_new(IntPtr keymap);

    [LibraryImport(Library)]
    internal static partial void xkb_state_unref(IntPtr state);

    [LibraryImport(Library)]
    internal static partial int xkb_state_update_mask(IntPtr state, uint depressedMods, uint latchedMods, uint lockedMods, uint depressedLayout, uint latchedLayout, uint lockedLayout);

    [LibraryImport(Library)]
    internal static partial uint xkb_state_key_get_one_sym(IntPtr state, uint key);

    [LibraryImport(Library)]
    internal static partial uint xkb_state_key_get_layout(IntPtr state, uint key);

    [LibraryImport(Library)]
    internal static partial int xkb_state_key_get_utf8(IntPtr state, uint key, byte* buffer, nuint size);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int xkb_state_mod_name_is_active(IntPtr state, string name, int type);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr xkb_compose_table_new_from_locale(IntPtr context, string locale, int flags);

    [LibraryImport(Library)]
    internal static partial void xkb_compose_table_unref(IntPtr table);

    [LibraryImport(Library)]
    internal static partial IntPtr xkb_compose_state_new(IntPtr table, int flags);

    [LibraryImport(Library)]
    internal static partial void xkb_compose_state_unref(IntPtr state);

    [LibraryImport(Library)]
    internal static partial int xkb_compose_state_feed(IntPtr state, uint keysym);

    [LibraryImport(Library)]
    internal static partial void xkb_compose_state_reset(IntPtr state);

    [LibraryImport(Library)]
    internal static partial int xkb_compose_state_get_status(IntPtr state);

    [LibraryImport(Library)]
    internal static partial int xkb_compose_state_get_utf8(IntPtr state, byte* buffer, nuint size);
}

/// <summary><c>struct xkb_rule_names</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XkbRuleNames
{
    public byte* Rules;
    public byte* Model;
    public byte* Layout;
    public byte* Variant;
    public byte* Options;
}

/// <summary>libwayland-cursor: cursor themes as <c>wl_buffer</c>s.</summary>
internal static unsafe partial class WlCursor
{
    internal const string Library = "libwayland-cursor.so.0";

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial IntPtr wl_cursor_theme_load(string? name, int size, IntPtr shm);

    [LibraryImport(Library)]
    internal static partial void wl_cursor_theme_destroy(IntPtr theme);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial WlCursorInfo* wl_cursor_theme_get_cursor(IntPtr theme, string name);

    [LibraryImport(Library)]
    internal static partial IntPtr wl_cursor_image_get_buffer(WlCursorImage* image);
}

/// <summary><c>struct wl_cursor</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlCursorInfo
{
    public uint ImageCount;
    public WlCursorImage** Images;
    public byte* Name;
}

/// <summary><c>struct wl_cursor_image</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WlCursorImage
{
    public uint Width;
    public uint Height;
    public uint HotspotX;
    public uint HotspotY;
    public uint Delay;
}
