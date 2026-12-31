// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HelloWasm;

/// <summary>
/// ?a11ytest: ordinary controls for eng/WPF-NT/wasm/accessibility.js (docs/ACCESSIBILITY.md, "Browser"). What the user
/// does with them is written to the console (WPFNT-A11Y).
/// </summary>
internal sealed class AccessibilityWindow : Window
{
    private sealed record Order(string Customer, int Total);

    public AccessibilityWindow()
    {
        Title = "Accessibility test";
        static void Print(string text) => Console.WriteLine($"WPFNT-A11Y {text}");
        static T Named<T>(T element, string name)
            where T : DependencyObject
        {
            AutomationProperties.SetName(element, name);
            return element;
        }

        var file = new MenuItem { Header = "_File" };
        var create = new MenuItem { Header = "_New" };
        create.Click += (_, _) => Print("menu=new");
        file.Items.Add(create);
        file.Items.Add(new MenuItem { Header = "_Read only", IsCheckable = true, IsChecked = true });
        var menu = new Menu();
        menu.Items.Add(file);
        menu.Items.Add(new MenuItem { Header = "_Help" });

        var name = Named(new TextBox(), "Name");
        AutomationProperties.SetHelpText(name, "First and last name");
        AutomationProperties.SetIsRequiredForForm(name, true);
        name.TextChanged += (_, _) => Print($"name={name.Text}");
        var password = Named(new PasswordBox(), "Password");
        password.PasswordChanged += (_, _) => Print($"password={password.Password}");
        var notes = Named(new TextBox { AcceptsReturn = true, Text = "First line\r\nSecond line", Height = 44 }, "Notes");
        var check = new CheckBox { Content = "Subscribe" };
        check.Checked += (_, _) => Print("subscribe=True");
        check.Unchecked += (_, _) => Print("subscribe=False");
        var large = new RadioButton { Content = "Large" };
        large.Checked += (_, _) => Print("large=True");
        var color = Named(new ComboBox { ItemsSource = new[] { "Red", "Green", "Blue" }, SelectedIndex = 0 }, "Color");
        color.SelectionChanged += (_, _) => Print($"color={color.SelectedItem}");
        var city = Named(new ComboBox { IsEditable = true, ItemsSource = new[] { "Rome", "Oslo" }, Text = "Oslo" }, "City");
        var volume = Named(new Slider { Maximum = 100, Value = 40, SmallChange = 1 }, "Volume");
        volume.ValueChanged += (_, _) => Print($"volume={volume.Value}");
        var progress = Named(new ProgressBar { Value = 25, Height = 10 }, "Progress");
        var dialog = new Button { Content = "Open dialog" };
        dialog.Click += async (_, _) =>
        {
            Print("dialog open");
            Print($"dialog={await MessageBox.ShowAsync("Save the changes?", "Question", MessageBoxButton.YesNo)}");
        };
        var left = new StackPanel { Width = 260, Margin = new Thickness(12) };
        foreach (UIElement element in new UIElement[]
        {
            name, password, notes, check, new RadioButton { Content = "Small", IsChecked = true }, large, color, city, volume, progress, dialog,
            new Button { Content = "Not available", IsEnabled = false },
        })
        {
            ((FrameworkElement)element).Margin = new Thickness(0, 0, 0, 8);
            left.Children.Add(element);
        }

        var list = Named(new ListBox { Height = 90 }, "Fruits");
        for (int i = 1; i <= 30; i++)
        {
            list.Items.Add($"Fruit {i}");
        }

        list.SelectionChanged += (_, _) => Print($"fruit={list.SelectedItem}");
        var tree = Named(new TreeView { Height = 90 }, "Folders");
        var documents = new TreeViewItem { Header = "Documents" };
        documents.Items.Add(new TreeViewItem { Header = "Letters" });
        documents.Expanded += (_, _) => Print("expanded=Documents");
        tree.Items.Add(documents);
        tree.Items.Add(new TreeViewItem { Header = "Pictures" });
        var grid = Named(new DataGrid { ItemsSource = new[] { new Order("Adams", 10), new Order("Baker", 20) }, IsReadOnly = true, Height = 110 }, "Orders");
        var tabs = Named(new TabControl { Height = 80 }, "Sections");
        tabs.Items.Add(new TabItem { Header = "General", Content = new TextBlock { Text = "The general page" } });
        tabs.Items.Add(new TabItem { Header = "Details", Content = new TextBlock { Text = "The details page" } });
        tabs.SelectionChanged += (_, _) => Print($"tab={((TabItem)tabs.SelectedItem).Header}");
        var link = new Hyperlink(new Run("More information"));
        link.Click += (_, _) => Print("link");
        var status = new TextBlock { Text = "Nothing saved" };
        var save = new Button { Content = "Save" };
        save.Click += (_, _) =>
        {
            status.Text = "Saved";
            UIElementAutomationPeer.CreatePeerForElement(save).RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.All, "The document was saved", "save");
        };
        var right = new StackPanel { Width = 420, Margin = new Thickness(12) };
        foreach (FrameworkElement element in new FrameworkElement[] { list, tree, grid, tabs, new TextBlock(link), status, save })
        {
            element.Margin = new Thickness(0, 0, 0, 8);
            right.Children.Add(element);
        }

        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        columns.Children.Add(left);
        columns.Children.Add(right);
        var root = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        root.Children.Add(columns);
        Content = root;
        Loaded += (_, _) =>
        {
            name.Focus();
            Print("ready");
        };
    }
}
