// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using MS.Internal.WindowsRuntime.Windows.UI.ViewManagement;


namespace System.Windows;

internal static class AccentColorHelper
{

    #region Internal Methods

    internal static Color GetAccentColor(UISettingsRCW.UIColorType uiColorType = UISettingsRCW.UIColorType.Accent)
    {
        // WPF NT: the application's accent (WpfNt.Theming.Accent.Color), when set, replaces the system's on every
        // platform, its shades derived as for a platform accent.
        if (Override is { } accent)
        {
            return MS.Internal.WpfNt.Media.PlatformAccentColors.FromAccent(accent, uiColorType);
        }

        // WPF NT: WinRT's UISettings exists only on Windows. Elsewhere the platform's accent color with derived shades,
        // else Windows 11's default palette (MS.Internal.WpfNt.Media.PlatformAccentColors); on Windows without
        // UISettings, the per-shade default UISettings returns (the same palette).
        if (!OperatingSystem.IsWindows())
        {
            return MS.Internal.WpfNt.Media.PlatformAccentColors.GetColor(uiColorType);
        }

        UISettings.TryGetColorValue(uiColorType, out Color color);
        return color;
    }

    #endregion

    #region Internal Properties

    /// <summary>WPF NT: the application's accent color (<c>WpfNt.Theming.Accent.Color</c>), or null for the system's.</summary>
    internal static Color? Override { get; set; }

    internal static Color SystemAccentColor
    {
        get
        {
            return GetAccentColor(UISettingsRCW.UIColorType.Accent);
        }
    }

    private static UISettings UISettings
    {
        get
        {
            if (_uiSettings == null)
            {
                _uiSettings = new UISettings();
            }

            return _uiSettings;
        }
    }

    #endregion

    #region Private Fields

    private static UISettings _uiSettings = null;

    #endregion
}