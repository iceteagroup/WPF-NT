// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>Where the spin buttons of a <see cref="NumericUpDown"/> are.</summary>
public enum SpinButtonPlacement
{
    /// <summary>Beside the text box, side by side (iOS: a stepper).</summary>
    Inline,

    /// <summary>Beside the text box, stacked (half height each).</summary>
    Compact,

    /// <summary>No spin buttons (the keyboard and the mouse wheel still step).</summary>
    Hidden,
}

/// <summary>
/// A number box with spin buttons: <see cref="Value"/> between <see cref="Minimum"/> and <see cref="Maximum"/>, stepped
/// by <see cref="Increment"/> (Up, Down, the spin buttons, the mouse wheel while focused) and
/// <see cref="LargeIncrement"/> (Page Up, Page Down), shown with <see cref="FormatString"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:NumericUpDown Header="Quantity" Value="{Binding Quantity}" Minimum="0" Maximum="99" /&gt;</c>. The text box is
/// the theme's (so it looks as the theme's text boxes); the spin buttons are chevrons beside it (a minus and plus
/// stepper in the iOS look).
/// </para>
/// <para>
/// Typed text is taken on Enter and when the focus leaves: parsed in the current culture (the number in it when the
/// format adds text, as <c>"{0:N2} kg"</c>), clamped to the range; text that is not a number is replaced by the value
/// again, Escape restores it. An empty text is <see cref="double.NaN"/> (no value). UI Automation: a spinner with the
/// range value pattern.
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class NumericUpDown : Control, IThemed
{
    /// <summary>The value (NaN: none).</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NumericUpDown),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged, CoerceValueProperty));

    /// <summary>The smallest value.</summary>
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(NumericUpDown), new FrameworkPropertyMetadata(double.MinValue, OnRangeChanged));

    /// <summary>The largest value.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(NumericUpDown), new FrameworkPropertyMetadata(double.MaxValue, OnRangeChanged, CoerceMaximum));

    /// <summary>The step of the spin buttons, Up and Down and the wheel.</summary>
    public static readonly DependencyProperty IncrementProperty = DependencyProperty.Register(
        nameof(Increment), typeof(double), typeof(NumericUpDown), new FrameworkPropertyMetadata(1.0));

    /// <summary>The step of Page Up and Page Down.</summary>
    public static readonly DependencyProperty LargeIncrementProperty = DependencyProperty.Register(
        nameof(LargeIncrement), typeof(double), typeof(NumericUpDown), new FrameworkPropertyMetadata(10.0));

    /// <summary>
    /// The format of the value: a .NET numeric format (<c>N2</c>, <c>C</c>, <c>P0</c>) or a composite one (<c>{0:N1} kg</c>);
    /// null: the general format.
    /// </summary>
    public static readonly DependencyProperty FormatStringProperty = DependencyProperty.Register(
        nameof(FormatString), typeof(string), typeof(NumericUpDown), new FrameworkPropertyMetadata(null, (d, e) => ((NumericUpDown)d).UpdateText()));

    /// <summary>The header (above the box).</summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(NumericUpDown), new FrameworkPropertyMetadata(null, (d, e) => ((NumericUpDown)d).UpdateParts()));

    /// <summary>The text shown while the box is empty.</summary>
    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(NumericUpDown),
        new FrameworkPropertyMetadata(null, (d, e) => WpfNt.Windows.Controls.TextInput.SetPlaceholder(((NumericUpDown)d)._text, (string)e.NewValue)));

    /// <summary>Where the spin buttons are.</summary>
    public static readonly DependencyProperty SpinButtonPlacementProperty = DependencyProperty.Register(
        nameof(SpinButtonPlacement), typeof(SpinButtonPlacement), typeof(NumericUpDown), new FrameworkPropertyMetadata(SpinButtonPlacement.Inline, (d, e) => ((NumericUpDown)d).UpdateParts()));

    /// <summary>Whether the value can be changed only from code.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly), typeof(bool), typeof(NumericUpDown), new FrameworkPropertyMetadata(false, (d, e) => ((NumericUpDown)d).UpdateParts()));

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public static readonly RoutedEvent ValueChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(ValueChanged), RoutingStrategy.Bubble, typeof(RoutedPropertyChangedEventHandler<double>), typeof(NumericUpDown));

    private static readonly Regex s_number = new(@"[-+]?\d[\d\s  .,']*", RegexOptions.CultureInvariant);

    private readonly Grid _layout = new();
    private readonly ContentPresenter _header = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _text = new() { VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 48 };
    private readonly Grid _spin = new();
    private readonly Border _stepper = new();
    private readonly Border _hairline = new() { Width = 1, Margin = new Thickness(0, 7, 0, 7) };
    private readonly SpinButton _up;
    private readonly SpinButton _down;
    private bool _updatingText;

    static NumericUpDown()
    {
        FocusableProperty.OverrideMetadata(typeof(NumericUpDown), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(NumericUpDown), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="NumericUpDown"/> class.</summary>
    public NumericUpDown()
    {
        _up = new SpinButton(this, SpinGlyph.Up, "Increase");
        _down = new SpinButton(this, SpinGlyph.Down, "Decrease");
        _up.Click += (s, e) => Step(Increment);
        _down.Click += (s, e) => Step(-Increment);
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumnSpan(_header, 2);
        Grid.SetRow(_text, 1);
        Grid.SetRow(_stepper, 1);
        Grid.SetColumn(_stepper, 1);
        for (int i = 0; i < 3; i++)
        {
            _spin.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        _spin.RowDefinitions.Add(new RowDefinition());
        _spin.RowDefinitions.Add(new RowDefinition());
        Grid.SetColumn(_hairline, 1);
        Grid.SetRowSpan(_hairline, 2);
        _spin.Children.Add(_up);
        _spin.Children.Add(_hairline);
        _spin.Children.Add(_down);
        _stepper.Child = _spin;
        _layout.Children.Add(_header);
        _layout.Children.Add(_text);
        _layout.Children.Add(_stepper);
        _text.LostKeyboardFocus += (s, e) => Commit();
        _text.TextChanged += (s, e) =>
        {
            if (!_updatingText && UIElementAutomationPeer.FromElement(this) is { } peer)
            {
                peer.InvalidatePeer();
            }
        };
        AutomationProperties.SetName(_text, "Value");
        AddVisualChild(_layout);
        AddLogicalChild(_layout);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateParts();
        UpdateText();
        UpdateParts();
    }

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public event RoutedPropertyChangedEventHandler<double> ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    /// <summary>Gets or sets the value (NaN: none).</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Gets or sets the smallest value.</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>Gets or sets the largest value.</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Gets or sets the step.</summary>
    public double Increment
    {
        get => (double)GetValue(IncrementProperty);
        set => SetValue(IncrementProperty, value);
    }

    /// <summary>Gets or sets the large step.</summary>
    public double LargeIncrement
    {
        get => (double)GetValue(LargeIncrementProperty);
        set => SetValue(LargeIncrementProperty, value);
    }

    /// <summary>Gets or sets the format of the value. A format that a double doesn't have shows the plain number.</summary>
    public string FormatString
    {
        get => (string)GetValue(FormatStringProperty);
        set => SetValue(FormatStringProperty, value);
    }

    /// <summary>Gets or sets the header.</summary>
    public object Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets the text shown while the box is empty.</summary>
    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    /// <summary>Gets or sets where the spin buttons are.</summary>
    public SpinButtonPlacement SpinButtonPlacement
    {
        get => (SpinButtonPlacement)GetValue(SpinButtonPlacementProperty);
        set => SetValue(SpinButtonPlacementProperty, value);
    }

    /// <summary>Gets or sets whether the value can be changed only from code.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Gets the text box.</summary>
    public TextBox TextBox => _text;

    internal RepeatButtonPair SpinButtons => new(_up, _down);

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _layout }.GetEnumerator();

    /// <summary>The text of a value in <see cref="FormatString"/>.</summary>
    public string Format(double value)
    {
        if (double.IsNaN(value))
        {
            return string.Empty;
        }

        CultureInfo culture = CultureInfo.CurrentCulture;
        string format = FormatString;
        if (string.IsNullOrEmpty(format))
        {
            return value.ToString(culture);
        }

        try
        {
            return format.Contains('{', StringComparison.Ordinal) ? string.Format(culture, format, value) : value.ToString(format, culture);
        }
        catch (FormatException)
        {
            // Not a format of a double ("D2", a half-typed "{0:"): the plain number, so that the next step or key doesn't throw.
            return value.ToString(culture);
        }
    }

    /// <summary>The value of a text (NaN when empty), or null when it is not a number.</summary>
    public double? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return double.NaN;
        }

        CultureInfo culture = CultureInfo.CurrentCulture;
        const NumberStyles styles = NumberStyles.Float | NumberStyles.AllowThousands;
        if (double.TryParse(text.Trim(), styles, culture, out double value))
        {
            return value;
        }

        if (double.TryParse(text.Trim(), NumberStyles.Currency, culture, out value))
        {
            return value;
        }

        Match match = s_number.Match(text);
        if (!match.Success || !double.TryParse(match.Value.Trim().Replace(" ", string.Empty, StringComparison.Ordinal), styles, culture, out value))
        {
            return null;
        }

        string format = FormatString ?? string.Empty;
        bool percent = text.Contains(culture.NumberFormat.PercentSymbol, StringComparison.Ordinal)
            && (format.StartsWith("P", StringComparison.OrdinalIgnoreCase) || format.Contains(":P", StringComparison.OrdinalIgnoreCase));
        bool negative = text.TrimStart().StartsWith(culture.NumberFormat.NegativeSign, StringComparison.Ordinal) || text.TrimStart().StartsWith('(');
        if (negative && value > 0)
        {
            value = -value;
        }

        return percent ? value / 100 : value;
    }

    /// <summary>Steps the value by <paramref name="delta"/> (after taking the typed text), clamped to the range.</summary>
    public void Step(double delta)
    {
        if (IsReadOnly || !IsEnabled)
        {
            return;
        }

        Commit();
        double current = Value;
        if (double.IsNaN(current))
        {
            current = Math.Clamp(0, Minimum, Maximum);
            SetCurrentValue(ValueProperty, current);
            return;
        }

        SetCurrentValue(ValueProperty, Math.Clamp(current + delta, Minimum, Maximum));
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
    protected override AutomationPeer OnCreateAutomationPeer() => new NumericUpDownAutomationPeer(this);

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

    /// <inheritdoc />
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus == this)
        {
            _text.Focus();
        }
    }

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Up:
                Step(Increment);
                break;
            case Key.Down:
                Step(-Increment);
                break;
            case Key.PageUp:
                Step(LargeIncrement);
                break;
            case Key.PageDown:
                Step(-LargeIncrement);
                break;
            case Key.Enter:
                Commit();
                return; // Enter still reaches a default button
            case Key.Escape:
                if (_text.Text == Format(Value))
                {
                    return;
                }

                UpdateText();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (!e.Handled && IsKeyboardFocusWithin && !IsReadOnly)
        {
            Step(e.Delta > 0 ? Increment : -Increment);
            e.Handled = true;
        }
    }

    private static object CoerceValueProperty(DependencyObject d, object value)
    {
        var box = (NumericUpDown)d;
        double v = (double)value;
        return double.IsNaN(v) ? v : Math.Clamp(v, box.Minimum, Math.Max(box.Minimum, box.Maximum));
    }

    private static object CoerceMaximum(DependencyObject d, object value) => Math.Max((double)value, ((NumericUpDown)d).Minimum);

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (NumericUpDown)d;
        box.CoerceValue(MaximumProperty);
        box.CoerceValue(ValueProperty);
        box.UpdateButtons();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (NumericUpDown)d;
        box.UpdateText();
        box.UpdateButtons();
        if (UIElementAutomationPeer.FromElement(box) is { } peer)
        {
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, e.OldValue, e.NewValue);
        }

        box.RaiseEvent(new RoutedPropertyChangedEventArgs<double>((double)e.OldValue, (double)e.NewValue, ValueChangedEvent));
    }

    // Takes the typed text.
    private void Commit()
    {
        if (_updatingText || IsReadOnly || _text.Text == Format(Value))
        {
            return;
        }

        if (Parse(_text.Text) is { } value)
        {
            double old = Value;
            SetCurrentValue(ValueProperty, value);
            if (old.Equals(Value))
            {
                UpdateText(); // the same value (or clamped to it): show it formatted
            }
        }
        else
        {
            UpdateText();
        }
    }

    private void UpdateText()
    {
        _updatingText = true;
        try
        {
            string text = Format(Value);
            if (_text.Text != text)
            {
                _text.Text = text;
                _text.CaretIndex = text.Length;
            }
        }
        finally
        {
            _updatingText = false;
        }
    }

    private void UpdateButtons()
    {
        bool editable = IsEnabled && !IsReadOnly;
        _up.IsEnabled = editable && (double.IsNaN(Value) || Value < Maximum);
        _down.IsEnabled = editable && (double.IsNaN(Value) || Value > Minimum);
    }

    private void UpdateParts()
    {
        NavigationLook look = NavigationTheme.Look(this);
        _header.Content = Header;
        _header.Visibility = Header is null ? Visibility.Collapsed : Visibility.Visible;
        _header.SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(this, "NumericUpDown.Header", "#1F2937", "#E5E7EB"));
        _text.IsReadOnly = IsReadOnly;

        // The parts stay (no children change after construction: this runs during Loaded too); only their places and
        // looks change. _spin: three columns (minus or up, the iOS hairline, plus or down) and two rows (compact).
        SpinButtonPlacement placement = SpinButtonPlacement;
        _stepper.Visibility = placement == SpinButtonPlacement.Hidden ? Visibility.Collapsed : Visibility.Visible;
        bool stepper = placement == SpinButtonPlacement.Inline && look == NavigationLook.Ios;
        _hairline.Visibility = stepper ? Visibility.Visible : Visibility.Collapsed;
        _hairline.Background = NavigationTheme.Brush(this, "NumericUpDown.Separator", "#C4C8CF", "#4B5563");
        _stepper.Background = stepper ? NavigationTheme.Brush(this, "NumericUpDown.Stepper", "#EEF0F3", "#2A2F38") : null;
        _stepper.CornerRadius = new CornerRadius(stepper ? 8 : 0);
        _stepper.Margin = new Thickness(stepper ? 8 : 4, 0, 0, 0);
        _stepper.VerticalAlignment = stepper ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        if (stepper)
        {
            // The iOS stepper: minus and plus in a rounded gray capsule, a hairline between.
            _up.Glyph = SpinGlyph.Plus;
            _down.Glyph = SpinGlyph.Minus;
            _up.Width = _down.Width = 46;
            _up.Height = _down.Height = 32;
            _down.Corners = new CornerRadius(8, 0, 0, 8);
            _up.Corners = new CornerRadius(0, 8, 8, 0);
            Place(_down, 0, 0, 2);
            Place(_up, 2, 0, 2);
        }
        else
        {
            _up.Glyph = SpinGlyph.Up;
            _down.Glyph = SpinGlyph.Down;
            double size = look == NavigationLook.Material ? 36 : 28;
            _up.Height = _down.Height = double.NaN;
            if (placement == SpinButtonPlacement.Compact)
            {
                _up.Width = _down.Width = size - 6;
                _up.Corners = new CornerRadius(4, 4, 0, 0);
                _down.Corners = new CornerRadius(0, 0, 4, 4);
                Place(_up, 0, 0, 1);
                Place(_down, 0, 1, 1);
            }
            else
            {
                _up.Width = _down.Width = size;
                _up.Corners = _down.Corners = new CornerRadius(look == NavigationLook.Material ? size / 2 : 4);
                Place(_up, 0, 0, 2);
                Place(_down, 2, 0, 2);
            }
        }

        static void Place(UIElement e, int column, int row, int rowSpan)
        {
            Grid.SetColumn(e, column);
            Grid.SetRow(e, row);
            Grid.SetRowSpan(e, rowSpan);
        }

        UpdateButtons();
        _up.InvalidateVisual();
        _down.InvalidateVisual();
    }

    /// <summary>The spin buttons (for tests).</summary>
    internal readonly record struct RepeatButtonPair(Primitives.RepeatButton Up, Primitives.RepeatButton Down);

    private sealed class NumericUpDownAutomationPeer : ModernAutomationPeer
    {
        private readonly NumericUpDown _owner;
        private readonly RangeValueProvider _range;

        public NumericUpDownAutomationPeer(NumericUpDown owner)
            : base(owner, AutomationControlType.Spinner)
        {
            _owner = owner;
            _range = new RangeValueProvider(
                () => double.IsNaN(owner.Value) ? 0 : owner.Value,
                v => owner.SetCurrentValue(ValueProperty, v),
                () => owner.Minimum,
                () => owner.Maximum,
                () => owner.Increment,
                () => owner.LargeIncrement,
                () => owner.IsReadOnly || !owner.IsEnabled);
        }

        internal override string DefaultName => _owner.Header as string;

        internal override string DefaultItemStatus => _owner.Format(_owner.Value);

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? _range : null;
    }
}
