// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>Checks of the harness itself: hosting, input, snapshots, palette lookup.</summary>
public sealed class HarnessTests : ModernTest
{
    [Test]
    public void ClickReachesButton()
    {
        int clicks = 0;
        var button = new Button { Content = "Click", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        var window = Host(new StackPanel { Children = { button } }, 200, 100);
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
    }

    [Test]
    public void GenericDictionaryLoads()
    {
        var generic = (ResourceDictionary)Application.LoadComponent(new Uri("/WpfNt.Modern;component/Themes/Generic.xaml", UriKind.Relative));
        Equal(6, generic.MergedDictionaries.Count);
    }

    [Test]
    public void SnapshotAndPalette()
    {
        var border = new Border { Width = 50, Height = 50 };
        var window = Host(new StackPanel { Children = { border } }, 100, 100, dark: true);
        Equal(Colors.Red, ModernTheme.Get(border, "Harness.Test", "#FF0000", "#00FF00") == Colors.Red ? Colors.Green : Colors.Red);
        border.Resources["Harness.Test"] = Colors.Blue;
        Equal(Colors.Blue, ModernTheme.Get(border, "Harness.Test", "#FF0000", "#00FF00"));
        border.Background = Brushes.Orange;
        DoEvents();
        string path = Snapshot(window, "Harness", "orange");
        True(File.Exists(path));
        Equal(Colors.Orange, PixelAt(window, 50, 10));
        Equal(DarkBackground, PixelAt(window, 90, 80));
    }
}
