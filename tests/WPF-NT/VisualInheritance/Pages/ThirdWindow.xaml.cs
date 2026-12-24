// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace InheritancePages;

public partial class ThirdWindow : MiddleWindow
{
    public ThirdWindow() => InitializeComponent();

    public Button Help => help;

    private void OnThird(object sender, RoutedEventArgs e) => Log.Add("third");
}
