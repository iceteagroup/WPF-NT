// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Globalization;
using System.Reflection;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace System.Windows.Controls.Markup;

// Bindings: WPF bindings (BindingOperations.SetBinding) to the data context (FrameworkElement.DataContext, inherited;
// .DataContext(x) is generated) or to a source. The parameters are those of the WinForms-NT and MAUI NT methods:
// property, path, source, convert, convertBack, format, mode; plus WPF's converter and update trigger.

public static partial class MarkupExtensions
{
    /// <summary>
    /// Binds <paramref name="property"/> of the element to <paramref name="path"/> (a property path in the data context,
    /// <see cref="FrameworkElement.DataContext"/>, or in <paramref name="source"/>). <paramref name="convert"/> converts
    /// the source value for the element and <paramref name="convertBack"/> the element's value for the source (or
    /// <paramref name="converter"/>, a WPF converter); <paramref name="format"/> is a format string
    /// (<see cref="BindingBase.StringFormat"/>: <c>"N0"</c> or <c>"{0:N0} €"</c>).
    /// </summary>
    public static T Bind<T>(this T element, DependencyProperty property, string path = ".", object? source = null,
        Func<object?, object?>? convert = null, Func<object?, object?>? convertBack = null, string? format = null,
        BindingMode mode = BindingMode.Default, IValueConverter? converter = null, object? converterParameter = null,
        UpdateSourceTrigger updateSourceTrigger = UpdateSourceTrigger.Default, object? fallbackValue = null) where T : DependencyObject
    {
        ArgumentNullException.ThrowIfNull(property);
        var binding = new Binding(path)
        {
            Mode = mode,
            UpdateSourceTrigger = updateSourceTrigger,
            Converter = converter ?? (convert is null && convertBack is null ? null : new FuncConverter(convert, convertBack)),
            ConverterParameter = converterParameter,
        };
        if (source is not null)
            binding.Source = source;
        if (format is not null)
            binding.StringFormat = format;
        if (fallbackValue is not null)
            binding.FallbackValue = fallbackValue;
        BindingOperations.SetBinding(element, property, binding);
        return element;
    }

    /// <summary>
    /// Binds the default property of the element (<see cref="DefaultBindingProperty(Type)"/>: Text, IsChecked, Value,
    /// SelectedItem, ItemsSource, Content...) to <paramref name="path"/>.
    /// </summary>
    public static T Bind<T>(this T element, string path, Func<object?, object?>? convert = null,
        Func<object?, object?>? convertBack = null, object? source = null, string? format = null,
        BindingMode mode = BindingMode.Default, IValueConverter? converter = null, object? converterParameter = null,
        UpdateSourceTrigger updateSourceTrigger = UpdateSourceTrigger.Default) where T : DependencyObject
        => element.Bind(DefaultBindingProperty(element.GetType()), path, source, convert, convertBack, format, mode, converter,
            converterParameter, updateSourceTrigger);

    /// <summary>
    /// Binds the command of a button, a menu item or a hyperlink (<see cref="ICommandSource"/>: its <c>CommandProperty</c>)
    /// to <paramref name="path"/> (an <see cref="ICommand"/>), and its parameter.
    /// </summary>
    public static T BindCommand<T>(this T element, string path, object? parameter = null, object? source = null) where T : DependencyObject, ICommandSource
    {
        DependencyProperty command = FindProperty(element.GetType(), "CommandProperty")
            ?? throw new ArgumentException($"{element.GetType().Name} has no CommandProperty.", nameof(element));
        if (parameter is not null && FindProperty(element.GetType(), "CommandParameterProperty") is { } parameterProperty)
            element.SetValue(parameterProperty, parameter);
        return element.Bind(command, path, source, mode: BindingMode.OneWay);
    }

    /// <summary>
    /// The property <see cref="Bind{T}(T, string, Func{object?, object?}?, Func{object?, object?}?, object?, string?, BindingMode, IValueConverter?, object?, UpdateSourceTrigger)"/>
    /// binds on <paramref name="type"/>: TextBox and TextBlock Text, toggle buttons IsChecked, range controls and the
    /// modern gauges Value, selectors SelectedItem, other item controls ItemsSource, DatePicker and Calendar
    /// SelectedDate, Image Source, content controls Content; else the first of Value, Text, IsChecked, SelectedItem,
    /// ItemsSource, Content, DataSource that the type has.
    /// </summary>
    public static DependencyProperty DefaultBindingProperty(Type type)
    {
        DependencyProperty? known = type switch
        {
            _ when typeof(TextBox).IsAssignableFrom(type) => TextBox.TextProperty,
            _ when typeof(TextBlock).IsAssignableFrom(type) => TextBlock.TextProperty,
            _ when typeof(ToggleButton).IsAssignableFrom(type) => ToggleButton.IsCheckedProperty,
            _ when typeof(RangeBase).IsAssignableFrom(type) => RangeBase.ValueProperty,
            _ when typeof(Selector).IsAssignableFrom(type) => Selector.SelectedItemProperty,
            _ when typeof(DatePicker).IsAssignableFrom(type) => DatePicker.SelectedDateProperty,
            _ when typeof(Calendar).IsAssignableFrom(type) => Calendar.SelectedDateProperty,
            _ when typeof(Image).IsAssignableFrom(type) => Image.SourceProperty,
            _ => null,
        };
        if (known is not null)
            return known;
        foreach (string name in (ReadOnlySpan<string>)["Value", "Text", "IsChecked", "SelectedItem", "ItemsSource", "Content", "DataSource"])
        {
            if (FindProperty(type, name + "Property") is { } property)
                return property;
        }

        throw new ArgumentException($"{type.Name} has no default property to bind: use Bind(property, path).", nameof(type));
    }

    private sealed class FuncConverter(Func<object?, object?>? convert, Func<object?, object?>? convertBack) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => convert is null ? value : convert(value);

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => convertBack is null ? Binding.DoNothing : convertBack(value);
    }
}
