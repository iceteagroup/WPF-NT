// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Motion: the shorthand, the easing math against CSS's curves, keyframe interpolation (the compiled WPF animations
/// against <see cref="MotionCompiler.Evaluate"/>, the CSS reference), timing, transforms, transitions, exits,
/// reduced motion, AnimateAsync, window opacity, dirty regions, and filmstrip snapshots of the presets
/// (artifacts/snapshots/modern/Motion). Frames are deterministic: animations are paused and sought
/// (<see cref="MotionController.Seek"/>).
/// </summary>
public sealed class MotionTests : ModernTest
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Test]
    public void Shorthand_Parses()
    {
        MotionAnimation a = MotionAnimation.Parse("fade-in-up 400ms ease-out");
        True(a.IsFrozen);
        Equal("fade-in-up", a.Name);
        Equal(TimeSpan.FromMilliseconds(400), a.Duration);
        Equal(MotionEasing.EaseOut, a.Easing);
        Equal(2, a.Keyframes.Count);
        Equal(MotionFill.Both, a.Fill);

        MotionAnimation pulse = MotionAnimation.Parse("pulse 600ms infinite");
        True(pulse.IsInfinite && pulse.IsAttention);
        Equal(TimeSpan.FromMilliseconds(600), pulse.Duration);

        MotionAnimation spin = MotionAnimation.Parse("spin 1s linear infinite");
        Equal(MotionEasing.Linear, spin.Easing);
        Equal(TimeSpan.FromSeconds(1), spin.Duration);

        MotionAnimation pop = MotionAnimation.Parse("pop 300ms cubic-bezier(.2, .9, .3, 1.4) 100ms 3 alternate-reverse forwards");
        True(pop.Easing.IsCubicBezier);
        Near(1.4, pop.Easing.Y2, 1e-9);
        Equal(TimeSpan.FromMilliseconds(100), pop.Delay);
        Equal(3.0, pop.Iterations);
        Equal(MotionDirection.AlternateReverse, pop.Direction);
        Equal(MotionFill.Forwards, pop.Fill);

        MotionAnimation steps = MotionAnimation.Parse("shake steps(4, jump-start) 2 .5s");
        True(steps.Easing.IsSteps);
        Equal(MotionStepPosition.JumpStart, steps.Easing.StepPosition);
        Equal(2.0, steps.Iterations);
        Equal(TimeSpan.FromMilliseconds(500), steps.Duration);

        // Preset names in any case; unknown names and stray tokens fail.
        Equal("fade-in-up", MotionAnimation.Parse("fadeInUp").Name);
        Equal("head-shake", MotionPresets.Get("HeadShake").Name);
        Throws<FormatException>(() => MotionAnimation.Parse("fade-sideways 1s"));
        Throws<FormatException>(() => MotionAnimation.Parse("fade-in 1s 2s 3s"));
        Throws<FormatException>(() => MotionAnimation.Parse(""));
        Equal("fade-in 250ms ease-in 1s 2 alternate both", MotionAnimation.Parse("fade-in 250ms ease-in 1s 2 alternate").ToString());

        MotionTransitionCollection transitions = MotionTransitionCollection.Parse("Opacity 200ms ease-out, Background 150ms cubic-bezier(0, 0, .2, 1) 50ms");
        Equal(2, transitions.Count);
        Equal("Opacity", transitions[0].Property);
        Equal(MotionEasing.EaseOut, transitions[0].Easing);
        Equal(TimeSpan.FromMilliseconds(50), transitions[1].Delay);
        True(transitions[1].Easing.IsCubicBezier);

        // Every preset parses by its name and has keyframes at 0 and 1.
        foreach (string name in MotionPresets.Names)
        {
            MotionAnimation preset = MotionAnimation.Parse(name);
            True(preset.Keyframes.Any(k => k.At == 0) && preset.Keyframes.Any(k => k.At == 1), name);
        }

        True(MotionPresets.Names.Count >= 40, $"{MotionPresets.Names.Count} presets");
    }

    [Test]
    public void Xaml_AttributesAndElements()
    {
        var panel = (StackPanel)XamlReader.Parse($$"""
            <StackPanel xmlns="{{Presentation}}">
              <Border Motion.Enter="fade-in-up 400ms ease-out" Motion.Hover="pulse 600ms infinite"
                      Motion.Transition="Opacity 200ms ease-out, Background 150ms" Motion.TransformOrigin="0.5,1" />
              <Border Motion.Trigger="Manual">
                <Motion.Animation>
                  <MotionAnimation Duration="600ms" Delay="0:0:0.1" Iterations="infinite" Easing="cubic-bezier(.2,.9,.3,1.4)" Direction="Alternate" Fill="Both">
                    <MotionKeyframe At="0" Scale="1" X="-10%" />
                    <MotionKeyframe At="0.5" Scale="1.05" Y="12" Easing="steps(3)" />
                    <MotionKeyframe At="1" Scale="1" Rotate="15" Opacity="0.5" />
                  </MotionAnimation>
                </Motion.Animation>
              </Border>
            </StackPanel>
            """);
        var first = (Border)panel.Children[0];
        Equal("fade-in-up", Motion.GetEnter(first).Name);
        True(Motion.GetHover(first).IsInfinite);
        Equal(2, Motion.GetTransition(first).Count);
        Equal(new Point(0.5, 1), Motion.GetTransformOrigin(first));

        var second = (Border)panel.Children[1];
        Equal(MotionTrigger.Manual, Motion.GetTrigger(second));
        MotionAnimation custom = Motion.GetAnimation(second);
        Equal(TimeSpan.FromMilliseconds(600), custom.Duration);
        Equal(TimeSpan.FromMilliseconds(100), custom.Delay);
        True(custom.IsInfinite);
        Equal(3, custom.Keyframes.Count);
        Equal(MotionLength.Percent(-10), custom.Keyframes[0].X.Value);
        Equal(new MotionLength(12), custom.Keyframes[1].Y.Value);
        True(custom.Keyframes[1].Easing.IsSteps);
        Equal(0.5, custom.Keyframes[2].Opacity);
    }

    [Test]
    public void Easing_MatchesCssCurves()
    {
        double[] x = { 0.1, 0.25, 0.5, 0.75, 0.9 };

        // Reference values of the CSS curves (cubic-bezier solved to 1e-9).
        (MotionEasing Easing, double[] Y)[] curves =
        {
            (MotionEasing.Ease, new[] { 0.094796, 0.408511, 0.802403, 0.960459, 0.994316 }),
            (MotionEasing.EaseIn, new[] { 0.017027, 0.093465, 0.315357, 0.621862, 0.839428 }),
            (MotionEasing.EaseOut, new[] { 0.160572, 0.378138, 0.684643, 0.906535, 0.982973 }),
            (MotionEasing.EaseInOut, new[] { 0.019722, 0.129162, 0.5, 0.870838, 0.980278 }),
            (MotionEasing.Parse("cubic-bezier(.2,.9,.3,1.4)"), new[] { 0.434811, 0.8834, 1.12711, 1.113289, 1.053027 }),
        };
        foreach ((MotionEasing easing, double[] y) in curves)
        {
            for (int i = 0; i < x.Length; i++)
            {
                Near(y[i], easing.Evaluate(x[i]), 1e-5);
            }

            Equal(0.0, easing.Evaluate(0));
            Equal(1.0, easing.Evaluate(1));
            Near(1 - easing.Evaluate(1 - 0.3), easing.Reversed().Evaluate(0.3), 1e-6);
        }

        Equal("ease-in-out", MotionEasing.EaseInOut.ToString());
        Near(0.42, MotionEasing.EaseIn.X1, 0);
        Near(0.58, MotionEasing.EaseOut.X2, 0);
        Equal(0.0, MotionEasing.Linear.Evaluate(0));
        Near(0.37, MotionEasing.Linear.Evaluate(0.37), 0);

        // steps(): CSS Easing Functions Level 1.
        Near(0.25, MotionEasing.Steps(4).Evaluate(0.3), 1e-12);
        Near(0.5, MotionEasing.Steps(4, MotionStepPosition.JumpStart).Evaluate(0.3), 1e-12);
        Near(0.0, MotionEasing.Steps(4).Evaluate(0.2), 1e-12);
        Near(1.0, MotionEasing.Steps(4).Evaluate(1), 1e-12);
        Near(0.5, MotionEasing.Steps(3, MotionStepPosition.JumpNone).Evaluate(0.5), 1e-12);
        Near(0.25, MotionEasing.Steps(3, MotionStepPosition.JumpBoth).Evaluate(0.1), 1e-12);
        Near(0.25, MotionEasing.Parse("steps(4, start)").Evaluate(0.1), 1e-12);
        Near(1.0, MotionEasing.Parse("step-start").Evaluate(0.01), 1e-12);
        Near(0.0, MotionEasing.Parse("step-end").Evaluate(0.99), 1e-12);
        Equal(MotionStepPosition.JumpEnd, MotionEasing.Steps(4, MotionStepPosition.JumpStart).Reversed().StepPosition);

        // A damped spring: starts at 0, ends at 1; a bouncy one overshoots, the default one does not.
        MotionEasing bouncy = MotionEasing.Spring(170, 12);
        double peak = Enumerable.Range(1, 99).Max(i => bouncy.Evaluate(i / 100.0));
        True(peak > 1.05, $"spring peak {peak}");
        double calm = Enumerable.Range(1, 99).Max(i => MotionEasing.Spring().Evaluate(i / 100.0));
        True(calm <= 1.0005, $"critically damped peak {calm}");
        Equal(1.0, bouncy.Evaluate(1));
        Near(1 - bouncy.Evaluate(0.8), bouncy.Reversed().Evaluate(0.2), 1e-9);

        Throws<FormatException>(() => MotionEasing.Parse("cubic-bezier(1.2, 0, 0, 1)"));
        Throws<FormatException>(() => MotionEasing.Parse("bouncy"));
    }

    [Test]
    public void Keyframes_MissingChannelsInterpolateLikeCss()
    {
        // X only at 50 %: from the element's own value (0) at 0 % and back to it at 100 %.
        var animation = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(1000), Easing = MotionEasing.Linear }
            .Add(new MotionKeyframe(0) { Opacity = 0 })
            .Add(new MotionKeyframe(0.5) { X = 40 })
            .Add(new MotionKeyframe(1) { Opacity = 1 });
        var size = new Size(100, 50);
        Near(20, MotionCompiler.Evaluate(animation, MotionChannel.X, TimeSpan.FromMilliseconds(250), size).Value, 1e-9);
        Near(40, MotionCompiler.Evaluate(animation, MotionChannel.X, TimeSpan.FromMilliseconds(500), size).Value, 1e-9);
        Near(20, MotionCompiler.Evaluate(animation, MotionChannel.X, TimeSpan.FromMilliseconds(750), size).Value, 1e-9);
        Near(0.25, MotionCompiler.Evaluate(animation, MotionChannel.Opacity, TimeSpan.FromMilliseconds(250), size).Value, 1e-9);
        Equal<double?>(null, MotionCompiler.Evaluate(animation, MotionChannel.Rotate, TimeSpan.FromMilliseconds(250), size));

        // Opacity missing at 1: the element's opacity there.
        var half = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(1000), Easing = MotionEasing.Linear }.Add(new MotionKeyframe(0) { Opacity = 0 });
        Near(0.4, MotionCompiler.Evaluate(half, MotionChannel.Opacity, TimeSpan.FromMilliseconds(500), size, baseOpacity: 0.8).Value, 1e-9);

        // Percentages of the element's size; Scale sets both axes unless ScaleX/ScaleY override one.
        Near(-50, MotionCompiler.Evaluate(MotionPresets.SlideInLeft.With(easing: MotionEasing.Linear), MotionChannel.X, TimeSpan.FromMilliseconds(200), size).Value, 1e-9);
        var scale = new MotionAnimation { Easing = MotionEasing.Linear }.Add(new MotionKeyframe(0) { Scale = 2, ScaleY = 3 }).Add(new MotionKeyframe(1) { Scale = 1 });
        Near(2, MotionCompiler.Evaluate(scale, MotionChannel.ScaleX, TimeSpan.Zero, size).Value, 1e-9);
        Near(3, MotionCompiler.Evaluate(scale, MotionChannel.ScaleY, TimeSpan.Zero, size).Value, 1e-9);

        // The compiled WPF animations show the same values.
        var card = new Border { Width = 100, Height = 50, Background = Brushes.SteelBlue };
        Host(new Grid { Children = { card } }, 300, 200);
        Compare(card, animation, 100, 250, 400, 500, 650, 900);
        Compare(card, scale, 0, 100, 250);
    }

    [Test]
    public void Keyframes_CompiledPresetsMatchTheReference()
    {
        var card = new Border { Width = 120, Height = 60, Background = Brushes.SteelBlue };
        Host(new Grid { Children = { card } }, 400, 300);
        foreach (string name in MotionPresets.Names)
        {
            MotionAnimation preset = MotionPresets.Get(name);
            int duration = (int)preset.Duration.TotalMilliseconds;
            Compare(card, preset, duration * 13 / 100, duration * 37 / 100, duration * 61 / 100, duration * 89 / 100);
        }

        // Overshooting Béziers, springs and steps (EasingDoubleKeyFrame, DiscreteDoubleKeyFrame).
        Compare(card, MotionAnimation.Parse("pop 1s cubic-bezier(.2,.9,.3,1.4)"), 150, 450, 800);
        Compare(card, MotionAnimation.Parse("fade-in-up 1s spring(170, 12)"), 150, 450, 800);
        Compare(card, MotionAnimation.Parse("spin 1s steps(4)"), 120, 380, 620, 880);
        Compare(card, MotionAnimation.Parse("spin 1s steps(4, jump-start)"), 120, 380, 620, 880);
        Compare(card, MotionAnimation.Parse("spin 1s steps(3, jump-none)"), 120, 380, 620, 880);
        Compare(card, MotionAnimation.Parse("fade-in-up 1s ease-in-out spring reverse"), 150, 450, 800);
    }

    [Test]
    public void Timing_IterationsDirectionFill()
    {
        var card = new Border { Width = 100, Height = 50, Background = Brushes.SteelBlue };
        Host(new Grid { Children = { card } }, 300, 200);
        var size = new Size(100, 50);
        MotionAnimation slide = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(1000), Easing = MotionEasing.Linear }
            .Add(new MotionKeyframe(0) { X = 0 }).Add(new MotionKeyframe(1) { X = 100 });
        slide.Freeze();

        // Alternate: the second iteration plays backwards; 2.5 iterations end in the middle.
        MotionAnimation alternate = slide.With(iterations: 2.5, direction: MotionDirection.Alternate, fill: MotionFill.Forwards);
        Near(25, MotionCompiler.Evaluate(alternate, MotionChannel.X, TimeSpan.FromMilliseconds(250), size).Value, 1e-9);
        Near(75, MotionCompiler.Evaluate(alternate, MotionChannel.X, TimeSpan.FromMilliseconds(1250), size).Value, 1e-9);
        Near(25, MotionCompiler.Evaluate(alternate, MotionChannel.X, TimeSpan.FromMilliseconds(2250), size).Value, 1e-9);
        Near(50, MotionCompiler.Evaluate(alternate, MotionChannel.X, TimeSpan.FromMilliseconds(4000), size).Value, 1e-9);
        Compare(card, alternate, 250, 1250, 2250);

        // Reverse and alternate-reverse.
        MotionAnimation reverse = slide.With(iterations: 2, direction: MotionDirection.Reverse);
        Near(75, MotionCompiler.Evaluate(reverse, MotionChannel.X, TimeSpan.FromMilliseconds(1250), size).Value, 1e-9);
        Compare(card, reverse, 250, 1250);
        MotionAnimation alternateReverse = slide.With(iterations: 2, direction: MotionDirection.AlternateReverse);
        Near(75, MotionCompiler.Evaluate(alternateReverse, MotionChannel.X, TimeSpan.FromMilliseconds(250), size).Value, 1e-9);
        Near(25, MotionCompiler.Evaluate(alternateReverse, MotionChannel.X, TimeSpan.FromMilliseconds(1250), size).Value, 1e-9);
        Compare(card, alternateReverse, 250, 1250);

        // Fill: backwards shows the first keyframe during the delay; none lets go at the end; forwards holds the end.
        var start = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(500), Easing = MotionEasing.Linear }
            .Add(new MotionKeyframe(0) { X = 30 }).Add(new MotionKeyframe(1) { X = 60 });
        start.Freeze();
        MotionAnimation backwards = start.With(delay: TimeSpan.FromMilliseconds(500), fill: MotionFill.Backwards);
        MotionAnimation none = start.With(delay: TimeSpan.FromMilliseconds(500), fill: MotionFill.None);
        MotionAnimation forwards = start.With(fill: MotionFill.Forwards);
        Near(30, MotionCompiler.Evaluate(backwards, MotionChannel.X, TimeSpan.FromMilliseconds(200), size).Value, 1e-9);
        Equal<double?>(null, MotionCompiler.Evaluate(none, MotionChannel.X, TimeSpan.FromMilliseconds(200), size));
        Equal<double?>(null, MotionCompiler.Evaluate(none, MotionChannel.X, TimeSpan.FromMilliseconds(2000), size));
        Near(60, MotionCompiler.Evaluate(forwards, MotionChannel.X, TimeSpan.FromMilliseconds(2000), size).Value, 1e-9);
        Compare(card, backwards, 200, 750);
        Compare(card, none, 200, 750);

        // Forwards holds after completion; none returns to the element's own value.
        Task<MotionResult> held = card.AnimateAsync(start.With(duration: TimeSpan.FromMilliseconds(60), fill: MotionFill.Forwards));
        WaitFor(() => held.IsCompleted);
        Near(60, card.Motion().Transforms.Translate.X, 1e-6);
        True(card.Motion().Current is not null && !card.Motion().IsRunning);
        Task<MotionResult> loose = card.AnimateAsync(start.With(duration: TimeSpan.FromMilliseconds(60), fill: MotionFill.None));
        WaitFor(() => loose.IsCompleted);
        Equal(MotionResult.Completed, loose.Result);
        Near(0, card.Motion().Transforms.Translate.X, 1e-6);
    }

    [Test]
    public void RenderTransform_OwnTransformIsKept()
    {
        var own = new RotateTransform(90);
        var card = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue, RenderTransform = own, RenderTransformOrigin = new Point(0, 0) };
        Host(new Canvas { Children = { card } }, 300, 300);
        Canvas.SetLeft(card, 100);
        Canvas.SetTop(card, 50);
        DoEvents();
        Point before = card.TransformToAncestor((Visual)card.Parent).Transform(new Point(100, 0));

        card.AnimateAsync(new MotionAnimation { Easing = MotionEasing.Linear }.Add(new MotionKeyframe(0) { X = 20, Scale = 2 }).Add(new MotionKeyframe(1) { X = 20, Scale = 2 }));
        card.Motion().Seek(TimeSpan.FromMilliseconds(100));
        var group = (TransformGroup)card.RenderTransform;
        Equal(6, group.Children.Count);
        True(ReferenceEquals(own, group.Children[0]), "the element's own transform comes first");
        Equal(new Point(0, 0), card.RenderTransformOrigin);

        // Scale 2 about the center of the rotated element (50, 20 → (-20, 50) after the rotation), then 20 px right.
        Point center = own.Transform(new Point(50, 20));
        Point corner = own.Transform(new Point(100, 0));
        Point expected = new Point((((corner.X - center.X) * 2) + center.X) + 20, ((corner.Y - center.Y) * 2) + center.Y);
        Point now = group.Transform(new Point(100, 0));
        Near(expected.X, now.X, 1e-6);
        Near(expected.Y, now.Y, 1e-6);

        card.Motion().Stop();
        DoEvents();
        Point after = card.TransformToAncestor((Visual)card.Parent).Transform(new Point(100, 0));
        Near(before.X, after.X, 1e-6);
        Near(before.Y, after.Y, 1e-6);

        // Replacing RenderTransform: the next animation wraps the new one.
        var replaced = new ScaleTransform(0.5, 0.5);
        card.RenderTransform = replaced;
        card.AnimateAsync("pulse");
        True(ReferenceEquals(replaced, ((TransformGroup)card.RenderTransform).Children[0]));
        card.Motion().Stop();
    }

    [Test]
    public void Transitions_FromTheOldValueToTheNew()
    {
        var red = new SolidColorBrush(Color.FromRgb(255, 0, 0));
        var blue = new SolidColorBrush(Color.FromRgb(0, 0, 255));
        red.Freeze();
        blue.Freeze();
        var card = new Border { Width = 100, Height = 40, Background = red, Margin = new Thickness(0) };
        Motion.SetTransition(card, MotionTransitionCollection.Parse("Opacity 400ms linear, Background 400ms linear, Margin 400ms, Width 300ms"));
        Host(new StackPanel { Children = { card } }, 300, 200);

        // On a clock the test advances: the values below are those of the transitions' times, whatever the machine's
        // speed (on the machine's clock a slow machine's frames are far apart: the interrupted transition restarted
        // from a value further on than the test allowed, macOS CI).
        using (TestClock time = TestClock.Start())
        {
            card.Opacity = 0.2;
            card.Background = blue;
            card.Margin = new Thickness(40);
            card.Width = 200;
            Equal(0.2, (double)card.GetAnimationBaseValue(UIElement.OpacityProperty));
            True(ReferenceEquals(blue, card.GetAnimationBaseValue(Border.BackgroundProperty)), "the property has its new brush");
            time.Advance(0);
            Near(1, card.Opacity, 1e-9);
            var shown = (SolidColorBrush)card.Background;
            True(!ReferenceEquals(shown, blue), "a brush of the transition");
            Equal(Color.FromRgb(255, 0, 0), shown.Color);
            Equal(0.0, card.Margin.Left);
            Equal(100.0, card.Width);

            // A quarter of the linear ones (400 ms), a third of the width's (300 ms, eased).
            time.Advance(100);
            Near(0.8, card.Opacity, 1e-9);
            Equal(Color.FromRgb(191, 0, 64), ((SolidColorBrush)card.Background).Color);
            True(card.Margin.Left > 0 && card.Margin.Left < 40 && card.Margin.Left == card.Margin.Bottom, $"margin {card.Margin}");
            True(card.Width > 100 && card.Width < 200, $"width {card.Width}");
            time.Advance(100);
            Near(0.6, card.Opacity, 1e-9);
            Equal(Color.FromRgb(128, 0, 128), ((SolidColorBrush)card.Background).Color);

            // Interrupted: the property has its new value at once; the next frame, which notices it, starts the new
            // transition from the value it shows (the old transition's, 16 ms on: 0.6 - 0.8 * 16 / 400).
            card.Opacity = 1;
            Equal(1.0, (double)card.GetAnimationBaseValue(UIElement.OpacityProperty));
            Near(0.6, card.Opacity, 1e-9);
            time.Advance(16);
            Near(0.568, card.Opacity, 1e-9);
            time.Advance(100);
            Near(0.568 + (0.432 / 4), card.Opacity, 1e-9);
            time.Advance(200);
            Near(0.568 + (0.432 * 3 / 4), card.Opacity, 1e-9);

            // The others are over (516 ms): the properties show their own values. Then the opacity's.
            True(ReferenceEquals(card.Background, blue), "the property's own brush again");
            Equal(40.0, card.Margin.Left);
            Equal(200.0, card.Width);
            time.Advance(100);
            Equal(1.0, card.Opacity);
        }

        // Reduced motion: values change at once.
        Platform.HeadlessSettings.SetReduceMotion(true);
        try
        {
            card.Opacity = 0.5;
            Equal(0.5, card.Opacity);
        }
        finally
        {
            Platform.HeadlessSettings.SetReduceMotion(false);
        }
    }

    [Test]
    public void Exit_CollapseWaitsForTheExit()
    {
        var box = new TextBox { Width = 80 };
        var card = new Border { Height = 40, Background = Brushes.SteelBlue, Child = box };
        Motion.SetExit(card, MotionAnimation.Parse("fade-out 300ms linear"));
        var after = new Border { Height = 40, Background = Brushes.Orange };
        var panel = new StackPanel { Children = { card, after } };
        Host(panel, 300, 200);
        box.Focus();
        True(box.IsKeyboardFocused);
        Point below = after.TranslatePoint(new Point(), panel);

        // On a clock the test advances: a third of the exit is a third of it on any machine (on the machine's clock a
        // slow machine was past the exit's 300 ms when the test looked for the element still exiting).
        using TestClock time = TestClock.Start();
        card.Visibility = Visibility.Collapsed;
        time.Advance(0);
        time.Advance(100);
        True(card.IsVisible, "stays visible while it exits");
        True(card.Motion().IsExiting);
        True(!card.IsHitTestVisible, "out of input while it exits");
        True(!box.IsKeyboardFocused, "the focus leaves at once");
        Equal(below, after.TranslatePoint(new Point(), panel));
        Near(2.0 / 3, card.Opacity, 1e-6);
        Equal(Visibility.Collapsed, (Visibility)card.GetAnimationBaseValue(UIElement.VisibilityProperty));
        time.Advance(190);
        True(card.IsVisible && card.Motion().IsExiting, "still exiting at 290 of 300 ms");

        time.Advance(20);
        True(!card.IsVisible, "collapsed when the exit is over");
        Equal(0.0, after.TranslatePoint(new Point(), panel).Y);
        Equal(1.0, card.Opacity);
        True(card.IsHitTestVisible);

        // Shown again: no exit, an enter if it has one.
        Motion.SetEnter(card, MotionPresets.FadeIn);
        card.Visibility = Visibility.Visible;
        time.Advance(0);
        True(card.Motion().IsRunning && card.Motion().Current == MotionPresets.FadeIn);
        card.Motion().Stop();

        // An ancestor collapsing does not play the exit (the element was not hidden itself).
        panel.Visibility = Visibility.Collapsed;
        DoEvents();
        True(!card.Motion().IsExiting && !card.IsVisible);
    }

    [Test]
    public void Exit_WindowCloseWaits_SecondCloseIsImmediate()
    {
        foreach (bool twice in new[] { false, true })
        {
            var window = new Window { Width = 300, Height = 200, Left = 60, Top = 60, Content = new Border { Background = Brushes.White } };
            Motion.SetExit(window, MotionPresets.WindowClose.With(duration: TimeSpan.FromMilliseconds(250)));
            bool closed = false;
            window.Closed += (_, _) => closed = true;
            window.Show();
            DoEvents();
            HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);

            // On a clock the test advances: 60 ms of the exit's 250 on any machine (on the machine's clock a slow
            // machine had closed the window by the time the test looked for it fading).
            using TestClock time = TestClock.Start();
            window.Close();
            True(!closed, "Close() waits for the exit");
            True(window.Motion().IsExiting);
            time.Advance(0);
            time.Advance(60);
            True(!closed && headless.Opacity < 1 && headless.Opacity > 0.3, $"the window fades: {headless.Opacity}");
            if (twice)
            {
                window.Close();
                True(closed, "a second Close() closes at once");
            }
            else
            {
                time.Advance(180);
                True(!closed, "still exiting at 240 of 250 ms");
                time.Advance(20);
                True(closed, "closed when the exit is over");
                Near(0, headless.Opacity, 0.05);
            }
        }
    }

    [Test]
    public void ReducedMotion_FollowsThePlatformSetting()
    {
        var card = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue };
        var other = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue };
        Motion.SetEnter(card, MotionPresets.FadeInUp);
        var panel = new StackPanel { Children = { other } };
        Host(panel, 300, 200);
        Platform.HeadlessSettings.SetReduceMotion(true);
        try
        {
            True(Motion.IsReducedMotion);

            // Attention seekers do not run; enters become a short fade without movement.
            Task<MotionResult> shake = other.AnimateAsync("shake");
            True(shake.IsCompleted);
            Equal(MotionResult.Skipped, shake.Result);
            panel.Children.Add(card);
            DoEvents();
            True(card.Motion().Current == MotionPresets.FadeInUp);
            Near(0, card.Motion().Transforms.Translate.Y, 1e-9);
            card.Motion().Seek(TimeSpan.Zero);
            Near(0, card.Opacity, 1e-6);
            card.Motion().Resume();

            // The fade (150 ms) from its start, on a clock the test advances (the seek and the resume take effect with
            // the next frames: on the machine's clock a slow machine had not played all of it in the time waited).
            using (TestClock time = TestClock.Start())
            {
                time.Advance(0);
                time.Advance(75);
                True(card.Opacity > 0 && card.Opacity < 1, $"fading: {card.Opacity}");
                time.Advance(100);
            }

            Near(1, card.Opacity, 1e-6);
            Near(0, card.Motion().Transforms.Translate.Y, 1e-9);

            // Without a fade, the end state at once (an animation that keeps its end).
            Task<MotionResult> slide = other.AnimateAsync(MotionPresets.SlideOutRight);
            Equal(MotionResult.Skipped, WaitFor(slide));
            Near(100, other.Motion().Transforms.Translate.X, 1e-6);
            other.Motion().Stop();

            // Opting out.
            Motion.SetRespectReducedMotion(panel, false);
            Task<MotionResult> again = other.AnimateAsync("shake");
            True(!again.IsCompleted);
            other.Motion().Stop();
            Equal(MotionResult.Stopped, again.Result);
        }
        finally
        {
            Platform.HeadlessSettings.SetReduceMotion(false);
        }

        True(!Motion.IsReducedMotion);
    }

    [Test]
    public void AnimateAsync_CompletesStopsAndReplaces()
    {
        var card = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue };
        Host(new Grid { Children = { card } }, 300, 200);

        Task<MotionResult> fade = card.AnimateAsync("fade-in 120ms");
        True(!fade.IsCompleted);
        Equal(MotionResult.Completed, WaitFor(fade));

        Task<MotionResult> pulse = card.AnimateAsync("pulse 300ms infinite");
        Pump(400);
        True(!pulse.IsCompleted && card.Motion().IsRunning);
        card.Motion().Pause();
        True(card.Motion().IsPaused);
        double paused = card.Motion().Transforms.Scale.ScaleX;
        Pump(100);
        Equal(paused, card.Motion().Transforms.Scale.ScaleX);
        card.Motion().Resume();
        True(!card.Motion().IsPaused);
        card.Motion().Stop();
        Equal(MotionResult.Stopped, pulse.Result);
        Pump(20);
        Equal(1.0, card.Motion().Transforms.Scale.ScaleX);

        Task<MotionResult> first = card.AnimateAsync("shake");
        Task<MotionResult> second = card.AnimateAsync("tada 200ms");
        Equal(MotionResult.Stopped, first.Result);
        Equal(MotionResult.Completed, WaitFor(second));

        // Manual trigger: Play() plays the Animation property.
        Motion.SetTrigger(card, MotionTrigger.Manual);
        Motion.SetAnimation(card, MotionAnimation.Parse("flash 100ms"));
        Equal(MotionResult.Completed, WaitFor(card.Motion().Play()));
        Equal(MotionResult.Skipped, new Border().Motion().Play().Result);
    }

    [Test]
    public void Triggers_HoverPressFocusEnter()
    {
        var button = new Button { Content = "Hover me", Width = 120, Height = 36 };
        Motion.SetHover(button, MotionAnimation.Parse("pulse 400ms infinite"));
        Motion.SetPress(button, MotionAnimation.Parse("zoom-out 400ms"));
        Motion.SetFocus(button, MotionAnimation.Parse("heartbeat 800ms infinite"));
        var card = new Border { Width = 60, Height = 20, Background = Brushes.Orange };
        Motion.SetEnter(card, MotionPresets.FadeInUp);
        HeadlessWindow window = Host(new StackPanel { Children = { button, card } }, 300, 200);
        True(card.Motion().Current == MotionPresets.FadeInUp, "enter on load");

        Point center = CenterOf(button);
        window.MouseMove(center.X, center.Y);
        Pump();
        True(button.Motion().IsRunning && button.Motion().Current.Name == "pulse");
        // Press outranks focus (the click focuses the button), focus outranks hover.
        window.MouseDown(center.X, center.Y);
        Pump();
        True(button.IsKeyboardFocused);
        Equal("zoom-out", button.Motion().Current.Name);
        window.MouseUp(center.X, center.Y);
        Pump();
        Equal("heartbeat", button.Motion().Current?.Name);
        window.MouseMove(250, 150);
        window.MouseLeave();
        Pump();
        Equal("heartbeat", button.Motion().Current?.Name);
        Keyboard.ClearFocus();
        Pump();
        True(!button.Motion().IsRunning);
        Pump(250);
        Near(1, button.Motion().Transforms.Scale.ScaleX, 1e-9);

        // Hover again, then focus from the keyboard while hovered: focus replaces hover; losing it brings hover back.
        window.MouseMove(center.X, center.Y);
        Pump();
        Equal("pulse", button.Motion().Current?.Name);
        button.Focus();
        Pump();
        Equal("heartbeat", button.Motion().Current?.Name);
        Keyboard.ClearFocus();
        Pump();
        Equal("pulse", button.Motion().Current?.Name);
        window.MouseMove(250, 150);
        window.MouseLeave();
        Pump();
        True(!button.Motion().IsRunning);
    }

    [Test]
    public void Window_OpacityReachesThePlatformWindow()
    {
        // Window.Opacity on a window without AllowsTransparency: the platform window's opacity, the frame undimmed.
        var window = new Window { Width = 200, Height = 120, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Background = Brushes.White, Opacity = 0.5 };
        window.Show();
        DoEvents();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Near(0.5, headless.Opacity, 1e-9);
        Equal(Colors.White, PixelAt(headless, 100, 60));
        window.Opacity = 0.25;
        DoEvents();
        Near(0.25, headless.Opacity, 1e-9);
        window.Close();

        // Motion's window-open: the platform window fades in; the content root scales.
        var opening = new Window { Width = 300, Height = 200, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Background = Brushes.White };
        Motion.SetEnter(opening, MotionPresets.WindowOpen);
        opening.Show();

        // Transparent as soon as it is shown (before Loaded starts the enter): no flash at full opacity first.
        HeadlessWindow h = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(h.IsVisible && h.Opacity < 0.2, $"transparent when shown: {h.Opacity}");
        DoEvents();
        True(h.OpacityHistory.Count > 0 && h.OpacityHistory[0] < 0.2, $"starts transparent: {string.Join(", ", h.OpacityHistory)}");
        FrameworkElement root = opening.Motion().TransformTarget;
        True(root is not null && root != opening && VisualTreeHelper.GetParent(root) == opening, "the content root");

        // Rising until the seek back to the start below: never at full opacity first.
        int beforeSeek = h.OpacityHistory.Count;
        opening.Motion().Seek(TimeSpan.Zero);
        Near(0.95, opening.Motion().Transforms.Scale.ScaleX, 1e-6);
        Near(150, opening.Motion().Transforms.Scale.CenterX, 1e-6);
        opening.Motion().Resume();

        // The enter again from its start, on a clock the test advances: the seek and the resume take effect with the
        // next frames, so on the machine's clock a slow machine (frames far apart) had not played the whole 180 ms in
        // the 300 ms the test waited, and the window was at 99.9 %.
        using (TestClock time = TestClock.Start())
        {
            time.Advance(0);
            time.Run(96);
            True(h.Opacity > 0.5 && h.Opacity < 1, $"entering: {h.Opacity}");
            time.Run(128);
        }

        True(Math.Abs(h.Opacity - 1) < 1e-9, $"at full opacity when the enter is over: {string.Join(", ", h.OpacityHistory)}; window {opening.Opacity}");
        for (int i = 1; i < beforeSeek; i++)
        {
            True(h.OpacityHistory[i] >= h.OpacityHistory[i - 1] - 1e-9, $"only rising: {string.Join(", ", h.OpacityHistory)}");
        }

        True(opening.ReadLocalValue(UIElement.OpacityProperty) == DependencyProperty.UnsetValue, "no local opacity left behind");
        opening.Close();

        // A window with its own opacity: transparent when shown too; its local value is its own again afterwards (the
        // preset's keyframes are absolute opacities, as in CSS: the held end frame shows 1).
        var dimmed = new Window { Width = 300, Height = 200, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Background = Brushes.White, Opacity = 0.8 };
        Motion.SetEnter(dimmed, MotionPresets.WindowOpen.With(duration: TimeSpan.FromMilliseconds(120)));
        dimmed.Show();
        HeadlessWindow d = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(d.Opacity < 0.2, $"transparent when shown: {d.Opacity}");
        WaitFor(() => dimmed.IsLoaded && !dimmed.Motion().IsRunning);
        Pump(100);
        Near(1, d.Opacity, 1e-6);
        Near(0.8, (double)dimmed.ReadLocalValue(UIElement.OpacityProperty), 1e-9);
        dimmed.Close();
    }

    [Test]
    public void DirtyRegions_HoverPulseRedrawsOnlyTheElement()
    {
        var button = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue, CornerRadius = new CornerRadius(6) };
        Motion.SetHover(button, MotionAnimation.Parse("pulse 300ms infinite"));
        var grid = new Grid { Background = Brushes.White, Children = { button } };
        HeadlessWindow window = Host(grid, 400, 300);
        Point center = CenterOf(button);
        window.MouseMove(center.X, center.Y);
        Pump();
        True(button.Motion().IsRunning);
        True(button.CacheMode is BitmapCache, "a bitmap cache while it animates");

        // Bounds of the element at its largest (pulse: scale 1.05 about its center), plus antialiasing.
        Rect bounds = new Rect(button.TranslatePoint(new Point(), grid), button.RenderSize);
        bounds.Inflate((bounds.Width * 0.025) + 3, (bounds.Height * 0.025) + 3);
        int frames = 0, partial = 0;
        int last = window.FrameCount;

        // Forty frames of the pulse, 16 ms apart on a clock the test advances (two periods and more): as many frames on
        // any machine (on the machine's clock, the frames a slow machine got into 700 ms could be too few).
        using (TestClock time = TestClock.Start())
        {
            for (int i = 0; i < 40; i++)
            {
                time.Advance(16);
                if (window.FrameCount == last)
                {
                    continue;
                }

                last = window.FrameCount;
                frames++;
                PixelRect[] rects = window.LastDirtyRects;
                if (rects.Length > 0)
                {
                    partial++;
                }

                foreach (PixelRect r in rects)
                {
                    True(r.X >= bounds.X && r.Y >= bounds.Y && r.X + r.Width <= bounds.Right && r.Y + r.Height <= bounds.Bottom,
                        $"dirty {r.X},{r.Y} {r.Width}x{r.Height} outside {bounds}");
                }
            }
        }

        True(frames >= 30 && partial >= frames - 1, $"{frames} frames, {partial} partial");
        window.MouseLeave();
        WaitFor(() => !button.Motion().IsRunning);
        Pump(250);
        True(button.CacheMode is null, "the cache is removed after the animation");
    }

    [Test]
    public void Exit_RemovedByOtherCodePlaysOnASnapshot()
    {
        var first = new Border { Width = 100, Height = 40, Background = Brushes.SteelBlue };
        Motion.SetExit(first, MotionAnimation.Parse("fade-out 300ms linear"));
        var second = new Border { Width = 100, Height = 40, Background = Brushes.Orange };
        var third = new Border { Width = 100, Height = 40, Background = Brushes.Gray };
        Motion.SetExit(third, MotionAnimation.Parse("fade-out 300ms"));
        Motion.SetExitOnRemove(third, false);
        var panel = new StackPanel { Children = { first, second, third } };
        HeadlessWindow window = Host(panel, 300, 200);
        DoEvents();
        Equal(40.0, second.TranslatePoint(new Point(), panel).Y);

        // Removed by other code: the layout moves on at once, the exit plays on a snapshot where the element was.
        // On a clock the test advances (the exits' 300 ms are far from the 20 ms looked at, but only on a fast machine).
        using TestClock time = TestClock.Start();
        int playing = MotionGhost.Playing;
        panel.Children.Remove(first);
        time.Advance(0);
        time.Advance(20);
        Equal(0.0, second.TranslatePoint(new Point(), panel).Y);
        Equal(playing + 1, MotionGhost.Playing);
        System.Windows.Documents.Adorner[] adorners = System.Windows.Documents.AdornerLayer.GetAdornerLayer(panel).GetAdorners(panel);
        MotionGhost ghost = adorners?.OfType<MotionGhost>().SingleOrDefault();
        True(ghost is not null, "a ghost in the adorner layer");
        True(ghost.Image.Motion().IsExiting, "the ghost plays the exit");
        Point where = PointIn(panel, new Point(150, 20));
        Color shown = PixelAt(window, (int)where.X, (int)where.Y);
        True(shown.B > 30, $"the snapshot (steel blue) shows over the next element (orange): {shown}");

        time.Advance(270);
        Equal(playing + 1, MotionGhost.Playing);
        time.Advance(60);
        Equal(playing, MotionGhost.Playing);
        time.Advance(0);
        True(System.Windows.Documents.AdornerLayer.GetAdornerLayer(panel).GetAdorners(panel) is null or { Length: 0 }, "the ghost is gone");
        shown = PixelAt(window, (int)where.X, (int)where.Y);
        True(shown.R > 200 && shown.B < 10, $"the next element shows: {shown}");

        // Not with ExitOnRemove false, nor through RemoveAsync (which plays the exit before removing).
        panel.Children.Remove(third);
        time.Advance(20);
        Equal(playing, MotionGhost.Playing);
        Motion.SetExit(second, MotionAnimation.Parse("fade-out 60ms"));
        Task<MotionResult> removed = second.Motion().RemoveAsync();
        time.Advance(0);
        time.Advance(40);
        True(!removed.IsCompleted, "exiting at 40 of 60 ms");
        time.Advance(40);
        True(removed.IsCompleted, "removed when the exit is over");
        time.Advance(0);
        Equal(playing, MotionGhost.Playing);
        True(panel.Children.Count == 0, $"removed: {removed.Result}, left {string.Join(",", panel.Children.Cast<UIElement>().Select(c => ((Border)c).Background.ToString()))}, parent {VisualTreeHelper.GetParent(second)}");

        // An item removed from an items control's source: its container plays the exit.
        var items = new System.Collections.ObjectModel.ObservableCollection<string> { "One", "Two", "Three" };
        var style = new Style(typeof(ContentPresenter));
        style.Setters.Add(new Setter(Motion.ExitProperty, MotionAnimation.Parse("fade-out 300ms")));
        var list = new ItemsControl { ItemsSource = items, ItemContainerStyle = style };
        panel.Children.Add(list);
        DoEvents();
        items.RemoveAt(1);
        time.Advance(0);
        time.Advance(20);
        Equal(playing + 1, MotionGhost.Playing);
        time.Advance(330);
        Equal(playing, MotionGhost.Playing);
    }

    [Test]
    public void ReducedMotion_DesktopSettingsForSdl()
    {
        // GNOME's switch: XSETTINGS Gtk/EnableAnimations, else gsettings' output.
        True(WpfNt.Platform.Desktop.DesktopMotion.FromXSettings(new Dictionary<string, object> { ["Gtk/EnableAnimations"] = 0 }) == true);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromXSettings(new Dictionary<string, object> { ["Gtk/EnableAnimations"] = 1 }) == false);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromXSettings(new Dictionary<string, object> { ["Net/ThemeName"] = "Adwaita" }) is null);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromXSettings(null) is null);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromGSettings("false\n") == true);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromGSettings("true") == false);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromGSettings("No such schema") is null);
        True(WpfNt.Platform.Desktop.DesktopMotion.FromGSettings(null) is null);

        Func<bool?> windows = WpfNt.Platform.Desktop.DesktopMotion.Windows, mac = WpfNt.Platform.Desktop.DesktopMotion.MacOS;
        Func<IReadOnlyDictionary<string, object>> xsettings = WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource;
        Func<string> gsettings = WpfNt.Platform.Desktop.DesktopMotion.GSettingsSource;
        try
        {
            // Each system's own source.
            WpfNt.Platform.Desktop.DesktopMotion.Windows = () => true;
            WpfNt.Platform.Desktop.DesktopMotion.MacOS = () => null;
            WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource = () => null;
            WpfNt.Platform.Desktop.DesktopMotion.GSettingsSource = () => "false";
            True(WpfNt.Platform.Desktop.DesktopMotion.Resolve(windows: true, macOS: false, unix: false));
            True(!WpfNt.Platform.Desktop.DesktopMotion.Resolve(windows: false, macOS: true, unix: false), "macOS does not tell: not reduced");
            True(WpfNt.Platform.Desktop.DesktopMotion.Resolve(windows: false, macOS: false, unix: true), "gsettings");

            // XSETTINGS first; a source that fails means "not reduced".
            WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource = () => new Dictionary<string, object> { ["Gtk/EnableAnimations"] = 1 };
            True(!WpfNt.Platform.Desktop.DesktopMotion.Resolve(windows: false, macOS: false, unix: true), "XSETTINGS wins");
            WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource = () => throw new DllNotFoundException();
            True(!WpfNt.Platform.Desktop.DesktopMotion.Resolve(windows: false, macOS: false, unix: true), "no libX11");

            // The SDL backend's settings report it (here: this machine's system).
            WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource = () => null;
            WpfNt.Platform.Desktop.DesktopMotion.Windows = () => true;
            WpfNt.Platform.Desktop.DesktopMotion.MacOS = () => true;
            WpfNt.Platform.Desktop.DesktopMotion.Reset();
            ISystemSettings sdl = new WpfNt.Platform.Sdl.SdlPlatform(checkLibrary: false).SystemSettings;
            True(sdl.ReduceMotion && !sdl.AnimationsEnabled, "reduced on SDL");
            WpfNt.Platform.Desktop.DesktopMotion.GSettingsSource = () => "true";
            WpfNt.Platform.Desktop.DesktopMotion.Windows = () => false;
            WpfNt.Platform.Desktop.DesktopMotion.MacOS = () => false;
            WpfNt.Platform.Desktop.DesktopMotion.Reset();
            True(!sdl.ReduceMotion, "not reduced on SDL");
        }
        finally
        {
            WpfNt.Platform.Desktop.DesktopMotion.Windows = windows;
            WpfNt.Platform.Desktop.DesktopMotion.MacOS = mac;
            WpfNt.Platform.Desktop.DesktopMotion.XSettingsSource = xsettings;
            WpfNt.Platform.Desktop.DesktopMotion.GSettingsSource = gsettings;
            WpfNt.Platform.Desktop.DesktopMotion.Reset();
        }
    }

    [Test]
    public void Snapshots_PresetFilmstrips()
    {
        Filmstrip("entrances", new[] { "fade-in", "fade-in-up", "fade-in-down", "fade-in-left", "fade-in-right", "slide-in-up", "slide-in-left", "zoom-in", "pop", "rotate-in", "flip-in-x", "flip-in-y" });
        Filmstrip("exits", new[] { "fade-out", "fade-out-up", "fade-out-down", "slide-out-up", "slide-out-right", "zoom-out", "rotate-out" });
        Filmstrip("attention", new[] { "pulse", "heartbeat", "bounce", "shake", "head-shake", "wobble", "tada", "flash", "jello", "spin", "flip-x", "flip-y" }, cellHeight: 112);
        Filmstrip("flips", new[] { "flip-in-x", "flip-in-y", "flip-x", "flip-y" }, cellHeight: 96);
        Filmstrip("windows", new[] { "window-open", "window-close", "dialog-in", "dialog-out", "sheet-in", "sheet-out" }, window: true);
    }

    // A grid of frames: a row per preset, the frames at 0, 1/6, ..., 6/6 of its duration.
    private void Filmstrip(string name, string[] presets, bool window = false, double cellHeight = 74)
    {
        const int Frames = 7;
        const double CellWidth = 96, LabelWidth = 160;
        double CellHeight = cellHeight;
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xFB)) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        for (int i = 0; i < Frames; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellWidth) });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        for (int i = 0; i < Frames; i++)
        {
            var header = new TextBlock { Text = $"{i * 100 / (Frames - 1)}%", FontSize = 11, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(header, i + 1);
            grid.Children.Add(header);
        }

        var cards = new List<(FrameworkElement Card, MotionAnimation Animation, TimeSpan Time)>();
        for (int row = 0; row < presets.Length; row++)
        {
            MotionAnimation animation = MotionPresets.Get(presets[row]);
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CellHeight) });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            label.Children.Add(new TextBlock { Text = presets[row], FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x23, 0x30)) });
            label.Children.Add(new TextBlock { Text = MotionShorthand.FormatTime(animation.Duration) + " " + animation.Easing, FontSize = 10, Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetRow(label, row + 1);
            grid.Children.Add(label);
            for (int frame = 0; frame < Frames; frame++)
            {
                FrameworkElement card = window ? MiniWindow() : Card(row);
                if (presets[row].StartsWith("slide", StringComparison.Ordinal) || presets[row].StartsWith("sheet", StringComparison.Ordinal))
                {
                    // Slides move by the element's own size: here the cell's, so they leave it entirely.
                    card.Width = double.NaN;
                    card.Height = double.NaN;
                    card.HorizontalAlignment = HorizontalAlignment.Stretch;
                    card.VerticalAlignment = VerticalAlignment.Stretch;
                }

                var cell = new Border
                {
                    Margin = new Thickness(3),
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xE6, 0xEE)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    ClipToBounds = true,
                    Child = card,
                };
                Grid.SetRow(cell, row + 1);
                Grid.SetColumn(cell, frame + 1);
                grid.Children.Add(cell);
                cards.Add((card, animation, TimeSpan.FromTicks(animation.Duration.Ticks * frame / (Frames - 1))));
            }
        }

        HeadlessWindow host = Host(grid, LabelWidth + (CellWidth * Frames) + 8, 24 + (CellHeight * presets.Length) + 8);
        foreach ((FrameworkElement card, MotionAnimation animation, TimeSpan time) in cards)
        {
            card.AnimateAsync(animation);
            card.Motion().Seek(time);
        }

        DoEvents();
        Snapshot(host, "Motion", "filmstrip-" + name);
        foreach ((FrameworkElement card, _, _) in cards)
        {
            card.Motion().Stop();
        }

        CloseWindows();
    }

    private static readonly Color[] s_cardColors =
    {
        Color.FromRgb(0x4F, 0x46, 0xE5), Color.FromRgb(0x05, 0x96, 0x69), Color.FromRgb(0xDB, 0x27, 0x77), Color.FromRgb(0xEA, 0x58, 0x0C),
        Color.FromRgb(0x25, 0x63, 0xEB), Color.FromRgb(0x7C, 0x3A, 0xED),
    };

    private static FrameworkElement Card(int row)
    {
        Color color = s_cardColors[row % s_cardColors.Length];
        var card = new Border
        {
            Width = 56,
            Height = 40,
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new LinearGradientBrush(color, Color.FromArgb(255, (byte)(color.R + ((255 - color.R) / 3)), (byte)(color.G + ((255 - color.G) / 3)), (byte)(color.B + ((255 - color.B) / 3))), 45),
            Child = new StackPanel
            {
                Margin = new Thickness(8, 8, 8, 0),
                Children =
                {
                    new Border { Height = 5, Width = 28, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)) },
                    new Border { Height = 4, Width = 36, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)) },
                    new Border { Height = 4, Width = 22, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)) },
                },
            },
        };
        return card;
    }

    private static FrameworkElement MiniWindow()
    {
        var titleBar = new Border { Height = 12, Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF5)), CornerRadius = new CornerRadius(5, 5, 0, 0) };
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (Color c in new[] { Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFE, 0xBC, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40) })
        {
            dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, Margin = new Thickness(0, 0, 2, 0), Fill = new SolidColorBrush(c) });
        }

        titleBar.Child = dots;
        var body = new StackPanel { Margin = new Thickness(6, 5, 6, 0) };
        body.Children.Add(new Border { Height = 4, Width = 34, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5)) });
        body.Children.Add(new Border { Height = 3, Width = 50, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromRgb(0xCB, 0xD0, 0xDC)) });
        body.Children.Add(new Border { Height = 3, Width = 40, Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromRgb(0xCB, 0xD0, 0xDC)) });
        var content = new DockPanel();
        DockPanel.SetDock(titleBar, Dock.Top);
        content.Children.Add(titleBar);
        content.Children.Add(body);
        return new Border
        {
            Width = 72,
            Height = 50,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xCE, 0xDA)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = content,
        };
    }

    // The values the element shows at each time (paused and sought) equal the CSS reference.
    private static void Compare(FrameworkElement element, MotionAnimation animation, params int[] milliseconds)
    {
        Size size = element.RenderSize;
        double opacity = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
        foreach (int ms in milliseconds)
        {
            TimeSpan time = TimeSpan.FromMilliseconds(ms);
            element.AnimateAsync(animation);
            MotionController motion = element.Motion();
            motion.Seek(time);

            // Seeks and removals apply on the next animation tick.
            Pump(20);
            (ScaleTransform scale, SkewTransform skew, RotateTransform rotate, TranslateTransform translate) = motion.Transforms;
            (MotionChannel Channel, double Shown, double Tolerance)[] channels =
            {
                (MotionChannel.RotateX, motion.Projection.RotationX, 0.25),
                (MotionChannel.RotateY, motion.Projection.RotationY, 0.25),
                (MotionChannel.Opacity, element.Opacity, 0.01),
                (MotionChannel.X, translate.X, 0.25),
                (MotionChannel.Y, translate.Y, 0.25),
                (MotionChannel.ScaleX, scale.ScaleX, 0.005),
                (MotionChannel.ScaleY, scale.ScaleY, 0.005),
                (MotionChannel.Rotate, rotate.Angle, 0.25),
                (MotionChannel.SkewX, skew.AngleX, 0.1),
                (MotionChannel.SkewY, skew.AngleY, 0.1),
            };
            foreach ((MotionChannel channel, double shown, double tolerance) in channels)
            {
                double expected = MotionCompiler.Evaluate(animation, channel, time, size, opacity) ?? MotionCompiler.BaseValue(channel, opacity);
                if (Math.Abs(expected - shown) > tolerance)
                {
                    throw new Exception($"{animation} at {ms} ms: {channel} shows {shown}, CSS {expected}");
                }
            }

            motion.Stop();
        }
    }

    // Processes work for a while without waiting for the renderer to go idle (an endless animation never does).
    private static void Pump(int milliseconds = 30)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            long turn = System.Diagnostics.Stopwatch.GetTimestamp();
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            SlowDown(turn);
            Thread.Sleep(4);
        }
        while (watch.ElapsedMilliseconds < milliseconds);
    }

    private static void WaitFor(Func<bool> condition, int timeout = 3000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeout)
            {
                throw new Exception("timed out");
            }

            Pump(5);
        }
    }

    private static T WaitFor<T>(Task<T> task)
    {
        WaitFor(() => task.IsCompleted);
        return task.Result;
    }
}
