// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using MaterialDesignThemes.Wpf;

namespace MaterialDesignSample;

public class Person
{
    public bool Active { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public int Age { get; set; }
}

public partial class MainWindow : Window
{
    private readonly PaletteHelper _palette = new();

    public MainWindow()
    {
        InitializeComponent();
        var people = new List<Person>
        {
            new() { Active = true,  Name = "Ada Lovelace",    Role = "Engineer",  Age = 36 },
            new() { Active = false, Name = "Alan Turing",     Role = "Scientist", Age = 41 },
            new() { Active = true,  Name = "Grace Hopper",    Role = "Admiral",   Age = 85 },
            new() { Active = true,  Name = "Linus Torvalds",  Role = "Maintainer",Age = 56 },
            new() { Active = false, Name = "Margaret Hamilton", Role = "Director", Age = 90 },
        };
        People.ItemsSource = people;
        Grid.ItemsSource = people;
    }

    private void Snack_Click(object sender, RoutedEventArgs e)
        => Snack.MessageQueue?.Enqueue("Hello from the snackbar", "UNDO", () => DialogResultText.Text = "Undo clicked");

    private async void Dialog_Click(object sender, RoutedEventArgs e)
    {
        var content = new StackPanel { Margin = new Thickness(24), Width = 320 };
        content.Children.Add(new TextBlock { Text = "Discard draft?", FontSize = 20, Margin = new Thickness(0, 0, 0, 12) });
        content.Children.Add(new TextBlock { Text = "This dialog is shown by DialogHost.Show.", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "CANCEL", Style = (Style)FindResource("MaterialDesignFlatButton"), Command = DialogHost.CloseDialogCommand, CommandParameter = "Cancel" };
        var ok = new Button { Content = "DISCARD", Style = (Style)FindResource("MaterialDesignFlatButton"), Command = DialogHost.CloseDialogCommand, CommandParameter = "Discard" };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        content.Children.Add(buttons);
        var result = await DialogHost.Show(content, "RootDialog");
        DialogResultText.Text = $"Dialog result: {result}";
    }

    private void DarkToggle_Changed(object sender, RoutedEventArgs e)
    {
        var theme = _palette.GetTheme();
        theme.SetBaseTheme(DarkToggle.IsChecked == true ? BaseTheme.Dark : BaseTheme.Light);
        _palette.SetTheme(theme);
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
}
