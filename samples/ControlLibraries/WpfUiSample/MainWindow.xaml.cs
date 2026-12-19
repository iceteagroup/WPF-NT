// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using Wpf.Ui;
using Wpf.Ui.Controls;
namespace WpfUiSample;
public partial class MainWindow : FluentWindow
{
    public static SnackbarService Snackbar { get; } = new();
    public static ContentDialogService Dialogs { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        Snackbar.SetSnackbarPresenter(RootSnackbar);
        Dialogs.SetDialogHost(RootContentDialogHost);
        Loaded += (_, _) => RootNavigation.Navigate(typeof(Pages.BasicInputPage));
    }
}
