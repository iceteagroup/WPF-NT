// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Colors of the modern controls. Every color has a palette name (e.g. <c>"ChipLabel.Success"</c>); an application
/// restyles a control by defining a <see cref="Color"/> or <see cref="SolidColorBrush"/> resource with that key
/// anywhere above the control (control, window or application resources). When no resource exists, the light or dark
/// default is used, chosen by the inherited <see cref="IsDarkProperty"/>. The defaults come from the Wisej.NET theme
/// mixins (<c>*.mixin.theme</c>) of each control; dark defaults are tuned for a dark background.
/// </summary>
public static class ModernTheme
{
    private static readonly ConcurrentDictionary<uint, SolidColorBrush> s_brushes = new();
    private static readonly ConcurrentDictionary<string, Color> s_parsed = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the modern controls use their dark palette. Inherited: set it on a window (or any container) to switch
    /// everything below it. Changing it re-renders the controls.
    /// </summary>
    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.RegisterAttached(
        "IsDark", typeof(bool), typeof(ModernTheme),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Gets whether <paramref name="element"/> uses the dark palette.</summary>
    public static bool GetIsDark(DependencyObject element) => (bool)element.GetValue(IsDarkProperty);

    /// <summary>Sets whether <paramref name="element"/> and its descendants use the dark palette.</summary>
    public static void SetIsDark(DependencyObject element, bool value) => element.SetValue(IsDarkProperty, value);

    /// <summary>
    /// Returns the palette color <paramref name="name"/> for <paramref name="element"/>: a resource with that key
    /// (a <see cref="Color"/> or a <see cref="SolidColorBrush"/>), or the light/dark default.
    /// </summary>
    public static Color Get(DependencyObject element, string name, Color light, Color dark)
    {
        object resource = element is FrameworkElement fe ? fe.TryFindResource(name)
            : element is FrameworkContentElement fce ? fce.TryFindResource(name)
            : Application.Current?.TryFindResource(name);
        if (resource is Color color)
        {
            return color;
        }

        if (resource is SolidColorBrush brush)
        {
            return brush.Color;
        }

        return UsesDark(element) ? dark : light;
    }

    /// <summary>
    /// The key of a <see cref="bool"/> resource that sets the default of <see cref="IsDarkProperty"/>: a theme
    /// dictionary (the Android theme's <c>Android.Dark.xaml</c>, for example) defines it as true so the modern controls
    /// use their dark palette without <see cref="SetIsDark"/>. A value set on an element wins.
    /// </summary>
    public const string IsDarkResourceKey = "ModernTheme.IsDark";

    /// <summary>
    /// Whether <paramref name="element"/> uses the dark palette: <see cref="IsDarkProperty"/> where it is set (on the
    /// element or inherited), else the <see cref="IsDarkResourceKey"/> resource, else the Fluent theme's variant (its
    /// primary text color is light in the dark variant).
    /// </summary>
    public static bool UsesDark(DependencyObject element)
    {
        if (element is null)
        {
            return false;
        }

        if (GetIsDark(element) || DependencyPropertyHelper.GetValueSource(element, IsDarkProperty).BaseValueSource != BaseValueSource.Default)
        {
            return GetIsDark(element);
        }

        object resource = Find(element, IsDarkResourceKey);
        if (resource is bool dark)
        {
            return dark;
        }

        // The Fluent theme: dark when its primary text is light.
        return Find(element, "TextFillColorPrimary") is Color text && text.A > 0x80 && (text.R + text.G + text.B) / 3 > 0x80;
    }

    private static object Find(DependencyObject element, string key) => element is FrameworkElement fe ? fe.TryFindResource(key)
        : element is FrameworkContentElement fce ? fce.TryFindResource(key)
        : Application.Current?.TryFindResource(key);

    /// <summary>Same as <see cref="Get(DependencyObject, string, Color, Color)"/> with "#RRGGBB" / "#AARRGGBB" defaults.</summary>
    public static Color Get(DependencyObject element, string name, string light, string dark) => Get(element, name, Parse(light), Parse(dark));

    /// <summary>A frozen brush of the palette color <paramref name="name"/>.</summary>
    public static SolidColorBrush GetBrush(DependencyObject element, string name, string light, string dark) => Brush(Get(element, name, light, dark));

    /// <summary>A shared frozen brush of <paramref name="color"/>.</summary>
    public static SolidColorBrush Brush(Color color)
    {
        uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        return s_brushes.GetOrAdd(key, static (_, c) =>
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }, color);
    }

    /// <summary>Parses "#RGB", "#RRGGBB" or "#AARRGGBB" (or a named color) into a <see cref="Color"/>.</summary>
    public static Color Parse(string text) => s_parsed.GetOrAdd(text, static t =>
    {
        string hex = t.Trim().TrimStart('#');
        if (hex.Length is 3 or 6 or 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
        {
            return hex.Length switch
            {
                3 => Color.FromRgb((byte)(((v >> 8) & 0xF) * 17), (byte)(((v >> 4) & 0xF) * 17), (byte)((v & 0xF) * 17)),
                6 => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v),
                _ => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v),
            };
        }

        return (Color)ColorConverter.ConvertFromString(t);
    });

    /// <summary>A color with its alpha multiplied by <paramref name="opacity"/> (0..1).</summary>
    public static Color WithOpacity(Color color, double opacity) => Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);

    /// <summary>Linear blend of two colors (t = 0: <paramref name="a"/>, t = 1: <paramref name="b"/>).</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + ((b.A - a.A) * t)),
            (byte)Math.Round(a.R + ((b.R - a.R) * t)),
            (byte)Math.Round(a.G + ((b.G - a.G) * t)),
            (byte)Math.Round(a.B + ((b.B - a.B) * t)));
    }

    /// <summary>
    /// Re-renders every element below <paramref name="root"/>: call after changing palette resources (resource
    /// lookups made while drawing are not tracked by WPF).
    /// </summary>
    public static void Refresh(DependencyObject root)
    {
        if (root is UIElement element)
        {
            element.InvalidateVisual();
            element.InvalidateMeasure();
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            Refresh(VisualTreeHelper.GetChild(root, i));
        }
    }
}
