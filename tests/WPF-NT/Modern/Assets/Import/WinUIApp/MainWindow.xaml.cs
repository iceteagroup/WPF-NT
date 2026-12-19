// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;

namespace WinUIApp;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        this.InitializeComponent();
        ViewModel = new OrdersViewModel();
    }

    public OrdersViewModel ViewModel { get; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() => Banner.IsOpen = true);
        Heading.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.SteelBlue);
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        var where = e.GetPosition(Root);
        Banner.Message = $"Tapped at {where.X:0}, {where.Y:0}";
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".txt");
        var file = await picker.PickSingleFileAsync();
    }
}
