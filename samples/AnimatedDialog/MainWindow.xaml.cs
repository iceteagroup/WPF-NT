// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace AnimatedDialog;

/// <summary>The window behind the dialog.</summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private void OnCheckOut(object sender, RoutedEventArgs e) => new CheckoutDialog { Owner = this }.ShowDialog();
}
