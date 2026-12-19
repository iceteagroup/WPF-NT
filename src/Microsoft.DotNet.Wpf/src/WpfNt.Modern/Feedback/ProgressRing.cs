// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace System.Windows.Controls.Modern;

/// <summary>
/// A circular progress indicator: indeterminate (activity) or determinate (<see cref="Value"/> between
/// <see cref="Minimum"/> and <see cref="Maximum"/>), drawn in the look of the theme in use (a Fluent ring, Material 3's
/// circular indicator, the iOS activity indicator).
/// </summary>
/// <remarks>
/// 32 by 32 unless sized. It animates only while <see cref="IsActive"/>, loaded and visible, and stands still with
/// reduced motion (<see cref="Motion.IsReducedMotion"/>). Hidden while not active.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ProgressRing : FrameworkElement, IThemed
{
    /// <summary>Whether the ring is shown (and animates).</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(ProgressRing), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((ProgressRing)d).UpdateAnimation()));

    /// <summary>Whether the progress is unknown (an activity) rather than <see cref="Value"/>.</summary>
    public static readonly DependencyProperty IsIndeterminateProperty = DependencyProperty.Register(
        nameof(IsIndeterminate), typeof(bool), typeof(ProgressRing), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((ProgressRing)d).UpdateAnimation()));

    /// <summary>The progress (determinate).</summary>
    public static readonly DependencyProperty ValueProperty = RangeBase.ValueProperty.AddOwner(
        typeof(ProgressRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The progress at the start.</summary>
    public static readonly DependencyProperty MinimumProperty = RangeBase.MinimumProperty.AddOwner(
        typeof(ProgressRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The progress when done.</summary>
    public static readonly DependencyProperty MaximumProperty = RangeBase.MaximumProperty.AddOwner(
        typeof(ProgressRing), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    // 0..1, repeating: the animation's phase.
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(ProgressRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _animating;

    /// <summary>Initializes a new instance of the <see cref="ProgressRing"/> class.</summary>
    public ProgressRing()
    {
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateAnimation();
        Unloaded += (s, e) => UpdateAnimation();
        IsVisibleChanged += (s, e) => UpdateAnimation();
    }

    /// <summary>Gets or sets whether the ring is shown.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>Gets or sets whether the progress is unknown.</summary>
    public bool IsIndeterminate
    {
        get => (bool)GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    /// <summary>Gets or sets the progress.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Gets or sets the progress at the start.</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>Gets or sets the progress when done.</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>The fraction done (0..1, determinate).</summary>
    internal double Fraction => Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;

    /// <summary>Gets whether the indeterminate animation runs.</summary>
    internal bool IsAnimating => _animating;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsNaN(Width) ? 32 : Width, h = double.IsNaN(Height) ? 32 : Height;
        return new Size(Math.Min(w, availableSize.Width), Math.Min(h, availableSize.Height));
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (!IsActive)
        {
            return;
        }

        double size = Math.Min(RenderSize.Width, RenderSize.Height);
        if (size <= 0)
        {
            return;
        }

        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        double phase = (double)GetValue(PhaseProperty);
        NavigationLook look = NavigationTheme.Look(this);
        Color indicator = NavigationTheme.Accent(this, "ProgressRing.Indicator", "#2563EB", "#60A5FA");

        if (look == NavigationLook.Ios && IsIndeterminate)
        {
            // The activity indicator: 8 spokes, the brightest one going round.
            SolidColorBrush spoke = NavigationTheme.Brush(this, "ProgressRing.Spokes", "#8E8E93", "#98989F");
            double inner = size * 0.22, outer = size * 0.46, width = size * 0.09;
            int lead = (int)(phase * 8) % 8;
            for (int i = 0; i < 8; i++)
            {
                double angle = (i * 45 - 90) * Math.PI / 180;
                int behind = (lead - i + 8) % 8;
                var pen = new Pen(spoke, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.PushOpacity(Math.Max(0.25, 1 - (behind * 0.11)));
                dc.DrawLine(pen, new Point(center.X + (Math.Cos(angle) * inner), center.Y + (Math.Sin(angle) * inner)),
                    new Point(center.X + (Math.Cos(angle) * outer), center.Y + (Math.Sin(angle) * outer)));
                dc.Pop();
            }

            return;
        }

        double stroke = Math.Max(2, size * (look == NavigationLook.Material ? 0.1 : 0.09));
        double radius = (size - stroke) / 2;
        var indicatorPen = new Pen(new SolidColorBrush(indicator), stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (!IsIndeterminate)
        {
            var track = new Pen(NavigationTheme.Brush(this, "ProgressRing.Track", "#E5E7EB", "#2F3542"), stroke);
            dc.DrawEllipse(null, track, center, radius, radius);
            DrawArc(dc, indicatorPen, center, radius, -90, Fraction * 360);
            return;
        }

        // Indeterminate: an arc that grows and shrinks while the whole turns (still: a three-quarter arc).
        if (!_animating)
        {
            DrawArc(dc, indicatorPen, center, radius, -90, 270);
            return;
        }

        double cycle = phase * 2 % 1; // two growth cycles per turn
        double grow = cycle < 0.5 ? cycle * 2 : 2 - (cycle * 2);
        double sweep = 20 + (grow * 250);
        double start = (phase * 720) - 90 + (cycle >= 0.5 ? (1 - grow) * 250 : 0);
        DrawArc(dc, indicatorPen, center, radius, start, sweep);
    }

    private static void DrawArc(DrawingContext dc, Pen pen, Point center, double radius, double startDegrees, double sweepDegrees)
    {
        if (sweepDegrees <= 0)
        {
            return;
        }

        if (sweepDegrees >= 359.9)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        double a0 = startDegrees * Math.PI / 180, a1 = (startDegrees + sweepDegrees) * Math.PI / 180;
        var geometry = new StreamGeometry();
        using (StreamGeometryContext c = geometry.Open())
        {
            c.BeginFigure(new Point(center.X + (radius * Math.Cos(a0)), center.Y + (radius * Math.Sin(a0))), false, false);
            c.ArcTo(new Point(center.X + (radius * Math.Cos(a1)), center.Y + (radius * Math.Sin(a1))), new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    void IThemed.OnThemeChanged() => InvalidateVisual();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            InvalidateVisual();
        }
    }

    private void UpdateAnimation()
    {
        bool run = IsActive && IsIndeterminate && IsLoaded && IsVisible && !Motion.IsReducedMotion;
        if (run == _animating)
        {
            return;
        }

        _animating = run;
        if (run)
        {
            bool ios = NavigationTheme.Look(this) == NavigationLook.Ios;
            var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ios ? 800 : 1600)) { RepeatBehavior = RepeatBehavior.Forever };
            BeginAnimation(PhaseProperty, animation);
        }
        else
        {
            BeginAnimation(PhaseProperty, null);
        }

        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ProgressRingAutomationPeer(this);

    /// <summary>The peer: a progress bar; determinate, with its value (read-only).</summary>
    private sealed class ProgressRingAutomationPeer : ModernAutomationPeer, IRangeValueProvider
    {
        private readonly ProgressRing _ring;

        public ProgressRingAutomationPeer(ProgressRing owner)
            : base(owner, AutomationControlType.ProgressBar) => _ring = owner;

        internal override object GetOwnPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue && !_ring.IsIndeterminate ? this : null;

        internal override string DefaultItemStatus => _ring.IsActive ? (_ring.IsIndeterminate ? "Busy" : null) : null;

        double IRangeValueProvider.Value => _ring.Value;

        bool IRangeValueProvider.IsReadOnly => true;

        double IRangeValueProvider.Maximum => _ring.Maximum;

        double IRangeValueProvider.Minimum => _ring.Minimum;

        double IRangeValueProvider.LargeChange => 0;

        double IRangeValueProvider.SmallChange => 0;

        void IRangeValueProvider.SetValue(double value) => throw new InvalidOperationException("A progress ring's value is read-only.");
    }
}
