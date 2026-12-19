// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace WinFormsInWpf;

/// <summary>The WPF window: customers on the left (WPF), the order panel on the right (Windows Forms).</summary>
public partial class MainWindow : Window
{
    internal static readonly string[] Customers =
    [
        "Alfreds Futterkiste", "Ana Trujillo Emparedados", "Around the Horn", "Berglunds snabbköp", "Blondel père et fils",
        "Bon app'", "Bottom-Dollar Markets", "Chop-suey Chinese", "Ernst Handel", "Folk och fä HB", "Frankenversand",
    ];

    public MainWindow()
    {
        InitializeComponent();
        Orders = new OrderPanel();
        formsHost.Child = Orders;
        foreach (string customer in Customers)
        {
            customers.Items.Add(customer);
        }

        // WPF -> Windows Forms: the selected customer fills the Windows Forms text box.
        customers.SelectionChanged += (_, _) => Orders.Customer = customers.SelectedItem as string ?? string.Empty;

        // Windows Forms -> WPF: the panel's events update the WPF status bar.
        Orders.LineAdded += (_, text) => status.Text = text;
    }

    internal OrderPanel Orders { get; }
}
