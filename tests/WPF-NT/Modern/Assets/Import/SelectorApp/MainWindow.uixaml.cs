// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Acme.Controls;
using Acme.Interactivity;

namespace SelectorApp;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnCopy(object? sender, RoutedEventArgs e)
    {
        var box = this.FindControl<TextBox>("NameBox");
        box.IsVisible = box.Text?.Length > 0;
        var width = Bounds.Width;
    }
}
