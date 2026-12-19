// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Sdl;

/// <summary>Maps SDL scancodes (USB HID usages) to Win32 virtual-key codes, which WPF's key mapping consumes.</summary>
internal static class SdlKeys
{
    private static readonly int[] s_map = BuildMap();

    internal static int ToVirtualKey(int scancode) => (uint)scancode < (uint)s_map.Length ? s_map[scancode] : 0;

    internal static KeyModifiers Modifiers(ushort mod)
    {
        KeyModifiers result = KeyModifiers.None;
        if ((mod & 0x0003) != 0)
        {
            result |= KeyModifiers.Shift;
        }

        if ((mod & 0x00C0) != 0)
        {
            result |= KeyModifiers.Control;
        }

        if ((mod & 0x0300) != 0)
        {
            result |= KeyModifiers.Alt;
        }

        if ((mod & 0x0C00) != 0)
        {
            result |= KeyModifiers.Meta;
        }

        return result;
    }

    private static int[] BuildMap()
    {
        var map = new int[256];
        for (int i = 0; i < 26; i++)
        {
            map[4 + i] = 0x41 + i; // A..Z
        }

        for (int i = 0; i < 9; i++)
        {
            map[30 + i] = 0x31 + i; // 1..9
        }

        map[39] = 0x30; // 0
        map[40] = 0x0D; // Return
        map[41] = 0x1B; // Escape
        map[42] = 0x08; // Backspace
        map[43] = 0x09; // Tab
        map[44] = 0x20; // Space
        map[45] = 0xBD; // -
        map[46] = 0xBB; // =
        map[47] = 0xDB; // [
        map[48] = 0xDD; // ]
        map[49] = 0xDC; // backslash
        map[51] = 0xBA; // ;
        map[52] = 0xDE; // '
        map[53] = 0xC0; // `
        map[54] = 0xBC; // ,
        map[55] = 0xBE; // .
        map[56] = 0xBF; // /
        map[57] = 0x14; // Caps Lock
        for (int i = 0; i < 12; i++)
        {
            map[58 + i] = 0x70 + i; // F1..F12
        }

        map[70] = 0x2C; // Print Screen
        map[71] = 0x91; // Scroll Lock
        map[72] = 0x13; // Pause
        map[73] = 0x2D; // Insert
        map[74] = 0x24; // Home
        map[75] = 0x21; // Page Up
        map[76] = 0x2E; // Delete
        map[77] = 0x23; // End
        map[78] = 0x22; // Page Down
        map[79] = 0x27; // Right
        map[80] = 0x25; // Left
        map[81] = 0x28; // Down
        map[82] = 0x26; // Up
        map[83] = 0x90; // Num Lock
        map[84] = 0x6F; // keypad /
        map[85] = 0x6A; // keypad *
        map[86] = 0x6D; // keypad -
        map[87] = 0x6B; // keypad +
        map[88] = 0x0D; // keypad Enter
        for (int i = 0; i < 9; i++)
        {
            map[89 + i] = 0x61 + i; // keypad 1..9
        }

        map[98] = 0x60; // keypad 0
        map[99] = 0x6E; // keypad .
        map[101] = 0x5D; // Application (menu)
        map[224] = 0xA2; // Left Ctrl
        map[225] = 0xA0; // Left Shift
        map[226] = 0xA4; // Left Alt
        map[227] = 0x5B; // Left GUI
        map[228] = 0xA3; // Right Ctrl
        map[229] = 0xA1; // Right Shift
        map[230] = 0xA5; // Right Alt
        map[231] = 0x5C; // Right GUI
        return map;
    }
}
