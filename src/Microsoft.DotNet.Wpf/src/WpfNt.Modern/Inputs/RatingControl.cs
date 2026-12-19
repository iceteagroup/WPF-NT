// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// A star rating: <see cref="Value"/> out of <see cref="MaxRating"/> stars, set by a click or tap (or a drag across the
/// stars) and the arrow keys; <see cref="PlaceholderValue"/> is shown, dimmed, while there is no value (an average,
/// say); an optional <see cref="Caption"/> after the stars.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:RatingControl Value="{Binding Stars}" PlaceholderValue="3.5" Caption="(128)" /&gt;</c>. A value of -1 (the
/// default) is no value. With <see cref="IsClearEnabled"/> (the default) clicking the current value, or Backspace or
/// Delete, clears it. Read-only ratings show fractions (3.5: three and a half stars); set values are whole stars.
/// </para>
/// <para>
/// Keys: Right and Up raise the value, Left and Down lower it (mirrored right to left), Home sets one star, End all.
/// UI Automation: a slider with the range value pattern (0 to <see cref="MaxRating"/>; 0 is no value).
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class RatingControl : FrameworkElement, IThemed
{
    /// <summary>The rating (-1: none).</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RatingControl),
        new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged, CoerceValueProperty));

    /// <summary>The number of stars.</summary>
    public static readonly DependencyProperty MaxRatingProperty = DependencyProperty.Register(
        nameof(MaxRating), typeof(int), typeof(RatingControl),
        new FrameworkPropertyMetadata(5, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => d.CoerceValue(ValueProperty)),
        v => (int)v >= 1);

    /// <summary>The rating shown, dimmed, while there is no value (-1: none).</summary>
    public static readonly DependencyProperty PlaceholderValueProperty = DependencyProperty.Register(
        nameof(PlaceholderValue), typeof(double), typeof(RatingControl), new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether the rating can be changed only from code.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly), typeof(bool), typeof(RatingControl), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((RatingControl)d).UpdateFocusable()));

    /// <summary>Whether clicking the current value (or Backspace, Delete) clears it.</summary>
    public static readonly DependencyProperty IsClearEnabledProperty = DependencyProperty.Register(
        nameof(IsClearEnabled), typeof(bool), typeof(RatingControl), new FrameworkPropertyMetadata(true));

    /// <summary>The text after the stars.</summary>
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(RatingControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The size of a star.</summary>
    public static readonly DependencyProperty ItemSizeProperty = DependencyProperty.Register(
        nameof(ItemSize), typeof(double), typeof(RatingControl), new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public static readonly RoutedEvent ValueChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(ValueChanged), RoutingStrategy.Bubble, typeof(RoutedPropertyChangedEventHandler<double>), typeof(RatingControl));

    private const double Gap = 4;
    private int _hover; // the star under the pointer (1-based; 0: none)
    private bool _pressed;

    static RatingControl()
    {
        FocusableProperty.OverrideMetadata(typeof(RatingControl), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(RatingControl), new FrameworkPropertyMetadata(true));
        HorizontalAlignmentProperty.OverrideMetadata(typeof(RatingControl), new FrameworkPropertyMetadata(HorizontalAlignment.Left));
        FocusVisualStyleProperty.OverrideMetadata(typeof(RatingControl), new FrameworkPropertyMetadata(null));
    }

    /// <summary>Initializes a new instance of the <see cref="RatingControl"/> class.</summary>
    public RatingControl()
    {
        NavigationTheme.Watch(this);
    }

    /// <summary>Raised after <see cref="Value"/> changed.</summary>
    public event RoutedPropertyChangedEventHandler<double> ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    /// <summary>Gets or sets the rating (-1: none).</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Gets or sets the number of stars.</summary>
    public int MaxRating
    {
        get => (int)GetValue(MaxRatingProperty);
        set => SetValue(MaxRatingProperty, value);
    }

    /// <summary>Gets or sets the rating shown while there is no value.</summary>
    public double PlaceholderValue
    {
        get => (double)GetValue(PlaceholderValueProperty);
        set => SetValue(PlaceholderValueProperty, value);
    }

    /// <summary>Gets or sets whether the rating can be changed only from code.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Gets or sets whether the current value can be cleared.</summary>
    public bool IsClearEnabled
    {
        get => (bool)GetValue(IsClearEnabledProperty);
        set => SetValue(IsClearEnabledProperty, value);
    }

    /// <summary>Gets or sets the text after the stars.</summary>
    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>Gets or sets the size of a star.</summary>
    public double ItemSize
    {
        get => (double)GetValue(ItemSizeProperty);
        set => SetValue(ItemSizeProperty, value);
    }

    private bool Editable => IsEnabled && !IsReadOnly;

    /// <summary>The area of a star (1-based), in the control's coordinates.</summary>
    internal Rect StarBounds(int star)
    {
        double size = ItemSize;
        return new Rect((star - 1) * (size + Gap), Math.Max(0, (RenderSize.Height - size) / 2), size, size);
    }

    void IThemed.OnThemeChanged() => InvalidateVisual();

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new RatingControlAutomationPeer(this);

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty || e.Property == IsEnabledProperty || e.Property == IsKeyboardFocusedProperty)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double size = ItemSize;
        double width = (MaxRating * size) + ((MaxRating - 1) * Gap);
        double height = size;
        if (CaptionText() is { } caption)
        {
            width += 8 + caption.WidthIncludingTrailingWhitespace;
            height = Math.Max(height, caption.Height);
        }

        return new Size(width + 2, height + 2);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // hit testing between the stars
        double size = ItemSize;
        NavigationLook look = NavigationTheme.Look(this);
        Color rated = look == NavigationLook.Fluent
            ? NavigationTheme.Accent(this, "RatingControl.Rated", "#2563EB", "#60A5FA")
            : NavigationTheme.Color(this, "RatingControl.Rated", "#2563EB", "#60A5FA");
        Brush ratedBrush = new SolidColorBrush(rated);
        Brush placeholder = NavigationTheme.Brush(this, "RatingControl.Placeholder", "#6B7280", "#9CA3AF");
        Brush unrated = NavigationTheme.Brush(this, "RatingControl.Unrated", "#9CA3AF", "#6B7280");
        var outline = new Pen(unrated, 1.2) { LineJoin = PenLineJoin.Round };

        double shown = _hover > 0 && Editable ? _hover : Value >= 0 ? Value : PlaceholderValue;
        Brush fill = _hover > 0 && Editable ? ratedBrush : Value >= 0 ? ratedBrush : placeholder;
        if (!IsEnabled)
        {
            dc.PushOpacity(0.45);
        }

        for (int star = 1; star <= MaxRating; star++)
        {
            Rect bounds = StarBounds(star);
            Geometry geometry = Star(bounds);
            double part = Math.Clamp(shown - (star - 1), 0, 1);
            if (part >= 1)
            {
                dc.DrawGeometry(fill, null, geometry);
            }
            else
            {
                dc.DrawGeometry(null, outline, geometry);
                if (part > 0)
                {
                    // A partial star: the filled part (from the reading start).
                    dc.PushClip(new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width * part, bounds.Height)));
                    dc.DrawGeometry(fill, null, geometry);
                    dc.Pop();
                }
            }
        }

        if (IsKeyboardFocused && Editable)
        {
            var focus = new Pen(NavigationTheme.Brush(this, "RatingControl.Focus", "#111827", "#F9FAFB"), 1.5);
            Rect all = Rect.Union(StarBounds(1), StarBounds(MaxRating));
            all.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, focus, all, 4, 4);
        }

        if (CaptionText() is { } caption)
        {
            Rect last = StarBounds(MaxRating);
            dc.DrawText(caption, new Point(last.Right + 8, Math.Max(0, (RenderSize.Height - caption.Height) / 2)));
        }

        if (!IsEnabled)
        {
            dc.Pop();
        }
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHover(Editable ? StarAt(e.GetPosition(this)) : 0);
    }

    /// <inheritdoc />
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_pressed)
        {
            SetHover(0);
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Editable || e.Handled)
        {
            return;
        }

        Focus();
        _pressed = true;
        CaptureMouse();
        SetHover(StarAt(e.GetPosition(this)));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pressed)
        {
            return;
        }

        _pressed = false;
        ReleaseMouseCapture();
        int star = StarAt(e.GetPosition(this));
        if (star > 0 && new Rect(RenderSize).Contains(e.GetPosition(this)))
        {
            SetCurrentValue(ValueProperty, IsClearEnabled && star == Value ? -1.0 : star);
        }

        SetHover(0); // the value, not the preview, until the pointer moves again

        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Editable || e.Handled)
        {
            return;
        }

        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        int current = Value < 0 ? 0 : (int)Math.Round(Value);
        int? next = e.Key switch
        {
            Key.Right => rtl ? current - 1 : current + 1,
            Key.Left => rtl ? current + 1 : current - 1,
            Key.Up => current + 1,
            Key.Down => current - 1,
            Key.Home => 1,
            Key.End => MaxRating,
            Key.Back or Key.Delete when IsClearEnabled => 0,
            _ => null,
        };
        if (next is not { } n)
        {
            return;
        }

        n = Math.Clamp(n, IsClearEnabled ? 0 : 1, MaxRating);
        SetCurrentValue(ValueProperty, n == 0 ? -1.0 : n);
        e.Handled = true;
    }

    private static object CoerceValueProperty(DependencyObject d, object value)
    {
        double v = (double)value;
        if (double.IsNaN(v) || v < 0)
        {
            return -1.0;
        }

        return Math.Min(v, ((RatingControl)d).MaxRating);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var rating = (RatingControl)d;
        if (UIElementAutomationPeer.FromElement(rating) is { } peer)
        {
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, Math.Max(0, (double)e.OldValue), Math.Max(0, (double)e.NewValue));
        }

        rating.RaiseEvent(new RoutedPropertyChangedEventArgs<double>((double)e.OldValue, (double)e.NewValue, ValueChangedEvent));
    }

    private void UpdateFocusable() => SetCurrentValue(FocusableProperty, !IsReadOnly);

    private void SetHover(int star)
    {
        if (_hover != star)
        {
            _hover = star;
            InvalidateVisual();
        }
    }

    // The star at a point (1-based): the nearest one along the row, 0 left of the first (right to left: mirrored by WPF).
    private int StarAt(Point p)
    {
        double size = ItemSize;
        if (p.X < 0)
        {
            return 0;
        }

        return Math.Clamp((int)(p.X / (size + Gap)) + 1, 1, MaxRating);
    }

    private FormattedText CaptionText()
    {
        if (string.IsNullOrEmpty(Caption))
        {
            return null;
        }

        return new FormattedText(Caption, CultureInfo.CurrentUICulture, FlowDirection,
            new Typeface(Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            Documents.TextElement.GetFontSize(this), NavigationTheme.Brush(this, "RatingControl.Caption", "#4B5563", "#9CA3AF"),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    // A five-pointed star with rounded joins, in a square.
    private static Geometry Star(Rect r)
    {
        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            var c = new Point(r.X + (r.Width / 2), r.Y + (r.Height * 0.53));
            double outer = r.Width * 0.5, inner = outer * 0.45;
            for (int i = 0; i < 10; i++)
            {
                double angle = ((i * 36) - 90) * Math.PI / 180;
                double radius = i % 2 == 0 ? outer : inner;
                var point = new Point(c.X + (Math.Cos(angle) * radius), c.Y + (Math.Sin(angle) * radius));
                if (i == 0)
                {
                    ctx.BeginFigure(point, true, true);
                }
                else
                {
                    ctx.LineTo(point, true, true);
                }
            }
        }

        g.Freeze();
        return g;
    }

    private sealed class RatingControlAutomationPeer : ModernAutomationPeer
    {
        private readonly RatingControl _owner;
        private readonly RangeValueProvider _range;

        public RatingControlAutomationPeer(RatingControl owner)
            : base(owner, AutomationControlType.Slider)
        {
            _owner = owner;
            _range = new RangeValueProvider(
                () => Math.Max(0, owner.Value),
                v => owner.SetCurrentValue(ValueProperty, v <= 0 ? -1.0 : Math.Round(v)),
                () => 0,
                () => owner.MaxRating,
                () => 1,
                () => 1,
                () => !owner.Editable);
        }

        internal override string DefaultName => "Rating";

        internal override string DefaultItemStatus => _owner.Value >= 0
            ? string.Format(CultureInfo.CurrentCulture, "{0} of {1}", _owner.Value, _owner.MaxRating)
            : _owner.PlaceholderValue >= 0 ? string.Format(CultureInfo.CurrentCulture, "Average {0} of {1}", _owner.PlaceholderValue, _owner.MaxRating) : "Not rated";

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? _range : null;
    }
}
