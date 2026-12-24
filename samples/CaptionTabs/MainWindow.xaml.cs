// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls.Modern;

namespace CaptionTabs;

/// <summary>A window with its tabs, an icon and a search box in the title bar.</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // The strip with the tabs is the caption: it drags the window, and its tabs and text box keep the mouse.
        Loaded += (s, e) => this.SetTitleBar((UIElement)Tabs.Template.FindName("PART_TitleBar", Tabs));
    }
}
