// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfNt.Apps.MvvmDemo;

/// <summary>
/// A lookless control: a card with a header, an accent color and content. Its visuals come entirely from the
/// template in the window's resources (control composition).
/// </summary>
public class Card : HeaderedContentControl
{
    public static readonly DependencyProperty AccentProperty =
        DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(Card), new FrameworkPropertyMetadata(Brushes.SteelBlue));

    public Brush Accent
    {
        get => (Brush)GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }
}

/// <summary>A badge showing a priority: a composed control built from a template bound to its own property.</summary>
public class PriorityBadge : Control
{
    public static readonly DependencyProperty PriorityProperty =
        DependencyProperty.Register(nameof(Priority), typeof(Priority), typeof(PriorityBadge), new FrameworkPropertyMetadata(Priority.Normal));

    public Priority Priority
    {
        get => (Priority)GetValue(PriorityProperty);
        set => SetValue(PriorityProperty, value);
    }
}

/// <summary>Priority → brush.</summary>
public sealed class PriorityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        Priority.High => new SolidColorBrush(Color.FromRgb(0xD9, 0x3F, 0x3F)),
        Priority.Normal => new SolidColorBrush(Color.FromRgb(0xE8, 0x9B, 0x1A)),
        _ => new SolidColorBrush(Color.FromRgb(0x5A, 0x9B, 0x5A)),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"{0} of {1} done" from (done, total).</summary>
public sealed class ProgressTextConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is int done && values[1] is int total
            ? string.Format(culture, "{0} of {1} done", done, total)
            : string.Empty;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Converters exposed as statics (x:Static).</summary>
public static class Converters
{
    public static IValueConverter IsZero { get; } = new IsZeroConverter();

    private sealed class IsZeroConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i && i == 0;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
