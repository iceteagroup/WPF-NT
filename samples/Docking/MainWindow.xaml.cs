// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Suite;

namespace Docking;

/// <summary>The window of the editor. It keeps the arrangement of the panes in the folder for local settings.</summary>
public partial class MainWindow : Window
{
    private static readonly string s_layout = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfNtDockingSample.json");
    private readonly Editor _editor = new();

    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContext = _editor;
        Loaded += (_, _) => Restore();
        Closed += (_, _) => Workspace.SaveLayoutFile(s_layout);
    }

    private void Restore()
    {
        try
        {
            if (File.Exists(s_layout))
            {
                Workspace.LoadLayoutFile(s_layout);
            }
        }
        catch (FormatException)
        {
            // Not a layout: the panes stay where they are.
        }

        if (_editor.Open.Count == 0)
        {
            _editor.Show("invoice.cs");
            _editor.Show("readme.md");
        }
    }

    /// <summary>The layout names a document of the last run: the editor opens it, and its pane is there.</summary>
    private void OnPaneRequested(object sender, DockPaneRequestedEventArgs e) => _editor.Show(e.Name);

    private void OnFileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems is [string file])
        {
            _editor.Show(file);
        }
    }
}
