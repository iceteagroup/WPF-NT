using System.Windows.Controls;
// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace NorthwindDashboard.Controls;

/// <summary>A <see cref="Tone"/> to its text brush ("ChipLabel.&lt;Tone&gt;"), or its soft background with parameter "Soft".</summary>
public sealed class ToneBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        ChipTone tone = value is ChipTone t ? t : ChipTone.Neutral;
        var brush = new SolidColorBrush(parameter as string == "Soft" ? Nw.ToneSoft(tone) : Nw.ToneText(tone));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the value equals the parameter (compared as text), collapsed otherwise ("!" inverts).</summary>
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string p = parameter as string ?? "";
        bool invert = p.StartsWith('!');
        bool equal = string.Equals(value?.ToString(), invert ? p[1..] : p, StringComparison.OrdinalIgnoreCase);
        return equal != invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when the value equals the parameter (compared as text).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible for a non-null, non-empty value (parameter "!" inverts); true/false for booleans.</summary>
public sealed class VisibleWhenConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool has = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i != 0,
            _ => true
        };
        if (parameter as string == "!")
        {
            has = !has;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
