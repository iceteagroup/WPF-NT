// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Testing;
using InheritancePages;

namespace WpfNt.Modern.Tests;

/// <summary>XAML classes that derive from XAML classes (docs/VISUAL-INHERITANCE.md).</summary>
public sealed class VisualInheritanceTests : ModernTest
{
    private static string Names(Panel panel) =>
        string.Join(",", panel.Children.OfType<FrameworkElement>().Select(child => child.Name));

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));

    [Test]
    public void ChangesInheritedElementsInPlace()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new DerivedWindow();
        app.Show(window);
        Equal("Derived", window.Title);
        Equal(400.0, window.Width);
        Equal("Save", window.Ok.Content);
        True(ReferenceEquals(window.Buttons, window.Ok.Parent), "the inherited button keeps its parent");
        Equal(Colors.Blue, ((SolidColorBrush)window.Ok.Background).Color);
        Equal(Colors.Green, ((SolidColorBrush)window.Ok.Foreground).Color);
        True(ReferenceEquals(window.Ok, window.FindName("ok")), "one name, one element");
        True(ReferenceEquals(window.Content, window.FindName("root")), "the base content stays");
        Equal(2, window.ContentGrid.ColumnDefinitions.Count);
    }

    [Test]
    public void OrdersChildren()
    {
        using HeadlessApp app = HeadlessApp.Start();
        Equal("help,ok,styled,last,cancel", Names(new DerivedWindow().Buttons));
    }

    [Test]
    public void MovesAnInheritedElementIntoANewOne()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new DerivedWindow();
        app.Show(window);
        True(ReferenceEquals(window.FindName("frame"), window.NameBox.Parent), "in the new border");
        Equal("frame,echo", Names(window.ContentGrid));
        Equal("moved", window.NameBox.Text);
        Equal("moved", ((TextBlock)window.FindName("echo")).Text);
    }

    [Test]
    public void RunsTheHandlersOfEachClass()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new DerivedWindow();
        app.Show(window);
        Click(window.Ok);
        Click(window.Cancel);
        Click((Button)window.FindName("help"));
        Click(window.Styled);
        Click((Button)window.FindName("last"));
        Equal("base ok,derived save,base cancel,derived help,base style,derived style", string.Join(",", window.Log));
    }

    [Test]
    public void ConnectsDeferredResourcesToTheirClass()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new DerivedWindow();
        app.Show(window);
        var menu = (ContextMenu)window.FindResource("Menu");
        ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var button = (Button)((DataTemplate)window.FindResource("Template")).LoadContent();
        Click(button);
        Equal("base menu,base template", string.Join(",", window.Log));
        Equal(Colors.Blue, ((SolidColorBrush)window.FindResource("Shared")).Color);
        Equal(Colors.Red, ((SolidColorBrush)new BaseWindow().FindResource("Shared")).Color);
    }

    [Test]
    public void DerivesOverSeveralClasses()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new ThirdWindow();
        app.Show(window);
        Equal("Third", window.Title);
        Equal("Third", window.Ok.Content);
        Equal("From the second class", window.Help.ToolTip);
        Click(window.Ok);
        Equal("middle,base ok,derived save,third", string.Join(",", window.Log));
    }

    [Test]
    public void DerivesFromAClassInALibrary()
    {
        using HeadlessApp app = HeadlessApp.Start();
        var window = new FromLibraryWindow();
        app.Show(window);
        Equal("ok,check,secret", Names(window.panel));
        Equal(new Thickness(4), window.panel.Margin);
        Click(window.Ok);
        Click((Button)window.FindName("secret"));
        Equal("library ok,derived apply,library secret", string.Join(",", window.Log));
    }

    [Test]
    public void LoadsByUri()
    {
        using HeadlessApp app = HeadlessApp.Start();
        const string folder = "/VisualInheritance.Pages;component/";
        var markupOnly = (MarkupOnlyWindow)Application.LoadComponent(new Uri(folder + "MarkupOnlyWindow.xaml", UriKind.Relative));
        Equal("Markup only", markupOnly.Title);
        Equal("Loaded by URI", ((Button)markupOnly.FindName("ok")).Content);
        var derived = (DerivedWindow)Application.LoadComponent(new Uri(folder + "DerivedWindow.xaml", UriKind.Relative));
        Equal("help,ok,styled,last,cancel", Names(derived.Buttons));
        Click(derived.Ok);
        Equal("base ok,derived save", string.Join(",", derived.Log));
    }
}
