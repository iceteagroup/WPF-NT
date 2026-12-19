// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace RelayCrm.Controls;

/// <summary>Visible for a non-null, non-empty, non-zero or true value (parameter "!" inverts).</summary>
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
            System.Collections.ICollection c => c.Count > 0,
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

/// <summary>True when the value equals the parameter (compared as text); back: the parameter as the target enum (radio buttons).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && targetType.IsEnum ? Enum.Parse(targetType, (string)parameter, true) : Binding.DoNothing;
}

/// <summary>Visible when the value equals the parameter (compared as text; "!" inverts).</summary>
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

/// <summary>A <see cref="ChipTone"/> (or its name) to its text brush ("ChipLabel.&lt;Tone&gt;"), its soft background with parameter "Soft".</summary>
public sealed class ToneBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        ChipTone tone = value switch
        {
            ChipTone t => t,
            string s when Enum.TryParse(s, true, out ChipTone parsed) => parsed,
            _ => ChipTone.Neutral
        };
        bool soft = parameter as string == "Soft";
        string key = "ChipLabel." + tone + (soft ? "Soft" : "");
        // The theme's chip colors; under a theme without them (Fluent), the theme colors of ThemeColors.
        string fallback = (tone, soft) switch
        {
            (ChipTone.Primary, false) => "Rl.PrimaryText",
            (ChipTone.Success, false) => "Rl.Success",
            (ChipTone.Warning, false) => "Rl.Warning",
            (ChipTone.Danger, false) => "Rl.Danger",
            (ChipTone.Primary, true) => "Rl.Selected",
            (ChipTone.Warning, true) => "Rl.WarningSoft",
            (ChipTone.Danger, true) => "Rl.DangerSoft",
            (_, true) => "Rl.Hover",
            _ => "Rl.Muted",
        };
        var brush = new SolidColorBrush(ThemeColors.Find(key, fallback) ?? Colors.Gray);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>An icon name to its SVG data URI for the modern controls' icon properties (<see cref="Glyphs.Svg"/>).</summary>
public sealed class IconSvgConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Glyphs.Svg(value as string ?? parameter as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when every value is the same text (ignoring case): the selected avatar color.</summary>
public sealed class SameTextConverter : IMultiValueConverter
{
    public static readonly SameTextConverter Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length > 1 && values.All(v => string.Equals(v?.ToString(), values[0]?.ToString(), StringComparison.OrdinalIgnoreCase));

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The negation of a boolean.</summary>
public sealed class NotConverter : IValueConverter
{
    public static readonly NotConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>A color text ("#4F46E5") to a frozen brush.</summary>
public sealed class ColorBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value as string ?? "#4F46E5"));
            brush.Freeze();
            return brush;
        }
        catch (FormatException)
        {
            return Brushes.Transparent;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A color text ("#4F46E5") to the brush of the text drawn on it: white or black, whichever reads better.</summary>
public sealed class OnColorBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        Color back;
        try
        {
            back = value switch
            {
                SolidColorBrush b => b.Color,
                Color c => c,
                _ => (Color)ColorConverter.ConvertFromString(value as string ?? "#000000"),
            };
        }
        catch (FormatException)
        {
            return Brushes.White;
        }

        // The relative luminance (WCAG): black text from about 0.18 up, where it has the better contrast.
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        double l = 0.2126 * Channel(back.R) + 0.7152 * Channel(back.G) + 0.0722 * Channel(back.B);
        return l > 0.179 ? Brushes.Black : Brushes.White;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
