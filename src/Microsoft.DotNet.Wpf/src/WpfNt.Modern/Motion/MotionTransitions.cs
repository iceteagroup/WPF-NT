// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The transitions of one element (<see cref="Motion.TransitionProperty"/>): watches the listed properties while the
/// element is loaded (<see cref="DependencyPropertyDescriptor.AddValueChanged"/>; removed when it unloads, so the
/// descriptor does not keep it alive) and, when a property's own value changes, animates from the value shown to the
/// new one with <see cref="FillBehavior.Stop"/>: the property already has its new value, the animation only shows the
/// way there. An interrupted transition starts from where it is. Solid color brushes transition through a cloned brush
/// whose <see cref="SolidColorBrush.Color"/> animates; the property shows the clone meanwhile.
/// </summary>
internal sealed class MotionTransitions
{
    private readonly FrameworkElement _element;
    private readonly List<Watch> _watches = new();
    private bool _attached;

    internal MotionTransitions(FrameworkElement element) => _element = element;

    /// <summary>The number of transitions started (tests).</summary>
    internal int Started { get; private set; }

    internal void Update(MotionTransitionCollection transitions)
    {
        bool attached = _attached;
        Detach();
        _watches.Clear();
        if (transitions is not null)
        {
            foreach (MotionTransition transition in transitions)
            {
                DependencyPropertyDescriptor descriptor = DependencyPropertyDescriptor.FromName(transition.Property, _element.GetType(), _element.GetType())
                    ?? DependencyPropertyDescriptor.FromName(transition.Property, typeof(FrameworkElement), _element.GetType());
                if (descriptor?.DependencyProperty is { ReadOnly: false } property)
                {
                    _watches.Add(new Watch(this, property, transition));
                }
                else
                {
                    System.Diagnostics.Trace.WriteLine($"Motion: {_element.GetType().Name} has no property '{transition.Property}' to transition.");
                }
            }
        }

        if (attached || _element.IsLoaded)
        {
            Attach();
        }
    }

    internal void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        foreach (Watch watch in _watches)
        {
            watch.Last = _element.GetAnimationBaseValue(watch.Property);
            DependencyPropertyDescriptor.FromProperty(watch.Property, _element.GetType()).AddValueChanged(_element, watch.Changed);
        }
    }

    internal void Detach()
    {
        if (!_attached)
        {
            return;
        }

        _attached = false;
        foreach (Watch watch in _watches)
        {
            DependencyPropertyDescriptor.FromProperty(watch.Property, _element.GetType()).RemoveValueChanged(_element, watch.Changed);
        }
    }

    private void OnChanged(Watch watch)
    {
        object value = _element.GetAnimationBaseValue(watch.Property);
        object old = watch.Last;
        if (Equals(value, old))
        {
            // An animation frame, not a new value.
            return;
        }

        watch.Last = value;
        MotionTransition transition = watch.Transition;
        if (transition.Duration <= TimeSpan.Zero || !_element.IsVisible || (Motion.IsReducedMotion && Motion.GetRespectReducedMotion(_element)))
        {
            return;
        }

        // From what is shown now: the old value, or a running transition's current value.
        object shown = watch.Running ? _element.GetValue(watch.Property) : old;
        AnimationTimeline animation = Create(shown, value, transition);
        if (animation is null)
        {
            return;
        }

        watch.Running = true;
        animation.Completed += (s, e) => watch.Running = false;
        Started++;
        _element.BeginAnimation(watch.Property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static AnimationTimeline Create(object from, object to, MotionTransition transition)
    {
        TimeSpan total = transition.Delay + transition.Duration;
        IEasingFunction easing = transition.Delay > TimeSpan.Zero ? new DelayedEasing(transition.Easing, transition.Delay, total) : transition.Easing;
        var duration = new Duration(total);
        switch (from, to)
        {
            case (double a, double b) when !double.IsNaN(a) && !double.IsNaN(b):
                return new DoubleAnimation(a, b, duration, FillBehavior.Stop) { EasingFunction = easing };
            case (Thickness a, Thickness b):
                return new ThicknessAnimation(a, b, duration, FillBehavior.Stop) { EasingFunction = easing };
            case (Point a, Point b):
                return new PointAnimation(a, b, duration, FillBehavior.Stop) { EasingFunction = easing };
            case (Color a, Color b):
                return new ColorAnimation(a, b, duration, FillBehavior.Stop) { EasingFunction = easing };
            case (SolidColorBrush a, SolidColorBrush b):
                // A new brush of the color between every frame; the property keeps its new brush.
                return new SolidColorBrushTransition(a.Color, b.Color, b.Opacity, easing) { Duration = duration, FillBehavior = FillBehavior.Stop };
            default:
                return null;
        }
    }

    private sealed class Watch
    {
        internal Watch(MotionTransitions owner, DependencyProperty property, MotionTransition transition)
        {
            Property = property;
            Transition = transition;
            Changed = (s, e) => owner.OnChanged(this);
        }

        internal DependencyProperty Property { get; }

        internal MotionTransition Transition { get; }

        internal EventHandler Changed { get; }

        internal object Last { get; set; }

        internal bool Running { get; set; }
    }

    /// <summary>A solid color brush transition: the brush shown is a frozen brush of the interpolated color.</summary>
    private sealed class SolidColorBrushTransition : AnimationTimeline
    {
        private readonly Color _from;
        private readonly Color _to;
        private readonly double _opacity;
        private readonly IEasingFunction _easing;

        internal SolidColorBrushTransition(Color from, Color to, double opacity, IEasingFunction easing)
        {
            _from = from;
            _to = to;
            _opacity = opacity;
            _easing = easing;
        }

        public override Type TargetPropertyType => typeof(Brush);

        public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
        {
            double p = _easing.Ease(animationClock.CurrentProgress ?? 1);
            static byte Lerp(byte a, byte b, double t) => (byte)Math.Clamp(Math.Round(a + ((b - a) * t)), 0, 255);
            var brush = new SolidColorBrush(Color.FromArgb(Lerp(_from.A, _to.A, p), Lerp(_from.R, _to.R, p), Lerp(_from.G, _to.G, p), Lerp(_from.B, _to.B, p))) { Opacity = _opacity };
            brush.Freeze();
            return brush;
        }

        // Clones (WPF freezes a copy for the clock) keep the colors.
        protected override Freezable CreateInstanceCore() => new SolidColorBrushTransition(_from, _to, _opacity, _easing);
    }

    /// <summary>CSS transition-delay inside one WPF animation: the old value holds, then the easing runs.</summary>
    private sealed class DelayedEasing : IEasingFunction
    {
        private readonly IEasingFunction _easing;
        private readonly double _delay;
        private readonly double _total;

        internal DelayedEasing(IEasingFunction easing, TimeSpan delay, TimeSpan total)
        {
            _easing = easing;
            _delay = delay.TotalMilliseconds;
            _total = Math.Max(1e-3, total.TotalMilliseconds);
        }

        public double Ease(double normalizedTime)
        {
            double elapsed = (normalizedTime * _total) - _delay;
            return elapsed <= 0 ? 0 : _easing.Ease(Math.Min(1, elapsed / (_total - _delay)));
        }
    }
}
