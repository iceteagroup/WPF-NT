// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>How a navigation item is shown by its owner.</summary>
public enum NavigationItemPresentation
{
    /// <summary>A row of an expanded side pane: icon and label.</summary>
    PaneExpanded,

    /// <summary>A compact side pane (a rail): the icon (the label is the tooltip).</summary>
    PaneCompact,

    /// <summary>A cell of a bottom bar: icon above a short label.</summary>
    BottomBar,

    /// <summary>A top tab: label (and icon), an underline when selected.</summary>
    TopTab,
}

/// <summary>
/// The base of <see cref="NavigationShellItem"/> and <see cref="TabBarItem"/>: an icon, a label (<see cref="Content"/>),
/// a badge and a selected state, drawn for the presentation its owner gives it in the look of the theme in use
/// (Fluent and the classic themes, Material 3, iOS).
/// </summary>
[ContentProperty(nameof(Content))]
public abstract class NavigationItemBase : Control, IThemed
{
    /// <summary>The label.</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(NavigationItemBase), new FrameworkPropertyMetadata(null, OnContentChanged));

    /// <summary>The label's template.</summary>
    public static readonly DependencyProperty ContentTemplateProperty = ContentControl.ContentTemplateProperty.AddOwner(typeof(NavigationItemBase));

    /// <summary>The icon: a <see cref="Geometry"/> (filled with the item's color), an <see cref="ImageSource"/>, an element, or a text (a glyph).</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(object), typeof(NavigationItemBase), new FrameworkPropertyMetadata(null, OnIconChanged));

    /// <summary>The badge: a number (99+ above 99), a short text, true for a dot; null, false or 0 for none.</summary>
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(
        nameof(Badge), typeof(object), typeof(NavigationItemBase), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((NavigationItemBase)d)._badge.InvalidateVisual()));

    /// <summary>Whether the item is selected (set by its owner).</summary>
    public static readonly DependencyProperty IsSelectedProperty = Selector.IsSelectedProperty.AddOwner(
        typeof(NavigationItemBase), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender, OnSelectedChanged));

    private static readonly DependencyPropertyKey PresentationPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Presentation), typeof(NavigationItemPresentation), typeof(NavigationItemBase),
        new FrameworkPropertyMetadata(NavigationItemPresentation.PaneExpanded, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((NavigationItemBase)d).UpdateLook()));

    /// <summary>How the owner shows the item.</summary>
    public static readonly DependencyProperty PresentationProperty = PresentationPropertyKey.DependencyProperty;

    private readonly Grid _root = new();
    private readonly Border _iconHost = new() { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter _label = new() { VerticalAlignment = VerticalAlignment.Center, RecognizesAccessKey = true };
    private readonly BadgeLayer _badge;
    private FrameworkElement _icon;
    private bool _pressed;

    static NavigationItemBase()
    {
        FocusableProperty.OverrideMetadata(typeof(NavigationItemBase), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.IsTabStopProperty.OverrideMetadata(typeof(NavigationItemBase), new FrameworkPropertyMetadata(true));
    }

    /// <summary>Initializes a new instance of the <see cref="NavigationItemBase"/> class.</summary>
    protected NavigationItemBase()
    {
        _badge = new BadgeLayer(this);
        _label.SetBinding(ContentPresenter.ContentProperty, new Data.Binding(nameof(Content)) { Source = this });
        _label.SetBinding(ContentPresenter.ContentTemplateProperty, new Data.Binding(nameof(ContentTemplate)) { Source = this });
        _root.Children.Add(_iconHost);
        _root.Children.Add(_label);
        _root.Children.Add(_badge);
        AddVisualChild(_root);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateLook();
    }

    /// <summary>Gets or sets the label.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>Gets or sets the label's template.</summary>
    public DataTemplate ContentTemplate
    {
        get => (DataTemplate)GetValue(ContentTemplateProperty);
        set => SetValue(ContentTemplateProperty, value);
    }

    /// <summary>Gets or sets the icon.</summary>
    public object Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Gets or sets the badge.</summary>
    public object Badge
    {
        get => GetValue(BadgeProperty);
        set => SetValue(BadgeProperty, value);
    }

    /// <summary>Gets or sets whether the item is selected.</summary>
    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Gets how the owner shows the item.</summary>
    public NavigationItemPresentation Presentation
    {
        get => (NavigationItemPresentation)GetValue(PresentationProperty);
        internal set => SetValue(PresentationPropertyKey, value);
    }

    /// <summary>The selector that owns the item (null: none).</summary>
    internal Selector Owner => ItemsControl.ItemsControlFromItemContainer(this) as Selector;

    /// <summary>Selects the item and tells its owner it was invoked (a click, a tap, Enter or Space).</summary>
    internal virtual void Invoke()
    {
        if (Owner is { } owner)
        {
            object item = owner.ItemContainerGenerator.ItemFromContainer(this);
            owner.SelectedItem = item == DependencyProperty.UnsetValue ? this : item;
        }
        else
        {
            IsSelected = true;
        }
    }

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _root : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override System.Collections.IEnumerator LogicalChildren =>
        Content is UIElement or FrameworkContentElement ? new List<object> { Content }.GetEnumerator() : Enumerable.Empty<object>().GetEnumerator();

    // Fixed sizes of the looks (device-independent pixels).
    private (double Height, double Icon, double FontSize, Thickness Margin) Metrics()
    {
        NavigationLook look = NavigationTheme.Look(this);
        return (Presentation, look) switch
        {
            (NavigationItemPresentation.PaneExpanded, NavigationLook.Material) => (56, 24, 14, new Thickness(12, 0, 12, 0)),
            (NavigationItemPresentation.PaneExpanded, NavigationLook.Ios) => (44, 22, 17, new Thickness(10, 1, 10, 1)),
            (NavigationItemPresentation.PaneExpanded, _) => (40, 20, 14, new Thickness(4, 2, 4, 2)),
            (NavigationItemPresentation.PaneCompact, NavigationLook.Material) => (56, 24, 12, new Thickness(12, 4, 12, 4)),
            (NavigationItemPresentation.PaneCompact, _) => (40, 20, 12, new Thickness(4, 2, 4, 2)),
            (NavigationItemPresentation.BottomBar, NavigationLook.Material) => (80, 24, 12, default),
            (NavigationItemPresentation.BottomBar, NavigationLook.Ios) => (49, 24, 10, default),
            (NavigationItemPresentation.BottomBar, _) => (56, 20, 12, default),
            (NavigationItemPresentation.TopTab, NavigationLook.Material) => (48, 20, 14, default),
            _ => (44, 18, 14, default),
        };
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        (double height, _, _, Thickness margin) = Metrics();
        _root.Margin = margin;
        _root.Measure(new Size(constraint.Width, height));
        double width = _root.DesiredSize.Width;
        return new Size(width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        _root.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    // Lays out the icon and the label for the presentation and look, and colors them.
    private void UpdateLook()
    {
        (double height, double iconSize, double fontSize, _) = Metrics();
        NavigationLook look = NavigationTheme.Look(this);
        _root.ColumnDefinitions.Clear();
        _root.RowDefinitions.Clear();
        _iconHost.Width = _iconHost.Height = iconSize;
        _label.Visibility = Visibility.Visible;
        _label.Margin = default;
        _label.HorizontalAlignment = HorizontalAlignment.Left;
        ToolTipService.SetToolTip(this, null);
        switch (Presentation)
        {
            case NavigationItemPresentation.PaneExpanded:
                _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(look == NavigationLook.Material ? 16 : 12) });
                _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(_iconHost, 1);
                Grid.SetColumn(_label, 2);
                Grid.SetRow(_iconHost, 0);
                Grid.SetRow(_label, 0);
                _label.Margin = new Thickness(_icon is null ? 0 : 12, 0, 40, 0);
                _iconHost.Visibility = _icon is null ? Visibility.Collapsed : Visibility.Visible;
                break;
            case NavigationItemPresentation.PaneCompact:
                Grid.SetColumn(_iconHost, 0);
                Grid.SetColumn(_label, 0);
                _label.Visibility = Visibility.Collapsed;
                _iconHost.Visibility = Visibility.Visible;
                ToolTipService.SetToolTip(this, Content);
                break;
            case NavigationItemPresentation.BottomBar:
                // The icon above the label, the pair centered (rows: space, icon, label, space).
                _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(_iconHost, 0);
                Grid.SetColumn(_label, 0);
                Grid.SetRow(_iconHost, 1);
                Grid.SetRow(_label, 2);
                _iconHost.VerticalAlignment = VerticalAlignment.Bottom;
                _iconHost.Margin = new Thickness(0, 0, 0, look == NavigationLook.Material ? 8 : 2);
                _label.HorizontalAlignment = HorizontalAlignment.Center;
                _label.Margin = new Thickness(4, look == NavigationLook.Material ? 4 : 0, 4, 0);
                _iconHost.Visibility = _icon is null ? Visibility.Collapsed : Visibility.Visible;
                break;
            case NavigationItemPresentation.TopTab:
                _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(_iconHost, 0);
                Grid.SetColumn(_label, 1);
                Grid.SetRow(_iconHost, 0);
                Grid.SetRow(_label, 0);
                _iconHost.Margin = new Thickness(16, 0, 0, 0);
                _iconHost.Visibility = _icon is null ? Visibility.Collapsed : Visibility.Visible;
                _label.Margin = new Thickness(_icon is null ? 16 : 8, 0, 16, 0);
                break;
        }

        if (Presentation != NavigationItemPresentation.BottomBar)
        {
            _iconHost.VerticalAlignment = VerticalAlignment.Center;
            if (Presentation != NavigationItemPresentation.TopTab)
            {
                _iconHost.Margin = default;
            }
        }

        Brush foreground = ForegroundBrush();
        _root.SetValue(TextElement.ForegroundProperty, foreground);
        _root.SetValue(TextElement.FontSizeProperty, fontSize);
        _root.SetValue(TextElement.FontWeightProperty, IsSelected && look != NavigationLook.Ios && Presentation is NavigationItemPresentation.BottomBar or NavigationItemPresentation.TopTab ? FontWeights.SemiBold : FontWeights.Normal);
        if (_icon is not null)
        {
            NavigationTheme.SetIconForeground(_icon, foreground);
        }

        InvalidateMeasure();
        InvalidateVisual();
        _badge.InvalidateVisual();
    }

    // The label's and icon's color.
    private Brush ForegroundBrush()
    {
        if (!IsEnabled)
        {
            return NavigationTheme.Brush(this, "NavigationItem.Disabled", "#9CA3AF", "#6B7280");
        }

        if (IsSelected)
        {
            return Presentation is NavigationItemPresentation.TopTab && NavigationTheme.Look(this) == NavigationLook.Fluent
                ? NavigationTheme.Brush(this, "NavigationItem.Text", "#1F2937", "#E5E7EB")
                : NavigationTheme.Brush(this, "NavigationItem.SelectedText", "#1D4ED8", "#93C5FD");
        }

        return Presentation is NavigationItemPresentation.BottomBar or NavigationItemPresentation.TopTab
            ? NavigationTheme.Brush(this, "NavigationItem.Muted", "#4B5563", "#9CA3AF")
            : NavigationTheme.Brush(this, "NavigationItem.Text", "#1F2937", "#E5E7EB");
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Size size = RenderSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        // The whole box takes the pointer (between the icon and the label too).
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(size));

        NavigationLook look = NavigationTheme.Look(this);
        Thickness m = _root.Margin;
        var box = new Rect(m.Left, m.Top, Math.Max(0, size.Width - m.Left - m.Right), Math.Max(0, size.Height - m.Top - m.Bottom));
        Brush selected = NavigationTheme.Brush(this, "NavigationItem.Selected", "#E8EEF9", "#24324A");
        Brush hover = NavigationTheme.Brush(this, "NavigationItem.Hover", "#F1F5F9", "#252B36");
        Brush indicator = new SolidColorBrush(NavigationTheme.Accent(this, "NavigationItem.Indicator", "#2563EB", "#60A5FA"));
        indicator.Freeze();
        Rect iconBox = _iconHost.IsVisible ? new Rect(_iconHost.TranslatePoint(default, this), _iconHost.RenderSize) : Rect.Empty;
        bool hot = IsMouseOver && IsEnabled && !IsSelected;

        switch (Presentation)
        {
            case NavigationItemPresentation.PaneExpanded:
            case NavigationItemPresentation.PaneCompact:
            {
                double radius = look switch { NavigationLook.Material => Math.Min(box.Height, 32) / 2, NavigationLook.Ios => 10, _ => 4 };
                Rect fill = box;
                if (look == NavigationLook.Material && Presentation == NavigationItemPresentation.PaneCompact && !iconBox.IsEmpty)
                {
                    fill = new Rect(iconBox.X + (iconBox.Width / 2) - 28, iconBox.Y + (iconBox.Height / 2) - 16, 56, 32);
                    radius = 16;
                }
                else if (look == NavigationLook.Material)
                {
                    radius = box.Height / 2;
                }

                if (IsSelected)
                {
                    dc.DrawRoundedRectangle(selected, null, fill, radius, radius);
                    if (look == NavigationLook.Fluent)
                    {
                        dc.DrawRoundedRectangle(indicator, null, new Rect(box.X, box.Y + (box.Height / 2) - 8, 3, 16), 1.5, 1.5);
                    }
                }
                else if (hot)
                {
                    dc.DrawRoundedRectangle(hover, null, fill, radius, radius);
                }

                break;
            }

            case NavigationItemPresentation.BottomBar:
                if (look == NavigationLook.Material && !iconBox.IsEmpty && (IsSelected || hot))
                {
                    var pill = new Rect(iconBox.X + (iconBox.Width / 2) - 32, iconBox.Y + (iconBox.Height / 2) - 16, 64, 32);
                    dc.DrawRoundedRectangle(IsSelected ? selected : hover, null, pill, 16, 16);
                }
                else if (hot && look != NavigationLook.Ios)
                {
                    dc.DrawRectangle(hover, null, box);
                }

                break;

            case NavigationItemPresentation.TopTab:
                if (hot)
                {
                    dc.DrawRectangle(hover, null, box);
                }

                if (IsSelected)
                {
                    Rect label = new Rect(_label.TranslatePoint(default, this), _label.RenderSize);
                    double left = iconBox.IsEmpty ? label.Left : iconBox.Left;
                    Rect line = FullWidthIndicator
                        ? new Rect(box.Left, box.Bottom - 2, box.Width, 2)
                        : new Rect(left, box.Bottom - 3, Math.Max(0, label.Right - left), 3);
                    dc.DrawRoundedRectangle(indicator, null, line, FullWidthIndicator ? 0 : 1.5, FullWidthIndicator ? 0 : 1.5);
                }

                break;
        }
    }

    /// <inheritdoc />
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pressed = false;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsEnabled)
        {
            _pressed = true;
            Focus();
            e.Handled = true;
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed)
        {
            _pressed = false;
            e.Handled = true;
            Invoke();
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        if ((e.Key == Key.Enter || e.Key == Key.Space) && IsEnabled)
        {
            e.Handled = true;
            Invoke();
            return;
        }

        // Arrows move between the items of the owner (before a scroll viewer around them takes them for scrolling):
        // Up and Down in a pane, Left and Right in a bar (mirrored right-to-left).
        bool horizontal = Presentation is NavigationItemPresentation.BottomBar or NavigationItemPresentation.TopTab;
        int step = (e.Key, horizontal) switch
        {
            (Key.Down, false) => 1,
            (Key.Up, false) => -1,
            (Key.Right, true) => FlowDirection == FlowDirection.RightToLeft ? -1 : 1,
            (Key.Left, true) => FlowDirection == FlowDirection.RightToLeft ? 1 : -1,
            _ => 0,
        };
        if (step != 0 && Owner is { } owner)
        {
            int index = owner.ItemContainerGenerator.IndexFromContainer(this);
            for (int i = index + step; index >= 0 && i >= 0 && i < owner.Items.Count; i += step)
            {
                if (owner.ItemContainerGenerator.ContainerFromIndex(i) is NavigationItemBase next && next.IsEnabled && next.IsVisible)
                {
                    e.Handled = next.Focus();
                    break;
                }
            }
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty || e.Property == ModernTheme.IsDarkProperty)
        {
            UpdateLook();
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new NavigationItemAutomationPeer(this);

    void IThemed.OnThemeChanged() => UpdateLook();

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var item = (NavigationItemBase)d;
        if (e.OldValue is DependencyObject oldChild and (UIElement or FrameworkContentElement))
        {
            item.RemoveLogicalChild(oldChild);
        }

        if (e.NewValue is DependencyObject newChild and (UIElement or FrameworkContentElement))
        {
            item.AddLogicalChild(newChild);
        }

        if (item.Presentation == NavigationItemPresentation.PaneCompact)
        {
            ToolTipService.SetToolTip(item, e.NewValue is UIElement ? null : e.NewValue);
        }
    }

    private static void OnIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var item = (NavigationItemBase)d;
        item._icon = NavigationTheme.CreateIcon(e.NewValue, 20, item.ForegroundBrush());
        item._iconHost.Child = item._icon;
        item.UpdateLook();
    }

    private static void OnSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var item = (NavigationItemBase)d;
        item.UpdateLook();
        item.RaiseEvent(new RoutedEventArgs((bool)e.NewValue ? Selector.SelectedEvent : Selector.UnselectedEvent, item));
    }

    /// <summary>Sets the presentation (the owners).</summary>
    internal void SetPresentation(NavigationItemPresentation presentation) => Presentation = presentation;

    /// <summary>Whether a top tab's underline spans the whole tab (secondary tabs) instead of its label.</summary>
    internal bool FullWidthIndicator { get; set; }

    /// <summary>Draws the badge over the icon's top right corner (or after the label without an icon).</summary>
    private sealed class BadgeLayer : FrameworkElement
    {
        private readonly NavigationItemBase _item;

        public BadgeLayer(NavigationItemBase item)
        {
            _item = item;
            IsHitTestVisible = false;
            Grid.SetColumnSpan(this, 10);
            Grid.SetRowSpan(this, 10);
        }

        protected override void OnRender(DrawingContext dc)
        {
            object badge = _item.Badge;
            if (!NavigationTheme.BadgeText(badge, out _))
            {
                return;
            }

            Point anchor;
            if (_item._iconHost.IsVisible && _item._iconHost.RenderSize.Width > 0)
            {
                Point icon = _item._iconHost.TranslatePoint(default, this);
                anchor = new Point(icon.X + _item._iconHost.RenderSize.Width, icon.Y + 2);
                if (_item.Presentation == NavigationItemPresentation.PaneExpanded)
                {
                    anchor = new Point(RenderSize.Width - 22, RenderSize.Height / 2);
                }
            }
            else
            {
                Point label = _item._label.TranslatePoint(default, this);
                anchor = new Point(Math.Min(RenderSize.Width - 10, label.X + _item._label.RenderSize.Width + 12), RenderSize.Height / 2);
            }

            NavigationTheme.DrawBadge(dc, _item, badge, anchor);
        }
    }
}
