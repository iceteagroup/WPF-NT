// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform;

/// <summary>
/// User and system settings WPF reads (<c>SystemParameters</c>, <c>SystemColors</c>, <c>SystemFonts</c>), in platform
/// terms. Values that only exist on Windows (window frame sizes, scroll bar widths, ...) are not here: WPF NT uses the
/// Windows defaults for them, since the WPF themes are designed around them.
/// </summary>
public interface ISystemSettings
{
    /// <summary>Maximum time between the clicks of a double click, in milliseconds.</summary>
    int DoubleClickTime { get; }

    /// <summary>Maximum distance between the clicks of a double click, in device pixels.</summary>
    int DoubleClickDistance { get; }

    /// <summary>Distance the pointer must move before a drag starts, in device pixels.</summary>
    int DragDistance { get; }

    /// <summary>Whether the primary and secondary mouse buttons are swapped.</summary>
    bool SwapMouseButtons { get; }

    /// <summary>Lines scrolled per wheel notch.</summary>
    int WheelScrollLines { get; }

    /// <summary>Time the pointer must rest before hover, in milliseconds.</summary>
    int MouseHoverTime { get; }

    /// <summary>Caret blink time (half period), in milliseconds; <see cref="int.MaxValue"/> means no blinking.</summary>
    int CaretBlinkTime { get; }

    /// <summary>Caret width, in device pixels.</summary>
    int CaretWidth { get; }

    /// <summary>Keyboard repeat delay, 0 (shortest, about 250 ms) to 3 (longest, about 1 s).</summary>
    int KeyboardDelay { get; }

    /// <summary>Keyboard repeat speed, 0 (slowest, about 2.5 per second) to 31 (fastest, about 30 per second).</summary>
    int KeyboardSpeed { get; }

    /// <summary>Delay before a submenu opens, in milliseconds.</summary>
    int MenuShowDelay { get; }

    /// <summary>Whether user-interface animations are enabled (false when the user asked for reduced motion).</summary>
    bool AnimationsEnabled { get; }

    /// <summary>
    /// Whether the user asked for reduced motion (Windows: client-area animations off; macOS and iOS: Reduce motion;
    /// Android: animator duration scale 0; X11: <c>Gtk/EnableAnimations</c> off). Motion's animations follow it.
    /// </summary>
    bool ReduceMotion => !AnimationsEnabled;

    /// <summary>
    /// Whether the user asked for solid surfaces (Windows: transparency effects off; macOS and iOS: Reduce transparency;
    /// a browser's <c>prefers-reduced-transparency</c>).
    /// </summary>
    bool ReduceTransparency => false;

    /// <summary>Whether keyboard accelerators are always underlined.</summary>
    bool KeyboardCues { get; }

    /// <summary>Whether a high-contrast mode is on.</summary>
    bool HighContrast { get; }

    /// <summary>Whether the user prefers a dark color scheme.</summary>
    bool PrefersDarkTheme { get; }

    /// <summary>The user's accent color, if the platform has one.</summary>
    Rgb? AccentColor { get; }

    /// <summary>
    /// How a finger's pan and fling chain through nested scrollable areas, as the platform's own nested scrolling does
    /// (docs/WASM.md, "Scroll hand-over per platform"): latched by default (browsers, iOS, the desktops), handed over
    /// at the edge on Android and on Windows touch screens.
    /// </summary>
    TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.Latch;

    /// <summary>
    /// Whether the computer runs on external (AC) power: true, false on battery, null when the system does not tell
    /// (WPF's <c>SystemParameters.PowerLineStatus</c> then reports <c>Online</c>). By default read from the operating
    /// system: Linux's <c>/sys/class/power_supply</c>, macOS's IOKit power sources; null elsewhere.
    /// </summary>
    bool? IsOnExternalPower => Desktop.PowerSupply.IsOnExternalPower();

    /// <summary>The font of messages and most of the user interface.</summary>
    FontSetting MessageFont { get; }

    /// <summary>The font of menus.</summary>
    FontSetting MenuFont { get; }

    /// <summary>The font of window captions.</summary>
    FontSetting CaptionFont { get; }

    /// <summary>The font of status bars and tooltips.</summary>
    FontSetting StatusFont { get; }

    /// <summary>The font of icon titles.</summary>
    FontSetting IconFont { get; }

    /// <summary>A system color (Win32 <c>COLOR_*</c> index, the order of WPF's <c>SystemColors</c>).</summary>
    Rgb GetSystemColor(int index);

    /// <summary>Raised when a setting changes (on any thread).</summary>
    event EventHandler? Changed;
}

/// <summary>An opaque RGB color.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Creates a color from 0xRRGGBB.</summary>
    public static Rgb FromRgb(int rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}

/// <summary>A font setting: family, size in points, weight (100–900) and style.</summary>
public readonly record struct FontSetting(string Family, double SizeInPoints, int Weight = 400, bool Italic = false);
