// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using ModernWpf;
using ModernWpf.Controls;
namespace ModernWpfSample.Pages
{
    public partial class CommandsPage : System.Windows.Controls.Page
    {
        public CommandsPage()
        {
            InitializeComponent();
            DarkSwitch.IsOn = ThemeManager.Current.ApplicationTheme == ApplicationTheme.Dark;
        }

        void Command_Click(object sender, RoutedEventArgs e)
            => LastCommand.Text = "Last command: " + ((AppBarButton)sender).Label;

        async void ShowDialog_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "Save your work?",
                Content = "You have unsaved changes. Do you want to save them before closing?",
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Don't save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            var result = await dialog.ShowAsync();
            DialogResultText.Text = "Dialog result: " + result;
        }

        void DarkSwitch_Toggled(object sender, RoutedEventArgs e)
            => ThemeManager.Current.ApplicationTheme = DarkSwitch.IsOn ? ApplicationTheme.Dark : ApplicationTheme.Light;
    }
}
