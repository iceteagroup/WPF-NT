// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RelayCrm.Controls;

/// <summary>
/// The colors of the application's own surfaces (the shell, cards, lists, dialogs), taken from the theme in use: the
/// application has no palette of its own. Each <c>Rl.*</c> brush of the application's resources is a color the
/// selected WPF NT theme defines (its window, card, border, accent and status colors, the names the theme gives the
/// modern controls: <c>Modern.Window</c>, <c>KpiPanel.Background</c>, <c>ChipLabel.Primary</c>, ...), or Fluent's
/// names under the Fluent theme, so the views follow any <c>ThemeMode</c> (Bootstrap, Breeze, Android, iOS, Fluent;
/// light or dark) through <c>DynamicResource</c>. Translucent theme colors are laid over the surface they are drawn
/// on, and a text color too faint on its background is moved toward the theme's text color.
/// </summary>
public static class ThemeColors
{
    // Follows the theme: the theme's implicit Button style changes whenever the theme dictionary is replaced.
    private static readonly DependencyProperty ProbeProperty = DependencyProperty.RegisterAttached(
        "Probe", typeof(object), typeof(ThemeColors), new PropertyMetadata(null, (d, e) => OnThemeChanged(e.NewValue)));

    private static readonly Uri s_stylesUri = new("pack://application:,,,/RelayCrm;component/Themes/Relay.xaml", UriKind.Absolute);

    private static bool s_applying;
    private static object s_stylesTheme;

    /// <summary>
    /// Sets the brushes now and again whenever the theme of <paramref name="window"/> changes (also when WPFNT_THEME
    /// or the system's light/dark setting changes it after App.xaml).
    /// </summary>
    public static void Track(FrameworkElement window)
    {
        Apply();
        window.SetResourceReference(ProbeProperty, typeof(Button));
    }

    private static void OnThemeChanged(object themeButtonStyle)
    {
        // Relay's styles are based on the theme's (BasedOn takes the theme's style when Themes/Relay.xaml is read):
        // read them again for this theme, so the styles found from now on (DynamicResource, the views and dialogs
        // made later) are the new theme's.
        Application app = Application.Current;
        if (app is not null && themeButtonStyle is not null && !ReferenceEquals(themeButtonStyle, s_stylesTheme))
        {
            s_stylesTheme = themeButtonStyle;
            var merged = app.Resources.MergedDictionaries;
            for (int i = 0; i < merged.Count; i++)
            {
                if (merged[i].Source is Uri source && source.OriginalString.EndsWith("Themes/Relay.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    merged[i] = new ResourceDictionary { Source = s_stylesUri };
                    break;
                }
            }
        }

        Apply();
    }

    /// <summary>Sets the <c>Rl.*</c> brushes of the application's resources from the theme in use.</summary>
    public static void Apply()
    {
        Application app = Application.Current;
        if (app is null || s_applying)
        {
            return;
        }

        s_applying = true;
        try
        {
            Color page = Find("Modern.Window", "SolidBackgroundFillColorBase") ?? SystemColors.WindowColor;
            Color text = Over(Find("Modern.WindowText", "TextFillColorPrimary") ?? SystemColors.WindowTextColor, page);
            Color surface = Over(Find("KpiPanel.Background", "CardBackgroundFillColorDefault") ?? page, page);
            Color muted = Readable(Over(Find("KpiPanel.Muted", "TextFillColorSecondary") ?? Mix(text, surface, 0.4), surface), surface, text, 4.5);
            Color border = Over(Find("KpiPanel.Border", "CardStrokeColorDefault") ?? Mix(text, surface, 0.85), surface);
            Color rowLine = Over(Find("DataGridViewVisualCell.Border", "DividerStrokeColorDefault") ?? border, surface);
            Color hover = Over(Find("NavigationItem.Hover", "SubtleFillColorSecondary") ?? Mix(text, surface, 0.94), surface);
            Color primary = Over(Find("SegmentedButton.Primary", "AccentFillColorDefaultBrush") ?? SystemColors.AccentColor, surface);
            Color onPrimary = OnFill(Find("SegmentedButton.PrimaryText", "TextOnAccentFillColorPrimary"), primary);
            Color primaryText = Readable(Over(Find("ChipLabel.Primary", "AccentTextFillColorPrimaryBrush") ?? primary, surface), surface, text, 3.0);
            Color selected = Over(Find("NavigationItem.Selected", "SubtleFillColorSecondary") ?? Mix(primary, surface, 0.85), surface);
            Color onSelected = Readable(Over(Find("NavigationItem.SelectedText") ?? primaryText, selected), selected, text, 4.5);
            Color focus = Over(Find("Modern.FocusRing") ?? primary, surface);
            Color danger = Readable(Over(Find("ChipLabel.Danger", "SystemFillColorCritical") ?? Colors.Firebrick, surface), surface, text, 3.0);
            Color dangerFill = Over(Find("ChipLabel.DangerFilled", "SystemFillColorCritical") ?? danger, surface);
            Color dangerSoft = Over(Find("ChipLabel.DangerSoft", "SystemFillColorCriticalBackground") ?? Mix(danger, surface, 0.85), surface);
            Color success = Readable(Over(Find("ChipLabel.Success", "SystemFillColorSuccess") ?? Colors.ForestGreen, surface), surface, text, 3.0);
            Color warning = Readable(Over(Find("ChipLabel.Warning", "SystemFillColorCaution") ?? Colors.DarkOrange, surface), surface, text, 3.0);
            Color warningSoft = Over(Find("ChipLabel.WarningSoft", "SystemFillColorCautionBackground") ?? Mix(warning, surface, 0.85), surface);

            Set(app, "Rl.Page", page);
            Set(app, "Rl.Surface", surface);
            Set(app, "Rl.Text", text);
            Set(app, "Rl.TextSecondary", Mix(text, muted, 0.5));
            Set(app, "Rl.Muted", muted);
            Set(app, "Rl.Subtle", Mix(muted, surface, 0.25));
            Set(app, "Rl.Border", border);
            Set(app, "Rl.RowLine", rowLine);
            Set(app, "Rl.Hover", hover);
            Set(app, "Rl.HeaderBack", Mix(surface, hover, 0.5));
            Set(app, "Rl.Primary", primary);
            Set(app, "Rl.OnPrimary", onPrimary);
            Set(app, "Rl.PrimaryText", primaryText);
            Set(app, "Rl.Selected", selected);
            Set(app, "Rl.OnSelected", onSelected);
            Set(app, "Rl.FocusFrame", focus);
            Set(app, "Rl.Danger", danger);
            Set(app, "Rl.DangerFill", dangerFill);
            Set(app, "Rl.OnDanger", OnFill(Find("ChipLabel.FilledText"), dangerFill));
            Set(app, "Rl.DangerSoft", dangerSoft);
            Set(app, "Rl.Success", success);
            Set(app, "Rl.Warning", warning);
            Set(app, "Rl.WarningSoft", warningSoft);
        }
        finally
        {
            s_applying = false;
        }
    }

    /// <summary>A color of the theme: the first of <paramref name="keys"/> that is a color (or a solid brush).</summary>
    public static Color? Find(params string[] keys)
    {
        foreach (string key in keys)
        {
            switch (Application.Current?.TryFindResource(key))
            {
                case Color c:
                    return c;
                case SolidColorBrush b:
                    return b.Color;
            }
        }

        return null;
    }

    private static void Set(Application app, string key, Color color)
    {
        if (app.Resources[key] is SolidColorBrush old && old.Color == color)
        {
            return;
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        app.Resources[key] = brush;
    }

    /// <summary><paramref name="top"/> drawn over the opaque <paramref name="bottom"/>.</summary>
    private static Color Over(Color top, Color bottom) => Mix(bottom, Color.FromRgb(top.R, top.G, top.B), top.A / 255.0);

    /// <summary>The color <paramref name="t"/> of the way from <paramref name="a"/> to <paramref name="b"/> (opaque).</summary>
    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary><paramref name="fore"/>, moved toward <paramref name="text"/> until it reaches <paramref name="ratio"/> on <paramref name="back"/>.</summary>
    private static Color Readable(Color fore, Color back, Color text, double ratio)
    {
        for (double t = 0; t <= 1.0001; t += 0.1)
        {
            Color c = Mix(fore, text, t);
            if (Contrast(c, back) >= ratio)
            {
                return c;
            }
        }

        return text;
    }

    /// <summary>The theme's text color on a fill, or white or black (whichever reads better) when it has none or it is too faint.</summary>
    private static Color OnFill(Color? themed, Color fill)
    {
        if (themed is Color c && Contrast(Over(c, fill), fill) >= 3.0)
        {
            return Over(c, fill);
        }

        return Contrast(Colors.White, fill) >= Contrast(Colors.Black, fill) ? Colors.White : Colors.Black;
    }

    private static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
