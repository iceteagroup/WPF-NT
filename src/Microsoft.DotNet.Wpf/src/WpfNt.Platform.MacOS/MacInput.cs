// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Text;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The translation of AppKit input to WPF NT's (pure logic, tested on every OS): hardware key codes (<c>kVK_*</c>) to
/// Win32 virtual keys and set-1 scan codes, modifier flags, mouse buttons, scroll deltas, drag operations and text.
/// The Command key is WPF's Control (Command+C copies, as in every Mac application, and as the iOS backend maps it);
/// the Control key stays Control and Option is Alt.
/// </summary>
internal static class MacInput
{
    internal const int VK_LSHIFT = 0xA0;
    internal const int VK_RSHIFT = 0xA1;
    internal const int VK_LCONTROL = 0xA2;
    internal const int VK_RCONTROL = 0xA3;
    internal const int VK_LMENU = 0xA4;
    internal const int VK_RMENU = 0xA5;
    internal const int VK_CAPITAL = 0x14;

    // kVK_* (Carbon's Events.h) to (virtual key, set-1 scan code) for the keys whose meaning does not depend on the layout.
    private static readonly (int Vk, int Scan)[] s_keys = BuildKeys();

    private static (int, int)[] BuildKeys()
    {
        var map = new (int, int)[128];
        void Set(int code, int vk, int scan) => map[code] = (vk, scan);

        // Letters and digits by their US position (the layout's letter wins, see ToVirtualKey).
        Set(0x00, 'A', 0x1E); Set(0x01, 'S', 0x1F); Set(0x02, 'D', 0x20); Set(0x03, 'F', 0x21); Set(0x04, 'H', 0x23);
        Set(0x05, 'G', 0x22); Set(0x06, 'Z', 0x2C); Set(0x07, 'X', 0x2D); Set(0x08, 'C', 0x2E); Set(0x09, 'V', 0x2F);
        Set(0x0A, 0xE2, 0x56); // ISO section key: VK_OEM_102
        Set(0x0B, 'B', 0x30); Set(0x0C, 'Q', 0x10); Set(0x0D, 'W', 0x11); Set(0x0E, 'E', 0x12); Set(0x0F, 'R', 0x13);
        Set(0x10, 'Y', 0x15); Set(0x11, 'T', 0x14); Set(0x12, '1', 0x02); Set(0x13, '2', 0x03); Set(0x14, '3', 0x04);
        Set(0x15, '4', 0x05); Set(0x16, '6', 0x07); Set(0x17, '5', 0x06); Set(0x18, 0xBB, 0x0D); Set(0x19, '9', 0x0A);
        Set(0x1A, '7', 0x08); Set(0x1B, 0xBD, 0x0C); Set(0x1C, '8', 0x09); Set(0x1D, '0', 0x0B); Set(0x1E, 0xDD, 0x1B);
        Set(0x1F, 'O', 0x18); Set(0x20, 'U', 0x16); Set(0x21, 0xDB, 0x1A); Set(0x22, 'I', 0x17); Set(0x23, 'P', 0x19);
        Set(0x24, 0x0D, 0x1C); // Return
        Set(0x25, 'L', 0x26); Set(0x26, 'J', 0x24); Set(0x27, 0xDE, 0x28); Set(0x28, 'K', 0x25); Set(0x29, 0xBA, 0x27);
        Set(0x2A, 0xDC, 0x2B); Set(0x2B, 0xBC, 0x33); Set(0x2C, 0xBF, 0x35); Set(0x2D, 'N', 0x31); Set(0x2E, 'M', 0x32);
        Set(0x2F, 0xBE, 0x34);
        Set(0x30, 0x09, 0x0F); // Tab
        Set(0x31, 0x20, 0x39); // Space
        Set(0x32, 0xC0, 0x29); // ` ~
        Set(0x33, 0x08, 0x0E); // Delete (Backspace)
        Set(0x34, 0x0D, 0x1C); // Enter on some keyboards
        Set(0x35, 0x1B, 0x01); // Escape
        Set(0x36, VK_RCONTROL, 0x1D); // Right Command: Control
        Set(0x37, VK_LCONTROL, 0x1D); // Command: Control
        Set(0x38, VK_LSHIFT, 0x2A);
        Set(0x39, VK_CAPITAL, 0x3A);
        Set(0x3A, VK_LMENU, 0x38); // Option: Alt
        Set(0x3B, VK_LCONTROL, 0x1D);
        Set(0x3C, VK_RSHIFT, 0x36);
        Set(0x3D, VK_RMENU, 0x38);
        Set(0x3E, VK_RCONTROL, 0x1D);
        Set(0x40, 0x80, 0x68); // F17
        Set(0x41, 0x6E, 0x53); // Keypad .
        Set(0x43, 0x6A, 0x37); // Keypad *
        Set(0x45, 0x6B, 0x4E); // Keypad +
        Set(0x47, 0x90, 0x45); // Keypad Clear: NumLock's place
        Set(0x48, 0xAF, 0x30); // Volume up
        Set(0x49, 0xAE, 0x2E); // Volume down
        Set(0x4A, 0xAD, 0x20); // Mute
        Set(0x4B, 0x6F, 0x35); // Keypad /
        Set(0x4C, 0x0D, 0x1C); // Keypad Enter
        Set(0x4E, 0x6D, 0x4A); // Keypad -
        Set(0x4F, 0x81, 0x69); // F18
        Set(0x50, 0x82, 0x6A); // F19
        Set(0x51, 0x92, 0x59); // Keypad =: VK_OEM_NEC_EQUAL
        Set(0x52, 0x60, 0x52); Set(0x53, 0x61, 0x4F); Set(0x54, 0x62, 0x50); Set(0x55, 0x63, 0x51); Set(0x56, 0x64, 0x4B);
        Set(0x57, 0x65, 0x4C); Set(0x58, 0x66, 0x4D); Set(0x59, 0x67, 0x47); Set(0x5B, 0x68, 0x48); Set(0x5C, 0x69, 0x49);
        Set(0x5A, 0x83, 0x6B); // F20
        Set(0x5D, 0xDC, 0x7D); // JIS Yen
        Set(0x5E, 0xE2, 0x73); // JIS underscore
        Set(0x5F, 0xBC, 0x7E); // JIS keypad comma
        Set(0x60, 0x74, 0x3F); // F5
        Set(0x61, 0x75, 0x40); // F6
        Set(0x62, 0x76, 0x41); // F7
        Set(0x63, 0x72, 0x3D); // F3
        Set(0x64, 0x77, 0x42); // F8
        Set(0x65, 0x78, 0x43); // F9
        Set(0x66, 0x1D, 0x7B); // JIS Eisu: VK_NONCONVERT
        Set(0x67, 0x7A, 0x57); // F11
        Set(0x68, 0x15, 0x70); // JIS Kana: VK_KANA
        Set(0x69, 0x7C, 0x64); // F13
        Set(0x6A, 0x7F, 0x67); // F16
        Set(0x6B, 0x7D, 0x65); // F14
        Set(0x6D, 0x79, 0x44); // F10
        Set(0x6E, 0x5D, 0x5D); // Context menu (PC keyboards)
        Set(0x6F, 0x7B, 0x58); // F12
        Set(0x71, 0x7E, 0x66); // F15
        Set(0x72, 0x2D, 0x52); // Help: Insert's place
        Set(0x73, 0x24, 0x47); // Home
        Set(0x74, 0x21, 0x49); // Page Up
        Set(0x75, 0x2E, 0x53); // Forward Delete
        Set(0x76, 0x73, 0x3E); // F4
        Set(0x77, 0x23, 0x4F); // End
        Set(0x78, 0x71, 0x3C); // F2
        Set(0x79, 0x22, 0x51); // Page Down
        Set(0x7A, 0x70, 0x3B); // F1
        Set(0x7B, 0x25, 0x4B); // Left
        Set(0x7C, 0x27, 0x4D); // Right
        Set(0x7D, 0x28, 0x50); // Down
        Set(0x7E, 0x26, 0x48); // Up
        return map;
    }

    /// <summary>
    /// The Win32 virtual key of a hardware key code. Letters and digits follow the active layout
    /// (<c>charactersIgnoringModifiers</c>: the A key of a French layout is VK_Q), as Windows maps them; keys of layouts
    /// without Latin letters keep their US position.
    /// </summary>
    internal static int ToVirtualKey(int keyCode, string? charactersIgnoringModifiers)
    {
        if (charactersIgnoringModifiers is { Length: 1 } text && !IsKeypad(keyCode))
        {
            char c = char.ToUpperInvariant(text[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                return c;
            }
        }

        return (uint)keyCode < (uint)s_keys.Length ? s_keys[keyCode].Vk : 0;
    }

    /// <summary>The set-1 scan code of a hardware key code (the US key at its position).</summary>
    internal static int ScanCode(int keyCode) => (uint)keyCode < (uint)s_keys.Length ? s_keys[keyCode].Scan : 0;

    /// <summary>Gets whether a hardware key code is on the numeric keypad.</summary>
    internal static bool IsKeypad(int keyCode) => keyCode is 0x41 or 0x43 or 0x45 or 0x47 or 0x4B or 0x4C or 0x4E or 0x51 or (>= 0x52 and <= 0x5C and not 0x5A);

    /// <summary>
    /// The modifier key a <c>flagsChanged:</c> event reports and whether it is now down, from the device-dependent
    /// bits of the flags (left and right keys); null for other keys. Caps Lock is down while it is locked. Events
    /// without device-dependent bits (posted by automation tools, <c>CGEventCreateKeyboardEvent</c>) are read from the
    /// device-independent flag of the modifier.
    /// </summary>
    internal static (int VirtualKey, bool Down)? ModifierKey(int keyCode, nuint flags)
    {
        bool device = (flags & DeviceMask) != 0;
        bool Down(nuint deviceBit, nuint flag) => device ? (flags & deviceBit) != 0 : (flags & flag) != 0;
        return keyCode switch
        {
            0x38 => (VK_LSHIFT, Down(AppKit.NX_DEVICELSHIFTKEYMASK, AppKit.NSEventModifierFlagShift)),
            0x3C => (VK_RSHIFT, Down(AppKit.NX_DEVICERSHIFTKEYMASK, AppKit.NSEventModifierFlagShift)),
            0x3B => (VK_LCONTROL, Down(AppKit.NX_DEVICELCTLKEYMASK, AppKit.NSEventModifierFlagControl)),
            0x3E => (VK_RCONTROL, Down(AppKit.NX_DEVICERCTLKEYMASK, AppKit.NSEventModifierFlagControl)),
            0x37 => (VK_LCONTROL, Down(AppKit.NX_DEVICELCMDKEYMASK, AppKit.NSEventModifierFlagCommand)),
            0x36 => (VK_RCONTROL, Down(AppKit.NX_DEVICERCMDKEYMASK, AppKit.NSEventModifierFlagCommand)),
            0x3A => (VK_LMENU, Down(AppKit.NX_DEVICELALTKEYMASK, AppKit.NSEventModifierFlagOption)),
            0x3D => (VK_RMENU, Down(AppKit.NX_DEVICERALTKEYMASK, AppKit.NSEventModifierFlagOption)),
            0x39 => (VK_CAPITAL, (flags & AppKit.NSEventModifierFlagCapsLock) != 0),
            _ => null,
        };
    }

    // The device-dependent bits of the left and right modifier keys.
    private const nuint DeviceMask = AppKit.NX_DEVICELSHIFTKEYMASK | AppKit.NX_DEVICERSHIFTKEYMASK | AppKit.NX_DEVICELCTLKEYMASK
        | AppKit.NX_DEVICERCTLKEYMASK | AppKit.NX_DEVICELCMDKEYMASK | AppKit.NX_DEVICERCMDKEYMASK | AppKit.NX_DEVICELALTKEYMASK
        | AppKit.NX_DEVICERALTKEYMASK;

    /// <summary>The WPF modifiers of AppKit's modifier flags (Command and Control are Control, Option is Alt).</summary>
    internal static KeyModifiers Modifiers(nuint flags)
    {
        KeyModifiers modifiers = KeyModifiers.None;
        if ((flags & AppKit.NSEventModifierFlagShift) != 0)
        {
            modifiers |= KeyModifiers.Shift;
        }

        if ((flags & (AppKit.NSEventModifierFlagControl | AppKit.NSEventModifierFlagCommand)) != 0)
        {
            modifiers |= KeyModifiers.Control;
        }

        if ((flags & AppKit.NSEventModifierFlagOption) != 0)
        {
            modifiers |= KeyModifiers.Alt;
        }

        return modifiers;
    }

    /// <summary>Gets whether a key enters text through the input method (keys without Command or Control).</summary>
    internal static bool EntersText(nuint flags) => (flags & (AppKit.NSEventModifierFlagCommand | AppKit.NSEventModifierFlagControl)) == 0;

    /// <summary>The pointer button of an <c>NSEvent</c>'s <c>buttonNumber</c>.</summary>
    internal static PointerButton Button(long buttonNumber) => buttonNumber switch
    {
        0 => PointerButton.Left,
        1 => PointerButton.Right,
        2 => PointerButton.Middle,
        3 => PointerButton.XButton1,
        4 => PointerButton.XButton2,
        _ => PointerButton.None,
    };

    /// <summary>The Win32 virtual key of a mouse button (WPF NT's key state holds the buttons too).</summary>
    internal static int ButtonVirtualKey(PointerButton button) => button switch
    {
        PointerButton.Left => 0x01,
        PointerButton.Right => 0x02,
        PointerButton.Middle => 0x04,
        PointerButton.XButton1 => 0x05,
        PointerButton.XButton2 => 0x06,
        _ => 0,
    };

    /// <summary>Points scrolled per wheel notch: WPF scrolls 48 device-independent pixels (3 lines of 16) per notch.</summary>
    internal const double PointsPerNotch = 48;

    /// <summary>
    /// A scroll event's delta in wheel notches (positive up and right, as Win32's): precise deltas (trackpads, Magic
    /// Mouse; momentum included) are points, line deltas (wheel mice) are lines, one notch each. AppKit's deltas
    /// already follow the user's scrolling direction ("natural" scrolling) and grow upwards, as WPF's; its horizontal
    /// delta grows to the left.
    /// </summary>
    internal static (double X, double Y) WheelNotches(double scrollingDeltaX, double scrollingDeltaY, bool precise)
    {
        double divisor = precise ? PointsPerNotch : 1.0;
        return (-scrollingDeltaX / divisor, scrollingDeltaY / divisor);
    }

    /// <summary>WPF's drag effects of an <c>NSDragOperation</c> mask (generic is a move, as AppKit's own views take it).</summary>
    internal static PlatformDragEffects Effects(nuint operations)
    {
        PlatformDragEffects effects = PlatformDragEffects.None;
        if ((operations & AppKit.NSDragOperationCopy) != 0)
        {
            effects |= PlatformDragEffects.Copy;
        }

        if ((operations & (AppKit.NSDragOperationMove | AppKit.NSDragOperationGeneric)) != 0)
        {
            effects |= PlatformDragEffects.Move;
        }

        if ((operations & AppKit.NSDragOperationLink) != 0)
        {
            effects |= PlatformDragEffects.Link;
        }

        return effects;
    }

    /// <summary>The <c>NSDragOperation</c> mask of WPF's drag effects.</summary>
    internal static nuint Operations(PlatformDragEffects effects)
    {
        nuint operations = AppKit.NSDragOperationNone;
        if ((effects & PlatformDragEffects.Copy) != 0)
        {
            operations |= AppKit.NSDragOperationCopy;
        }

        if ((effects & PlatformDragEffects.Move) != 0)
        {
            operations |= AppKit.NSDragOperationMove | AppKit.NSDragOperationGeneric;
        }

        if ((effects & PlatformDragEffects.Link) != 0)
        {
            operations |= AppKit.NSDragOperationLink;
        }

        return operations;
    }

    /// <summary>
    /// The one operation a drop target answers: the effect WPF's element chose, else none. The source's mask decides
    /// between move and generic (Finder offers generic for a move within a volume).
    /// </summary>
    internal static nuint Operation(PlatformDragEffects effect, nuint sourceMask)
    {
        if ((effect & PlatformDragEffects.Copy) != 0 && (sourceMask & AppKit.NSDragOperationCopy) != 0)
        {
            return AppKit.NSDragOperationCopy;
        }

        if ((effect & PlatformDragEffects.Move) != 0)
        {
            if ((sourceMask & AppKit.NSDragOperationMove) != 0)
            {
                return AppKit.NSDragOperationMove;
            }

            if ((sourceMask & AppKit.NSDragOperationGeneric) != 0)
            {
                return AppKit.NSDragOperationGeneric;
            }
        }

        if ((effect & PlatformDragEffects.Link) != 0 && (sourceMask & AppKit.NSDragOperationLink) != 0)
        {
            return AppKit.NSDragOperationLink;
        }

        // A source that allows anything (NSDragOperationEvery) without the chosen bit: the chosen one.
        return sourceMask == nuint.MaxValue ? Operations(effect) & (AppKit.NSDragOperationCopy | AppKit.NSDragOperationMove | AppKit.NSDragOperationLink) : AppKit.NSDragOperationNone;
    }

    /// <summary>
    /// Text the input method inserted, without control characters (Return, Tab, Backspace and Escape come as keys) and
    /// the private-use characters AppKit gives function keys (U+F700 to U+F8FF); null when nothing is left.
    /// </summary>
    internal static string? FilterText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        StringBuilder? builder = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsControl(c) || c is >= '' and <= '')
            {
                builder ??= new StringBuilder(text, 0, i, text.Length);
                continue;
            }

            builder?.Append(c);
        }

        string result = builder?.ToString() ?? text;
        return result.Length == 0 ? null : result;
    }

    /// <summary>
    /// A rectangle in Cocoa's screen coordinates (points, origin at the bottom left of the primary screen, y up) as
    /// WPF NT's screen coordinates (device pixels, origin at the top left of the primary screen, y down).
    /// </summary>
    internal static PixelRect ToPixels(NSRect rect, double primaryHeight, double scale) => new(
        (int)Math.Round(rect.X * scale),
        (int)Math.Round((primaryHeight - rect.Y - rect.Height) * scale),
        (int)Math.Round(rect.Width * scale),
        (int)Math.Round(rect.Height * scale));

    /// <summary>
    /// The Cocoa rectangle (points, bottom-left origin) of a rectangle in top-left points (WPF's logical units on the
    /// screen).
    /// </summary>
    internal static NSRect FromTopLeft(double x, double y, double width, double height, double primaryHeight) =>
        new(x, primaryHeight - y - height, width, height);
}
