// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Markup;

namespace System.Windows.Controls;

/// <summary>The direction an animation plays its iterations in (CSS <c>animation-direction</c>).</summary>
public enum MotionDirection
{
    /// <summary>Every iteration from the first keyframe to the last.</summary>
    Normal,

    /// <summary>Every iteration from the last keyframe to the first (easings reversed too).</summary>
    Reverse,

    /// <summary>Forwards, then backwards, and so on.</summary>
    Alternate,

    /// <summary>Backwards, then forwards, and so on.</summary>
    AlternateReverse,
}

/// <summary>Whether an animation's values apply before it starts and after it ends (CSS <c>animation-fill-mode</c>).</summary>
public enum MotionFill
{
    /// <summary>Only while it plays.</summary>
    None,

    /// <summary>The last value played stays after the end.</summary>
    Forwards,

    /// <summary>The first value applies during the delay.</summary>
    Backwards,

    /// <summary>Both.</summary>
    Both,
}

/// <summary>When <see cref="Motion.AnimationProperty"/> runs.</summary>
public enum MotionTrigger
{
    /// <summary>When the element is loaded (and each time it is loaded again).</summary>
    Loaded,

    /// <summary>Before the element leaves: as an exit (<see cref="Motion.ExitProperty"/>).</summary>
    Unloaded,

    /// <summary>When the element becomes visible after being hidden or collapsed.</summary>
    Visible,

    /// <summary>Before the element is hidden or collapsed (it stays visible while the animation runs).</summary>
    Hidden,

    /// <summary>While the pointer is over the element.</summary>
    Hover,

    /// <summary>While the element is pressed (left button or touch).</summary>
    Press,

    /// <summary>While the element or one of its descendants has the keyboard focus.</summary>
    Focus,

    /// <summary>Only from code: <c>element.Motion().Play()</c>.</summary>
    Manual,
}

/// <summary>How a run of an animation ended (the result of <see cref="MotionExtensions.AnimateAsync(FrameworkElement, MotionAnimation)"/>).</summary>
public enum MotionResult
{
    /// <summary>It played to its end.</summary>
    Completed,

    /// <summary>It was stopped, or replaced by another animation of the element, before its end.</summary>
    Stopped,

    /// <summary>It did not play: the user asked for reduced motion (the end state was applied at once, if it has one).</summary>
    Skipped,
}

/// <summary>
/// A keyframe animation of <see cref="Motion"/> (CSS <c>@keyframes</c> plus the <c>animation-*</c> timing): keyframes
/// over the render transform, opacity and blur of an element, a <see cref="Duration"/>, <see cref="Delay"/>,
/// <see cref="Easing"/> (per keyframe segment, as CSS), <see cref="Iterations"/>, <see cref="Direction"/> and
/// <see cref="Fill"/>. A Freezable: frozen animations (the presets, animations parsed from the shorthand) are shared
/// between elements, and each is compiled once to WPF key-frame animations. The keyframes are the XAML content.
/// Written as the CSS shorthand in XAML attributes: <c>"fade-in-up 400ms ease-out"</c> (see <see cref="Parse"/>).
/// </summary>
[ContentProperty(nameof(Keyframes))]
[TypeConverter(typeof(MotionAnimationConverter))]
public sealed class MotionAnimation : Freezable
{
    /// <summary>Identifies <see cref="Keyframes"/>.</summary>
    public static readonly DependencyProperty KeyframesProperty = DependencyProperty.Register(nameof(Keyframes), typeof(MotionKeyframeCollection), typeof(MotionAnimation),
        new PropertyMetadata(null));

    /// <summary>Identifies <see cref="Name"/>.</summary>
    public static readonly DependencyProperty NameProperty = DependencyProperty.Register(nameof(Name), typeof(string), typeof(MotionAnimation), new PropertyMetadata(null));

    /// <summary>Identifies <see cref="Duration"/>.</summary>
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(nameof(Duration), typeof(TimeSpan), typeof(MotionAnimation),
        new PropertyMetadata(TimeSpan.FromMilliseconds(300)), v => v is TimeSpan t && t >= TimeSpan.Zero);

    /// <summary>Identifies <see cref="Delay"/>.</summary>
    public static readonly DependencyProperty DelayProperty = DependencyProperty.Register(nameof(Delay), typeof(TimeSpan), typeof(MotionAnimation),
        new PropertyMetadata(TimeSpan.Zero), v => v is TimeSpan t && t >= TimeSpan.Zero);

    /// <summary>Identifies <see cref="Easing"/>.</summary>
    public static readonly DependencyProperty EasingProperty = DependencyProperty.Register(nameof(Easing), typeof(MotionEasing), typeof(MotionAnimation),
        new PropertyMetadata(MotionEasing.Ease));

    /// <summary>Identifies <see cref="Iterations"/>.</summary>
    public static readonly DependencyProperty IterationsProperty = DependencyProperty.Register(nameof(Iterations), typeof(double), typeof(MotionAnimation),
        new PropertyMetadata(1.0), v => v is double d && d > 0);

    /// <summary>Identifies <see cref="Direction"/>.</summary>
    public static readonly DependencyProperty DirectionProperty = DependencyProperty.Register(nameof(Direction), typeof(MotionDirection), typeof(MotionAnimation),
        new PropertyMetadata(MotionDirection.Normal), v => v is MotionDirection d && Enum.IsDefined(d));

    /// <summary>Identifies <see cref="Fill"/>.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(MotionFill), typeof(MotionAnimation),
        new PropertyMetadata(MotionFill.None), v => v is MotionFill f && Enum.IsDefined(f));

    /// <summary>Identifies <see cref="IsAttention"/>.</summary>
    public static readonly DependencyProperty IsAttentionProperty = DependencyProperty.Register(nameof(IsAttention), typeof(bool), typeof(MotionAnimation), new PropertyMetadata(false));

    /// <summary>Identifies <see cref="TransformOrigin"/>.</summary>
    public static readonly DependencyProperty TransformOriginProperty = DependencyProperty.Register(nameof(TransformOrigin), typeof(Point?), typeof(MotionAnimation), new PropertyMetadata(null));

    /// <summary>Identifies <see cref="Perspective"/>.</summary>
    public static readonly DependencyProperty PerspectiveProperty = DependencyProperty.Register(nameof(Perspective), typeof(double), typeof(MotionAnimation),
        new PropertyMetadata(400.0), v => v is double d && d > 0 && !double.IsInfinity(d));

    /// <summary>Identifies <see cref="BackfaceVisible"/>.</summary>
    public static readonly DependencyProperty BackfaceVisibleProperty = DependencyProperty.Register(nameof(BackfaceVisible), typeof(bool), typeof(MotionAnimation), new PropertyMetadata(false));

    /// <summary>Creates an empty animation.</summary>
    public MotionAnimation() => SetValue(KeyframesProperty, new MotionKeyframeCollection());

    /// <summary>Gets the keyframes.</summary>
    public MotionKeyframeCollection Keyframes => (MotionKeyframeCollection)GetValue(KeyframesProperty);

    /// <summary>Gets or sets the name (the preset's name, for diagnostics).</summary>
    public string Name
    {
        get => (string)GetValue(NameProperty);
        set => SetValue(NameProperty, value);
    }

    /// <summary>Gets or sets the duration of one iteration (300 ms; <c>400ms</c>, <c>1s</c> or a TimeSpan in XAML).</summary>
    [TypeConverter(typeof(MotionTimeConverter))]
    public TimeSpan Duration
    {
        get => (TimeSpan)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    /// <summary>Gets or sets the time before the first iteration.</summary>
    [TypeConverter(typeof(MotionTimeConverter))]
    public TimeSpan Delay
    {
        get => (TimeSpan)GetValue(DelayProperty);
        set => SetValue(DelayProperty, value);
    }

    /// <summary>Gets or sets the easing of every keyframe segment that has none of its own (CSS <c>ease</c>).</summary>
    public MotionEasing Easing
    {
        get => (MotionEasing)GetValue(EasingProperty);
        set => SetValue(EasingProperty, value);
    }

    /// <summary>
    /// Gets or sets the number of iterations (1; may be fractional; <see cref="double.PositiveInfinity"/> repeats
    /// forever, <c>infinite</c> in the shorthand).
    /// </summary>
    [TypeConverter(typeof(MotionIterationsConverter))]
    public double Iterations
    {
        get => (double)GetValue(IterationsProperty);
        set => SetValue(IterationsProperty, value);
    }

    /// <summary>Gets or sets the direction.</summary>
    public MotionDirection Direction
    {
        get => (MotionDirection)GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    /// <summary>Gets or sets the fill mode (CSS default: none).</summary>
    public MotionFill Fill
    {
        get => (MotionFill)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the animation is an attention seeker (pulse, shake, ...): with reduced motion it does not
    /// run at all. Other animations are reduced to a short fade, or to their end state.
    /// </summary>
    public bool IsAttention
    {
        get => (bool)GetValue(IsAttentionProperty);
        set => SetValue(IsAttentionProperty, value);
    }

    /// <summary>
    /// Gets or sets the origin of the scale, rotation and skew, relative to the element's size (null: the element's
    /// <see cref="Motion.TransformOriginProperty"/>; <c>bounce</c> uses 0.5,1, the bottom center).
    /// </summary>
    public Point? TransformOrigin
    {
        get => (Point?)GetValue(TransformOriginProperty);
        set => SetValue(TransformOriginProperty, value);
    }

    /// <summary>
    /// Gets or sets the distance of the eye from the element's plane for <see cref="MotionKeyframe.RotateX"/> and
    /// <see cref="MotionKeyframe.RotateY"/> (CSS <c>perspective()</c>; 400, as animate.css).
    /// </summary>
    public double Perspective
    {
        get => (double)GetValue(PerspectiveProperty);
        set => SetValue(PerspectiveProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the element shows (mirrored) while a 3D rotation turns its back to the viewer (CSS
    /// <c>backface-visibility</c>; false: hidden; <c>flip-x</c> and <c>flip-y</c> show it, as animate.css).
    /// </summary>
    public bool BackfaceVisible
    {
        get => (bool)GetValue(BackfaceVisibleProperty);
        set => SetValue(BackfaceVisibleProperty, value);
    }

    /// <summary>Gets whether the animation repeats forever.</summary>
    public bool IsInfinite => double.IsPositiveInfinity(Iterations);

    /// <summary>Gets the whole length: delay plus every iteration (<see cref="TimeSpan.MaxValue"/> when infinite).</summary>
    public TimeSpan TotalDuration => IsInfinite ? TimeSpan.MaxValue : Delay + TimeSpan.FromTicks((long)(Duration.Ticks * Iterations));

    /// <summary>Adds a keyframe (fluent, for code).</summary>
    public MotionAnimation Add(MotionKeyframe keyframe)
    {
        Keyframes.Add(keyframe);
        return this;
    }

    /// <inheritdoc/>
    public new MotionAnimation Clone() => (MotionAnimation)base.Clone();

    /// <summary>A frozen copy with other timing (the keyframes are shared).</summary>
    public MotionAnimation With(TimeSpan? duration = null, MotionEasing easing = null, TimeSpan? delay = null, double? iterations = null,
        MotionDirection? direction = null, MotionFill? fill = null)
    {
        MotionAnimation copy = Clone();
        if (duration is { } d)
        {
            copy.Duration = d;
        }

        if (easing is not null)
        {
            copy.Easing = easing;
        }

        if (delay is { } l)
        {
            copy.Delay = l;
        }

        if (iterations is { } i)
        {
            copy.Iterations = i;
        }

        if (direction is { } r)
        {
            copy.Direction = r;
        }

        if (fill is { } f)
        {
            copy.Fill = f;
        }

        copy.Freeze();
        return copy;
    }

    /// <summary>
    /// Parses the Motion shorthand (CSS <c>animation</c>): <c>name duration easing delay iterations direction fill</c>
    /// in any order, as CSS: the first time is the duration, the second the delay. The name is a preset
    /// (<see cref="MotionPresets"/>). Examples: <c>fade-in-up 400ms ease-out</c>, <c>pulse 600ms infinite</c>,
    /// <c>spin 1s linear infinite</c>, <c>pop 300ms cubic-bezier(.2,.9,.3,1.4) 100ms both</c>, <c>shake 2</c>.
    /// The result is frozen.
    /// </summary>
    public static MotionAnimation Parse(string text) => MotionShorthand.Parse(text);

    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new MotionAnimation();

    /// <inheritdoc/>
    public override string ToString() => MotionShorthand.Format(this);
}

/// <summary>Converts a CSS time (<c>400ms</c>, <c>1.5s</c>) or a TimeSpan (<c>0:0:0.4</c>) to a <see cref="TimeSpan"/>.</summary>
public sealed class MotionTimeConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) => value is string s
        ? MotionShorthand.TryParseTime(s.Trim(), out TimeSpan time) ? time : TimeSpan.Parse(s, CultureInfo.InvariantCulture)
        : base.ConvertFrom(context, culture, value);
}

/// <summary>Converts <c>3</c>, <c>2.5</c> or <c>infinite</c> to an iteration count.</summary>
public sealed class MotionIterationsConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string s)
        {
            s = s.Trim();
            if (s.Equals("infinite", StringComparison.OrdinalIgnoreCase) || s.Equals("forever", StringComparison.OrdinalIgnoreCase))
            {
                return double.PositiveInfinity;
            }

            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        return base.ConvertFrom(context, culture, value);
    }
}

/// <summary>Converts the Motion shorthand (<see cref="MotionAnimation.Parse"/>) to a <see cref="MotionAnimation"/> (XAML).</summary>
public sealed class MotionAnimationConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) =>
        value is string s ? MotionAnimation.Parse(s) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType) =>
        destinationType == typeof(string) && value is MotionAnimation animation ? animation.ToString() : base.ConvertTo(context, culture, value, destinationType);
}
