// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ThemeBuilder.Model;

namespace ThemeBuilder.Controls;

/// <summary>A color swatch that opens a color picker; <see cref="ColorPicked"/> reports the color chosen.</summary>
public sealed class ColorButton : Button
{
    private readonly Border _swatch;
    private Popup _popup;

    public ColorButton()
    {
        Width = 34;
        Height = 24;
        MinWidth = 0;
        MinHeight = 0;
        Padding = new Thickness(3);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _swatch = new Border { BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x60, 0, 0, 0)), CornerRadius = new CornerRadius(2) };
        Content = new Grid { Children = { Checkers(), _swatch } };
        ToolTip = "Pick a color";
        Click += (s, e) => OpenPicker();
    }

    /// <summary>The color shown ("#RRGGBB" or "#AARRGGBB"); null shows none.</summary>
    public string Color
    {
        get => _color;
        set
        {
            _color = value;
            _swatch.Background = value is not null && ColorMath.TryParse(value, out Color c) ? new SolidColorBrush(c) : Brushes.Transparent;
        }
    }

    private string _color;

    /// <summary>Raised with the color chosen in the picker ("#RRGGBB" or "#AARRGGBB").</summary>
    public event EventHandler<string> ColorPicked;

    internal static Rectangle Checkers()
    {
        var brush = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute,
            Drawing = new GeometryDrawing(Brushes.LightGray, null, Geometry.Parse("M0,0 H4 V4 H0Z M4,4 H8 V8 H4Z")),
        };
        return new Rectangle { Fill = brush, Margin = new Thickness(1) };
    }

    /// <summary>Closes the picker (without a color).</summary>
    public void ClosePicker()
    {
        if (_popup is not null)
        {
            _popup.IsOpen = false;
        }
    }

    public void OpenPicker()
    {
        var picker = new ColorPicker(Color ?? "#808080");
        _popup = new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = false,
            Child = new Border
            {
                Background = SystemColors.WindowBrush,
                BorderBrush = SystemColors.ActiveBorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                Child = picker,
            },
        };
        picker.Done += (s, color) =>
        {
            _popup.IsOpen = false;
            if (color is not null)
            {
                Color = color;
                ColorPicked?.Invoke(this, color);
            }
        };
        _popup.IsOpen = true;
        picker.FocusHex();
    }
}

/// <summary>
/// A color picker: saturation and value in a square, hue and opacity sliders, the color as hex, and presets. OK
/// (or Enter) reports the color, Cancel (or Escape) nothing.
/// </summary>
public sealed class ColorPicker : StackPanel
{
    private static readonly string[] Presets =
    {
        "#000000", "#343A40", "#6C757D", "#ADB5BD", "#DEE2E6", "#F8F9FA", "#FFFFFF", "#F1F5F9",
        "#DC2626", "#EA580C", "#D97706", "#CA8A04", "#65A30D", "#16A34A", "#059669", "#0D9488",
        "#0891B2", "#0284C7", "#0D6EFD", "#4F46E5", "#7C3AED", "#9333EA", "#C026D3", "#DB2777",
        "#FEE2E2", "#FFEDD5", "#FEF9C3", "#DCFCE7", "#CFFAFE", "#DBEAFE", "#EDE9FE", "#FCE7F3",
    };

    private readonly Canvas _square;
    private readonly Ellipse _marker;
    private readonly Slider _hue;
    private readonly Slider _alpha;
    private readonly TextBox _hex;
    private readonly Border _sample;
    private double _h, _s, _v;
    private bool _updating;

    public ColorPicker(string initial)
    {
        Width = 260;
        Color c0 = ColorMath.Parse(initial);
        (_h, _s, _v) = ColorMath.ToHsv(c0);

        // The square: the hue's color from white (left) to full (right), darkened to black downwards.
        var hueFill = new Rectangle { Width = 240, Height = 150 };
        var whiteToHue = new Rectangle { Width = 240, Height = 150, Fill = new LinearGradientBrush(Colors.White, System.Windows.Media.Color.FromArgb(0, 255, 255, 255), 0) };
        var toBlack = new Rectangle { Width = 240, Height = 150, Fill = new LinearGradientBrush(System.Windows.Media.Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
        _marker = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
        _square = new Canvas { Width = 240, Height = 150, Background = Brushes.Transparent, Children = { hueFill, whiteToHue, toBlack, _marker }, Cursor = Cursors.Cross };
        _square.MouseLeftButtonDown += (s, e) =>
        {
            _square.CaptureMouse();
            PickAt(e.GetPosition(_square));
        };
        _square.MouseMove += (s, e) =>
        {
            if (_square.IsMouseCaptured)
            {
                PickAt(e.GetPosition(_square));
            }
        };
        _square.MouseLeftButtonUp += (s, e) => _square.ReleaseMouseCapture();
        Children.Add(_square);

        var hueStops = new GradientStopCollection();
        for (int i = 0; i <= 6; i++)
        {
            hueStops.Add(new GradientStop(ColorMath.FromHsv(i * 60, 1, 1), i / 6.0));
        }

        _hue = new Slider { Minimum = 0, Maximum = 359, Value = _h, Margin = new Thickness(0, 8, 0, 0), ToolTip = "Hue" };
        Children.Add(new Grid { Children = { new Rectangle { Height = 6, Margin = new Thickness(5, 8, 5, 0), Fill = new LinearGradientBrush(hueStops, 0), RadiusX = 3, RadiusY = 3 }, _hue } });
        _hue.ValueChanged += (s, e) =>
        {
            if (!_updating)
            {
                _h = _hue.Value;
                hueFill.Fill = new SolidColorBrush(ColorMath.FromHsv(_h, 1, 1));
                Update(fromHex: false);
            }
        };
        hueFill.Fill = new SolidColorBrush(ColorMath.FromHsv(_h, 1, 1));

        _alpha = new Slider { Minimum = 0, Maximum = 255, Value = c0.A, ToolTip = "Opacity", Margin = new Thickness(0, 4, 0, 0) };
        _alpha.ValueChanged += (s, e) =>
        {
            if (!_updating)
            {
                Update(fromHex: false);
            }
        };
        Children.Add(Labeled("Opacity", _alpha));

        _hex = new TextBox { Width = 110, Text = ColorMath.ToHex(c0), FontFamily = new FontFamily("Cascadia Mono, DejaVu Sans Mono, Consolas, monospace") };
        _hex.TextChanged += (s, e) =>
        {
            if (!_updating && ColorMath.TryParse(_hex.Text, out Color c))
            {
                (_h, _s, _v) = ColorMath.ToHsv(c);
                _updating = true;
                _hue.Value = _h;
                _alpha.Value = c.A;
                hueFill.Fill = new SolidColorBrush(ColorMath.FromHsv(_h, 1, 1));
                _updating = false;
                Update(fromHex: true);
            }
        };
        _sample = new Border { Width = 60, Height = 24, Margin = new Thickness(8, 0, 0, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
        hexRow.Children.Add(new TextBlock { Text = "Hex", Width = 50, VerticalAlignment = VerticalAlignment.Center });
        hexRow.Children.Add(_hex);
        hexRow.Children.Add(new Grid { Children = { ColorButton.Checkers(), _sample } });
        Children.Add(hexRow);

        var presets = new UniformGrid { Columns = 8 };
        foreach (string preset in Presets)
        {
            var swatch = new Button { Height = 22, Margin = new Thickness(1), Padding = new Thickness(0), Background = new SolidColorBrush(ColorMath.Parse(preset)), ToolTip = preset, Content = null };
            swatch.Template = SwatchTemplate();
            swatch.Click += (s, e) => _hex.Text = preset;
            presets.Children.Add(swatch);
        }

        Children.Add(presets);

        var ok = new Button { Content = "OK", Width = 76, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, IsCancel = true };
        ok.Click += (s, e) => Done?.Invoke(this, ColorMath.TryParse(_hex.Text, out Color c) ? ColorMath.ToHex(c) : null);
        cancel.Click += (s, e) => Done?.Invoke(this, null);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } });
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ok.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Done?.Invoke(this, null);
                e.Handled = true;
            }
        };

        Update(fromHex: true);
    }

    /// <summary>The color chosen, or null when the picker was cancelled.</summary>
    public event EventHandler<string> Done;

    /// <summary>The color now ("#RRGGBB" or "#AARRGGBB").</summary>
    public string Value => _hex.Text;

    public void FocusHex()
    {
        _hex.Focus();
        _hex.SelectAll();
    }

    /// <summary>Picks the saturation and value at a point of the square (the self-test clicks it).</summary>
    public void PickAt(Point p)
    {
        _s = Math.Clamp(p.X / _square.Width, 0, 1);
        _v = 1 - Math.Clamp(p.Y / _square.Height, 0, 1);
        Update(fromHex: false);
    }

    private void Update(bool fromHex)
    {
        Color c = ColorMath.FromHsv(_h, _s, _v, (byte)Math.Round(_alpha.Value));
        if (fromHex && ColorMath.TryParse(_hex.Text, out Color typed))
        {
            c = typed;
        }

        Canvas.SetLeft(_marker, (_s * _square.Width) - 6);
        Canvas.SetTop(_marker, ((1 - _v) * _square.Height) - 6);
        _marker.Stroke = _v > 0.6 && _s < 0.4 ? Brushes.Black : Brushes.White;
        _sample.Background = new SolidColorBrush(c);
        if (!fromHex)
        {
            _updating = true;
            _hex.Text = ColorMath.ToHex(c);
            _updating = false;
        }
    }

    private static UIElement Labeled(string label, UIElement element)
    {
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(50) }, new ColumnDefinition() } };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(element, 1);
        grid.Children.Add(element);
        return grid;
    }

    private static ControlTemplate SwatchTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x40, 0, 0, 0)));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }
}
