// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace HelloWasm;

/// <summary>A modal dialog, shown with <c>ShowDialogAsync</c> (every browser) or <c>ShowDialog</c> (browsers with JSPI).</summary>
public partial class EditDialog : Window
{
    public EditDialog()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Customer.Focus();
            Customer.SelectAll();
        };
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
