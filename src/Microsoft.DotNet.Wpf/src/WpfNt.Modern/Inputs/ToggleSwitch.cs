// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Collections;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// An on/off switch: <see cref="IsOn"/>, a <see cref="Header"/> above it, and <see cref="OnContent"/> or
/// <see cref="OffContent"/> beside it, in the look of the theme in use (the Fluent switch, Material 3's switch, the iOS
/// switch).
/// </summary>
/// <remarks>
/// <c>&lt;m:ToggleSwitch Header="Wi-Fi" IsOn="{Binding WifiEnabled}" /&gt;</c>. A click or tap toggles it, and so do Space
/// and Enter; the thumb can be dragged. The thumb slides (still with reduced motion). UI Automation: a button with the
/// toggle pattern, named by its header.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ToggleSwitch : Control, IThemed
{
    /// <summary>Whether the switch is on.</summary>
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(ToggleSwitch), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsOnChanged));

    /// <summary>The header (above the switch).</summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(ToggleSwitch), new FrameworkPropertyMetadata(null, (d, e) => ((ToggleSwitch)d).UpdateParts()));

    /// <summary>The content beside the switch while it is on.</summary>
    public static readonly DependencyProperty OnContentProperty = DependencyProperty.Register(
        nameof(OnContent), typeof(object), typeof(ToggleSwitch), new FrameworkPropertyMetadata("On", (d, e) => ((ToggleSwitch)d).UpdateParts()));

    /// <summary>The content beside the switch while it is off.</summary>
    public static readonly DependencyProperty OffContentProperty = DependencyProperty.Register(
        nameof(OffContent), typeof(object), typeof(ToggleSwitch), new FrameworkPropertyMetadata("Off", (d, e) => ((ToggleSwitch)d).UpdateParts()));

    /// <summary>Raised after <see cref="IsOn"/> changed.</summary>
    public static readonly RoutedEvent ToggledEvent = EventManager.RegisterRoutedEvent(
        nameof(Toggled), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(ToggleSwitch));

    // 0 (off) .. 1 (on): where the thumb is.
    internal static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(ToggleSwitch), new FrameworkPropertyMetadata(0.0, (d, e) => ((ToggleSwitch)d)._track.InvalidateVisual()));

    private readonly Grid _layout = new();
    private readonly ContentPresenter _header = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly SwitchTrack _track;
    private readonly ContentPresenter _content = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private Point _pressPoint;
    private double _pressPhase;
    private bool _pressed;
    private bool _dragged;

    static ToggleSwitch()
    {
        FocusableProperty.OverrideMetadata(typeof(ToggleSwitch), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(ToggleSwitch), new FrameworkPropertyMetadata(true));
        HorizontalAlignmentProperty.OverrideMetadata(typeof(ToggleSwitch), new FrameworkPropertyMetadata(HorizontalAlignment.Left));
    }

    /// <summary>Initializes a new instance of the <see cref="ToggleSwitch"/> class.</summary>
    public ToggleSwitch()
    {
        _track = new SwitchTrack(this) { VerticalAlignment = VerticalAlignment.Center };
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumnSpan(_header, 2);
        Grid.SetRow(_track, 1);
        Grid.SetRow(_content, 1);
        Grid.SetColumn(_content, 1);
        _layout.Children.Add(_header);
        _layout.Children.Add(_track);
        _layout.Children.Add(_content);
        AddVisualChild(_layout);
        AddLogicalChild(_layout);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateParts();
        UpdateParts();
    }

    /// <summary>Raised after <see cref="IsOn"/> changed.</summary>
    public event RoutedEventHandler Toggled
    {
        add => AddHandler(ToggledEvent, value);
        remove => RemoveHandler(ToggledEvent, value);
    }

    /// <summary>Gets or sets whether the switch is on.</summary>
    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Gets or sets the header.</summary>
    public object Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets the content shown while it is on (null: none).</summary>
    public object OnContent
    {
        get => GetValue(OnContentProperty);
        set => SetValue(OnContentProperty, value);
    }

    /// <summary>Gets or sets the content shown while it is off (null: none).</summary>
    public object OffContent
    {
        get => GetValue(OffContentProperty);
        set => SetValue(OffContentProperty, value);
    }

    /// <summary>Gets the switch's track (for tests).</summary>
    internal FrameworkElement Track => _track;

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _layout }.GetEnumerator();

    /// <summary>Toggles the switch.</summary>
    public void Toggle() => SetCurrentValue(IsOnProperty, !IsOn);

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
    protected override AutomationPeer OnCreateAutomationPeer() => new ToggleSwitchAutomationPeer(this);

    void IThemed.OnThemeChanged() => UpdateParts();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty || e.Property == IsEnabledProperty)
        {
            UpdateParts();
        }
        else if (e.Property == IsMouseOverProperty || e.Property == IsKeyboardFocusedProperty)
        {
            _track.InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && (e.Key == Key.Space || e.Key == Key.Enter) && IsEnabled)
        {
            Toggle();
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        Focus();
        _pressed = true;
        _dragged = false;
        _pressPoint = e.GetPosition(this);
        _pressPhase = IsOn ? 1 : 0;
        CaptureMouse();
        _track.InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed)
        {
            return;
        }

        double dx = e.GetPosition(this).X - _pressPoint.X;
        if (FlowDirection == FlowDirection.RightToLeft)
        {
            dx = -dx;
        }

        if (!_dragged && Math.Abs(dx) < 4)
        {
            return;
        }

        _dragged = true;
        double travel = Math.Max(1, _track.Travel);
        BeginAnimation(PhaseProperty, null);
        SetValue(PhaseProperty, Math.Clamp(_pressPhase + (dx / travel), 0, 1));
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
        bool wanted = _dragged ? (double)GetValue(PhaseProperty) >= 0.5 : !IsOn;
        if (wanted != IsOn)
        {
            SetCurrentValue(IsOnProperty, wanted);
        }
        else
        {
            InputParts.AnimatePhase(this, PhaseProperty, IsOn ? 1 : 0);
        }

        _track.InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressed)
        {
            _pressed = false;
            InputParts.AnimatePhase(this, PhaseProperty, IsOn ? 1 : 0);
        }
    }

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var toggle = (ToggleSwitch)d;
        InputParts.AnimatePhase(toggle, PhaseProperty, (bool)e.NewValue ? 1 : 0);
        toggle.UpdateParts();
        if (UIElementAutomationPeer.FromElement(toggle) is ToggleSwitchAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                (bool)e.OldValue ? ToggleState.On : ToggleState.Off, (bool)e.NewValue ? ToggleState.On : ToggleState.Off);
        }

        toggle.RaiseEvent(new RoutedEventArgs(ToggledEvent, toggle));
    }

    private void UpdateParts()
    {
        Brush text = NavigationTheme.Brush(this, "ToggleSwitch.Text", "#1F2937", "#E5E7EB");
        _header.Content = Header;
        _header.Visibility = Header is null ? Visibility.Collapsed : Visibility.Visible;
        _header.SetValue(TextElement.ForegroundProperty, text);
        object content = IsOn ? OnContent : OffContent;
        _content.Content = content;
        _content.Visibility = content is null ? Visibility.Collapsed : Visibility.Visible;
        _content.SetValue(TextElement.ForegroundProperty, text);
        _layout.Opacity = IsEnabled ? 1 : 0.45;
        if (!_pressed && !IsPhaseAnimated())
        {
            SetValue(PhaseProperty, IsOn ? 1.0 : 0.0);
        }

        _track.InvalidateMeasure();
        _track.InvalidateVisual();
    }

    // Whether the thumb is moving to its place (the phase is animated).
    private bool IsPhaseAnimated() => HasAnimatedProperties && DependencyPropertyHelper.GetValueSource(this, PhaseProperty).IsAnimated;

    /// <summary>The track and thumb.</summary>
    private sealed class SwitchTrack : FrameworkElement
    {
        private readonly ToggleSwitch _owner;

        public SwitchTrack(ToggleSwitch owner) => _owner = owner;

        /// <summary>How far the thumb's center moves.</summary>
        public double Travel { get; private set; }

        private (double Width, double Height) Size => NavigationTheme.Look(_owner) switch
        {
            NavigationLook.Material => (52, 32),
            NavigationLook.Ios => (51, 31),
            _ => (40, 20),
        };

        protected override Size MeasureOverride(Size availableSize)
        {
            (double w, double h) = Size;
            return new Size(w, h);
        }

        protected override void OnRender(DrawingContext dc)
        {
            NavigationLook look = NavigationTheme.Look(_owner);
            (double w, double h) = Size;
            double phase = (double)_owner.GetValue(PhaseProperty);
            Color on = look == NavigationLook.Fluent
                ? NavigationTheme.Accent(_owner, "ToggleSwitch.On", "#2563EB", "#60A5FA")
                : NavigationTheme.Color(_owner, "ToggleSwitch.On", "#2563EB", "#60A5FA");
            Color offTrack = NavigationTheme.Color(_owner, "ToggleSwitch.Track", "#FFFFFF", "#1F2937");
            Color border = NavigationTheme.Color(_owner, "ToggleSwitch.Border", "#6B7280", "#9CA3AF");
            Color offKnob = NavigationTheme.Color(_owner, "ToggleSwitch.OffKnob", "#4B5563", "#D1D5DB");
            Color onKnob = NavigationTheme.Color(_owner, "ToggleSwitch.OnKnob", "#FFFFFF", "#111827");
            bool hot = _owner.IsMouseOver && _owner.IsEnabled;
            bool pressed = _owner._pressed;
            var track = new Rect(0, 0, w, h);
            double r = h / 2;

            switch (look)
            {
                case NavigationLook.Ios:
                {
                    // A filled track turning green, a white thumb with a shadow.
                    dc.DrawRoundedRectangle(new SolidColorBrush(Mix(offTrack, on, phase)), null, track, r, r);
                    double knob = h - 4, stretch = pressed ? 6 : 0;
                    Travel = w - knob - 4 - stretch;
                    double x = 2 + (phase * Travel);
                    var thumb = new Rect(x, 2, knob + stretch, knob);
                    var shadow = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
                    dc.DrawRoundedRectangle(shadow, null, new Rect(thumb.X, thumb.Y + 1.5, thumb.Width, thumb.Height), knob / 2, knob / 2);
                    dc.DrawRoundedRectangle(new SolidColorBrush(onKnob), null, thumb, knob / 2, knob / 2);
                    break;
                }

                case NavigationLook.Material:
                {
                    // An outlined track with a small thumb off, a filled track with a large thumb on.
                    Color fill = Mix(offTrack, on, phase);
                    double outline = 2 * (1 - phase);
                    if (outline > 0.05)
                    {
                        dc.DrawRoundedRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(border), outline), Inset(track, outline / 2), r - (outline / 2), r - (outline / 2));
                    }
                    else
                    {
                        dc.DrawRoundedRectangle(new SolidColorBrush(fill), null, track, r, r);
                    }

                    double knob = pressed ? 28 : 16 + (8 * phase);
                    Travel = w - h;
                    var center = new Point(r + (phase * Travel), r);
                    if (hot || pressed)
                    {
                        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(pressed ? (byte)0x1F : (byte)0x14, on.R, on.G, on.B)), null, center, 20, 20);
                    }

                    dc.DrawEllipse(new SolidColorBrush(Mix(border, onKnob, phase)), null, center, knob / 2, knob / 2);
                    break;
                }

                default:
                {
                    // Fluent: an outlined pill off, an accent pill on; the thumb grows on hover and stretches on press.
                    if (phase < 1)
                    {
                        dc.DrawRoundedRectangle(new SolidColorBrush(offTrack), new Pen(new SolidColorBrush(border), 1), Inset(track, 0.5), r - 0.5, r - 0.5);
                    }

                    if (phase > 0)
                    {
                        dc.PushOpacity(phase);
                        dc.DrawRoundedRectangle(new SolidColorBrush(on), null, track, r, r);
                        dc.Pop();
                    }

                    double knob = hot ? 14 : 12, stretch = pressed ? 3 : 0;
                    Travel = w - h;
                    var center = new Point(r + (phase * Travel), r);
                    var thumb = new Rect(center.X - (knob / 2) - (stretch * (1 - phase)), center.Y - (knob / 2), knob + stretch, knob);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Mix(offKnob, onKnob, phase)), null, thumb, knob / 2, knob / 2);
                    break;
                }
            }
        }

        private static Rect Inset(Rect r, double d) => new(r.X + d, r.Y + d, Math.Max(0, r.Width - (2 * d)), Math.Max(0, r.Height - (2 * d)));

        private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)(a.A + ((b.A - a.A) * t)), (byte)(a.R + ((b.R - a.R) * t)), (byte)(a.G + ((b.G - a.G) * t)), (byte)(a.B + ((b.B - a.B) * t)));
    }

    private sealed class ToggleSwitchAutomationPeer : ModernAutomationPeer, IToggleProvider
    {
        private readonly ToggleSwitch _owner;

        public ToggleSwitchAutomationPeer(ToggleSwitch owner)
            : base(owner, AutomationControlType.Button) => _owner = owner;

        public ToggleState ToggleState => _owner.IsOn ? ToggleState.On : ToggleState.Off;

        internal override string DefaultName => _owner.Header as string ?? (_owner.IsOn ? _owner.OnContent : _owner.OffContent) as string;

        internal override bool IncludeElementChildren => false;

        public void Toggle()
        {
            if (!_owner.IsEnabled)
            {
                throw new ElementNotEnabledException();
            }

            _owner.Toggle();
        }

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Toggle ? this : null;
    }
}
