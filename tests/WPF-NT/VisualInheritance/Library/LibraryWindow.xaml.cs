// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace InheritanceLibrary;

public partial class LibraryWindow : Window
{
    public LibraryWindow() => InitializeComponent();

    public List<string> Log { get; } = new();

    private void OnOk(object sender, RoutedEventArgs e) => Log.Add("library ok");

    private void OnSecret(object sender, RoutedEventArgs e) => Log.Add("library secret");
}
