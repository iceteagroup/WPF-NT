// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ThemeBuilder.Controls;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;

namespace ThemeBuilder.Pages;

/// <summary>
/// The quick page: the theme's name and base, the accent color (with the shades the base derives from it), a
/// contrast check of the text colors, the main colors, and the shapes, type and density.
/// </summary>
public sealed class QuickPage : EditorPage
{
    private static readonly string[] MainColors = { "WindowBackground", "ViewBackground", "ViewForeground", "MutedForeground", "Border", "InputBorder", "Danger", "Success", "Warning" };

    private static readonly string[] FontPresets =
    {
        "Segoe UI, Roboto, Helvetica Neue, Arial, Noto Sans, Liberation Sans",
        "Noto Sans, Segoe UI, Ubuntu, Cantarell, DejaVu Sans",
        "Inter, Segoe UI, Roboto, Arial",
        "Open Sans, Segoe UI, Arial",
        "Source Sans 3, Segoe UI, Arial",
        "DejaVu Sans, Verdana, Arial",
        "Georgia, DejaVu Serif, Times New Roman",
    };

    private readonly CommitBox _name = new();
    private readonly CommitBox _description = new();
    private readonly ComboBox _base = new();
    private readonly ColorButton _accentSwatch = new() { Width = 44, Height = 28 };
    private readonly CommitBox _accent = new() { Width = 100, FontFamily = Ui.Mono };
    private readonly Grid _contrast = new();
    private readonly Dictionary<string, (ColorButton Light, ColorButton Dark, TextBlock Name)> _colors = new();
    private readonly Slider _radius = new() { Minimum = 0, Maximum = 20, SmallChange = 1, LargeChange = 2, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly Slider _fontSize = new() { Minimum = 11, Maximum = 20, SmallChange = 0.5, LargeChange = 1, IsSnapToTickEnabled = true, TickFrequency = 0.5 };
    private readonly Slider _height = new() { Minimum = 24, Maximum = 48, SmallChange = 1, LargeChange = 2, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly TextBlock _radiusText = new() { Width = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _fontSizeText = new() { Width = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _heightText = new() { Width = 40, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _font = new() { IsEditable = true };
    private readonly ComboBox _weight = new() { Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
    private bool _updating;

    public QuickPage(BuilderModel model)
        : base(model)
    {
        (ScrollViewer page, StackPanel stack) = Ui.Page();

        stack.Children.Add(Ui.Heading("Theme", 6));
        ColorRow.AutomationName(_name, "Theme name");
        ColorRow.AutomationName(_description, "Description");
        _name.Committed += (s, text) => Model.Edit(d => d.Name = text.Trim(), this);
        _description.Committed += (s, text) => Model.Edit(d => d.Description = string.IsNullOrWhiteSpace(text) ? null : text.Trim(), this);
        stack.Children.Add(Ui.Field("Name", _name));
        stack.Children.Add(Ui.Note("The theme mode an application selects (\"" + "MyTheme\", \"MyTheme.Dark\") and the prefix of the theme's resource keys: a letter, then letters, digits or underscores."));
        stack.Children.Add(Ui.Field("Description", _description));
        foreach (string builtin in ThemeTables.BuiltinThemes)
        {
            _base.Items.Add(builtin);
        }

        _base.SelectionChanged += (s, e) =>
        {
            if (!_updating && _base.SelectedItem is string b && b != Model.Document.Extends)
            {
                Model.Edit(d => d.Extends = b, this);
            }
        };
        ColorRow.AutomationName(_base, "Based on");
        stack.Children.Add(Ui.Field("Based on", _base));

        stack.Children.Add(Ui.Heading("Accent"));
        _accentSwatch.ColorPicked += (s, color) => SetAccent(color);
        _accent.Committed += (s, text) => SetAccent(text.Trim());
        ColorRow.AutomationName(_accent, "Accent color");
        var presets = new WrapPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach ((string name, string color) in QuickEdits.AccentPresets)
        {
            var preset = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 4),
                ToolTip = $"{name} ({color})",
                Background = new SolidColorBrush(ColorMath.Parse(color)),
                Template = SwatchTemplate(),
            };
            ColorRow.AutomationName(preset, name);
            preset.Click += (s, e) => SetAccent(color);
            presets.Children.Add(preset);
        }

        stack.Children.Add(new DockPanel { Children = { Left(_accentSwatch), Left(_accent), presets } });
        stack.Children.Add(Ui.Note("Sets the accent and the colors the base theme derives from it: Bootstrap's primary with its hover, active, subtle and text shades, the links and the focus ring; Breeze's focus and hover decorations and the selection. Text on the accent turns dark on a light accent."));

        stack.Children.Add(Ui.Heading("Contrast"));
        stack.Children.Add(_contrast);
        stack.Children.Add(Ui.Note("WCAG 2 contrast ratios of the text colors on their backgrounds, in light and dark: AA needs 4.5 : 1 (3 : 1 for large text and disabled text), AAA 7 : 1. Translucent colors are measured over what is under them."));

        stack.Children.Add(Ui.Heading("Colors"));
        stack.Children.Add(Ui.Cells(new double?[] { 190, 50, 50, null }, new TextBlock { Text = "Token", FontWeight = FontWeights.SemiBold }, new TextBlock { Text = "Light", FontWeight = FontWeights.SemiBold }, new TextBlock { Text = "Dark", FontWeight = FontWeights.SemiBold }, null));
        foreach (string token in MainColors)
        {
            string t = token;
            var light = new ColorButton();
            var dark = new ColorButton();
            light.ColorPicked += (s, color) => SetToken(t, false, color);
            dark.ColorPicked += (s, color) => SetToken(t, true, color);
            var name = new TextBlock { Text = t };
            _colors[t] = (light, dark, name);
            stack.Children.Add(Ui.Cells(new double?[] { 190, 50, 50, null }, name, light, dark, null));
        }

        stack.Children.Add(Ui.Note("Every token is on the Tokens page; colors picked here are set for that variant."));

        stack.Children.Add(Ui.Heading("Shapes, type and density"));
        stack.Children.Add(Ui.Field("Corner radius", Slider(_radius, _radiusText, v => QuickEdits.SetCornerRadius(Model, v, this))));
        foreach (string preset in FontPresets)
        {
            _font.Items.Add(preset);
        }

        ColorRow.AutomationName(_font, "Font family");
        _font.SelectionChanged += (s, e) =>
        {
            if (!_updating && _font.SelectedItem is string f)
            {
                SetMetric("FontFamily", MetricValue.Of(f));
            }
        };
        _font.LostKeyboardFocus += (s, e) =>
        {
            if (!_updating && !_font.IsKeyboardFocusWithin && !string.IsNullOrWhiteSpace(_font.Text))
            {
                SetMetric("FontFamily", MetricValue.Of(_font.Text.Trim()));
            }
        };
        stack.Children.Add(Ui.Field("Font", _font));
        stack.Children.Add(Ui.Field("Font size", Slider(_fontSize, _fontSizeText, v => QuickEdits.SetFontSize(Model, v, this))));
        foreach (string w in ThemeTables.FontWeights)
        {
            _weight.Items.Add(w);
        }

        _weight.SelectionChanged += (s, e) =>
        {
            if (!_updating && _weight.SelectedItem is string w)
            {
                SetMetric("HeadingFontWeight", MetricValue.Of(w));
            }
        };
        stack.Children.Add(Ui.Field("Heading weight", _weight));
        stack.Children.Add(Ui.Field("Control height", Slider(_height, _heightText, v => QuickEdits.SetControlHeight(Model, v, this))));
        stack.Children.Add(Ui.Note("The corner radius sets the small and large radii, tab headers and the focus ring in proportion; the font size the whole type scale, and the control height the paddings, in proportion to the base theme's. Every value is on the Metrics page."));

        Content = page;
        Refresh(new ModelChangedEventArgs(null, true));
    }

    public override string Title => "Quick";

    private static UIElement Left(FrameworkElement e)
    {
        e.Margin = new Thickness(0, 0, 8, 0);
        e.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(e, Dock.Left);
        return e;
    }

    private UIElement Slider(Slider slider, TextBlock text, Action<double> set)
    {
        slider.ValueChanged += (s, e) =>
        {
            text.Text = ThemeGenerator.FormatNumber(slider.Value);
            if (!_updating)
            {
                set(slider.Value);
            }
        };
        ColorRow.AutomationName(slider, "Slider");
        var dock = new DockPanel();
        DockPanel.SetDock(text, Dock.Right);
        dock.Children.Add(text);
        dock.Children.Add(slider);
        return dock;
    }

    private static ControlTemplate SwatchTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    /// <summary>Sets the accent color (a preset, the picker or typed).</summary>
    public void SetAccent(string color)
    {
        if (ColorMath.TryParse(color, out Color c))
        {
            QuickEdits.ApplyAccent(Model, Color.FromRgb(c.R, c.G, c.B), this);
        }
        else
        {
            Refresh(new ModelChangedEventArgs(null, false));
        }
    }

    private void SetToken(string token, bool dark, string color) => Model.Edit(
        d =>
        {
            ColorValue current = d.Tokens.TryGetValue(token, out ColorValue v) ? v : Model.BaseToken(token) ?? new ColorValue(color);
            d.Tokens[token] = current.With(dark, color);
        },
        this);

    private void SetMetric(string metric, MetricValue value) => Model.Edit(d => d.Metrics[metric] = value, this, coalesce: metric);

    public override void Refresh(ModelChangedEventArgs e)
    {
        _updating = true;
        try
        {
            ThemeDocument doc = Model.Document;
            ResolvedTheme theme = Model.Theme;
            _name.Show(doc.Name);
            _description.Show(doc.Description);
            if (doc.Extends is not null && !_base.Items.Contains(doc.Extends))
            {
                _base.Items.Add(doc.Extends);
            }

            _base.SelectedItem = doc.Extends;
            string accent = theme.TokenColor("Accent", false);
            _accentSwatch.Color = accent;
            _accent.Show(accent);

            foreach ((string token, var row) in _colors)
            {
                row.Light.Color = theme.TokenColor(token, false);
                row.Dark.Color = theme.TokenColor(token, true);
                row.Name.FontWeight = doc.Tokens.ContainsKey(token) ? FontWeights.Bold : FontWeights.Normal;
            }

            ShowContrast(theme);
            double radius = theme.Metrics["CornerRadius"].Number ?? double.Parse(theme.Metrics["CornerRadius"].ToString().Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);
            _radius.Value = Math.Clamp(radius, _radius.Minimum, _radius.Maximum);
            _radiusText.Text = ThemeGenerator.FormatNumber(radius);
            double size = theme.Metrics["FontSize"].Number ?? 14;
            _fontSize.Value = Math.Clamp(size, _fontSize.Minimum, _fontSize.Maximum);
            _fontSizeText.Text = ThemeGenerator.FormatNumber(size);
            double height = theme.Metrics["ControlHeight"].Number ?? 32;
            _height.Value = Math.Clamp(height, _height.Minimum, _height.Maximum);
            _heightText.Text = ThemeGenerator.FormatNumber(height);
            if (!_font.IsKeyboardFocusWithin)
            {
                _font.Text = theme.Metrics["FontFamily"].ToString();
            }

            _weight.SelectedItem = theme.Metrics["HeadingFontWeight"].ToString();
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowContrast(ResolvedTheme theme)
    {
        _contrast.Children.Clear();
        _contrast.RowDefinitions.Clear();
        _contrast.ColumnDefinitions.Clear();
        foreach (double w in new double[] { 150, 60, 80, 150, 60, 80 })
        {
            _contrast.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        }

        int r = 0;
        void Add(UIElement e, int column)
        {
            Grid.SetRow(e, r);
            Grid.SetColumn(e, column);
            _contrast.Children.Add(e);
        }

        _contrast.RowDefinitions.Add(new RowDefinition());
        Add(new TextBlock { Text = "Light", FontWeight = FontWeights.SemiBold }, 0);
        Add(new TextBlock { Text = "Dark", FontWeight = FontWeights.SemiBold }, 3);
        r++;
        foreach ((string label, string fore, string back, double minimum) in QuickEdits.ContrastPairs)
        {
            _contrast.RowDefinitions.Add(new RowDefinition());
            foreach (bool dark in new[] { false, true })
            {
                int c = dark ? 3 : 0;
                double ratio = QuickEdits.Contrast(theme, fore, back, dark);
                string rating = QuickEdits.Rating(ratio, minimum);
                Color window = ColorMath.Parse(theme.TokenColor("WindowBackground", dark));
                Color bg = ColorMath.Over(ColorMath.Parse(theme.TokenColor(back, dark)), window);
                Color fg = ColorMath.Over(ColorMath.Parse(theme.TokenColor(fore, dark)), bg);
                Add(new Border
                {
                    Background = new SolidColorBrush(bg),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 2, 8, 2),
                    Padding = new Thickness(4, 2, 4, 2),
                    Child = new TextBlock { Text = label, Foreground = new SolidColorBrush(fg), HorizontalAlignment = HorizontalAlignment.Center },
                    ToolTip = $"{fore} on {back}",
                }, c);
                Add(new TextBlock { Text = ratio.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " : 1", VerticalAlignment = VerticalAlignment.Center }, c + 1);
                bool fail = rating == "Fail" || (rating == "AA large" && minimum > 3);
                Add(new Border
                {
                    Background = new SolidColorBrush(fail ? Color.FromRgb(0xFD, 0xE2, 0xE1) : Color.FromRgb(0xDC, 0xF5, 0xE3)),
                    CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(0, 3, 12, 3),
                    Child = new TextBlock
                    {
                        Text = rating,
                        FontWeight = FontWeights.SemiBold,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(fail ? Color.FromRgb(0xB4, 0x23, 0x18) : Color.FromRgb(0x15, 0x6B, 0x35)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                }, c + 2);
            }

            r++;
        }
    }

    /// <summary>The accent box and the corner radius slider (the self-test uses them).</summary>
    internal CommitBox AccentBox => _accent;

    internal CommitBox NameBox => _name;

    internal Slider RadiusSlider => _radius;
}
