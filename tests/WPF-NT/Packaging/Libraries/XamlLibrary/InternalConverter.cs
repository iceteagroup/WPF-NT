// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Data;

namespace XamlLibrary;

/// <summary>
/// An internal type that only the library's XAML names (Greeting.xaml): the markup compiler reaches it through the
/// generated InternalTypeHelper, which must build without trimming warnings (IsAotCompatible, warnings as errors), and a
/// trimmed or NativeAOT application must keep it (the WPF-NT SDK's embedded ILLink.Descriptors.xml).
/// </summary>
internal sealed class InternalConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => "Converted: " + value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
