// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays wrapping selectable chips with optional counts and close actions.
/// </summary>
/// <remarks>
/// The SegmentedButton options become <see cref="ChipLabel"/> chips in a wrapping flow (6 pixel gaps). Appearance maps
/// to the chip variant (Raised = soft, Outlined = outline, Pill = filled), selected chips use the primary tone, and
/// the chip close button removes the item and raises ChipClosed.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var filters = new ChipGroup { SelectionMode = SegmentSelectionMode.Multiple, ShowCounts = true, Closable = true };
/// filters.Items.Add(new Segment { Text = "Open", Count = 8 });
/// filters.ChipClosed += (s, e) => RemoveFilter(e.Item);
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Items)), DefaultEvent(nameof(SelectionChanged))]
[Description("Wrapping selectable chips with optional counts and close actions.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ChipGroup : SegmentedButton
{
    private const double FlowGap = 6;

    /// <summary>Identifies the <see cref="ShowCounts"/> property.</summary>
    public static readonly DependencyProperty ShowCountsProperty = VisualProps.Register<ChipGroup, bool>(nameof(ShowCounts), false, VisualProps.Measure, (g, _, _) => g.ViewChanged());

    /// <summary>Identifies the <see cref="Closable"/> property.</summary>
    public static readonly DependencyProperty ClosableProperty = VisualProps.Register<ChipGroup, bool>(nameof(Closable), false, VisualProps.Measure, (g, _, _) => g.ViewChanged());

    /// <summary>Identifies the <see cref="CloseText"/> property.</summary>
    public static readonly DependencyProperty CloseTextProperty = VisualProps.Register<ChipGroup, string>(nameof(CloseText), null, VisualProps.None, (g, _, _) => g.ViewChanged());

    static ChipGroup()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ChipGroup), new FrameworkPropertyMetadata(typeof(ChipGroup)));
    }

    #region Events

    /// <summary>Occurs after a user closes and removes a chip.</summary>
    [Category("Action"), Description("Occurs after a user closes and removes a chip.")]
    public event EventHandler<SegmentEventArgs> ChipClosed;

    /// <summary>Raises ChipClosed.</summary>
    /// <param name="e">Event data with the removed item and its former index.</param>
    protected virtual void OnChipClosed(SegmentEventArgs e) => ChipClosed?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets whether non-null Segment.Count values are displayed.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether non-null Segment.Count values are displayed.")]
    public bool ShowCounts { get => (bool)GetValue(ShowCountsProperty); set => SetValue(ShowCountsProperty, value); }

    /// <summary>Gets or sets whether enabled chips expose a separate close action.</summary>
    [DefaultValue(false), Category("Behavior"), Description("Whether enabled chips expose a separate close action.")]
    public bool Closable { get => (bool)GetValue(ClosableProperty); set => SetValue(ClosableProperty, value); }

    /// <summary>Gets or sets the localized override for the "Close {0}" text (null: built-in text; empty: no text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Close {0}”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string CloseText { get => (string)GetValue(CloseTextProperty); set => SetValue(CloseTextProperty, value); }

    #endregion

    #region Implementation

    private protected override FrameworkElement CreateOption(Segment segment)
    {
        var chip = new ChipLabel { Selectable = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        chip.Click += OnChipClick;
        chip.CloseClick += OnChipCloseClick;
        return chip;
    }

    private protected override void UpdateOption(FrameworkElement control, Segment segment, int index)
    {
        var chip = (ChipLabel)control;
        string label = segment.Text;
        if (ShowCounts && segment.Count is int count)
        {
            label += " (" + count.ToString(CultureInfo.CurrentCulture) + ")";
        }

        bool selected = IsSelected(segment);
        chip.CloseText = CloseText ?? ControlText.Get("ChipGroupDefaultCloseText", null);
        chip.Text = label;
        chip.Icon = segment.Icon;
        chip.Selected = selected;
        chip.Variant = Appearance switch { SegmentAppearance.Outlined => ChipVariant.Outline, SegmentAppearance.Pill => ChipVariant.Filled, _ => ChipVariant.Soft };
        chip.Tone = selected ? ChipTone.Primary : ChipTone.Neutral;
        chip.ChipSize = SegmentSize switch { SegmentSize.Small => ChipSize.Small, SegmentSize.Large => ChipSize.Large, _ => ChipSize.Medium };
        chip.Closable = Closable;
        chip.IsEnabled = segment.Enabled;
    }

    private protected override Size LayoutOptions(double width, bool arrange)
    {
        double left = 4, right = double.IsInfinity(width) ? double.PositiveInfinity : width - 4;
        double x = left, y = 4, lineHeight = 0, used = 0;
        foreach (Segment segment in Items)
        {
            if (GetOptionControl(segment) is not ChipLabel chip)
            {
                continue;
            }

            Size size = chip.DesiredSize;
            if (Stretch && !double.IsInfinity(right))
            {
                // Each chip on its own row, filling the width.
                if (arrange)
                {
                    chip.Arrange(new Rect(left, y, Math.Max(0, right - left), size.Height));
                }

                used = Math.Max(used, right);
                y += size.Height + FlowGap;
                continue;
            }

            double w = Math.Min(size.Width, Math.Max(0, right - left));
            if (x + w > right && lineHeight > 0)
            {
                x = left;
                y += lineHeight + FlowGap;
                lineHeight = 0;
            }

            if (arrange)
            {
                chip.Arrange(new Rect(x, y, w, size.Height));
            }

            used = Math.Max(used, x + w);
            x += w + FlowGap;
            lineHeight = Math.Max(lineHeight, size.Height);
        }

        double bottom = lineHeight > 0 ? y + lineHeight : Math.Max(4, y - FlowGap);
        return new Size(used + 4, bottom + 4);
    }

    // The chipgroup/row appearance has no track.
    protected override void Paint(DrawingContext dc)
    {
    }

    private void OnChipClick(object sender, EventArgs e)
    {
        if (SegmentOf(sender) is { } segment)
        {
            ProcessItemClick(segment);
        }
    }

    private void OnChipCloseClick(object sender, EventArgs e)
    {
        if (SegmentOf(sender) is { } segment)
        {
            ProcessChipClose(segment);
        }
    }

    /// <summary>Removes a closed chip (if enabled and Closable) and raises ChipClosed with its former index.</summary>
    internal void ProcessChipClose(Segment item)
    {
        if (!Closable || !IsEnabled || !item.Enabled || !Items.Contains(item))
        {
            return;
        }

        int index = Items.IndexOf(item);
        SetRemovedIndex(index);
        Items.RemoveAt(index);

        // A selection callback can reinsert the item; do not report that it remains removed in that case.
        if (!Items.Contains(item))
        {
            OnChipClosed(new SegmentEventArgs(item, index));
        }
    }

    #endregion
}
