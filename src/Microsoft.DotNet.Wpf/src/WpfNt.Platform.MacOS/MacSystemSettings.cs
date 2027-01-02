// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The user's settings from AppKit: the appearance (dark or light, <c>NSApp.effectiveAppearance</c>), the accent color
/// (<c>controlAccentColor</c>), increased contrast and reduced motion (<c>NSWorkspace</c>'s accessibility display
/// options), the double-click interval and key repeat (<c>NSEvent</c>), the system font sizes (<c>NSFont</c>, as WPF
/// points: 13 Mac points are 13 device-independent pixels). Re-read when the system notifies a change.
/// </summary>
internal sealed class MacSystemSettings : SystemSettings
{
    private readonly MacPlatform _platform;
    private readonly System.Threading.Lock _lock = new();
    private Values? _values;

    internal MacSystemSettings(MacPlatform platform) => _platform = platform;

    public override int DoubleClickTime => Current.DoubleClickTime;

    public override int KeyboardDelay => Current.KeyboardDelay;

    public override int KeyboardSpeed => Current.KeyboardSpeed;

    public override bool AnimationsEnabled => !Current.ReduceMotion;

    public override bool ReduceTransparency => Current.ReduceTransparency;

    public override bool HighContrast => Current.IncreaseContrast;

    public override bool PrefersDarkTheme => Current.Dark;

    public override Rgb? AccentColor => Current.Accent;

    protected override string UserInterfaceFontFamily => "Helvetica Neue";

    public override FontSetting MessageFont => new(UserInterfaceFontFamily, ToWpfPoints(Current.SystemFontSize));

    public override FontSetting MenuFont => new(UserInterfaceFontFamily, ToWpfPoints(Current.MenuFontSize));

    public override FontSetting CaptionFont => new(UserInterfaceFontFamily, ToWpfPoints(Current.SystemFontSize), 600);

    public override FontSetting StatusFont => new(UserInterfaceFontFamily, ToWpfPoints(Current.SmallFontSize));

    public override FontSetting IconFont => new(UserInterfaceFontFamily, ToWpfPoints(Current.SmallFontSize));

    public override Rgb GetSystemColor(int index)
    {
        // COLOR_HIGHLIGHT (13) and COLOR_HOTLIGHT (26): the accent color, as macOS selects with it.
        if (index is 13 or 26 && Current.Accent is { } accent)
        {
            return accent;
        }

        return base.GetSystemColor(index);
    }

    /// <summary>A Mac font size (points of the user interface) as WPF points (3/4 of a device-independent pixel).</summary>
    internal static double ToWpfPoints(double macPoints) => Math.Round(macPoints * 0.75 * 4) / 4;

    /// <summary>The key repeat delay in seconds as Win32's 0 (250 ms) to 3 (1 s).</summary>
    internal static int KeyboardDelayIndex(double seconds) => Math.Clamp((int)Math.Round((seconds - 0.25) / 0.25), 0, 3);

    /// <summary>The key repeat interval in seconds as Win32's 0 (2.5 per second) to 31 (30 per second).</summary>
    internal static int KeyboardSpeedIndex(double interval)
    {
        if (interval <= 0)
        {
            return 31;
        }

        double rate = 1 / interval;
        return Math.Clamp((int)Math.Round((rate - 2.5) * 31 / 27.5), 0, 31);
    }

    /// <summary>The settings changed: they are read again.</summary>
    internal void Invalidate()
    {
        lock (_lock)
        {
            _values = null;
        }

        OnChanged();
    }

    private Values Current
    {
        get
        {
            lock (_lock)
            {
                return _values ??= Read();
            }
        }
    }

    private Values Read()
    {
        var values = new Values();
        if (ObjC.EnsureLoaded() is not null)
        {
            return values;
        }

        nint pool = ObjC.PoolPush();
        try
        {
            nint nsEvent = ObjC.Class("NSEvent");
            values.DoubleClickTime = Math.Clamp((int)Math.Round(ObjC.SendDouble(nsEvent, "doubleClickInterval") * 1000), 100, 5000);
            values.KeyboardDelay = KeyboardDelayIndex(ObjC.SendDouble(nsEvent, "keyRepeatDelay"));
            values.KeyboardSpeed = KeyboardSpeedIndex(ObjC.SendDouble(nsEvent, "keyRepeatInterval"));

            nint workspace = ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace");
            values.ReduceMotion = ObjC.SendBool(workspace, "accessibilityDisplayShouldReduceMotion");
            values.ReduceTransparency = ObjC.SendBool(workspace, "accessibilityDisplayShouldReduceTransparency");
            values.IncreaseContrast = ObjC.SendBool(workspace, "accessibilityDisplayShouldIncreaseContrast");

            values.Dark = IsDark();
            values.Accent = Accent();

            nint font = ObjC.Class("NSFont");
            values.SystemFontSize = Size(ObjC.SendDouble(font, "systemFontSize"), 13);
            values.SmallFontSize = Size(ObjC.SendDouble(font, "smallSystemFontSize"), 11);
            nint menuFont = ObjC.SendDouble(font, "menuFontOfSize:", 0);
            values.MenuFontSize = Size(menuFont == 0 ? 0 : ObjC.SendDouble(menuFont, "pointSize"), 13);
        }
        finally
        {
            ObjC.PoolPop(pool);
        }

        MacPlatform.Log($"settings: dark={values.Dark} accent={values.Accent} double-click={values.DoubleClickTime} font={values.SystemFontSize}");
        return values;
    }

    private static double Size(double value, double fallback) => value > 0 ? value : fallback;

    /// <summary>
    /// What a double click on a title bar does (System Settings, Desktop &amp; Dock), read when it happens:
    /// <c>AppleActionOnDoubleClick</c>, else the older <c>AppleMiniaturizeOnDoubleClick</c> (main thread).
    /// </summary>
    internal static MacCaptionDoubleClick CaptionDoubleClickAction()
    {
        nint pool = ObjC.PoolPush();
        try
        {
            nint defaults = ObjC.Send(ObjC.Class("NSUserDefaults"), "standardUserDefaults");
            string? action = ObjC.ToManagedString(ObjC.Send(defaults, "stringForKey:", ObjC.NSString("AppleActionOnDoubleClick")));
            nint legacyKey = ObjC.NSString("AppleMiniaturizeOnDoubleClick");
            bool? miniaturize = ObjC.Send(defaults, "objectForKey:", legacyKey) == 0 ? null : ObjC.SendBool(defaults, "boolForKey:", legacyKey);
            return MacWindowChrome.DoubleClickAction(action, miniaturize);
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    private bool IsDark()
    {
        nint appearance = _platform.Application != 0 ? ObjC.Send(_platform.Application, "effectiveAppearance") : 0;
        if (appearance != 0)
        {
            nint names = ObjC.NSArray([ObjC.NSString("NSAppearanceNameAqua"), ObjC.NSString("NSAppearanceNameDarkAqua")]);
            string? best = ObjC.ToManagedString(ObjC.Send(appearance, "bestMatchFromAppearancesWithNames:", names));
            return best == "NSAppearanceNameDarkAqua";
        }

        nint defaults = ObjC.Send(ObjC.Class("NSUserDefaults"), "standardUserDefaults");
        return ObjC.ToManagedString(ObjC.Send(defaults, "stringForKey:", ObjC.NSString("AppleInterfaceStyle"))) == "Dark";
    }

    private static Rgb? Accent()
    {
        nint color = ObjC.Send(ObjC.Class("NSColor"), "controlAccentColor");
        nint srgb = color == 0 ? 0 : ObjC.Send(color, "colorUsingColorSpace:", ObjC.Send(ObjC.Class("NSColorSpace"), "sRGBColorSpace"));
        if (srgb == 0)
        {
            return null;
        }

        static byte Channel(double value) => (byte)Math.Clamp((int)Math.Round(value * 255), 0, 255);
        return new Rgb(Channel(ObjC.SendDouble(srgb, "redComponent")), Channel(ObjC.SendDouble(srgb, "greenComponent")), Channel(ObjC.SendDouble(srgb, "blueComponent")));
    }

    private sealed class Values
    {
        public int DoubleClickTime { get; set; } = 500;

        public int KeyboardDelay { get; set; } = 1;

        public int KeyboardSpeed { get; set; } = 31;

        public bool ReduceMotion { get; set; }

        public bool ReduceTransparency { get; set; }

        public bool IncreaseContrast { get; set; }

        public bool Dark { get; set; }

        public Rgb? Accent { get; set; }

        public double SystemFontSize { get; set; } = 13;

        public double SmallFontSize { get; set; } = 11;

        public double MenuFontSize { get; set; } = 13;
    }
}
