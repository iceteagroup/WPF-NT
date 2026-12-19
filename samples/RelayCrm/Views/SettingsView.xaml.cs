// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>The settings view: binds to <see cref="SettingsViewModel"/>; Delete in the tags grid removes the tag.</summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void tagsGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && DataContext is SettingsViewModel model)
        {
            e.Handled = true;
            model.RemoveTagCommand.Execute(null);
        }
    }
}
