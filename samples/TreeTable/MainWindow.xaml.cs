// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace TreeTable;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new Plan();
    }

    private void OnExpandAll(object sender, RoutedEventArgs e) => Grid.ActualSource.ExpandAll();

    private void OnCollapseAll(object sender, RoutedEventArgs e) => Grid.ActualSource.CollapseAll();
}
