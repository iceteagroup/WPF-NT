// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
namespace WpfUiSample.Pages;
public partial class SettingsPage : Page
{
    public SettingsPage() { InitializeComponent(); }
    private void OnLight(object sender, RoutedEventArgs e) { if (IsLoaded) Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light); }
    private void OnDark(object sender, RoutedEventArgs e) => Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
}
