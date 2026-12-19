// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace WpfNt.Modern.Tests;

/// <summary>WPF NT content hosted in winforms-nt forms by <see cref="ElementHost"/>.</summary>
public sealed class ElementHostTests : ModernTest
{
    static ElementHostTests() => WindowsFormsHost.EnableWindowsFormsInterop();

    private const int VkTab = 0x09;

    private sealed class Fixture : IDisposable
    {
        internal WF.Form Form;
        internal ElementHost ElementHost;
        internal WF.TextBox Before;
        internal WF.TextBox After;
        internal Button WpfButton;
        internal TextBox WpfTextBox;
        internal TextBlock WpfLabel;
        internal HeadlessWindow Window;
        internal int WpfClicks;

        internal Fixture()
        {
            WpfButton = new Button { Content = "WPF button", Margin = new Thickness(4) };
            WpfButton.Click += (_, _) => WpfClicks++;
            WpfTextBox = new TextBox { Margin = new Thickness(4) };
            WpfLabel = new TextBlock { Text = "WPF content in a winforms-nt form", Margin = new Thickness(4, 0, 4, 0) };
            var panel = new StackPanel { Children = { WpfLabel, WpfButton, WpfTextBox } };
            Form = new WF.Form
            {
                Text = "ElementHost",
                StartPosition = WF.FormStartPosition.Manual,
                Location = new SD.Point(60, 60),
                ClientSize = new SD.Size(320, 220),
                BackColor = SD.Color.WhiteSmoke,
            };
            Before = new WF.TextBox { Location = new SD.Point(10, 10), Width = 140, TabIndex = 0 };
            ElementHost = new ElementHost { Location = new SD.Point(10, 44), Size = new SD.Size(240, 100), Child = panel, TabIndex = 1, BackColor = SD.Color.White };
            After = new WF.TextBox { Location = new SD.Point(10, 160), Width = 140, TabIndex = 2 };
            Form.Controls.Add(Before);
            Form.Controls.Add(ElementHost);
            Form.Controls.Add(After);
            Form.Show();
            DoEvents();
            Window = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible);
        }

        /// <summary>A point of a WPF element of the content in the client coordinates of the form's window.</summary>
        internal static Point WindowPoint(FrameworkElement element) => PointIn(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));

        public void Dispose()
        {
            Form.Dispose();
            DoEvents();
        }
    }

    [Test]
    public void Form_IsShownAsWpfWindow_WithContentOverControl()
    {
        using var f = new Fixture();
        True(f.ElementHost.Surface is not null, "the content is on the form's surface");
        True(f.WpfButton.IsVisible && f.WpfButton.ActualWidth > 0, "the WPF button is laid out");

        // The content sits where the control is (inside the form's chrome).
        SD.Point screen = f.ElementHost.PointToScreen(SD.Point.Empty);
        Point p = PointIn((FrameworkElement)f.ElementHost.Child, new Point(0, 0));
        Near(screen.X - f.Form.Left, p.X, 0.5);
        Near(screen.Y - f.Form.Top, p.Y, 0.5);
        Snapshot(f.Window, "Interop", "elementhost");
    }

    [Test]
    public void WpfButton_Click_Fires()
    {
        using var f = new Fixture();
        Point p = Fixture.WindowPoint(f.WpfButton);
        f.Window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, f.WpfClicks);
    }

    [Test]
    public void WpfTextBox_TakesTyping_AndFocusFollows()
    {
        using var f = new Fixture();
        Point p = Fixture.WindowPoint(f.WpfTextBox);
        f.Window.Click(p.X, p.Y);
        DoEvents();
        True(f.WpfTextBox.IsKeyboardFocused, "the WPF text box has the keyboard focus");
        True(f.ElementHost.Focused, "the ElementHost is the focused winforms-nt control");
        f.Window.Type("typed in WPF");
        DoEvents();
        Equal("typed in WPF", f.WpfTextBox.Text);
        Equal(string.Empty, f.Before.Text);
    }

    [Test]
    public void Tab_GoesThroughWpfContent()
    {
        using var f = new Fixture();
        f.Before.Focus();
        DoEvents();
        True(f.Before.Focused, "starts in the first winforms-nt text box");
        f.Window.Key(VkTab);
        DoEvents();
        True(f.WpfButton.IsKeyboardFocused, "Tab enters the WPF content");
        f.Window.Key(VkTab);
        DoEvents();
        True(f.WpfTextBox.IsKeyboardFocused, "Tab moves inside the WPF content");
        f.Window.Key(VkTab);
        DoEvents();
        True(f.After.Focused, "Tab leaves the WPF content to the next winforms-nt control");
    }

    [Test]
    public void Content_FollowsControl()
    {
        using var f = new Fixture();
        f.ElementHost.Location = new SD.Point(40, 50);
        f.ElementHost.Size = new SD.Size(160, 60);
        DoEvents();
        var container = f.ElementHost.HostContainer;
        Near(160, container.ActualWidth, 0.5);
        Near(60, container.ActualHeight, 0.5);
        f.ElementHost.Visible = false;
        DoEvents();
        True(!f.WpfButton.IsVisible, "hidden with the control");
        f.ElementHost.Visible = true;
        DoEvents();
        True(f.WpfButton.IsVisible, "shown again");
    }

    [Test]
    public void MappedProperties_FlowToContent()
    {
        using var f = new Fixture();
        f.ElementHost.BackColor = SD.Color.Gold;
        f.ElementHost.ForeColor = SD.Color.DarkRed;
        f.ElementHost.Font = new SD.Font("Arial", 12f, SD.FontStyle.Bold);
        f.ElementHost.Enabled = false;
        DoEvents();
        var container = f.ElementHost.HostContainer;
        Equal(Color.FromRgb(0xFF, 0xD7, 0x00), ((SolidColorBrush)container.Background).Color);
        Equal(Color.FromRgb(0x8B, 0x00, 0x00), ((SolidColorBrush)f.WpfLabel.Foreground).Color);
        Near(16, f.WpfLabel.FontSize, 0.01);
        Equal(FontWeights.Bold, f.WpfLabel.FontWeight);
        True(!f.WpfButton.IsEnabled, "disabled with the control");
    }

    [Test]
    public void WindowsFormsHost_InsideElementHost_Nests()
    {
        // WPF window > WindowsFormsHost > winforms-nt panel > ElementHost > WPF button.
        int clicks = 0;
        var button = new Button { Content = "Nested WPF" };
        button.Click += (_, _) => clicks++;
        var panel = new WF.Panel { BackColor = SD.Color.LightSteelBlue };
        panel.Controls.Add(new ElementHost { Location = new SD.Point(10, 10), Size = new SD.Size(140, 32), Child = button });
        var host = new WindowsFormsHost { Child = panel, Width = 200, Height = 60 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 260, 120, padding: new Thickness(20));
        DoEvents();
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
        Snapshot(window, "Interop", "nested");
    }
}
