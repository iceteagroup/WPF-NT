// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NorthwindDashboard.Controls;

/// <summary>How a button shows its content (the Wisej <c>Button.Display</c>): text and icon, or the icon only.</summary>
public enum ButtonDisplay
{
    /// <summary>Icon and text.</summary>
    Both,

    /// <summary>The icon only (the Tablet icon rail, the compact search and filter buttons).</summary>
    Icon,

    /// <summary>The text only.</summary>
    Text
}

/// <summary>
/// Attached properties of the Northwind styles (Themes/Northwind.xaml): the icon of a button or text box, whether
/// a navigation button is the active one, and how a button shows its content.
/// </summary>
public static class Nw
{
    /// <summary>The icon (Assets/Icons/&lt;name&gt;.svg) of a button, a text box or a card tool.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Nw), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether a navigation button shows the current view.</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(Nw), new FrameworkPropertyMetadata(false));

    /// <summary>How a button shows its content (a responsive property).</summary>
    public static readonly DependencyProperty DisplayProperty = DependencyProperty.RegisterAttached(
        "Display", typeof(ButtonDisplay), typeof(Nw), new FrameworkPropertyMetadata(ButtonDisplay.Both, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The watermark of a text box.</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Nw), new FrameworkPropertyMetadata(null));

    public static string GetIcon(DependencyObject d) => (string)d.GetValue(IconProperty);

    public static void SetIcon(DependencyObject d, string value) => d.SetValue(IconProperty, value);

    public static bool GetIsActive(DependencyObject d) => (bool)d.GetValue(IsActiveProperty);

    public static void SetIsActive(DependencyObject d, bool value) => d.SetValue(IsActiveProperty, value);

    public static ButtonDisplay GetDisplay(DependencyObject d) => (ButtonDisplay)d.GetValue(DisplayProperty);

    public static void SetDisplay(DependencyObject d, ButtonDisplay value) => d.SetValue(DisplayProperty, value);

    public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject d, string value) => d.SetValue(PlaceholderProperty, value);

    /// <summary>A color of the theme (a <see cref="Color"/> resource such as "Northwind.Primary" or "ChipLabel.Success").</summary>
    public static Color Color(string key, string fallback = "#FF00FF") =>
        Application.Current?.TryFindResource(key) is Color c ? c : (Color)ColorConverter.ConvertFromString(fallback);

    /// <summary>A frozen brush of a theme color.</summary>
    public static SolidColorBrush Brush(string key)
    {
        var b = new SolidColorBrush(Color(key));
        b.Freeze();
        return b;
    }

    /// <summary>The text color of a tone (the ChipLabel palette of the theme).</summary>
    public static Color ToneText(ChipTone tone) => Color("ChipLabel." + tone);

    /// <summary>The soft background of a tone (the ChipLabel palette of the theme).</summary>
    public static Color ToneSoft(ChipTone tone) => Color("ChipLabel." + tone + "Soft");
}
