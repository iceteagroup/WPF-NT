// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace WpfNt.Platform.Interop;

/// <summary>
/// user32's system metrics and parameters outside Win32 (<c>GetSystemMetrics</c>, <c>SystemParametersInfo</c>):
/// values from the platform's <see cref="ISystemSettings"/> and screens, with Windows' defaults for the metrics that
/// only make sense on Windows (WPF's themes are designed around them). WPF NT's own <c>user32</c> stand-ins
/// (<c>MS.Internal.WpfNt.Interop.User32</c>) and the Win32 compatibility layer (<c>WpfNt.Win32Compat</c>) both answer
/// from here, so WPF and the application see the same values.
/// </summary>
public static class Win32SystemMetrics
{
    /// <summary>The <c>GetSystemMetrics</c> value of an <c>SM_*</c> index (0 for the feature flags WPF NT does not have).</summary>
    public static int GetSystemMetric(int index) => GetSystemMetric(index, PlatformServices.Current);

    /// <summary>The <c>GetSystemMetrics</c> value of an <c>SM_*</c> index on a platform.</summary>
    public static int GetSystemMetric(int index, IPlatform platform)
    {
        IReadOnlyList<Screen> screens = platform.Screens.All;
        Screen primary = screens[Win32Handles.PrimaryIndex(screens)];
        PixelRect virtualScreen = VirtualScreen(screens);
        ISystemSettings settings = platform.SystemSettings;
        return index switch
        {
            0 => primary.Bounds.Width, // SM_CXSCREEN
            1 => primary.Bounds.Height, // SM_CYSCREEN
            78 => virtualScreen.Width, // SM_CXVIRTUALSCREEN
            79 => virtualScreen.Height, // SM_CYVIRTUALSCREEN
            76 => virtualScreen.X, // SM_XVIRTUALSCREEN
            77 => virtualScreen.Y, // SM_YVIRTUALSCREEN
            16 => primary.WorkArea.Width, // SM_CXFULLSCREEN
            17 => primary.WorkArea.Height - 23, // SM_CYFULLSCREEN
            61 => primary.WorkArea.Width + 16, // SM_CXMAXIMIZED
            62 => primary.WorkArea.Height + 16, // SM_CYMAXIMIZED
            59 => virtualScreen.Width + 12, // SM_CXMAXTRACK
            60 => virtualScreen.Height + 12, // SM_CYMAXTRACK
            36 or 37 => settings.DoubleClickDistance, // SM_CXDOUBLECLK, SM_CYDOUBLECLK
            68 or 69 => settings.DragDistance, // SM_CXDRAG, SM_CYDRAG
            23 => settings.SwapMouseButtons ? 1 : 0, // SM_SWAPBUTTON
            19 or 75 => 1, // SM_MOUSEPRESENT, SM_MOUSEWHEELPRESENT
            43 => 3, // SM_CMOUSEBUTTONS
            2 or 3 or 20 or 21 or 9 or 10 => 17, // scroll bar arrows and thumbs
            4 => 23, // SM_CYCAPTION
            5 or 6 or 83 or 84 => 1, // SM_CXBORDER, SM_CYBORDER, SM_CXFOCUSBORDER, SM_CYFOCUSBORDER
            45 or 46 => 2, // SM_CXEDGE, SM_CYEDGE
            7 or 8 => 3, // SM_CXFIXEDFRAME, SM_CYFIXEDFRAME
            32 or 33 => 4, // SM_CXSIZEFRAME, SM_CYSIZEFRAME
            11 or 12 or 13 or 14 => 32, // SM_CXICON, SM_CYICON, SM_CXCURSOR, SM_CYCURSOR
            49 or 50 => 16, // SM_CXSMICON, SM_CYSMICON
            15 => 20, // SM_CYMENU
            71 or 72 => 15, // SM_CXMENUCHECK, SM_CYMENUCHECK
            54 or 55 => 19, // SM_CXMENUSIZE, SM_CYMENUSIZE
            30 => 36, // SM_CXSIZE
            31 => 22, // SM_CYSIZE
            52 or 53 => 22, // SM_CXSMSIZE, SM_CYSMSIZE
            28 or 34 => 136, // SM_CXMIN, SM_CXMINTRACK
            29 or 35 => 39, // SM_CYMIN, SM_CYMINTRACK
            57 or 47 => 160, // SM_CXMINIMIZED, SM_CXMINSPACING
            58 or 48 => 28, // SM_CYMINIMIZED, SM_CYMINSPACING
            38 or 39 => 75, // SM_CXICONSPACING, SM_CYICONSPACING
            81 => 1, // SM_SAMEDISPLAYFORMAT
            _ => 0, // Feature flags (pen, tablet, media center, remote session, IMM, Middle East, ...): off.
        };
    }

    /// <summary>An integer <c>SystemParametersInfo</c> value (<c>SPI_GET*</c> with an <c>int</c> result), or null.</summary>
    public static int? GetIntParameter(int action) => GetIntParameter(action, PlatformServices.Current.SystemSettings);

    /// <summary>An integer <c>SystemParametersInfo</c> value from the given settings, or null.</summary>
    public static int? GetIntParameter(int action, ISystemSettings s) => action switch
    {
        0x0016 => s.KeyboardDelay, // SPI_GETKEYBOARDDELAY
        0x000A => s.KeyboardSpeed, // SPI_GETKEYBOARDSPEED
        0x006A => s.MenuShowDelay, // SPI_GETMENUSHOWDELAY
        0x0068 => s.WheelScrollLines, // SPI_GETWHEELSCROLLLINES
        0x0066 => s.MouseHoverTime, // SPI_GETMOUSEHOVERTIME
        0x0062 or 0x0064 => s.DoubleClickDistance, // SPI_GETMOUSEHOVERWIDTH, SPI_GETMOUSEHOVERHEIGHT
        0x2006 => s.CaretWidth, // SPI_GETCARETWIDTH
        0x200E or 0x2010 => 1, // SPI_GETFOCUSBORDERWIDTH, SPI_GETFOCUSBORDERHEIGHT
        0x0005 => 1, // SPI_GETBORDER
        0x2004 => 3, // SPI_GETFOREGROUNDFLASHCOUNT
        0x2002 => 0, // SPI_GETACTIVEWNDTRKTIMEOUT
        0x0070 => 10, // SPI_GETMOUSESPEED
        0x200A => 2, // SPI_GETFONTSMOOTHINGTYPE: ClearType
        0x200C => 1200, // SPI_GETFONTSMOOTHINGCONTRAST
        _ => null,
    };

    /// <summary>A boolean <c>SystemParametersInfo</c> value (<c>SPI_GET*</c> with a <c>BOOL</c> result), or null.</summary>
    public static bool? GetBoolParameter(int action) => GetBoolParameter(action, PlatformServices.Current.SystemSettings);

    /// <summary>A boolean <c>SystemParametersInfo</c> value from the given settings, or null.</summary>
    public static bool? GetBoolParameter(int action, ISystemSettings s)
    {
        bool animations = s.AnimationsEnabled;
        return action switch
        {
            0x100A => s.KeyboardCues, // SPI_GETKEYBOARDCUES
            0x1042 => animations, // SPI_GETCLIENTAREAANIMATION
            0x103E => animations, // SPI_GETUIEFFECTS
            0x1002 or 0x1012 => animations, // SPI_GETMENUANIMATION, SPI_GETMENUFADE
            0x1016 or 0x1018 => animations, // SPI_GETTOOLTIPANIMATION, SPI_GETTOOLTIPFADE
            0x1004 => animations, // SPI_GETCOMBOBOXANIMATION
            0x1006 => animations, // SPI_GETLISTBOXSMOOTHSCROLLING
            0x1014 => animations, // SPI_GETSELECTIONFADE
            0x100E => true, // SPI_GETHOTTRACKING
            0x1024 or 0x101A => true, // SPI_GETDROPSHADOW, SPI_GETCURSORSHADOW
            0x1022 => true, // SPI_GETFLATMENU
            0x1008 => true, // SPI_GETGRADIENTCAPTIONS
            0x004A => true, // SPI_GETFONTSMOOTHING
            0x0026 => true, // SPI_GETDRAGFULLWINDOWS
            0x0019 => true, // SPI_GETICONTITLEWRAP
            0x1020 => true, // SPI_GETMOUSEVANISH
            0x1010 => true, // SPI_GETSTYLUSHOTTRACKING
            0x001B => false, // SPI_GETMENUDROPALIGNMENT
            0x005F => false, // SPI_GETSNAPTODEFBUTTON
            0x1000 => false, // SPI_GETACTIVEWINDOWTRACKING
            0x0044 => false, // SPI_GETKEYBOARDPREF
            _ => null,
        };
    }

    /// <summary>The primary screen's work area (<c>SPI_GETWORKAREA</c>).</summary>
    public static PixelRect WorkArea
    {
        get
        {
            IReadOnlyList<Screen> screens = PlatformServices.Current.Screens.All;
            return screens[Win32Handles.PrimaryIndex(screens)].WorkArea;
        }
    }

    /// <summary>The system DPI: 96 times the primary screen's scale (what font heights in pixels are relative to).</summary>
    public static int SystemDpi
    {
        get
        {
            IReadOnlyList<Screen> screens = PlatformServices.Current.Screens.All;
            return (int)Math.Round(96 * screens[Win32Handles.PrimaryIndex(screens)].Scale);
        }
    }

    /// <summary>A <c>LOGFONT</c>'s <c>lfHeight</c> for a font setting: minus its size in pixels of the system DPI.</summary>
    public static int LogFontHeight(FontSetting font) => -(int)Math.Round(font.SizeInPoints * SystemDpi / 72, MidpointRounding.AwayFromZero);

    /// <summary>The non-client sizes of <c>NONCLIENTMETRICS</c> (Windows' defaults at 96 DPI).</summary>
    public static (int BorderWidth, int ScrollWidth, int ScrollHeight, int CaptionWidth, int CaptionHeight, int SmCaptionWidth, int SmCaptionHeight, int MenuWidth, int MenuHeight) NonClientSizes
        => (1, 17, 17, 36, 22, 22, 22, 19, 19);

    /// <summary>The union of the screens' bounds.</summary>
    public static PixelRect VirtualScreen(IReadOnlyList<Screen> screens)
    {
        PixelRect bounds = screens[0].Bounds;
        for (int i = 1; i < screens.Count; i++)
        {
            bounds = bounds.Union(screens[i].Bounds);
        }

        return bounds;
    }
}
