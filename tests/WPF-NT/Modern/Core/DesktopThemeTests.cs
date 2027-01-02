// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The desktop themes, Bootstrap (PresentationFramework.Bootstrap), Breeze (PresentationFramework.Breeze) and Neumorphic
/// (PresentationFramework.Neumorphic), and the theme modes that select them: galleries of the standard controls in light and dark
/// (artifacts/snapshots/modern/Themes/{Bootstrap,Breeze,Neumorphic}.{light,dark}.png), the ThemeMode plumbing, "Native" picking
/// Breeze on KDE Plasma, and Breeze taking the colors of the user's KDE color scheme (kdeglobals).
/// </summary>
public sealed class DesktopThemeTests : ModernTest
{
    private static string ThemesOf(string family) => $"pack://application:,,,/PresentationFramework.{family};component/Themes/";

    private const string FluentThemes = "pack://application:,,,/PresentationFramework.Fluent;component/Themes/";

    private readonly List<Window> _own = new();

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
        resources.MergedDictionaries.Select(d => d.Source?.ToString()).FirstOrDefault(s => s is not null && s.StartsWith("pack://application:,,,/PresentationFramework.", StringComparison.Ordinal));

    /// <summary>Runs <paramref name="body"/> with environment variables set (null: removed), then restores them.</summary>
    private static void WithEnvironment(Dictionary<string, string> variables, Action body)
    {
        var saved = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach ((string name, string value) in variables)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            body();
        }
        finally
        {
            foreach ((string name, string value) in saved)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    /// <summary>The dictionaries load, every resource in them can be created, and they define the theme's parts.</summary>
    [Test]
    public void DictionariesLoad()
    {
        foreach (string family in new[] { "Bootstrap", "Breeze", "Neumorphic" })
        {
            foreach (string variant in new[] { "Light", "Dark" })
            {
                ResourceDictionary dictionary;
                try
                {
                    dictionary = new ResourceDictionary { Source = new Uri(ThemesOf(family) + family + "." + variant + ".xaml") };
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

                    throw new Exception(family + "." + variant + ": " + string.Join(" --> ", messages));
                }

                True(dictionary[family + ".AccentBrush"] is SolidColorBrush, "tokens");
                True(dictionary[typeof(Button)] is Style, "button style");
                True(dictionary[typeof(DataGrid)] is Style, "data grid style");
                True(dictionary["ChipLabel.Primary"] is Color, "modern palette");
                Equal(variant == "Dark", (bool)dictionary["ModernTheme.IsDark"]);
            }
        }

        var breeze = new ResourceDictionary { Source = new Uri(ThemesOf("Breeze") + "Breeze.Light.xaml") };
        True(breeze["Breeze.Roles"] is string roles && roles.Contains("Breeze.ViewBackground=View.BackgroundNormal", StringComparison.Ordinal), "Breeze role map");
    }

    /// <summary>The common style keys (docs/themes/README.md, "Common styles") and the types they style.</summary>
    private static readonly (string Key, Type Target)[] CommonStyles =
    {
        ("AccentButtonStyle", typeof(Button)), ("SubtleButtonStyle", typeof(Button)), ("DangerButtonStyle", typeof(Button)),
        ("SwitchStyle", typeof(CheckBox)), ("DisplayTextBlockStyle", typeof(TextBlock)), ("TitleLargeTextBlockStyle", typeof(TextBlock)),
        ("TitleTextBlockStyle", typeof(TextBlock)), ("SubtitleTextBlockStyle", typeof(TextBlock)), ("BodyTextBlockStyle", typeof(TextBlock)),
        ("BodyStrongTextBlockStyle", typeof(TextBlock)), ("CaptionTextBlockStyle", typeof(TextBlock)),
        ("FloatingBarStyle", typeof(Border)), ("FloatingPanelStyle", typeof(Border)), ("FloatingButtonStyle", typeof(Button)),
    };

    /// <summary>
    /// Every theme mode's dictionary defines every common style key, and each style applies to its control: the same
    /// controls in every theme, only their look differs.
    /// </summary>
    [Test]
    public void EveryThemeHasTheCommonStyles()
    {
        foreach (string mode in new[] { "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark", "Bootstrap.Light", "Bootstrap.Dark", "Breeze.Light", "Breeze.Dark", "Neumorphic.Light", "Neumorphic.Dark" })
        {
            try
            {
                var panel = new StackPanel();
                var window = new Window { Content = panel };
                Show(window, mode, 400, 600);
                foreach ((string key, Type target) in CommonStyles)
                {
                    True(window.TryFindResource(key) is Style, $"{mode}: {key}");
                    var element = (FrameworkElement)Activator.CreateInstance(target);
                    if (element is ContentControl content)
                    {
                        content.Content = key;
                    }
                    else if (element is Border border)
                    {
                        border.Child = new TextBlock { Text = key };
                    }
                    else
                    {
                        ((TextBlock)element).Text = key;
                    }

                    element.SetResourceReference(FrameworkElement.StyleProperty, key);
                    panel.Children.Add(element);
                }

                DoEvents();
                foreach (FrameworkElement element in panel.Children)
                {
                    True(element.Style is not null && element.ActualHeight > 0, $"{mode}: {element.GetType().Name} styled and shown");
                }
            }
            finally
            {
                CloseOwn();
            }
        }
    }

    /// <summary>Fluent's dark dictionary gives the modern controls their dark palette, as the WPF NT themes do.</summary>
    [Test]
    public void FluentTellsModernControlsTheVariant()
    {
        try
        {
            var chip = new ChipLabel { Text = "Done", Tone = ChipTone.Success };
            var window = new Window { Content = chip };
            Show(window, "Dark", 300, 200);
            True(ModernTheme.UsesDark(chip), "Fluent dark: dark modern palette");
            window.ThemeMode = ThemeMode.Light;
            DoEvents();
            True(!ModernTheme.UsesDark(chip), "Fluent light: light modern palette");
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
        Equal("Bootstrap", ((ThemeMode)converter.ConvertFromInvariantString("bootstrap")).Value);
        Equal("Bootstrap.Dark", ((ThemeMode)converter.ConvertFromInvariantString("BOOTSTRAP.DARK")).Value);
        Equal("Breeze.Light", ((ThemeMode)converter.ConvertFromInvariantString("breeze.light")).Value);
        Equal(ThemeMode.Bootstrap, new ThemeMode("Bootstrap"));
        Equal(ThemeMode.Breeze, new ThemeMode("Breeze"));
        Equal(ThemeMode.Neumorphic, new ThemeMode("Neumorphic"));
        Throws<ArgumentException>(() => new Window().ThemeMode = new ThemeMode("Breeze.Blue"));
    }

    /// <summary>A window's ThemeMode loads each variant, switches while shown, follows the system, and None removes it.</summary>
    [Test]
    public void WindowThemeMode()
    {
        // The window backgrounds: Bootstrap's body background, Breeze's and Neumorphic's window backgrounds.
        var expected = new Dictionary<string, Color>
        {
            ["Bootstrap.Light"] = Color.FromRgb(0xFF, 0xFF, 0xFF),
            ["Bootstrap.Dark"] = Color.FromRgb(0x21, 0x25, 0x29),
            ["Breeze.Light"] = Color.FromRgb(239, 240, 241),
            ["Breeze.Dark"] = Color.FromRgb(32, 35, 38),
            ["Neumorphic.Light"] = Color.FromRgb(0xE3, 0xE6, 0xED),
            ["Neumorphic.Dark"] = Color.FromRgb(0x24, 0x27, 0x2E),
        };

        // Breeze following the system must not pick up a KDE color scheme of the machine running the tests.
        WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "GNOME", ["KDE_FULL_SESSION"] = null }, () =>
        {
            foreach (string family in new[] { "Bootstrap", "Breeze", "Neumorphic" })
            {
                try
                {
                    var window = new Window { Content = new Button { Content = "OK" } };
                    HeadlessWindow headless = Show(window, family + ".Dark", 300, 200);
                    Equal(ThemesOf(family) + family + ".Dark.xaml", ThemeSource(window.Resources));
                    Equal(expected[family + ".Dark"], PixelAt(headless, 4, 4));
                    True(ModernTheme.UsesDark((Button)window.Content), "dark modern palette");

                    window.ThemeMode = new ThemeMode(family + ".Light");
                    DoEvents();
                    Equal(ThemesOf(family) + family + ".Light.xaml", ThemeSource(window.Resources));
                    Equal(expected[family + ".Light"], PixelAt(headless, 4, 4));

                    // The family name follows the system (light on the headless platform).
                    window.ThemeMode = new ThemeMode(family);
                    DoEvents();
                    Equal(ThemesOf(family) + family + ".Light.xaml", ThemeSource(window.Resources));
                    Equal(new ThemeMode(family), window.ThemeMode);

                    window.ThemeMode = ThemeMode.None;
                    DoEvents();
                    Equal(null, ThemeSource(window.Resources));
                    True(window.TryFindResource(family + ".AccentBrush") is null, "no theme resources");
                }
                finally
                {
                    CloseOwn();
                }
            }
        });
    }

    /// <summary>
    /// The neumorphic theme's text does not rely on its shadows: every text color has a contrast of at least 4.5:1
    /// (WCAG AA) on the surfaces it is drawn on, light and dark.
    /// </summary>
    [Test]
    public void NeumorphicTextContrast()
    {
        static double Luminance(Color c)
        {
            static double Channel(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
        }

        (string Text, string[] Surfaces)[] pairs =
        {
            ("WindowForeground", new[] { "WindowBackground", "PopupBackground", "HoverBackground", "SelectionBackground" }),
            ("ControlForeground", new[] { "ControlBackground", "ControlHoverBackground", "ControlPressedBackground" }),
            ("DefaultForeground", new[] { "DefaultBackground", "DefaultHoverBackground", "DefaultPressedBackground", "InputBackground" }),
            ("InputForeground", new[] { "InputBackground" }), ("MutedForeground", new[] { "WindowBackground", "PopupBackground" }),
            ("HeaderForeground", new[] { "HeaderBackground" }), ("TabForeground", new[] { "InputBackground" }),
            ("TooltipForeground", new[] { "TooltipBackground" }), ("Link", new[] { "WindowBackground", "PopupBackground" }),
            ("OnAccent", new[] { "Accent" }), ("OnAccentSoft", new[] { "AccentSoft" }), ("OnDangerFill", new[] { "DangerFill" }),
            ("Danger", new[] { "WindowBackground", "DangerSoft" }), ("Success", new[] { "WindowBackground", "SuccessSoft" }),
            ("Warning", new[] { "WindowBackground", "WarningSoft" }), ("Info", new[] { "WindowBackground", "InfoSoft" }),
        };
        foreach (string variant in new[] { "Light", "Dark" })
        {
            var dictionary = new ResourceDictionary { Source = new Uri(ThemesOf("Neumorphic") + "Neumorphic." + variant + ".xaml") };
            foreach ((string text, string[] surfaces) in pairs)
            {
                foreach (string surface in surfaces)
                {
                    double a = Luminance((Color)dictionary["Neumorphic." + text]), b = Luminance((Color)dictionary["Neumorphic." + surface]);
                    double contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                    True(contrast >= 4.5, $"{variant}: {text} on {surface} is {contrast:0.00}:1");
                }
            }

            foreach (string marker in new[] { "Primary", "Success", "Error" })
            {
                double a = Luminance((Color)dictionary["Stepper.MarkerText"]), b = Luminance((Color)dictionary["Stepper." + marker]);
                double contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                True(contrast >= 4.5, $"{variant}: a stepper's number on {marker} is {contrast:0.00}:1");
            }
        }
    }

    /// <summary>
    /// Raised and inset parts (SoftBorder): a button has light above it and shade below, a text field shade inside its top
    /// edge and light inside the bottom one; a checked toggle button is inset, a disabled button flat.
    /// </summary>
    [Test]
    public void NeumorphicDepth()
    {
        foreach (string variant in new[] { "Light", "Dark" })
        {
            try
            {
                FrameworkElement At(FrameworkElement element, double left, double top)
                {
                    element.Width = 100;
                    element.Height = 40;
                    Canvas.SetLeft(element, left);
                    Canvas.SetTop(element, top);
                    return element;
                }

                var canvas = new Canvas();
                canvas.Children.Add(At(new Button(), 40, 40));
                canvas.Children.Add(At(new TextBox(), 200, 40));
                canvas.Children.Add(At(new ToggleButton { IsChecked = true }, 40, 140));
                canvas.Children.Add(At(new Button { IsEnabled = false }, 200, 140));
                HeadlessWindow window = Show(new Window { Content = canvas }, "Neumorphic." + variant, 360, 240);
                int Gray(int x, int y)
                {
                    Color c = PixelAt(window, x, y);
                    return c.R + c.G + c.B;
                }

                int surface = Gray(170, 110);
                True(Gray(90, 38) > surface, variant + ": light above the button");
                True(Gray(90, 82) < surface, variant + ": shade below the button");
                True(Gray(250, 43) < surface, variant + ": shade inside the top of the field");
                True(Gray(250, 77) > surface, variant + ": light inside the bottom of the field");
                True(Gray(90, 143) < surface, variant + ": the checked button is inset");
                Equal(surface, Gray(90, 183));
                Equal(surface, Gray(250, 183));
            }
            finally
            {
                CloseOwn();
            }
        }
    }

    /// <summary>Native is Breeze in a KDE Plasma session on Linux, Fluent in other desktop sessions.</summary>
    [Test]
    public void NativeIsBreezeOnKde()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
        {
            return;
        }

        string config = Path.Combine(Path.GetTempPath(), "wpfnt-kde-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(config);
        try
        {
            // No kdeglobals: the Breeze colors.
            WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "KDE", ["XDG_CONFIG_HOME"] = config }, () =>
            {
                try
                {
                    var window = new Window { Content = new Button { Content = "OK" } };
                    Show(window, "Native", 300, 200);
                    string source = ThemeSource(window.Resources);
                    True(source is not null && source.StartsWith(ThemesOf("Breeze"), StringComparison.Ordinal), $"Breeze dictionary: {source}");
                    Equal(ThemeMode.Native, window.ThemeMode);
                }
                finally
                {
                    CloseOwn();
                }
            });

            WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "ubuntu:GNOME", ["KDE_FULL_SESSION"] = null }, () =>
            {
                try
                {
                    var window = new Window { Content = new Button { Content = "OK" } };
                    Show(window, "Native", 300, 200);
                    string source = ThemeSource(window.Resources);
                    True(source is not null && source.StartsWith(FluentThemes, StringComparison.Ordinal), $"Fluent dictionary: {source}");
                }
                finally
                {
                    CloseOwn();
                }
            });
        }
        finally
        {
            Directory.Delete(config, recursive: true);
        }
    }

    /// <summary>
    /// Breeze following the system on KDE Plasma takes the user's color scheme from kdeglobals: the window and view
    /// backgrounds, the selection color, light or dark from the window background, the modern palette; a fixed variant
    /// (Breeze.Light) keeps the Breeze colors.
    /// </summary>
    [Test]
    public void BreezeUsesKdeColorScheme()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsFreeBSD())
        {
            return;
        }

        string config = Path.Combine(Path.GetTempPath(), "wpfnt-kde-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(config);
        // A dark scheme with a green accent (as Plasma writes it: r,g,b per role).
        File.WriteAllText(Path.Combine(config, "kdeglobals"), """
            [General]
            AccentColor=46,160,67
            ColorScheme=MyDark

            [Colors:View]
            BackgroundNormal=10,20,30
            BackgroundAlternate=15,25,35
            ForegroundNormal=230,230,230
            ForegroundPositive=0,200,0
            DecorationFocus=46,160,67

            [Colors:Window]
            BackgroundNormal=40,50,60
            ForegroundNormal=240,240,240

            [Colors:Selection]
            BackgroundNormal=46,160,67
            ForegroundNormal=255,255,255

            [WM]
            activeBackground=1,2,3
            """);
        try
        {
            WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "KDE", ["XDG_CONFIG_HOME"] = config }, () =>
            {
                try
                {
                    var list = new ListBox { ItemsSource = new[] { "One", "Two" }, SelectedIndex = 0, Height = 80 };
                    var chip = new ChipLabel { Text = "Done", Tone = ChipTone.Success };
                    var window = new Window { Content = new StackPanel { Margin = new Thickness(20), Children = { list, chip } } };
                    HeadlessWindow headless = Show(window, "Breeze", 300, 200);
                    Equal(ThemesOf("Breeze") + "Breeze.Dark.xaml", ThemeSource(window.Resources));
                    Equal(Color.FromRgb(40, 50, 60), PixelAt(headless, 4, 4));
                    Equal(Color.FromRgb(10, 20, 30), ((SolidColorBrush)window.FindResource("Breeze.ViewBackgroundBrush")).Color);
                    Equal(Color.FromRgb(46, 160, 67), ((SolidColorBrush)window.FindResource("Breeze.SelectionBackgroundBrush")).Color);
                    Equal(Color.FromRgb(10, 20, 30), ((SolidColorBrush)window.FindResource(SystemColors.WindowBrushKey)).Color);
                    Equal(Color.FromRgb(0, 200, 0), ModernTheme.Get(chip, "ChipLabel.Success", Colors.Black, Colors.Black));
                    True(ModernTheme.UsesDark(chip), "dark from the scheme");

                    // A role at an opacity: the border is the window foreground at 20 %.
                    Equal(Color.FromArgb(51, 240, 240, 240), (Color)window.FindResource("Breeze.Border"));

                    // Roles the scheme does not set keep the Breeze Dark colors.
                    Equal(Color.FromRgb(41, 44, 48), ((SolidColorBrush)window.FindResource("Breeze.ControlBackgroundBrush")).Color);

                    // A fixed variant ignores the scheme.
                    window.ThemeMode = new ThemeMode("Breeze.Light");
                    DoEvents();
                    Equal(Color.FromRgb(239, 240, 241), PixelAt(headless, 4, 4));
                }
                finally
                {
                    CloseOwn();
                }
            });
        }
        finally
        {
            Directory.Delete(config, recursive: true);
        }
    }

    /// <summary>The application's ThemeMode styles windows shown later; None removes it.</summary>
    [Test]
    public void ApplicationThemeMode()
    {
        Application app = Application.Current;
        try
        {
            app.ThemeMode = new ThemeMode("Bootstrap.Light");
            Equal(ThemesOf("Bootstrap") + "Bootstrap.Light.xaml", ThemeSource(app.Resources));
            var button = new Button { Content = "OK", IsDefault = true, Margin = new Thickness(20) };
            var window = new Window { Content = new StackPanel { Children = { button } } };
            HeadlessWindow headless = Show(window, null, 300, 200);
            Equal(Colors.White, PixelAt(headless, 4, 4));
            Near(38, button.ActualHeight, 0.5);
            Equal(Color.FromRgb(0x0D, 0x6E, 0xFD), ((SolidColorBrush)button.Background).Color);

            app.ThemeMode = new ThemeMode("Breeze.Dark");
            DoEvents();
            Equal(ThemesOf("Breeze") + "Breeze.Dark.xaml", ThemeSource(app.Resources));
            Equal(Color.FromRgb(32, 35, 38), PixelAt(headless, 4, 4));
        }
        finally
        {
            app.ThemeMode = ThemeMode.None;
            app.Resources.MergedDictionaries.Clear();
            CloseOwn();
        }

        Equal(null, ThemeSource(app.Resources));
    }

    /// <summary>
    /// A custom theme family (tests/WPF-NT/Modern/Themes/Contoso.theme.json: Bootstrap with a purple brand color and
    /// rounder corners, generated by eng/WPF-NT/generate-desktop-themes.py) registered with ThemeFamilies: its modes are
    /// valid, in any case, and its dictionaries load, by pack URI and as loose XAML, and switch like WPF NT's.
    /// </summary>
    [Test]
    public void CustomThemeFamily()
    {
        const string Themes = "pack://application:,,,/WpfNt.Modern.Tests;component/Themes/";

        // Names: not valid, or a theme mode or family of WPF or WPF NT.
        Throws<ArgumentException>(() => WpfNt.Theming.ThemeFamilies.Register("", "WpfNt.Modern.Tests"));
        Throws<ArgumentException>(() => WpfNt.Theming.ThemeFamilies.Register("My.Brand", "WpfNt.Modern.Tests"));
        Throws<ArgumentException>(() => WpfNt.Theming.ThemeFamilies.Register("1Brand", "WpfNt.Modern.Tests"));
        Throws<ArgumentException>(() => WpfNt.Theming.ThemeFamilies.Register("light", "WpfNt.Modern.Tests"));
        Throws<ArgumentException>(() => WpfNt.Theming.ThemeFamilies.Register("Native", "WpfNt.Modern.Tests"));
        Throws<InvalidOperationException>(() => WpfNt.Theming.ThemeFamilies.Register("bootstrap", "WpfNt.Modern.Tests"));
        Throws<ArgumentException>(() => new Window().ThemeMode = new ThemeMode("NotRegistered"));

        WpfNt.Theming.ThemeFamilies.Register("Contoso", "WpfNt.Modern.Tests");
        WpfNt.Theming.ThemeFamilies.Register("Contoso", "WpfNt.Modern.Tests");   // the same again: nothing
        Throws<InvalidOperationException>(() => WpfNt.Theming.ThemeFamilies.Register("contoso", "Other"));
        True(WpfNt.Theming.ThemeFamilies.IsRegistered("CONTOSO"), "registered, any case");
        True(WpfNt.Theming.ThemeFamilies.Names.Contains("Contoso") && WpfNt.Theming.ThemeFamilies.Names.Contains("Breeze"), "names");
        Equal("Contoso.Dark", ((ThemeMode)new ThemeModeConverter().ConvertFromInvariantString("contoso.dark")).Value);

        // Loose XAML next to the tests (file URIs), registered under another name.
        string folder = System.IO.Path.Combine(AppContext.BaseDirectory, "Themes");
        WpfNt.Theming.ThemeFamilies.Register("ContosoFile",
            new Uri(System.IO.Path.Combine(folder, "Contoso.Light.xaml")), new Uri(System.IO.Path.Combine(folder, "Contoso.Dark.xaml")));

        string Source(ResourceDictionary resources) =>
            resources.MergedDictionaries.Select(d => d.Source?.ToString()).FirstOrDefault(s => s is not null && s.Contains("/Themes/Contoso.", StringComparison.Ordinal));

        WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "GNOME", ["KDE_FULL_SESSION"] = null }, () =>
        {
            try
            {
                var button = new Button { Content = "OK", IsDefault = true, Margin = new Thickness(20) };
                var window = new Window { Content = new StackPanel { Children = { button } } };
                HeadlessWindow headless = Show(window, "Contoso.Dark", 300, 200);
                Equal(Themes + "Contoso.Dark.xaml", Source(window.Resources));
                Equal(Color.FromRgb(0x21, 0x25, 0x29), PixelAt(headless, 4, 4));                 // Bootstrap's dark body
                Equal(Color.FromRgb(0xB4, 0x8B, 0xFF), ((SolidColorBrush)button.Background).Color); // the dark brand color
                Equal(new CornerRadius(12), (CornerRadius)window.FindResource("Contoso.CornerRadius"));
                Equal(Color.FromArgb(0x40, 0xB4, 0x8B, 0xFF), (Color)window.FindResource("Contoso.FocusRing"));
                Equal(Geometry.Parse("M3,8.5 L6.5,12 L13,4").ToString(), window.FindResource("Contoso.CheckGlyph").ToString());   // the glyph override
                True(ModernTheme.UsesDark(button), "dark modern palette");
                True(window.TryFindResource("AccentButtonStyle") is Style, "common styles");

                window.ThemeMode = new ThemeMode("Contoso.Light");
                DoEvents();
                Equal(Themes + "Contoso.Light.xaml", Source(window.Resources));
                Equal(Colors.White, PixelAt(headless, 4, 4));
                Equal(Color.FromRgb(0x6B, 0x2F, 0xBA), ((SolidColorBrush)button.Background).Color);

                // The family name follows the system (light on the headless platform) and stays the window's mode.
                window.ThemeMode = new ThemeMode("Contoso");
                DoEvents();
                Equal(Themes + "Contoso.Light.xaml", Source(window.Resources));
                Equal(new ThemeMode("Contoso"), window.ThemeMode);

                window.ThemeMode = new ThemeMode("ContosoFile.Dark");
                DoEvents();
                Equal(new Uri(System.IO.Path.Combine(folder, "Contoso.Dark.xaml")).ToString(), Source(window.Resources));
                Equal(1, window.Resources.MergedDictionaries.Count);
                Equal(Color.FromRgb(0xB4, 0x8B, 0xFF), ((SolidColorBrush)button.Background).Color);

                window.ThemeMode = ThemeMode.None;
                DoEvents();
                Equal(null, Source(window.Resources));
                True(window.TryFindResource("Contoso.AccentBrush") is null, "no theme resources");
            }
            finally
            {
                CloseOwn();
            }

            // The gallery in the custom theme (artifacts/snapshots/modern/Themes/Contoso.{light,dark}.png).
            foreach (bool dark in new[] { false, true })
            {
                try
                {
                    (Window window, Action<HeadlessWindow> interact) = CreateGallery(KeysFor("Contoso"));
                    AddFrame(window, "Contoso theme - WPF NT", dark);
                    HeadlessWindow headless = Show(window, "Contoso" + (dark ? ".Dark" : ".Light"), FramedWidth, KeysFor("Contoso").Height + TitleBarHeight + 2);
                    interact(headless);
                    SnapshotWithPopups(headless, "Themes", "Contoso." + (dark ? "dark" : "light"));
                }
                finally
                {
                    CloseOwn();
                }
            }
        });
    }

    [Test]
    public void Gallery()
    {
        WithEnvironment(new() { ["XDG_CURRENT_DESKTOP"] = "GNOME", ["KDE_FULL_SESSION"] = null }, () =>
        {
            foreach (string family in new[] { "Bootstrap", "Breeze", "Neumorphic" })
            {
                foreach (bool dark in new[] { false, true })
                {
                    try
                    {
                        (Window window, Action<HeadlessWindow> interact) = CreateGallery(KeysFor(family));
                        AddFrame(window, $"{family} theme - WPF NT", dark);
                        HeadlessWindow headless = Show(window, family + (dark ? ".Dark" : ".Light"), FramedWidth, KeysFor(family).Height + TitleBarHeight + 2);
                        interact(headless);
                        SnapshotWithPopups(headless, "Themes", $"{family}.{(dark ? "dark" : "light")}");
                    }
                    finally
                    {
                        CloseOwn();
                    }
                }
            }
        });
    }

    /// <summary>Saves the window's frame with the open popups (separate platform windows) composed over it.</summary>
    private static void SnapshotWithPopups(HeadlessWindow window, string group, string name)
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

        string path = Path.Combine(SnapshotDirectory, group, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Png.Write(path, pixels, width, height);
    }

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        if (style is not null)
        {
            element.SetResourceReference(FrameworkElement.StyleProperty, style);
        }

        return element;
    }

    /// <summary>
    /// The gallery for every theme WPF NT supports besides Bootstrap, Breeze and Neumorphic (Gallery above), with the same controls:
    /// Android, iOS and Fluent in light and dark, and Aero2 (no theme mode).
    /// artifacts/snapshots/modern/Themes/Gallery.{Android,iOS,Fluent}.{light,dark}.png, Gallery.Aero2.png.
    /// </summary>
    [Test]
    public void GalleryOfOtherThemes()
    {
        var themes = new (string Theme, string Mode, string File)[]
        {
            ("Android", "Android.Light", "Gallery.Android.light"), ("Android", "Android.Dark", "Gallery.Android.dark"),
            ("iOS", "iOS.Light", "Gallery.iOS.light"), ("iOS", "iOS.Dark", "Gallery.iOS.dark"),
            ("Fluent", "Light", "Gallery.Fluent.light"), ("Fluent", "Dark", "Gallery.Fluent.dark"),
            ("Aero2", null, "Gallery.Aero2"),
        };
        foreach ((string theme, string mode, string file) in themes)
        {
            try
            {
                (Window window, Action<HeadlessWindow> interact) = CreateGallery(KeysFor(theme));
                AddFrame(window, $"{theme} theme - WPF NT", mode?.EndsWith("Dark", StringComparison.Ordinal) == true);
                HeadlessWindow headless = Show(window, mode, FramedWidth, KeysFor(theme).Height + TitleBarHeight + 2);
                interact(headless);
                SnapshotWithPopups(headless, "Themes", file);
            }
            finally
            {
                CloseOwn();
            }
        }
    }

    private const double TitleBarHeight = 32;
    private const double FramedWidth = 1002;

    /// <summary>
    /// Draws a window frame around the window's content, as the headless platform has none: a one-pixel border and a
    /// title bar with the title and minimize, maximize and close buttons, light or dark. The same for every theme, so the
    /// galleries compare the themes, not window managers.
    /// </summary>
    private static void AddFrame(Window window, string title, bool dark)
    {
        var bar = dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        var text = dark ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);
        var edge = dark ? Color.FromRgb(0x44, 0x44, 0x44) : Color.FromRgb(0xC8, 0xC8, 0xC8);
        var glyph = new SolidColorBrush(text);

        System.Windows.Shapes.Path Caption(string data) => new()
        {
            Data = Geometry.Parse(data),
            Stroke = glyph,
            StrokeThickness = 1,
            Width = 46,
            Height = TitleBarHeight,
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Caption("M 18,16.5 L 28,16.5"));
        buttons.Children.Add(Caption("M 18.5,11.5 L 27.5,11.5 L 27.5,20.5 L 18.5,20.5 Z"));
        buttons.Children.Add(Caption("M 18.5,11.5 L 27.5,20.5 M 27.5,11.5 L 18.5,20.5"));

        var icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Margin = new Thickness(12, 0, 10, 0), Background = new SolidColorBrush(Color.FromRgb(0x5B, 0x5F, 0xC7)), VerticalAlignment = VerticalAlignment.Center };
        var caption = new TextBlock { Text = title, Foreground = glyph, FontFamily = new FontFamily("Segoe UI, Noto Sans, DejaVu Sans"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var titleBar = new DockPanel { Height = TitleBarHeight, Background = new SolidColorBrush(bar), LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        titleBar.Children.Add(icon);
        titleBar.Children.Add(buttons);
        titleBar.Children.Add(caption);

        var content = (UIElement)window.Content;
        window.Content = null;
        var client = new Border { Child = content };
        // The client area keeps the theme's window background (the frame's own background would hide it).
        client.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { Source = window });
        DockPanel.SetDock(titleBar, Dock.Top);
        window.Content = new Border
        {
            BorderBrush = new SolidColorBrush(edge),
            BorderThickness = new Thickness(1),
            Child = new DockPanel { LastChildFill = true, Children = { titleBar, client } },
        };
    }

    /// <summary>The keyed styles a theme has for the gallery's title, section headings, muted text, flat button, switch.</summary>
    /// <summary>
    /// Touch themes (Android, iOS) have larger controls: <paramref name="Touch"/> gives the context menu and the tree more
    /// room and the window more height.
    /// </summary>
    private sealed record GalleryKeys(string Name, string Title, string Section, string Muted, string Flat, string Switch, bool Touch = false)
    {
        public double Height => Touch ? 1520 : 1330;
    }

    /// <summary>
    /// Every theme gets the same controls styled with the common style keys every WPF NT theme defines (docs/themes/
    /// README.md, "Common styles"); Aero2 (no theme mode) has none, so those controls keep their default look there.
    /// </summary>
    private static GalleryKeys KeysFor(string theme) => theme == "Aero2"
        ? new(theme, null, null, null, "SubtleButtonStyle", "SwitchStyle")
        : new(theme, "TitleTextBlockStyle", "BodyStrongTextBlockStyle", "CaptionTextBlockStyle", "SubtleButtonStyle", "SwitchStyle", Touch: theme is "Android" or "iOS");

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

    private static StackPanel Section(GalleryKeys keys, string title, params UIElement[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        var header = new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 8) };
        if (keys.Section is null)
        {
            header.FontWeight = FontWeights.SemiBold;
        }

        panel.Children.Add(Styled(header, keys.Section));
        foreach (UIElement child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    private static TextBox Field(string placeholder, string text, double width = 210)
    {
        var box = new TextBox { Text = text, Width = width, Margin = new Thickness(0, 0, 12, 0) };
        if (placeholder is not null)
        {
            AutomationProperties.SetHelpText(box, placeholder);
        }

        return box;
    }

    private sealed class Person
    {
        public string Name { get; set; }

        public string Role { get; set; }

        public int Tasks { get; set; }
    }

    private static (Window Window, Action<HeadlessWindow> Interact) CreateGallery(GalleryKeys keys)
    {
        string family = keys.Name;
        var hoverButton = new Button { Content = "Hovered" };
        var left = new StackPanel { Width = 460, Margin = new Thickness(24, 16, 12, 16) };
        var title = new TextBlock { Text = family };
        if (keys.Title is null)
        {
            title.FontSize = 28;
        }

        left.Children.Add(Styled(title, keys.Title));
        left.Children.Add(Styled(new TextBlock { Text = $"Standard WPF controls in the {family} theme of WPF NT.", Margin = new Thickness(0, 4, 0, 16) }, keys.Muted));

        var buttons = new List<UIElement>
        {
            Row(new Button { Content = "Default", IsDefault = true }, new Button { Content = "Button" }, hoverButton, new Button { Content = "Disabled", IsEnabled = false }),
            Row(Styled(new Button { Content = "Accent" }, "AccentButtonStyle"), Styled(new Button { Content = "Subtle" }, keys.Flat), Styled(new Button { Content = "Delete" }, "DangerButtonStyle")),
            Row(new ToggleButton { Content = "Toggle" }, new ToggleButton { Content = "Checked", IsChecked = true }, new RepeatButton { Content = "Repeat" }),
        };

        left.Children.Add(Section(keys, "Buttons", buttons.ToArray()));

        left.Children.Add(Section(
            keys,
            "Selection",
            Row(new CheckBox { Content = "Unchecked" }, new CheckBox { Content = "Checked", IsChecked = true }, new CheckBox { Content = "Mixed", IsThreeState = true, IsChecked = null }, new CheckBox { Content = "Off", IsEnabled = false, IsChecked = true }),
            Row(new RadioButton { Content = "Day", GroupName = family + "g" }, new RadioButton { Content = "Week", GroupName = family + "g", IsChecked = true }, new RadioButton { Content = "Month", GroupName = family + "g", IsEnabled = false }),
            Row(Styled(new CheckBox { Content = "Wi-Fi", IsChecked = true }, keys.Switch), Styled(new ToggleButton { Content = "Bluetooth" }, keys.Switch), Styled(new CheckBox { IsChecked = true, IsEnabled = false }, keys.Switch))));

        var combo = new ComboBox { Width = 210, Margin = new Thickness(0, 0, 12, 0), ItemsSource = new[] { "Espresso", "Cappuccino", "Latte" }, SelectedIndex = 1 };
        var editable = new ComboBox { Width = 210, IsEditable = true, ItemsSource = new[] { "Lisbon", "Porto" }, Text = "Lisbon" };
        var date = new DatePicker { Width = 210, Margin = new Thickness(0, 0, 12, 0), SelectedDate = new DateTime(2026, 11, 16) };
        var disabledField = Field(null, "Read only");
        disabledField.IsEnabled = false;
        var filled = Field(null, "Filled");
        left.Children.Add(Section(
            keys,
            "Forms",
            Row(Field("Name", ""), filled),
            Row(new PasswordBox { Width = 210, Password = "secret" }, disabledField),
            Row(combo, editable),
            Row(date)));

        left.Children.Add(Section(
            keys,
            "Range",
            new Slider { Width = 430, Minimum = 0, Maximum = 100, Value = 40, HorizontalAlignment = HorizontalAlignment.Left },
            new ProgressBar { Width = 430, Value = 60, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }));

        left.Children.Add(Section(keys, "Calendar", new Calendar { DisplayDate = new DateTime(2026, 11, 1), SelectedDate = new DateTime(2026, 11, 18), IsTodayHighlighted = false }));

        var right = new StackPanel { Width = 470, Margin = new Thickness(12, 16, 24, 16) };
        var menu = new Menu { Items = { new MenuItem { Header = "File" }, new MenuItem { Header = "Edit" }, new MenuItem { Header = "View" }, new MenuItem { Header = "Help" } } };
        var menuSpace = new Border { Height = keys.Touch ? 300 : 200, Width = 250, HorizontalAlignment = HorizontalAlignment.Left };
        var contextMenu = new ContextMenu
        {
            Width = 240,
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
        var tree = new TreeView { Height = keys.Touch ? 260 : 150, Margin = new Thickness(8, 8, 0, 0) };
        var root = new TreeViewItem { Header = "Documents", IsExpanded = true };
        root.Items.Add(new TreeViewItem { Header = "Invoices", IsSelected = true });
        root.Items.Add(new TreeViewItem { Header = "Photos", Items = { new TreeViewItem { Header = "2026" } } });
        tree.Items.Add(root);
        tree.Items.Add(new TreeViewItem { Header = "Music", Items = { new TreeViewItem { Header = "Jazz" } } });
        var menus = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        menus.Children.Add(menuSpace);
        Grid.SetColumn(tree, 1);
        menus.Children.Add(tree);
        right.Children.Add(Section(keys, "Menus and trees", menu, menus));

        right.Children.Add(Section(keys, "Tabs", new TabControl
        {
            Height = 90,
            Items =
            {
                new TabItem { Header = "Home", Content = new TextBlock { Text = "The selected tab opens into the content." } },
                new TabItem { Header = "Profile", IsSelected = true, Content = new TextBlock { Text = "Profile content" } },
                new TabItem { Header = "Disabled", IsEnabled = false },
            },
        }));

        right.Children.Add(Section(keys, "Lists", new ListBox { Height = 120, ItemsSource = new[] { "Inbox", "Outbox", "Favorites", "Trash" }, SelectedIndex = 1 }));

        var people = new[]
        {
            new Person { Name = "Maya Chen", Role = "Design", Tasks = 12 },
            new Person { Name = "Leo Rossi", Role = "Engineering", Tasks = 7 },
            new Person { Name = "Ana Silva", Role = "Research", Tasks = 3 },
        };
        var grid = new DataGrid { ItemsSource = people, Height = keys.Touch ? 200 : 152, AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false };
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Role", Binding = new System.Windows.Data.Binding("Role"), Width = 140, SortDirection = ListSortDirection.Ascending });
        grid.Columns.Add(new DataGridTextColumn { Header = "Tasks", Binding = new System.Windows.Data.Binding("Tasks"), Width = 80 });
        // After the columns: a row selected earlier has no selected cells (themes that highlight cells show nothing).
        grid.SelectedIndex = 1;
        right.Children.Add(Section(keys, "DataGrid", grid));

        var expander = new Expander { Header = "Expander", IsExpanded = true, Content = new TextBlock { Text = "Expanded content." }, Width = 225, VerticalAlignment = VerticalAlignment.Top };
        var group = new GroupBox { Header = "Group box", Width = 225, Margin = new Thickness(12, 0, 0, 0), Content = new Label { Content = "A label in a group." } };
        var toolbar = new ToolBar { Items = { new Button { Content = "Bold" }, new ToggleButton { Content = "Italic", IsChecked = true }, new Separator(), new Button { Content = "Share" } } };
        right.Children.Add(Section(keys, "Containers", new StackPanel { Orientation = Orientation.Horizontal, Children = { expander, group } }, new ToolBarTray { IsLocked = true, Margin = new Thickness(0, 12, 0, 0), ToolBars = { toolbar } }));

        // Modern controls (WpfNt.Modern) in the theme's palette.
        var segments = new SegmentedButton { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0) };
        foreach (string text in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = text });
        }

        segments.SelectedIndex = 1;
        var stepper = new Stepper { Width = 450, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        stepper.Steps.Add(new Step { Text = "Cart", Description = "3 items" });
        stepper.Steps.Add(new Step { Text = "Shipping", Description = "Address" });
        stepper.Steps.Add(new Step { Text = "Payment" });
        stepper.ActiveIndex = 1;
        var kpi = new KpiPanel
        {
            Title = "REVENUE", Value = "$284k", Caption = "Year to date", Trend = 12.8m, Visual = KpiVisual.Sparkline,
            SparklineValues = [12, 15, 13, 18, 17, 22, 21, 26], Width = 200, Height = 130, VerticalAlignment = VerticalAlignment.Top,
        };
        var gauge = new RadialGauge { Value = 72, Label = "Capacity", Tone = MeterTone.Success, Thickness = 9, Width = 104, Height = 104, VerticalAlignment = VerticalAlignment.Top };
        var team = new AvatarGroup { AvatarSize = 32, Overlap = 8, MaxVisible = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        foreach ((string name, AvatarPresence presence) in new[] { ("Maya Chen", AvatarPresence.Online), ("Leo Rossi", AvatarPresence.Away), ("Ana Silva", AvatarPresence.Busy), ("Ken Ito", AvatarPresence.Offline), ("Eva Berg", AvatarPresence.Online) })
        {
            team.Items.Add(new AvatarItem { Text = name, Presence = presence });
        }

        var trend = new Sparkline { Values = [4, 7, 5, 9, 8, 12, 10, 14], Smooth = true, Width = 100, Height = 36, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        var side = new StackPanel { Children = { team, trend } };
        right.Children.Add(Section(
            keys,
            "Modern controls",
            Row(new ChipLabel { Text = "Primary", Tone = ChipTone.Primary }, new ChipLabel { Text = "Success", Tone = ChipTone.Success, ShowDot = true }, new ChipLabel { Text = "Danger", Tone = ChipTone.Danger }, segments),
            stepper,
            Row(kpi, gauge, side),
            new MeterBar { Label = "Storage", Value = 42, Maximum = 120, Width = 450, HorizontalAlignment = HorizontalAlignment.Left }));

        var columns = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
        var status = new StatusBar { Items = { new StatusBarItem { Content = "Ready" }, new Separator(), new StatusBarItem { Content = family + " theme" } } };
        DockPanel.SetDock(status, Dock.Bottom);
        var window = new Window { Content = new DockPanel { LastChildFill = true, Children = { status, columns } }, Tag = contextMenu };

        void Interact(HeadlessWindow headless)
        {
            contextMenu.PlacementTarget = menuSpace;
            contextMenu.Placement = PlacementMode.Relative;
            contextMenu.VerticalOffset = 4;
            contextMenu.IsOpen = true;
            DoEvents();
            ((MenuItem)contextMenu.Items[1]).Focus();

            // Let the menu's fade-in animation finish.
            var fade = System.Diagnostics.Stopwatch.StartNew();
            while (fade.ElapsedMilliseconds < 600)
            {
                DoEvents();
                Thread.Sleep(30);
            }

            Point p = CenterOf(hoverButton);
            headless.MouseMove(p.X, p.Y);
            DoEvents();
        }

        return (window, Interact);
    }
}
