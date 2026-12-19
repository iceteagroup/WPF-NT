// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Text;
using WpfNt.Platform.Input;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The keyboard's keymap and state through xkbcommon: the keymap the compositor sends (<c>wl_keyboard.keymap</c>), the
/// modifiers and layout it reports (<c>wl_keyboard.modifiers</c>), and compose sequences of the locale (dead keys).
/// Keys become Win32 virtual keys and scan codes as on X11 (<see cref="Keysyms"/>: X keysyms are xkbcommon's, and Wayland
/// key codes are evdev codes, X keycodes minus 8).
/// </summary>
internal sealed unsafe class WaylandKeymap : IDisposable
{
    private IntPtr _context;
    private IntPtr _keymap;
    private IntPtr _state;
    private IntPtr _composeTable;
    private IntPtr _compose;

    private WaylandKeymap(IntPtr context, IntPtr keymap)
    {
        _context = context;
        _keymap = keymap;
        _state = Xkb.xkb_state_new(keymap);
        string locale = Environment.GetEnvironmentVariable("LC_ALL") is { Length: > 0 } all ? all
            : Environment.GetEnvironmentVariable("LC_CTYPE") is { Length: > 0 } ctype ? ctype
            : Environment.GetEnvironmentVariable("LANG") is { Length: > 0 } lang ? lang
            : "C";
        _composeTable = Xkb.xkb_compose_table_new_from_locale(context, locale, 0);
        if (_composeTable != IntPtr.Zero)
        {
            _compose = Xkb.xkb_compose_state_new(_composeTable, 0);
        }
    }

    /// <summary>Loads a keymap in the text format (what the compositor sends); null when xkbcommon cannot read it.</summary>
    internal static WaylandKeymap? FromString(ReadOnlySpan<byte> text)
    {
        IntPtr context = Xkb.xkb_context_new(0);
        if (context == IntPtr.Zero)
        {
            return null;
        }

        // The text must end with a zero byte (the compositor's mapping does; a copy here).
        byte[] copy = new byte[text.Length + 1];
        text.CopyTo(copy);
        IntPtr keymap;
        fixed (byte* data = copy)
        {
            keymap = Xkb.xkb_keymap_new_from_string(context, data, Xkb.KeymapFormatTextV1, 0);
        }

        if (keymap == IntPtr.Zero)
        {
            Xkb.xkb_context_unref(context);
            return null;
        }

        return new WaylandKeymap(context, keymap);
    }

    /// <summary>Makes a keymap from rule names (<c>evdev</c>, a layout such as <c>us</c> or <c>de</c>; tests).</summary>
    internal static WaylandKeymap? FromNames(string layout, string? variant = null)
    {
        IntPtr context = Xkb.xkb_context_new(0);
        if (context == IntPtr.Zero)
        {
            return null;
        }

        byte[] rules = Encoding.UTF8.GetBytes("evdev\0"), model = Encoding.UTF8.GetBytes("pc105\0"), layoutBytes = Encoding.UTF8.GetBytes(layout + "\0"), variantBytes = Encoding.UTF8.GetBytes((variant ?? string.Empty) + "\0");
        IntPtr keymap;
        fixed (byte* r = rules, m = model, l = layoutBytes, v = variantBytes)
        {
            var names = new XkbRuleNames { Rules = r, Model = m, Layout = l, Variant = v };
            keymap = Xkb.xkb_keymap_new_from_names(context, &names, 0);
        }

        if (keymap == IntPtr.Zero)
        {
            Xkb.xkb_context_unref(context);
            return null;
        }

        return new WaylandKeymap(context, keymap);
    }

    /// <summary>Sets the modifiers and the layout the compositor reports.</summary>
    internal void UpdateMask(uint depressed, uint latched, uint locked, uint group) =>
        Xkb.xkb_state_update_mask(_state, depressed, latched, locked, 0, 0, group);

    /// <summary>Gets the WPF modifiers of the current state.</summary>
    internal KeyModifiers Modifiers
    {
        get
        {
            KeyModifiers modifiers = KeyModifiers.None;
            if (Xkb.xkb_state_mod_name_is_active(_state, "Shift", Xkb.StateModsEffective) > 0)
            {
                modifiers |= KeyModifiers.Shift;
            }

            if (Xkb.xkb_state_mod_name_is_active(_state, "Control", Xkb.StateModsEffective) > 0)
            {
                modifiers |= KeyModifiers.Control;
            }

            if (Xkb.xkb_state_mod_name_is_active(_state, "Mod1", Xkb.StateModsEffective) > 0)
            {
                modifiers |= KeyModifiers.Alt;
            }

            if (Xkb.xkb_state_mod_name_is_active(_state, "Mod4", Xkb.StateModsEffective) > 0)
            {
                modifiers |= KeyModifiers.Meta;
            }

            return modifiers;
        }
    }

    /// <summary>Gets whether a key (evdev code) repeats while held.</summary>
    internal bool Repeats(uint key) => Xkb.xkb_keymap_key_repeats(_keymap, key + 8) != 0;

    /// <summary>
    /// Translates a key (evdev code): its virtual key (the level-0 keysym of the current layout, the keypad's effective
    /// keysym, else the US position), its scan code, and for a press the text it enters through compose sequences
    /// (null for none: a dead key, control keys, Ctrl or Alt held).
    /// </summary>
    internal (int VirtualKey, int ScanCode, string? Text) Translate(uint key, bool down)
    {
        uint code = key + 8;
        uint effective = Xkb.xkb_state_key_get_one_sym(_state, code);
        uint layout = Xkb.xkb_state_key_get_layout(_state, code);
        uint* syms;
        uint baseSym = Xkb.xkb_keymap_key_get_syms_by_level(_keymap, code, layout, 0, &syms) > 0 ? syms[0] : effective;
        int vk = Keysyms.ToVirtualKey(baseSym, effective, (int)code);
        int scan = Keysyms.ScanCode((int)code);
        if (!down)
        {
            return (vk, scan, null);
        }

        KeyModifiers modifiers = Modifiers;
        string? text = null;
        if (_compose != IntPtr.Zero && Xkb.xkb_compose_state_feed(_compose, effective) == Xkb.ComposeFeedAccepted)
        {
            switch (Xkb.xkb_compose_state_get_status(_compose))
            {
                case Xkb.ComposeComposing:
                    return (vk, scan, null);
                case Xkb.ComposeComposed:
                    text = Utf8(buffer => Xkb.xkb_compose_state_get_utf8(_compose, (byte*)buffer, 64));
                    Xkb.xkb_compose_state_reset(_compose);
                    return (vk, scan, Keysyms.FilterText(text, modifiers));
                case Xkb.ComposeCancelled:
                    Xkb.xkb_compose_state_reset(_compose);
                    return (vk, scan, null);
            }
        }

        text = Utf8(buffer => Xkb.xkb_state_key_get_utf8(_state, code, (byte*)buffer, 64));
        return (vk, scan, Keysyms.FilterText(text, modifiers));
    }

    private static string? Utf8(Func<IntPtr, int> read)
    {
        byte* buffer = stackalloc byte[64];
        int length = read((IntPtr)buffer);
        return length is > 0 and < 64 ? Encoding.UTF8.GetString(buffer, length) : null;
    }

    public void Dispose()
    {
        if (_compose != IntPtr.Zero)
        {
            Xkb.xkb_compose_state_unref(_compose);
            _compose = IntPtr.Zero;
        }

        if (_composeTable != IntPtr.Zero)
        {
            Xkb.xkb_compose_table_unref(_composeTable);
            _composeTable = IntPtr.Zero;
        }

        if (_state != IntPtr.Zero)
        {
            Xkb.xkb_state_unref(_state);
            _state = IntPtr.Zero;
        }

        if (_keymap != IntPtr.Zero)
        {
            Xkb.xkb_keymap_unref(_keymap);
            _keymap = IntPtr.Zero;
        }

        if (_context != IntPtr.Zero)
        {
            Xkb.xkb_context_unref(_context);
            _context = IntPtr.Zero;
        }
    }
}
