// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column of row command buttons; the actions after <see cref="Overflow"/> are in a "…" menu.
/// </summary>
/// <example>
/// <code>
/// var actions = new DataGridViewActionsColumn();
/// actions.Actions.Add(new CardAction { Name = "view", Text = "View", Icon = "Images/eye.png" });
/// actions.ActionClick += (s, e) => Open(e.DataBoundItem, e.Action.Name);
/// </code>
/// </example>
[System.Windows.Markup.ContentProperty(nameof(Actions))]
public partial class DataGridViewActionsColumn : DataGridViewVisualColumn
{
    private ContextMenu _menu;
    private readonly GridToneMap _actionTones;

    /// <summary>Initializes a new actions column.</summary>
    public DataGridViewActionsColumn()
    {
        GridCollectionWatcher.Watch(Actions, () => NotifySettingChanged(nameof(Actions)));
        _actionTones = new GridToneMap(() => NotifySettingChanged(nameof(ActionTones)));
    }

    /// <summary>Identifies the <see cref="ButtonHeight"/> dependency property.</summary>
    public static readonly DependencyProperty ButtonHeightProperty = DependencyProperty.Register(
        nameof(ButtonHeight), typeof(double), typeof(DataGridViewActionsColumn), new PropertyMetadata(28d, OnChanged), v => v is double d && d >= 8 && d <= 128);

    /// <summary>Identifies the <see cref="ButtonPadding"/> dependency property.</summary>
    public static readonly DependencyProperty ButtonPaddingProperty = DependencyProperty.Register(
        nameof(ButtonPadding), typeof(double), typeof(DataGridViewActionsColumn), new PropertyMetadata(6d, OnChanged), v => v is double d && d >= 0 && d <= 64);

    /// <summary>Identifies the <see cref="ButtonSpacing"/> dependency property.</summary>
    public static readonly DependencyProperty ButtonSpacingProperty = DependencyProperty.Register(
        nameof(ButtonSpacing), typeof(double), typeof(DataGridViewActionsColumn), new PropertyMetadata(5d, OnChanged), v => v is double d && d >= 0 && d <= 64);

    /// <summary>Identifies the <see cref="ButtonCornerRadius"/> dependency property.</summary>
    public static readonly DependencyProperty ButtonCornerRadiusProperty = DependencyProperty.Register(
        nameof(ButtonCornerRadius), typeof(double), typeof(DataGridViewActionsColumn), new PropertyMetadata(5d, OnChanged), v => v is double d && d >= 0 && d <= 64);

    /// <summary>Identifies the <see cref="IconSize"/> dependency property.</summary>
    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(DataGridViewActionsColumn), new PropertyMetadata(14d, OnChanged), v => v is double d && d >= 4 && d <= 64);

    /// <summary>Identifies the <see cref="ButtonFontWeight"/> dependency property.</summary>
    public static readonly DependencyProperty ButtonFontWeightProperty = DependencyProperty.Register(
        nameof(ButtonFontWeight), typeof(FontWeight), typeof(DataGridViewActionsColumn), new PropertyMetadata(FontWeights.Normal, OnChanged));

    /// <summary>Gets or sets the height of the buttons (the "action" mixin: 28); icon-only buttons are square.</summary>
    [DefaultValue(28d), Category("Appearance"), Description("Height of the buttons.")]
    public double ButtonHeight
    {
        get => (double)GetValue(ButtonHeightProperty);
        set => SetValue(ButtonHeightProperty, value);
    }

    /// <summary>Gets or sets the horizontal padding of the buttons with text (the "action" mixin: 6).</summary>
    [DefaultValue(6d), Category("Appearance"), Description("Horizontal padding of the buttons with text.")]
    public double ButtonPadding
    {
        get => (double)GetValue(ButtonPaddingProperty);
        set => SetValue(ButtonPaddingProperty, value);
    }

    /// <summary>Gets or sets the gap between the buttons (the renderer: 5).</summary>
    [DefaultValue(5d), Category("Appearance"), Description("Gap between the buttons.")]
    public double ButtonSpacing
    {
        get => (double)GetValue(ButtonSpacingProperty);
        set => SetValue(ButtonSpacingProperty, value);
    }

    /// <summary>Gets or sets the corner radius of the buttons (the "action" mixin: 5).</summary>
    [DefaultValue(5d), Category("Appearance"), Description("Corner radius of the buttons.")]
    public double ButtonCornerRadius
    {
        get => (double)GetValue(ButtonCornerRadiusProperty);
        set => SetValue(ButtonCornerRadiusProperty, value);
    }

    /// <summary>Gets or sets the size of the action icons (the renderer: 14).</summary>
    [DefaultValue(14d), Category("Appearance"), Description("Size of the action icons.")]
    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    /// <summary>Gets or sets the font weight of the button texts.</summary>
    [Category("Appearance"), Description("Font weight of the button texts.")]
    public FontWeight ButtonFontWeight
    {
        get => (FontWeight)GetValue(ButtonFontWeightProperty);
        set => SetValue(ButtonFontWeightProperty, value);
    }

    /// <summary>
    /// Gets the tones of the actions by <see cref="CardAction.Name"/> (case insensitive): a toned action is drawn
    /// tinted (the soft tone background, a tone border, the tone text and icon: DataGridViewVisualCell.Soft&lt;Tone&gt;
    /// and DataGridViewVisualCell.&lt;Tone&gt;) instead of the white button. Primary actions stay filled.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IDictionary<string, ChipTone> ActionTones => _actionTones;

    /// <summary>Identifies the <see cref="Overflow"/> dependency property.</summary>
    public static readonly DependencyProperty OverflowProperty = DependencyProperty.Register(
        nameof(Overflow), typeof(int), typeof(DataGridViewActionsColumn), new PropertyMetadata(3, OnChanged), v => v is int i && i >= 0);

    /// <summary>Identifies the <see cref="ShowOnHover"/> dependency property.</summary>
    public static readonly DependencyProperty ShowOnHoverProperty = DependencyProperty.Register(
        nameof(ShowOnHover), typeof(bool), typeof(DataGridViewActionsColumn), new PropertyMetadata(false, OnChanged));

    /// <summary>Identifies the <see cref="IconOnly"/> dependency property.</summary>
    public static readonly DependencyProperty IconOnlyProperty = DependencyProperty.Register(
        nameof(IconOnly), typeof(bool), typeof(DataGridViewActionsColumn), new PropertyMetadata(true, OnChanged));

    /// <summary>Identifies the <see cref="MoreActionsText"/> dependency property.</summary>
    public static readonly DependencyProperty MoreActionsTextProperty = DependencyProperty.Register(
        nameof(MoreActionsText), typeof(string), typeof(DataGridViewActionsColumn), new PropertyMetadata(null, OnChanged));

    /// <summary>Occurs when an action button or overflow menu item is clicked (or Enter/Space: the first enabled action).</summary>
    [Category("Action"), Description("Occurs when an action is clicked.")]
    public event EventHandler<DataGridViewVisualCellEventArgs> ActionClick;

    /// <summary>Raises <see cref="ActionClick"/>.</summary>
    protected virtual void OnActionClick(DataGridViewVisualCellEventArgs e) => ActionClick?.Invoke(this, e);

    /// <summary>Gets or sets how many actions are buttons; the others are in the "…" menu (0: all are buttons).</summary>
    [DefaultValue(3), Category("Appearance"), Description("How many actions are shown as buttons.")]
    public int Overflow
    {
        get => (int)GetValue(OverflowProperty);
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(OverflowProperty, value);
        }
    }

    /// <summary>Gets or sets whether the buttons appear only on the row under the mouse or the current row.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether the buttons appear only on hover.")]
    public bool ShowOnHover
    {
        get => (bool)GetValue(ShowOnHoverProperty);
        set => SetValue(ShowOnHoverProperty, value);
    }

    /// <summary>Gets or sets whether actions with an icon show only the icon.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Whether actions with an icon show only the icon.")]
    public bool IconOnly
    {
        get => (bool)GetValue(IconOnlyProperty);
        set => SetValue(IconOnlyProperty, value);
    }

    /// <summary>Gets the actions.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public CardActionCollection Actions { get; } = new CardActionCollection();

    /// <summary>Gets or sets the tooltip/accessible text of the overflow button.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Text of the overflow button.")]
    public string MoreActionsText
    {
        get => (string)GetValue(MoreActionsTextProperty);
        set => SetValue(MoreActionsTextProperty, value);
    }

    /// <summary>Gets the overflow menu while it is open.</summary>
    internal ContextMenu OverflowMenu => _menu is { IsOpen: true } ? _menu : null;

    private protected override Type CellType => typeof(DataGridViewActionsCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewActionsCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewActionsColumn)base.Clone();
        clone.Overflow = Overflow;
        clone.ShowOnHover = ShowOnHover;
        clone.IconOnly = IconOnly;
        foreach (CardAction item in Actions)
        {
            clone.Actions.Add(new CardAction { Name = item.Name, Text = item.Text, Icon = item.Icon, Enabled = item.Enabled, Primary = item.Primary });
        }

        clone.MoreActionsText = MoreActionsText;
        clone.ButtonHeight = ButtonHeight;
        clone.ButtonPadding = ButtonPadding;
        clone.ButtonSpacing = ButtonSpacing;
        clone.ButtonCornerRadius = ButtonCornerRadius;
        clone.IconSize = IconSize;
        clone.ButtonFontWeight = ButtonFontWeight;
        foreach (KeyValuePair<string, ChipTone> pair in ActionTones)
        {
            clone.ActionTones.Add(pair.Key, pair.Value);
        }

        return clone;
    }

    private protected override void OnCurrentCellChanged()
    {
        if (ShowOnHover)
        {
            NotifySettingChanged("CurrentCell");
        }
    }

    private const string OverflowPart = "overflow";

    // The buttons of a cell: (action, or null for the overflow button; bounds).
    private List<(CardAction Action, Rect Bounds)> Layout(GridVisualContext c)
    {
        List<(CardAction, Rect)> result = [];
        List<CardAction> visible = Overflow > 0 ? Actions.Take(Overflow).ToList() : Actions.ToList();
        bool more = visible.Count < Actions.Count;
        double x = c.Bounds.X;
        double scale = Scale(c);
        double buttonHeight = Math.Round(ButtonHeight * scale);
        double y = Math.Round(c.Bounds.Y + ((c.Bounds.Height - buttonHeight) / 2));
        foreach (CardAction action in visible)
        {
            double width = ButtonWidth(c, action, scale);
            result.Add((action, new Rect(x, y, width, buttonHeight)));
            x += width + Math.Round(ButtonSpacing * scale);
        }

        if (more)
        {
            result.Add((null, new Rect(x, y, buttonHeight, buttonHeight)));
        }

        return result;
    }

    /// <summary>
    /// The scale of the buttons in a cell: 1, or less when the cell is lower than <see cref="ButtonHeight"/> (a compact
    /// DataGrid.RowHeight): the buttons, icons, paddings and gaps shrink to fit (down to 16 px buttons).
    /// </summary>
    private double Scale(GridVisualContext c) =>
        c.Bounds.Height > 0 && c.Bounds.Height < ButtonHeight ? Math.Max(16, c.Bounds.Height) / ButtonHeight : 1;

    private double ButtonWidth(GridVisualContext c, CardAction action, double scale)
    {
        bool hasIcon = GridVisualPaint.Icon(action.Icon) is not null;
        if (IconOnly && hasIcon)
        {
            return Math.Round(ButtonHeight * scale);
        }

        double text = GridVisualPaint.Width(c.Cell, action.Text, ButtonTypeface(c), c.FontSize);
        double content = (hasIcon ? ((IconSize + (text > 0 ? IconGap : 0)) * scale) : 0) + text;
        return Math.Max(Math.Round(ButtonHeight * scale), Math.Ceiling((2 * ButtonPadding * scale) + content));
    }

    // The gap between an icon and the text (the renderer's 4, more with larger icons).
    private double IconGap => Math.Max(4, Math.Round(IconSize * 0.42));

    private Typeface ButtonTypeface(GridVisualContext c) => ModernDraw.Typeface(c.Cell, ButtonFontWeight);

    /// <summary>The tone of an action from <see cref="ActionTones"/>, or null.</summary>
    internal ChipTone? ToneOf(CardAction action) =>
        action is not null && !string.IsNullOrEmpty(action.Name) && ActionTones.TryGetValue(action.Name, out ChipTone tone) ? tone : null;

    private bool IsShown(GridVisualContext c)
    {
        if (!ShowOnHover)
        {
            return true;
        }

        return c.Cell.IsRowHot || c.Cell.IsKeyboardFocusWithin || (c.Cell.DataGridView?.CurrentItem is object current && Equals(current, c.Item));
    }

    internal override Size MeasureCell(GridVisualContext c)
    {
        double width = Layout(c).Select(b => b.Bounds.Right).DefaultIfEmpty(c.Bounds.X).Max() - c.Bounds.X;
        return new Size(Math.Max(0, width), ButtonHeight);
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        if (!IsShown(c))
        {
            return;
        }

        Color primary = GridVisualPaint.Primary(c.Cell);
        object hot = c.Cell.HotPartInternal;
        object pressed = c.Cell.PressedPart;
        foreach ((CardAction action, Rect bounds) in Layout(c))
        {
            bool enabled = c.Enabled && (action?.Enabled ?? true);
            bool isPrimary = action?.Primary == true;
            object part = (object)action ?? OverflowPart;
            bool isHot = enabled && Equals(hot, part);
            ChipTone? tone = isPrimary ? null : ToneOf(action);
            Color toneColor = tone is ChipTone t ? GridVisualPaint.Tone(c.Cell, t.ToString()) : primary;
            Color back = isPrimary ? primary : tone is ChipTone soft ? GridVisualPaint.Soft(c.Cell, soft.ToString()) : GridVisualPaint.ActionBack(c.Cell);
            Color fore = isPrimary ? Colors.White : toneColor;
            Color border = isPrimary ? back : tone.HasValue ? ModernTheme.Mix(back, toneColor, 0.22) : GridVisualPaint.Border(c.Cell);
            if (isHot)
            {
                // Hover: a darker border (and a darker primary), pressed: a little darker still.
                border = isPrimary ? ModernTheme.Mix(primary, Colors.Black, 0.15) : ModernTheme.Mix(border, toneColor, Equals(pressed, part) ? 0.6 : 0.4);
                if (isPrimary)
                {
                    back = border;
                }
                else if (Equals(pressed, part))
                {
                    back = ModernTheme.Mix(back, toneColor, 0.08);
                }
            }

            if (!enabled)
            {
                back = ModernTheme.WithOpacity(back, 0.45);
                fore = ModernTheme.WithOpacity(fore, 0.45);
                border = ModernTheme.WithOpacity(border, 0.45);
            }

            ModernDraw.RoundedRect(dc, ModernTheme.Brush(back), ModernDraw.Pen(ModernTheme.Brush(border), 1), bounds, ButtonCornerRadius * Math.Min(1, bounds.Height / Math.Max(1, ButtonHeight)));
            if (action is null)
            {
                GridVisualPaint.Text(dc, c.Cell, "…", c.Typeface, c.FontSize, fore, bounds, center: true);
                continue;
            }

            object icon = GridVisualPaint.Icon(action.Icon);
            bool showText = !IconOnly || icon is null;
            Typeface typeface = ButtonTypeface(c);
            double scale = bounds.Height / Math.Max(1, ButtonHeight);
            double iconSize = Math.Round(IconSize * Math.Min(1, scale)), gap = Math.Round(IconGap * Math.Min(1, scale));
            double textWidth = showText ? GridVisualPaint.Width(c.Cell, action.Text, typeface, c.FontSize) : 0;
            double content = (icon is not null ? iconSize : 0) + (textWidth > 0 ? (icon is not null ? gap : 0) + textWidth : 0);
            double x = Math.Round(bounds.X + ((bounds.Width - content) / 2));
            if (icon is not null)
            {
                GridVisualPaint.DrawIcon(dc, icon, new Rect(x, Math.Round(bounds.Y + ((bounds.Height - iconSize) / 2)), iconSize, iconSize), fore, c.Cell);
                x += iconSize + gap;
            }

            if (showText)
            {
                GridVisualPaint.Text(dc, c.Cell, action.Text, typeface, c.FontSize, fore, new Rect(x, bounds.Y, Math.Max(0, bounds.Right - x), bounds.Height));
            }
        }
    }

    internal override object HitTestCell(GridVisualContext c, Point point)
    {
        if (!IsShown(c))
        {
            return null;
        }

        foreach ((CardAction action, Rect bounds) in Layout(c))
        {
            if (bounds.Contains(point))
            {
                return action is null ? OverflowPart : action.Enabled ? action : null;
            }
        }

        return null;
    }

    internal override object PartToolTip(GridVisualContext c, object part) => part switch
    {
        CardAction action => string.IsNullOrEmpty(action.Text) ? null : action.Text,
        OverflowPart => ControlText.Get("DataGridViewActionsColumn.MoreActionsText", MoreActionsText),
        _ => null,
    };

    internal override bool ActivatePart(DataGridViewVisualCell cell, object part)
    {
        if (part is OverflowPart)
        {
            if (Overflow > 0 && Actions.Count > Overflow)
            {
                ShowOverflow(cell);
                return true;
            }

            return false;
        }

        CardAction command = part is "default" ? Actions.FirstOrDefault(a => a.Enabled) : part as CardAction;
        if (command is not null && command.Enabled && Actions.Contains(command))
        {
            var e = new DataGridViewVisualCellEventArgs(cell, command);
            OnActionClick(e);
            ExecuteCommand(e);
            return true;
        }

        return false;
    }

    private void ShowOverflow(DataGridViewVisualCell cell)
    {
        if (_menu is not null)
        {
            _menu.IsOpen = false;
        }

        GridVisualContext c = cell.Context();
        Rect anchor = Layout(c).LastOrDefault().Bounds;
        object item = cell.DataContext, value = cell.Value;
        var menu = new ContextMenu
        {
            PlacementTarget = cell,
            Placement = PlacementMode.Bottom,
            PlacementRectangle = anchor,
        };

        foreach (CardAction action in Actions.Skip(Overflow))
        {
            var entry = new MenuItem { Header = action.Text, IsEnabled = action.Enabled, Tag = action };
            if (GridVisualPaint.IconImage(GridVisualPaint.Icon(action.Icon), c.ForeColor) is { } image)
            {
                entry.Icon = new Image { Source = image, Width = 16, Height = 16 };
            }

            entry.Click += (s, e) =>
            {
                // The cell may have been recycled for another row since the menu opened: the event reports the row the
                // menu was opened for.
                if (cell.OwningColumn == this && Actions.Contains(action) && action.Enabled && cell.IsEnabled)
                {
                    var args = new DataGridViewVisualCellEventArgs(cell, action, item, value);
                    OnActionClick(args);
                    ExecuteCommand(args);
                }
            };
            menu.Items.Add(entry);
        }

        if (menu.Items.Count == 0)
        {
            return;
        }

        ModernTheme.SetIsDark(menu, ModernTheme.UsesDark(cell));
        _menu = menu;
        menu.Closed += (s, e) =>
        {
            if (_menu == menu)
            {
                _menu = null;
            }

            // WPF NT: a menu closed with IsOpen = false keeps the mouse capture (the popup's input provider ignores the
            // release), and the window gets no more mouse input. Move the capture to the cell and release it there.
            ReleaseStaleCapture(menu, cell);
            menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ReleaseStaleCapture(menu, cell)));
        };
        menu.IsOpen = true;
    }

    private static void ReleaseStaleCapture(ContextMenu menu, UIElement fallback)
    {
        if (menu.IsOpen || Mouse.Captured is not DependencyObject captured || (captured != menu && !menu.IsAncestorOf(captured)))
        {
            return;
        }

        Mouse.Capture(null);
        if (Mouse.Captured == captured && fallback.IsVisible && fallback.IsEnabled && fallback.CaptureMouse())
        {
            fallback.ReleaseMouseCapture();
        }
    }
}

/// <summary>The cell of a <see cref="DataGridViewActionsColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewActionsCell : DataGridViewVisualCell
{
}
