// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Controls.Modern;

namespace System.Windows.Controls.Markup;

/// <summary>
/// A WPF <see cref="Style"/> for elements of type <typeparamref name="T"/>, built in code:
/// <code>
/// static readonly Style&lt;Button&gt; Primary = new Style&lt;Button&gt;(
///         (Control.BackgroundProperty, Brushes.RoyalBlue),
///         (Control.ForegroundProperty, Brushes.White))
///     .BasedOn(baseStyle);
/// new Button().Text("Save").Style(Primary);
/// </code>
/// It converts to <see cref="Style"/> (the generated <c>.Style(style)</c> takes it, and so do resources); like any
/// WPF style it is sealed when first used.
/// </summary>
public sealed class Style<T> where T : FrameworkElement
{
    /// <summary>A style with <paramref name="setters"/>.</summary>
    public Style(params (DependencyProperty Property, object Value)[] setters)
    {
        Value = new Style(typeof(T));
        foreach ((DependencyProperty property, object value) in setters)
            Set(property, value);
    }

    /// <summary>The WPF style.</summary>
    public Style Value { get; }

    /// <summary>Adds a setter and returns the style.</summary>
    public Style<T> Set(DependencyProperty property, object value)
    {
        Value.Setters.Add(new Setter(property, value));
        return this;
    }

    /// <summary>Adds a setter whose value is the resource <paramref name="key"/> (it follows the theme) and returns the style.</summary>
    public Style<T> SetResource(DependencyProperty property, object key)
    {
        Value.Setters.Add(new Setter(property, new DynamicResourceExtension(key)));
        return this;
    }

    /// <summary>Adds a trigger and returns the style.</summary>
    public Style<T> Trigger(DependencyProperty property, object value, params (DependencyProperty Property, object Value)[] setters)
    {
        var trigger = new Trigger { Property = property, Value = value };
        foreach ((DependencyProperty p, object v) in setters)
            trigger.Setters.Add(new Setter(p, v));
        Value.Triggers.Add(trigger);
        return this;
    }

    /// <summary>Makes <paramref name="style"/> the base style (<see cref="Style.BasedOn"/>) and returns the style.</summary>
    public Style<T> BasedOn(Style style)
    {
        Value.BasedOn = style;
        return this;
    }

    /// <summary>The WPF style.</summary>
    public static implicit operator Style(Style<T> style) => style.Value;
}

public static partial class MarkupExtensions
{
    // ---- Themes -------------------------------------------------------------------------------------------------

    private static readonly DependencyProperty s_themeProbeProperty = DependencyProperty.RegisterAttached(
        "MarkupThemeProbe", typeof(object), typeof(MarkupExtensions), new PropertyMetadata(null, OnThemeProbeChanged));

    private static readonly DependencyProperty s_darkProbeProperty = DependencyProperty.RegisterAttached(
        "MarkupDarkProbe", typeof(object), typeof(MarkupExtensions), new PropertyMetadata(null, OnThemeProbeChanged));

    private static readonly DependencyProperty s_themedProperty = DependencyProperty.RegisterAttached(
        "MarkupThemed", typeof(Action<FrameworkElement, bool>), typeof(MarkupExtensions), new PropertyMetadata(null));

    /// <summary>
    /// Runs <paramref name="apply"/> when the element is loaded and again whenever the theme changes (the Fluent or
    /// native theme's colors, light or dark), with whether the element uses the dark palette
    /// (<see cref="ModernTheme.UsesDark"/>): colors, images or texts that follow the theme.
    /// </summary>
    public static T Themed<T>(this T element, Action<T, bool> apply) where T : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(apply);
        var previous = (Action<FrameworkElement, bool>?)element.GetValue(s_themedProperty);
        element.SetValue(s_themedProperty, (Action<FrameworkElement, bool>)((e, dark) =>
        {
            previous?.Invoke(e, dark);
            apply((T)e, dark);
        }));
        if (previous is null)
        {
            element.Loaded += (_, _) => ApplyThemed(element);
            // Resource references re-evaluate when the theme's dictionaries change: their change runs the action.
            element.SetResourceReference(s_themeProbeProperty, "TextFillColorPrimary");
            element.SetResourceReference(s_darkProbeProperty, ModernTheme.IsDarkResourceKey);
        }

        ApplyThemed(element);
        return element;
    }

    private static void OnThemeProbeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
            ApplyThemed(element);
    }

    private static void ApplyThemed(FrameworkElement element)
    {
        if (element.GetValue(s_themedProperty) is Action<FrameworkElement, bool> apply)
            apply(element, ModernTheme.UsesDark(element));
    }
}
