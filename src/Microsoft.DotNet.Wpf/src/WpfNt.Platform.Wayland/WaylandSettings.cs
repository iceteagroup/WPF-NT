// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Desktop;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The user's settings on Wayland, which has no XSETTINGS: the XDG desktop portal's settings
/// (<see cref="PortalSettings"/>: the color scheme, accent color and contrast every portal has, and GNOME's fonts,
/// caret blinking, animations, cursor theme and double-click time), else XSETTINGS through XWayland where an X display
/// is there (GNOME runs its settings manager for it). Values neither publishes keep the Windows defaults.
/// <see cref="ISystemSettings.Changed"/> is raised when the portal reports a change.
/// </summary>
internal sealed class WaylandSystemSettings : SystemSettings
{
    private readonly PortalSettings _portal = new();
    private IReadOnlyDictionary<string, object> _values = new Dictionary<string, object>();
    private IReadOnlyDictionary<string, object> _xsettings = new Dictionary<string, object>();

    /// <summary>Reads the settings: the portal (waiting a moment for it at startup), and XSETTINGS when there is an X display.</summary>
    internal void Start()
    {
        if (Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 })
        {
            try
            {
                _xsettings = XSettings.Read() ?? _xsettings;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
            }
        }

        if (Environment.GetEnvironmentVariable("WPFNT_WAYLAND_PORTAL") is "0")
        {
            return;
        }

        _portal.Changed += () =>
        {
            _values = _portal.Values;
            OnChanged();
        };
        System.Threading.Tasks.Task<bool> start = _portal.StartAsync(TimeSpan.FromSeconds(3));
        if (start.Wait(TimeSpan.FromMilliseconds(500)))
        {
            _values = _portal.Values;
        }
        else
        {
            // A portal that is slow to start: its settings apply when they come.
            start.ContinueWith(
                _ =>
                {
                    _values = _portal.Values;
                    OnChanged();
                },
                System.Threading.Tasks.TaskScheduler.Default);
        }
    }

    /// <summary>Uses settings given as the portal's (tests).</summary>
    internal void Update(IReadOnlyDictionary<string, object> values, IReadOnlyDictionary<string, object>? xsettings = null)
    {
        _values = values;
        _xsettings = xsettings ?? new Dictionary<string, object>();
        OnChanged();
    }

    /// <summary>Gets the cursor theme (GNOME's <c>cursor-theme</c>, XSETTINGS' <c>Gtk/CursorThemeName</c>), or null.</summary>
    internal string? CursorTheme => String("org.gnome.desktop.interface.cursor-theme") ?? XString("Gtk/CursorThemeName");

    /// <summary>Gets the cursor size in logical pixels, or 0.</summary>
    internal int CursorSize => Int("org.gnome.desktop.interface.cursor-size") ?? XInt("Gtk/CursorThemeSize") ?? 0;

    public override int DoubleClickTime => Int("org.gnome.desktop.peripherals.mouse.double-click") is int ms and > 0 ? ms : XInt("Net/DoubleClickTime") is int x and > 0 ? x : 400;

    public override int DoubleClickDistance => XInt("Net/DoubleClickDistance") is int px and > 0 ? px : base.DoubleClickDistance;

    public override int DragDistance => XInt("Net/DndDragThreshold") is int px and > 0 ? px : base.DragDistance;

    public override int CaretBlinkTime
    {
        get
        {
            if (Bool("org.gnome.desktop.interface.cursor-blink") is false || XInt("Net/CursorBlink") is 0)
            {
                return int.MaxValue;
            }

            // GNOME and XSETTINGS have the whole period, Win32 (and WPF) the time of one phase.
            int? period = Int("org.gnome.desktop.interface.cursor-blink-time") ?? XInt("Net/CursorBlinkTime");
            return period is int p and > 0 ? Math.Max(100, p / 2) : base.CaretBlinkTime;
        }
    }

    public override bool AnimationsEnabled =>
        Bool("org.gnome.desktop.interface.enable-animations") ?? (XInt("Gtk/EnableAnimations") is int x ? x != 0 : !DesktopMotion.ReduceMotion);

    /// <summary>The portal's <c>color-scheme</c> (1 prefers dark, 2 prefers light), else the GTK theme's name.</summary>
    public override bool PrefersDarkTheme =>
        Int("org.freedesktop.appearance.color-scheme") switch
        {
            1 => true,
            2 => false,
            _ => (String("org.gnome.desktop.interface.gtk-theme") ?? XString("Net/ThemeName")) is { } theme && DesktopSettings.IsDarkThemeName(theme),
        };

    public override Rgb? AccentColor =>
        _values.TryGetValue("org.freedesktop.appearance.accent-color", out object? value) && value is Rgb rgb ? rgb : DesktopSettings.KdeAccent;

    public override bool HighContrast =>
        Int("org.freedesktop.appearance.contrast") is 1 || Bool("org.gnome.desktop.a11y.interface.high-contrast") is true;

    public override FontSetting MessageFont => Font() ?? base.MessageFont;

    public override FontSetting MenuFont => Font() ?? base.MenuFont;

    public override FontSetting StatusFont => Font() ?? base.StatusFont;

    public override FontSetting IconFont => Font() ?? base.IconFont;

    public override FontSetting CaptionFont => Font() ?? base.CaptionFont;

    private FontSetting? Font() =>
        (String("org.gnome.desktop.interface.font-name") ?? XString("Gtk/FontName")) is { } name ? DesktopSettings.ParseFontName(name) : null;

    private int? Int(string key) => _values.TryGetValue(key, out object? value) ? value switch
    {
        int i => i,
        uint u => (int)Math.Min(u, int.MaxValue),
        long l => (int)Math.Clamp(l, int.MinValue, int.MaxValue),
        double d => (int)Math.Round(d),
        _ => null,
    } : null;

    private bool? Bool(string key) => _values.TryGetValue(key, out object? value) && value is bool b ? b : null;

    private string? String(string key) => _values.TryGetValue(key, out object? value) && value is string { Length: > 0 } s ? s : null;

    private int? XInt(string name) => _xsettings.TryGetValue(name, out object? value) && value is int i ? i : null;

    private string? XString(string name) => _xsettings.TryGetValue(name, out object? value) && value is string { Length: > 0 } s ? s : null;
}
