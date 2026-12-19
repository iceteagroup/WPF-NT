// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>The arguments of <see cref="ColorPicker.ColorChanged"/>.</summary>
public sealed class ColorChangedEventArgs : EventArgs
{
    internal ColorChangedEventArgs(Color oldColor, Color newColor)
    {
        OldColor = oldColor;
        NewColor = newColor;
    }

    /// <summary>Gets the color before.</summary>
    public Color OldColor { get; }

    /// <summary>Gets the color now.</summary>
    public Color NewColor { get; }
}

/// <summary>The channels a <see cref="ColorPicker"/> shows as numbers.</summary>
public enum ColorRepresentation
{
    /// <summary>Red, green, blue (0 to 255).</summary>
    Rgb,

    /// <summary>Hue (0 to 359), saturation and value (0 to 100).</summary>
    Hsv,
}

/// <summary>
/// A color picker: a saturation and brightness spectrum, hue and opacity sliders, a preview, and the color as hex and as
/// red, green, blue (or hue, saturation, value) and opacity numbers, all editing <see cref="Color"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:ColorPicker Color="{Binding Accent}" IsAlphaEnabled="False" /&gt;</c>. The parts can be hidden
/// (<see cref="IsColorPreviewVisible"/>, <see cref="IsHexInputVisible"/>, <see cref="IsColorChannelTextInputVisible"/>,
/// <see cref="IsAlphaEnabled"/>); <see cref="ColorPickerButton"/> shows one in a flyout.
/// </para>
/// <para>
/// The spectrum and the sliders follow the pointer and the arrow keys (Shift: larger steps). The hex box takes
/// <c>#RGB</c>, <c>#RRGGBB</c> and <c>#AARRGGBB</c> on Enter and when the focus leaves. The hue is kept while the color is
/// gray. UI Automation: a group; the sliders are sliders with the range value pattern, the spectrum a custom part with a
/// value (saturation and brightness).
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ColorPicker : Control, IThemed
{
    /// <summary>The color.</summary>
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(ColorPicker), new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColorChanged));

    /// <summary>Whether the opacity can be picked (else colors are opaque).</summary>
    public static readonly DependencyProperty IsAlphaEnabledProperty = DependencyProperty.Register(
        nameof(IsAlphaEnabled), typeof(bool), typeof(ColorPicker), new FrameworkPropertyMetadata(true, OnAlphaEnabledChanged));

    /// <summary>Whether the preview is shown.</summary>
    public static readonly DependencyProperty IsColorPreviewVisibleProperty = DependencyProperty.Register(
        nameof(IsColorPreviewVisible), typeof(bool), typeof(ColorPicker), new FrameworkPropertyMetadata(true, (d, e) => ((ColorPicker)d).UpdateParts()));

    /// <summary>Whether the hex box is shown.</summary>
    public static readonly DependencyProperty IsHexInputVisibleProperty = DependencyProperty.Register(
        nameof(IsHexInputVisible), typeof(bool), typeof(ColorPicker), new FrameworkPropertyMetadata(true, (d, e) => ((ColorPicker)d).UpdateParts()));

    /// <summary>Whether the channel numbers are shown.</summary>
    public static readonly DependencyProperty IsColorChannelTextInputVisibleProperty = DependencyProperty.Register(
        nameof(IsColorChannelTextInputVisible), typeof(bool), typeof(ColorPicker), new FrameworkPropertyMetadata(true, (d, e) => ((ColorPicker)d).UpdateParts()));

    /// <summary>The channels shown as numbers.</summary>
    public static readonly DependencyProperty ColorRepresentationProperty = DependencyProperty.Register(
        nameof(ColorRepresentation), typeof(ColorRepresentation), typeof(ColorPicker), new FrameworkPropertyMetadata(ColorRepresentation.Rgb, (d, e) => ((ColorPicker)d).UpdateInputs()));

    private readonly Grid _layout = new();
    private readonly ColorSpectrum _spectrum;
    private readonly ChannelSlider _hue;
    private readonly ChannelSlider _alpha;
    private readonly Border _preview = new() { Width = 40, Margin = new Thickness(12, 0, 0, 0), CornerRadius = new CornerRadius(4) };
    private readonly Border _previewFill = new() { CornerRadius = new CornerRadius(4) };
    private readonly ComboBox _mode = new() { MinWidth = 88, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _hex = new() { MinWidth = 120, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Grid _inputs = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Grid _textRow = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly NumericUpDown[] _channels = new NumericUpDown[4];
    private double _h; // 0..360
    private double _s; // 0..1
    private double _v; // 0..1
    private double _a = 1; // 0..1
    private bool _syncing;
    private bool _settingHex;
    private bool _hexTyped; // the hex box has text the user typed (not replaced until it is taken or restored)

    static ColorPicker()
    {
        FocusableProperty.OverrideMetadata(typeof(ColorPicker), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(ColorPicker), new FrameworkPropertyMetadata(false));
        MinWidthProperty.OverrideMetadata(typeof(ColorPicker), new FrameworkPropertyMetadata(260.0));
    }

    /// <summary>Initializes a new instance of the <see cref="ColorPicker"/> class.</summary>
    public ColorPicker()
    {
        _spectrum = new ColorSpectrum(this) { Height = 200 };
        _hue = new ChannelSlider(this, isAlpha: false) { Margin = new Thickness(0, 12, 0, 0) };
        _alpha = new ChannelSlider(this, isAlpha: true) { Margin = new Thickness(0, 8, 0, 0) };
        _preview.Child = _previewFill;
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 5; i++)
        {
            _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        Place(_spectrum, 0, 0, 1);
        Place(_preview, 0, 1, 1);
        Place(_hue, 1, 0, 2);
        Place(_alpha, 2, 0, 2);
        Place(_textRow, 3, 0, 2);
        Place(_inputs, 4, 0, 2);

        _mode.Items.Add("RGB");
        _mode.Items.Add("HSV");
        _mode.SelectedIndex = 0;
        _mode.SelectionChanged += (s, e) => SetCurrentValue(ColorRepresentationProperty, _mode.SelectedIndex == 1 ? ColorRepresentation.Hsv : ColorRepresentation.Rgb);
        AutomationProperties.SetName(_mode, "Color mode");
        AutomationProperties.SetName(_hex, "Hex");
        _hex.LostKeyboardFocus += (s, e) => CommitHex();
        _hex.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitHex();
            }
            else if (e.Key == Key.Escape)
            {
                SetHex();
            }
        };
        _hex.TextChanged += (s, e) => _hexTyped |= !_settingHex;
        _textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _textRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_hex, 1);
        _textRow.Children.Add(_mode);
        _textRow.Children.Add(_hex);

        for (int i = 0; i < 4; i++)
        {
            int channel = i;
            var box = new NumericUpDown { SpinButtonPlacement = SpinButtonPlacement.Hidden, Minimum = 0, Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0) };
            box.ValueChanged += (s, e) => OnChannelChanged(channel, e.NewValue);
            _channels[i] = box;
            _inputs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(box, i);
            _inputs.Children.Add(box);
        }

        AddVisualChild(_layout);
        AddLogicalChild(_layout);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateParts();
        FromColor(Color);
        UpdateInputs();
        UpdateParts();

        void Place(UIElement element, int row, int column, int span)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, span);
            _layout.Children.Add(element);
        }
    }

    /// <summary>Raised after <see cref="Color"/> changed.</summary>
    public event EventHandler<ColorChangedEventArgs> ColorChanged;

    /// <summary>Gets or sets the color.</summary>
    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Gets or sets whether the opacity can be picked.</summary>
    public bool IsAlphaEnabled
    {
        get => (bool)GetValue(IsAlphaEnabledProperty);
        set => SetValue(IsAlphaEnabledProperty, value);
    }

    /// <summary>Gets or sets whether the preview is shown.</summary>
    public bool IsColorPreviewVisible
    {
        get => (bool)GetValue(IsColorPreviewVisibleProperty);
        set => SetValue(IsColorPreviewVisibleProperty, value);
    }

    /// <summary>Gets or sets whether the hex box is shown.</summary>
    public bool IsHexInputVisible
    {
        get => (bool)GetValue(IsHexInputVisibleProperty);
        set => SetValue(IsHexInputVisibleProperty, value);
    }

    /// <summary>Gets or sets whether the channel numbers are shown.</summary>
    public bool IsColorChannelTextInputVisible
    {
        get => (bool)GetValue(IsColorChannelTextInputVisibleProperty);
        set => SetValue(IsColorChannelTextInputVisibleProperty, value);
    }

    /// <summary>Gets or sets the channels shown as numbers.</summary>
    public ColorRepresentation ColorRepresentation
    {
        get => (ColorRepresentation)GetValue(ColorRepresentationProperty);
        set => SetValue(ColorRepresentationProperty, value);
    }

    /// <summary>Gets the hue (0 to 360).</summary>
    public double Hue => _h;

    /// <summary>Gets the saturation (0 to 1).</summary>
    public double Saturation => _s;

    /// <summary>Gets the value, or brightness (0 to 1).</summary>
    public double Value => _v;

    internal FrameworkElement Spectrum => _spectrum;

    internal FrameworkElement HueSlider => _hue;

    internal FrameworkElement AlphaSlider => _alpha;

    internal TextBox HexBox => _hex;

    internal IReadOnlyList<NumericUpDown> ChannelBoxes => _channels;

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _layout }.GetEnumerator();

    /// <summary>The hex text of a color: <c>#RRGGBB</c>, or <c>#AARRGGBB</c> with <paramref name="alpha"/>.</summary>
    public static string ToHex(Color color, bool alpha) => alpha
        ? string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}{3:X2}", color.A, color.R, color.G, color.B)
        : string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);

    /// <summary>Parses <c>#RGB</c>, <c>#ARGB</c>, <c>#RRGGBB</c> or <c>#AARRGGBB</c> (the # is optional); null when it is none.</summary>
    public static Color? ParseHex(string text)
    {
        string hex = (text ?? string.Empty).Trim().TrimStart('#');
        if (hex.Length is 3 or 4)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
        {
            return null;
        }

        return hex.Length == 6
            ? Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>The color of hue (0 to 360), saturation and value (0 to 1).</summary>
    public static Color FromHsv(double hue, double saturation, double value, byte alpha = 255)
    {
        hue = ((hue % 360) + 360) % 360;
        saturation = Math.Clamp(saturation, 0, 1);
        value = Math.Clamp(value, 0, 1);
        double c = value * saturation, x = c * (1 - Math.Abs((hue / 60 % 2) - 1)), m = value - c;
        (double r, double g, double b) = (int)(hue / 60) switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromArgb(alpha, (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>The hue (0 to 360; 0 for grays), saturation and value (0 to 1) of a color.</summary>
    public static (double Hue, double Saturation, double Value) ToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * (((b - r) / d) + 2) : 60 * (((r - g) / d) + 4);
        return ((h + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _layout : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        _layout.Measure(constraint);
        return _layout.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _layout.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ColorPickerAutomationPeer(this);

    void IThemed.OnThemeChanged() => UpdateParts();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty || e.Property == IsEnabledProperty)
        {
            UpdateParts();
        }
    }

    /// <summary>Sets the color from hue, saturation, value and alpha (the parts' edits).</summary>
    internal void SetHsva(double h, double s, double v, double a)
    {
        _h = Math.Clamp(h, 0, 360);
        _s = Math.Clamp(s, 0, 1);
        _v = Math.Clamp(v, 0, 1);
        _a = IsAlphaEnabled ? Math.Clamp(a, 0, 1) : 1;
        _syncing = true;
        try
        {
            SetCurrentValue(ColorProperty, FromHsv(_h, _s, _v, (byte)Math.Round(_a * 255)));
        }
        finally
        {
            _syncing = false;
        }

        Refresh();
    }

    internal double Alpha => _a;

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorPicker)d;
        if (!picker._syncing)
        {
            picker.FromColor((Color)e.NewValue);
            picker.Refresh();
        }

        picker.ColorChanged?.Invoke(picker, new ColorChangedEventArgs((Color)e.OldValue, (Color)e.NewValue));
    }

    private static void OnAlphaEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorPicker)d;
        if (!(bool)e.NewValue && picker.Color.A != 255)
        {
            picker.SetHsva(picker._h, picker._s, picker._v, 1);
        }

        picker.UpdateParts();
        picker.UpdateInputs();
    }

    // Takes hue, saturation and value from a color set from outside (the hue stays for grays, the saturation for black).
    private void FromColor(Color color)
    {
        (double h, double s, double v) = ToHsv(color);
        if (FromHsv(_h, _s, _v, color.A) != color)
        {
            if (s > 0 && v > 0)
            {
                _h = h;
            }

            if (v > 0)
            {
                _s = s;
            }

            _v = v;
        }

        _a = color.A / 255.0;
    }

    private void Refresh()
    {
        _spectrum.InvalidateVisual();
        _hue.InvalidateVisual();
        _alpha.InvalidateVisual();
        _previewFill.Background = new SolidColorBrush(Color);
        UpdateInputs();
        if (UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.InvalidatePeer();
        }
    }

    private void CommitHex()
    {
        if (ParseHex(_hex.Text) is { } color)
        {
            if (!IsAlphaEnabled)
            {
                color.A = 255;
            }

            if (color != Color)
            {
                SetCurrentValue(ColorProperty, color);
            }
        }

        SetHex(); // formatted, or restored when it was not a color
    }

    private void SetHex()
    {
        _settingHex = true;
        try
        {
            _hex.Text = ToHex(Color, IsAlphaEnabled);
            _hex.CaretIndex = _hex.Text.Length;
        }
        finally
        {
            _settingHex = false;
            _hexTyped = false;
        }
    }

    private void OnChannelChanged(int channel, double value)
    {
        if (_syncing || double.IsNaN(value))
        {
            return;
        }

        Color c = Color;
        if (channel == 3)
        {
            SetHsva(_h, _s, _v, value / 100);
            return;
        }

        if (ColorRepresentation == ColorRepresentation.Rgb)
        {
            var b = (byte)Math.Round(Math.Clamp(value, 0, 255));
            c = channel switch { 0 => Color.FromArgb(c.A, b, c.G, c.B), 1 => Color.FromArgb(c.A, c.R, b, c.B), _ => Color.FromArgb(c.A, c.R, c.G, b) };
            SetCurrentValue(ColorProperty, c);
            return;
        }

        switch (channel)
        {
            case 0:
                SetHsva(value, _s, _v, _a);
                break;
            case 1:
                SetHsva(_h, value / 100, _v, _a);
                break;
            default:
                SetHsva(_h, _s, value / 100, _a);
                break;
        }
    }

    private void UpdateInputs()
    {
        if (_channels[0] is null)
        {
            return;
        }

        bool wasSyncing = _syncing;
        _syncing = true;
        try
        {
            Color c = Color;
            if (!_hexTyped)
            {
                SetHex();
            }

            bool hsv = ColorRepresentation == ColorRepresentation.Hsv;
            _mode.SelectedIndex = hsv ? 1 : 0;
            string[] names = hsv ? new[] { "Hue", "Saturation", "Value" } : new[] { "Red", "Green", "Blue" };
            double[] values = hsv ? new[] { Math.Round(_h) % 360, Math.Round(_s * 100), Math.Round(_v * 100) } : new double[] { c.R, c.G, c.B };
            double[] maxima = hsv ? new double[] { 359, 100, 100 } : new double[] { 255, 255, 255 };
            for (int i = 0; i < 3; i++)
            {
                _channels[i].Header = names[i];
                _channels[i].Maximum = maxima[i];
                _channels[i].Value = values[i];
                _channels[i].FormatString = hsv && i > 0 ? "{0:0}%" : "0";
                AutomationProperties.SetName(_channels[i], names[i]);
            }

            _channels[3].Header = "Opacity";
            _channels[3].Maximum = 100;
            _channels[3].FormatString = "{0:0}%";
            _channels[3].Value = Math.Round(_a * 100);
            AutomationProperties.SetName(_channels[3], "Opacity");
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    private void UpdateParts()
    {
        NavigationLook look = NavigationTheme.Look(this);
        double corner = look switch { NavigationLook.Material => 12, NavigationLook.Ios => 10, _ => 4 };
        _spectrum.Corner = corner;
        _preview.CornerRadius = _previewFill.CornerRadius = new CornerRadius(corner);
        _preview.Background = InputParts.Checkerboard(ModernTheme.UsesDark(this));
        _preview.BorderBrush = NavigationTheme.Brush(this, "ColorPicker.Border", "#D1D5DB", "#4B5563");
        _preview.BorderThickness = new Thickness(1);
        _previewFill.Background = new SolidColorBrush(Color);
        _preview.Visibility = IsColorPreviewVisible ? Visibility.Visible : Visibility.Collapsed;
        _alpha.Visibility = IsAlphaEnabled ? Visibility.Visible : Visibility.Collapsed;
        _hex.Visibility = IsHexInputVisible ? Visibility.Visible : Visibility.Collapsed;
        _mode.Visibility = IsColorChannelTextInputVisible ? Visibility.Visible : Visibility.Collapsed;
        _hex.Margin = new Thickness(IsColorChannelTextInputVisible ? 8 : 0, 0, 0, 0);
        _textRow.Visibility = IsHexInputVisible || IsColorChannelTextInputVisible ? Visibility.Visible : Visibility.Collapsed;
        _inputs.Visibility = IsColorChannelTextInputVisible ? Visibility.Visible : Visibility.Collapsed;
        _channels[3].Visibility = IsAlphaEnabled ? Visibility.Visible : Visibility.Collapsed;
        _inputs.ColumnDefinitions[3].Width = IsAlphaEnabled ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(this, "ColorPicker.Text", "#1F2937", "#E5E7EB"));
        _layout.Opacity = IsEnabled ? 1 : 0.45;
        _spectrum.InvalidateVisual();
        _hue.InvalidateVisual();
        _alpha.InvalidateVisual();
    }

    // The thumb: a white ring with a dark hairline (visible on any color), filled with the color.
    internal static void DrawThumb(DrawingContext dc, Point center, double radius, Color fill)
    {
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), 1), center, radius + 0.5, radius + 0.5);
        dc.DrawEllipse(new SolidColorBrush(fill), new Pen(Brushes.White, 2.5), center, radius - 1.25, radius - 1.25);
    }

    internal static void DrawFocus(DrawingContext dc, FrameworkElement owner, Rect area, double corner)
    {
        area.Inflate(3, 3);
        dc.DrawRoundedRectangle(null, new Pen(NavigationTheme.Brush(owner, "ColorPicker.Focus", "#111827", "#F9FAFB"), 1.5), area, corner + 3, corner + 3);
    }

    /// <summary>The saturation (across) and brightness (down) square of the current hue.</summary>
    private sealed class ColorSpectrum : FrameworkElement
    {
        private readonly ColorPicker _owner;

        public ColorSpectrum(ColorPicker owner)
        {
            _owner = owner;
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Cross;
            AutomationProperties.SetName(this, "Saturation and brightness");
        }

        public double Corner { get; set; } = 4;

        protected override Size MeasureOverride(Size availableSize) => new(Math.Min(200, availableSize.Width), double.IsNaN(Height) ? 200 : Height);

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            dc.PushClip(new RectangleGeometry(area, Corner, Corner));
            dc.DrawRectangle(new LinearGradientBrush(Colors.White, FromHsv(_owner._h, 1, 1), 0), null, area);
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, area);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(NavigationTheme.Brush(_owner, "ColorPicker.Border", "#D1D5DB", "#4B5563"), 1), new Rect(0.5, 0.5, area.Width - 1, area.Height - 1), Corner, Corner);
            var center = new Point(_owner._s * area.Width, (1 - _owner._v) * area.Height);
            DrawThumb(dc, center, 9, FromHsv(_owner._h, _owner._s, _owner._v));
            if (IsKeyboardFocused)
            {
                DrawFocus(dc, _owner, area, Corner);
            }
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsKeyboardFocusedProperty)
            {
                InvalidateVisual();
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            CaptureMouse();
            Pick(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsMouseCaptured)
            {
                Pick(e.GetPosition(this));
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            ReleaseMouseCapture();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 0.01;
            bool rtl = FlowDirection == FlowDirection.RightToLeft;
            (double ds, double dv) = e.Key switch
            {
                Key.Left => (rtl ? step : -step, 0d),
                Key.Right => (rtl ? -step : step, 0d),
                Key.Up => (0d, step),
                Key.Down => (0d, -step),
                _ => (0d, 0d),
            };
            if (ds != 0 || dv != 0)
            {
                _owner.SetHsva(_owner._h, _owner._s + ds, _owner._v + dv, _owner._a);
                e.Handled = true;
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new SpectrumAutomationPeer(this);

        private void Pick(Point p)
        {
            if (!_owner.IsEnabled || RenderSize.Width <= 0 || RenderSize.Height <= 0)
            {
                return;
            }

            _owner.SetHsva(_owner._h, p.X / RenderSize.Width, 1 - (p.Y / RenderSize.Height), _owner._a);
        }

        private sealed class SpectrumAutomationPeer : FrameworkElementAutomationPeer, IValueProvider
        {
            private readonly ColorSpectrum _spectrum;

            public SpectrumAutomationPeer(ColorSpectrum owner)
                : base(owner) => _spectrum = owner;

            public bool IsReadOnly => !_spectrum._owner.IsEnabled;

            public string Value => string.Format(CultureInfo.CurrentCulture, "Saturation {0:0}%, brightness {1:0}%", _spectrum._owner._s * 100, _spectrum._owner._v * 100);

            public void SetValue(string value) => throw new InvalidOperationException("Set the color, saturation and brightness with the keys.");

            public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

            protected override string GetClassNameCore() => "ColorSpectrum";

            protected override bool IsControlElementCore() => true;
        }
    }

    /// <summary>The hue or opacity slider.</summary>
    private sealed class ChannelSlider : FrameworkElement
    {
        private readonly ColorPicker _owner;
        private readonly bool _isAlpha;

        public ChannelSlider(ColorPicker owner, bool isAlpha)
        {
            _owner = owner;
            _isAlpha = isAlpha;
            Focusable = true;
            FocusVisualStyle = null;
            AutomationProperties.SetName(this, isAlpha ? "Opacity" : "Hue");
        }

        // 0..1 along the track.
        private double Fraction => _isAlpha ? _owner._a : _owner._h / 360;

        protected override Size MeasureOverride(Size availableSize) => new(Math.Min(200, availableSize.Width), 20);

        protected override void OnRender(DrawingContext dc)
        {
            double w = RenderSize.Width, h = RenderSize.Height;
            if (w <= 20)
            {
                return;
            }

            var track = new Rect(0, (h - 12) / 2, w, 12);
            Brush fill;
            if (_isAlpha)
            {
                dc.DrawRoundedRectangle(InputParts.Checkerboard(ModernTheme.UsesDark(_owner)), null, track, 6, 6);
                Color c = FromHsv(_owner._h, _owner._s, _owner._v);
                fill = new LinearGradientBrush(Color.FromArgb(0, c.R, c.G, c.B), c, 0);
            }
            else
            {
                var stops = new GradientStopCollection();
                for (int i = 0; i <= 6; i++)
                {
                    stops.Add(new GradientStop(FromHsv(i * 60, 1, 1), i / 6.0));
                }

                fill = new LinearGradientBrush(stops, 0);
            }

            dc.DrawRoundedRectangle(fill, null, track, 6, 6);
            dc.DrawRoundedRectangle(null, new Pen(NavigationTheme.Brush(_owner, "ColorPicker.Border", "#D1D5DB", "#4B5563"), 1), track, 6, 6);
            double x = 9 + (Fraction * (w - 18));
            Color thumb = _isAlpha ? _owner.Color : FromHsv(_owner._h, 1, 1);
            DrawThumb(dc, new Point(x, h / 2), 9, thumb);
            if (IsKeyboardFocused)
            {
                DrawFocus(dc, _owner, track, 6);
            }
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsKeyboardFocusedProperty)
            {
                InvalidateVisual();
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            CaptureMouse();
            Pick(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsMouseCaptured)
            {
                Pick(e.GetPosition(this).X);
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            ReleaseMouseCapture();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            double step = _isAlpha ? (shift ? 0.1 : 0.01) : (shift ? 10 : 1) / 360.0;
            bool rtl = FlowDirection == FlowDirection.RightToLeft;
            double? next = e.Key switch
            {
                Key.Left => Fraction + (rtl ? step : -step),
                Key.Right => Fraction + (rtl ? -step : step),
                Key.Down => Fraction - step,
                Key.Up => Fraction + step,
                Key.Home => 0,
                Key.End => 1,
                _ => null,
            };
            if (next is { } f)
            {
                Set(f);
                e.Handled = true;
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new SliderPeer(this);

        internal void Set(double fraction)
        {
            fraction = Math.Clamp(fraction, 0, 1);
            if (_isAlpha)
            {
                _owner.SetHsva(_owner._h, _owner._s, _owner._v, fraction);
            }
            else
            {
                _owner.SetHsva(fraction * 360, _owner._s, _owner._v, _owner._a);
            }
        }

        private void Pick(double x)
        {
            if (_owner.IsEnabled && RenderSize.Width > 18)
            {
                Set((x - 9) / (RenderSize.Width - 18));
            }
        }

        private sealed class SliderPeer : FrameworkElementAutomationPeer
        {
            private readonly RangeValueProvider _range;

            public SliderPeer(ChannelSlider owner)
                : base(owner)
            {
                double scale = owner._isAlpha ? 100 : 360;
                _range = new RangeValueProvider(
                    () => Math.Round(owner.Fraction * scale),
                    v => owner.Set(v / scale),
                    () => 0,
                    () => scale,
                    () => owner._isAlpha ? 1 : 1,
                    () => 10,
                    () => !owner._owner.IsEnabled);
            }

            public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? _range : base.GetPattern(patternInterface);

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

            protected override string GetClassNameCore() => "ColorSlider";
        }
    }

    private sealed class ColorPickerAutomationPeer : ModernAutomationPeer, IValueProvider
    {
        private readonly ColorPicker _owner;

        public ColorPickerAutomationPeer(ColorPicker owner)
            : base(owner, AutomationControlType.Group) => _owner = owner;

        public bool IsReadOnly => !_owner.IsEnabled;

        public string Value => ToHex(_owner.Color, _owner.IsAlphaEnabled);

        internal override string DefaultName => "Color picker";

        public void SetValue(string value)
        {
            if (ParseHex(value) is not { } color)
            {
                throw new ArgumentException("Not a hex color.", nameof(value));
            }

            _owner.SetCurrentValue(ColorProperty, color);
        }

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value ? this : null;
    }
}

/// <summary>
/// A button showing a color that opens a <see cref="ColorPicker"/> in a flyout: <see cref="Color"/> (two-way) is the
/// picker's.
/// </summary>
/// <remarks>
/// <c>&lt;m:ColorPickerButton Color="{Binding Background}" /&gt;</c>. The theme's button with a swatch and a chevron;
/// <see cref="Picker"/> is the picker (to set its options). UI Automation: a button (it opens the flyout), the color as
/// its value.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ColorPickerButton : Button
{
    /// <summary>The color.</summary>
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(ColorPickerButton), new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((ColorPickerButton)d).UpdateSwatch()));

    private readonly Border _swatch = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    private readonly Border _swatchFill = new() { CornerRadius = new CornerRadius(3) };
    private readonly Shapes.Path _chevron = new() { Data = Geometry.Parse("M0,0 L4,4 L8,0"), StrokeThickness = 1.5, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Flyout _flyout;

    /// <summary>Initializes a new instance of the <see cref="ColorPickerButton"/> class.</summary>
    public ColorPickerButton()
    {
        Picker = new ColorPicker { Width = 300 };
        Picker.SetBinding(ColorPicker.ColorProperty, new Binding(nameof(Color)) { Source = this, Mode = BindingMode.TwoWay });
        _flyout = new Flyout { Content = Picker, Placement = FlyoutPlacementMode.Bottom };
        Flyouts.SetFlyout(this, _flyout);
        _swatch.Child = _swatchFill;
        _chevron.SetBinding(Shapes.Shape.StrokeProperty, new Binding(nameof(Foreground)) { Source = this });
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _swatch, _chevron } };

        // The theme's button style (an implicit style for Button does not apply to a derived type by itself).
        SetResourceReference(StyleProperty, typeof(Button));
        UpdateSwatch();
    }

    /// <summary>Gets or sets the color.</summary>
    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Gets the picker shown in the flyout.</summary>
    public ColorPicker Picker { get; }

    /// <summary>Gets the flyout.</summary>
    public Flyout Flyout => _flyout;

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ColorPickerButtonAutomationPeer(this);

    private void UpdateSwatch()
    {
        _swatch.Background = InputParts.Checkerboard(false);
        _swatch.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80));
        _swatchFill.Background = new SolidColorBrush(Color);
        if (UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.InvalidatePeer();
        }
    }

    private sealed class ColorPickerButtonAutomationPeer : ModernAutomationPeer, IInvokeProvider, IValueProvider
    {
        private readonly ColorPickerButton _owner;

        public ColorPickerButtonAutomationPeer(ColorPickerButton owner)
            : base(owner, AutomationControlType.Button) => _owner = owner;

        public bool IsReadOnly => true;

        public string Value => ColorPicker.ToHex(_owner.Color, _owner.Color.A != 255);

        internal override string DefaultName => "Color";

        internal override bool IncludeElementChildren => false;

        public void Invoke()
        {
            if (!_owner.IsEnabled)
            {
                throw new ElementNotEnabledException();
            }

            _owner._flyout.ShowAt(_owner);
        }

        public void SetValue(string value) => throw new InvalidOperationException("Read-only.");

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.Invoke => this,
            PatternInterface.Value => this,
            _ => null,
        };
    }
}
