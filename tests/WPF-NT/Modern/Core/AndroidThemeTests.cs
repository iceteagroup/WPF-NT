// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;
using Shape = System.Windows.Shapes.Shape;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The Android (Material 3) theme (PresentationFramework.Android) and the theme modes that select it: a gallery of the
/// standard controls in light and dark (artifacts/snapshots/modern/Themes/Android.{light,dark}.png), and the
/// ThemeMode plumbing ("Android", "Android.Light", "Android.Dark", "Native", back to "None").
/// </summary>
public sealed class AndroidThemeTests : ModernTest
{
    private const string AndroidThemes = "pack://application:,,,/PresentationFramework.Android;component/Themes/";
    private const string FluentThemes = "pack://application:,,,/PresentationFramework.Fluent;component/Themes/";

    private readonly List<Window> _own = new();

    /// <summary>Shows a window with the given theme mode (set before it is shown) and returns its headless window.</summary>
    private HeadlessWindow Show(Window window, string themeMode, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        window.Left = 40;
        window.Top = 40;
        window.WindowStyle = WindowStyle.None;
        if (themeMode is not null)
        {
            window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(themeMode);
        }

        _own.Add(window);
        window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return headless;
    }

    private void CloseOwn()
    {
        // An open context menu holds the mouse capture: close it first.
        foreach (ContextMenu menu in _own.Select(w => w.Tag).OfType<ContextMenu>())
        {
            menu.IsOpen = false;
        }

        System.Windows.Input.Mouse.Capture(null);
        DoEvents();
        foreach (Window w in _own)
        {
            w.Close();
        }

        _own.Clear();
        CloseWindows();
    }

    private static string ThemeSource(ResourceDictionary resources) =>
        resources.MergedDictionaries.Select(d => d.Source?.ToString()).FirstOrDefault(s => s is not null && (s.StartsWith(AndroidThemes, StringComparison.Ordinal) || s.StartsWith(FluentThemes, StringComparison.Ordinal)));

    /// <summary>Both dictionaries load and define the color roles, the styles and the modern palette.</summary>
    [Test]
    public void DictionariesLoad()
    {
        foreach (string variant in new[] { "Light", "Dark" })
        {
            ResourceDictionary dictionary;
            try
            {
                dictionary = new ResourceDictionary { Source = new Uri(AndroidThemes + "Android." + variant + ".xaml") };
                foreach (object key in dictionary.Keys.Cast<object>().ToList())
                {
                    _ = dictionary[key];
                }
            }
            catch (Exception e)
            {
                var messages = new List<string>();
                for (Exception x = e; x is not null; x = x.InnerException)
                {
                    messages.Add(x.GetType().Name + ": " + x.Message);
                }

                throw new Exception(string.Join(" --> ", messages));
            }

            True(dictionary["Material.PrimaryBrush"] is SolidColorBrush, "color roles");
            True(dictionary[typeof(Button)] is Style, "button style");
            True(dictionary["ChipLabel.Primary"] is Color, "modern palette");
            Equal(variant == "Dark", (bool)dictionary["ModernTheme.IsDark"]);
        }
    }

    /// <summary>
    /// The label of a text field (AutomationProperties.HelpText) rests inside the empty field, larger, and floats to
    /// the top once the field has text.
    /// </summary>
    [Test]
    public void TextFieldLabelFloats()
    {
        try
        {
            var box = new TextBox { Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetHelpText(box, "Name");
            var window = new Window { Content = new StackPanel { Children = { box } } };
            HeadlessWindow headless = Show(window, "Android.Light", 300, 120);

            // Rows of the field with dark ink (label or text) between x = 16 and 120.
            (int Top, int Bottom) Ink()
            {
                int top = -1, bottom = -1;
                for (int y = 0; y < 56; y++)
                {
                    for (int x = 16; x < 120; x++)
                    {
                        if (PixelAt(headless, x, y).R < 140)
                        {
                            top = top < 0 ? y : top;
                            bottom = y;
                            break;
                        }
                    }
                }

                return (top, bottom);
            }

            (int top, int bottom) = Ink();
            True(top >= 14 && bottom - top >= 11, $"resting label: rows {top}..{bottom}");
            box.Text = "Maya";
            DoEvents();
            var label = (TextBlock)box.Template.FindName("Label", box);
            Equal(Visibility.Visible, label.Visibility);
            True(label.RenderTransform is not TransformGroup, "floating label: no resting transform");
            (top, _) = Ink();
            True(top < 14, $"floating label at the top: row {top}");
        }
        finally
        {
            CloseOwn();
        }
    }

    /// <summary>An indeterminate progress bar's bar moves.</summary>
    [Test]
    public void IndeterminateProgressMoves()
    {
        try
        {
            var bar = new ProgressBar { Width = 200, IsIndeterminate = true, HorizontalAlignment = HorizontalAlignment.Left };
            var window = new Window { Content = new StackPanel { Children = { bar } } };
            HeadlessWindow headless = Show(window, "Android.Light", 300, 60);
            string Row() => new string(Enumerable.Range(0, 20).Select(i => PixelAt(headless, 5 + (i * 10), 2).G < 150 ? '#' : '.').ToArray());
            Wait(200);
            string first = Row();
            Wait(500);
            string second = Row();
            True(first.Contains('#') && second.Contains('#') && first != second, $"{first} then {second}");
        }
        finally
        {
            CloseOwn();
        }
    }

    [Test]
    public void ThemeModeNames()
    {
        var converter = new ThemeModeConverter();
        Equal("Android", ((ThemeMode)converter.ConvertFromInvariantString("android")).Value);
        Equal("Android.Dark", ((ThemeMode)converter.ConvertFromInvariantString("Android.Dark")).Value);
        Equal("iOS.Light", ((ThemeMode)converter.ConvertFromInvariantString("ios.light")).Value);
        Equal("Native", ((ThemeMode)converter.ConvertFromInvariantString("Native")).Value);
        Equal(ThemeMode.Android, new ThemeMode("Android"));
        Equal(ThemeMode.iOS, new ThemeMode("iOS"));
        Equal(ThemeMode.Native, new ThemeMode("Native"));
        Throws<ArgumentException>(() => new Window().ThemeMode = new ThemeMode("Android.Blue"));
    }

    /// <summary>A window's ThemeMode loads the Android dictionaries; None removes them.</summary>
    [Test]
    public void WindowThemeMode()
    {
        try
        {
            var window = new Window { Content = new Button { Content = "OK" } };
            Show(window, "Android.Dark", 300, 200);
            Equal(AndroidThemes + "Android.Dark.xaml", ThemeSource(window.Resources));
            True(window.TryFindResource("Material.IsDark") is true, "dark resources");
            Equal(Color.FromRgb(0x14, 0x12, 0x18), PixelAt(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel), 4, 4));

            // Switching while shown.
            window.ThemeMode = new ThemeMode("Android.Light");
            DoEvents();
            Equal(AndroidThemes + "Android.Light.xaml", ThemeSource(window.Resources));
            Equal(Color.FromRgb(0xFE, 0xF7, 0xFF), PixelAt(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel), 4, 4));

            // "Android" follows the system (light on the headless platform).
            window.ThemeMode = ThemeMode.Android;
            DoEvents();
            Equal(AndroidThemes + "Android.Light.xaml", ThemeSource(window.Resources));
            Equal(ThemeMode.Android, window.ThemeMode);

            window.ThemeMode = ThemeMode.None;
            DoEvents();
            Equal(null, ThemeSource(window.Resources));
            True(window.TryFindResource("Material.PrimaryBrush") is null, "no theme resources");
        }
        finally
        {
            CloseOwn();
        }
    }

    /// <summary>Native is Fluent outside Android and iOS (and KDE Plasma, where it is Breeze: DesktopThemeTests).</summary>
    [Test]
    public void NativeIsFluentOnDesktop()
    {
        string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
        string kdeSession = Environment.GetEnvironmentVariable("KDE_FULL_SESSION");
        Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", "GNOME");
        Environment.SetEnvironmentVariable("KDE_FULL_SESSION", null);
        try
        {
            var window = new Window { Content = new Button { Content = "OK" } };
            Show(window, "Native", 300, 200);
            string source = ThemeSource(window.Resources);
            if (OperatingSystem.IsAndroid())
            {
                True(source.StartsWith(AndroidThemes, StringComparison.Ordinal), source);
            }
            else
            {
                True(source is not null && source.StartsWith(FluentThemes, StringComparison.Ordinal), $"Fluent dictionary: {source}");
            }

            Equal(ThemeMode.Native, window.ThemeMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", desktop);
            Environment.SetEnvironmentVariable("KDE_FULL_SESSION", kdeSession);
            CloseOwn();
        }
    }

    /// <summary>The application's ThemeMode styles every window, including windows shown later; None removes it.</summary>
    [Test]
    public void ApplicationThemeMode()
    {
        Application app = Application.Current;
        try
        {
            app.ThemeMode = ThemeMode.Android;
            Equal(AndroidThemes + "Android.Light.xaml", ThemeSource(app.Resources));
            var button = new Button { Content = "OK" };
            var window = new Window { Content = new StackPanel { Children = { button } } };
            HeadlessWindow headless = Show(window, null, 300, 200);
            Equal(Color.FromRgb(0xFE, 0xF7, 0xFF), PixelAt(headless, 4, 4));
            Near(40, button.ActualHeight, 0.5);

            // Resources added by the application keep the mode (it follows the system).
            app.Resources.MergedDictionaries.Add(new ResourceDictionary());
            Equal(ThemeMode.Android, app.ThemeMode);

            app.ThemeMode = new ThemeMode("Android.Dark");
            DoEvents();
            Equal(AndroidThemes + "Android.Dark.xaml", ThemeSource(app.Resources));
            Equal(Color.FromRgb(0x14, 0x12, 0x18), PixelAt(headless, 4, 4));
            True(ModernTheme.UsesDark(button), "modern palette follows the theme");
        }
        finally
        {
            app.ThemeMode = ThemeMode.None;
            app.Resources.MergedDictionaries.Clear();
            CloseOwn();
        }

        Equal(null, ThemeSource(app.Resources));
        True(app.TryFindResource("Material.PrimaryBrush") is null, "no theme resources after None");
    }

    /// <summary>The modern controls take their colors from the theme's palette names.</summary>
    [Test]
    public void ModernPalette()
    {
        try
        {
            var chip = new ChipLabel { Text = "Active", Tone = ChipTone.Primary };
            var window = new Window { Content = new StackPanel { Children = { chip } } };
            Show(window, "Android.Dark", 300, 200);
            Equal(Color.FromRgb(0xD0, 0xBC, 0xFF), ModernTheme.Get(chip, "ChipLabel.Primary", Colors.Black, Colors.Black));
            True(ModernTheme.UsesDark(chip), "dark");
            window.ThemeMode = new ThemeMode("Android.Light");
            DoEvents();
            Equal(Color.FromRgb(0x67, 0x50, 0xA4), ModernTheme.Get(chip, "ChipLabel.Primary", Colors.Black, Colors.Black));
            True(!ModernTheme.UsesDark(chip), "light");
        }
        finally
        {
            CloseOwn();
        }
    }

    /// <summary>
    /// Material's full shape is a stadium (straight long sides, half-circle ends of radius h / 2) at any width, not the
    /// ellipse an oversized CornerRadius gives (Border scales oversized radii per side): every border layer of the
    /// button has radius h / 2, the fill reaches the top row between the ends, and the corners are circular.
    /// </summary>
    [Test]
    public void ButtonsAreStadiums()
    {
        try
        {
            Button wide = new() { Content = "Login", Width = 400, Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
            Button narrow = new() { Content = "Short", Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
            Button outlined = new() { Content = "Outlined", Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            wide.SetResourceReference(FrameworkElement.StyleProperty, "Material.FilledButton");
            narrow.SetResourceReference(FrameworkElement.StyleProperty, "Material.FilledButton");
            outlined.SetResourceReference(FrameworkElement.StyleProperty, "Material.OutlinedButton");
            var window = new Window { Content = new StackPanel { Margin = new Thickness(24), Children = { wide, narrow, outlined } } };
            HeadlessWindow headless = Show(window, "Android.Light", 500, 300);
            DoEvents();

            foreach (Button button in new[] { wide, narrow, outlined })
            {
                double h = button.ActualHeight;
                foreach (string part in new[] { "Container", "StateLayer" })
                {
                    var border = (Border)button.Template.FindName(part, button);
                    Equal(new CornerRadius(Math.Min(border.ActualWidth, border.ActualHeight) / 2), border.CornerRadius, $"{button.Content}.{part}");
                }

                Near(20, h / 2, 0.5);
            }

            Color primary = (Color)window.FindResource("Material.Primary");
            Color outline = (Color)window.FindResource("Material.Outline");
            Color surface = PixelAt(headless, 2, 2);
            foreach (Button button in new[] { wide, narrow })
            {
                Point o = PointIn(button, new Point(0, 0));
                int left = (int)Math.Round(o.X), top = (int)Math.Round(o.Y);
                int w = (int)Math.Round(button.ActualWidth), h = (int)Math.Round(button.ActualHeight), r = h / 2;

                // Straight top and bottom edges between the half circles (an ellipse dips away from them).
                foreach (int x in new[] { left + r + 1, left + (w / 2), left + w - r - 2 })
                {
                    Close(primary, PixelAt(headless, x, top), $"{button.Content}: top edge at x={x - left}");
                    Close(primary, PixelAt(headless, x, top + h - 1), $"{button.Content}: bottom edge at x={x - left}");
                }

                // Circular ends: in at 0.8 r from the end centers along the diagonals, out at 1.2 r.
                foreach ((double cx, double sx) in new[] { (left + r, -1.0), (left + w - r, 1.0) })
                {
                    foreach (double sy in new[] { -1.0, 1.0 })
                    {
                        double d = Math.Sqrt(0.5);
                        Close(primary, PixelAt(headless, (int)(cx + (sx * d * r * 0.8)), (int)(top + r + (sy * d * r * 0.8))), $"{button.Content}: inside the end ({sx}, {sy})");
                        Close(surface, PixelAt(headless, (int)(cx + (sx * d * r * 1.2)), (int)(top + r + (sy * d * r * 1.2))), $"{button.Content}: outside the end ({sx}, {sy})");
                    }
                }

                // The ends reach the side at the middle row.
                Close(primary, PixelAt(headless, left + 1, top + r), $"{button.Content}: left end");
                Close(primary, PixelAt(headless, left + w - 2, top + r), $"{button.Content}: right end");
            }

            // The outline of an outlined button is straight along the top too.
            Point p = PointIn(outlined, new Point(0, 0));
            int ol = (int)Math.Round(p.X), ot = (int)Math.Round(p.Y), ow = (int)Math.Round(outlined.ActualWidth), oh = (int)Math.Round(outlined.ActualHeight);
            foreach (int x in new[] { ol + (oh / 2) + 1, ol + (ow / 2), ol + ow - (oh / 2) - 2 })
            {
                Close(outline, PixelAt(headless, x, ot), $"outline top at x={x - ol}", 60);
            }
        }
        finally
        {
            CloseOwn();
        }
    }

    /// <summary>The keyboard focus ring of a wide button is a stadium too: straight along the top, 2 to 5 px out.</summary>
    [Test]
    public void FocusRingIsStadium()
    {
        try
        {
            Button wide = new() { Content = "Login", Width = 400, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
            Button other = new() { Content = "Other", HorizontalAlignment = HorizontalAlignment.Left };
            wide.SetResourceReference(FrameworkElement.StyleProperty, "Material.FilledButton");
            other.SetResourceReference(FrameworkElement.StyleProperty, "Material.FilledButton");
            var window = new Window { Content = new StackPanel { Margin = new Thickness(24), Children = { wide, other } } };
            HeadlessWindow headless = Show(window, "Android.Light", 500, 200);
            other.Focus();
            headless.Key(KeyInterop.VirtualKeyFromKey(Key.Tab), KeyModifiers.Shift);
            DoEvents();
            True(wide.IsKeyboardFocused, "the wide button has the keyboard focus");

            Color ring = (Color)window.FindResource("Material.Secondary");
            Point o = PointIn(wide, new Point(0, 0));
            int left = (int)Math.Round(o.X), top = (int)Math.Round(o.Y), w = (int)Math.Round(wide.ActualWidth), h = (int)Math.Round(wide.ActualHeight);
            int ringRadius = (h + 10) / 2;

            // The ring's straight top runs from its left end center (left - 5 + R) to its right one (left + w + 5 - R).
            foreach (int x in new[] { left - 5 + ringRadius + 1, left + (w / 2), left + w + 5 - ringRadius - 2 })
            {
                Close(ring, PixelAt(headless, x, top - 4), $"ring top at x={x - left}");
            }
        }
        finally
        {
            CloseOwn();
        }
    }

    /// <summary>
    /// Toggle buttons (outlined chips) in a modal dialog shown with ShowDialogAsync have one outline each on the
    /// dialog's first frame (artifacts/snapshots/modern/Themes/Android.dialog-chips.png).
    /// </summary>
    [Test]
    public void DialogChips()
    {
        try
        {
            var owner = new Window { Content = new Border() };
            Show(owner, "Android.Light", 600, 400);
            var chips = new[] { "Open", "Shipped", "Late" }.Select(t => new ToggleButton { Content = t, Margin = new Thickness(0, 0, 8, 0) }).ToArray();
            chips[1].IsChecked = true;
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24) };
            foreach (ToggleButton chip in chips)
            {
                panel.Children.Add(chip);
            }

            var dialog = new Window { Owner = owner, Width = 400, Height = 160, WindowStyle = WindowStyle.None, Content = panel };
            dialog.ThemeMode = new ThemeMode("Android.Light");
            _own.Add(dialog);
            Task<bool?> shown = dialog.ShowDialogAsync();
            DoEvents();
            HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
            Snapshot(headless, "Themes", "Android.dialog-chips");
            True(!shown.IsCompleted, "the dialog is open");

            // From 10 px above each chip to 10 px inside it (above the label), one outline band (the checked chip's fill is light).
            Color surface = PixelAt(headless, 2, 2);
            foreach (ToggleButton chip in chips)
            {
                Point c = CenterOf(chip);
                int x = (int)c.X, top = (int)Math.Round(PointIn(chip, new Point(0, 0)).Y);
                int bands = 0;
                bool inBand = false;
                for (int y = top - 10; y <= top + 10; y++)
                {
                    Color p = PixelAt(headless, x, y);
                    bool dark = Math.Max(Math.Abs(p.R - surface.R), Math.Max(Math.Abs(p.G - surface.G), Math.Abs(p.B - surface.B))) > 60;
                    bands += dark && !inBand ? 1 : 0;
                    inBand = dark;
                }

                Equal(1, bands, $"outline bands above {chip.Content}");
            }
        }
        finally
        {
            CloseOwn();
        }
    }

    private static void Close(Color expected, Color actual, string what, int tolerance = 24)
    {
        int d = Math.Max(Math.Abs(expected.R - actual.R), Math.Max(Math.Abs(expected.G - actual.G), Math.Abs(expected.B - actual.B)));
        True(d <= tolerance, $"{what}: expected {expected}, got {actual}");
    }

    [Test]
    public void Gallery()
    {
        foreach (bool dark in new[] { false, true })
        {
            try
            {
                (Window window, Action<HeadlessWindow> interact) = CreateGallery();
                HeadlessWindow headless = Show(window, dark ? "Android.Dark" : "Android.Light", 1000, 1500);
                interact(headless);
                SnapshotWithPopups(headless, "Themes", $"Android.{(dark ? "dark" : "light")}");
            }
            finally
            {
                CloseOwn();
            }
        }
    }

    /// <summary>Saves the window's frame with the open popups (separate platform windows) composed over it.</summary>
    private static string SnapshotWithPopups(HeadlessWindow window, string group, string name)
    {
        DoEvents();
        (byte[] pixels, int width, int height) = window.GetFrame() ?? throw new InvalidOperationException("no frame");
        pixels = (byte[])pixels.Clone();
        foreach (HeadlessWindow popup in Windowing.Windows.Where(w => w != window && w.IsVisible && w.Kind != PlatformWindowKind.TopLevel))
        {
            if (popup.GetFrame() is not (byte[] src, int sw, int sh))
            {
                continue;
            }

            int ox = popup.ScreenPosition.X - window.ScreenPosition.X, oy = popup.ScreenPosition.Y - window.ScreenPosition.Y;
            for (int y = 0; y < sh; y++)
            {
                for (int x = 0; x < sw; x++)
                {
                    int tx = ox + x, ty = oy + y;
                    if (tx < 0 || ty < 0 || tx >= width || ty >= height)
                    {
                        continue;
                    }

                    int si = ((y * sw) + x) * 4, di = ((ty * width) + tx) * 4;
                    int a = src[si + 3];
                    for (int c = 0; c < 4; c++)
                    {
                        pixels[di + c] = (byte)(src[si + c] + (pixels[di + c] * (255 - a) / 255));
                    }
                }
            }
        }

        string path = System.IO.Path.Combine(SnapshotDirectory, group, name + ".png");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        Png.Write(path, pixels, width, height);
        return path;
    }

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, style);
        return element;
    }

    private static TextBlock Text(string text, string style, double bottom = 0) =>
        Styled(new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, bottom) }, style);

    private static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach (UIElement child in children)
        {
            if (child is FrameworkElement fe && fe.Margin == default)
            {
                fe.Margin = new Thickness(0, 0, 8, 0);
            }

            row.Children.Add(child);
        }

        return row;
    }

    private static StackPanel Section(string title, params UIElement[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        TextBlock header = Text(title, "Material.TitleSmall", 8);
        header.SetResourceReference(TextBlock.ForegroundProperty, "Material.PrimaryBrush");
        panel.Children.Add(header);
        foreach (UIElement child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    private static TextBox Field(string label, string text, string style = null, double width = 220)
    {
        var box = new TextBox { Text = text, Width = width, Margin = new Thickness(0, 0, 12, 0) };
        if (label is not null)
        {
            AutomationProperties.SetHelpText(box, label);
        }

        if (style is not null)
        {
            box.SetResourceReference(FrameworkElement.StyleProperty, style);
        }

        return box;
    }

    private sealed class Person
    {
        public string Name { get; set; }

        public string Role { get; set; }

        public int Tasks { get; set; }
    }

    private static (Window Window, Action<HeadlessWindow> Interact) CreateGallery()
    {
        // ----- Left column: buttons, selection controls, text fields, sliders.
        var hoverButton = Styled(new Button { Content = "Filled" }, "Material.FilledButton");
        var left = new StackPanel { Width = 470, Margin = new Thickness(24, 16, 12, 16) };
        left.Children.Add(Text("Material 3", "Material.HeadlineMedium", 4));
        left.Children.Add(Styled(new TextBlock { Text = "Standard WPF controls in the Android theme of WPF NT.", Margin = new Thickness(0, 0, 0, 16), Opacity = 0.8 }, "Material.BodyMedium"));

        left.Children.Add(Section(
            "Buttons",
            Row(hoverButton, new Button { Content = "Tonal" }, Styled(new Button { Content = "Outlined" }, "Material.OutlinedButton"), Styled(new Button { Content = "Text" }, "Material.TextButton")),
            Row(Styled(new Button { Content = "Elevated" }, "Material.ElevatedButton"), new Button { Content = "Default", IsDefault = true }, new Button { Content = "Disabled", IsEnabled = false }, Styled(new Button { Content = "Disabled", IsEnabled = false }, "Material.OutlinedButton")),
            Row(
                Styled(new Button { Content = Glyph("Material.CloseGlyph") }, "Material.IconButton"),
                Styled(new Button { Content = Glyph("Material.CheckGlyph") }, "Material.FilledIconButton"),
                Styled(new Button { Content = new TextBlock { Text = "+", FontSize = 26, Margin = new Thickness(0, -4, 0, 0) } }, "Material.Fab"),
                new RepeatButton { Content = "Repeat" },
                new ToggleButton { Content = "Toggle" },
                new ToggleButton { Content = "Checked", IsChecked = true })));

        left.Children.Add(Section(
            "Selection",
            Row(new CheckBox { Content = "Unchecked" }, new CheckBox { Content = "Checked", IsChecked = true }, new CheckBox { Content = "Mixed", IsThreeState = true, IsChecked = null }, new CheckBox { Content = "Off", IsEnabled = false, IsChecked = true }),
            Row(new RadioButton { Content = "Day", GroupName = "g" }, new RadioButton { Content = "Week", GroupName = "g", IsChecked = true }, new RadioButton { Content = "Month", GroupName = "g", IsEnabled = false }),
            Row(Styled(new CheckBox { Content = "Wi-Fi", IsChecked = true }, "Material.Switch"), Styled(new ToggleButton { Content = "Bluetooth" }, "Material.Switch"), Styled(new CheckBox { IsChecked = true, IsEnabled = false }, "Material.Switch"))));

        var password = new PasswordBox { Width = 220, Password = "secret" };
        AutomationProperties.SetHelpText(password, "Password");
        var combo = new ComboBox { Width = 220, Margin = new Thickness(0, 0, 12, 0), ItemsSource = new[] { "Espresso", "Cappuccino", "Latte" }, SelectedIndex = 1 };
        AutomationProperties.SetHelpText(combo, "Coffee");
        var date = new DatePicker { Width = 220, SelectedDate = new DateTime(2026, 11, 16) };
        AutomationProperties.SetHelpText(date, "Date");
        var disabledField = Field("Disabled", "Read only", width: 220);
        disabledField.IsEnabled = false;
        left.Children.Add(Section(
            "Text fields",
            Row(Field("Name", ""), Field("Email", "maya@example.com")),
            Row(Field("City", "Lisbon", "Material.OutlinedTextBox"), password),
            Row(combo, date),
            Row(Field(null, "No label", width: 220), disabledField)));

        left.Children.Add(Section(
            "Sliders and progress",
            new Slider { Width = 440, Minimum = 0, Maximum = 100, Value = 40, HorizontalAlignment = HorizontalAlignment.Left },
            new Slider { Width = 440, Minimum = 0, Maximum = 100, Value = 70, IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left },
            new ProgressBar { Width = 440, Value = 60, Margin = new Thickness(0, 12, 0, 16), HorizontalAlignment = HorizontalAlignment.Left },
            new ProgressBar { Width = 440, Value = 25, IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Left }));

        var calendar = new Calendar { DisplayDate = new DateTime(2026, 11, 1), SelectedDate = new DateTime(2026, 11, 18), IsTodayHighlighted = false };
        left.Children.Add(Section("Calendar", calendar));

        // ----- Right column: tabs, lists, menus, tables, containers, modern controls.
        var right = new StackPanel { Width = 470, Margin = new Thickness(12, 16, 24, 16) };
        var menu = new Menu
        {
            Items =
            {
                new MenuItem { Header = "File" },
                new MenuItem { Header = "Edit" },
                new MenuItem { Header = "View" },
                new MenuItem { Header = "Help" },
            },
        };
        // The context menu opens over this space (a popup: the snapshot composes it over the window).
        var menuSpace = new Border { Height = 284, Width = 270, HorizontalAlignment = HorizontalAlignment.Left };

        var contextMenu = new ContextMenu
        {
            Width = 260,
            Items =
            {
                new MenuItem { Header = "Cut", InputGestureText = "Ctrl+X" },
                new MenuItem { Header = "Copy", InputGestureText = "Ctrl+C" },
                new MenuItem { Header = "Show grid", IsCheckable = true, IsChecked = true },
                new Separator(),
                new MenuItem { Header = "More", Items = { new MenuItem { Header = "Sub" } } },
                new MenuItem { Header = "Disabled", IsEnabled = false },
            },
        };

        var tabs = new TabControl
        {
            Height = 90,
            Items =
            {
                new TabItem { Header = "Flights", Content = Text("Tabs: the selected one has the indicator.", "Material.BodyMedium") },
                new TabItem { Header = "Trips", IsSelected = true, Content = Text("Trips content", "Material.BodyMedium") },
                new TabItem { Header = "Explore", Content = Text("Explore", "Material.BodyMedium") },
            },
        };

        var list = new ListBox { Height = 150, ItemsSource = new[] { "Inbox", "Outbox", "Favorites", "Trash" }, SelectedIndex = 1 };
        var tree = new TreeView { Height = 150 };
        var root = new TreeViewItem { Header = "Documents", IsExpanded = true };
        root.Items.Add(new TreeViewItem { Header = "Invoices", IsSelected = true });
        root.Items.Add(new TreeViewItem { Header = "Photos", Items = { new TreeViewItem { Header = "2026" } } });
        tree.Items.Add(root);
        tree.Items.Add(new TreeViewItem { Header = "Music", Items = { new TreeViewItem { Header = "Jazz" } } });
        tree.Margin = new Thickness(8, 8, 0, 0);
        var menus = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        menus.Children.Add(menuSpace);
        Grid.SetColumn(tree, 1);
        menus.Children.Add(tree);
        right.Children.Add(Section("Menus and trees", menu, menus));
        right.Children.Add(Section("Tabs", tabs));
        right.Children.Add(Section("Lists", list));

        var people = new[]
        {
            new Person { Name = "Maya Chen", Role = "Design", Tasks = 12 },
            new Person { Name = "Leo Rossi", Role = "Engineering", Tasks = 7 },
            new Person { Name = "Ana Silva", Role = "Research", Tasks = 3 },
        };
        var grid = new DataGrid { ItemsSource = people, Height = 216, AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, SelectedIndex = 1 };
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Role", Binding = new System.Windows.Data.Binding("Role"), Width = 140, SortDirection = ListSortDirection.Ascending });
        grid.Columns.Add(new DataGridTextColumn { Header = "Tasks", Binding = new System.Windows.Data.Binding("Tasks"), Width = 80 });
        right.Children.Add(Section("DataGrid", grid));

        var expander = new Expander { Header = "Expander", IsExpanded = true, Content = Text("Expanded content.", "Material.BodyMedium"), Width = 225, VerticalAlignment = VerticalAlignment.Top };
        var group = new GroupBox { Header = "Group box", Width = 225, Margin = new Thickness(12, 0, 0, 0), Content = new Label { Content = "A label in a group." } };
        var toolbar = new ToolBar
        {
            Items =
            {
                new Button { Content = "Bold" },
                new ToggleButton { Content = "Italic", IsChecked = true },
                new Separator(),
                new Button { Content = "Share" },
            },
        };
        var tray = new ToolBarTray { IsLocked = true, ToolBars = { toolbar } };
        right.Children.Add(Section("Containers", new StackPanel { Orientation = Orientation.Horizontal, Children = { expander, group } }, new FrameworkElementSpacer(12), tray));

        var segments = new SegmentedButton { HorizontalAlignment = HorizontalAlignment.Left };
        foreach (string s in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = s });
        }

        segments.SelectedIndex = 1;
        right.Children.Add(Section(
            "Modern controls",
            Row(new ChipLabel { Text = "Primary", Tone = ChipTone.Primary }, new ChipLabel { Text = "Success", Tone = ChipTone.Success, ShowDot = true }, new ChipLabel { Text = "Danger", Tone = ChipTone.Danger }, segments),
            new MeterBar { Label = "Storage", Value = 42, Maximum = 120, Width = 440, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) },
            Row(new KpiPanel { Title = "REVENUE", Value = "$1.2M", Caption = "vs. last quarter", Trend = 12.5m, Width = 220, VerticalAlignment = VerticalAlignment.Top }, new Avatar { Text = "Maya Chen", Label = "Maya Chen", SubLabel = "Design", Presence = AvatarPresence.Online, VerticalAlignment = VerticalAlignment.Center })));

        var columns = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
        var status = new StatusBar { Items = { new StatusBarItem { Content = "Ready" }, new Separator(), new StatusBarItem { Content = "Android theme" } } };
        DockPanel.SetDock(status, Dock.Bottom);
        var content = new DockPanel { LastChildFill = true, Children = { status, columns } };
        var window = new Window { Content = content, Tag = contextMenu };

        void Interact(HeadlessWindow headless)
        {
            contextMenu.PlacementTarget = menuSpace;
            contextMenu.Placement = PlacementMode.Relative;
            contextMenu.HorizontalOffset = 0;
            contextMenu.VerticalOffset = 4;
            contextMenu.IsOpen = true;
            DoEvents();
            ((MenuItem)contextMenu.Items[1]).Focus();

            // Hover the filled button (the 8 % state layer).
            Point p = CenterOf(hoverButton);
            headless.MouseMove(p.X, p.Y);
            DoEvents();
        }

        return (window, Interact);
    }

    private static Path Glyph(string key)
    {
        var path = new Path { Width = 24, Height = 24, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        path.SetResourceReference(Path.DataProperty, key);
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return path;
    }

    private sealed class FrameworkElementSpacer : FrameworkElement
    {
        public FrameworkElementSpacer(double height) => Height = height;
    }
}
