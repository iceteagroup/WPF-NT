// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Media;
using WpfNt.Windows.Controls;

namespace System.Windows.Controls.Modern;

/// <summary>How an <see cref="AutoLayout"/> distributes its children on the primary axis.</summary>
public enum AutoLayoutJustify
{
    /// <summary>One after the other, <see cref="AutoLayout.Spacing"/> apart.</summary>
    Stack,

    /// <summary>The first child at the start, the last at the end, the free space shared by the gaps (at least <see cref="AutoLayout.Spacing"/>).</summary>
    SpaceBetween,
}

/// <summary>An alignment on one axis of an <see cref="AutoLayout"/>.</summary>
public enum AutoLayoutAlignment
{
    /// <summary>At the start (top, or left; right in right-to-left).</summary>
    Start,

    /// <summary>Centered.</summary>
    Center,

    /// <summary>At the end.</summary>
    End,

    /// <summary>Filling the axis.</summary>
    Stretch,
}

/// <summary>How a child of an <see cref="AutoLayout"/> is sized on the primary axis.</summary>
public enum AutoLayoutSizing
{
    /// <summary>Its own size (or <see cref="AutoLayout.PrimaryLengthProperty"/>).</summary>
    Auto,

    /// <summary>A share of the space the other children and the gaps leave (as a star row or column).</summary>
    Stretch,
}

/// <summary>
/// A design-tool style auto-layout panel: children stacked on a primary axis with spacing, padding, distribution and
/// per-child sizing, drawn with a background, a border and rounded corners.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:AutoLayout Orientation="Horizontal" Spacing="8" Padding="12" CounterAxisAlignment="Center"
/// Background="White" CornerRadius="8"&gt;</c>. Children are stacked on <see cref="Orientation"/> (vertical by default)
/// <see cref="Spacing"/> apart, inside <see cref="Padding"/> and <see cref="BorderThickness"/>. On the primary axis a
/// child has its own size, a fixed one (<see cref="PrimaryLengthProperty"/>), or a share of what is left
/// (<see cref="PrimaryAlignmentProperty"/> <see cref="AutoLayoutSizing.Stretch"/>). The stack sits at
/// <see cref="PrimaryAxisAlignment"/> (<see cref="AutoLayoutAlignment.Stretch"/>: when no child stretches, every child
/// gets an equal share of the extra space); <see cref="Justify"/> <see cref="AutoLayoutJustify.SpaceBetween"/> spreads
/// the free space into the gaps instead. On the counter axis each child is placed by
/// <see cref="CounterAlignmentProperty"/>, else <see cref="CounterAxisAlignment"/> (stretch by default), or has a
/// fixed size (<see cref="CounterLengthProperty"/>).
/// </para>
/// <para>
/// Collapsed children take no space and no spacing. A child with <see cref="IsIndependentLayoutProperty"/> is not
/// stacked: it is placed over the content box by its own alignments and margin (as in a single grid cell).
/// <c>m:Layout.ClipToCornerRadius="True"</c> clips the children to the rounded corners. Layout rounding is on.
/// Right-to-left: a horizontal stack starts at the right, as every WPF panel.
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class AutoLayout : Panel
{
    /// <summary>The primary axis.</summary>
    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(AutoLayout),
        new FrameworkPropertyMetadata(Orientation.Vertical, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The gap between stacked children.</summary>
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(AutoLayout),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure), IsValidLength);

    /// <summary>The space between the border and the children.</summary>
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(
        nameof(Padding), typeof(Thickness), typeof(AutoLayout),
        new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The distribution on the primary axis.</summary>
    public static readonly DependencyProperty JustifyProperty = DependencyProperty.Register(
        nameof(Justify), typeof(AutoLayoutJustify), typeof(AutoLayout),
        new FrameworkPropertyMetadata(AutoLayoutJustify.Stack, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Where the stack sits on the primary axis.</summary>
    public static readonly DependencyProperty PrimaryAxisAlignmentProperty = DependencyProperty.Register(
        nameof(PrimaryAxisAlignment), typeof(AutoLayoutAlignment), typeof(AutoLayout),
        new FrameworkPropertyMetadata(AutoLayoutAlignment.Start, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>The default alignment of the children on the counter axis.</summary>
    public static readonly DependencyProperty CounterAxisAlignmentProperty = DependencyProperty.Register(
        nameof(CounterAxisAlignment), typeof(AutoLayoutAlignment), typeof(AutoLayout),
        new FrameworkPropertyMetadata(AutoLayoutAlignment.Stretch, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The border's brush.</summary>
    public static readonly DependencyProperty BorderBrushProperty = Border.BorderBrushProperty.AddOwner(
        typeof(AutoLayout), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The border's thickness (inside the panel, around the padding).</summary>
    public static readonly DependencyProperty BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner(
        typeof(AutoLayout), new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The corners' radii of the background and border (and of the clip, with <c>m:Layout.ClipToCornerRadius</c>).</summary>
    public static readonly DependencyProperty CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner(
        typeof(AutoLayout), new FrameworkPropertyMetadata(default(CornerRadius), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>A child's sizing on the primary axis.</summary>
    public static readonly DependencyProperty PrimaryAlignmentProperty = DependencyProperty.RegisterAttached(
        "PrimaryAlignment", typeof(AutoLayoutSizing), typeof(AutoLayout),
        new FrameworkPropertyMetadata(AutoLayoutSizing.Auto, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>A child's alignment on the counter axis (null: the panel's <see cref="CounterAxisAlignment"/>).</summary>
    public static readonly DependencyProperty CounterAlignmentProperty = DependencyProperty.RegisterAttached(
        "CounterAlignment", typeof(AutoLayoutAlignment?), typeof(AutoLayout),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>A child's fixed size on the primary axis (NaN: none).</summary>
    public static readonly DependencyProperty PrimaryLengthProperty = DependencyProperty.RegisterAttached(
        "PrimaryLength", typeof(double), typeof(AutoLayout),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsParentMeasure), IsValidOptionalLength);

    /// <summary>A child's fixed size on the counter axis (NaN: none).</summary>
    public static readonly DependencyProperty CounterLengthProperty = DependencyProperty.RegisterAttached(
        "CounterLength", typeof(double), typeof(AutoLayout),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsParentMeasure), IsValidOptionalLength);

    /// <summary>Whether a child is placed over the panel by its own alignments instead of being stacked.</summary>
    public static readonly DependencyProperty IsIndependentLayoutProperty = DependencyProperty.RegisterAttached(
        "IsIndependentLayout", typeof(bool), typeof(AutoLayout),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Initializes a new instance of the <see cref="AutoLayout"/> class.</summary>
    public AutoLayout()
    {
        SetCurrentValue(UseLayoutRoundingProperty, true);
    }

    /// <summary>Gets or sets the primary axis.</summary>
    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Gets or sets the gap between stacked children.</summary>
    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Gets or sets the space between the border and the children.</summary>
    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>Gets or sets the distribution on the primary axis.</summary>
    public AutoLayoutJustify Justify
    {
        get => (AutoLayoutJustify)GetValue(JustifyProperty);
        set => SetValue(JustifyProperty, value);
    }

    /// <summary>Gets or sets where the stack sits on the primary axis.</summary>
    public AutoLayoutAlignment PrimaryAxisAlignment
    {
        get => (AutoLayoutAlignment)GetValue(PrimaryAxisAlignmentProperty);
        set => SetValue(PrimaryAxisAlignmentProperty, value);
    }

    /// <summary>Gets or sets the default alignment of the children on the counter axis.</summary>
    public AutoLayoutAlignment CounterAxisAlignment
    {
        get => (AutoLayoutAlignment)GetValue(CounterAxisAlignmentProperty);
        set => SetValue(CounterAxisAlignmentProperty, value);
    }

    /// <summary>Gets or sets the border's brush.</summary>
    public Brush BorderBrush
    {
        get => (Brush)GetValue(BorderBrushProperty);
        set => SetValue(BorderBrushProperty, value);
    }

    /// <summary>Gets or sets the border's thickness.</summary>
    public Thickness BorderThickness
    {
        get => (Thickness)GetValue(BorderThicknessProperty);
        set => SetValue(BorderThicknessProperty, value);
    }

    /// <summary>Gets or sets the corners' radii.</summary>
    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>Gets <see cref="PrimaryAlignmentProperty"/>.</summary>
    public static AutoLayoutSizing GetPrimaryAlignment(UIElement element) => (AutoLayoutSizing)Checked(element).GetValue(PrimaryAlignmentProperty);

    /// <summary>Sets <see cref="PrimaryAlignmentProperty"/>.</summary>
    public static void SetPrimaryAlignment(UIElement element, AutoLayoutSizing value) => Checked(element).SetValue(PrimaryAlignmentProperty, value);

    /// <summary>Gets <see cref="CounterAlignmentProperty"/>.</summary>
    public static AutoLayoutAlignment? GetCounterAlignment(UIElement element) => (AutoLayoutAlignment?)Checked(element).GetValue(CounterAlignmentProperty);

    /// <summary>Sets <see cref="CounterAlignmentProperty"/>.</summary>
    public static void SetCounterAlignment(UIElement element, AutoLayoutAlignment? value) => Checked(element).SetValue(CounterAlignmentProperty, value);

    /// <summary>Gets <see cref="PrimaryLengthProperty"/>.</summary>
    public static double GetPrimaryLength(UIElement element) => (double)Checked(element).GetValue(PrimaryLengthProperty);

    /// <summary>Sets <see cref="PrimaryLengthProperty"/>.</summary>
    public static void SetPrimaryLength(UIElement element, double value) => Checked(element).SetValue(PrimaryLengthProperty, value);

    /// <summary>Gets <see cref="CounterLengthProperty"/>.</summary>
    public static double GetCounterLength(UIElement element) => (double)Checked(element).GetValue(CounterLengthProperty);

    /// <summary>Sets <see cref="CounterLengthProperty"/>.</summary>
    public static void SetCounterLength(UIElement element, double value) => Checked(element).SetValue(CounterLengthProperty, value);

    /// <summary>Gets <see cref="IsIndependentLayoutProperty"/>.</summary>
    public static bool GetIsIndependentLayout(UIElement element) => (bool)Checked(element).GetValue(IsIndependentLayoutProperty);

    /// <summary>Sets <see cref="IsIndependentLayoutProperty"/>.</summary>
    public static void SetIsIndependentLayout(UIElement element, bool value) => Checked(element).SetValue(IsIndependentLayoutProperty, value);

    private static UIElement Checked(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element;
    }

    private static bool IsValidLength(object value) => value is double d && d >= 0 && !double.IsInfinity(d);

    private static bool IsValidOptionalLength(object value) => value is double d && (double.IsNaN(d) || (d >= 0 && !double.IsInfinity(d)));

    private static Size Deflate(Size size, Thickness t) =>
        new Size(Math.Max(0, size.Width - t.Left - t.Right), Math.Max(0, size.Height - t.Top - t.Bottom));

    private static Size Inflate(Size size, Thickness t) => new Size(size.Width + t.Left + t.Right, size.Height + t.Top + t.Bottom);

    private static Rect Offset(Rect rect, Thickness t)
    {
        rect.X += t.Left;
        rect.Y += t.Top;
        return rect;
    }

    // The rounded outline of a box (radii capped to half its shorter side).
    private static Geometry CornerClip(Size size, CornerRadius r) =>
        ModernDraw.RoundedRect(new Rect(size), r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft);

    private bool Horizontal => Orientation == Orientation.Horizontal;

    // Primary (U) and counter (V) components of a size.
    private double U(Size s) => Horizontal ? s.Width : s.Height;

    private double V(Size s) => Horizontal ? s.Height : s.Width;

    private Size UV(double u, double v) => Horizontal ? new Size(u, v) : new Size(v, u);

    private static bool IsStacked(UIElement child) => child != null && child.Visibility != Visibility.Collapsed && !GetIsIndependentLayout(child);

    private Thickness Inset()
    {
        Thickness p = Padding, b = BorderThickness;
        return new Thickness(p.Left + b.Left, p.Top + b.Top, p.Right + b.Right, p.Bottom + b.Bottom);
    }

    private AutoLayoutAlignment CounterFor(UIElement child) => GetCounterAlignment(child) ?? CounterAxisAlignment;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        Thickness inset = Inset();
        Size inner = Deflate(availableSize, inset);
        double innerU = U(inner), innerV = V(inner);
        double spacing = Spacing;

        // Auto children first (their size), then the stretching ones share what is left.
        double usedU = 0, maxV = 0;
        int stacked = 0, stretching = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsStacked(child))
            {
                continue;
            }

            stacked++;
            if (GetPrimaryAlignment(child) == AutoLayoutSizing.Stretch && double.IsNaN(GetPrimaryLength(child)))
            {
                stretching++;
                continue;
            }

            double fixedU = GetPrimaryLength(child), fixedV = GetCounterLength(child);
            child.Measure(UV(double.IsNaN(fixedU) ? double.PositiveInfinity : fixedU, double.IsNaN(fixedV) ? innerV : fixedV));
            usedU += double.IsNaN(fixedU) ? U(child.DesiredSize) : fixedU;
            maxV = Math.Max(maxV, double.IsNaN(fixedV) ? V(child.DesiredSize) : fixedV);
        }

        double gaps = stacked > 1 ? spacing * (stacked - 1) : 0;
        double share = stretching > 0 && !double.IsInfinity(innerU) ? Math.Max(0, innerU - usedU - gaps) / stretching : double.PositiveInfinity;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsStacked(child) || GetPrimaryAlignment(child) != AutoLayoutSizing.Stretch || !double.IsNaN(GetPrimaryLength(child)))
            {
                continue;
            }

            double fixedV = GetCounterLength(child);
            child.Measure(UV(share, double.IsNaN(fixedV) ? innerV : fixedV));
            usedU += double.IsInfinity(share) ? U(child.DesiredSize) : Math.Min(share, U(child.DesiredSize));
            maxV = Math.Max(maxV, double.IsNaN(fixedV) ? V(child.DesiredSize) : fixedV);
        }

        // Independent children: over the content box, they add to the counter size only through their own size.
        Size independentMax = default;
        foreach (UIElement child in InternalChildren)
        {
            if (child == null || child.Visibility == Visibility.Collapsed || !GetIsIndependentLayout(child))
            {
                continue;
            }

            child.Measure(inner);
            independentMax = new Size(Math.Max(independentMax.Width, child.DesiredSize.Width), Math.Max(independentMax.Height, child.DesiredSize.Height));
        }

        Size stack = UV(usedU + gaps, maxV);
        Size content = new Size(Math.Max(stack.Width, independentMax.Width), Math.Max(stack.Height, independentMax.Height));
        return Inflate(content, inset);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        Thickness inset = Inset();
        Size inner = Deflate(finalSize, inset);
        double innerU = U(inner), innerV = V(inner);
        double spacing = Spacing;

        // Sizes on the primary axis.
        var children = new List<UIElement>();
        var sizes = new List<double>();
        double usedU = 0;
        int stretching = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsStacked(child))
            {
                continue;
            }

            children.Add(child);
            double fixedU = GetPrimaryLength(child);
            if (!double.IsNaN(fixedU))
            {
                sizes.Add(fixedU);
                usedU += fixedU;
            }
            else if (GetPrimaryAlignment(child) == AutoLayoutSizing.Stretch)
            {
                sizes.Add(double.NaN);
                stretching++;
            }
            else
            {
                sizes.Add(U(child.DesiredSize));
                usedU += U(child.DesiredSize);
            }
        }

        int count = children.Count;
        double gaps = count > 1 ? spacing * (count - 1) : 0;
        double free = Math.Max(0, innerU - usedU - gaps);
        if (stretching > 0)
        {
            double share = free / stretching;
            for (int i = 0; i < count; i++)
            {
                if (double.IsNaN(sizes[i]))
                {
                    sizes[i] = share;
                }
            }

            free = 0;
        }
        else if (PrimaryAxisAlignment == AutoLayoutAlignment.Stretch && Justify == AutoLayoutJustify.Stack && count > 0)
        {
            double extra = free / count;
            for (int i = 0; i < count; i++)
            {
                sizes[i] += extra;
            }

            free = 0;
        }

        double gap = spacing;
        double start = 0;
        if (Justify == AutoLayoutJustify.SpaceBetween && count > 1)
        {
            gap = spacing + (free / (count - 1));
        }
        else
        {
            start = PrimaryAxisAlignment switch
            {
                AutoLayoutAlignment.Center => free / 2,
                AutoLayoutAlignment.End => free,
                _ => 0,
            };
        }

        double u = start;
        for (int i = 0; i < count; i++)
        {
            UIElement child = children[i];
            double childV = GetCounterLength(child);
            double slotV = double.IsNaN(childV) ? (CounterFor(child) == AutoLayoutAlignment.Stretch ? innerV : Math.Min(innerV, V(child.DesiredSize))) : childV;
            double v = CounterFor(child) switch
            {
                AutoLayoutAlignment.Center => (innerV - slotV) / 2,
                AutoLayoutAlignment.End => innerV - slotV,
                _ => 0,
            };
            Rect rect = Horizontal ? new Rect(u, v, sizes[i], slotV) : new Rect(v, u, slotV, sizes[i]);
            child.Arrange(Offset(rect, inset));
            u += sizes[i] + gap;
        }

        foreach (UIElement child in InternalChildren)
        {
            if (child != null && child.Visibility != Visibility.Collapsed && GetIsIndependentLayout(child))
            {
                child.Arrange(Offset(new Rect(inner), inset));
            }
        }

        return finalSize;
    }

    /// <inheritdoc />
    protected override Geometry GetLayoutClip(Size layoutSlotSize)
    {
        Geometry clip = base.GetLayoutClip(layoutSlotSize);
        if (!Layout.GetClipToCornerRadius(this))
        {
            return clip;
        }

        Geometry corners = CornerClip(RenderSize, CornerRadius);
        return clip == null ? corners : Geometry.Combine(clip, corners, GeometryCombineMode.Intersect, null);
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Size size = RenderSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        Brush background = Background, border = BorderBrush;
        Thickness t = BorderThickness;
        CornerRadius r = CornerRadius;
        Geometry outer = CornerClip(size, r);
        bool hasBorder = border != null && (t.Left > 0 || t.Top > 0 || t.Right > 0 || t.Bottom > 0);
        if (!hasBorder)
        {
            if (background != null)
            {
                dc.DrawGeometry(background, null, outer);
            }

            return;
        }

        var innerRect = new Rect(t.Left, t.Top, Math.Max(0, size.Width - t.Left - t.Right), Math.Max(0, size.Height - t.Top - t.Bottom));
        var innerRadius = new CornerRadius(
            Math.Max(0, r.TopLeft - Math.Max(t.Left, t.Top)), Math.Max(0, r.TopRight - Math.Max(t.Right, t.Top)),
            Math.Max(0, r.BottomRight - Math.Max(t.Right, t.Bottom)), Math.Max(0, r.BottomLeft - Math.Max(t.Left, t.Bottom)));
        var inner = new TranslateTransform(innerRect.X, innerRect.Y);
        Geometry innerGeometry = CornerClip(innerRect.Size, innerRadius).Clone();
        innerGeometry.Transform = inner;
        innerGeometry.Freeze();
        if (background != null)
        {
            dc.DrawGeometry(background, null, innerGeometry);
        }

        dc.DrawGeometry(border, null, Geometry.Combine(outer, innerGeometry, GeometryCombineMode.Exclude, null));
    }
}
