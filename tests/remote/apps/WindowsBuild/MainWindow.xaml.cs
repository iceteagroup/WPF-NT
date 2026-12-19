// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace WindowsBuild;

public partial class MainWindow : Window
{
    private int _count;

    public MainWindow() => InitializeComponent();

    private void OnGreet(object sender, RoutedEventArgs e) => status.Text = $"Hello, {nameBox.Text}!";

    private void OnCount(object sender, RoutedEventArgs e) => status.Text = $"Clicked {++_count} times";

    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
