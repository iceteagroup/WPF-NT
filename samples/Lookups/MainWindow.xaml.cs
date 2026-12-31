// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls.Suite;

namespace Lookups;

public partial class MainWindow : Window
{
    private readonly Project _project = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _project;
    }

    private void OnNewLabel(object sender, LookupNewItemEventArgs e)
    {
        _project.Labels.Add(e.Text);
        e.Item = e.Text;
    }
}
