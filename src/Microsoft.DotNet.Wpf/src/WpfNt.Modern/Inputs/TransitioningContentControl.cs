// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>How a <see cref="TransitioningContentControl"/> animates a change of its content.</summary>
public enum ContentTransition
{
    /// <summary>No animation: the new content replaces the old.</summary>
    None,

    /// <summary>The old content fades out, then the new one fades in.</summary>
    Fade,

    /// <summary>The old content fades out while the new one fades in.</summary>
    CrossFade,

    /// <summary>The new content slides in from the right, pushing the old one out to the left (forward navigation).</summary>
    SlideLeft,

    /// <summary>The new content slides in from the left, pushing the old one out to the right (back navigation).</summary>
    SlideRight,

    /// <summary>The new content slides in from the bottom, pushing the old one up.</summary>
    SlideUp,

    /// <summary>The new content slides in from the top, pushing the old one down.</summary>
    SlideDown,
}

/// <summary>
/// A content control that animates changes of its <see cref="ContentControl.Content"/> (<see cref="Transition"/>: fade,
/// cross-fade, slides), with WPF NT's <see cref="Motion"/> animations.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:TransitioningContentControl Content="{Binding CurrentPage}" Transition="SlideLeft" /&gt;</c>. The old and the
/// new content are shown together while the transition runs (in two presenters, the old one under the new one), then the
/// old one is removed. <see cref="EnterAnimation"/> and <see cref="ExitAnimation"/> replace the transition's animations
/// (any <see cref="MotionAnimation"/>: a preset, the shorthand, keyframes). The content is clipped to the control while
/// a slide runs.
/// </para>
/// <para>
/// A change during a transition finishes the running one at once. With reduced motion the content is replaced without
/// animation. <see cref="TransitionCompleted"/> is raised after each change (also without animation).
/// </para>
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class TransitioningContentControl : ContentControl
{
    /// <summary>The transition.</summary>
    public static readonly DependencyProperty TransitionProperty = DependencyProperty.Register(
        nameof(Transition), typeof(ContentTransition), typeof(TransitioningContentControl), new FrameworkPropertyMetadata(ContentTransition.CrossFade));

    /// <summary>How long the transition takes (each half of <see cref="ContentTransition.Fade"/> takes half).</summary>
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(TimeSpan), typeof(TransitioningContentControl), new FrameworkPropertyMetadata(TimeSpan.FromMilliseconds(250)));

    /// <summary>The animation of the new content (null: the transition's).</summary>
    public static readonly DependencyProperty EnterAnimationProperty = DependencyProperty.Register(
        nameof(EnterAnimation), typeof(MotionAnimation), typeof(TransitioningContentControl), new FrameworkPropertyMetadata(null));

    /// <summary>The animation of the old content (null: the transition's).</summary>
    public static readonly DependencyProperty ExitAnimationProperty = DependencyProperty.Register(
        nameof(ExitAnimation), typeof(MotionAnimation), typeof(TransitioningContentControl), new FrameworkPropertyMetadata(null));

    private static readonly DependencyPropertyKey IsTransitioningPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsTransitioning), typeof(bool), typeof(TransitioningContentControl), new FrameworkPropertyMetadata(false));

    /// <summary>Whether a transition runs.</summary>
    public static readonly DependencyProperty IsTransitioningProperty = IsTransitioningPropertyKey.DependencyProperty;

    private ContentPresenter _current;
    private ContentPresenter _previous;
    private int _generation;

    static TransitioningContentControl()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TransitioningContentControl), new FrameworkPropertyMetadata(typeof(TransitioningContentControl)));
        FocusableProperty.OverrideMetadata(typeof(TransitioningContentControl), new FrameworkPropertyMetadata(false));
        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(Panel.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        var previous = new FrameworkElementFactory(typeof(ContentPresenter), "PART_PreviousContent");
        previous.SetValue(ContentPresenter.ContentProperty, null);
        previous.SetValue(VisibilityProperty, Visibility.Collapsed);
        previous.SetValue(MarginProperty, new TemplateBindingExtension(PaddingProperty));
        previous.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        previous.SetValue(VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
        previous.SetValue(IsHitTestVisibleProperty, false);
        var current = new FrameworkElementFactory(typeof(ContentPresenter), "PART_CurrentContent");
        current.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentProperty));
        current.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ContentTemplateProperty));
        current.SetValue(ContentPresenter.ContentTemplateSelectorProperty, new TemplateBindingExtension(ContentTemplateSelectorProperty));
        current.SetValue(ContentPresenter.ContentStringFormatProperty, new TemplateBindingExtension(ContentStringFormatProperty));
        current.SetValue(MarginProperty, new TemplateBindingExtension(PaddingProperty));
        current.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        current.SetValue(VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
        root.AppendChild(previous);
        root.AppendChild(current);
        var template = new ControlTemplate(typeof(TransitioningContentControl)) { VisualTree = root };
        template.Seal();
        TemplateProperty.OverrideMetadata(typeof(TransitioningContentControl), new FrameworkPropertyMetadata(template));
    }

    /// <summary>Raised after a change of the content finished its transition.</summary>
    public event EventHandler TransitionCompleted;

    /// <summary>Gets or sets the transition.</summary>
    public ContentTransition Transition
    {
        get => (ContentTransition)GetValue(TransitionProperty);
        set => SetValue(TransitionProperty, value);
    }

    /// <summary>Gets or sets how long the transition takes.</summary>
    public TimeSpan Duration
    {
        get => (TimeSpan)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    /// <summary>Gets or sets the animation of the new content.</summary>
    public MotionAnimation EnterAnimation
    {
        get => (MotionAnimation)GetValue(EnterAnimationProperty);
        set => SetValue(EnterAnimationProperty, value);
    }

    /// <summary>Gets or sets the animation of the old content.</summary>
    public MotionAnimation ExitAnimation
    {
        get => (MotionAnimation)GetValue(ExitAnimationProperty);
        set => SetValue(ExitAnimationProperty, value);
    }

    /// <summary>Gets whether a transition runs.</summary>
    public bool IsTransitioning => (bool)GetValue(IsTransitioningProperty);

    /// <summary>Gets the presenter of the old content while a transition runs (for tests).</summary>
    internal ContentPresenter PreviousPresenter => _previous;

    /// <summary>Gets the presenter of the content.</summary>
    internal ContentPresenter CurrentPresenter => _current;

    /// <inheritdoc />
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _current = GetTemplateChild("PART_CurrentContent") as ContentPresenter;
        _previous = GetTemplateChild("PART_PreviousContent") as ContentPresenter;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Pane);

    /// <inheritdoc />
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (_current is null || _previous is null || !IsLoaded)
        {
            TransitionCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        Run(oldContent);
    }

    // The animations of a transition (enter, exit) and whether they run one after the other.
    private (MotionAnimation Enter, MotionAnimation Exit, bool Sequential) Animations()
    {
        int ms = Math.Max(1, (int)Duration.TotalMilliseconds);
        string Shorthand(string name, int duration, string easing) => FormattableString.Invariant($"{name} {duration}ms {easing}")
            + (name.Contains("-out", StringComparison.Ordinal) ? " forwards" : string.Empty); // an exit keeps its end until the old content is removed
        (string enter, string exit, bool sequential) = Transition switch
        {
            ContentTransition.Fade => (Shorthand("fade-in", ms / 2, "ease-out"), Shorthand("fade-out", ms / 2, "ease-in"), true),
            ContentTransition.CrossFade => (Shorthand("fade-in", ms, "ease-out"), Shorthand("fade-out", ms, "ease-out"), false),
            ContentTransition.SlideLeft => (Shorthand("slide-in-right", ms, "ease-out"), Shorthand("slide-out-left", ms, "ease-out"), false),
            ContentTransition.SlideRight => (Shorthand("slide-in-left", ms, "ease-out"), Shorthand("slide-out-right", ms, "ease-out"), false),
            ContentTransition.SlideUp => (Shorthand("slide-in-up", ms, "ease-out"), Shorthand("slide-out-up", ms, "ease-out"), false),
            ContentTransition.SlideDown => (Shorthand("slide-in-down", ms, "ease-out"), Shorthand("slide-out-down", ms, "ease-out"), false),
            _ => (null, null, false),
        };
        return (EnterAnimation ?? (enter is null ? null : MotionAnimation.Parse(enter)), ExitAnimation ?? (exit is null ? null : MotionAnimation.Parse(exit)), sequential);
    }

    private void Run(object oldContent)
    {
        int generation = ++_generation;
        _current.Motion().Stop();
        _previous.Motion().Stop();
        (MotionAnimation enter, MotionAnimation exit, bool sequential) = Animations();
        bool reduced = Motion.IsReducedMotion && Motion.GetRespectReducedMotion(this);
        if ((enter is null && exit is null) || reduced || !IsVisible)
        {
            Finish();
            return;
        }

        // The old content, as it was shown, under the new one. An element cannot be shown twice (nor moved while it
        // leaves): a picture of it.
        _previous.ContentTemplate = ContentTemplate;
        _previous.ContentTemplateSelector = ContentTemplateSelector;
        _previous.ContentStringFormat = ContentStringFormat;
        _previous.Content = oldContent is Visual visual ? new Snapshot(visual) : oldContent;
        _previous.Visibility = Visibility.Visible;
        if (Transition is ContentTransition.SlideLeft or ContentTransition.SlideRight or ContentTransition.SlideUp or ContentTransition.SlideDown)
        {
            SetCurrentValue(ClipToBoundsProperty, true);
        }

        SetValue(IsTransitioningPropertyKey, true);
        if (sequential)
        {
            _current.Opacity = 0;
            Then(exit is null ? Task.CompletedTask : _previous.AnimateAsync(exit), () =>
            {
                if (generation != _generation)
                {
                    return;
                }

                _previous.Visibility = Visibility.Collapsed;
                _current.ClearValue(OpacityProperty);
                Then(enter is null ? Task.CompletedTask : _current.AnimateAsync(enter), Done);
            });
        }
        else
        {
            Task exiting = exit is null ? Task.CompletedTask : _previous.AnimateAsync(exit);
            Task entering = enter is null ? Task.CompletedTask : _current.AnimateAsync(enter);
            Then(Task.WhenAll(exiting, entering), Done);
        }

        void Done()
        {
            if (generation == _generation)
            {
                Finish();
            }
        }
    }

    // Runs an action on this control's dispatcher after a task (the animations may complete on another thread).
    private void Then(Task task, Action action) =>
        task.ContinueWith(_ => Dispatcher.BeginInvoke(action), TaskScheduler.Default);

    private void Finish()
    {
        _previous.Motion().Stop();
        _previous.Content = null;
        _previous.Visibility = Visibility.Collapsed;
        _previous.ClearValue(OpacityProperty);
        _previous.ClearValue(RenderTransformProperty);
        _current.ClearValue(OpacityProperty);
        ClearValue(ClipToBoundsProperty);
        SetValue(IsTransitioningPropertyKey, false);
        TransitionCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A picture of an element that left the tree (the old content when it was an element).</summary>
    private sealed class Snapshot : FrameworkElement
    {
        private readonly Brush _picture;
        private readonly Size _size;

        public Snapshot(Visual visual)
        {
            if (visual is FrameworkElement element && element.ActualWidth > 0 && element.ActualHeight > 0)
            {
                _size = new Size(element.ActualWidth, element.ActualHeight);
                _picture = new VisualBrush(visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                HorizontalAlignment = element.HorizontalAlignment;
                VerticalAlignment = element.VerticalAlignment;
                Margin = element.Margin;
            }
        }

        protected override Size MeasureOverride(Size availableSize) => _size;

        protected override void OnRender(DrawingContext dc)
        {
            if (_picture is not null)
            {
                dc.DrawRectangle(_picture, null, new Rect(_size));
            }
        }
    }
}
