// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace InheritancePages;

public partial class DerivedWindow : BaseWindow
{
    public DerivedWindow() => InitializeComponent();

    public Button Ok => ok;

    public Button Cancel => cancel;

    public Button Styled => styled;

    public StackPanel Buttons => buttons;

    public Grid ContentGrid => content;

    public TextBox NameBox => name;

    private void OnSave(object sender, RoutedEventArgs e) => Log.Add("derived save");

    private void OnHelp(object sender, RoutedEventArgs e) => Log.Add("derived help");

    private void OnDerivedStyleClick(object sender, RoutedEventArgs e) => Log.Add("derived style");
}
