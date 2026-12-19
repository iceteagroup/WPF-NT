// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace System.Windows.Controls.Modern;

/// <summary>How a <see cref="SplitView"/>'s pane shares the space with the content.</summary>
public enum SplitViewDisplayMode
{
    /// <summary>The open pane covers the content; closed, it is hidden. Light dismiss.</summary>
    Overlay,

    /// <summary>The open pane pushes the content aside; closed, it is hidden.</summary>
    Inline,

    /// <summary>Closed, a compact strip; open, the pane covers the content. Light dismiss.</summary>
    CompactOverlay,

    /// <summary>Closed, a compact strip; open, the pane pushes the content aside.</summary>
    CompactInline,
}

/// <summary>The side of a <see cref="SplitView"/>'s pane.</summary>
public enum SplitViewPanePlacement
{
    /// <summary>The start side (left; right in right-to-left).</summary>
    Left,

    /// <summary>The end side.</summary>
    Right,
}

/// <summary>The arguments of <see cref="SplitView.PaneClosing"/>: setting <see cref="CancelEventArgs.Cancel"/> keeps the pane open.</summary>
public sealed class SplitViewPaneClosingEventArgs : CancelEventArgs
{
}

/// <summary>
/// A pane next to (or over) content: the primitive under <see cref="NavigationShell"/>, usable alone.
/// </summary>
/// <remarks>
/// <para>
/// <c>&lt;m:SplitView IsPaneOpen="True" DisplayMode="CompactInline" OpenPaneLength="280"&gt;&lt;m:SplitView.Pane&gt;...&lt;/m:SplitView.Pane&gt;
/// ...content...&lt;/m:SplitView&gt;</c>. <see cref="DisplayMode"/>: <see cref="SplitViewDisplayMode.Inline"/> pushes the
/// content aside, <see cref="SplitViewDisplayMode.Overlay"/> covers it; the compact modes keep a
/// <see cref="CompactPaneLength"/> strip when closed. In the overlay modes a tap outside the pane or Escape closes it
/// (light dismiss; the Material look dims the content). Opening and closing animate the pane's width (not with
/// reduced motion: <see cref="Motion.IsReducedMotion"/>). <see cref="PaneClosing"/> can be cancelled.
/// </para>
/// </remarks>
[ContentProperty(nameof(Content))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class SplitView : Control, IThemed
{
    /// <summary>The main content.</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(SplitView), new FrameworkPropertyMetadata(null, OnLogicalChildChanged));

    /// <summary>The pane's content.</summary>
    public static readonly DependencyProperty PaneProperty = DependencyProperty.Register(
        nameof(Pane), typeof(object), typeof(SplitView), new FrameworkPropertyMetadata(null, OnLogicalChildChanged));

    /// <summary>Whether the pane is open.</summary>
    public static readonly DependencyProperty IsPaneOpenProperty = DependencyProperty.Register(
        nameof(IsPaneOpen), typeof(bool), typeof(SplitView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnIsPaneOpenChanged));

    /// <summary>How the pane shares the space with the content.</summary>
    public static readonly DependencyProperty DisplayModeProperty = DependencyProperty.Register(
        nameof(DisplayMode), typeof(SplitViewDisplayMode), typeof(SplitView),
        new FrameworkPropertyMetadata(SplitViewDisplayMode.Overlay, FrameworkPropertyMetadataOptions.AffectsArrange, (d, e) => ((SplitView)d).UpdateDismissLayer()));

    /// <summary>The open pane's width.</summary>
    public static readonly DependencyProperty OpenPaneLengthProperty = DependencyProperty.Register(
        nameof(OpenPaneLength), typeof(double), typeof(SplitView), new FrameworkPropertyMetadata(320.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The closed pane's width in the compact modes.</summary>
    public static readonly DependencyProperty CompactPaneLengthProperty = DependencyProperty.Register(
        nameof(CompactPaneLength), typeof(double), typeof(SplitView), new FrameworkPropertyMetadata(48.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The pane's side.</summary>
    public static readonly DependencyProperty PanePlacementProperty = DependencyProperty.Register(
        nameof(PanePlacement), typeof(SplitViewPanePlacement), typeof(SplitView),
        new FrameworkPropertyMetadata(SplitViewPanePlacement.Left, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>The pane's background (null: the theme's).</summary>
    public static readonly DependencyProperty PaneBackgroundProperty = DependencyProperty.Register(
        nameof(PaneBackground), typeof(Brush), typeof(SplitView), new FrameworkPropertyMetadata(null, (d, e) => ((SplitView)d).UpdateColors()));

    // 0: closed, 1: open (animated).
    private static readonly DependencyProperty PaneProgressProperty = DependencyProperty.Register(
        "PaneProgress", typeof(double), typeof(SplitView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange, (d, e) => ((SplitView)d).UpdateDismissLayer()));

    private readonly ContentPresenter _content = new();
    private readonly Border _dismiss = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
    private readonly Border _paneHost = new() { ClipToBounds = true };
    private readonly ContentPresenter _pane = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private int _animationId;
    private bool _reverting;

    static SplitView()
    {
        FocusableProperty.OverrideMetadata(typeof(SplitView), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(SplitView), new FrameworkPropertyMetadata(KeyboardNavigationMode.Local));
    }

    /// <summary>Initializes a new instance of the <see cref="SplitView"/> class.</summary>
    public SplitView()
    {
        _content.SetBinding(ContentPresenter.ContentProperty, new Data.Binding(nameof(Content)) { Source = this });
        _pane.SetBinding(ContentPresenter.ContentProperty, new Data.Binding(nameof(Pane)) { Source = this });
        _paneHost.Child = _pane;
        AddVisualChild(_content);
        AddVisualChild(_dismiss);
        AddVisualChild(_paneHost);
        _dismiss.MouseLeftButtonDown += (s, e) =>
        {
            IsPaneOpen = false;
            e.Handled = true;
        };
        _dismiss.TouchDown += (s, e) =>
        {
            IsPaneOpen = false;
            e.Handled = true;
        };
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateColors();
    }

    /// <summary>Raised when the pane starts to open.</summary>
    public event EventHandler PaneOpening;

    /// <summary>Raised when the pane is open (after its animation).</summary>
    public event EventHandler PaneOpened;

    /// <summary>Raised when the pane is about to close; can be cancelled.</summary>
    public event EventHandler<SplitViewPaneClosingEventArgs> PaneClosing;

    /// <summary>Raised when the pane is closed (after its animation).</summary>
    public event EventHandler PaneClosed;

    /// <summary>Gets or sets the main content.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>Gets or sets the pane's content.</summary>
    public object Pane
    {
        get => GetValue(PaneProperty);
        set => SetValue(PaneProperty, value);
    }

    /// <summary>Gets or sets whether the pane is open.</summary>
    public bool IsPaneOpen
    {
        get => (bool)GetValue(IsPaneOpenProperty);
        set => SetValue(IsPaneOpenProperty, value);
    }

    /// <summary>Gets or sets how the pane shares the space with the content.</summary>
    public SplitViewDisplayMode DisplayMode
    {
        get => (SplitViewDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    /// <summary>Gets or sets the open pane's width.</summary>
    public double OpenPaneLength
    {
        get => (double)GetValue(OpenPaneLengthProperty);
        set => SetValue(OpenPaneLengthProperty, value);
    }

    /// <summary>Gets or sets the closed pane's width in the compact modes.</summary>
    public double CompactPaneLength
    {
        get => (double)GetValue(CompactPaneLengthProperty);
        set => SetValue(CompactPaneLengthProperty, value);
    }

    /// <summary>Gets or sets the pane's side.</summary>
    public SplitViewPanePlacement PanePlacement
    {
        get => (SplitViewPanePlacement)GetValue(PanePlacementProperty);
        set => SetValue(PanePlacementProperty, value);
    }

    /// <summary>Gets or sets the pane's background (null: the theme's).</summary>
    public Brush PaneBackground
    {
        get => (Brush)GetValue(PaneBackgroundProperty);
        set => SetValue(PaneBackgroundProperty, value);
    }

    private bool IsCompact => DisplayMode is SplitViewDisplayMode.CompactInline or SplitViewDisplayMode.CompactOverlay;

    private bool IsOverlay => DisplayMode is SplitViewDisplayMode.Overlay or SplitViewDisplayMode.CompactOverlay;

    /// <summary>The pane's current width (during the animation too).</summary>
    internal double PaneWidth
    {
        get
        {
            double closed = IsCompact ? CompactPaneLength : 0;
            return closed + ((Math.Max(closed, OpenPaneLength) - closed) * (double)GetValue(PaneProgressProperty));
        }
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => 3;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => _content,
        1 => _dismiss,
        2 => _paneHost,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    /// <inheritdoc />
    protected internal override System.Collections.IEnumerator LogicalChildren
    {
        get
        {
            var children = new List<object>();
            if (Pane is DependencyObject pane and (UIElement or FrameworkContentElement))
            {
                children.Add(pane);
            }

            if (Content is DependencyObject content and (UIElement or FrameworkContentElement))
            {
                children.Add(content);
            }

            return children.GetEnumerator();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        double paneWidth = PaneWidth;
        double inset = IsOverlay ? (IsCompact ? CompactPaneLength : 0) : paneWidth;
        _content.Measure(new Size(Math.Max(0, constraint.Width - inset), constraint.Height));
        _pane.Measure(new Size(Math.Max(OpenPaneLength, CompactPaneLength), constraint.Height));
        _paneHost.Measure(new Size(paneWidth, constraint.Height));
        _dismiss.Measure(constraint);
        return new Size(_content.DesiredSize.Width + inset, Math.Max(_content.DesiredSize.Height, _pane.DesiredSize.Height));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        double paneWidth = Math.Min(PaneWidth, arrangeSize.Width);
        double inset = Math.Min(IsOverlay ? (IsCompact ? CompactPaneLength : 0) : paneWidth, arrangeSize.Width);
        bool right = PanePlacement == SplitViewPanePlacement.Right;
        _content.Arrange(new Rect(right ? 0 : inset, 0, arrangeSize.Width - inset, arrangeSize.Height));
        _dismiss.Arrange(new Rect(arrangeSize));
        _paneHost.Arrange(new Rect(right ? arrangeSize.Width - paneWidth : 0, 0, paneWidth, arrangeSize.Height));

        // The pane's content keeps its open width while the host's width animates (it is revealed, not squeezed); the
        // host's border is inside that width.
        Thickness border = _paneHost.BorderThickness;
        _pane.Width = Math.Max(0, Math.Max(paneWidth, IsPaneOpen ? OpenPaneLength : paneWidth) - border.Left - border.Right);
        _pane.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        return arrangeSize;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && IsPaneOpen && IsOverlay)
        {
            IsPaneOpen = false;
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Pane);

    void IThemed.OnThemeChanged() => UpdateColors();

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            UpdateColors();
        }
    }

    private void UpdateColors()
    {
        NavigationLook look = NavigationTheme.Look(this);
        _paneHost.Background = PaneBackground ?? NavigationTheme.Brush(this, "SplitView.Pane", "#F8FAFC", "#171B22");
        _paneHost.BorderBrush = NavigationTheme.Brush(this, "SplitView.Border", "#E5E7EB", "#2A303B");
        _paneHost.BorderThickness = look == NavigationLook.Material ? default : (PanePlacement == SplitViewPanePlacement.Right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0));
        _paneHost.CornerRadius = look == NavigationLook.Material && IsOverlay
            ? (PanePlacement == SplitViewPanePlacement.Right ? new CornerRadius(16, 0, 0, 16) : new CornerRadius(0, 16, 16, 0))
            : default;
        UpdateDismissLayer();
    }

    // The light-dismiss layer: over the content while an overlay pane is open (dimmed in the Material look).
    private void UpdateDismissLayer()
    {
        double progress = (double)GetValue(PaneProgressProperty);
        bool show = IsOverlay && progress > 0;
        _dismiss.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _dismiss.Background = NavigationTheme.Look(this) == NavigationLook.Material ? NavigationTheme.Brush(this, "SplitView.Scrim", "#52000000", "#52000000") : Brushes.Transparent;
        _dismiss.Opacity = progress;
    }

    private static void OnLogicalChildChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (SplitView)d;
        if (e.OldValue is DependencyObject oldChild and (UIElement or FrameworkContentElement))
        {
            view.RemoveLogicalChild(oldChild);
        }

        if (e.NewValue is DependencyObject newChild and (UIElement or FrameworkContentElement))
        {
            view.AddLogicalChild(newChild);
        }
    }

    private static void OnIsPaneOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (SplitView)d;
        if (view._reverting)
        {
            return;
        }

        bool open = (bool)e.NewValue;
        if (!open)
        {
            var closing = new SplitViewPaneClosingEventArgs();
            view.PaneClosing?.Invoke(view, closing);
            if (closing.Cancel)
            {
                // Back to open, quietly: the pane never closed.
                view._reverting = true;
                try
                {
                    view.SetCurrentValue(IsPaneOpenProperty, true);
                }
                finally
                {
                    view._reverting = false;
                }

                return;
            }
        }
        else
        {
            view.PaneOpening?.Invoke(view, EventArgs.Empty);
        }

        view.AnimatePane(open);
    }

    private void AnimatePane(bool open)
    {
        int id = ++_animationId;
        double target = open ? 1 : 0;
        void Done()
        {
            if (id != _animationId)
            {
                return;
            }

            if (open)
            {
                PaneOpened?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                PaneClosed?.Invoke(this, EventArgs.Empty);
            }
        }

        if (!IsLoaded || Motion.IsReducedMotion)
        {
            BeginAnimation(PaneProgressProperty, null);
            SetValue(PaneProgressProperty, target);
            Done();
            return;
        }

        // The target is the base value at once; the animation runs from the current (animated) value to it.
        double from = (double)GetValue(PaneProgressProperty);
        SetValue(PaneProgressProperty, target);
        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(open ? 250 : 200))
        {
            EasingFunction = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop,
        };
        animation.Completed += (s, e) => Done();
        BeginAnimation(PaneProgressProperty, animation);
    }
}
