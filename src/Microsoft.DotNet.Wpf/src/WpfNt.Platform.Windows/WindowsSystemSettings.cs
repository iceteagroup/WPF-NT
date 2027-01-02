// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The user's settings as Windows reports them: <c>SystemParametersInfo</c>, <c>GetSystemMetrics</c>,
/// <c>GetSysColor</c>, the double-click and caret times, the non-client fonts (at 96 DPI, in points), high contrast,
/// and from the registry the dark app mode (<c>AppsUseLightTheme</c>) and the accent color (DWM's
/// <c>AccentColor</c>). Read when asked; <see cref="ISystemSettings.Changed"/> is raised on <c>WM_SETTINGCHANGE</c>,
/// <c>WM_SYSCOLORCHANGE</c>, <c>WM_THEMECHANGED</c> and <c>WM_DWMCOLORIZATIONCOLORCHANGED</c>.
/// </summary>
internal sealed unsafe class WindowsSystemSettings : SystemSettings
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";

    public override int DoubleClickTime => (int)Math.Min(Win32.GetDoubleClickTime(), int.MaxValue);

    public override int DoubleClickDistance => Win32.GetSystemMetrics(Win32.SM_CXDOUBLECLK);

    public override int DragDistance => Win32.GetSystemMetrics(Win32.SM_CXDRAG);

    public override bool SwapMouseButtons => Win32.GetSystemMetrics(Win32.SM_SWAPBUTTON) != 0;

    // Touch screens: Windows' DirectManipulation chains a pan that reaches the end of a viewport to the parent viewport
    // during the manipulation, inertia included (WinUI's ScrollViewer.IsVerticalScrollChainingEnabled, true by default;
    // the -ms-scroll-chaining "chained" of Edge's legacy engine). WPF's manipulation of a scroll viewer follows it.
    public override TouchScrollChainingPolicy TouchScrollChaining => TouchScrollChainingPolicy.HandOver;

    public override int WheelScrollLines => (int)Math.Min(GetUInt(Win32.SPI_GETWHEELSCROLLLINES, 3), int.MaxValue);

    public override int MouseHoverTime => (int)GetUInt(Win32.SPI_GETMOUSEHOVERTIME, 400);

    public override int CaretBlinkTime => CaretBlink(Win32.GetCaretBlinkTime());

    public override int CaretWidth => (int)GetUInt(Win32.SPI_GETCARETWIDTH, 1);

    public override int KeyboardDelay => (int)GetUInt(Win32.SPI_GETKEYBOARDDELAY, 1);

    public override int KeyboardSpeed => (int)GetUInt(Win32.SPI_GETKEYBOARDSPEED, 31);

    public override int MenuShowDelay => (int)GetUInt(Win32.SPI_GETMENUSHOWDELAY, 400);

    public override bool AnimationsEnabled => GetBool(Win32.SPI_GETCLIENTAREAANIMATION, true);

    public override bool KeyboardCues => GetBool(Win32.SPI_GETKEYBOARDCUES, false);

    public override bool HighContrast
    {
        get
        {
            var hc = new Win32.HIGHCONTRASTW { CbSize = (uint)sizeof(Win32.HIGHCONTRASTW) };
            return Win32.SystemParametersInfo(Win32.SPI_GETHIGHCONTRAST, hc.CbSize, &hc, 0) && (hc.DwFlags & Win32.HCF_HIGHCONTRASTON) != 0;
        }
    }

    // Settings > Personalization > Colors > Transparency effects.
    public override bool ReduceTransparency => Win32.ReadUserDword(PersonalizeKey, "EnableTransparency") == 0;

    public override bool PrefersDarkTheme => Win32.ReadUserDword(PersonalizeKey, "AppsUseLightTheme") == 0;

    public override Rgb? AccentColor => Win32.ReadUserDword(DwmKey, "AccentColor") is uint abgr ? FromAbgr(abgr) : null;

    public override FontSetting MessageFont => NonClientFont(static m => m.LfMessageFont) ?? base.MessageFont;

    public override FontSetting MenuFont => NonClientFont(static m => m.LfMenuFont) ?? base.MenuFont;

    public override FontSetting CaptionFont => NonClientFont(static m => m.LfCaptionFont) ?? base.CaptionFont;

    public override FontSetting StatusFont => NonClientFont(static m => m.LfStatusFont) ?? base.StatusFont;

    public override FontSetting IconFont
    {
        get
        {
            Win32.LOGFONTW font;
            return Win32.SystemParametersInfoForDpi(Win32.SPI_GETICONTITLELOGFONT, (uint)sizeof(Win32.LOGFONTW), &font, 0, 96)
                ? ToFontSetting(font.FaceName, font.LfHeight, font.LfWeight, font.LfItalic != 0)
                : base.IconFont;
        }
    }

    public override Rgb GetSystemColor(int index) => index is >= 0 and <= 30 ? FromColorRef(Win32.GetSysColor(index)) : base.GetSystemColor(index);

    /// <summary>Raises <see cref="ISystemSettings.Changed"/> (a setting broadcast arrived).</summary>
    internal void RaiseChanged() => OnChanged();

    /// <summary>A Win32 <c>COLORREF</c> (0x00BBGGRR) as a color.</summary>
    internal static Rgb FromColorRef(uint colorRef) => new((byte)colorRef, (byte)(colorRef >> 8), (byte)(colorRef >> 16));

    /// <summary>DWM's <c>AccentColor</c> (0xAABBGGRR) as a color.</summary>
    internal static Rgb FromAbgr(uint abgr) => new((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));

    /// <summary>A <c>LOGFONT</c> read at 96 DPI as a font setting (its height is in pixels; negative is the character height).</summary>
    internal static FontSetting ToFontSetting(string face, int height, int weight, bool italic) =>
        new(string.IsNullOrEmpty(face) ? "Segoe UI" : face, Math.Round(Math.Abs(height) * 72.0 / 96.0 * 4) / 4, weight <= 0 ? 400 : weight, italic);

    /// <summary><c>GetCaretBlinkTime</c> (<c>INFINITE</c> when the caret does not blink) as the setting.</summary>
    internal static int CaretBlink(uint time) => time is uint.MaxValue or 0 ? int.MaxValue : (int)Math.Min(time, int.MaxValue);

    private static FontSetting? NonClientFont(Func<Win32.NONCLIENTMETRICSW, Win32.LOGFONTW> select)
    {
        var metrics = new Win32.NONCLIENTMETRICSW { CbSize = (uint)sizeof(Win32.NONCLIENTMETRICSW) };
        if (!Win32.SystemParametersInfoForDpi(Win32.SPI_GETNONCLIENTMETRICS, metrics.CbSize, &metrics, 0, 96))
        {
            return null;
        }

        Win32.LOGFONTW font = select(metrics);
        return ToFontSetting(font.FaceName, font.LfHeight, font.LfWeight, font.LfItalic != 0);
    }

    private static uint GetUInt(uint action, uint fallback)
    {
        uint value = 0;
        return Win32.SystemParametersInfo(action, 0, &value, 0) ? value : fallback;
    }

    private static bool GetBool(uint action, bool fallback)
    {
        int value = 0;
        return Win32.SystemParametersInfo(action, 0, &value, 0) ? value != 0 : fallback;
    }
}
