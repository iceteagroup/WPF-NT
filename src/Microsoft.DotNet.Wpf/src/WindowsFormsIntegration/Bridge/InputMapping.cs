// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Forms.Platform;
using System.Windows.Input;
using WpfCursor = System.Windows.Input.Cursor;
using WpfCursors = System.Windows.Input.Cursors;

namespace System.Windows.Forms.Integration;

using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

/// <summary>Conversions between WPF and winforms-nt input values.</summary>
internal static class InputMapping
{
    internal static Keys ToKeys(ModifierKeys modifiers)
    {
        Keys keys = Keys.None;
        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            keys |= Keys.Shift;
        }

        if ((modifiers & ModifierKeys.Control) != 0)
        {
            keys |= Keys.Control;
        }

        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            keys |= Keys.Alt;
        }

        return keys;
    }

    /// <summary>The winforms-nt key data (virtual key code and modifiers) of a WPF key event.</summary>
    internal static Keys ToKeyData(KeyEventArgs e)
    {
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        int vk = KeyInterop.VirtualKeyFromKey(key);
        return (Keys)vk | ToKeys(Keyboard.Modifiers);
    }

    internal static MouseButtons ToButton(MouseButton button) => button switch
    {
        MouseButton.Left => MouseButtons.Left,
        MouseButton.Right => MouseButtons.Right,
        MouseButton.Middle => MouseButtons.Middle,
        MouseButton.XButton1 => MouseButtons.XButton1,
        MouseButton.XButton2 => MouseButtons.XButton2,
        _ => MouseButtons.None,
    };

    internal static WpfCursor? ToCursor(PlatformCursorShape shape) => shape switch
    {
        PlatformCursorShape.Default or PlatformCursorShape.Arrow => null,
        PlatformCursorShape.IBeam => WpfCursors.IBeam,
        PlatformCursorShape.Wait => WpfCursors.Wait,
        PlatformCursorShape.AppStarting => WpfCursors.AppStarting,
        PlatformCursorShape.Cross => WpfCursors.Cross,
        PlatformCursorShape.Hand => WpfCursors.Hand,
        PlatformCursorShape.Help => WpfCursors.Help,
        PlatformCursorShape.No => WpfCursors.No,
        PlatformCursorShape.SizeAll => WpfCursors.SizeAll,
        PlatformCursorShape.SizeNESW => WpfCursors.SizeNESW,
        PlatformCursorShape.SizeNS or PlatformCursorShape.HSplit => WpfCursors.SizeNS,
        PlatformCursorShape.SizeNWSE => WpfCursors.SizeNWSE,
        PlatformCursorShape.SizeWE or PlatformCursorShape.VSplit => WpfCursors.SizeWE,
        PlatformCursorShape.UpArrow => WpfCursors.UpArrow,
        PlatformCursorShape.Hidden => WpfCursors.None,
        _ => null,
    };

    /// <summary>Whether a key typically types a character (and gets a text input event after its key down).</summary>
    internal static bool ProducesText(Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.Alt)) != 0)
        {
            return false;
        }

        Keys key = keyData & Keys.KeyCode;
        return key is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.NumPad0 and <= Keys.Divide
            or Keys.Space or >= Keys.OemSemicolon and <= Keys.Oemtilde or >= Keys.OemOpenBrackets and <= Keys.Oem8 or Keys.OemBackslash;
    }

    /// <summary>Whether WPF text input is committed text winforms-nt expects (it makes control characters from key downs).</summary>
    internal static bool IsCommittedText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (char c in text)
        {
            if (c >= 0x20 && c != 0x7F)
            {
                return true;
            }
        }

        return false;
    }
}
