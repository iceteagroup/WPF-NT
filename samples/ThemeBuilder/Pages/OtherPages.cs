// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;
using ThemeBuilder.Controls;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;

namespace ThemeBuilder.Pages;

/// <summary>The metrics: fonts, the type scale, corner radii, the focus ring, sizes and paddings.</summary>
public sealed class MetricsPage : EditorPage
{
    private static readonly double?[] Widths = { 190, null, 150, 66 };
    private readonly Dictionary<string, (TextBlock Name, CommitBox Box, ComboBox Weight, TextBlock Base, Button Reset)> _rows = new();

    public MetricsPage(BuilderModel model)
        : base(model)
    {
        (ScrollViewer page, StackPanel stack) = Ui.Page();
        stack.Children.Add(Ui.Note("Sizes are in pixels (device-independent). A thickness or corner radius is one, two or four numbers (\"8\", \"12,6\", \"12,12,0,0\"); a font family a list of fonts, the first one installed is used."));
        foreach ((string title, (string Name, string Type)[] entries) in ThemeTables.MetricSections)
        {
            var heading = Ui.Heading(title.Split(':')[0], 12);
            heading.FontSize = 14;
            stack.Children.Add(heading);
            string note = title.Substring(title.IndexOf(':') + 1).Trim();
            stack.Children.Add(Ui.Note(char.ToUpperInvariant(note[0]) + note.Substring(1)));
            foreach ((string name, string type) in entries)
            {
                string metric = name;
                var label = new TextBlock { Text = name, ToolTip = type.Replace("sys:", "") };
                var box = new CommitBox();
                ColorRow.AutomationName(box, name);
                ComboBox weight = null;
                UIElement editor = box;
                if (type == "FontWeight")
                {
                    weight = new ComboBox { ItemsSource = ThemeTables.FontWeights };
                    weight.SelectionChanged += (s, e) =>
                    {
                        if (weight.IsKeyboardFocusWithin || weight.IsDropDownOpen || weight.Tag is "user")
                        {
                            Model.Edit(d => d.Metrics[metric] = MetricValue.Of((string)weight.SelectedItem), this);
                        }
                    };
                    weight.DropDownOpened += (s, e) => weight.Tag = "user";
                    weight.DropDownClosed += (s, e) => weight.Tag = null;
                    editor = weight;
                }

                box.Committed += (s, text) => Model.Edit(d =>
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        d.Metrics.Remove(metric);
                    }
                    else
                    {
                        d.Metrics[metric] = type == "FontFamily" ? MetricValue.Of(text.Trim()) : MetricValue.Parse(text);
                    }
                }, this);
                var dim = Ui.Dim();
                var reset = Ui.SmallButton("Reset", "Remove the override: the base theme's value");
                reset.Click += (s, e) => Model.Edit(d => d.Metrics.Remove(metric), this);
                _rows[metric] = (label, box, weight, dim, reset);
                stack.Children.Add(Ui.Cells(Widths, label, editor, dim, reset));
            }
        }

        Content = page;
        Refresh(new ModelChangedEventArgs(null, true));
    }

    public override string Title => "Metrics";

    public override void Refresh(ModelChangedEventArgs e)
    {
        foreach ((string metric, var row) in _rows)
        {
            bool own = Model.Document.Metrics.TryGetValue(metric, out MetricValue value);
            value ??= Model.BaseMetric(metric);
            row.Name.FontWeight = own ? FontWeights.Bold : FontWeights.Normal;
            row.Box.Show(value?.ToString());
            if (row.Weight is not null && !Equals(row.Weight.SelectedItem, value?.Text))
            {
                row.Weight.SelectedItem = value?.Text;
            }

            row.Base.Text = Model.BaseMetric(metric)?.ToString() ?? "";
            row.Reset.IsEnabled = own;
        }
    }

    internal CommitBox Box(string metric) => _rows[metric].Box;
}

/// <summary>The glyphs of the controls: path data on a 16 x 16 grid, drawn as the controls draw them.</summary>
public sealed class GlyphsPage : EditorPage
{
    private readonly Dictionary<string, (TextBlock Name, Path Base, Path Current, CommitBox Box, Button Reset)> _rows = new();

    public GlyphsPage(BuilderModel model)
        : base(model)
    {
        (ScrollViewer page, StackPanel stack) = Ui.Page();
        stack.Children.Add(Ui.Note("Stroked paths on a 16 x 16 grid (check boxes, combo boxes, expanders, menus, tabs, the calendar...). Path data as in XAML or SVG: \"M3,8 L7,12 L13,4\"."));
        stack.Children.Add(Ui.Cells(new double?[] { 130, 44, 44, null, 66 },
            new TextBlock { Text = "Glyph", FontWeight = FontWeights.SemiBold }, new TextBlock { Text = "Base", FontWeight = FontWeights.SemiBold },
            new TextBlock { Text = "Now", FontWeight = FontWeights.SemiBold }, new TextBlock { Text = "Path data", FontWeight = FontWeights.SemiBold }, null));
        foreach ((string name, _) in ThemeTables.Glyphs)
        {
            string glyph = name;
            var label = new TextBlock { Text = name };
            Path basePath = GlyphPath(), current = GlyphPath();
            var box = new CommitBox { FontFamily = Ui.Mono };
            ColorRow.AutomationName(box, name + " glyph");
            box.Committed += (s, text) => Model.Edit(d =>
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    d.Glyphs.Remove(glyph);
                }
                else
                {
                    d.Glyphs[glyph] = text.Trim();
                }
            }, this);
            var reset = Ui.SmallButton("Reset", "The base theme's glyph");
            reset.Click += (s, e) => Model.Edit(d => d.Glyphs.Remove(glyph), this);
            _rows[glyph] = (label, basePath, current, box, reset);
            stack.Children.Add(Ui.Cells(new double?[] { 130, 44, 44, null, 66 }, label, Framed(basePath), Framed(current), box, reset));
        }

        Content = page;
        Refresh(new ModelChangedEventArgs(null, true));
    }

    public override string Title => "Glyphs";

    private static Path GlyphPath() => new()
    {
        Width = 16,
        Height = 16,
        Stretch = Stretch.None,
        StrokeThickness = 1.5,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        Stroke = SystemColors.ControlTextBrush,
        LayoutTransform = new ScaleTransform(2, 2),
    };

    private static UIElement Framed(Path path) => new Border
    {
        Width = 38,
        Height = 38,
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)),
        Child = path,
    };

    public override void Refresh(ModelChangedEventArgs e)
    {
        foreach ((string glyph, var row) in _rows)
        {
            bool own = Model.Document.Glyphs.TryGetValue(glyph, out string data);
            string baseData = Model.BaseGlyph(glyph);
            row.Name.FontWeight = own ? FontWeights.Bold : FontWeights.Normal;
            row.Box.Show(data ?? baseData);
            row.Base.Data = TryGeometry(baseData);
            row.Current.Data = TryGeometry(data ?? baseData);
            row.Reset.IsEnabled = own;
        }
    }

    private static Geometry TryGeometry(string data)
    {
        try
        {
            return data is null ? null : Geometry.Parse(data);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>The definition as JSON: edited and applied as a whole.</summary>
public sealed class JsonPage : EditorPage
{
    private readonly TextBox _text;
    private readonly TextBlock _message;
    private string _shown;

    public JsonPage(BuilderModel model)
        : base(model)
    {
        _text = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = false,
            FontFamily = Ui.Mono,
            FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(16, 8, 16, 8),
        };
        ColorRow.AutomationName(_text, "Definition JSON");
        var apply = new Button { Content = "Apply", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
        var revert = new Button { Content = "Revert", Padding = new Thickness(12, 2, 12, 2) };
        apply.Click += (s, e) => Apply();
        revert.Click += (s, e) => Show(force: true);
        _message = Ui.Note("The definition this theme is saved as. Edit it and apply.");
        var bar = new DockPanel { Margin = new Thickness(16, 8, 16, 0), Children = { Dock(apply), Dock(revert), _message } };
        System.Windows.Controls.DockPanel.SetDock(bar, System.Windows.Controls.Dock.Top);
        Content = new DockPanel { Children = { bar, _text } };
        Show(force: true);
    }

    private static UIElement Dock(UIElement e)
    {
        System.Windows.Controls.DockPanel.SetDock(e, System.Windows.Controls.Dock.Right);
        return e;
    }

    public override string Title => "JSON";

    /// <summary>Applies the text (an undoable step), or reports why it cannot be read.</summary>
    public bool Apply()
    {
        try
        {
            Model.Replace(_text.Text);
            _message.Text = "Applied.";
            Show(force: true);
            return true;
        }
        catch (ThemeDefinitionException e)
        {
            _message.Text = e.Detail;
            return false;
        }
    }

    public string Text
    {
        get => _text.Text;
        set => _text.Text = value;
    }

    public override void Refresh(ModelChangedEventArgs e) => Show(force: e.NewDocument);

    private void Show(bool force)
    {
        string json = Model.Document.ToJson();
        // Text being edited (it differs from what was shown) stays, unless the definition is replaced.
        if (force || _text.Text == _shown)
        {
            _text.Text = json;
        }

        _shown = json;
    }
}
