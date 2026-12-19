// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Theming;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The application's accent color (<see cref="Accent.Color"/>): the system accent colors, and the Fluent theme's
/// static references to them (a list box's selection, a checked check box, a slider's thumb), follow it live; null
/// returns to the system's accent.
/// </summary>
public sealed class AccentTests : ModernTest
{
    private sealed class Scene
    {
        public Window Window;
        public ListBoxItem Selected;
        public CheckBox Check;
        public Slider Slider;
    }

    private Scene ShowScene()
    {
        var list = new ListBox { Width = 200 };
        list.Items.Add(new ListBoxItem { Content = "One" });
        list.Items.Add(new ListBoxItem { Content = "Two" });
        list.SelectedIndex = 1;
        var scene = new Scene
        {
            Selected = (ListBoxItem)list.Items[1],
            Check = new CheckBox { Content = "Checked", IsChecked = true },
            Slider = new Slider { Width = 200, Value = 5, Maximum = 10 },
        };
        scene.Window = new Window
        {
            Width = 400, Height = 300, Left = 40, Top = 40, WindowStyle = WindowStyle.None, ThemeMode = ThemeMode.Light,
            Content = new StackPanel { Margin = new Thickness(16), Children = { list, scene.Check, scene.Slider } },
        };
        scene.Window.Show();
        DoEvents();
        return scene;
    }

    private static Color Fill(Control control, string part)
    {
        var element = (FrameworkElement)control.Template.FindName(part, control);
        Brush brush = element switch
        {
            Border b => b.Background,
            Control c => c.Background,
            System.Windows.Shapes.Shape s => s.Fill,
            _ => null,
        };
        return ((SolidColorBrush)brush).Color;
    }

    private static Color ThumbFill(Slider slider)
    {
        var thumb = (Thumb)slider.Template.FindName("Thumb", slider);
        return Fill(thumb, "SliderInnerThumb");
    }

    private static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);

    [Test]
    public void NeverSet_IsTheSystemAccent()
    {
        Equal<Color?>(null, Accent.Color);
        Color system = SystemColors.AccentColor;
        Scene scene = ShowScene();
        try
        {
            Equal(system, Opaque(Fill(scene.Selected, "Border")));
            Equal(SystemColors.AccentColorDark1, Opaque(Fill(scene.Check, "ControlBorderIconPresenter")));
        }
        finally
        {
            scene.Window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void SetAndReset_UpdatesTheFluentTheme()
    {
        Color system = SystemColors.AccentColor, systemDark1 = SystemColors.AccentColorDark1;
        Scene scene = ShowScene();
        int changed = 0;
        EventHandler onChanged = (_, _) => changed++;
        Accent.Changed += onChanged;
        try
        {
            Accent.Color = Colors.Red;
            DoEvents();
            Equal(1, changed);
            Equal(Colors.Red, SystemColors.AccentColor);
            Equal(Colors.Red, ((SolidColorBrush)SystemColors.AccentColorBrush).Color);
            Color dark1 = SystemColors.AccentColorDark1, light2 = SystemColors.AccentColorLight2;
            True(dark1.R > dark1.G && dark1.G == dark1.B && dark1.R < 0xFF, $"a darker red: {dark1}");
            True(light2.R == 0xFF && light2.G > 0 && light2.G == light2.B, $"a lighter red: {light2}");

            Equal(Colors.Red, Opaque(Fill(scene.Selected, "Border")));
            Equal(dark1, Opaque(Fill(scene.Check, "ControlBorderIconPresenter")));
            Equal(dark1, Opaque(ThumbFill(scene.Slider)));

            // A window shown after the change.
            Scene later = ShowScene();
            Equal(Colors.Red, Opaque(Fill(later.Selected, "Border")));
            later.Window.Close();

            Accent.Color = null;
            DoEvents();
            Equal(2, changed);
            Equal(system, SystemColors.AccentColor);
            Equal(system, Opaque(Fill(scene.Selected, "Border")));
            Equal(systemDark1, Opaque(Fill(scene.Check, "ControlBorderIconPresenter")));
            Equal(systemDark1, Opaque(ThumbFill(scene.Slider)));

            // Setting the same value again is no change.
            Accent.Color = null;
            Equal(2, changed);
        }
        finally
        {
            Accent.Changed -= onChanged;
            Accent.Color = null;
            scene.Window.Close();
            CloseWindows();
        }
    }

    /// <summary>The application's ThemeMode (not only a window's): its dictionary is reloaded with the new accent.</summary>
    [Test]
    public void ApplicationThemeMode_FollowsTheAccent()
    {
        Application app = Application.Current;
        ThemeMode before = app.ThemeMode;
        var list = new ListBox { Width = 200 };
        list.Items.Add(new ListBoxItem { Content = "One" });
        list.SelectedIndex = 0;
        var window = new Window { Width = 300, Height = 200, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = list };
        try
        {
            app.ThemeMode = ThemeMode.Light;
            window.Show();
            DoEvents();
            Accent.Color = Color.FromRgb(0x10, 0x80, 0x40);
            DoEvents();
            Equal(Color.FromRgb(0x10, 0x80, 0x40), Opaque(Fill((ListBoxItem)list.Items[0], "Border")));
        }
        finally
        {
            Accent.Color = null;
            window.Close();
            app.ThemeMode = before;
            DoEvents();
            CloseWindows();
        }
    }
}
