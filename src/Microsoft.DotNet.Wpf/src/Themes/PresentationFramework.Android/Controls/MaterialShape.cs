// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Themes.Android;

/// <summary>
/// Material 3 shapes for <see cref="Border"/>s of the Android theme and of templates that follow it.
/// </summary>
/// <remarks>
/// Material's "full" shape is a stadium (pill): straight long sides and half-circle ends of radius = the shorter side / 2.
/// An oversized <see cref="Border.CornerRadius"/> (the CSS <c>border-radius: 9999px</c> trick) does not give one in WPF:
/// <see cref="Border"/> scales oversized radii per side, so on a 400 × 40 border the corners become 200 × 20 elliptical
/// quarters and the border an ellipse. <c>MaterialShape.Full="True"</c> keeps the radius at exactly half the shorter
/// side as the border is resized.
/// </remarks>
public static class MaterialShape
{
    /// <summary>
    /// Whether the <see cref="Border"/> has the full (stadium) shape: its <see cref="Border.CornerRadius"/> is set to half
    /// its shorter side whenever its size changes. Setting it back to false clears the corner radius.
    /// </summary>
    public static readonly DependencyProperty FullProperty = DependencyProperty.RegisterAttached(
        "Full", typeof(bool), typeof(MaterialShape), new PropertyMetadata(false, OnFullChanged));

    /// <summary>Gets <see cref="FullProperty"/>.</summary>
    public static bool GetFull(Border element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(FullProperty);
    }

    /// <summary>Sets <see cref="FullProperty"/>.</summary>
    public static void SetFull(Border element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(FullProperty, value);
    }

    /// <summary>The full-shape corner radius of a <paramref name="width"/> × <paramref name="height"/> box.</summary>
    public static CornerRadius FullRadius(double width, double height)
    {
        double r = Math.Min(width, height) / 2;
        return new CornerRadius(double.IsFinite(r) && r > 0 ? r : 0);
    }

    private static void OnFullChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border border)
        {
            return;
        }

        border.SizeChanged -= OnSizeChanged;
        if ((bool)e.NewValue)
        {
            border.SizeChanged += OnSizeChanged;
            Update(border);
        }
        else
        {
            border.ClearValue(Border.CornerRadiusProperty);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update((Border)sender);

    private static void Update(Border border)
    {
        CornerRadius radius = FullRadius(border.ActualWidth, border.ActualHeight);
        if (border.CornerRadius != radius)
        {
            border.CornerRadius = radius;
        }
    }
}
