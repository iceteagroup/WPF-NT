// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays a compact row of exclusive or multiple choices.
/// </summary>
/// <remarks>
/// Selection follows segment identity across collection edits. Removing a selected segment clears that selection.
/// Disabled items retain selection and can be selected programmatically. No option is selected automatically.
/// AllowDeselect constrains user activation only; code may always clear selection. Like the widget, the control
/// hosts a row of focusable option elements, inset by 4 pixels so focus decorations stay inside its bounds; arrows,
/// Home and End move the focus between enabled options (wrapping), Enter and Space activate.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var choices = new SegmentedButton { Appearance = SegmentAppearance.Outlined };
/// choices.Items.Add(new Segment { Text = "1H", Value = 1 });
/// choices.Items.Add(new Segment { Text = "24H", Value = 24 });
/// choices.SelectedIndex = 1;
/// choices.SelectionChanged += (s, e) => MessageBox.Show(choices.SelectedItem?.Text);
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Items)), DefaultEvent(nameof(SelectionChanged))]
[Description("Compact single or multiple selection.")]
[System.Windows.Markup.ContentProperty(nameof(Items))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class SegmentedButton : VisualControl
{
    private const double Inset = 4;

    /// <summary>Identifies the <see cref="SelectedIndex"/> property.</summary>
    public static readonly DependencyProperty SelectedIndexProperty = VisualProps.Register<SegmentedButton, int>(nameof(SelectedIndex), -1, VisualProps.None,
        (s, _, v) => s.OnSelectedIndexPropertyChanged(v), v => v >= -1, bindsTwoWay: true);

    /// <summary>Identifies the <see cref="SelectionMode"/> property.</summary>
    public static readonly DependencyProperty SelectionModeProperty = VisualProps.Register<SegmentedButton, SegmentSelectionMode>(nameof(SelectionMode), SegmentSelectionMode.One, VisualProps.Render,
        (s, _, v) =>
        {
            s.ViewChanged();
            if (v == SegmentSelectionMode.One && s.selected.Count > 1)
            {
                s.ReplaceSelection([s.SelectedItem]);
            }
        });

    /// <summary>Identifies the <see cref="AllowDeselect"/> property.</summary>
    public static readonly DependencyProperty AllowDeselectProperty = VisualProps.Register<SegmentedButton, bool>(nameof(AllowDeselect), false);

    /// <summary>Identifies the <see cref="Appearance"/> property.</summary>
    public static readonly DependencyProperty AppearanceProperty = VisualProps.Register<SegmentedButton, SegmentAppearance>(nameof(Appearance), SegmentAppearance.Raised, VisualProps.Measure, (s, _, _) => s.ViewChanged());

    /// <summary>Identifies the <see cref="SegmentSize"/> property.</summary>
    public static readonly DependencyProperty SegmentSizeProperty = VisualProps.Register<SegmentedButton, SegmentSize>(nameof(SegmentSize), SegmentSize.Medium, VisualProps.Measure, (s, _, _) => s.ViewChanged());

    /// <summary>Identifies the <see cref="Stretch"/> property.</summary>
    public static readonly DependencyProperty StretchProperty = VisualProps.Register<SegmentedButton, bool>(nameof(Stretch), false, VisualProps.Measure, (s, _, _) => s.ViewChanged());

    private readonly HashSet<Segment> selected = [];
    private readonly Dictionary<Segment, FrameworkElement> _options = new(ReferenceEqualityComparer.Instance);
    private readonly List<FrameworkElement> _children = [];
    private int revision, notifiedIndex = -1, selectionVersion, _lastRemovedIndex = -1;
    private bool _syncing, _settingIndex;

    static SegmentedButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SegmentedButton), new FrameworkPropertyMetadata(typeof(SegmentedButton)));
        FocusableProperty.OverrideMetadata(typeof(SegmentedButton), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.DirectionalNavigationProperty.OverrideMetadata(typeof(SegmentedButton), new FrameworkPropertyMetadata(KeyboardNavigationMode.None));
    }

    /// <summary>Creates an empty selector with medium raised options.</summary>
    public SegmentedButton()
    {
        Items = new SegmentCollection();
        Items.Changed += OnItemsChanged;
    }

    #region Events

    /// <summary>Occurs when the first selected collection index changes.</summary>
    [Category("Property Changed"), Description("Occurs when the first selected index changes.")]
    public event EventHandler SelectedIndexChanged;

    /// <summary>Occurs when selected segment identities change.</summary>
    [Category("Property Changed"), Description("Occurs when selected item identities change.")]
    public event EventHandler SelectionChanged;

    /// <summary>Occurs after user activation and its selection notifications, if the activated item still exists and is enabled.</summary>
    [Category("Action"), Description("Occurs after an enabled option is activated.")]
    public event EventHandler<SegmentEventArgs> ItemClick;

    /// <summary>Raises SelectedIndexChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnSelectedIndexChanged(EventArgs e) => SelectedIndexChanged?.Invoke(this, e);

    /// <summary>Raises SelectionChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnSelectionChanged(EventArgs e) => SelectionChanged?.Invoke(this, e);

    /// <summary>Raises ItemClick (and executes Command with the segment's Value when no CommandParameter is set).</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnItemClick(SegmentEventArgs e)
    {
        ItemClick?.Invoke(this, e);
        ICommand command = Command;
        object parameter = CommandParameter ?? e.Item.Value;
        if (command is not null && command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }

    #endregion

    #region Properties

    /// <summary>Gets the owned, ordered options. Property edits automatically update the control.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Ordered selectable options.")]
    public SegmentCollection Items { get; }

    /// <summary>Gets the first selected index or sets the sole selected option; -1 clears all selection.</summary>
    /// <remarks>The setter replaces selection even in Multiple mode. Use SetSelected to add or remove individual selections.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The index is less than -1 or not less than the item count.</exception>
    [DefaultValue(-1), Bindable(true), Category("Data"), Description("First selected index; assigning replaces all selections. -1 clears selection.")]
    public int SelectedIndex
    {
        get => Items.Select((item, index) => (item, index)).Where(x => selected.Contains(x.item)).Select(x => x.index).DefaultIfEmpty(-1).First();
        set
        {
            if (value < -1 || value >= Items.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            ReplaceSelection(value < 0 ? Array.Empty<Segment>() : [Items[value]]);
        }
    }

    /// <summary>Gets the first selected item or sets the sole selected option; null clears selection.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Segment SelectedItem
    {
        get => SelectedIndex < 0 ? null : Items[SelectedIndex];
        set
        {
            if (value is not null && !Items.Contains(value))
            {
                throw new ArgumentException("The segment is not in Items.", nameof(value));
            }

            SelectedIndex = value is null ? -1 : Items.IndexOf(value);
        }
    }

    /// <summary>Gets a snapshot of selected indexes in collection order.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int[] SelectedIndices => Items.Select((item, index) => (item, index)).Where(x => selected.Contains(x.item)).Select(x => x.index).ToArray();

    /// <summary>Gets a snapshot of selected items in collection order.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Segment[] SelectedItems => Items.Where(selected.Contains).ToArray();

    /// <summary>Gets or sets single or multiple selection. Switching to One retains only the first selected item.</summary>
    [DefaultValue(SegmentSelectionMode.One), Category("Behavior"), Description("One or Multiple selection; One retains only the first selection.")]
    public SegmentSelectionMode SelectionMode { get => (SegmentSelectionMode)GetValue(SelectionModeProperty); set => SetValue(SelectionModeProperty, value); }

    /// <summary>Gets or sets whether user activation may remove the final selection.</summary>
    [DefaultValue(false), Category("Behavior"), Description("Whether user activation may remove the final selection.")]
    public bool AllowDeselect { get => (bool)GetValue(AllowDeselectProperty); set => SetValue(AllowDeselectProperty, value); }

    /// <summary>Gets or sets the Raised, Outlined, or Pill presentation.</summary>
    [DefaultValue(SegmentAppearance.Raised), Category("Appearance"), Description("Raised, Outlined, or Pill presentation.")]
    public SegmentAppearance Appearance { get => (SegmentAppearance)GetValue(AppearanceProperty); set => SetValue(AppearanceProperty, value); }

    /// <summary>Gets or sets option padding and minimum height, independent of the control size.</summary>
    [DefaultValue(SegmentSize.Medium), Category("Appearance"), Description("Option padding and minimum height, independent of Control.Size.")]
    public SegmentSize SegmentSize { get => (SegmentSize)GetValue(SegmentSizeProperty); set => SetValue(SegmentSizeProperty, value); }

    /// <summary>Gets or sets whether options fill the available width.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether options fill the available width.")]
    public bool Stretch { get => (bool)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

    #endregion

    #region Methods

    /// <summary>Adds or removes one selected option (in One mode, selecting replaces the selection).</summary>
    /// <param name="index">The option index.</param>
    /// <param name="value">Whether the option is selected.</param>
    public void SetSelected(int index, bool value)
    {
        if (index < 0 || index >= Items.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var next = new HashSet<Segment>(selected);
        if (value)
        {
            if (SelectionMode == SegmentSelectionMode.One)
            {
                next.Clear();
            }

            next.Add(Items[index]);
        }
        else
        {
            next.Remove(Items[index]);
        }

        ReplaceSelection(next);
    }

    /// <summary>Re-renders the options after a change of the presentation.</summary>
    protected void ViewChanged()
    {
        unchecked
        {
            revision++;
        }

        SyncOptions();
        InvalidateMeasure();
        InvalidateVisual();
    }

    #endregion

    #region Selection

    private void OnSelectedIndexPropertyChanged(int value)
    {
        if (_settingIndex)
        {
            return;
        }

        // A binding or style set the index: apply it as the sole selection (out-of-range values clear it).
        ReplaceSelection(value >= 0 && value < Items.Count ? [Items[value]] : Array.Empty<Segment>());
    }

    private void OnItemsChanged(object sender, EventArgs e)
    {
        bool changed = selected.RemoveWhere(item => !Items.Contains(item)) != 0;
        ViewChanged();
        NotifySelection(changed);
    }

    internal void ProcessItemClick(Segment item)
    {
        if (item is null || !IsEnabled || !item.Enabled || !Items.Contains(item))
        {
            return;
        }

        int expectedRevision = revision;
        bool wasSelected = selected.Contains(item);
        bool change = !wasSelected || AllowDeselect || (SelectionMode == SegmentSelectionMode.Multiple && selected.Count > 1);
        if (change)
        {
            // Selection updates advance one revision; any further revision means a callback changed the snapshot.
            expectedRevision++;
            SetSelected(Items.IndexOf(item), !wasSelected);
        }

        if (revision == expectedRevision && IsEnabled && item.Enabled && Items.Contains(item))
        {
            OnItemClick(new SegmentEventArgs(item, Items.IndexOf(item)));
        }
    }

    internal bool IsSelected(Segment item) => selected.Contains(item);

    private void ReplaceSelection(IEnumerable<Segment> items)
    {
        var next = new HashSet<Segment>(items.Where(i => i is not null));
        if (selected.SetEquals(next))
        {
            return;
        }

        selected.Clear();
        selected.UnionWith(next);
        ViewChanged();
        NotifySelection(true);
    }

    private void NotifySelection(bool changed)
    {
        if (changed)
        {
            selectionVersion++;
        }

        int version = selectionVersion, index = SelectedIndex;
        bool indexChanged = notifiedIndex != index;
        notifiedIndex = index;
        if (indexChanged)
        {
            _settingIndex = true;
            try
            {
                SetCurrentValue(SelectedIndexProperty, index);
            }
            finally
            {
                _settingIndex = false;
            }

            OnSelectedIndexChanged(EventArgs.Empty);
        }

        if (changed && selectionVersion == version)
        {
            OnSelectionChanged(EventArgs.Empty);
        }
    }

    #endregion

    #region Options

    internal Color TextColor => ModernTheme.Get(this, "SegmentedButton.Text", "#13213B", "#E2E8F0");

    internal Color PrimaryColor => ModernTheme.Get(this, "SegmentedButton.Primary", "#4F46E5", "#7C75FF");

    /// <summary>The option element of a segment (a SegmentOption, or a ChipLabel in ChipGroup).</summary>
    internal FrameworkElement GetOptionControl(Segment segment) => _options.TryGetValue(segment, out FrameworkElement control) ? control : null;

    /// <summary>Creates the element that presents a segment.</summary>
    private protected virtual FrameworkElement CreateOption(Segment segment) => new SegmentOption(this, segment);

    /// <summary>Applies the current state of a segment to its element.</summary>
    private protected virtual void UpdateOption(FrameworkElement control, Segment segment, int index)
    {
        var option = (SegmentOption)control;
        option.IsEnabled = segment.Enabled;
        option.InvalidateVisual();
        option.InvalidateMeasure();
    }

    private protected Segment SegmentOf(object control)
    {
        foreach (KeyValuePair<Segment, FrameworkElement> pair in _options)
        {
            if (ReferenceEquals(pair.Value, control))
            {
                return pair.Key;
            }
        }

        return null;
    }

    private void SyncOptions()
    {
        if (Items is null || _syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            FrameworkElement focused = _options.Values.FirstOrDefault(c => c.IsKeyboardFocusWithin);
            int focusedIndex = focused is null ? -1 : Items.IndexOf(SegmentOf(focused));
            bool restoreFocus = false;
            foreach (Segment stale in _options.Keys.Where(s => !Items.Contains(s)).ToArray())
            {
                FrameworkElement removed = _options[stale];
                _options.Remove(stale);
                restoreFocus |= removed.IsKeyboardFocusWithin;
                _children.Remove(removed);
                RemoveVisualChild(removed);
                RemoveLogicalChild(removed);
            }

            for (int i = 0; i < Items.Count; i++)
            {
                Segment segment = Items[i];
                if (!_options.TryGetValue(segment, out FrameworkElement control))
                {
                    control = CreateOption(segment);
                    _options[segment] = control;
                    _children.Add(control);
                    AddVisualChild(control);
                    AddLogicalChild(control);
                }

                UpdateOption(control, segment, i);
                control.ToolTip = segment.ToolTipText.Length > 0 ? segment.ToolTipText : null;
            }

            // Keep the visual (and tab) order of the items.
            _children.Sort((a, b) => Items.IndexOf(SegmentOf(a)).CompareTo(Items.IndexOf(SegmentOf(b))));

            if (restoreFocus)
            {
                FocusAfterRemoval(_lastRemovedIndex >= 0 ? _lastRemovedIndex : focusedIndex);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Remembers the position of a chip being closed so that the focus can move to its neighbor.</summary>
    private protected void SetRemovedIndex(int index) => _lastRemovedIndex = index;

    private void FocusAfterRemoval(int index)
    {
        _lastRemovedIndex = -1;
        if (index < 0)
        {
            return;
        }

        IEnumerable<Segment> candidates = Items.Skip(Math.Max(0, index)).Concat(Items.Take(Math.Max(0, index)).Reverse());
        Segment target = candidates.FirstOrDefault(s => s.Enabled);
        if (target is not null && _options.TryGetValue(target, out FrameworkElement control))
        {
            Dispatcher.BeginInvoke(() => control.Focus());
        }
    }

    /// <summary>The option padding and minimum height of the current SegmentSize.</summary>
    internal (Thickness Padding, double MinHeight) OptionMetrics => SegmentSize switch
    {
        SegmentSize.Small => (new Thickness(10, 2, 10, 2), 26),
        SegmentSize.Large => (new Thickness(16, 8, 16, 8), 40),
        _ => (new Thickness(12, 4, 12, 4), 32),
    };

    internal Size MeasureOption(Segment segment)
    {
        (Thickness padding, double minHeight) = OptionMetrics;
        Size text = VisualPaint.Measure(this, segment.Text, ControlFont);
        bool icon = VisualPaint.HasIcon(segment.Icon);
        double width = Math.Ceiling(text.Width) + (icon ? 16 + (text.Width > 0 ? 6 : 0) : 0);
        double height = Math.Max(Math.Ceiling(text.Height), icon ? 16 : 0);
        return new Size(width + padding.Left + padding.Right + 2, Math.Max(minHeight, height + padding.Top + padding.Bottom + 2));
    }

    private double RowPadding => Appearance switch { SegmentAppearance.Outlined => 0, SegmentAppearance.Pill => 3, _ => 2 };

    /// <summary>The bounds of the option row (the track) in local coordinates.</summary>
    internal Rect RowBounds { get; private set; } = Rect.Empty;

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    protected internal override Collections.IEnumerator LogicalChildren => _children.ToList().GetEnumerator();

    /// <summary>Positions the options in a surface of the given width (a row, or the wrapping flow of ChipGroup); returns the used size.</summary>
    private protected virtual Size LayoutOptions(double width, bool arrange)
    {
        double pad = RowPadding, spacing = Appearance == SegmentAppearance.Outlined ? 0 : 2;
        List<(FrameworkElement Control, Size Size)> entries = [.. Items.Where(_options.ContainsKey).Select(s => (_options[s], MeasureOption(s)))];
        if (entries.Count == 0)
        {
            RowBounds = Rect.Empty;
            return new Size(Inset * 2, Inset * 2);
        }

        double height = entries.Max(e => e.Size.Height);
        double natural = entries.Sum(e => e.Size.Width) + (spacing * (entries.Count - 1));
        double[] widths = [.. entries.Select(e => e.Size.Width)];
        if (Stretch && !double.IsInfinity(width))
        {
            // Equal flex shares of the full width.
            double available = Math.Max(0, width - (Inset * 2) - (pad * 2));
            double share = Math.Max(0, available - (spacing * (entries.Count - 1)));
            for (int i = 0; i < widths.Length; i++)
            {
                widths[i] = share / entries.Count;
            }

            natural = available;
        }

        double rowWidth = natural + (pad * 2);
        RowBounds = new Rect(Inset, Inset, rowWidth, height + (pad * 2));
        double x = Inset + pad;
        for (int i = 0; i < entries.Count; i++)
        {
            if (arrange)
            {
                entries[i].Control.Arrange(new Rect(x, Inset + pad, widths[i], height));
            }

            x += widths[i] + spacing;
        }

        return new Size(rowWidth + (Inset * 2), height + (pad * 2) + (Inset * 2));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        foreach (FrameworkElement child in _children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        Size used = LayoutOptions(constraint.Width, arrange: false);
        return new Size(double.IsInfinity(constraint.Width) ? used.Width : Math.Min(constraint.Width, Stretch ? constraint.Width : used.Width), used.Height);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        LayoutOptions(arrangeBounds.Width, arrange: true);
        InvalidateVisual();
        return arrangeBounds;
    }

    /// <summary>Paints the track behind the options.</summary>
    protected override void Paint(DrawingContext dc)
    {
        if (RowBounds.IsEmpty)
        {
            return;
        }

        Color track = Appearance switch
        {
            SegmentAppearance.Pill => ModernTheme.Get(this, "SegmentedButton.Pill", "#1C2030", "#0E1016"),
            SegmentAppearance.Outlined => Colors.Transparent,
            _ => ModernTheme.Get(this, "SegmentedButton.Track", "#E9ECF3", "#2A2F3A"),
        };

        VisualPaint.FillRound(dc, track, RowBounds, Appearance == SegmentAppearance.Pill ? 24 : 8);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || !IsEnabled || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End))
        {
            return;
        }

        Segment current = SegmentOf(e.OriginalSource) ?? SegmentOf(_options.Values.FirstOrDefault(o => o.IsKeyboardFocusWithin));
        int next = NavigationIndex(current is null ? -1 : Items.IndexOf(current), e.Key, FlowDirection == FlowDirection.RightToLeft);
        if (next >= 0 && _options.TryGetValue(Items[next], out FrameworkElement target))
        {
            target.Focus();
        }

        e.Handled = true;
    }

    /// <summary>The next enabled option for a navigation key, wrapping around disabled options (-1 when none).</summary>
    internal int NavigationIndex(int current, Key key, bool rtl)
    {
        List<int> enabled = [];
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Enabled)
            {
                enabled.Add(i);
            }
        }

        if (enabled.Count == 0)
        {
            return -1;
        }

        if (key == Key.Home)
        {
            return enabled[0];
        }

        if (key == Key.End)
        {
            return enabled[^1];
        }

        int direction = key is Key.Right or Key.Down ? 1 : -1;
        if (rtl && key is Key.Left or Key.Right)
        {
            direction = -direction;
        }

        int position = enabled.IndexOf(current);
        return position < 0 ? enabled[0] : enabled[(position + direction + enabled.Count) % enabled.Count];
    }

    #endregion
}

/// <summary>One option button of a <see cref="SegmentedButton"/>, painted with the segmentedbutton/option appearance.</summary>
internal sealed partial class SegmentOption : VisualControl
{
    private readonly SegmentedButton _owner;

    static SegmentOption()
    {
        FocusableProperty.OverrideMetadata(typeof(SegmentOption), new FrameworkPropertyMetadata(true));
        CursorProperty.OverrideMetadata(typeof(SegmentOption), new FrameworkPropertyMetadata(Cursors.Hand));
    }

    internal SegmentOption(SegmentedButton owner, Segment segment)
    {
        _owner = owner;
        Segment = segment;
    }

    internal Segment Segment { get; }

    internal bool IsHot => IsMouseOver;

    protected override Size MeasureOverride(Size constraint) => _owner.MeasureOption(Segment);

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

    protected override void Paint(DrawingContext dc)
    {
        SegmentAppearance appearance = _owner.Appearance;
        bool selected = _owner.IsSelected(Segment);
        int index = _owner.Items.IndexOf(Segment), count = _owner.Items.Count;

        Color text = _owner.TextColor;
        Color back = Colors.Transparent;
        Color border = Colors.Transparent;
        double radius = 6;
        bool shadow = false;
        switch (appearance)
        {
            case SegmentAppearance.Outlined:
                border = ModernTheme.Get(this, "SegmentedButton.Border", "#C7CFDF", "#4A5263");
                radius = 0;
                if (selected)
                {
                    back = _owner.PrimaryColor;
                    text = ModernTheme.Get(this, "SegmentedButton.PrimaryText", "#FFFFFF", "#FFFFFF");
                    border = _owner.PrimaryColor;
                }

                break;
            case SegmentAppearance.Pill:
                text = ModernTheme.Get(this, "SegmentedButton.PillText", "#CCD3E5", "#AEB6C8");
                radius = 20;
                if (selected)
                {
                    back = ModernTheme.Get(this, "SegmentedButton.PillSelected", "#FFFFFF", "#E8ECF4");
                    text = ModernTheme.Get(this, "SegmentedButton.PillSelectedText", "#13213B", "#13213B");
                }

                break;
            default:
                if (selected)
                {
                    back = ModernTheme.Get(this, "SegmentedButton.Selected", "#FFFFFF", "#454C5C");
                    shadow = true;
                }

                break;
        }

        bool hot = IsMouseOver && IsEnabled;
        if (IsEnabled && (hot || ShowFocus))
        {
            border = _owner.PrimaryColor;
        }

        Rect r = new(0, 0, ActualWidth, ActualHeight);
        double tl = radius, tr = radius, br = radius, bl = radius;
        bool leftEdge = false;
        if (appearance == SegmentAppearance.Outlined)
        {
            if (index == 0)
            {
                tl = bl = 6;
                leftEdge = true;
            }

            if (index == count - 1)
            {
                tr = br = 6;
            }
        }

        if (shadow)
        {
            // shadowLength 1, blur 3: a soft drop below the selected option.
            Color shadowColor = ModernTheme.Get(this, "SegmentedButton.Shadow", "#D6DBE8", "#1A1D24");
            VisualPaint.FillRound(dc, VisualPaint.Alpha(shadowColor, 0.9), new Rect(r.X, r.Y + 1, r.Width, r.Height), tl, tr, br, bl);
            r.Height = Math.Max(0, r.Height - 1);
        }

        if (back.A > 0)
        {
            VisualPaint.FillRound(dc, back, r, tl, tr, br, bl);
        }
        else if (IsPressed)
        {
            VisualPaint.FillRound(dc, VisualPaint.Alpha(text, 0.08), r, tl, tr, br, bl);
        }

        if (border.A > 0 && r.Width > 1 && r.Height > 1)
        {
            Rect inner = new(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1);
            if (appearance == SegmentAppearance.Outlined && !leftEdge && !(hot || ShowFocus || selected))
            {
                // outlined-middle: no left border (the neighbor's right border separates them).
                inner = new Rect(r.X - 0.5, r.Y + 0.5, r.Width, r.Height - 1);
            }

            dc.DrawGeometry(null, VisualPaint.Pen(border, 1), VisualPaint.RoundRect(inner, Math.Max(0, tl - 0.5), Math.Max(0, tr - 0.5), Math.Max(0, br - 0.5), Math.Max(0, bl - 0.5)));
        }

        (Thickness padding, _) = _owner.OptionMetrics;
        Rect content = new(padding.Left + 1, 0, Math.Max(0, ActualWidth - padding.Left - padding.Right - 2), ActualHeight);
        VisualFont font = new(ModernDraw.Typeface(_owner), _owner.FontSize);
        bool icon = VisualPaint.HasIcon(Segment.Icon);
        Size textSize = VisualPaint.Measure(this, Segment.Text, font);
        double total = Math.Ceiling(textSize.Width) + (icon ? 16 + (textSize.Width > 0 ? 6 : 0) : 0);
        double x = content.Left + Math.Max(0, Math.Round((content.Width - total) / 2));
        if (icon)
        {
            VisualPaint.DrawIcon(dc, Segment.Icon, new Rect(x, (ActualHeight - 16) / 2, 16, 16), text, visual: this);
            x += 22;
        }

        VisualPaint.Text(dc, this, Segment.Text, font, new Rect(x, 0, Math.Max(0, Math.Min(Math.Ceiling(textSize.Width) + 2, content.Right - x)), ActualHeight), text);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsEnabled)
        {
            e.Handled = true;
            BeginPress();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (EndPress(e))
        {
            e.Handled = true;
            _owner.ProcessItemClick(Segment);
            OnClick(EventArgs.Empty);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            _owner.ProcessItemClick(Segment);
        }
    }
}
