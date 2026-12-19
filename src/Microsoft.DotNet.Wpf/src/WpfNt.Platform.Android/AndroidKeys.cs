// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Android.Views;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>Android key codes to Win32 virtual-key codes (what WPF's <c>KeyInterop</c> maps).</summary>
internal static class AndroidKeys
{
    internal static int ToVirtualKey(Keycode key)
    {
        if (key is >= Keycode.A and <= Keycode.Z)
        {
            return 'A' + (key - Keycode.A);
        }

        if (key is >= Keycode.Num0 and <= Keycode.Num9)
        {
            return '0' + (key - Keycode.Num0);
        }

        if (key is >= Keycode.Numpad0 and <= Keycode.Numpad9)
        {
            return 0x60 + (key - Keycode.Numpad0);
        }

        if (key is >= Keycode.F1 and <= Keycode.F12)
        {
            return 0x70 + (key - Keycode.F1);
        }

        return key switch
        {
            Keycode.Del => 0x08,                // Backspace
            Keycode.ForwardDel => 0x2E,
            Keycode.Tab => 0x09,
            Keycode.Enter or Keycode.NumpadEnter => 0x0D,
            Keycode.Escape => 0x1B,
            Keycode.Space => 0x20,
            Keycode.PageUp => 0x21,
            Keycode.PageDown => 0x22,
            Keycode.MoveEnd => 0x23,
            Keycode.MoveHome => 0x24,
            Keycode.DpadLeft => 0x25,
            Keycode.DpadUp => 0x26,
            Keycode.DpadRight => 0x27,
            Keycode.DpadDown => 0x28,
            Keycode.Insert => 0x2D,
            Keycode.ShiftLeft => 0xA0,
            Keycode.ShiftRight => 0xA1,
            Keycode.CtrlLeft => 0xA2,
            Keycode.CtrlRight => 0xA3,
            Keycode.AltLeft => 0xA4,
            Keycode.AltRight => 0xA5,
            Keycode.MetaLeft => 0x5B,
            Keycode.MetaRight => 0x5C,
            Keycode.CapsLock => 0x14,
            Keycode.Comma => 0xBC,
            Keycode.Period => 0xBE,
            Keycode.Minus => 0xBD,
            Keycode.Equals => 0xBB,
            Keycode.Semicolon => 0xBA,
            Keycode.Slash => 0xBF,
            Keycode.Grave => 0xC0,
            Keycode.LeftBracket => 0xDB,
            Keycode.Backslash => 0xDC,
            Keycode.RightBracket => 0xDD,
            Keycode.Apostrophe => 0xDE,
            _ => 0,
        };
    }

    internal static KeyModifiers Modifiers(MetaKeyStates meta)
    {
        KeyModifiers modifiers = KeyModifiers.None;
        if ((meta & MetaKeyStates.ShiftOn) != 0)
        {
            modifiers |= KeyModifiers.Shift;
        }

        if ((meta & MetaKeyStates.CtrlOn) != 0)
        {
            modifiers |= KeyModifiers.Control;
        }

        if ((meta & MetaKeyStates.AltOn) != 0)
        {
            modifiers |= KeyModifiers.Alt;
        }

        if ((meta & MetaKeyStates.MetaOn) != 0)
        {
            modifiers |= KeyModifiers.Meta;
        }

        return modifiers;
    }
}
