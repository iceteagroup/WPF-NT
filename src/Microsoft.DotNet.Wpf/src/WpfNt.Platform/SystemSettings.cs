// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform;

/// <summary>
/// Settings with Windows' default values (Windows 11, 96 DPI). Platforms derive from it and override what they know.
/// </summary>
public class SystemSettings : ISystemSettings
{
    // Win32 COLOR_* defaults, as 0xRRGGBB (index 25 is unused).
    private static readonly int[] s_defaultColors =
    [
        0xC8C8C8, 0x000000, 0x99B4D1, 0xBFCDDB, 0xF0F0F0, 0xFFFFFF, 0x646464, 0x000000,
        0x000000, 0x000000, 0xB4B4B4, 0xF4F7FC, 0xABABAB, 0x0078D7, 0xFFFFFF, 0xF0F0F0,
        0xA0A0A0, 0x6D6D6D, 0x000000, 0x000000, 0xFFFFFF, 0x696969, 0xE3E3E3, 0x000000,
        0xFFFFE1, 0x000000, 0x0066CC, 0xB9D1EA, 0xD7E4F2, 0x3399FF, 0xF0F0F0,
    ];

    /// <summary>Gets the shared default settings.</summary>
    public static SystemSettings Default { get; } = new();

    /// <inheritdoc/>
    public virtual int DoubleClickTime => 500;

    /// <inheritdoc/>
    public virtual int DoubleClickDistance => 4;

    /// <inheritdoc/>
    public virtual int DragDistance => 4;

    /// <inheritdoc/>
    public virtual bool SwapMouseButtons => false;

    /// <inheritdoc/>
    public virtual int WheelScrollLines => 3;

    /// <inheritdoc/>
    public virtual int MouseHoverTime => 400;

    /// <inheritdoc/>
    public virtual int CaretBlinkTime => 530;

    /// <inheritdoc/>
    public virtual int CaretWidth => 1;

    /// <inheritdoc/>
    public virtual int KeyboardDelay => 1;

    /// <inheritdoc/>
    public virtual int KeyboardSpeed => 31;

    /// <inheritdoc/>
    public virtual int MenuShowDelay => 400;

    /// <inheritdoc/>
    public virtual bool AnimationsEnabled => true;

    /// <inheritdoc/>
    public virtual bool ReduceMotion => !AnimationsEnabled;

    /// <inheritdoc/>
    public virtual bool ReduceTransparency => false;

    /// <inheritdoc/>
    public virtual bool KeyboardCues => false;

    /// <inheritdoc/>
    public virtual bool HighContrast => false;

    /// <inheritdoc/>
    public virtual bool PrefersDarkTheme => false;

    /// <inheritdoc/>
    public virtual Rgb? AccentColor => null;

    /// <inheritdoc/>
    public virtual TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.Latch;

    /// <inheritdoc/>
    public virtual bool? IsOnExternalPower => Desktop.PowerSupply.IsOnExternalPower();

    /// <summary>Gets the family of the user-interface fonts (the default font settings use it).</summary>
    protected virtual string UserInterfaceFontFamily => "Segoe UI";

    /// <inheritdoc/>
    public virtual FontSetting MessageFont => new(UserInterfaceFontFamily, 9);

    /// <inheritdoc/>
    public virtual FontSetting MenuFont => new(UserInterfaceFontFamily, 9);

    /// <inheritdoc/>
    public virtual FontSetting CaptionFont => new(UserInterfaceFontFamily, 9);

    /// <inheritdoc/>
    public virtual FontSetting StatusFont => new(UserInterfaceFontFamily, 9);

    /// <inheritdoc/>
    public virtual FontSetting IconFont => new(UserInterfaceFontFamily, 9);

    /// <inheritdoc/>
    public virtual Rgb GetSystemColor(int index) =>
        index >= 0 && index < s_defaultColors.Length ? Rgb.FromRgb(s_defaultColors[index]) : default;

    /// <inheritdoc/>
    public event EventHandler? Changed;

    /// <summary>Raises <see cref="Changed"/>.</summary>
    protected void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
