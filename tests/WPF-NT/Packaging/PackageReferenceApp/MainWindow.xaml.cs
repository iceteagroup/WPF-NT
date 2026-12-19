// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace HelloSdk;

/// <summary>The main window (MainWindow.xaml): a button counts its clicks.</summary>
public partial class MainWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow() => InitializeComponent();

    /// <summary>Gets the number of clicks.</summary>
    public int Clicks { get; private set; }

    private void OnCount(object sender, RoutedEventArgs e)
    {
        Clicks++;
        CountText.Text = $"Clicked {Clicks} time{(Clicks == 1 ? string.Empty : "s")}";
        Meter.Value = Math.Min(Clicks, Meter.Maximum);
    }
}
