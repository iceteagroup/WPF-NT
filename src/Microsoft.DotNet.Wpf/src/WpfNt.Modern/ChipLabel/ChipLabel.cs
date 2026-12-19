// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays a compact status or category label with an optional icon, status dot, and close button.
/// </summary>
/// <remarks>
/// Text is plain text. Selectable enables user toggling; Selected can always be set in code.
/// Closing raises CloseClick without removing the control. ChipSize is a visual preset, while Width/Height
/// specify outer bounds (by default the chip sizes to its content). Click is available even when Selectable is false.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var chip = new ChipLabel { Text = "Healthy", Tone = ChipTone.Success, ShowDot = true, Closable = true, Selectable = true };
/// chip.CloseClick += (s, e) => chip.Visibility = Visibility.Collapsed;
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Text)), DefaultEvent(nameof(Click))]
[Description("Displays a compact status or category with an optional icon, dot, and close action.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ChipLabel : VisualControl
{
    private const double Gap = 6;
    private const double DotSize = 7;
    private const double IconSize = 14;
    private const double CloseSize = 18;

    /// <summary>Identifies the <see cref="Text"/> property.</summary>
    public static readonly DependencyProperty TextProperty = VisualProps.Register<ChipLabel, string>(nameof(Text), "", VisualProps.Measure, coerce: (_, v) => v ?? "", bindsTwoWay: false);

    /// <summary>Identifies the <see cref="Icon"/> property.</summary>
    public static readonly DependencyProperty IconProperty = VisualProps.Register<ChipLabel, string>(nameof(Icon), "", VisualProps.Measure, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Variant"/> property.</summary>
    public static readonly DependencyProperty VariantProperty = VisualProps.Register<ChipLabel, ChipVariant>(nameof(Variant), ChipVariant.Soft);

    /// <summary>Identifies the <see cref="Tone"/> property.</summary>
    public static readonly DependencyProperty ToneProperty = VisualProps.Register<ChipLabel, ChipTone>(nameof(Tone), ChipTone.Neutral);

    /// <summary>Identifies the <see cref="Shape"/> property.</summary>
    public static readonly DependencyProperty ShapeProperty = VisualProps.Register<ChipLabel, ChipShape>(nameof(Shape), ChipShape.Pill);

    /// <summary>Identifies the <see cref="ChipSize"/> property.</summary>
    public static readonly DependencyProperty ChipSizeProperty = VisualProps.Register<ChipLabel, ChipSize>(nameof(ChipSize), ChipSize.Medium, VisualProps.Measure);

    /// <summary>Identifies the <see cref="ShowDot"/> property.</summary>
    public static readonly DependencyProperty ShowDotProperty = VisualProps.Register<ChipLabel, bool>(nameof(ShowDot), false, VisualProps.Measure, (c, _, _) => c.UpdatePulse());

    /// <summary>Identifies the <see cref="Pulse"/> property.</summary>
    public static readonly DependencyProperty PulseProperty = VisualProps.Register<ChipLabel, bool>(nameof(Pulse), false, VisualProps.Render, (c, _, _) => c.UpdatePulse());

    /// <summary>Identifies the <see cref="Closable"/> property.</summary>
    public static readonly DependencyProperty ClosableProperty = VisualProps.Register<ChipLabel, bool>(nameof(Closable), false, VisualProps.Measure);

    /// <summary>Identifies the <see cref="Selectable"/> property.</summary>
    public static readonly DependencyProperty SelectableProperty = VisualProps.Register<ChipLabel, bool>(nameof(Selectable), false);

    /// <summary>Identifies the <see cref="Selected"/> property.</summary>
    public static readonly DependencyProperty SelectedProperty = VisualProps.Register<ChipLabel, bool>(nameof(Selected), false, VisualProps.Render, (c, _, _) => c.OnSelectedChanged(EventArgs.Empty), bindsTwoWay: true);

    /// <summary>Identifies the <see cref="CloseText"/> property.</summary>
    public static readonly DependencyProperty CloseTextProperty = VisualProps.Register<ChipLabel, string>(nameof(CloseText), null);

    private readonly VisualTicker _pulse;
    private bool _closeHot;
    private bool _closePressed;

    static ChipLabel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ChipLabel), new FrameworkPropertyMetadata(typeof(ChipLabel)));
    }

    /// <summary>Initializes a soft, neutral, pill-shaped chip.</summary>
    public ChipLabel()
    {
        _pulse = new VisualTicker(this, 50);
        IsVisibleChanged += (_, _) => UpdatePulse();
    }

    #region Events

    /// <summary>
    /// Occurs when the separate close button is activated. The control remains alive and visible.
    /// </summary>
    [Category("Action"), Description("Occurs when close is activated; the control is not automatically removed.")]
    public event EventHandler CloseClick;

    /// <summary>
    /// Occurs when Selected changes through code or user interaction.
    /// </summary>
    [Category("Property Changed"), Description("Occurs when Selected changes.")]
    public event EventHandler SelectedChanged;

    /// <summary>Raises the CloseClick event.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCloseClick(EventArgs e) => CloseClick?.Invoke(this, e);

    /// <summary>Raises the SelectedChanged event.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnSelectedChanged(EventArgs e) => SelectedChanged?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets the plain text caption. Null becomes an empty string.</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The plain text caption.")]
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Gets or sets an image source (a file path, file or pack URL, or data URI) displayed before the text.</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The image source or theme image name.")]
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>Gets or sets the soft, filled, or outline color treatment.</summary>
    [DefaultValue(ChipVariant.Soft), Category("Appearance"), Description("The soft, filled, or outline treatment.")]
    public ChipVariant Variant { get => (ChipVariant)GetValue(VariantProperty); set => SetValue(VariantProperty, value); }

    /// <summary>Gets or sets the semantic color palette.</summary>
    [DefaultValue(ChipTone.Neutral), Category("Appearance"), Description("The semantic color palette.")]
    public ChipTone Tone { get => (ChipTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets the pill or rounded rectangle shape.</summary>
    [DefaultValue(ChipShape.Pill), Category("Appearance"), Description("The pill or rounded rectangle shape.")]
    public ChipShape Shape { get => (ChipShape)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    /// <summary>Gets or sets the spacing and font preset. Width and Height still control the outer bounds.</summary>
    [DefaultValue(ChipSize.Medium), Category("Appearance"), Description("The spacing and font preset, independent of the outer Size.")]
    public ChipSize ChipSize { get => (ChipSize)GetValue(ChipSizeProperty); set => SetValue(ChipSizeProperty, value); }

    /// <summary>Gets or sets whether a status dot appears before the text.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether a status dot is visible.")]
    public bool ShowDot { get => (bool)GetValue(ShowDotProperty); set => SetValue(ShowDotProperty, value); }

    /// <summary>Gets or sets whether the visible status dot pulses. Disabled client area animations stop it.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether the status dot pulses when reduced motion is not requested.")]
    public bool Pulse { get => (bool)GetValue(PulseProperty); set => SetValue(PulseProperty, value); }

    /// <summary>Gets or sets whether a separate close button is displayed.</summary>
    [DefaultValue(false), Category("Behavior"), Description("Whether the separate close action is visible.")]
    public bool Closable { get => (bool)GetValue(ClosableProperty); set => SetValue(ClosableProperty, value); }

    /// <summary>Gets or sets whether activation toggles Selected. Click is raised in either mode.</summary>
    /// <remarks>Unrelated to keyboard focus (Focusable). Turning Selectable off preserves Selected.</remarks>
    [DefaultValue(false), Category("Behavior"), Description("Whether activation toggles Selected.")]
    public bool Selectable { get => (bool)GetValue(SelectableProperty); set => SetValue(SelectableProperty, value); }

    /// <summary>Gets or sets the selection state, raising SelectedChanged once for each actual change.</summary>
    [DefaultValue(false), Bindable(true), Category("Behavior"), Description("The selection state.")]
    public bool Selected { get => (bool)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    /// <summary>Gets or sets the localized override for the "Close {0}" text.</summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text without changing
    /// the operation. {0} is the item caption. Literal braces can be written as <c>{{</c> and <c>}}</c>.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Close {0}”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string CloseText { get => (string)GetValue(CloseTextProperty); set => SetValue(CloseTextProperty, value); }

    #endregion

    #region Layout and painting

    /// <summary>The colors of a tone: strong (text, outline, dot), soft (soft background) and filled (filled background).</summary>
    internal static (Color Strong, Color Soft, Color Filled) ToneColors(DependencyObject e, ChipTone tone) => tone switch
    {
        ChipTone.Primary => (ModernTheme.Get(e, "ChipLabel.Primary", "#4F46E5", "#A5A0FF"), ModernTheme.Get(e, "ChipLabel.PrimarySoft", "#ECEBFF", "#2D2A5A"), ModernTheme.Get(e, "ChipLabel.PrimaryFilled", "#4F46E5", "#5B53EE")),
        ChipTone.Success => (ModernTheme.Get(e, "ChipLabel.Success", "#008E50", "#4ADE96"), ModernTheme.Get(e, "ChipLabel.SuccessSoft", "#DEF6E9", "#173B2A"), ModernTheme.Get(e, "ChipLabel.SuccessFilled", "#008E50", "#0A8A50")),
        ChipTone.Warning => (ModernTheme.Get(e, "ChipLabel.Warning", "#B95600", "#FFB066"), ModernTheme.Get(e, "ChipLabel.WarningSoft", "#FFF1E0", "#43301A"), ModernTheme.Get(e, "ChipLabel.WarningFilled", "#B95600", "#B95A0A")),
        ChipTone.Danger => (ModernTheme.Get(e, "ChipLabel.Danger", "#D82032", "#FF7A86"), ModernTheme.Get(e, "ChipLabel.DangerSoft", "#FFE5E9", "#4A1E25"), ModernTheme.Get(e, "ChipLabel.DangerFilled", "#D82032", "#C8283A")),
        _ => (ModernTheme.Get(e, "ChipLabel.Neutral", "#556178", "#B2BACB"), ModernTheme.Get(e, "ChipLabel.NeutralSoft", "#EEF0F5", "#2C313C"), ModernTheme.Get(e, "ChipLabel.NeutralFilled", "#556178", "#4E5869")),
    };

    private Thickness ChipPadding => ChipSize switch
    {
        ChipSize.Small => new Thickness(8, 2, 8, 2),
        ChipSize.Large => new Thickness(12, 5, 12, 5),
        _ => new Thickness(10, 3, 10, 3),
    };

    private VisualFont ChipFont => UIFont(ChipSize switch { ChipSize.Small => 11, ChipSize.Large => 14, _ => 12 });

    private bool HasIconSource => VisualPaint.HasIcon(Icon);

    private Rect ContentBounds
    {
        get
        {
            Thickness p = ChipPadding;
            return new Rect(p.Left + 1, p.Top + 1, Math.Max(0, ActualWidth - p.Left - p.Right - 2), Math.Max(0, ActualHeight - p.Top - p.Bottom - 2));
        }
    }

    /// <summary>The bounds of the close button, or empty when the chip is not closable.</summary>
    internal Rect CloseBounds
    {
        get
        {
            if (!Closable)
            {
                return Rect.Empty;
            }

            Rect content = ContentBounds;
            // Logical coordinates: WPF mirrors the rendering and the pointer of right-to-left elements.
            return new Rect(content.Right - CloseSize, content.Top + ((content.Height - CloseSize) / 2), CloseSize, CloseSize);
        }
    }

    /// <summary>Whether the pointer is over the close button.</summary>
    internal bool IsCloseHot => _closeHot;

    /// <summary>The size that fits the caption, dot, icon and close button with the ChipSize padding.</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        Thickness padding = ChipPadding;
        Size text = VisualPaint.Measure(this, Text, ChipFont);
        double width = Math.Ceiling(text.Width);
        int parts = 0;
        if (ShowDot)
        {
            width += DotSize;
            parts++;
        }

        if (HasIconSource)
        {
            width += IconSize;
            parts++;
        }

        if (Closable)
        {
            width += CloseSize;
            parts++;
        }

        width += parts * Gap;
        double height = Math.Max(Math.Max(Math.Ceiling(text.Height), Closable ? CloseSize : 0), HasIconSource ? IconSize : 0);
        return new Size(width + padding.Left + padding.Right + 2, height + padding.Top + padding.Bottom + 2);
    }

    protected override void Paint(DrawingContext dc)
    {
        (Color strong, Color soft, Color filled) = ToneColors(this, Tone);
        ChipVariant variant = Variant;
        Color back = variant switch { ChipVariant.Filled => filled, ChipVariant.Outline => Colors.Transparent, _ => soft };
        Color fore = variant == ChipVariant.Filled ? ModernTheme.Get(this, "ChipLabel.FilledText", "#FFFFFF", "#FFFFFF") : strong;
        Color border = variant == ChipVariant.Outline ? strong : Colors.Transparent;
        double borderWidth = 1;
        if (Selected)
        {
            border = ToneColors(this, ChipTone.Primary).Strong;
            borderWidth = 2;
        }

        double radius = Shape == ChipShape.Rounded ? 6 : 999;
        Rect chip = new(0, 0, ActualWidth, ActualHeight);
        if (ShowFocus)
        {
            // The mixin draws a 2 px focus shadow outside the chip; here the chip is inset to keep it in bounds.
            VisualPaint.FillRound(dc, VisualPaint.FocusRing(this), chip, radius);
            chip.Inflate(-2, -2);
        }

        VisualPaint.FillRound(dc, back, chip, radius);
        bool hot = IsMouseOver && !_closeHot && IsEnabled;
        if (hot)
        {
            Color overlay = variant == ChipVariant.Outline ? VisualPaint.Alpha(strong, 0.08)
                : VisualPaint.Alpha(variant == ChipVariant.Filled ? Colors.White : strong, IsPressed ? 0.16 : 0.08);
            VisualPaint.FillRound(dc, overlay, chip, radius);
        }

        VisualPaint.StrokeRound(dc, border, chip, radius, borderWidth);

        Rect content = ContentBounds;
        double left = content.Left, right = content.Right;
        double middle = content.Top + (content.Height / 2);

        // WPF mirrors the drawing of right-to-left elements: lay out in logical (left-to-right) coordinates.
        if (ShowDot)
        {
            Color dot = variant == ChipVariant.Filled ? fore : strong;
            double scale = 1, opacity = 1;
            if (Pulse && IsEnabled && _pulse.IsRunning)
            {
                // @keyframes wisej-chiplabel-pulse: 1.5 s, opacity 1 -> .45, scale 1 -> 1.35.
                double phase = _pulse.Seconds % 1.5 / 1.5;
                double wave = (1 - Math.Cos(phase * Math.PI * 2)) / 2;
                scale = 1 + (0.35 * wave);
                opacity = 1 - (0.55 * wave);
            }

            double size = DotSize * scale;
            double cx = left + (DotSize / 2);
            VisualPaint.FillEllipse(dc, VisualPaint.Alpha(dot, opacity), new Rect(cx - (size / 2), middle - (size / 2), size, size));
            left += DotSize + Gap;
        }

        if (HasIconSource)
        {
            VisualPaint.DrawIcon(dc, Icon, new Rect(left, middle - (IconSize / 2), IconSize, IconSize), variant == ChipVariant.Filled ? fore : strong, visual: this);
            left += IconSize + Gap;
        }

        if (Closable)
        {
            Rect close = new(right - CloseSize, middle - (CloseSize / 2), CloseSize, CloseSize);
            right -= CloseSize + Gap;
            Color glyph = fore;
            if (_closeHot)
            {
                VisualPaint.FillEllipse(dc, ModernTheme.Get(this, "ChipLabel.CloseHover", variant == ChipVariant.Filled ? "#33FFFFFF" : "#DFE4EF", "#3A4150"), close);
                glyph = variant == ChipVariant.Filled ? fore : ModernTheme.Get(this, "ChipLabel.CloseHoverText", "#334155", "#E2E8F0");
            }

            const double c = 3;
            Point center = new(close.Left + (close.Width / 2), close.Top + (close.Height / 2));
            VisualPaint.Line(dc, glyph, 1.4, new Point(center.X - c, center.Y - c), new Point(center.X + c, center.Y + c), PenLineCap.Round);
            VisualPaint.Line(dc, glyph, 1.4, new Point(center.X - c, center.Y + c), new Point(center.X + c, center.Y - c), PenLineCap.Round);
        }

        Rect label = new(left, content.Top, Math.Max(0, right - left), content.Height);
        VisualPaint.Text(dc, this, Text, ChipFont, label, fore, TextAlignment.Center);
    }

    private void UpdatePulse() => _pulse.Update(Pulse && ShowDot && IsEnabled && IsVisible);

    #endregion

    #region Input

    private bool InClose(Point p)
    {
        Rect close = CloseBounds;
        if (close.IsEmpty)
        {
            return false;
        }

        return close.Contains(p);
    }

    private void Activate()
    {
        if (!IsEnabled)
        {
            return;
        }

        if (Selectable)
        {
            Selected = !Selected;
        }

        OnClick(EventArgs.Empty);
    }

    /// <summary>Raises CloseClick when the chip is enabled and closable.</summary>
    internal void PerformClose()
    {
        if (IsEnabled && Closable)
        {
            OnCloseClick(EventArgs.Empty);
        }
    }

    /// <summary>Activates the chip as a click would: toggles Selected when Selectable and raises Click.</summary>
    public void PerformClick() => Activate();

    protected override object HitTestPart(Point point) => InClose(point) ? "close" : "chip";

    protected override object GetPartToolTip(object part)
    {
        if (!"close".Equals(part))
        {
            return null;
        }

        string text = VisualPaint.Format(ControlText.Get("ChipLabelDefaultCloseText", CloseText), Text);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
        _closeHot = "close".Equals(newPart);
        InvalidateVisual();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        e.Handled = true;
        _closePressed = InClose(e.GetPosition(this));
        if (_closePressed)
        {
            CaptureMouse();
        }
        else
        {
            BeginPress();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        bool closePressed = _closePressed;
        _closePressed = false;
        if (closePressed)
        {
            ReleaseMouseCapture();
            if (InClose(e.GetPosition(this)))
            {
                PerformClose();
            }

            e.Handled = true;
            return;
        }

        if (EndPress(e))
        {
            e.Handled = true;
            Activate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                e.Handled = true;
                Activate();
                break;
            case Key.Delete:
            case Key.Back:
                if (Closable)
                {
                    e.Handled = true;
                    PerformClose();
                }

                break;
        }
    }

    #endregion
}
