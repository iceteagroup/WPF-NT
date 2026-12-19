// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CodeLibrary;

/// <summary>A control written in code against WPF NT's assemblies from the WPF-NT package.</summary>
public class Badge : Border
{
    /// <summary>The <see cref="Count"/> dependency property.</summary>
    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(Badge), new FrameworkPropertyMetadata(0, (d, e) => ((Badge)d).label.Text = e.NewValue.ToString()));

    private readonly TextBlock label = new() { Text = "0", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>Initializes a new instance of the <see cref="Badge"/> class.</summary>
    public Badge()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
        Padding = new Thickness(8, 2, 8, 2);
        Child = label;
    }

    /// <summary>Gets or sets the number shown.</summary>
    public int Count
    {
        get => (int)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    /// <summary>Gets the text shown.</summary>
    public string Text => label.Text;
}
