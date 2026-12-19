// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// Hardware keyboard keys (<c>UIKey.KeyCode</c>, USB HID usages) to Win32 virtual-key codes (what WPF's
/// <c>KeyInterop</c> maps), and the modifier flags. The Command key is WPF's Control (Command+C copies, as in every iOS
/// application), Control stays Control.
/// </summary>
internal static class IosKeys
{
    internal static int ToVirtualKey(long usage)
    {
        if (usage is >= 0x04 and <= 0x1D)
        {
            return 'A' + (int)(usage - 0x04);
        }

        if (usage is >= 0x1E and <= 0x26)
        {
            return '1' + (int)(usage - 0x1E);
        }

        if (usage is >= 0x3A and <= 0x45)
        {
            return 0x70 + (int)(usage - 0x3A);
        }

        if (usage is >= 0x59 and <= 0x61)
        {
            return 0x61 + (int)(usage - 0x59);
        }

        return usage switch
        {
            0x27 => '0',
            0x28 => 0x0D, // Return
            0x29 => 0x1B, // Escape
            0x2A => 0x08, // Delete (Backspace)
            0x2B => 0x09, // Tab
            0x2C => 0x20, // Space
            0x2D => 0xBD, // - _
            0x2E => 0xBB, // = +
            0x2F => 0xDB, // [ {
            0x30 => 0xDD, // ] }
            0x31 => 0xDC, // \ |
            0x33 => 0xBA, // ; :
            0x34 => 0xDE, // ' "
            0x35 => 0xC0, // ` ~
            0x36 => 0xBC, // , <
            0x37 => 0xBE, // . >
            0x38 => 0xBF, // / ?
            0x39 => 0x14, // Caps Lock
            0x49 => 0x2D, // Insert
            0x4A => 0x24, // Home
            0x4B => 0x21, // Page Up
            0x4C => 0x2E, // Forward Delete
            0x4D => 0x23, // End
            0x4E => 0x22, // Page Down
            0x4F => 0x27, // Right
            0x50 => 0x25, // Left
            0x51 => 0x28, // Down
            0x52 => 0x26, // Up
            0x54 => 0x6F, // Keypad /
            0x55 => 0x6A, // Keypad *
            0x56 => 0x6D, // Keypad -
            0x57 => 0x6B, // Keypad +
            0x58 => 0x0D, // Keypad Enter
            0x62 => 0x60, // Keypad 0
            0x63 => 0x6E, // Keypad .
            0xE0 => 0xA2, // Left Control
            0xE1 => 0xA0, // Left Shift
            0xE2 => 0xA4, // Left Option (Alt)
            0xE3 => 0xA2, // Left Command: Control
            0xE4 => 0xA3, // Right Control
            0xE5 => 0xA1, // Right Shift
            0xE6 => 0xA5, // Right Option (Alt)
            0xE7 => 0xA3, // Right Command: Control
            _ => 0,
        };
    }

    /// <summary>Whether a key enters no text (navigation, editing and modifier keys): WPF gets it as a key only.</summary>
    internal static bool IsNonTextKey(int virtualKey) =>
        virtualKey is 0x08 or 0x09 or 0x0D or 0x1B or (>= 0x21 and <= 0x2E) or (>= 0x70 and <= 0x7B) or (>= 0xA0 and <= 0xA5) or 0x14;

    internal static KeyModifiers Modifiers(long flags)
    {
        // UIKeyModifierFlags: AlphaShift 1 << 16, Shift 1 << 17, Control 1 << 18, Alternate 1 << 19, Command 1 << 20.
        KeyModifiers modifiers = KeyModifiers.None;
        if ((flags & (1 << 17)) != 0)
        {
            modifiers |= KeyModifiers.Shift;
        }

        if ((flags & ((1 << 18) | (1 << 20))) != 0)
        {
            modifiers |= KeyModifiers.Control;
        }

        if ((flags & (1 << 19)) != 0)
        {
            modifiers |= KeyModifiers.Alt;
        }

        return modifiers;
    }
}
