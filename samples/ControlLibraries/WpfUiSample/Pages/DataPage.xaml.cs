// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
namespace WpfUiSample.Pages;
public partial class DataPage : Page
{
    public DataPage() { InitializeComponent(); People.ItemsSource = Data; PeopleGrid.ItemsSource = Data; }
    public record Person(string Name, string Role, int Age);
    private static readonly Person[] Data =
    {
        new("Ada Lovelace", "Mathematician", 36), new("Alan Turing", "Computer scientist", 41),
        new("Grace Hopper", "Rear admiral", 85), new("Linus Torvalds", "Kernel developer", 56),
        new("Margaret Hamilton", "Software engineer", 89),
    };
}
