// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The pure parts of turning Win32 input messages into platform events (tested without Windows): keys, clicks, the
/// wheel, IMM32 composition clauses and pen values.
/// </summary>
internal static class WindowsInput
{
    internal const int VK_SHIFT = 0x10;
    internal const int VK_CONTROL = 0x11;
    internal const int VK_MENU = 0x12;
    internal const int VK_LSHIFT = 0xA0;
    internal const int VK_RSHIFT = 0xA1;
    internal const int VK_LCONTROL = 0xA2;
    internal const int VK_RCONTROL = 0xA3;
    internal const int VK_LMENU = 0xA4;
    internal const int VK_RMENU = 0xA5;
    internal const int VK_F4 = 0x73;
    internal const int VK_F10 = 0x79;
    internal const int VK_SPACE = 0x20;
    internal const int VK_PROCESSKEY = 0xE5;

    /// <summary>
    /// Translates a <c>WM_(SYS)KEYDOWN</c>/<c>UP</c> into a key event: Shift, Control and Alt become their left or right
    /// key (as WPF's <c>HwndKeyboardInputProvider</c> distinguishes them: Shift by scan code, Control and Alt by the
    /// extended-key flag), the scan code is the hardware one and the repeat flag the previous-state bit.
    /// </summary>
    internal static KeyEvent TranslateKey(bool down, int virtualKey, long lParam, KeyModifiers modifiers, int timestamp)
    {
        int scanCode = (int)((lParam >> 16) & 0xFF);
        bool extended = ((lParam >> 24) & 1) != 0;
        bool repeat = down && ((lParam >> 30) & 1) != 0;
        int vk = virtualKey switch
        {
            VK_SHIFT => scanCode == 0x36 ? VK_RSHIFT : VK_LSHIFT,
            VK_CONTROL => extended ? VK_RCONTROL : VK_LCONTROL,
            VK_MENU => extended ? VK_RMENU : VK_LMENU,
            _ => virtualKey,
        };
        return new KeyEvent(down, vk, scanCode, repeat, modifiers, timestamp);
    }

    /// <summary>Gets the modifiers from <c>GetKeyState</c>-style states (high bit: down).</summary>
    internal static KeyModifiers Modifiers(Func<int, short> getKeyState)
    {
        KeyModifiers result = KeyModifiers.None;
        if (getKeyState(VK_SHIFT) < 0)
        {
            result |= KeyModifiers.Shift;
        }

        if (getKeyState(VK_CONTROL) < 0)
        {
            result |= KeyModifiers.Control;
        }

        if (getKeyState(VK_MENU) < 0)
        {
            result |= KeyModifiers.Alt;
        }

        if (getKeyState(0x5B) < 0 || getKeyState(0x5C) < 0)
        {
            result |= KeyModifiers.Meta;
        }

        return result;
    }

    /// <summary>
    /// Whether a system key goes on to <c>DefWindowProc</c> after WPF saw it: Alt+F4 (close) and Alt+Space (the window
    /// menu). Other system keys (Alt alone, F10, Alt+letter) are WPF's (menus and access keys), so the window does not
    /// enter Win32's menu mode.
    /// </summary>
    internal static bool PassSystemKeyToWindows(int virtualKey) => virtualKey is VK_F4 or VK_SPACE;

    /// <summary>Gets the text of a <c>WM_CHAR</c>, joining surrogate pairs; null while the first half waits, or for control characters.</summary>
    internal static string? CharText(char c, ref char pendingHighSurrogate)
    {
        if (char.IsHighSurrogate(c))
        {
            pendingHighSurrogate = c;
            return null;
        }

        if (char.IsLowSurrogate(c))
        {
            char high = pendingHighSurrogate;
            pendingHighSurrogate = '\0';
            return high != '\0' ? string.Concat(high.ToString(), c.ToString()) : null;
        }

        pendingHighSurrogate = '\0';

        // As the other backends: control characters (Backspace, Enter, Tab, Escape, Ctrl+letter) are keys, not text.
        return c is < (char)0x20 or (char)0x7F ? null : c.ToString();
    }

    /// <summary>
    /// Whether WPF renders into a window: shown and not minimized (as <c>HwndTarget</c> stops rendering into a hidden or
    /// minimized window; its next frame is drawn whole).
    /// </summary>
    internal static bool IsRendered(bool shown, bool minimized) => shown && !minimized;

    /// <summary>The wheel delta of <c>WM_MOUSEWHEEL</c>/<c>WM_MOUSEHWHEEL</c> in notches (120 per notch).</summary>
    internal static double WheelNotches(IntPtr wParam) => (short)(((long)wParam >> 16) & 0xFFFF) / 120.0;

    /// <summary>
    /// Builds composition clauses from IMM32's per-character attributes (<c>GCS_COMPATTR</c>): <c>ATTR_INPUT</c> (0),
    /// <c>ATTR_TARGET_CONVERTED</c> (1), <c>ATTR_CONVERTED</c> (2), <c>ATTR_TARGET_NOTCONVERTED</c> (3),
    /// <c>ATTR_INPUT_ERROR</c> (4), <c>ATTR_FIXEDCONVERTED</c> (5). Runs of equal kind make one clause; null when
    /// there are no attributes.
    /// </summary>
    internal static IReadOnlyList<CompositionClause>? Clauses(ReadOnlySpan<byte> attributes, int textLength)
    {
        int length = Math.Min(attributes.Length, textLength);
        if (length <= 0)
        {
            return null;
        }

        var clauses = new List<CompositionClause>();
        int start = 0;
        CompositionClauseKind kind = Kind(attributes[0]);
        for (int i = 1; i <= length; i++)
        {
            CompositionClauseKind next = i < length ? Kind(attributes[i]) : kind;
            if (i == length || next != kind)
            {
                clauses.Add(new CompositionClause(start, i - start, kind));
                start = i;
                kind = next;
            }
        }

        if (length < textLength)
        {
            clauses.Add(new CompositionClause(length, textLength - length, CompositionClauseKind.Input));
        }

        return clauses;

        static CompositionClauseKind Kind(byte attribute) => attribute switch
        {
            1 or 3 => CompositionClauseKind.Target,
            2 or 5 => CompositionClauseKind.Converted,
            _ => CompositionClauseKind.Input,
        };
    }

    /// <summary>A pen's pressure (0 to 1024 on Windows) from 0 to 1; 0.5 when the pen reports none.</summary>
    internal static double PenPressure(uint pressure, bool hasPressure) => hasPressure ? Math.Clamp(pressure / 1024.0, 0, 1) : 0.5;

    /// <summary>
    /// The user32 resource id of a cursor without an <c>IDC_</c> name (as WPF's <c>Cursor</c> loads them: the pen at
    /// <c>IDC_ARROW + 119</c>, the panning cursors and the CD arrow from <c>IDC_ARROW + 140</c>); the arrow for the others.
    /// </summary>
    internal static int ExtendedCursorId(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.Pen => 32512 + 119,
        >= PlatformCursor.ScrollNS and <= PlatformCursor.ArrowCD => 32512 + 140 + (cursor - PlatformCursor.ScrollNS),
        _ => 32512,
    };

    // WM_NCHITTEST results.
    internal const int HTNOWHERE = 0;
    internal const int HTCLIENT = 1;
    internal const int HTCAPTION = 2;
    internal const int HTMAXBUTTON = 9;
    internal const int HTLEFT = 10;
    internal const int HTRIGHT = 11;
    internal const int HTTOP = 12;
    internal const int HTTOPLEFT = 13;
    internal const int HTTOPRIGHT = 14;
    internal const int HTBOTTOM = 15;
    internal const int HTBOTTOMLEFT = 16;
    internal const int HTBOTTOMRIGHT = 17;
    internal const int HTTRANSPARENT = -1;

    /// <summary>The <c>WM_NCHITTEST</c> result of a custom chrome hit test.</summary>
    internal static int HitTestCode(PlatformHitTest hit) => hit switch
    {
        PlatformHitTest.Caption => HTCAPTION,
        PlatformHitTest.Left => HTLEFT,
        PlatformHitTest.Top => HTTOP,
        PlatformHitTest.Right => HTRIGHT,
        PlatformHitTest.Bottom => HTBOTTOM,
        PlatformHitTest.TopLeft => HTTOPLEFT,
        PlatformHitTest.TopRight => HTTOPRIGHT,
        PlatformHitTest.BottomLeft => HTBOTTOMLEFT,
        PlatformHitTest.BottomRight => HTBOTTOMRIGHT,
        PlatformHitTest.MaximizeButton => HTMAXBUTTON,
        PlatformHitTest.Nowhere => HTNOWHERE,
        _ => HTCLIENT,
    };

    /// <summary>
    /// The client rectangle of a window with custom chrome (<c>WM_NCCALCSIZE</c>): the whole window, less the resize
    /// border on the edges where the system keeps it (<c>NonClientFrameEdges</c>); maximized, less the resize border on
    /// every edge, so that the client area is the monitor's work area.
    /// </summary>
    internal static (int Left, int Top, int Right, int Bottom) ChromeClientRect(int left, int top, int right, int bottom, PlatformFrameEdges edges, int borderX, int borderY, bool maximized = false)
    {
        if (maximized)
        {
            // A maximized window overhangs the monitor by its resize border on every edge.
            return (left + borderX, top + borderY, right - borderX, bottom - borderY);
        }

        if ((edges & PlatformFrameEdges.Left) != 0)
        {
            left += borderX;
        }

        if ((edges & PlatformFrameEdges.Top) != 0)
        {
            top += borderY;
        }

        if ((edges & PlatformFrameEdges.Right) != 0)
        {
            right -= borderX;
        }

        if ((edges & PlatformFrameEdges.Bottom) != 0)
        {
            bottom -= borderY;
        }

        return (left, top, right, bottom);
    }

    /// <summary>
    /// The DWM frame margins of custom chrome's glass (device pixels; -1 everywhere for a sheet of glass), less the resize
    /// border kept outside the client area on <c>NonClientFrameEdges</c>, as <c>WindowChromeWorker._ExtendGlassFrame</c>.
    /// </summary>
    internal static (int Left, int Right, int Top, int Bottom) GlassMargins(PlatformWindowChrome chrome, double scale, int borderX, int borderY)
    {
        if (chrome.SheetOfGlass)
        {
            return (-1, -1, -1, -1);
        }

        double left = chrome.GlassLeft * scale, top = chrome.GlassTop * scale, right = chrome.GlassRight * scale, bottom = chrome.GlassBottom * scale;
        PlatformFrameEdges edges = chrome.NonClientFrameEdges;
        if ((edges & PlatformFrameEdges.Left) != 0)
        {
            left = Math.Max(0, left - borderX);
        }

        if ((edges & PlatformFrameEdges.Top) != 0)
        {
            top = Math.Max(0, top - borderY);
        }

        if ((edges & PlatformFrameEdges.Right) != 0)
        {
            right = Math.Max(0, right - borderX);
        }

        if ((edges & PlatformFrameEdges.Bottom) != 0)
        {
            bottom = Math.Max(0, bottom - borderY);
        }

        return ((int)Math.Ceiling(left), (int)Math.Ceiling(right), (int)Math.Ceiling(top), (int)Math.Ceiling(bottom));
    }

    // POINTER_INFO.pointerFlags.
    internal const uint POINTER_FLAG_PRIMARY = 0x00002000;
    internal const uint POINTER_FLAG_CANCELED = 0x00008000;

    /// <summary>The touch event of a touch pointer's <c>WM_POINTERDOWN</c>/<c>UPDATE</c>/<c>UP</c> (null for the others).</summary>
    internal static TouchEventKind? TouchKind(uint message, uint pointerFlags) => message switch
    {
        0x0246 /* WM_POINTERDOWN */ => TouchEventKind.Down,
        0x0245 /* WM_POINTERUPDATE */ => (pointerFlags & POINTER_FLAG_CANCELED) != 0 ? TouchEventKind.Cancel : TouchEventKind.Move,
        0x0247 /* WM_POINTERUP */ => (pointerFlags & POINTER_FLAG_CANCELED) != 0 ? TouchEventKind.Cancel : TouchEventKind.Up,
        _ => null,
    };
}

/// <summary>
/// Counts the clicks of a button as Win32 does (<c>CS_DBLCLKS</c>): a press within the double-click time and inside
/// the double-click rectangle (centered on the previous press) of the same button continues the sequence.
/// </summary>
internal sealed class ClickCounter
{
    private PointerButton _button = PointerButton.None;
    private int _time;
    private double _x;
    private double _y;
    private int _count;

    /// <summary>Registers a press and returns its click count (1 for a single click, 2 for a double click, ...).</summary>
    internal int Press(PointerButton button, double x, double y, int time, int doubleClickTime, int width, int height)
    {
        bool continues = _count > 0 && button == _button
            && unchecked(time - _time) >= 0 && unchecked(time - _time) <= doubleClickTime
            && Math.Abs(x - _x) <= width / 2.0 && Math.Abs(y - _y) <= height / 2.0;
        _count = continues ? _count + 1 : 1;
        _button = button;
        _time = time;
        _x = x;
        _y = y;
        return _count;
    }

    /// <summary>Forgets the sequence (the pointer left, another button was used).</summary>
    internal void Reset() => _count = 0;
}
