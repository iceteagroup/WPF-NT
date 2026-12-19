// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace WpfNt.Platform.X11;

/// <summary>
/// The user's settings on X11: the XSETTINGS manager's settings (GNOME, Xfce, KDE's xsettingsd and others publish
/// them: double-click time and distance, drag threshold, caret blink, theme name, font, DPI, animations) and the
/// resource database's <c>Xft.dpi</c>. Values a desktop does not publish keep the Windows defaults.
/// <see cref="ISystemSettings.Changed"/> is raised when the manager publishes new settings.
/// </summary>
internal sealed class X11SystemSettings : SystemSettings
{
    private IReadOnlyDictionary<string, object> _settings = new Dictionary<string, object>();
    private double _resourceDpi;

    /// <summary>Gets the XSETTINGS values (int, string or <see cref="Rgb"/>).</summary>
    internal IReadOnlyDictionary<string, object> Values => _settings;

    /// <summary>Gets the user-interface scale: XSETTINGS <c>Xft/DPI</c>, else <c>Xft.dpi</c>, divided by 96 (1 when neither is set).</summary>
    internal double Scale
    {
        get
        {
            double dpi = Int("Xft/DPI") is int xftDpi and > 0 ? xftDpi / 1024.0 : _resourceDpi;
            return ScaleFromDpi(dpi);
        }
    }

    /// <summary>The scale of a DPI: steps of 1/4 as desktops offer them; 1 for unset or implausible values.</summary>
    internal static double ScaleFromDpi(double dpi) =>
        dpi is < 48 or > 960 or double.NaN ? 1.0 : Math.Max(1.0, Math.Round(dpi / 96.0 * 4, MidpointRounding.AwayFromZero) / 4);

    /// <summary>Replaces the settings (UI thread); returns whether anything changed.</summary>
    internal bool Update(IReadOnlyDictionary<string, object> settings, double resourceDpi)
    {
        bool changed = resourceDpi != _resourceDpi || !Same(settings, _settings);
        _settings = settings;
        _resourceDpi = resourceDpi;
        if (changed)
        {
            OnChanged();
        }

        return changed;
    }

    public override int DoubleClickTime => Int("Net/DoubleClickTime") is int ms and > 0 ? ms : 400;

    public override int DoubleClickDistance => Int("Net/DoubleClickDistance") is int px and > 0 ? px : base.DoubleClickDistance;

    public override int DragDistance => Int("Net/DndDragThreshold") is int px and > 0 ? px : base.DragDistance;

    public override int CaretBlinkTime
    {
        get
        {
            if (Int("Net/CursorBlink") is 0)
            {
                return int.MaxValue;
            }

            // XSETTINGS has the whole period, Win32 (and WPF) the time of one phase.
            return Int("Net/CursorBlinkTime") is int period and > 0 ? Math.Max(100, period / 2) : base.CaretBlinkTime;
        }
    }

    public override bool AnimationsEnabled => Int("Gtk/EnableAnimations") is not 0;

    public override bool PrefersDarkTheme =>
        Int("Gtk/ApplicationPreferDarkTheme") is 1
        || (String("Net/ThemeName") is { } theme && IsDarkThemeName(theme));

    /// <summary>
    /// The accent color: an XSETTINGS color <c>Gtk/AccentColor</c> or <c>Net/AccentColor</c> where a settings manager
    /// publishes one (xsettingsd configurations), else KDE Plasma's <c>AccentColor</c> (<c>kdeglobals</c>, section
    /// <c>General</c>). GNOME's accent (<c>org.gnome.desktop.interface accent-color</c>) is not on X11's settings and is
    /// not read; without one WPF uses Windows 11's default accent.
    /// </summary>
    public override Rgb? AccentColor =>
        (_settings.TryGetValue("Gtk/AccentColor", out object? value) || _settings.TryGetValue("Net/AccentColor", out value)) && value is Rgb rgb
            ? rgb
            : KdeAccent;

    private static Rgb? KdeAccent => Desktop.DesktopSettings.KdeAccent;

    /// <summary>Parses KDE's accent color (<see cref="Desktop.DesktopSettings.ParseKdeAccent"/>).</summary>
    internal static Rgb? ParseKdeAccent(string text) => Desktop.DesktopSettings.ParseKdeAccent(text);

    public override bool HighContrast => String("Net/ThemeName") is { } theme && theme.Contains("HighContrast", StringComparison.OrdinalIgnoreCase);

    public override FontSetting MessageFont => Font() ?? base.MessageFont;

    public override FontSetting MenuFont => Font() ?? base.MenuFont;

    public override FontSetting StatusFont => Font() ?? base.StatusFont;

    public override FontSetting IconFont => Font() ?? base.IconFont;

    public override FontSetting CaptionFont => Font() ?? base.CaptionFont;

    /// <summary>Whether a GTK theme name is a dark variant (<see cref="Desktop.DesktopSettings.IsDarkThemeName"/>).</summary>
    internal static bool IsDarkThemeName(string theme) => Desktop.DesktopSettings.IsDarkThemeName(theme);

    private FontSetting? Font() => String("Gtk/FontName") is { } name && ParseFontName(name) is { } font ? font : null;

    /// <summary>Parses a Pango font description (<see cref="Desktop.DesktopSettings.ParseFontName"/>).</summary>
    internal static FontSetting? ParseFontName(string description) => Desktop.DesktopSettings.ParseFontName(description);

    /// <summary>Parses the XSETTINGS property (<see cref="Desktop.XSettings.Parse"/>, shared with the SDL backend).</summary>
    internal static Dictionary<string, object> ParseXSettings(ReadOnlySpan<byte> data) => Desktop.XSettings.Parse(data);

    /// <summary>Reads <c>Xft.dpi</c> from the resource database string (<c>RESOURCE_MANAGER</c>); 0 when absent.</summary>
    internal static double ParseResourceDpi(string? resources)
    {
        if (string.IsNullOrEmpty(resources))
        {
            return 0;
        }

        foreach (string raw in resources.Split('\n'))
        {
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string key = line[..colon].Trim();
            if (key is "Xft.dpi" or "*dpi" or "Xft*dpi" && double.TryParse(line[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double dpi))
            {
                return dpi;
            }
        }

        return 0;
    }

    private int? Int(string name) => _settings.TryGetValue(name, out object? value) && value is int i ? i : null;

    private string? String(string name) => _settings.TryGetValue(name, out object? value) && value is string s && s.Length > 0 ? s : null;

    private static bool Same(IReadOnlyDictionary<string, object> a, IReadOnlyDictionary<string, object> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (KeyValuePair<string, object> pair in a)
        {
            if (!b.TryGetValue(pair.Key, out object? other) || !Equals(pair.Value, other))
            {
                return false;
            }
        }

        return true;
    }
}
