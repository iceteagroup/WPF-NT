// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>The check mark of a checked menu item on a <see cref="ToolBar"/>, in the Aero2 theme.</summary>
public sealed class ToolBarCheckMarkTests : ModernTest
{
    [Test]
    public void Aero2_CheckMarkStandsOutFromItsBackground()
    {
        var item = new MenuItem { Header = "Checked", IsCheckable = true, IsChecked = true };
        var menu = new MenuItem { Header = "Menu", Items = { item } };
        var bar = new ToolBar { Items = { new Menu { Items = { menu } } } };
        bar.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/PresentationFramework.Aero2;component/themes/Aero2.NormalColor.xaml", UriKind.Relative) });
        Host(bar, 300, 100);
        menu.IsSubmenuOpen = true;
        DoEvents();
        var panel = (Border)item.Template.FindName("GlyphPanel", item);
        True(panel is { Visibility: Visibility.Visible }, "no check mark");
        Color back = ((SolidColorBrush)panel.Background).Color, mark = ((SolidColorBrush)((System.Windows.Shapes.Path)panel.Child).Stroke).Color;

        // The background is drawn over the light menu.
        double behind = Light(Color.FromRgb(0xEE, 0xF5, 0xFD)), shown = behind + (Light(back) - behind) * back.A / 255.0;
        True(Math.Abs(shown - Light(mark)) > 80, $"the mark {mark} can't be seen on {back}");
        menu.IsSubmenuOpen = false;
        System.Windows.Input.Mouse.Capture(null); // the menu keeps the mouse, also for the next test
        DoEvents();
    }

    private static double Light(Color c) => 0.3 * c.R + 0.59 * c.G + 0.11 * c.B;
}
