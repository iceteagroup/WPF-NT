// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Compiles a <see cref="MotionAnimation"/> to WPF animations: one <see cref="DoubleAnimationUsingKeyFrames"/> per
/// channel, cubic Béziers inside 0..1 as <see cref="SplineDoubleKeyFrame"/>s (exact for the CSS curves), linear segments
/// as <see cref="LinearDoubleKeyFrame"/>s, <c>steps(n, jump-end)</c> as <see cref="DiscreteDoubleKeyFrame"/>s, and the
/// other curves (overshooting Béziers, springs, other steps) as <see cref="EasingDoubleKeyFrame"/>s with the
/// <see cref="MotionEasing"/> itself. Iterations, direction and fill become <see cref="Timeline.RepeatBehavior"/>,
/// <see cref="Timeline.AutoReverse"/> and <see cref="Timeline.FillBehavior"/> with CSS semantics; fill backwards adds a
/// hold of the first value during the delay. The result is a frozen <see cref="Storyboard"/> with two children: the
/// transform and blur part (paths into Motion's <see cref="TransformGroup"/>) and the opacity part. It is cached per
/// frozen animation, element size (when it has percentages) and base opacity (when a keyframe at 0 or 1 lacks one).
/// </summary>
internal static class MotionCompiler
{
    // Motion's transforms in the element's TransformGroup: the element's own, then these.
    internal const int ScaleIndex = 1;
    internal const int SkewIndex = 2;
    internal const int RotateIndex = 3;
    internal const int ProjectionIndex = 4;
    internal const int TranslateIndex = 5;

    private static readonly MotionChannel[] s_channels = (MotionChannel[])Enum.GetValues(typeof(MotionChannel));
    private static readonly ConditionalWeakTable<MotionAnimation, Dictionary<(double, double, double, bool), Storyboard>> s_cache = new();

    /// <summary>The number of compilations (tests: the cache is used).</summary>
    internal static int Compilations { get; private set; }

    /// <summary>A keyframe segment of one channel: from (at, value) to (at, value) with an easing.</summary>
    internal readonly record struct Segment(double Start, double End, double From, double To, MotionEasing Easing);

    /// <summary>Gets the base value of a channel (what an element shows without Motion).</summary>
    internal static double BaseValue(MotionChannel channel, double opacity) => channel switch
    {
        MotionChannel.Opacity => opacity,
        MotionChannel.ScaleX or MotionChannel.ScaleY => 1,
        _ => 0,
    };

    /// <summary>Whether a keyframe sets a percentage translation (the compilation depends on the size).</summary>
    internal static bool UsesPercent(MotionAnimation animation)
    {
        foreach (MotionKeyframe k in animation.Keyframes)
        {
            if (k.X is { IsPercent: true } || k.Y is { IsPercent: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the opacity channel takes the element's opacity at an end (no keyframe at 0 or 1 sets it).</summary>
    internal static bool UsesBaseOpacity(MotionAnimation animation)
    {
        bool any = false, start = false, end = false;
        foreach (MotionKeyframe k in animation.Keyframes)
        {
            if (k.Opacity is not null)
            {
                any = true;
                start |= k.At == 0;
                end |= k.At == 1;
            }
        }

        return any && !(start && end);
    }

    /// <summary>Gets whether the animation animates a channel.</summary>
    internal static bool Animates(MotionAnimation animation, MotionChannel channel)
    {
        foreach (MotionKeyframe k in animation.Keyframes)
        {
            if (k.Get(channel, new Size(1, 1)) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The segments of a channel over one iteration, played forwards: the keyframes that set it, sorted, with the base
    /// value at 0 and 1 where no keyframe sets it there (CSS). Empty when no keyframe sets the channel.
    /// </summary>
    internal static List<Segment> Segments(MotionAnimation animation, MotionChannel channel, Size size, double baseValue)
    {
        var points = new List<(double At, double Value, MotionEasing Easing, int Order)>();
        int order = 0;
        foreach (MotionKeyframe k in animation.Keyframes)
        {
            if (k.Get(channel, size) is { } value)
            {
                points.Add((k.At, value, k.Easing ?? animation.Easing ?? MotionEasing.Ease, order++));
            }
        }

        var segments = new List<Segment>();
        if (points.Count == 0)
        {
            return segments;
        }

        points.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Order.CompareTo(b.Order));
        MotionEasing easing = animation.Easing ?? MotionEasing.Ease;
        if (points[0].At > 0)
        {
            points.Insert(0, (0, baseValue, easing, -1));
        }

        if (points[^1].At < 1)
        {
            points.Add((1, baseValue, easing, int.MaxValue));
        }

        for (int i = 0; i + 1 < points.Count; i++)
        {
            segments.Add(new Segment(points[i].At, points[i + 1].At, points[i].Value, points[i + 1].Value, points[i].Easing));
        }

        if (segments.Count == 0)
        {
            // A single keyframe at both 0 and 1 cannot happen; a lone keyframe: hold it.
            segments.Add(new Segment(0, 1, points[0].Value, points[0].Value, MotionEasing.Linear));
        }

        return segments;
    }

    /// <summary>The segments played backwards (directions reverse and alternate-reverse): 1 - t, easings reversed.</summary>
    internal static List<Segment> Reverse(List<Segment> segments)
    {
        var reversed = new List<Segment>(segments.Count);
        for (int i = segments.Count - 1; i >= 0; i--)
        {
            Segment s = segments[i];
            reversed.Add(new Segment(1 - s.End, 1 - s.Start, s.To, s.From, s.Easing.Reversed()));
        }

        return reversed;
    }

    /// <summary>The value of a channel at a directed progress of an iteration (0..1).</summary>
    internal static double ValueAt(List<Segment> segments, double progress)
    {
        Segment segment = segments[^1];
        foreach (Segment s in segments)
        {
            if (progress <= s.End)
            {
                segment = s;
                break;
            }
        }

        double span = segment.End - segment.Start;
        double u = span <= 0 ? 1 : Math.Clamp((progress - segment.Start) / span, 0, 1);
        return segment.From + ((segment.To - segment.From) * segment.Easing.Evaluate(u));
    }

    /// <summary>
    /// What CSS shows for a channel at <paramref name="time"/> after the animation started (delay included): the value,
    /// or null where the animation does not apply (before the delay without fill backwards, after the end without fill
    /// forwards, or a channel it does not animate). The reference the compiled WPF animations are tested against.
    /// </summary>
    internal static double? Evaluate(MotionAnimation animation, MotionChannel channel, TimeSpan time, Size size, double baseOpacity = 1)
    {
        List<Segment> segments = Segments(animation, channel, size, BaseValue(channel, baseOpacity));
        if (segments.Count == 0)
        {
            return null;
        }

        double duration = Math.Max(animation.Duration.TotalMilliseconds, 1e-3);
        double iterations = animation.Iterations;
        double active = (time - animation.Delay).TotalMilliseconds;
        bool backwards = animation.Fill is MotionFill.Backwards or MotionFill.Both;
        bool forwards = animation.Fill is MotionFill.Forwards or MotionFill.Both;
        double iteration, fraction;
        if (active < 0)
        {
            if (!backwards)
            {
                return null;
            }

            iteration = 0;
            fraction = 0;
        }
        else if (!double.IsPositiveInfinity(iterations) && active >= duration * iterations)
        {
            if (!forwards)
            {
                return null;
            }

            iteration = Math.Floor(iterations);
            fraction = iterations - iteration;
            if (fraction == 0)
            {
                iteration--;
                fraction = 1;
            }
        }
        else
        {
            double done = active / duration;
            iteration = Math.Floor(done);
            fraction = done - iteration;
        }

        bool odd = ((long)iteration & 1) == 1;
        bool reversed = animation.Direction switch
        {
            MotionDirection.Reverse => true,
            MotionDirection.Alternate => odd,
            MotionDirection.AlternateReverse => !odd,
            _ => false,
        };

        return ValueAt(segments, reversed ? 1 - fraction : fraction);
    }

    /// <summary>The compiled storyboard (frozen, cached for frozen animations).</summary>
    internal static Storyboard Compile(MotionAnimation animation, Size size, double baseOpacity, bool blur)
    {
        bool percent = UsesPercent(animation);
        bool opacity = UsesBaseOpacity(animation);
        (double, double, double, bool) key = (percent ? size.Width : -1, percent ? size.Height : -1, opacity ? baseOpacity : -1, blur);
        if (!animation.IsFrozen)
        {
            return Build(animation, size, baseOpacity, blur);
        }

        Dictionary<(double, double, double, bool), Storyboard> compiled = s_cache.GetOrCreateValue(animation);
        lock (compiled)
        {
            if (!compiled.TryGetValue(key, out Storyboard storyboard))
            {
                if (compiled.Count > 32)
                {
                    // Elements of many sizes: keep the cache small.
                    compiled.Clear();
                }

                storyboard = Build(animation, size, baseOpacity, blur);
                compiled[key] = storyboard;
            }

            return storyboard;
        }
    }

    private static Storyboard Build(MotionAnimation animation, Size size, double baseOpacity, bool blur)
    {
        Compilations++;
        var transforms = new ParallelTimeline();
        var opacity = new ParallelTimeline();
        foreach (MotionChannel channel in s_channels)
        {
            if (channel == MotionChannel.Blur && !blur)
            {
                continue;
            }

            List<Segment> segments = Segments(animation, channel, size, BaseValue(channel, baseOpacity));
            if (segments.Count == 0)
            {
                continue;
            }

            bool reverse = animation.Direction is MotionDirection.Reverse or MotionDirection.AlternateReverse;
            List<Segment> played = reverse ? Reverse(segments) : segments;
            ParallelTimeline part = channel == MotionChannel.Opacity ? opacity : transforms;
            PropertyPath path = PathOf(channel);

            // Fill backwards: the first value played holds during the delay.
            if (animation.Delay > TimeSpan.Zero && animation.Fill is MotionFill.Backwards or MotionFill.Both)
            {
                var hold = new DoubleAnimationUsingKeyFrames { Duration = animation.Delay, FillBehavior = FillBehavior.Stop };
                hold.KeyFrames.Add(new DiscreteDoubleKeyFrame(played[0].From, KeyTime.FromPercent(0)));
                Storyboard.SetTargetProperty(hold, path);
                part.Children.Add(hold);
            }

            DoubleAnimationUsingKeyFrames main = KeyFrames(played);
            Timing(main, animation);
            Storyboard.SetTargetProperty(main, path);
            part.Children.Add(main);
        }

        var storyboard = new Storyboard { Children = { transforms, opacity } };
        storyboard.Freeze();
        return storyboard;
    }

    /// <summary>Applies the timing of the animation to one channel animation (CSS semantics).</summary>
    internal static void Timing(Timeline timeline, MotionAnimation animation)
    {
        timeline.Duration = new Duration(animation.Duration > TimeSpan.Zero ? animation.Duration : TimeSpan.FromMilliseconds(1));
        timeline.BeginTime = animation.Delay;
        bool alternate = animation.Direction is MotionDirection.Alternate or MotionDirection.AlternateReverse;
        timeline.AutoReverse = alternate;
        timeline.RepeatBehavior = animation.IsInfinite ? RepeatBehavior.Forever : new RepeatBehavior(alternate ? animation.Iterations / 2 : animation.Iterations);
        timeline.FillBehavior = animation.Fill is MotionFill.Forwards or MotionFill.Both ? FillBehavior.HoldEnd : FillBehavior.Stop;
    }

    /// <summary>The key frames of one iteration.</summary>
    internal static DoubleAnimationUsingKeyFrames KeyFrames(List<Segment> segments)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(segments[0].From, KeyTime.FromPercent(segments[0].Start)));
        foreach (Segment s in segments)
        {
            MotionEasing easing = s.Easing;
            KeyTime end = KeyTime.FromPercent(s.End);
            if (easing.IsLinear || s.From == s.To)
            {
                animation.KeyFrames.Add(new LinearDoubleKeyFrame(s.To, end));
            }
            else if (easing.IsCubicBezier && !easing.Overshoots)
            {
                animation.KeyFrames.Add(new SplineDoubleKeyFrame(s.To, end, new KeySpline(easing.X1, easing.Y1, easing.X2, easing.Y2)));
            }
            else if (easing.IsSteps && easing.StepPosition == MotionStepPosition.JumpEnd)
            {
                int n = easing.StepCount;
                for (int k = 1; k < n; k++)
                {
                    double at = s.Start + ((s.End - s.Start) * k / n);
                    animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(s.From + ((s.To - s.From) * k / n), KeyTime.FromPercent(at)));
                }

                animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(s.To, end));
            }
            else
            {
                animation.KeyFrames.Add(new EasingDoubleKeyFrame(s.To, end, easing));
            }
        }

        return animation;
    }

    /// <summary>The property path of a channel, relative to its target element.</summary>
    internal static PropertyPath PathOf(MotionChannel channel) => channel switch
    {
        MotionChannel.Opacity => new PropertyPath(UIElement.OpacityProperty),
        MotionChannel.Blur => new PropertyPath("(0).(1)", UIElement.EffectProperty, BlurEffect.RadiusProperty),
        MotionChannel.ScaleX => TransformPath(ScaleIndex, ScaleTransform.ScaleXProperty),
        MotionChannel.ScaleY => TransformPath(ScaleIndex, ScaleTransform.ScaleYProperty),
        MotionChannel.SkewX => TransformPath(SkewIndex, SkewTransform.AngleXProperty),
        MotionChannel.SkewY => TransformPath(SkewIndex, SkewTransform.AngleYProperty),
        MotionChannel.Rotate => TransformPath(RotateIndex, RotateTransform.AngleProperty),
        MotionChannel.RotateX => TransformPath(ProjectionIndex, MS.Internal.WpfNt.Media.ProjectionTransform.RotationXProperty),
        MotionChannel.RotateY => TransformPath(ProjectionIndex, MS.Internal.WpfNt.Media.ProjectionTransform.RotationYProperty),
        MotionChannel.X => TransformPath(TranslateIndex, TranslateTransform.XProperty),
        _ => TransformPath(TranslateIndex, TranslateTransform.YProperty),
    };

    private static PropertyPath TransformPath(int index, DependencyProperty property) =>
        new($"(0).(1)[{index}].(2)", UIElement.RenderTransformProperty, TransformGroup.ChildrenProperty, property);
}
