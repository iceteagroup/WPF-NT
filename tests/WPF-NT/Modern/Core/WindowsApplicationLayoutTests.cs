// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfNt.Platform;

namespace WpfNt.Modern.Tests;

/// <summary>
/// What the layout of an application built for Windows depends on (found with LINQPad 9, docs/COMPATIBILITY.md,
/// "LINQPad"): the size of a window that sets none, the font drawn for Verdana, a tool bar whose tabs are a
/// <see cref="WrapPanel"/> next to buttons docked right, and access keys underlined only on request.
/// </summary>
public sealed class WindowsApplicationLayoutTests : ModernTest
{
    private const string DefaultSizeSwitch = "WpfNt.Window.DefaultSizeFromWorkArea";

    /// <summary>
    /// A window without Width and Height is 800 x 600; with the switch of the desktop runtime it gets what Win32 gives a
    /// window created with CW_USEDEFAULT, three quarters of the primary screen's work area (LINQPad's main window sets
    /// no size: at 800 x 600 its result tabs wrapped into a column and "Connection" was cut off).
    /// </summary>
    [Test]
    public void Window_WithoutSize_GetsThreeQuartersOfTheWorkArea_WithTheSwitch()
    {
        bool had = AppContext.TryGetSwitch(DefaultSizeSwitch, out bool before);
        try
        {
            AppContext.SetSwitch(DefaultSizeSwitch, false);
            (double width, double height) = ShowWithoutSize();
            Near(800, width);
            Near(600, height);

            AppContext.SetSwitch(DefaultSizeSwitch, true);
            Screen primary = Platform.Screens.All[0];
            (width, height) = ShowWithoutSize();
            Near(Math.Floor(primary.WorkArea.Width / primary.Scale * 3 / 4), width);
            Near(Math.Floor(primary.WorkArea.Height / primary.Scale * 3 / 4), height);

            // A size the window sets wins, per dimension.
            var sized = new Window { Width = 320, WindowStyle = WindowStyle.None, Content = new Border() };
            sized.Show();
            DoEvents();
            Near(320, sized.ActualWidth);
            Near(Math.Floor(primary.WorkArea.Height / primary.Scale * 3 / 4), sized.ActualHeight);
            sized.Close();
        }
        finally
        {
            AppContext.SetSwitch(DefaultSizeSwitch, had && before);
        }
    }

    private static (double Width, double Height) ShowWithoutSize()
    {
        var window = new Window { WindowStyle = WindowStyle.None, Content = new Border() };
        window.Show();
        DoEvents();
        (double, double) size = (window.ActualWidth, window.ActualHeight);
        window.Close();
        return size;
    }

    /// <summary>
    /// Verdana, when it is not installed, is drawn with DejaVu Sans (or Bitstream Vera Sans), which has its
    /// proportions, not with an Arial-metric font: LINQPad's result grids ask for Verdana, and in Liberation Sans
    /// their text was a sixth narrower and looked cramped.
    /// </summary>
    [Test]
    public void Verdana_WhenMissing_IsDrawnWithDejaVuSans()
    {
        bool Installed(string family) => Fonts.SystemFontFamilies.Any(f => f.FamilyNames.Values.Any(n => n.Equals(family, StringComparison.OrdinalIgnoreCase)));
        if (Installed("Verdana") || !Installed("DejaVu Sans"))
        {
            throw new TestSkippedException("Verdana is installed, or DejaVu Sans is not");
        }

        True(new Typeface("Verdana").TryGetGlyphTypeface(out GlyphTypeface verdana), "Verdana resolves");
        True(verdana.FamilyNames.Values.Contains("DejaVu Sans"), $"Verdana is drawn with {string.Join(", ", verdana.FamilyNames.Values)}");

        // The other Windows families keep their metric-compatible substitutes.
        if (Installed("Liberation Sans") && !Installed("Arial"))
        {
            True(new Typeface("Arial").TryGetGlyphTypeface(out GlyphTypeface arial), "Arial resolves");
            True(arial.FamilyNames.Values.Contains("Liberation Sans"), $"Arial is drawn with {string.Join(", ", arial.FamilyNames.Values)}");
        }

        // "Item 1" at 12 px: 33.3 in Liberation Sans, 38.8 in DejaVu Sans (40.5 in Verdana).
        var text = new FormattedText("Item 1", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Verdana"), 12, Brushes.Black, 1.0);
        True(text.Width > 37 && text.Width < 42, $"'Item 1' in Verdana 12 is {text.Width:0.##} wide");
    }

    /// <summary>
    /// The shape of LINQPad's results tool bar: a <see cref="DockPanel"/> whose buttons are docked right and whose
    /// tabs are a <see cref="WrapPanel"/> in the rest. With room the tabs are one row; when the docked buttons leave
    /// less than the widest tab, WPF gives every tab the remaining width and stacks them (one per row), which is what
    /// the 800 pixel wide window showed.
    /// </summary>
    [Test]
    public void WrapPanelNextToDockedButtons_IsOneRow_WhenThereIsRoom()
    {
        (DockPanel bar, WrapPanel tabs) = ResultsToolBar();
        Host(bar, 868, 200);
        Near(868 - 343, tabs.ActualWidth);
        True(tabs.Children.Cast<FrameworkElement>().All(tab => Math.Abs(PointIn(tab, default).Y - PointIn((FrameworkElement)tabs.Children[0], default).Y) < 0.5), "one row of tabs");
        True(tabs.ActualHeight < 30, $"the tabs are {tabs.ActualHeight} high");
        CloseWindows();

        (bar, tabs) = ResultsToolBar();
        Host(bar, 391, 200);
        Near(48, tabs.ActualWidth);
        double[] tops = tabs.Children.Cast<FrameworkElement>().Select(tab => PointIn(tab, default).Y).ToArray();
        True(tops.Distinct().Count() == tops.Length, "one tab per row when 48 pixels are left");
        True(tabs.Children.Cast<FrameworkElement>().All(tab => tab.ActualWidth <= 48.5), "tabs are cut to the width left");
    }

    private static (DockPanel Bar, WrapPanel Tabs) ResultsToolBar()
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(new Border { Width = 243, Height = 21 });
        for (int i = 0; i < 4; i++)
        {
            buttons.Children.Add(new Border { Width = 25, Height = 21 });
        }

        var tabs = new WrapPanel();
        foreach (double width in new double[] { 20.5, 48, 151, 24, 36, 64, 49, 23 })
        {
            tabs.Children.Add(new Border { Height = 21, Child = new Border { Width = width } });
        }

        var bar = new DockPanel { VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(tabs);
        return (bar, tabs);
    }

    /// <summary>
    /// Access keys are not underlined until the keyboard asks for them (Alt), as on Windows with its default setting
    /// (<see cref="SystemParameters.KeyboardCues"/> false). Underlines that an application draws itself (LINQPad's
    /// labels and tabs: runs with a local <see cref="TextDecorations.Underline"/>) are the application's.
    /// </summary>
    [Test]
    public void AccessKey_IsUnderlinedOnlyWithKeyboardCues()
    {
        True(!SystemParameters.KeyboardCues, "SystemParameters.KeyboardCues is off");

        // A window shown while the keyboard is the most recent input device starts with its cues on
        // (Window.SetShowKeyboardCueState, as on Windows): make that the mouse first.
        Host(new Border(), 100, 60).Click(10, 10);
        DoEvents();
        CloseWindows();

        var label = new Label { Content = "_Language" };
        var window = Host(label, 200, 60);
        AccessText access = FindDescendant<AccessText>(label);
        True(access is not null, "the label's content is an AccessText");
        var key = (Run)typeof(AccessText).GetField("_accessKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(access);
        Equal("L", key.Text);
        Equal(0, key.TextDecorations?.Count ?? 0);

        window.KeyDown(0xA4); // VK_LMENU
        DoEvents();
        True(key.TextDecorations is { Count: > 0 }, "underlined while Alt is down");
        window.KeyUp(0xA4);
        DoEvents();
    }

    private static T FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
