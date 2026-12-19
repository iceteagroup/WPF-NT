// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
namespace WpfUiSample.Pages;
public partial class BasicInputPage : Page
{
    public BasicInputPage() { InitializeComponent(); }
    private void OnShowSnackbar(object sender, RoutedEventArgs e) =>
        MainWindow.Snackbar.Show("Saved", "Your changes were saved successfully.", ControlAppearance.Success,
            new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(30));

    private async void OnShowDialog(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Save your work?",
            Content = "You have unsaved changes. Do you want to save them before closing?",
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Don't save",
            CloseButtonText = "Cancel",
        };
        var result = await MainWindow.Dialogs.ShowAsync(dialog, CancellationToken.None);
        DialogResultText.Text = "Dialog result: " + result;
    }
}
