// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace System.Windows.Controls.Modern;

/// <summary>The look the navigation controls follow, from the theme in use.</summary>
internal enum NavigationLook
{
    /// <summary>Fluent (and Aero2, the Classic family): accent indicators, subtle selection fills.</summary>
    Fluent,

    /// <summary>Material 3 (the Android theme): pill indicators on the secondary container.</summary>
    Material,

    /// <summary>iOS: tinted selection, no indicators, translucent bars.</summary>
    Ios,
}

/// <summary>Theme helpers of the navigation controls: the look, the palette, change notifications, icons, badges.</summary>
internal static class NavigationTheme
{
    // Resources whose values differ between the themes and their variants: a change of any means a theme change.
    private static readonly string[] s_probeKeys = { "Material.Primary", "iOS.Tint", "SystemAccentColor", "ModernTheme.IsDark", "Modern.Window", "TextFillColorPrimary" };

    private static readonly DependencyProperty[] s_probes = s_probeKeys.Select((key, i) => DependencyProperty.RegisterAttached(
        "ThemeProbe" + i, typeof(object), typeof(NavigationTheme), new PropertyMetadata(null, OnProbeChanged))).ToArray();

    /// <summary>The look of the theme <paramref name="element"/> is in.</summary>
    public static NavigationLook Look(FrameworkElement element)
    {
        if (element.TryFindResource("Material.Primary") is Color)
        {
            return NavigationLook.Material;
        }

        if (element.TryFindResource("iOS.Tint") is not null)
        {
            return NavigationLook.Ios;
        }

        return NavigationLook.Fluent;
    }

    /// <summary>Calls <see cref="IThemed.OnThemeChanged"/> whenever the theme of the element changes.</summary>
    public static void Watch(FrameworkElement element)
    {
        foreach (int i in Enumerable.Range(0, s_probeKeys.Length))
        {
            element.SetResourceReference(s_probes[i], s_probeKeys[i]);
        }
    }

    private static void OnProbeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as IThemed)?.OnThemeChanged();

    /// <summary>
    /// Sets a property to a theme default unless the application set it (a local value, a style's, a binding): the
    /// value is a current value over the default, replaced on the next theme change.
    /// </summary>
    public static void SetDefault(DependencyObject element, DependencyProperty property, object value)
    {
        ValueSource source = DependencyPropertyHelper.GetValueSource(element, property);
        if (source.BaseValueSource == BaseValueSource.Default && !source.IsExpression && !source.IsAnimated)
        {
            element.SetCurrentValue(property, value);
        }
    }

    /// <summary>A palette color (<see cref="ModernTheme"/>: a theme resource of that name, else the light or dark default).</summary>
    public static Color Color(FrameworkElement element, string name, string light, string dark) => ModernTheme.Get(element, name, light, dark);

    /// <summary>A frozen brush of a palette color.</summary>
    public static SolidColorBrush Brush(FrameworkElement element, string name, string light, string dark) => ModernTheme.GetBrush(element, name, light, dark);

    /// <summary>The selection accent: the Fluent theme's accent color (the application's, <c>WpfNt.Theming.Accent</c>) where it is in use.</summary>
    public static Color Accent(FrameworkElement element, string name, string light, string dark)
    {
        if (element.TryFindResource(name) is null && element.TryFindResource("SystemAccentColor") is Color accent)
        {
            return ModernTheme.UsesDark(element) ? Lighten(accent, 0.35) : accent;
        }

        return Color(element, name, light, dark);
    }

    private static Color Lighten(Color c, double t) =>
        System.Windows.Media.Color.FromRgb((byte)(c.R + ((255 - c.R) * t)), (byte)(c.G + ((255 - c.G) * t)), (byte)(c.B + ((255 - c.B) * t)));

    /// <summary>
    /// An element showing an icon: a <see cref="Geometry"/> (filled, scaled to <paramref name="size"/>), an
    /// <see cref="ImageSource"/>, an element as it is, other values as text.
    /// </summary>
    public static FrameworkElement CreateIcon(object icon, double size, Brush foreground)
    {
        switch (icon)
        {
            case null:
                return null;
            case Symbol symbol:
                return new SymbolIcon(symbol) { Foreground = foreground, Width = size, Height = size };
            case IconElement iconElement:
                iconElement.Foreground = foreground;
                return iconElement;
            case FrameworkElement element:
                return element;
            case Geometry geometry when foreground is null:
                return new PathIcon { Data = geometry, Width = size, Height = size };
            case Geometry geometry:
                return new Path { Data = geometry, Fill = foreground, Stretch = Stretch.Uniform, Width = size, Height = size, SnapsToDevicePixels = true };
            case ImageSource image:
                return new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            default:
                return new TextBlock
                {
                    Text = Convert.ToString(icon, CultureInfo.CurrentCulture), FontSize = size * 0.9, Foreground = foreground,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
                };
        }
    }

    /// <summary>Sets the foreground of an icon made by <see cref="CreateIcon"/>.</summary>
    public static void SetIconForeground(FrameworkElement icon, Brush foreground)
    {
        switch (icon)
        {
            case IconElement element:
                element.Foreground = foreground;
                break;
            case Path path when path.Fill is not null:
                path.Fill = foreground;
                break;
            case Shape shape:
                shape.Stroke = foreground;
                break;
            case TextBlock text:
                text.Foreground = foreground;
                break;
            case Control control:
                control.Foreground = foreground;
                break;
        }
    }

    /// <summary>The text of a badge: a number (99+ above 99), a string, or null for a dot (true) or none (null, false, 0).</summary>
    public static bool BadgeText(object badge, out string text)
    {
        text = null;
        switch (badge)
        {
            case null:
            case false:
                return false;
            case true:
                return true;
            case int n:
                if (n <= 0)
                {
                    return false;
                }

                text = n > 99 ? "99+" : n.ToString(CultureInfo.CurrentCulture);
                return true;
            case string s:
                if (s.Length == 0)
                {
                    return false;
                }

                text = s;
                return true;
            default:
                text = Convert.ToString(badge, CultureInfo.CurrentCulture);
                return !string.IsNullOrEmpty(text);
        }
    }

    /// <summary>Draws a badge (a dot, or a pill with text) centered on <paramref name="anchor"/>'s top right corner.</summary>
    public static Rect DrawBadge(DrawingContext dc, FrameworkElement owner, object badge, Point topRight)
    {
        if (!BadgeText(badge, out string text))
        {
            return Rect.Empty;
        }

        SolidColorBrush back = Brush(owner, "NavigationItem.Badge", "#DC2626", "#F87171");
        if (text is null)
        {
            var dot = new Rect(topRight.X - 3, topRight.Y - 3, 6, 6);
            dc.DrawEllipse(back, null, new Point(dot.X + 3, dot.Y + 3), 3, 3);
            return dot;
        }

        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(owner is Control c ? c.FontFamily : SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            10.5, Brush(owner, "NavigationItem.BadgeText", "#FFFFFF", "#111827"), VisualTreeHelper.GetDpi(owner).PixelsPerDip);
        double height = 16, width = Math.Max(height, formatted.Width + 8);
        var pill = new Rect(topRight.X - (width / 2), topRight.Y - (height / 2), width, height);
        dc.DrawRoundedRectangle(back, null, pill, height / 2, height / 2);
        dc.DrawText(formatted, new Point(pill.X + ((width - formatted.Width) / 2), pill.Y + ((height - formatted.Height) / 2)));
        return pill;
    }
}

/// <summary>A navigation control told about theme changes (<see cref="NavigationTheme.Watch"/>).</summary>
internal interface IThemed
{
    void OnThemeChanged();
}
