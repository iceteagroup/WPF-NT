// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Placeholder text (<see cref="TextInput.Placeholder"/>) on text boxes, password boxes, editable combo boxes and date
/// pickers in Aero2 (no theme mode), Fluent, Android and iOS: shown while empty (focused too), hidden with text and
/// during an input method's composition, the UI Automation help text, drawn by the theme's template or by
/// TextInput's adorner; inputs without one are unchanged (artifacts/snapshots/modern/Placeholder/&lt;theme&gt;.png).
/// </summary>
public sealed class PlaceholderTests : ModernTest
{
    private static readonly string[] Themes = { "None", "Light", "Dark", "Android.Light", "iOS.Light" };

    private sealed class Scene
    {
        public Window Window;
        public HeadlessWindow Headless;
        public TextBox Box;
        public TextBox Plain;
        public TextBox Labelled;
        public PasswordBox Password;
        public ComboBox Combo;
        public DatePicker Picker;
    }

    private Scene ShowScene(string themeMode)
    {
        var scene = new Scene
        {
            Box = new TextBox { Width = 260 },
            Plain = new TextBox { Width = 260 },
            Labelled = new TextBox { Width = 260 },
            Password = new PasswordBox { Width = 260 },
            Combo = new ComboBox { Width = 260, IsEditable = true, ItemsSource = new[] { "One", "Two" } },
            Picker = new DatePicker { Width = 260 },
        };
        TextInput.SetPlaceholder(scene.Box, "Find items…");
        TextInput.SetPlaceholder(scene.Labelled, "Search");
        AutomationProperties.SetHelpText(scene.Labelled, "Searches the catalog");
        TextInput.SetPlaceholder(scene.Password, "Password");
        TextInput.SetPlaceholder(scene.Combo, "Pick or type");
        TextInput.SetPlaceholder(scene.Picker, "Due date");
        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (Control c in new Control[] { scene.Box, scene.Plain, scene.Labelled, scene.Password, scene.Combo, scene.Picker })
        {
            c.Margin = new Thickness(0, 0, 0, 12);
            panel.Children.Add(c);
        }

        scene.Window = new Window { Width = 320, Height = 520, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = panel };
        if (themeMode != "None")
        {
            scene.Window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(themeMode);
        }

        scene.Window.Show();
        scene.Headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return scene;
    }

    private static int Adorners(UIElement element) => AdornerLayer.GetAdornerLayer(element)?.GetAdorners(element)?.Length ?? 0;

    private static TextBox ComboText(ComboBox combo) => (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);

    private static object DatePickerWatermark(DatePicker picker)
    {
        var box = (Control)picker.Template.FindName("PART_TextBox", picker);
        return box.Template.FindName("PART_Watermark", box) is ContentControl watermark ? watermark.Content : null;
    }

    private static bool AdornerDrawn(string theme) => theme is "None" or "Light" or "Dark";

    [Test]
    public void ShownWhileEmpty_HiddenWithText_InEveryTheme()
    {
        foreach (string theme in Themes)
        {
            Scene s = ShowScene(theme);
            try
            {
                // Empty: shown.
                True(TextInput.GetIsPlaceholderVisible(s.Box), $"{theme}: text box");
                True(TextInput.GetIsPlaceholderVisible(s.Password), $"{theme}: password box");
                True(TextInput.GetIsPlaceholderVisible(s.Combo), $"{theme}: combo box");
                True(TextInput.GetIsPlaceholderVisible(s.Picker), $"{theme}: date picker");
                True(!TextInput.GetIsPlaceholderVisible(s.Plain), $"{theme}: no placeholder");
                Equal(0, Adorners(s.Plain), $"{theme}: no adorner without a placeholder");

                // Who draws it. Fluent, Aero2: TextInput's adorner (the editable combo box's text box too), the date
                // picker's watermark. iOS: the text box's template, an adorner on the password box and the combo box's
                // text box, the watermark. Android: the label (the help text) of every field.
                if (theme == "Android.Light")
                {
                    Equal(0, Adorners(s.Box), $"{theme}: text box label");
                    Equal(0, Adorners(s.Password), $"{theme}: password box label");
                    Equal(null, TextInput.GetPlaceholder(ComboText(s.Combo)), $"{theme}: combo box label");
                    Equal("Find items…", ((TextBlock)s.Box.Template.FindName("Label", s.Box)).Text);
                    True(!Equals("Due date", DatePickerWatermark(s.Picker)), "Android: the date picker's label shows it, not the watermark too");
                }
                else
                {
                    Equal(AdornerDrawn(theme) ? 1 : 0, Adorners(s.Box), $"{theme}: text box adorner");
                    Equal(1, Adorners(s.Password), $"{theme}: password box adorner");
                    Equal("Pick or type", TextInput.GetPlaceholder(ComboText(s.Combo)), $"{theme}: combo text box");
                    Equal(1, Adorners(ComboText(s.Combo)), $"{theme}: combo text box adorner");
                    Equal("Due date", DatePickerWatermark(s.Picker), $"{theme}: date picker watermark");
                }

                if (theme == "iOS.Light")
                {
                    var placeholder = (TextBlock)s.Box.Template.FindName("Placeholder", s.Box);
                    Equal(Visibility.Visible, placeholder.Visibility);
                    Equal("Find items…", placeholder.Text);
                }

                // Focused and empty: still shown.
                s.Box.Focus();
                DoEvents();
                True(s.Box.IsKeyboardFocused && TextInput.GetIsPlaceholderVisible(s.Box), $"{theme}: focused");

                // Typed text hides it; deleting it shows it again.
                s.Headless.Type("a");
                DoEvents();
                Equal("a", s.Box.Text);
                True(!TextInput.GetIsPlaceholderVisible(s.Box), $"{theme}: typed");
                Equal(0, Adorners(s.Box), $"{theme}: adorner removed");
                s.Box.Clear();
                DoEvents();
                True(TextInput.GetIsPlaceholderVisible(s.Box), $"{theme}: cleared");

                s.Password.Password = "secret";
                s.Combo.Text = "Three";
                s.Picker.SelectedDate = new DateTime(2026, 11, 23);
                DoEvents();
                True(!TextInput.GetIsPlaceholderVisible(s.Password), $"{theme}: password");
                True(!TextInput.GetIsPlaceholderVisible(s.Combo), $"{theme}: combo text");
                True(!TextInput.GetIsPlaceholderVisible(s.Picker), $"{theme}: date");
                Equal(0, Adorners(s.Password), $"{theme}: password adorner removed");
            }
            finally
            {
                s.Window.Close();
                CloseWindows();
            }
        }
    }

    /// <summary>The placeholder is drawn where the text starts, in the input's area (pixels differ from an input without one).</summary>
    [Test]
    public void Drawn_InEveryTheme()
    {
        foreach (string theme in Themes)
        {
            Scene s = ShowScene(theme);
            try
            {
                Snapshot(s.Headless, "Placeholder", theme);
                int Ink(TextBox box)
                {
                    Point o = PointIn(box, new Point(0, 0));
                    int count = 0;
                    Color back = PixelAt(s.Headless, (int)o.X + (int)box.ActualWidth - 6, (int)(o.Y + (box.ActualHeight / 2)));
                    for (int x = (int)o.X + 4; x < (int)(o.X + (box.ActualWidth / 2)); x++)
                    {
                        for (int y = (int)o.Y + 2; y < (int)(o.Y + box.ActualHeight - 2); y++)
                        {
                            Color p = PixelAt(s.Headless, x, y);
                            count += Math.Abs(p.R - back.R) + Math.Abs(p.G - back.G) + Math.Abs(p.B - back.B) > 60 ? 1 : 0;
                        }
                    }

                    return count;
                }

                int with = Ink(s.Box), without = Ink(s.Plain);
                True(with > without + 20, $"{theme}: placeholder pixels {with} vs {without}");
            }
            finally
            {
                s.Window.Close();
                CloseWindows();
            }
        }
    }

    [Test]
    public void HelpText_IsThePlaceholder_UnlessSet()
    {
        Scene s = ShowScene("Light");
        try
        {
            Equal("Find items…", AutomationProperties.GetHelpText(s.Box));
            Equal("Searches the catalog", AutomationProperties.GetHelpText(s.Labelled));
            Equal("Password", AutomationProperties.GetHelpText(s.Password));
            Equal(string.Empty, AutomationProperties.GetHelpText(s.Plain));
            Equal("Find items…", System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(s.Box).GetHelpText());

            TextInput.SetPlaceholder(s.Box, "Filter");
            Equal("Filter", AutomationProperties.GetHelpText(s.Box));
            TextInput.SetPlaceholder(s.Box, null);
            Equal(string.Empty, AutomationProperties.GetHelpText(s.Box));
            True(!TextInput.GetIsPlaceholderVisible(s.Box), "removed");
            DoEvents();
            Equal(0, Adorners(s.Box));
        }
        finally
        {
            s.Window.Close();
            CloseWindows();
        }
    }

    /// <summary>An input method's composition is text in the box: the placeholder hides while composing.</summary>
    [Test]
    public void Composition_HidesIt()
    {
        Scene s = ShowScene("Light");
        try
        {
            s.Box.Focus();
            DoEvents();
            s.Headless.StartComposition();
            s.Headless.Compose("k");
            DoEvents();
            True(!TextInput.GetIsPlaceholderVisible(s.Box), "composing");
            Equal(0, Adorners(s.Box));
            s.Headless.CancelComposition();
            DoEvents();
            Equal(string.Empty, s.Box.Text);
            True(TextInput.GetIsPlaceholderVisible(s.Box), "cancelled");
            Equal(1, Adorners(s.Box));
        }
        finally
        {
            s.Window.Close();
            CloseWindows();
        }
    }

    /// <summary>PlaceholderForeground colors the drawn placeholder.</summary>
    [Test]
    public void PlaceholderForeground_ColorsIt()
    {
        Scene s = ShowScene("Light");
        try
        {
            TextInput.SetPlaceholderForeground(s.Box, Brushes.Red);
            DoEvents();
            Point o = PointIn(s.Box, new Point(0, 0));
            bool red = false;
            for (int x = (int)o.X + 4; x < (int)(o.X + 120) && !red; x++)
            {
                for (int y = (int)o.Y + 2; y < (int)(o.Y + s.Box.ActualHeight - 2) && !red; y++)
                {
                    Color p = PixelAt(s.Headless, x, y);
                    red = p.R > 200 && p.G < 90 && p.B < 90;
                }
            }

            True(red, "red placeholder pixels");
        }
        finally
        {
            s.Window.Close();
            CloseWindows();
        }
    }

    /// <summary>
    /// In a right-to-left window the placeholder starts at the right edge and reads like the same text of a TextBlock,
    /// not mirrored: for a text box, a password box and an editable combo box, and for every text alignment.
    /// </summary>
    [Test]
    public void RightToLeft_IsNotMirrored()
    {
        const int Width = 260, Height = 40;
        const string Text = "Fly";
        var alignments = new[] { TextAlignment.Left, TextAlignment.Center, TextAlignment.Right };

        // How dark the placeholder's pixels are, cut to its bounds.
        static int[,] Ink(HeadlessWindow window, Control control, out int left)
        {
            Point o = PointIn(control, new Point(control.FlowDirection == FlowDirection.RightToLeft ? control.ActualWidth : 0, 0));
            var points = new List<(int X, int Y, int Dark)>();
            (int first, int last) = (6, Width - 6);
            if (control is ComboBox)
            {
                // Without its button.
                (first, last) = control.FlowDirection == FlowDirection.RightToLeft ? (40, Width - 6) : (6, Width - 40);
            }

            for (int x = first; x < last; x++)
            {
                for (int y = 6; y < (int)control.ActualHeight - 6; y++)
                {
                    Color c = PixelAt(window, (int)o.X + x, (int)o.Y + y);
                    if (c.G < 160)
                    {
                        points.Add((x, y, 255 - c.G));
                    }
                }
            }

            True(points.Count > 10, "the placeholder is drawn");
            left = points.Min(p => p.X);
            int top = points.Min(p => p.Y);
            var ink = new int[points.Max(p => p.X) - left + 1, points.Max(p => p.Y) - top + 1];
            foreach ((int x, int y, int dark) in points)
            {
                ink[x - left, y - top] = dark;
            }

            return ink;
        }

        (int[,] Ink, int Left) Draw(Func<Control> create, FlowDirection direction)
        {
            Control control = create();
            control.Width = Width;
            control.Height = Height;
            control.FontSize = 20;
            control.Foreground = Brushes.Black;
            control.Background = Brushes.White;
            control.FlowDirection = direction;
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.VerticalAlignment = VerticalAlignment.Top;
            TextInput.SetPlaceholder(control, Text);
            TextInput.SetPlaceholderForeground(control, Brushes.Black);
            HeadlessWindow window = Host(new Grid { Children = { control } }, 300, 60);
            int[,] ink = Ink(window, control, out int left);
            CloseWindows();
            return (ink, left);
        }

        // The best match within a pixel of shift (the texts are at different subpixel positions).
        static long Difference(int[,] a, int[,] b, bool mirrored) => Enumerable.Range(-1, 3).Min(shift =>
        {
            long sum = 0;
            for (int x = 0; x < a.GetLength(0); x++)
            {
                for (int y = 0; y < Math.Min(a.GetLength(1), b.GetLength(1)); y++)
                {
                    int other = (mirrored ? b.GetLength(0) - 1 - x : x) + shift;
                    sum += Math.Abs(a[x, y] - (other >= 0 && other < b.GetLength(0) ? b[other, y] : 0));
                }
            }

            return sum;
        });

        void Check(string name, Func<Control> create, TextAlignment alignment = TextAlignment.Left)
        {
            (int[,] ltr, int ltrLeft) = Draw(create, FlowDirection.LeftToRight);
            (int[,] rtl, int rtlLeft) = Draw(create, FlowDirection.RightToLeft);
            long same = Difference(ltr, rtl, mirrored: false), flipped = Difference(ltr, rtl, mirrored: true);
            True(same * 2 < flipped, $"{name}: reads as in a left-to-right one (difference {same}, mirrored {flipped})");
            int ltrCenter = ltrLeft + (ltr.GetLength(0) / 2), rtlCenter = rtlLeft + (rtl.GetLength(0) / 2);
            if (alignment == TextAlignment.Left)
            {
                True(rtlCenter > ltrCenter + 60, $"{name}: starts at the right ({ltrCenter}, right to left {rtlCenter})");
            }
            else if (alignment == TextAlignment.Right)
            {
                True(rtlCenter < ltrCenter - 60, $"{name}: ends at the left ({ltrCenter}, right to left {rtlCenter})");
            }
            else
            {
                Near(ltrCenter, rtlCenter, 3);
            }
        }

        foreach (TextAlignment alignment in alignments)
        {
            Check($"TextBox {alignment}", () => new TextBox { TextAlignment = alignment }, alignment);
        }

        Check("PasswordBox", () => new PasswordBox());
        Check("ComboBox", () => new ComboBox { IsEditable = true });
    }

    /// <summary>
    /// The themes whose template shows the help text of an empty text box: a placeholder is the help text too and drawn
    /// once, focused or not; a help text alone is still shown.
    /// </summary>
    [Test]
    public void DrawnOnce_WhereTheTemplateShowsTheHelpText()
    {
        foreach (string theme in new[] { "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Neumorphic.Light" })
        {
            Scene s = ShowScene(theme);
            try
            {
                Snapshot(s.Headless, "Placeholder", theme);
                AutomationProperties.SetHelpText(s.Plain, "Only a help text");
                DoEvents();
                Visibility OfTemplate(TextBox box) => ((UIElement)box.Template.FindName("Placeholder", box)).Visibility;
                Equal(1, Adorners(s.Box), $"{theme}: drawn by TextInput");
                Equal(Visibility.Collapsed, OfTemplate(s.Box), $"{theme}: not by the template too");
                Equal(Visibility.Collapsed, OfTemplate(s.Labelled), $"{theme}: nor another help text over it");
                Equal(Visibility.Visible, OfTemplate(s.Plain), $"{theme}: a help text alone");

                s.Box.Text = "a";
                DoEvents();
                Equal(Visibility.Collapsed, OfTemplate(s.Box), $"{theme}: with text");
                TextInput.SetPlaceholder(s.Box, null);
                AutomationProperties.SetHelpText(s.Box, "Help");
                s.Box.Clear();
                DoEvents();
                Equal(Visibility.Visible, OfTemplate(s.Box), $"{theme}: the help text again without a placeholder");
            }
            finally
            {
                s.Window.Close();
                CloseWindows();
            }
        }
    }
}
