// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace InheritancePages;

public partial class BaseWindow : Window
{
    public BaseWindow() => InitializeComponent();

    public List<string> Log { get; } = new();

    private void OnOk(object sender, RoutedEventArgs e) => Log.Add("base ok");

    private void OnCancel(object sender, RoutedEventArgs e) => Log.Add("base cancel");

    private void OnBaseStyleClick(object sender, RoutedEventArgs e) => Log.Add("base style");

    private void OnBaseMenuClick(object sender, RoutedEventArgs e) => Log.Add("base menu");

    private void OnBaseTemplateClick(object sender, RoutedEventArgs e) => Log.Add("base template");
}
