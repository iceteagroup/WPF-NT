// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using InheritanceLibrary;

namespace InheritancePages;

public partial class FromLibraryWindow : LibraryWindow
{
    public FromLibraryWindow() => InitializeComponent();

    public Button Ok => ok;

    private void OnApply(object sender, RoutedEventArgs e) => Log.Add("derived apply");
}
