// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>
/// The backend's input translation (pure logic, tested on every OS): X keysyms and evdev keycodes to Win32
/// virtual-key codes and scan codes (what WPF's <c>KeyInterop</c> maps), modifier and button state masks, core and
/// XInput2 wheel steps, keysyms to text when no input method is open, and click counting.
/// </summary>
internal static class X11Input
{
    /// <summary>
    /// The virtual key of a key (<see cref="WpfNt.Platform.Input.Keysyms.ToVirtualKey"/>, shared with the Wayland
    /// backend: X keysyms are xkbcommon's).
    /// </summary>
    internal static int ToVirtualKey(long baseKeysym, long effectiveKeysym, int keycode) => Keysyms.ToVirtualKey(baseKeysym, effectiveKeysym, keycode);

    /// <summary>The virtual key of a keysym, or 0.</summary>
    internal static int KeysymToVirtualKey(long keysym) => Keysyms.KeysymToVirtualKey(keysym);

    /// <summary>The Windows (set 1) scan code of an X keycode.</summary>
    internal static int ScanCode(int keycode) => Keysyms.ScanCode(keycode);

    /// <summary>The WPF modifiers of an X state mask (Mod1 is Alt, Mod4 Super, as every current keymap has them).</summary>
    internal static KeyModifiers Modifiers(uint state)
    {
        KeyModifiers result = KeyModifiers.None;
        if ((state & Xlib.ShiftMask) != 0)
        {
            result |= KeyModifiers.Shift;
        }

        if ((state & Xlib.ControlMask) != 0)
        {
            result |= KeyModifiers.Control;
        }

        if ((state & Xlib.Mod1Mask) != 0)
        {
            result |= KeyModifiers.Alt;
        }

        if ((state & Xlib.Mod4Mask) != 0)
        {
            result |= KeyModifiers.Meta;
        }

        return result;
    }

    /// <summary>The modifiers after a modifier key went down or up (the event's state is the one before it).</summary>
    internal static KeyModifiers ModifiersAfter(KeyModifiers before, int virtualKey, bool down) => Keysyms.ModifiersAfter(before, virtualKey, down);

    /// <summary>The pointer button of a core button number (4 to 7 are wheel steps, not buttons).</summary>
    internal static PointerButton Button(uint button) => button switch
    {
        1 => PointerButton.Left,
        2 => PointerButton.Middle,
        3 => PointerButton.Right,
        8 => PointerButton.XButton1,
        9 => PointerButton.XButton2,
        _ => PointerButton.None,
    };

    /// <summary>
    /// The wheel step of a core button (4 up, 5 down, 6 left, 7 right) in notches: positive is up or right, as
    /// Win32's <c>WM_MOUSEWHEEL</c>/<c>WM_MOUSEHWHEEL</c>.
    /// </summary>
    internal static bool WheelStep(uint button, out double deltaX, out double deltaY)
    {
        (deltaX, deltaY) = button switch
        {
            4 => (0.0, 1.0),
            5 => (0.0, -1.0),
            6 => (-1.0, 0.0),
            7 => (1.0, 0.0),
            _ => (0.0, 0.0),
        };
        return button is >= 4 and <= 7;
    }

    /// <summary>
    /// An XInput2 smooth-scroll valuator change in notches: the valuator grows downwards (and to the right) by
    /// <paramref name="increment"/> per notch; WPF's wheel delta is positive upwards.
    /// </summary>
    internal static double ScrollNotches(double previous, double current, double increment, bool vertical)
    {
        if (increment == 0 || double.IsNaN(previous))
        {
            return 0;
        }

        double notches = (current - previous) / increment;
        return vertical ? -notches : notches;
    }

    /// <summary>The text a key enters when no input method is open, or null.</summary>
    internal static string? KeysymText(long keysym, KeyModifiers modifiers) => Keysyms.KeysymText(keysym, modifiers);

    /// <summary>Text without the control characters WPF does not take as text input, or null.</summary>
    internal static string? FilterText(string? text, KeyModifiers modifiers) => Keysyms.FilterText(text, modifiers);

    /// <summary>
    /// The <c>_NET_WM_MOVERESIZE</c> direction of a custom chrome hit test (pure logic): the resize edges and corners,
    /// 8 to move by the caption; null for the client area.
    /// </summary>
    internal static long? MoveResizeDirection(PlatformHitTest hit) => hit switch
    {
        PlatformHitTest.TopLeft => 0,
        PlatformHitTest.Top => 1,
        PlatformHitTest.TopRight => 2,
        PlatformHitTest.Right => 3,
        PlatformHitTest.BottomRight => 4,
        PlatformHitTest.Bottom => 5,
        PlatformHitTest.BottomLeft => 6,
        PlatformHitTest.Left => 7,
        PlatformHitTest.Caption => 8,
        _ => null,
    };
}

/// <summary>Counts the clicks of a button within the double-click time and distance (X has no click counting).</summary>
internal sealed class X11ClickCounter : ClickCounter
{
}
