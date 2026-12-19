// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace McpProbe;

/// <summary>
/// The application the MCP tests drive (tests/mcp/run.sh): its elements have names (x:Name) the scripts address.
/// "McpProbe --enable" calls Application.EnableMcp("Probe") itself instead of relying on WPF_NT_MCP.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        if (args.Contains("--enable"))
        {
            Application.EnableMcp("Probe");
        }

        app.Startup += (_, e) => Console.WriteLine("ARGS=" + string.Join(' ', e.Args));
        var window = new MainWindow();
        app.MainWindow = window;
        window.Show();
        return app.Run();
    }
}

/// <summary>The main window.</summary>
public sealed class MainWindow : Window
{
    private readonly TextBlock _status = new() { Name = "status", Text = "Ready", Margin = new Thickness(4) };

    public MainWindow()
    {
        Name = "mainWindow";
        Title = "MCP Probe";
        Width = 640;
        Height = 480;
        Left = 40;
        Top = 40;
        Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xF8));

        var menu = new Menu { Name = "mainMenu" };
        var file = new MenuItem { Header = "_File" };
        var settings = new MenuItem { Header = "_Settings..." };
        settings.Click += (_, _) => ShowSettings();
        var about = new MenuItem { Header = "_About" };
        about.Click += (_, _) => _status.Text = "Answer: " + MessageBox.Show(this, "MCP Probe 1.0", "About MCP Probe", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        var exit = new MenuItem { Header = "E_xit" };
        exit.Click += (_, _) => Close();
        file.Items.Add(settings);
        file.Items.Add(about);
        file.Items.Add(new Separator());
        file.Items.Add(exit);
        menu.Items.Add(file);

        var nameBox = new TextBox { Name = "nameBox", Width = 220, Margin = new Thickness(4) };
        var greet = new Button { Name = "greetButton", Content = "_Greet", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        greet.Click += (_, _) => _status.Text = "Hello, " + (nameBox.Text.Length == 0 ? "nobody" : nameBox.Text) + "!";
        var agree = new CheckBox { Name = "agreeBox", Content = "I agree", Margin = new Thickness(4) };
        agree.Click += (_, _) => _status.Text = "Agreed: " + agree.IsChecked;
        var color = new ComboBox { Name = "colorBox", Width = 120, Margin = new Thickness(4), ItemsSource = new[] { "Red", "Green", "Blue" }, SelectedIndex = 0 };
        var list = new ListBox { Name = "fruitList", Height = 90, Margin = new Thickness(4) };
        foreach (string fruit in new[] { "Apple", "Banana", "Cherry", "Date" })
        {
            list.Items.Add(fruit);
        }

        list.SelectionChanged += (_, _) => _status.Text = "Fruit: " + list.SelectedItem;
        var tree = new TreeView { Name = "folderTree", Height = 90, Margin = new Thickness(4) };
        var documents = new TreeViewItem { Header = "Documents" };
        documents.Items.Add(new TreeViewItem { Header = "Letters" });
        documents.Items.Add(new TreeViewItem { Header = "Reports" });
        tree.Items.Add(documents);
        tree.Items.Add(new TreeViewItem { Header = "Pictures" });

        var dialog = new Button { Name = "dialogButton", Content = "Settings...", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        dialog.Click += (_, _) => ShowSettings();
        var crash = new Button { Name = "throwButton", Content = "Throw", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        crash.Click += (_, _) => throw new InvalidOperationException("the probe threw on purpose");
        var frame = new Button { Name = "frameButton", Content = "Nested frame", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        frame.Click += (_, _) =>
        {
            // A nested frame without a window (a modal loop): it ends after two seconds.
            var nested = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                nested.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(nested);
            _status.Text = "Frame ended";
        };

        var ask = new Button { Name = "askButton", Content = "Ask", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        ask.Click += async (_, _) =>
        {
            // A message box without a nested frame (MessageBox.ShowAsync): the click returns at once.
            MessageBoxResult answer = await MessageBox.ShowAsync("Delete 3 files?", "Confirm", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            _status.Text = "Asked: " + answer;
        };
        var toast = new Button { Name = "toastButton", Content = "Toast", Margin = new Thickness(4), Padding = new Thickness(12, 2, 12, 2) };
        toast.Click += (_, _) =>
        {
            // A notification added to the window that removes itself after two seconds.
            var note = new Border { Name = "toast", Background = Brushes.Black, Padding = new Thickness(8), Child = new TextBlock { Text = "Saved", Foreground = Brushes.White } };
            DockPanel.SetDock(note, Dock.Top);
            var panel = (DockPanel)Content;
            panel.Children.Insert(0, note);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                panel.Children.Remove(note);
            };
            timer.Start();
        };

        var tabs = new TabControl { Name = "tabs", Margin = new Thickness(4) };
        var form = new WrapPanel();
        form.Children.Add(new Label { Content = "_Name:", Target = nameBox });
        form.Children.Add(nameBox);
        form.Children.Add(greet);
        form.Children.Add(agree);
        form.Children.Add(color);
        form.Children.Add(dialog);
        form.Children.Add(crash);
        form.Children.Add(frame);
        form.Children.Add(ask);
        form.Children.Add(toast);
        tabs.Items.Add(new TabItem { Header = "General", Content = form });
        var lists = new UniformGrid { Columns = 2 };
        lists.Children.Add(list);
        lists.Children.Add(tree);
        tabs.Items.Add(new TabItem { Header = "Lists", Content = lists });
        tabs.Items.Add(new TabItem { Header = "Notes", Content = new TextBox { Name = "notesBox", AcceptsReturn = true, Text = "Line one" } });
        var grid = new DataGrid { Name = "ordersGrid", AutoGenerateColumns = false, CanUserAddRows = false, ItemsSource = Orders, Margin = new Thickness(4) };
        grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new Binding(nameof(ProbeOrder.Customer)) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Amount", Binding = new Binding(nameof(ProbeOrder.Amount)) { StringFormat = "0.00" } });
        tabs.Items.Add(new TabItem { Header = "Orders", Content = grid });

        var root = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(menu);
        root.Children.Add(_status);
        root.Children.Add(tabs);
        Content = root;
    }

    /// <summary>The orders of the Orders tab.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ProbeOrder> Orders { get; } =
    [
        new("Bon app", 792.75m),
        new("Alfreds", 1255.72m),
        new("Chop-suey", 30m),
    ];

    /// <summary>What the window publishes for an agent: the orders above 100, and an action that adds one.</summary>
    [AutomationData("The orders worth more than 100.")]
    public IReadOnlyList<ProbeOrder> LargeOrders => [.. Orders.Where(o => o.Amount > 100)];

    [AutomationAction("Adds an order.")]
    public string AddOrder(string customer, double amount = 1)
    {
        Orders.Add(new ProbeOrder(customer, (decimal)amount));
        _status.Text = "Orders: " + Orders.Count;
        return "added " + customer;
    }

    private void ShowSettings()
    {
        var settings = new SettingsWindow { Owner = this };
        bool? result = settings.ShowDialog();
        _status.Text = "Settings: " + (result == true ? "saved " + settings.Value : "cancelled");
    }
}

/// <summary>A modal dialog, with a button that opens another one (a dialog of a dialog).</summary>
public sealed class SettingsWindow : Window
{
    public SettingsWindow()
    {
        Name = "settingsWindow";
        Title = "Settings";
        Width = 360;
        Height = 200;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var valueBox = new TextBox { Name = "valueBox", Text = "42", Margin = new Thickness(6) };
        var ok = new Button { Name = "okButton", Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(6) };
        ok.Click += (_, _) =>
        {
            Value = valueBox.Text;
            DialogResult = true;
        };
        var cancel = new Button { Name = "cancelButton", Content = "Cancel", IsCancel = true, Width = 80, Margin = new Thickness(6) };
        var more = new Button { Name = "moreButton", Content = "More...", Width = 80, Margin = new Thickness(6) };
        more.Click += (_, _) => MessageBox.Show(this, "Nothing more", "More", MessageBoxButton.OK);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(more);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Value:", Margin = new Thickness(6, 6, 6, 0) });
        panel.Children.Add(valueBox);
        panel.Children.Add(buttons);
        Content = panel;
    }

    public string Value { get; private set; } = "";
}

/// <summary>An order of the Orders tab.</summary>
public sealed class ProbeOrder(string customer, decimal amount)
{
    public string Customer { get; set; } = customer;

    public decimal Amount { get; set; } = amount;
}
