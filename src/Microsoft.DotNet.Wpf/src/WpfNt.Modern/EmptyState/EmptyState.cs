// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays an illustration, explanation, and optional actions when a view has no content.
/// </summary>
/// <remarks>
/// Null Title and Description use localized Kind defaults. Empty strings suppress them.
/// Actions raise application-owned requests without automatically changing the data. Like the widget, the actions
/// are real <see cref="Button"/>s with their own tab stops (kept in sync with the properties).
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var empty = new EmptyState {
///  Title = "No alerts in the last 24 hours", Bordered = true,
///  Description = "Rules fire here when a threshold is crossed.",
///  ActionText = "Configure rules"
/// };
/// empty.ActionClick += (s, e) => ShowRuleEditor();
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Title)), DefaultEvent(nameof(ActionClick))]
[Description("Displays an explanation and optional actions when content is unavailable.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class EmptyState : VisualControl
{
    private const double ArtSize = 44;

    /// <summary>Identifies the <see cref="Title"/> property.</summary>
    public static readonly DependencyProperty TitleProperty = VisualProps.Register<EmptyState, string>(nameof(Title), null, VisualProps.Measure);

    /// <summary>Identifies the <see cref="Description"/> property.</summary>
    public static readonly DependencyProperty DescriptionProperty = VisualProps.Register<EmptyState, string>(nameof(Description), null, VisualProps.Measure);

    /// <summary>Identifies the <see cref="ActionText"/> property.</summary>
    public static readonly DependencyProperty ActionTextProperty = VisualProps.Register<EmptyState, string>(nameof(ActionText), null, VisualProps.Measure, (s, _, _) => s.SyncActions());

    /// <summary>Identifies the <see cref="SecondaryActionText"/> property.</summary>
    public static readonly DependencyProperty SecondaryActionTextProperty = VisualProps.Register<EmptyState, string>(nameof(SecondaryActionText), null, VisualProps.Measure, (s, _, _) => s.SyncActions());

    /// <summary>Identifies the <see cref="Image"/> property.</summary>
    public static readonly DependencyProperty ImageProperty = VisualProps.Register<EmptyState, ImageSource>(nameof(Image), null);

    /// <summary>Identifies the <see cref="Icon"/> property.</summary>
    public static readonly DependencyProperty IconProperty = VisualProps.Register<EmptyState, string>(nameof(Icon), "", coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Kind"/> property.</summary>
    public static readonly DependencyProperty KindProperty = VisualProps.Register<EmptyState, EmptyStateKind>(nameof(Kind), EmptyStateKind.Empty, VisualProps.Measure);

    /// <summary>Identifies the <see cref="Compact"/> property.</summary>
    public static readonly DependencyProperty CompactProperty = VisualProps.Register<EmptyState, bool>(nameof(Compact), false, VisualProps.Measure);

    /// <summary>Identifies the <see cref="Bordered"/> property.</summary>
    public static readonly DependencyProperty BorderedProperty = VisualProps.Register<EmptyState, bool>(nameof(Bordered), false);

    private readonly Button _action;
    private readonly Button _secondary;
    private Rect _artBounds, _titleBounds, _descriptionBounds;
    private Control _targetControl;
    private INotifyCollectionChanged _targetItems;

    static EmptyState()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(EmptyState), new FrameworkPropertyMetadata(typeof(EmptyState)));
        FocusableProperty.OverrideMetadata(typeof(EmptyState), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Creates a placeholder whose action buttons participate in keyboard navigation.</summary>
    public EmptyState()
    {
        _action = CreateActionButton(secondary: false);
        _secondary = CreateActionButton(secondary: true);
        SyncActions();
        Loaded += (_, _) =>
        {
            RefreshTarget();
            UpdateButtonColors();
        };
    }

    #region Events

    /// <summary>Occurs when the primary action is activated.</summary>
    [Category("Action"), Description("Raised when the primary action is activated.")]
    public event EventHandler ActionClick;

    /// <summary>Occurs when the secondary action is activated.</summary>
    [Category("Action"), Description("Raised when the secondary action is activated.")]
    public event EventHandler SecondaryActionClick;

    /// <summary>Raises ActionClick (and executes Command) without changing the displayed state.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnActionClick(EventArgs e)
    {
        ActionClick?.Invoke(this, e);
        OnClick(e);
    }

    /// <summary>Raises SecondaryActionClick without changing the displayed state.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnSecondaryActionClick(EventArgs e) => SecondaryActionClick?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets the heading. Null uses the localized Kind heading; empty hides it.</summary>
    [DefaultValue(null), Localizable(true), Bindable(true), Category("Appearance"), Description("Heading; null uses the localized default for Kind.")]
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Gets or sets the explanation. Null uses the localized Kind explanation; empty hides it.</summary>
    [DefaultValue(null), Localizable(true), Bindable(true), Category("Appearance"), Description("Explanation; null uses the localized default for Kind.")]
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    /// <summary>Gets or sets the primary action caption. Null or empty hides the action.</summary>
    [DefaultValue(null), Localizable(true), Bindable(true), Category("Appearance"), Description("Primary action caption; null or empty hides it.")]
    public string ActionText { get => (string)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }

    /// <summary>Gets or sets the secondary action caption. Null or empty hides the action.</summary>
    [DefaultValue(null), Localizable(true), Bindable(true), Category("Appearance"), Description("Secondary action caption; null or empty hides it.")]
    public string SecondaryActionText { get => (string)GetValue(SecondaryActionTextProperty); set => SetValue(SecondaryActionTextProperty, value); }

    /// <summary>Gets or sets the image displayed in preference to Icon and the default art.</summary>
    [DefaultValue(null), Localizable(true), Bindable(true), Category("Appearance"), Description("Borrowed image displayed before Icon and default art.")]
    public ImageSource Image { get => (ImageSource)GetValue(ImageProperty); set => SetValue(ImageProperty, value); }

    /// <summary>Gets or sets an image source (file path, file or pack URL, data URI). Empty uses the Kind illustration.</summary>
    [DefaultValue(""), Localizable(true), Bindable(true), Category("Appearance"), Description("Theme image name or URL; empty uses the Kind illustration.")]
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>Gets or sets the default illustration and localized explanation.</summary>
    [DefaultValue(EmptyStateKind.Empty), Category("Appearance"), Description("Selects default art and localized text.")]
    public EmptyStateKind Kind { get => (EmptyStateKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>Gets or sets whether a compact horizontal layout is used.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Uses a compact horizontal layout.")]
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    /// <summary>Gets or sets whether the themed dashed outline is displayed.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Displays the themed dashed border.")]
    public bool Bordered { get => (bool)GetValue(BorderedProperty); set => SetValue(BorderedProperty, value); }

    /// <summary>
    /// Gets or sets an existing grid or list (an <see cref="ItemsControl"/> such as DataGrid, ListView or ListBox) whose
    /// empty collection controls this overlay: the empty state is visible while the target is visible and has no
    /// items. Place the empty state over the target (e.g. in the same Grid cell).
    /// </summary>
    /// <exception cref="ArgumentException">The control is not an ItemsControl, or is this control or a descendant.</exception>
    [DefaultValue(null), Category("Behavior"), Description("Grid or list covered when its collection is empty.")]
    public Control TargetControl
    {
        get => _targetControl;
        set
        {
            if (ReferenceEquals(_targetControl, value))
            {
                return;
            }

            if (value is not null && value is not ItemsControl)
            {
                throw new ArgumentException("TargetControl must be a DataGridView or ListView.", nameof(value));
            }

            if (value is not null && (ReferenceEquals(value, this) || value.IsDescendantOf(this)))
            {
                throw new ArgumentException("TargetControl cannot be a descendant.", nameof(value));
            }

            DetachTarget();
            _targetControl = value;
            AttachTarget();
            RefreshTarget();
        }
    }

    /// <summary>The primary action button.</summary>
    internal Button ActionButton => _action;

    /// <summary>The secondary action button.</summary>
    internal Button SecondaryActionButton => _secondary;

    /// <summary>The heading after applying the localized Kind default.</summary>
    internal string ResolvedTitle => ControlText.Get("EmptyStateDefault" + Kind + "Title", Title);

    /// <summary>The explanation after applying the localized Kind default.</summary>
    internal string ResolvedDescription => ControlText.Get("EmptyStateDefault" + Kind + "Description", Description);

    #endregion

    #region Methods

    /// <summary>Synchronizes visibility after changes without collection events.</summary>
    [Description("Refreshes target bounds and empty-collection visibility.")]
    public void RefreshTarget()
    {
        // WPF NT: a layout change in a closed window fails fast (Window.GetWindowMinMax asserts on the disposed
        // composition target), and closing hides the target. Outside a live window, Loaded refreshes later.
        if (_targetControl is ItemsControl target && (PresentationSource.FromVisual(this) is not null || Window.GetWindow(this) is null))
        {
            Visibility = target.IsVisible && target.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void AttachTarget()
    {
        if (_targetControl is ItemsControl target)
        {
            _targetItems = target.Items;
            _targetItems.CollectionChanged += OnTargetChanged;
            target.IsVisibleChanged += OnTargetVisibleChanged;
        }
    }

    private void DetachTarget()
    {
        if (_targetItems is not null)
        {
            _targetItems.CollectionChanged -= OnTargetChanged;
            _targetItems = null;
        }

        if (_targetControl is not null)
        {
            _targetControl.IsVisibleChanged -= OnTargetVisibleChanged;
        }
    }

    private void OnTargetChanged(object sender, NotifyCollectionChangedEventArgs e) => RefreshTarget();

    private void OnTargetVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshTarget();

    #endregion

    #region Actions

    private Button CreateActionButton(bool secondary)
    {
        var button = new Button { Visibility = Visibility.Collapsed, Padding = new Thickness(14, 6, 14, 6), MinHeight = 32, FontSize = 13 };
        button.SetResourceReference(StyleProperty, new ComponentResourceKey(typeof(EmptyState), "ActionButton"));
        button.Click += (_, _) => ActivateAction(secondary);
        AddVisualChild(button);
        AddLogicalChild(button);
        return button;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            UpdateButtonColors();
        }
    }

    // The "button" appearance of the theme: buttonFace surface, 1 px frame, buttonText caption, focus shadow.
    private void UpdateButtonColors()
    {
        foreach (Button button in new[] { _action, _secondary })
        {
            button.Background = ModernTheme.GetBrush(this, "EmptyState.ButtonBack", "#EDF0F3", "#2C313C");
            button.BorderBrush = ModernTheme.GetBrush(this, "EmptyState.ButtonBorder", "#CCCCCC", "#4A5263");
            button.Foreground = ModernTheme.GetBrush(this, "EmptyState.ButtonText", "#212629", "#E6E9EF");
            button.Tag = ModernTheme.Brush(VisualPaint.FocusRing(this));
        }
    }

    private void SyncActions()
    {
        if (_action is null || _secondary is null)
        {
            return;
        }

        _action.Content = ActionText ?? "";
        _action.Visibility = string.IsNullOrEmpty(ActionText) ? Visibility.Collapsed : Visibility.Visible;
        _secondary.Content = SecondaryActionText ?? "";
        _secondary.Visibility = string.IsNullOrEmpty(SecondaryActionText) ? Visibility.Collapsed : Visibility.Visible;
        InvalidateMeasure();
    }

    private void ActivateAction(bool secondary)
    {
        if (!IsEnabled || !IsVisible)
        {
            return;
        }

        if (secondary)
        {
            if (!string.IsNullOrEmpty(SecondaryActionText))
            {
                OnSecondaryActionClick(EventArgs.Empty);
            }
        }
        else if (!string.IsNullOrEmpty(ActionText))
        {
            OnActionClick(EventArgs.Empty);
        }
    }

    /// <summary>Activates the primary action as a click on its button would.</summary>
    public void PerformAction() => ActivateAction(false);

    #endregion

    #region Layout and painting

    private VisualFont TitleFont => UIFont(14, FontWeights.Bold);

    private VisualFont DescriptionFont => UIFont(13);

    private double ContentPadding => Compact ? 12 : 24;

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => _action,
        1 => _secondary,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    protected internal override Collections.IEnumerator LogicalChildren => new[] { _action, _secondary }.GetEnumerator();

    private List<Button> VisibleButtons => [.. new[] { _action, _secondary }.Where(b => b.Visibility == Visibility.Visible)];

    protected override Size MeasureOverride(Size constraint)
    {
        foreach (Button button in new[] { _action, _secondary })
        {
            button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        double width = double.IsInfinity(constraint.Width) ? 420 : constraint.Width;
        double height = double.IsInfinity(constraint.Height) ? 220 : constraint.Height;
        (double natural, _) = Layout(new Size(width, height), arrange: false);
        // The Wisej default size (420 x 220), or the natural size when the content needs more.
        return new Size(Math.Min(width, 420), Math.Min(Math.Max(natural, 220), height == 220 ? Math.Max(natural, 220) : height));
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        Layout(arrangeBounds, arrange: true);
        return arrangeBounds;
    }

    // Lays out the art, texts and buttons in a surface of the given size; returns the natural height.
    private (double Height, bool Arranged) Layout(Size size, bool arrange)
    {
        double pad = ContentPadding;
        Rect content = new(pad, pad, Math.Max(0, size.Width - (2 * pad)), Math.Max(0, size.Height - (2 * pad)));
        string title = ResolvedTitle, description = ResolvedDescription;
        List<Button> buttons = VisibleButtons;
        double actionsWidth = buttons.Sum(b => b.DesiredSize.Width) + (Math.Max(0, buttons.Count - 1) * 8) + (buttons.Count > 0 ? 12 : 0);
        double actionsHeight = buttons.Count > 0 ? buttons.Max(b => b.DesiredSize.Height) + 12 : 0;
        double natural;

        if (Compact)
        {
            double textWidth = Math.Max(0, content.Width - ArtSize - 16 - (actionsWidth > 0 ? actionsWidth + 16 : 0));
            Size titleSize = VisualPaint.MeasureWrapped(this, title, TitleFont, textWidth);
            Size descSize = VisualPaint.MeasureWrapped(this, description, DescriptionFont, textWidth);
            double textHeight = titleSize.Height + descSize.Height + (titleSize.Height > 0 && descSize.Height > 0 ? 7 : 0);
            double rowHeight = Math.Max(ArtSize, Math.Max(textHeight, actionsHeight));
            natural = rowHeight + (2 * pad);
            double top = content.Top + Math.Round((content.Height - rowHeight) / 2);
            _artBounds = new Rect(content.Left, top + Math.Round((rowHeight - ArtSize) / 2), ArtSize, ArtSize);
            double textX = content.Left + ArtSize + 16;
            double ty = top + Math.Round((rowHeight - textHeight) / 2);
            _titleBounds = new Rect(textX, ty, textWidth, titleSize.Height);
            _descriptionBounds = new Rect(textX, ty + titleSize.Height + (titleSize.Height > 0 ? 7 : 0), textWidth, descSize.Height);
            double bx = content.Right - actionsWidth + 6;
            foreach (Button button in buttons)
            {
                if (arrange)
                {
                    button.Arrange(new Rect(new Point(bx, top + Math.Round((rowHeight - button.DesiredSize.Height) / 2)), button.DesiredSize));
                }

                bx += button.DesiredSize.Width + 8;
            }
        }
        else
        {
            Size titleSize = VisualPaint.MeasureWrapped(this, title, TitleFont, content.Width);
            Size descSize = VisualPaint.MeasureWrapped(this, description, DescriptionFont, content.Width);
            double textHeight = titleSize.Height + descSize.Height + (titleSize.Height > 0 && descSize.Height > 0 ? 7 : 0);
            double total = ArtSize + (textHeight > 0 ? 10 + textHeight : 0) + (actionsHeight > 0 ? 10 + actionsHeight : 0);
            natural = total + (2 * pad);
            double y = content.Top + Math.Round((content.Height - total) / 2);
            double centerX = content.Left + (content.Width / 2);
            _artBounds = new Rect(Math.Round(centerX - (ArtSize / 2)), y, ArtSize, ArtSize);
            y += ArtSize;
            if (textHeight > 0)
            {
                y += 10;
                _titleBounds = new Rect(content.Left, y, content.Width, titleSize.Height);
                _descriptionBounds = new Rect(content.Left, y + titleSize.Height + (titleSize.Height > 0 ? 7 : 0), content.Width, descSize.Height);
                y += textHeight;
            }
            else
            {
                _titleBounds = _descriptionBounds = Rect.Empty;
            }

            if (actionsHeight > 0)
            {
                y += 10 + 6;
                double bx = Math.Round(centerX - ((actionsWidth - 12) / 2));
                foreach (Button button in buttons)
                {
                    if (arrange)
                    {
                        button.Arrange(new Rect(new Point(bx, y), button.DesiredSize));
                    }

                    bx += button.DesiredSize.Width + 8;
                }
            }
        }

        if (arrange)
        {
            foreach (Button button in new[] { _action, _secondary }.Where(b => b.Visibility != Visibility.Visible))
            {
                button.Arrange(new Rect(0, 0, 0, 0));
            }
        }

        return (natural, true);
    }

    protected override void Paint(DrawingContext dc)
    {
        Rect bounds = new(0, 0, ActualWidth, ActualHeight);
        VisualPaint.FillRound(dc, ModernTheme.Get(this, "EmptyState.Background", VisualPaint.Window(this), VisualPaint.Window(this)), bounds, 8);
        Color muted = ModernTheme.Get(this, "EmptyState.Muted", "#8994AA", "#97A2B6");
        VisualPaint.FillRound(dc, ModernTheme.Get(this, "EmptyState.Art", "#EDF0F6", "#2C313C"), _artBounds, 12);
        Rect inner = _artBounds;
        inner.Inflate(-10, -10);
        if (Image is { } image)
        {
            VisualPaint.DrawImage(dc, image, inner);
        }
        else if (!VisualPaint.DrawIcon(dc, Icon, inner, muted, visual: this))
        {
            PaintSymbol(dc, Kind, new Rect(_artBounds.X + ((_artBounds.Width - 24) / 2), _artBounds.Y + ((_artBounds.Height - 24) / 2), 24, 24), muted);
        }

        TextAlignment align = Compact ? TextAlignment.Left : TextAlignment.Center;
        string title = ResolvedTitle, description = ResolvedDescription;
        if (title.Length > 0 && !_titleBounds.IsEmpty)
        {
            Color titleColor = ModernTheme.Get(this, "EmptyState.Title", VisualPaint.WindowText(this), VisualPaint.WindowText(this));
            VisualPaint.Wrapped(dc, this, title, TitleFont, _titleBounds, titleColor, align);
        }

        if (description.Length > 0 && !_descriptionBounds.IsEmpty)
        {
            VisualPaint.Wrapped(dc, this, description, DescriptionFont, _descriptionBounds, muted, align);
        }

        // The dashed outline (bordered state) over the surface.
        if (Bordered)
        {
            VisualPaint.StrokeRound(dc, ModernTheme.Get(this, "EmptyState.Border", "#CED4E5", "#4A5263"), bounds, 8, 1, new DoubleCollection { 4, 3 });
        }
    }

    /// <summary>Draws the Kind symbol (the 24x24 SVG strokes of the widget, 1.8 px, round caps).</summary>
    internal static void PaintSymbol(DrawingContext dc, EmptyStateKind kind, Rect box, Color color)
    {
        dc.PushTransform(new MatrixTransform(box.Width / 24, 0, 0, box.Height / 24, box.X, box.Y));
        Pen pen = VisualPaint.Pen(color, 1.8, PenLineCap.Round);
        Brush brush = ModernTheme.Brush(color);
        switch (kind)
        {
            case EmptyStateKind.NoResults:
                dc.DrawEllipse(null, pen, new Point(10, 10), 6.5, 6.5);
                dc.DrawLine(pen, new Point(15, 15), new Point(21, 21));
                break;
            case EmptyStateKind.Error:
                dc.DrawLine(pen, new Point(12, 3), new Point(12, 15));
                dc.DrawEllipse(brush, null, new Point(12, 20), 1, 1);
                break;
            case EmptyStateKind.Offline:
                dc.DrawLine(pen, new Point(3, 3), new Point(21, 21));
                dc.DrawGeometry(null, pen, Geometry.Parse("M3 9 a14 14 0 0 1 2 -1.4 M9 5.3 A14 14 0 0 1 21 9 M6 13 a9 9 0 0 1 3 -1.8 M14 11 a9 9 0 0 1 4 2 M10 17 a3 3 0 0 1 4 0"));
                dc.DrawEllipse(brush, null, new Point(12, 21), 1, 1);
                break;
            default:
                dc.DrawEllipse(null, pen, new Point(12, 12), 9, 9);
                break;
        }

        dc.Pop();
    }

    #endregion
}
