// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace AndroidApp;

/// <summary>The main window (MainWindow.xaml).</summary>
public partial class MainWindow : Window
{
    private int clicks;

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow() => InitializeComponent();

    private void OnClick(object sender, RoutedEventArgs e) => CountText.Text = $"Clicked {++clicks} times";
}
