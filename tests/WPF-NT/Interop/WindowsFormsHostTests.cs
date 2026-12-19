// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace WpfNt.Modern.Tests;

/// <summary>winforms-nt controls hosted in WPF NT windows by <see cref="WindowsFormsHost"/>.</summary>
public sealed class WindowsFormsHostTests : ModernTest
{
    static WindowsFormsHostTests() => WindowsFormsHost.EnableWindowsFormsInterop();

    private const int VkA = 0x41;
    private const int VkTab = 0x09;
    private const int VkSpace = 0x20;
    private const int VkBack = 0x08;

    [Test]
    public void Button_Click_Fires()
    {
        int clicks = 0;
        var button = new WF.Button { Text = "WinForms button" };
        button.Click += (_, _) => clicks++;
        var host = new WindowsFormsHost { Child = button, Width = 160, Height = 32 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 240, 120, padding: new Thickness(20));

        Equal(new SD.Size(160, 32), button.Size);
        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
        Snapshot(window, "Interop", "button");
    }

    [Test]
    public void Button_Draws_IntoWpfFrame()
    {
        var button = new WF.Button { Text = "OK", BackColor = SD.Color.FromArgb(0, 120, 215), ForeColor = SD.Color.White, FlatStyle = WF.FlatStyle.Flat };
        var host = new WindowsFormsHost { Child = button, Width = 100, Height = 40 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 200, 100, padding: new Thickness(20));
        Point p = PointIn(host, new Point(10, 10));
        Color c = PixelAt(window, (int)p.X, (int)p.Y);
        True(c.B > 150 && c.R < 60, $"button face drawn in the WPF frame, got {c}");
    }

    [Test]
    public void TextBox_TypedText_Arrives()
    {
        var textBox = new WF.TextBox();
        int changes = 0;
        textBox.TextChanged += (_, _) => changes++;
        var host = new WindowsFormsHost { Child = textBox, Width = 200 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 260, 100, padding: new Thickness(20));

        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        True(textBox.Focused, "the text box has the winforms-nt focus after a click");
        window.Type("Hello WPF");
        DoEvents();
        Equal("Hello WPF", textBox.Text);
        True(changes > 0, "TextChanged raised");

        window.Key(VkBack);
        window.Key(VkBack);
        window.Key(VkBack);
        DoEvents();
        Equal("Hello ", textBox.Text);
        window.Key(VkA, WpfNt.Platform.Windowing.KeyModifiers.Control);
        DoEvents();
        Equal(6, textBox.SelectionLength);
        Snapshot(window, "Interop", "textbox");
    }

    [Test]
    public void CheckBox_Toggles_ByMouseAndKeyboard()
    {
        var checkBox = new WF.CheckBox { Text = "Enabled" };
        int changed = 0;
        checkBox.CheckedChanged += (_, _) => changed++;
        var host = new WindowsFormsHost { Child = checkBox, Width = 160, Height = 28 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 240, 100, padding: new Thickness(20));

        Point p = PointIn(host, new Point(8, 14));
        window.Click(p.X, p.Y);
        DoEvents();
        True(checkBox.Checked, "checked by a click");
        window.Key(VkSpace);
        DoEvents();
        True(!checkBox.Checked, "unchecked by Space");
        Equal(2, changed);
    }

    [Test]
    public void Layout_FollowsWpf()
    {
        var panel = new WF.Panel { BackColor = SD.Color.LightSteelBlue };
        var host = new WindowsFormsHost { Child = panel, Padding = new Thickness(4) };
        var grid = new Grid { Width = 300, Height = 200 };
        grid.Children.Add(host);
        Host(grid, 340, 260, padding: new Thickness(20));
        Equal(new SD.Rectangle(4, 4, 292, 192), panel.Bounds);
        grid.Width = 250;
        DoEvents();
        Equal(new SD.Size(242, 192), panel.Size);
    }

    [Test]
    public void MappedProperties_FlowToControl()
    {
        var label = new WF.Label { Text = "Mapped", AutoSize = false };
        var host = new WindowsFormsHost
        {
            Child = label,
            Width = 200,
            Height = 40,
            Background = Brushes.Gold,
            Foreground = Brushes.DarkRed,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
        };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 260, 100, padding: new Thickness(20));
        Equal(SD.Color.FromArgb(255, 0xFF, 0xD7, 0x00).ToArgb(), label.BackColor.ToArgb());
        Equal(SD.Color.FromArgb(255, 0x8B, 0x00, 0x00).ToArgb(), label.ForeColor.ToArgb());
        Near(15, label.Font.SizeInPoints, 0.01);
        True(label.Font.Bold, "bold");

        host.IsEnabled = false;
        DoEvents();
        True(!label.Enabled, "disabled with the host");
        host.IsEnabled = true;
        host.Background = Brushes.LightGreen;
        DoEvents();
        Equal(SD.Color.FromArgb(255, 0x90, 0xEE, 0x90).ToArgb(), label.BackColor.ToArgb());
        Point p = PointIn(host, new Point(190, 5));
        Color c = PixelAt(window, (int)p.X, (int)p.Y);
        Equal(Color.FromRgb(0x90, 0xEE, 0x90), c);
    }
}
