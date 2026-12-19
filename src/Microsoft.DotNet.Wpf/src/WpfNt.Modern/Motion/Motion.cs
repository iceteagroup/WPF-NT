// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Media.Animation;

namespace System.Windows.Controls;

/// <summary>
/// CSS-style animations for any <see cref="FrameworkElement"/>, windows included: attached properties that take a
/// <see cref="MotionAnimation"/> or the CSS-like shorthand (<c>"fade-in-up 400ms ease-out"</c>):
/// <list type="bullet">
/// <item><see cref="EnterProperty"/>: when the element is loaded, or becomes visible after being hidden or collapsed
/// (a window: when it opens).</item>
/// <item><see cref="ExitProperty"/>: before the element is hidden or collapsed (it stays visible meanwhile), before a
/// window closes (<c>Window.Close()</c> waits for it; a second <c>Close()</c> closes at once), or on a snapshot in its
/// place when it is removed from its parent (<see cref="ExitOnRemoveProperty"/>).</item>
/// <item><see cref="HoverProperty"/>, <see cref="PressProperty"/>, <see cref="FocusProperty"/>: while hovered, pressed,
/// or focused (the element settles back when it ends).</item>
/// <item><see cref="AnimationProperty"/> with <see cref="TriggerProperty"/>: one animation on any trigger, or
/// <see cref="MotionTrigger.Manual"/> for code.</item>
/// <item><see cref="TransitionProperty"/>: CSS transitions of ordinary properties (<c>"Opacity 200ms ease-out,
/// Background 150ms"</c>).</item>
/// </list>
/// Motion animates only render transforms (its own, after the element's <c>RenderTransform</c>), opacity and a blur
/// effect, never layout. A window's transforms apply to its content and its opacity to the whole platform window.
/// Animations follow the user's reduced-motion setting unless <see cref="RespectReducedMotionProperty"/> is false.
/// From code: <c>await element.AnimateAsync("shake")</c>, <c>element.Motion().Stop()</c>.
/// </summary>
public static class Motion
{
    /// <summary>Identifies the Enter attached property.</summary>
    public static readonly DependencyProperty EnterProperty = Animation("Enter");

    /// <summary>Identifies the Exit attached property.</summary>
    public static readonly DependencyProperty ExitProperty = Animation("Exit");

    /// <summary>Identifies the Hover attached property.</summary>
    public static readonly DependencyProperty HoverProperty = Animation("Hover");

    /// <summary>Identifies the Press attached property.</summary>
    public static readonly DependencyProperty PressProperty = Animation("Press");

    /// <summary>Identifies the Focus attached property.</summary>
    public static readonly DependencyProperty FocusProperty = Animation("Focus");

    /// <summary>Identifies the Animation attached property (run on <see cref="TriggerProperty"/>).</summary>
    public static readonly DependencyProperty AnimationProperty = Animation("Animation");

    /// <summary>Identifies the Trigger attached property (<see cref="MotionTrigger.Loaded"/>).</summary>
    public static readonly DependencyProperty TriggerProperty = DependencyProperty.RegisterAttached("Trigger", typeof(MotionTrigger), typeof(Motion),
        new PropertyMetadata(MotionTrigger.Loaded, OnChanged), v => v is MotionTrigger t && Enum.IsDefined(t));

    /// <summary>Identifies the Transition attached property.</summary>
    public static readonly DependencyProperty TransitionProperty = DependencyProperty.RegisterAttached("Transition", typeof(MotionTransitionCollection), typeof(Motion),
        new PropertyMetadata(null, OnChanged));

    /// <summary>Identifies the TransformOrigin attached property (0.5,0.5: the center, as CSS).</summary>
    public static readonly DependencyProperty TransformOriginProperty = DependencyProperty.RegisterAttached("TransformOrigin", typeof(Point), typeof(Motion),
        new PropertyMetadata(new Point(0.5, 0.5)));

    /// <summary>Identifies the RespectReducedMotion attached property (true; inherited).</summary>
    public static readonly DependencyProperty RespectReducedMotionProperty = DependencyProperty.RegisterAttached("RespectReducedMotion", typeof(bool), typeof(Motion),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>Identifies the UseBitmapCache attached property (true: a <c>BitmapCache</c> while an animation runs).</summary>
    public static readonly DependencyProperty UseBitmapCacheProperty = DependencyProperty.RegisterAttached("UseBitmapCache", typeof(bool), typeof(Motion),
        new PropertyMetadata(true));

    /// <summary>
    /// Identifies the ExitOnRemove attached property (true): an element with an exit animation that other code removes
    /// from its parent (a panel's children, an items control's items, a content's) plays its exit on a snapshot in its
    /// place (in the adorner layer above the parent) while the layout moves on at once.
    /// </summary>
    public static readonly DependencyProperty ExitOnRemoveProperty = DependencyProperty.RegisterAttached("ExitOnRemove", typeof(bool), typeof(Motion),
        new PropertyMetadata(true, OnChanged));

    internal static readonly DependencyProperty ControllerProperty = DependencyProperty.RegisterAttached("Controller", typeof(MotionController), typeof(Motion),
        new PropertyMetadata(null));

    private static bool? s_reducedMotionOverride;

    private static DependencyProperty Animation(string name) =>
        DependencyProperty.RegisterAttached(name, typeof(MotionAnimation), typeof(Motion), new PropertyMetadata(null, OnChanged));

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            MotionController.For(element).OnMotionPropertyChanged(e.Property);
        }
    }

    /// <summary>
    /// Gets whether the user asked for reduced motion (the platform's setting: Windows client-area animations off, macOS
    /// and iOS "Reduce motion", Android animator duration scale 0, GNOME animations off).
    /// </summary>
    public static bool IsReducedMotion
    {
        get
        {
            if (s_reducedMotionOverride is { } value)
            {
                return value;
            }

            try
            {
                // WPF on Win32 itself (no platform layer): SPI_GETCLIENTAREAANIMATION through SystemParameters.
                return WpfNt.Platform.PlatformServices.Current?.SystemSettings?.ReduceMotion == true;
            }
            catch (Exception)
            {
                return !SystemParameters.ClientAreaAnimation;
            }
        }
    }

    /// <summary>Overrides the platform's reduced-motion setting for the process (null: the platform's).</summary>
    public static bool? ReducedMotionOverride
    {
        get => s_reducedMotionOverride;
        set => s_reducedMotionOverride = value;
    }

    /// <summary>Gets the enter animation.</summary>
    public static MotionAnimation GetEnter(DependencyObject element) => (MotionAnimation)element.GetValue(EnterProperty);

    /// <summary>Sets the enter animation (when loaded, or shown again; a window: when it opens).</summary>
    public static void SetEnter(DependencyObject element, MotionAnimation value) => element.SetValue(EnterProperty, value);

    /// <summary>Gets the exit animation.</summary>
    public static MotionAnimation GetExit(DependencyObject element) => (MotionAnimation)element.GetValue(ExitProperty);

    /// <summary>Sets the exit animation (before hidden or collapsed; a window: before it closes).</summary>
    public static void SetExit(DependencyObject element, MotionAnimation value) => element.SetValue(ExitProperty, value);

    /// <summary>Gets the hover animation.</summary>
    public static MotionAnimation GetHover(DependencyObject element) => (MotionAnimation)element.GetValue(HoverProperty);

    /// <summary>Sets the animation played while the pointer is over the element.</summary>
    public static void SetHover(DependencyObject element, MotionAnimation value) => element.SetValue(HoverProperty, value);

    /// <summary>Gets the press animation.</summary>
    public static MotionAnimation GetPress(DependencyObject element) => (MotionAnimation)element.GetValue(PressProperty);

    /// <summary>Sets the animation played while the element is pressed.</summary>
    public static void SetPress(DependencyObject element, MotionAnimation value) => element.SetValue(PressProperty, value);

    /// <summary>Gets the focus animation.</summary>
    public static MotionAnimation GetFocus(DependencyObject element) => (MotionAnimation)element.GetValue(FocusProperty);

    /// <summary>Sets the animation played while the keyboard focus is within the element.</summary>
    public static void SetFocus(DependencyObject element, MotionAnimation value) => element.SetValue(FocusProperty, value);

    /// <summary>Gets the animation run on <see cref="TriggerProperty"/>.</summary>
    public static MotionAnimation GetAnimation(DependencyObject element) => (MotionAnimation)element.GetValue(AnimationProperty);

    /// <summary>Sets the animation run on <see cref="TriggerProperty"/>.</summary>
    public static void SetAnimation(DependencyObject element, MotionAnimation value) => element.SetValue(AnimationProperty, value);

    /// <summary>Gets when <see cref="AnimationProperty"/> runs.</summary>
    public static MotionTrigger GetTrigger(DependencyObject element) => (MotionTrigger)element.GetValue(TriggerProperty);

    /// <summary>Sets when <see cref="AnimationProperty"/> runs.</summary>
    public static void SetTrigger(DependencyObject element, MotionTrigger value) => element.SetValue(TriggerProperty, value);

    /// <summary>Gets the transitions.</summary>
    public static MotionTransitionCollection GetTransition(DependencyObject element) => (MotionTransitionCollection)element.GetValue(TransitionProperty);

    /// <summary>Sets the transitions (<c>"Opacity 200ms ease-out, Background 150ms"</c>).</summary>
    public static void SetTransition(DependencyObject element, MotionTransitionCollection value) => element.SetValue(TransitionProperty, value);

    /// <summary>Gets the origin of scales, rotations and skews, relative to the element's size.</summary>
    public static Point GetTransformOrigin(DependencyObject element) => (Point)element.GetValue(TransformOriginProperty);

    /// <summary>Sets the origin of scales, rotations and skews (0.5,0.5: the center).</summary>
    public static void SetTransformOrigin(DependencyObject element, Point value) => element.SetValue(TransformOriginProperty, value);

    /// <summary>Gets whether the element's animations follow the reduced-motion setting.</summary>
    public static bool GetRespectReducedMotion(DependencyObject element) => (bool)element.GetValue(RespectReducedMotionProperty);

    /// <summary>Sets whether the element's animations follow the reduced-motion setting (true; inherited).</summary>
    public static void SetRespectReducedMotion(DependencyObject element, bool value) => element.SetValue(RespectReducedMotionProperty, value);

    /// <summary>Gets whether the element's exit plays on a snapshot when other code removes it from its parent.</summary>
    public static bool GetExitOnRemove(DependencyObject element) => (bool)element.GetValue(ExitOnRemoveProperty);

    /// <summary>Sets whether the element's exit plays on a snapshot when other code removes it from its parent (true).</summary>
    public static void SetExitOnRemove(DependencyObject element, bool value) => element.SetValue(ExitOnRemoveProperty, value);

    /// <summary>Gets whether a <c>BitmapCache</c> is set while an animation runs.</summary>
    public static bool GetUseBitmapCache(DependencyObject element) => (bool)element.GetValue(UseBitmapCacheProperty);

    /// <summary>Sets whether a <c>BitmapCache</c> is set while an animation runs (true; never over a cache of the element's own).</summary>
    public static void SetUseBitmapCache(DependencyObject element, bool value) => element.SetValue(UseBitmapCacheProperty, value);
}

/// <summary>Code access to <see cref="System.Windows.Controls.Motion"/>.</summary>
public static class MotionExtensions
{
    /// <summary>Gets the element's Motion controller (play, stop, pause, resume, seek).</summary>
    public static MotionController Motion(this FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return MotionController.For(element);
    }

    /// <summary>
    /// Plays an animation on the element and completes when it ends: <see cref="MotionResult.Completed"/>, or
    /// <see cref="MotionResult.Stopped"/> when it is stopped or replaced, or <see cref="MotionResult.Skipped"/> under
    /// reduced motion. An animation that repeats forever completes only when stopped.
    /// </summary>
    public static Task<MotionResult> AnimateAsync(this FrameworkElement element, MotionAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(animation);
        return MotionController.For(element).Play(animation);
    }

    /// <summary>Plays an animation given as the shorthand (<c>"shake"</c>, <c>"fade-out 200ms"</c>); see the other overload.</summary>
    public static Task<MotionResult> AnimateAsync(this FrameworkElement element, string animation) => element.AnimateAsync(MotionAnimation.Parse(animation));
}
