// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.Dialogs;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Controls
{
    /// <summary>Commands of the shell's window (key gestures without a view model command).</summary>
    public static class ShellCommands
    {
        /// <summary>Opens the search palette (Ctrl+K).</summary>
        public static readonly RoutedCommand Search = new(nameof(Search), typeof(ShellCommands));
    }
}

namespace RelayCrm
{
    /// <summary>
    /// The shell's window: binds to the <see cref="ShellViewModel"/>, hosts the search palette (Ctrl+K) and adapts the
    /// navigation bar to the width (an icon rail below 1200 pixels, a drawer behind the menu button below 768, as the Wisej
    /// app's Tablet and Phone client profiles do).
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            Shell = new ShellViewModel();
            DataContext = Shell;
            // The colors of Relay's surfaces from the theme in use, and again whenever it changes (Themes/Relay.xaml).
            ThemeColors.Track(this);
            InitializeComponent();
            AppDialogs.Service ??= new DialogService(() => this);

            // The search palette (Ctrl+K, the search box): pages, contacts, companies and deals, searched by the view model.
            Palette = new CommandPalette
            {
                FilterMode = CommandFilterMode.Server,
                PlaceholderText = "Search pages, contacts, companies, deals…",
                Width = 640,
            };
            Palette.QueryChanged += (s, e) => e.Results = Shell.Search(e.Query);
            Palette.CommandExecuted += (s, e) => Shell.Execute(e.Command);
            CommandBindings.Add(new CommandBinding(ShellCommands.Search, (s, e) => Palette.Show()));
            Shell.ShutdownRequested += (s, e) => Close();
            SizeChanged += (s, e) => FitWidth(ActualWidth);
        }

        /// <summary>The shell's view model.</summary>
        public ShellViewModel Shell { get; }

        /// <summary>The search palette.</summary>
        public CommandPalette Palette { get; }

        private string _layout = "";

        // Default (≥ 1200): the navigation bar; Tablet: an icon rail; Phone (< 768): the menu button opens it over the page.
        private void FitWidth(double width)
        {
            string layout = width < 768 ? "phone" : width < 1200 ? "tablet" : "default";
            if (layout == _layout)
            {
                return;
            }

            _layout = layout;
            HideDrawer();
            bool rail = layout == "tablet";
            sidebar.Visibility = layout == "phone" ? Visibility.Collapsed : Visibility.Visible;
            sidebar.Width = rail ? 64 : 220;
            menuButton.Visibility = layout == "phone" ? Visibility.Visible : Visibility.Collapsed;
            searchBox.Width = layout == "phone" ? 40 : layout == "tablet" ? 200 : 260;
            Ui.SetPlaceholder(searchBox, layout == "phone" ? null : "Search…   Ctrl+K");
            newButton.Content = layout == "phone" ? null : "New";
            foreach (Button button in FindAll<Button>(navigation))
            {
                Ui.SetDisplay(button, rail ? ButtonDisplay.Icon : ButtonDisplay.Both);
                button.ToolTip = rail ? button.Content : null;
            }

            if (brand.Template.FindName("brandText", brand) is TextBlock text)
            {
                text.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private static IEnumerable<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T t)
                {
                    yield return t;
                }

                foreach (T found in FindAll<T>(child))
                {
                    yield return found;
                }
            }
        }

        private void searchBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            Palette.Show();
        }

        private void newButton_Click(object sender, RoutedEventArgs e) => OpenMenu(newButton.ContextMenu, newButton);

        private void userAvatar_Click(object sender, EventArgs e) => OpenMenu(userAvatar.ContextMenu, userAvatar);

        private static void OpenMenu(ContextMenu menu, FrameworkElement target)
        {
            menu.PlacementTarget = target;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = target.DataContext;
            menu.IsOpen = true;
        }

        // Phone: the navigation bar over the page until a page is chosen or the page is pressed.
        private void menuButton_Click(object sender, RoutedEventArgs e)
        {
            if (drawerHost.Child is not null)
            {
                HideDrawer();
                return;
            }

            shell.Children.Remove(sidebar);
            sidebar.Visibility = Visibility.Visible;
            sidebar.Width = 220;
            drawerHost.Child = sidebar;
            drawerHost.Visibility = Visibility.Visible;
            drawerScrim.Visibility = Visibility.Visible;
            Shell.PropertyChanged += HideDrawerOnNavigate;
        }

        private void HideDrawerOnNavigate(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShellViewModel.Current))
            {
                HideDrawer();
            }
        }

        private void HideDrawer()
        {
            Shell.PropertyChanged -= HideDrawerOnNavigate;
            if (drawerHost.Child is null)
            {
                return;
            }

            drawerHost.Child = null;
            drawerHost.Visibility = Visibility.Collapsed;
            drawerScrim.Visibility = Visibility.Collapsed;
            shell.Children.Insert(0, sidebar);
            sidebar.Visibility = _layout == "phone" ? Visibility.Collapsed : Visibility.Visible;
        }

        private void drawerScrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideDrawer();
    }
}
