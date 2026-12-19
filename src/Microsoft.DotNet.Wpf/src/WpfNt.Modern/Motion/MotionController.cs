// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using MS.Internal.WpfNt.Media;

namespace System.Windows.Controls;

/// <summary>
/// The Motion state of one element (<c>element.Motion()</c>): plays its animations, wires the triggers of the
/// <see cref="Motion"/> attached properties, and controls the running animation (<see cref="Stop"/>,
/// <see cref="Pause"/>, <see cref="Resume"/>, <see cref="Seek"/>). One animation runs at a time: a new one replaces it.
/// </summary>
public sealed class MotionController
{
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan s_reducedFade = TimeSpan.FromMilliseconds(150);
    private static readonly ConditionalWeakTable<MotionAnimation, MotionAnimation> s_reducedFades = new();
    private static readonly ConditionalWeakTable<MotionAnimation, MotionAnimation> s_instants = new();

    private readonly FrameworkElement _element;
    private readonly MotionTransitions _transitions;
    private Run _current;

    // Motion's transforms, after the target's own RenderTransform.
    private FrameworkElement _transformTarget;
    private TransformGroup _group;
    private ScaleTransform _scale;
    private SkewTransform _skew;
    private RotateTransform _rotate;
    private ProjectionTransform _projection;
    private TranslateTransform _translate;
    private BlurEffect _blur;
    private bool _cacheSet;

    private bool _wasVisible;
    private bool _pressed;
    private bool _windowExiting;

    // A window whose opacity starts at its enter's first frame before it is loaded (PrimeWindowEnter): its own opacity
    // and its own local value (DependencyProperty.UnsetValue: none).
    private bool _primed;
    private double _primedBase;
    private object _primedLocal;

    // Exit on removal: the element's visual ancestors when it was loaded (itself first), and whether RemoveAsync removes it.
    private List<DependencyObject> _ancestors;
    private bool _removing;

    private MotionController(FrameworkElement element)
    {
        _element = element;
        _transitions = new MotionTransitions(element);
        element.Loaded += OnLoaded;
        element.Unloaded += OnUnloaded;
        element.IsVisibleChanged += OnIsVisibleChanged;
        element.MouseEnter += OnMouseEnter;
        element.MouseLeave += OnMouseLeave;
        element.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPressed), handledEventsToo: true);
        element.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnReleased), handledEventsToo: true);
        element.AddHandler(UIElement.PreviewTouchDownEvent, new EventHandler<TouchEventArgs>((s, e) => OnPressed(s, null)), handledEventsToo: true);
        element.AddHandler(UIElement.PreviewTouchUpEvent, new EventHandler<TouchEventArgs>((s, e) => OnReleased(s, null)), handledEventsToo: true);
        element.LostMouseCapture += (s, e) => OnReleased(s, null);
        element.IsKeyboardFocusWithinChanged += OnFocusWithinChanged;
        element.SizeChanged += (s, e) => UpdateCenters();
        if (element is Window window)
        {
            window.Closing += OnWindowClosing;
        }

        _wasVisible = element.IsVisible && element.IsLoaded;
    }

    internal static MotionController For(FrameworkElement element)
    {
        if (element.GetValue(Motion.ControllerProperty) is not MotionController controller)
        {
            controller = new MotionController(element);
            element.SetValue(Motion.ControllerProperty, controller);
        }

        return controller;
    }

    /// <summary>Gets the element.</summary>
    public FrameworkElement Element => _element;

    /// <summary>Gets the animation running or holding its end state (fill forwards), or null.</summary>
    public MotionAnimation Current => _current?.Animation;

    /// <summary>Gets whether an animation is playing (not ended; paused counts).</summary>
    public bool IsRunning => _current is { Ended: false };

    /// <summary>Gets whether the running animation is paused.</summary>
    public bool IsPaused => _current is { Paused: true };

    /// <summary>Gets whether the element (a window: its exit) is playing its exit animation.</summary>
    public bool IsExiting => _current is { Ended: false, IsExit: true };

    /// <summary>Plays an animation (see <see cref="MotionExtensions.AnimateAsync(FrameworkElement, MotionAnimation)"/>).</summary>
    public Task<MotionResult> Play(MotionAnimation animation) => Start(animation, MotionTrigger.Manual);

    /// <summary>Plays the element's <see cref="Motion.AnimationProperty"/>.</summary>
    public Task<MotionResult> Play() =>
        Motion.GetAnimation(_element) is { } animation ? Start(animation, MotionTrigger.Manual) : Task.FromResult(MotionResult.Skipped);

    /// <summary>
    /// Plays the element's exit animation (<see cref="Motion.ExitProperty"/>, or a Hidden/Unloaded
    /// <see cref="Motion.AnimationProperty"/>) and completes when it ends. The element keeps the exit's last frame
    /// until <see cref="Stop"/> or another animation; hide or remove it meanwhile.
    /// </summary>
    public Task<MotionResult> ExitAsync() =>
        ExitAnimation is { } exit ? Start(exit, MotionTrigger.Hidden) : Task.FromResult(MotionResult.Skipped);

    /// <summary>
    /// Plays the exit animation, then removes the element from its parent (a <see cref="Panel"/>'s children, a
    /// <see cref="ContentControl"/>'s or <see cref="ContentPresenter"/>'s content, a <see cref="Decorator"/>'s child, or an
    /// <see cref="ItemsControl"/>'s items). Removal by other means does not wait: WPF unloads the element at once.
    /// </summary>
    public async Task<MotionResult> RemoveAsync()
    {
        MotionResult result = await ExitAsync();
        if (_element.Dispatcher.CheckAccess())
        {
            RemoveNow();
        }
        else
        {
            // Awaited without the dispatcher's synchronization context: back on the element's thread.
            await _element.Dispatcher.InvokeAsync(RemoveNow);
        }

        return result;
    }

    private void RemoveNow()
    {
        // Its exit has played: no snapshot plays it again when it is unloaded (WPF raises Unloaded later, before the next frame).
        _removing = true;
        Remove();
        Stop();
    }

    private void Remove()
    {
        DependencyObject parent = VisualTreeHelper.GetParent(_element) ?? LogicalTreeHelper.GetParent(_element);
        switch (parent)
        {
            case Panel panel when panel.IsItemsHost && ItemsControl.GetItemsOwner(panel) is { } owner && owner.ItemsSource is null:
                object item = owner.ItemContainerGenerator.ItemFromContainer(_element);
                owner.Items.Remove(item == DependencyProperty.UnsetValue ? _element : item);
                break;
            case Panel panel:
                panel.Children.Remove(_element);
                break;
            case ContentPresenter presenter when presenter.TemplatedParent is ContentControl control && control.Content == _element:
                control.Content = null;
                break;
            case ContentPresenter presenter:
                presenter.Content = null;
                break;
            case ContentControl control:
                control.Content = null;
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
        }
    }

    /// <summary>Stops the animation; the element shows its own values again.</summary>
    public void Stop()
    {
        if (_current is { } run)
        {
            _current = null;
            Unprime();
            run.Board.Remove(_element);
            Finish(run, MotionResult.Stopped);
        }
    }

    /// <summary>Pauses the animation.</summary>
    public void Pause()
    {
        if (_current is { Ended: false } run)
        {
            run.Board.Pause(_element);
            run.Paused = true;
        }
    }

    /// <summary>Resumes a paused animation.</summary>
    public void Resume()
    {
        if (_current is { Paused: true } run)
        {
            run.Board.Resume(_element);
            run.Paused = false;
        }
    }

    /// <summary>
    /// Pauses the animation at <paramref name="time"/> after its start (delay included) and shows that frame: scrubbing,
    /// and deterministic frames in tests. <see cref="Resume"/> continues from there (also after the animation ended).
    /// </summary>
    public void Seek(TimeSpan time)
    {
        if (_current is { } run)
        {
            run.Board.Pause(_element);
            run.Paused = true;

            // The frame at once, and again on the next tick, when the pause has taken effect (exact).
            run.Board.SeekAlignedToLastTick(_element, time, TimeSeekOrigin.BeginTime);
            run.Board.Seek(_element, time, TimeSeekOrigin.BeginTime);
        }
    }

    internal void OnMotionPropertyChanged(DependencyProperty property)
    {
        if (property == Motion.TransitionProperty)
        {
            _transitions.Update(Motion.GetTransition(_element));
        }
        else if (_element.IsLoaded)
        {
            RecordAncestors();
        }
    }

    // Animations for the triggers.
    private MotionAnimation Slot(DependencyProperty property, params MotionTrigger[] triggers)
    {
        if (_element.GetValue(property) is MotionAnimation animation)
        {
            return animation;
        }

        if (Motion.GetAnimation(_element) is { } any && Array.IndexOf(triggers, Motion.GetTrigger(_element)) >= 0)
        {
            return any;
        }

        return null;
    }

    private MotionAnimation ExitAnimation => Slot(Motion.ExitProperty, MotionTrigger.Unloaded, MotionTrigger.Hidden);

    // Where the element is, for an exit after other code removes it (MotionGhost): recorded when it is loaded.
    private void RecordAncestors()
    {
        if (_element is Window || !Motion.GetExitOnRemove(_element) || ExitAnimation is null)
        {
            _ancestors = null;
            return;
        }

        _ancestors ??= new List<DependencyObject>();
        _ancestors.Clear();
        for (DependencyObject d = _element; d is not null && _ancestors.Count < 1024; d = VisualTreeHelper.GetParent(d))
        {
            _ancestors.Add(d);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _removing = false;
        RecordAncestors();
        _transitions.Attach();
        if (_element.IsVisible && !_wasVisible)
        {
            _wasVisible = true;
            if (Slot(Motion.EnterProperty, MotionTrigger.Loaded) is { } enter)
            {
                Start(enter, MotionTrigger.Loaded);
            }
        }

        if (_current is null)
        {
            Unprime();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        List<DependencyObject> ancestors = _ancestors;
        _ancestors = null;
        bool removing = _removing;
        _removing = false;
        if (ancestors is not null && !removing && !IsExiting && _element.Visibility == Visibility.Visible && _element.Opacity > 0 && Motion.GetExitOnRemove(_element) &&
            ExitAnimation is { IsInfinite: false } exit && Reduce(exit, MotionTrigger.Unloaded).Animation is not null)
        {
            // Removed from its parent by other code: the exit plays on a snapshot in its place.
            MotionGhost.TryPlay(_element, exit, ancestors);
        }

        _transitions.Detach();
        _wasVisible = false;
        if (_current is { IsExit: false })
        {
            Stop();
        }
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsExiting && _element is not Window)
        {
            return;
        }

        bool visible = (bool)e.NewValue;
        if (visible && _element is Window && !_element.IsLoaded && !_wasVisible)
        {
            PrimeWindowEnter();
        }

        if (!visible && _wasVisible && _element.IsLoaded && _element is not Window && _element.Visibility != Visibility.Visible
            && ExitAnimation is { } exit && !exit.IsInfinite)
        {
            // This element was hidden or collapsed (not an ancestor): it stays visible while its exit plays.
            Start(exit, MotionTrigger.Hidden, keepVisible: true);
            return;
        }

        if (visible && !_wasVisible && _element.IsLoaded)
        {
            _wasVisible = true;
            if (Slot(Motion.EnterProperty, MotionTrigger.Visible) is { } enter)
            {
                Start(enter, MotionTrigger.Visible);
            }

            return;
        }

        _wasVisible = visible && _element.IsLoaded;
    }

    private void OnMouseEnter(object sender, MouseEventArgs e) => Interact(MotionTrigger.Hover, Motion.HoverProperty);

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        bool pressed = _pressed;
        _pressed = false;
        Settle(MotionTrigger.Hover);
        if (pressed)
        {
            Settle(MotionTrigger.Press);
        }

        ResumeInteraction();
    }

    private void OnPressed(object sender, MouseButtonEventArgs e)
    {
        if (Slot(Motion.PressProperty, MotionTrigger.Press) is not null)
        {
            _pressed = true;
            Interact(MotionTrigger.Press, Motion.PressProperty);
        }
    }

    private void OnReleased(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        _pressed = false;
        Settle(MotionTrigger.Press);
        ResumeInteraction();
    }

    private void OnFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
        {
            Interact(MotionTrigger.Focus, Motion.FocusProperty);
        }
        else
        {
            Settle(MotionTrigger.Focus);
            ResumeInteraction();
        }
    }

    // Interaction triggers rank press, focus, hover: a lower one does not replace a higher one that plays.
    private static int Rank(MotionTrigger trigger) => trigger switch
    {
        MotionTrigger.Press => 3,
        MotionTrigger.Focus => 2,
        MotionTrigger.Hover => 1,
        _ => 0,
    };

    private void Interact(MotionTrigger trigger, DependencyProperty property)
    {
        if (Slot(property, trigger) is not { } animation || IsBusy)
        {
            return;
        }

        if (_current is { Ended: false } running && Rank(running.Trigger) > Rank(trigger))
        {
            return;
        }

        Start(animation, trigger);
    }

    // When an interaction ends, an endless animation of a state that still holds plays again (focus, then hover).
    private void ResumeInteraction()
    {
        if (_current is { Ended: false } || IsBusy)
        {
            return;
        }

        if (_element.IsKeyboardFocusWithin && Slot(Motion.FocusProperty, MotionTrigger.Focus) is { IsInfinite: true } focus)
        {
            Start(focus, MotionTrigger.Focus);
        }
        else if (_element.IsMouseOver && Slot(Motion.HoverProperty, MotionTrigger.Hover) is { IsInfinite: true } hover)
        {
            Start(hover, MotionTrigger.Hover);
        }
    }

    // An enter or exit plays: interaction animations wait.
    private bool IsBusy => _current is { Ended: false, Trigger: MotionTrigger.Loaded or MotionTrigger.Visible or MotionTrigger.Hidden or MotionTrigger.Unloaded };

    private void OnWindowClosing(object sender, CancelEventArgs e)
    {
        var window = (Window)_element;
        if (_windowExiting)
        {
            // Close() again while the exit plays (or the exit's own close): close now.
            _windowExiting = false;
            if (_current is { Ended: false, IsExit: true } run)
            {
                run.OnEnd = null;
                Stop();
            }

            return;
        }

        if (e.Cancel || ExitAnimation is not { IsInfinite: false } exit || !window.IsLoaded || Reduce(exit, MotionTrigger.Unloaded).Animation is null)
        {
            return;
        }

        e.Cancel = true;
        _windowExiting = true;
        Start(exit, MotionTrigger.Unloaded, onEnd: result =>
        {
            if (_windowExiting && result != MotionResult.Stopped)
            {
                window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_windowExiting)
                    {
                        window.Close();
                    }
                }));
            }
            else
            {
                _windowExiting = false;
            }
        });
    }

    /// <summary>Ends an interaction animation smoothly: its channels ease back to the element's own values.</summary>
    private void Settle(MotionTrigger trigger)
    {
        if (_current is not { } run || run.Trigger != trigger)
        {
            return;
        }

        if (run.Ended && !run.Holds)
        {
            return;
        }

        if (IsReducedFor(_element))
        {
            Stop();
            return;
        }

        // The window's own opacity, while the stopped animation still holds the value.
        Unprime();
        var settle = new Storyboard { FillBehavior = FillBehavior.Stop };
        double opacity = BaseOpacity();
        foreach (MotionChannel channel in Enum.GetValues<MotionChannel>())
        {
            if (!MotionCompiler.Animates(run.Played, channel) || (channel != MotionChannel.Opacity && _transformTarget is null))
            {
                continue;
            }

            var back = new DoubleAnimation { To = MotionCompiler.BaseValue(channel, opacity), Duration = s_settle, EasingFunction = MotionEasing.EaseOut, FillBehavior = FillBehavior.Stop };
            Storyboard.SetTarget(back, channel == MotionChannel.Opacity ? OpacityTarget : _transformTarget);
            Storyboard.SetTargetProperty(back, MotionCompiler.PathOf(channel));
            settle.Children.Add(back);
        }

        _current = null;
        settle.Completed += (s, e) => settle.Remove(_element);
        settle.Begin(_element, HandoffBehavior.SnapshotAndReplace, isControllable: true);
        run.Board.Remove(_element);
        if (!run.Ended)
        {
            run.Ended = true;
            RestoreCache();
            run.Completion.TrySetResult(MotionResult.Stopped);
        }
    }

    private FrameworkElement OpacityTarget => _element;

    private static double BaseOpacity(UIElement element) => element.GetAnimationBaseValue(UIElement.OpacityProperty) is double d ? d : 1;

    // The opacity the animations start from and return to: the window's own while it is primed.
    private double BaseOpacity() => _primed ? _primedBase : BaseOpacity(OpacityTarget);

    /// <summary>
    /// A window's enter animation starts when the window is loaded, after its platform window is shown: until then the
    /// window would show at its full opacity, a flash before a fade in (window-open). As the window becomes visible, its
    /// opacity starts at the enter's first frame instead (a local value: an animation applied over a value set with
    /// SetCurrentValue starts from the base value again, which would flash too), for an enter
    /// that holds its end (fill forwards or both, as the presets): the window's own opacity applies again
    /// (<see cref="Unprime"/>) while the animation holds its value (when it ends or is stopped), so that no frame shows
    /// the window's base value in between; when no enter plays, on Loaded.
    /// </summary>
    private void PrimeWindowEnter()
    {
        if (_primed || Slot(Motion.EnterProperty, MotionTrigger.Loaded) is not { } enter)
        {
            return;
        }

        if (!enter.IsFrozen)
        {
            enter = enter.Clone();
            enter.Freeze();
        }

        if (Reduce(enter, MotionTrigger.Loaded).Animation is not { } played || !MotionCompiler.Animates(played, MotionChannel.Opacity)
            || played.Fill is not (MotionFill.Forwards or MotionFill.Both))
        {
            return;
        }

        // A bound opacity keeps its binding: no priming.
        object local = _element.ReadLocalValue(UIElement.OpacityProperty);
        if (local is Expression)
        {
            return;
        }

        double own = BaseOpacity(OpacityTarget);
        if (MotionCompiler.Evaluate(played, MotionChannel.Opacity, TimeSpan.Zero, _element.RenderSize, own) is not double start || start >= own)
        {
            return;
        }

        _primedBase = own;
        _primedLocal = local;
        _primed = true;
        _element.SetValue(UIElement.OpacityProperty, start);
    }

    private void Unprime()
    {
        if (_primed)
        {
            _primed = false;
            if (_primedLocal == DependencyProperty.UnsetValue)
            {
                _element.ClearValue(UIElement.OpacityProperty);
            }
            else
            {
                _element.SetValue(UIElement.OpacityProperty, _primedLocal);
            }

            _primedLocal = null;
        }
    }

    private static bool IsReducedFor(DependencyObject element) => Motion.IsReducedMotion && Motion.GetRespectReducedMotion(element);

    /// <summary>
    /// What plays under reduced motion: nothing for interaction triggers, attention seekers and endless animations;
    /// a short fade of the opacity keyframes for the others; their end state at once when they have no opacity.
    /// </summary>
    private (MotionAnimation Animation, MotionResult Result) Reduce(MotionAnimation animation, MotionTrigger trigger)
    {
        if (!IsReducedFor(_element))
        {
            return (animation, MotionResult.Completed);
        }

        if (trigger is MotionTrigger.Hover or MotionTrigger.Press or MotionTrigger.Focus || animation.IsAttention || animation.IsInfinite)
        {
            return (null, MotionResult.Skipped);
        }

        if (MotionCompiler.Animates(animation, MotionChannel.Opacity))
        {
            return (s_reducedFades.GetValue(animation, ReducedFade), MotionResult.Completed);
        }

        bool exit = trigger is MotionTrigger.Hidden or MotionTrigger.Unloaded;
        if (exit || animation.Fill is MotionFill.None or MotionFill.Backwards)
        {
            return (null, MotionResult.Skipped);
        }

        return (s_instants.GetValue(animation, a => a.With(TimeSpan.FromMilliseconds(1), MotionEasing.Linear, TimeSpan.Zero, 1)), MotionResult.Skipped);
    }

    private static MotionAnimation ReducedFade(MotionAnimation animation)
    {
        var fade = new MotionAnimation
        {
            Name = animation.Name,
            Duration = animation.Duration < s_reducedFade ? animation.Duration : s_reducedFade,
            Easing = MotionEasing.Linear,
            Direction = animation.Direction is MotionDirection.Reverse or MotionDirection.AlternateReverse ? MotionDirection.Reverse : MotionDirection.Normal,
            Fill = MotionFill.Both,
        };
        foreach (MotionKeyframe k in animation.Keyframes)
        {
            if (k.Opacity is { } opacity)
            {
                fade.Keyframes.Add(new MotionKeyframe(k.At) { Opacity = opacity });
            }
        }

        fade.Freeze();
        return fade;
    }

    /// <summary>Starts an animation, replacing the running one.</summary>
    private Task<MotionResult> Start(MotionAnimation animation, MotionTrigger trigger, bool keepVisible = false, Action<MotionResult> onEnd = null)
    {
        MotionAnimation original = animation;
        if (!animation.IsFrozen)
        {
            // What plays is a snapshot: later changes of the animation apply to its next run.
            animation = animation.Clone();
            animation.Freeze();
        }

        (MotionAnimation played, MotionResult result) = Reduce(animation, trigger);
        bool exit = trigger is MotionTrigger.Hidden or MotionTrigger.Unloaded;
        if (played is null)
        {
            onEnd?.Invoke(MotionResult.Skipped);
            return Task.FromResult(MotionResult.Skipped);
        }

        Run previous = _current;
        var run = new Run
        {
            Animation = original,
            Played = played,
            Trigger = trigger,
            IsExit = exit,
            KeepVisible = keepVisible,
            ResultWhenDone = result,
            OnEnd = onEnd,
            Origin = played.TransformOrigin ?? Motion.GetTransformOrigin(_element),
        };

        PrepareTargets(played, run.Origin);
        bool blur = _transformTarget is not null && _transformTarget.Effect == _blur && _blur is not null;
        Size size = _transformTarget?.RenderSize ?? _element.RenderSize;
        Storyboard compiled = MotionCompiler.Compile(played, size, BaseOpacity(), blur);
        var board = new Storyboard();
        if (_transformTarget is not null)
        {
            var transforms = new ParallelTimeline { Children = { compiled.Children[0] } };
            Storyboard.SetTarget(transforms, _transformTarget);
            board.Children.Add(transforms);
        }

        var opacity = new ParallelTimeline { Children = { compiled.Children[1] } };
        Storyboard.SetTarget(opacity, OpacityTarget);
        board.Children.Add(opacity);

        if (keepVisible)
        {
            // The element stays visible (and out of input) while it exits; then its own Visibility applies.
            TimeSpan total = played.TotalDuration;
            var visible = new ObjectAnimationUsingKeyFrames { Duration = total };
            visible.KeyFrames.Add(new DiscreteObjectKeyFrame(Visibility.Visible, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            Storyboard.SetTarget(visible, _element);
            Storyboard.SetTargetProperty(visible, new PropertyPath(UIElement.VisibilityProperty));
            board.Children.Add(visible);
            var hitTest = new BooleanAnimationUsingKeyFrames { Duration = total };
            hitTest.KeyFrames.Add(new DiscreteBooleanKeyFrame(false, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            Storyboard.SetTarget(hitTest, _element);
            Storyboard.SetTargetProperty(hitTest, new PropertyPath(UIElement.IsHitTestVisibleProperty));
            board.Children.Add(hitTest);
            MoveFocusOut();
        }
        else if (exit)
        {
            MoveFocusOut();
        }

        run.Board = board;
        board.Completed += (s, e) => OnCompleted(run);
        _current = run;
        // Composed over the animation it replaces (removed below, on the next tick): a snapshot of that one would
        // stick as the value during this one's delay.
        board.Begin(_element, HandoffBehavior.Compose, isControllable: true);

        if (previous is not null)
        {
            previous.Board.Remove(_element);
            Finish(previous, MotionResult.Stopped);
        }

        return run.Completion.Task;
    }

    private void OnCompleted(Run run)
    {
        if (run.Ended)
        {
            return;
        }

        // An exit holds its last frame (a window until it closes, ExitAsync until Stop); a hidden element lets go as
        // its own Visibility applies.
        bool holds = run.IsExit ? !run.KeepVisible : run.Played.Fill is MotionFill.Forwards or MotionFill.Both;
        if (!holds)
        {
            run.Board.Remove(_element);
            if (_current == run)
            {
                _current = null;
            }
        }

        run.Holds = holds;
        Finish(run, run.ResultWhenDone);

        if (run.KeepVisible)
        {
            // The element's own Visibility applies on the next frame; shown again while it exited: enter again.
            bool shown = _element.GetAnimationBaseValue(UIElement.VisibilityProperty) is Visibility.Visible;
            _wasVisible = shown && _element.IsLoaded;
            if (shown && _element.IsLoaded && Slot(Motion.EnterProperty, MotionTrigger.Visible) is { } enter)
            {
                Start(enter, MotionTrigger.Visible);
            }
        }
    }

    private void Finish(Run run, MotionResult result)
    {
        Unprime();
        if (!run.Ended)
        {
            run.Ended = true;
            if (_current is null || _current == run)
            {
                RestoreCache();
            }

            run.Completion.TrySetResult(result);
            Action<MotionResult> onEnd = run.OnEnd;
            run.OnEnd = null;
            onEnd?.Invoke(result);
        }
    }

    private void MoveFocusOut()
    {
        if (!_element.IsKeyboardFocusWithin || _element is Window)
        {
            return;
        }

        // As WPF does for a focused element that is collapsed: the nearest focusable ancestor, or none.
        for (DependencyObject parent = VisualTreeHelper.GetParent(_element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is UIElement { Focusable: true, IsEnabled: true, IsVisible: true } candidate && candidate.Focus())
            {
                return;
            }
        }

        Keyboard.ClearFocus();
    }

    private void PrepareTargets(MotionAnimation animation, Point origin)
    {
        FrameworkElement target = _element is Window window
            ? (VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null) ?? window.Content as FrameworkElement
            : _element;
        if (target != _transformTarget)
        {
            _transformTarget = target;
            _group = null;
        }

        if (target is null)
        {
            return;
        }

        if (_group is null || target.RenderTransform != _group)
        {
            Transform original = target.RenderTransform;
            if (original is null || original.Value.IsIdentity && original == Transform.Identity)
            {
                original = Transform.Identity;
            }

            _scale = new ScaleTransform();
            _skew = new SkewTransform();
            _rotate = new RotateTransform();
            _projection = new ProjectionTransform();
            _translate = new TranslateTransform();
            _group = new TransformGroup { Children = { original, _scale, _skew, _rotate, _projection, _translate } };
            target.RenderTransform = _group;
        }

        // 3D rotations: CSS perspective() and backface-visibility of the animation.
        _projection.Distance = animation.Perspective;
        _projection.BackfaceVisible = animation.BackfaceVisible;

        if (MotionCompiler.Animates(animation, MotionChannel.Blur) && (target.Effect is null || target.Effect == _blur))
        {
            _blur ??= new BlurEffect { Radius = 0, RenderingBias = RenderingBias.Performance };
            target.Effect = _blur;
        }

        if (Motion.GetUseBitmapCache(_element) && target.CacheMode is null)
        {
            target.CacheMode = new BitmapCache { EnableClearType = false, SnapsToDevicePixels = false };
            _cacheSet = true;
        }

        _origin = origin;
        UpdateCenters();
    }

    private Point _origin = new(0.5, 0.5);

    // The origin of scale, skew and rotation, through the target's own transform and RenderTransformOrigin.
    private void UpdateCenters()
    {
        if (_transformTarget is not { } target || _group is null || target.RenderTransform != _group)
        {
            return;
        }

        Size size = target.RenderSize;
        Point own = target.RenderTransformOrigin;
        var wanted = new Point((_origin.X - own.X) * size.Width, (_origin.Y - own.Y) * size.Height);
        Point center = _group.Children[0].Value.Transform(wanted);
        _scale.CenterX = _skew.CenterX = _rotate.CenterX = center.X;
        _scale.CenterY = _skew.CenterY = _rotate.CenterY = center.Y;
        _projection.CenterX = center.X;
        _projection.CenterY = center.Y;
    }

    private void RestoreCache()
    {
        if (_cacheSet && _transformTarget is not null && _transformTarget.CacheMode is BitmapCache)
        {
            _transformTarget.ClearValue(UIElement.CacheModeProperty);
        }

        _cacheSet = false;
        if (_blur is not null && _transformTarget?.Effect == _blur && !(_current is { Holds: true } run && MotionCompiler.Animates(run.Played, MotionChannel.Blur)))
        {
            _transformTarget.ClearValue(UIElement.EffectProperty);
        }
    }

    /// <summary>Motion's transforms on the target (tests).</summary>
    internal (ScaleTransform Scale, SkewTransform Skew, RotateTransform Rotate, TranslateTransform Translate) Transforms => (_scale, _skew, _rotate, _translate);

    /// <summary>Motion's 3D rotation (perspective) on the target (tests).</summary>
    internal ProjectionTransform Projection => _projection;

    /// <summary>The element whose RenderTransform Motion animates (a window's content root).</summary>
    internal FrameworkElement TransformTarget => _transformTarget;

    private sealed class Run
    {
        internal MotionAnimation Animation;
        internal MotionAnimation Played;
        internal MotionTrigger Trigger;
        internal bool IsExit;
        internal bool KeepVisible;
        internal MotionResult ResultWhenDone;
        internal Action<MotionResult> OnEnd;
        internal Point Origin;
        internal Storyboard Board;
        internal bool Ended;
        internal bool Holds;
        internal bool Paused;
        internal readonly TaskCompletionSource<MotionResult> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
