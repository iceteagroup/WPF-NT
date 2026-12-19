// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Windows;
using ControlzEx.Theming;
using MahApps.Metro.Controls;
using MahApps.Metro.Controls.Dialogs;

namespace MahAppsSample
{
    public class Person { public bool Active { get; set; } public string Name { get; set; } public string City { get; set; } public int Score { get; set; } }

    public partial class MainWindow : MetroWindow
    {
        private readonly IDialogCoordinator _dialogs = DialogCoordinator.Instance;
        private bool _dark;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
            Grid.ItemsSource = new List<Person>
            {
                new Person { Active = true, Name = "Ada Lovelace", City = "London", Score = 98 },
                new Person { Active = false, Name = "Alan Turing", City = "Manchester", Score = 95 },
                new Person { Active = true, Name = "Grace Hopper", City = "New York", Score = 97 },
                new Person { Active = true, Name = "Edsger Dijkstra", City = "Amsterdam", Score = 93 },
                new Person { Active = false, Name = "Barbara Liskov", City = "Boston", Score = 94 },
            };
        }

        private void OpenFlyout_Click(object sender, RoutedEventArgs e) => SettingsFlyout.IsOpen = !SettingsFlyout.IsOpen;

        private async void ShowDialog_Click(object sender, RoutedEventArgs e)
        {
            var r = await _dialogs.ShowMessageAsync(this, "Hello", "This is a MahApps message dialog shown through DialogCoordinator.",
                MessageDialogStyle.AffirmativeAndNegative);
            Title = "Dialog result: " + r;
        }

        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _dark = !_dark;
            ThemeManager.Current.ChangeTheme(Application.Current, _dark ? "Dark.Blue" : "Light.Blue");
        }
    }
}
