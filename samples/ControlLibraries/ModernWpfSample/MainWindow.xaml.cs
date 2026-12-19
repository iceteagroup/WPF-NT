// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using ModernWpf.Controls;
namespace ModernWpfSample
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            NavView.SelectedItem = NavView.MenuItems[0];
        }

        void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            var item = args.SelectedItem as NavigationViewItem;
            if (item == null) return;
            object page = (item.Tag as string) switch
            {
                "Text" => new Pages.TextPage(),
                "Collections" => new Pages.CollectionsPage(),
                "Commands" => new Pages.CommandsPage(),
                _ => new Pages.BasicPage(),
            };
            sender.Header = item.Content;
            ContentFrame.Navigate(page);
        }
    }
}
