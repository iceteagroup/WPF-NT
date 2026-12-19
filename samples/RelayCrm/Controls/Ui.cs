// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RelayCrm.Controls;

/// <summary>How a button shows its content (the Wisej <c>Button.Display</c>): text and icon, or the icon only.</summary>
public enum ButtonDisplay
{
    /// <summary>Icon and text.</summary>
    Both,

    /// <summary>The icon only (the tablet's navigation rail, icon buttons).</summary>
    Icon,
}

/// <summary>
/// Attached properties of the Relay styles (Themes/Relay.xaml): the icon of a button, menu item or text box (the Wisej
/// <c>ImageSource</c> and toolbar button icons), whether a navigation item is the current one, a badge (the Wisej
/// <c>NavigationBarItem.InfoText</c>), how a button shows its content, and the watermark of a text box.
/// </summary>
public static class Ui
{
    /// <summary>The icon (a Bootstrap icon name) of a button, a menu item, a text box or a toggle.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnIconChanged));

    /// <summary>Whether a navigation item shows the current page.</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));

    /// <summary>A badge next to a navigation item or a button (a count; hidden when empty).</summary>
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.RegisterAttached(
        "Badge", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(null));

    /// <summary>How a button shows its content.</summary>
    public static readonly DependencyProperty DisplayProperty = DependencyProperty.RegisterAttached(
        "Display", typeof(ButtonDisplay), typeof(Ui), new FrameworkPropertyMetadata(ButtonDisplay.Both, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The watermark of a text box (the Wisej <c>Watermark</c>).</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(null));

    public static string GetIcon(DependencyObject d) => (string)d.GetValue(IconProperty);

    public static void SetIcon(DependencyObject d, string value) => d.SetValue(IconProperty, value);

    public static bool GetIsActive(DependencyObject d) => (bool)d.GetValue(IsActiveProperty);

    public static void SetIsActive(DependencyObject d, bool value) => d.SetValue(IsActiveProperty, value);

    public static string GetBadge(DependencyObject d) => (string)d.GetValue(BadgeProperty);

    public static void SetBadge(DependencyObject d, string value) => d.SetValue(BadgeProperty, value);

    public static ButtonDisplay GetDisplay(DependencyObject d) => (ButtonDisplay)d.GetValue(DisplayProperty);

    public static void SetDisplay(DependencyObject d, ButtonDisplay value) => d.SetValue(DisplayProperty, value);

    public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject d, string value) => d.SetValue(PlaceholderProperty, value);

    // A menu item's icon is an element of its own: the Icon set on the item becomes an Icon element tinted as its text.
    private static void OnIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MenuItem item)
        {
            item.Icon = e.NewValue is string name && name.Length > 0 ? new Icon { Glyph = name, Size = 14 } : null;
        }
    }
}
