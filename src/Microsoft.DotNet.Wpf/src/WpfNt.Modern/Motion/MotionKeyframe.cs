// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;

namespace System.Windows.Controls;

/// <summary>
/// A translation of <see cref="Motion"/>: device-independent pixels, or a percentage of the element's own size
/// (CSS <c>translateX(-100%)</c>), resolved from <c>ActualWidth</c>/<c>ActualHeight</c> when the animation starts.
/// Written <c>20</c>, <c>-100%</c> in XAML.
/// </summary>
[TypeConverter(typeof(MotionLengthConverter))]
public readonly struct MotionLength : IEquatable<MotionLength>
{
    /// <summary>Creates a length.</summary>
    public MotionLength(double value, bool isPercent = false)
    {
        Value = value;
        IsPercent = isPercent;
    }

    /// <summary>Gets the pixels or the percentage.</summary>
    public double Value { get; }

    /// <summary>Gets whether <see cref="Value"/> is a percentage of the element's size.</summary>
    public bool IsPercent { get; }

    /// <summary>A percentage of the element's size.</summary>
    public static MotionLength Percent(double percent) => new(percent, true);

    /// <summary>Pixels.</summary>
    public static implicit operator MotionLength(double pixels) => new(pixels);

    /// <summary>Resolves the length against a size (<see cref="IsPercent"/>).</summary>
    public double Resolve(double size) => IsPercent ? Value * size / 100 : Value;

    /// <inheritdoc/>
    public bool Equals(MotionLength other) => Value.Equals(other.Value) && IsPercent == other.IsPercent;

    /// <inheritdoc/>
    public override bool Equals(object obj) => obj is MotionLength other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Value, IsPercent);

    /// <summary>Equality.</summary>
    public static bool operator ==(MotionLength a, MotionLength b) => a.Equals(b);

    /// <summary>Inequality.</summary>
    public static bool operator !=(MotionLength a, MotionLength b) => !a.Equals(b);

    /// <inheritdoc/>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture) + (IsPercent ? "%" : string.Empty);

    /// <summary>Parses <c>20</c>, <c>20px</c> or <c>-100%</c>.</summary>
    public static MotionLength Parse(string text)
    {
        string s = (text ?? string.Empty).Trim();
        bool percent = s.EndsWith('%');
        if (percent)
        {
            s = s[..^1];
        }
        else if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^2];
        }

        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new FormatException($"'{text}' is not a Motion length (20, 20px, -100%).");
        }

        return new MotionLength(value, percent);
    }
}

/// <summary>Converts <c>20</c>, <c>20px</c>, <c>-100%</c> to <see cref="MotionLength"/> (XAML).</summary>
public sealed class MotionLengthConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || sourceType == typeof(double) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) => value switch
    {
        string s => MotionLength.Parse(s),
        double d => new MotionLength(d),
        _ => base.ConvertFrom(context, culture, value),
    };

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType) =>
        destinationType == typeof(string) && value is MotionLength length ? length.ToString() : base.ConvertTo(context, culture, value, destinationType);
}

/// <summary>
/// A keyframe of a <see cref="MotionAnimation"/> (CSS <c>@keyframes</c> entry): its offset <see cref="At"/> (0 to 1)
/// and the channels it sets. Channels left null are not part of the keyframe: like CSS, a channel is interpolated
/// between the keyframes that set it, and where no keyframe at 0 or 1 sets it the element's own value is used.
/// <see cref="Easing"/> times the segment that starts at this keyframe (the animation's easing when null).
/// </summary>
public sealed class MotionKeyframe : Freezable
{
    /// <summary>Identifies <see cref="At"/>.</summary>
    public static readonly DependencyProperty AtProperty = DependencyProperty.Register(nameof(At), typeof(double), typeof(MotionKeyframe),
        new PropertyMetadata(0.0), v => v is double d && d >= 0 && d <= 1);

    /// <summary>Identifies <see cref="Opacity"/>.</summary>
    public static readonly DependencyProperty OpacityProperty = Channel(nameof(Opacity), typeof(double?));

    /// <summary>Identifies <see cref="X"/>.</summary>
    public static readonly DependencyProperty XProperty = Channel(nameof(X), typeof(MotionLength?));

    /// <summary>Identifies <see cref="Y"/>.</summary>
    public static readonly DependencyProperty YProperty = Channel(nameof(Y), typeof(MotionLength?));

    /// <summary>Identifies <see cref="Scale"/>.</summary>
    public static readonly DependencyProperty ScaleProperty = Channel(nameof(Scale), typeof(double?));

    /// <summary>Identifies <see cref="ScaleX"/>.</summary>
    public static readonly DependencyProperty ScaleXProperty = Channel(nameof(ScaleX), typeof(double?));

    /// <summary>Identifies <see cref="ScaleY"/>.</summary>
    public static readonly DependencyProperty ScaleYProperty = Channel(nameof(ScaleY), typeof(double?));

    /// <summary>Identifies <see cref="Rotate"/>.</summary>
    public static readonly DependencyProperty RotateProperty = Channel(nameof(Rotate), typeof(double?));

    /// <summary>Identifies <see cref="SkewX"/>.</summary>
    public static readonly DependencyProperty SkewXProperty = Channel(nameof(SkewX), typeof(double?));

    /// <summary>Identifies <see cref="SkewY"/>.</summary>
    public static readonly DependencyProperty SkewYProperty = Channel(nameof(SkewY), typeof(double?));

    /// <summary>Identifies <see cref="Blur"/>.</summary>
    public static readonly DependencyProperty BlurProperty = Channel(nameof(Blur), typeof(double?));

    /// <summary>Identifies <see cref="RotateX"/>.</summary>
    public static readonly DependencyProperty RotateXProperty = Channel(nameof(RotateX), typeof(double?));

    /// <summary>Identifies <see cref="RotateY"/>.</summary>
    public static readonly DependencyProperty RotateYProperty = Channel(nameof(RotateY), typeof(double?));

    /// <summary>Identifies <see cref="Easing"/>.</summary>
    public static readonly DependencyProperty EasingProperty = DependencyProperty.Register(nameof(Easing), typeof(MotionEasing), typeof(MotionKeyframe), new PropertyMetadata(null));

    /// <summary>Creates an empty keyframe.</summary>
    public MotionKeyframe()
    {
    }

    /// <summary>Creates a keyframe at an offset.</summary>
    public MotionKeyframe(double at) => At = at;

    private static DependencyProperty Channel(string name, Type type) =>
        DependencyProperty.Register(name, type, typeof(MotionKeyframe), new PropertyMetadata(null));

    /// <summary>Gets or sets the offset in the animation's duration, 0 to 1 (CSS 0% to 100%).</summary>
    public double At
    {
        get => (double)GetValue(AtProperty);
        set => SetValue(AtProperty, value);
    }

    /// <summary>Gets or sets the opacity (multiplies nothing: it is the element's <c>Opacity</c> during the animation).</summary>
    public double? Opacity
    {
        get => (double?)GetValue(OpacityProperty);
        set => SetValue(OpacityProperty, value);
    }

    /// <summary>Gets or sets the horizontal translation (pixels or a percentage of the width).</summary>
    public MotionLength? X
    {
        get => (MotionLength?)GetValue(XProperty);
        set => SetValue(XProperty, value);
    }

    /// <summary>Gets or sets the vertical translation (pixels or a percentage of the height).</summary>
    public MotionLength? Y
    {
        get => (MotionLength?)GetValue(YProperty);
        set => SetValue(YProperty, value);
    }

    /// <summary>Gets or sets the uniform scale (both axes, unless <see cref="ScaleX"/>/<see cref="ScaleY"/> override one).</summary>
    public double? Scale
    {
        get => (double?)GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    /// <summary>Gets or sets the horizontal scale.</summary>
    public double? ScaleX
    {
        get => (double?)GetValue(ScaleXProperty);
        set => SetValue(ScaleXProperty, value);
    }

    /// <summary>Gets or sets the vertical scale.</summary>
    public double? ScaleY
    {
        get => (double?)GetValue(ScaleYProperty);
        set => SetValue(ScaleYProperty, value);
    }

    /// <summary>Gets or sets the rotation in degrees, clockwise.</summary>
    public double? Rotate
    {
        get => (double?)GetValue(RotateProperty);
        set => SetValue(RotateProperty, value);
    }

    /// <summary>Gets or sets the horizontal skew in degrees.</summary>
    public double? SkewX
    {
        get => (double?)GetValue(SkewXProperty);
        set => SetValue(SkewXProperty, value);
    }

    /// <summary>Gets or sets the vertical skew in degrees.</summary>
    public double? SkewY
    {
        get => (double?)GetValue(SkewYProperty);
        set => SetValue(SkewYProperty, value);
    }

    /// <summary>
    /// Gets or sets the rotation around the element's horizontal axis in degrees, seen in perspective (CSS
    /// <c>rotateX</c>: positive tips the top edge away; <see cref="MotionAnimation.Perspective"/>). Drawn in 3D through the
    /// element's bitmap cache; without one, as the projected vertical scale.
    /// </summary>
    public double? RotateX
    {
        get => (double?)GetValue(RotateXProperty);
        set => SetValue(RotateXProperty, value);
    }

    /// <summary>
    /// Gets or sets the rotation around the element's vertical axis in degrees, seen in perspective (CSS <c>rotateY</c>:
    /// positive turns the right edge away). Drawn as <see cref="RotateX"/>.
    /// </summary>
    public double? RotateY
    {
        get => (double?)GetValue(RotateYProperty);
        set => SetValue(RotateYProperty, value);
    }

    /// <summary>Gets or sets the blur radius in pixels (a <c>BlurEffect</c> while the animation runs).</summary>
    public double? Blur
    {
        get => (double?)GetValue(BlurProperty);
        set => SetValue(BlurProperty, value);
    }

    /// <summary>Gets or sets the easing of the segment from this keyframe to the next (null: the animation's).</summary>
    public MotionEasing Easing
    {
        get => (MotionEasing)GetValue(EasingProperty);
        set => SetValue(EasingProperty, value);
    }

    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new MotionKeyframe();

    /// <inheritdoc/>
    public new MotionKeyframe Clone() => (MotionKeyframe)base.Clone();

    /// <summary>Gets a channel's value as a number (translations resolved against <paramref name="size"/>).</summary>
    internal double? Get(MotionChannel channel, Size size) => channel switch
    {
        MotionChannel.Opacity => Opacity,
        MotionChannel.X => X?.Resolve(size.Width),
        MotionChannel.Y => Y?.Resolve(size.Height),
        MotionChannel.ScaleX => ScaleX ?? Scale,
        MotionChannel.ScaleY => ScaleY ?? Scale,
        MotionChannel.Rotate => Rotate,
        MotionChannel.SkewX => SkewX,
        MotionChannel.SkewY => SkewY,
        MotionChannel.Blur => Blur,
        MotionChannel.RotateX => RotateX,
        MotionChannel.RotateY => RotateY,
        _ => null,
    };
}

/// <summary>The keyframes of a <see cref="MotionAnimation"/>.</summary>
public sealed class MotionKeyframeCollection : FreezableCollection<MotionKeyframe>
{
    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new MotionKeyframeCollection();
}

/// <summary>The animated channels (one WPF animation each).</summary>
internal enum MotionChannel
{
    Opacity,
    X,
    Y,
    ScaleX,
    ScaleY,
    Rotate,
    SkewX,
    SkewY,
    Blur,
    RotateX,
    RotateY,
}
