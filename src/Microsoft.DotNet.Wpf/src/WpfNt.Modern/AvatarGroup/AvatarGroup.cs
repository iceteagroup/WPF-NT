// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays overlapping avatars followed by an interactive hidden-item count.
/// </summary>
/// <remarks>
/// MaxVisible limits portraits, not stored items. The overflow indicator is additional.
/// Labels are available as accessible names and tooltips; group portraits do not display inline labels.
/// Changes to an item automatically update the group. Images remain owned by the caller.
/// Like the Wisej widget, the group hosts one focusable <see cref="Avatar"/> per visible item (plus a "+N" overflow
/// portrait) positioned with the overlap stride; later portraits are drawn above earlier ones.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var group = new AvatarGroup { MaxVisible = 3, Overlap = 10 };
/// group.Items.Add(new AvatarItem { Text = "Francesca Longo", Tag = 42 });
/// group.ItemClick += (s, e) => MessageBox.Show(e.Item.Text);
/// group.OverflowClick += (s, e) => MessageBox.Show("Show all members");
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Items)), DefaultEvent(nameof(ItemClick))]
[Description("Displays overlapping avatars and an overflow count.")]
[System.Windows.Markup.ContentProperty(nameof(Items))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class AvatarGroup : Control
{
    /// <summary>Identifies the <see cref="MaxVisible"/> property.</summary>
    public static readonly DependencyProperty MaxVisibleProperty = VisualProps.Register<AvatarGroup, int>(nameof(MaxVisible), 5, VisualProps.Measure, (g, _, _) => g.SyncPortraits(), v => v >= 0);

    /// <summary>Identifies the <see cref="AvatarSize"/> property.</summary>
    public static readonly DependencyProperty AvatarSizeProperty = VisualProps.Register<AvatarGroup, int>(nameof(AvatarSize), 40, VisualProps.Measure, (g, _, _) => g.SyncPortraits(), Avatar.IsValidSize);

    /// <summary>Identifies the <see cref="Overlap"/> property.</summary>
    public static readonly DependencyProperty OverlapProperty = VisualProps.Register<AvatarGroup, int>(nameof(Overlap), 10, VisualProps.Measure, (g, _, _) => g.SyncPortraits(), v => v is >= 0 and <= 255);

    /// <summary>Identifies the <see cref="OnlineText"/> property.</summary>
    public static readonly DependencyProperty OnlineTextProperty = VisualProps.Register<AvatarGroup, string>(nameof(OnlineText), null, VisualProps.None, (g, _, _) => g.SyncPortraits());

    /// <summary>Identifies the <see cref="AwayText"/> property.</summary>
    public static readonly DependencyProperty AwayTextProperty = VisualProps.Register<AvatarGroup, string>(nameof(AwayText), null, VisualProps.None, (g, _, _) => g.SyncPortraits());

    /// <summary>Identifies the <see cref="BusyText"/> property.</summary>
    public static readonly DependencyProperty BusyTextProperty = VisualProps.Register<AvatarGroup, string>(nameof(BusyText), null, VisualProps.None, (g, _, _) => g.SyncPortraits());

    /// <summary>Identifies the <see cref="OfflineText"/> property.</summary>
    public static readonly DependencyProperty OfflineTextProperty = VisualProps.Register<AvatarGroup, string>(nameof(OfflineText), null, VisualProps.None, (g, _, _) => g.SyncPortraits());

    private readonly Canvas _host = new();
    private readonly Dictionary<AvatarItem, Avatar> _portraits = new(ReferenceEqualityComparer.Instance);
    private Avatar _overflow;
    private bool _syncing;

    static AvatarGroup()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(AvatarGroup), new FrameworkPropertyMetadata(typeof(AvatarGroup)));
        FocusableProperty.OverrideMetadata(typeof(AvatarGroup), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(AvatarGroup), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Creates an empty group displaying up to five 40 pixel portraits.</summary>
    public AvatarGroup()
    {
        AddVisualChild(_host);
        Items = new AvatarItemCollection();
        Items.Changed += (_, _) => SyncPortraits();
    }

    #region Events

    /// <summary>Occurs when a visible portrait is activated.</summary>
    [Category("Action"), Description("Occurs when a visible avatar is activated.")]
    public event EventHandler<AvatarItemEventArgs> ItemClick;

    /// <summary>Occurs when the overflow indicator is activated.</summary>
    [Category("Action"), Description("Occurs when the overflow count is activated.")]
    public event EventHandler OverflowClick;

    /// <summary>Raises ItemClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnItemClick(AvatarItemEventArgs e) => ItemClick?.Invoke(this, e);

    /// <summary>Raises OverflowClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnOverflowClick(EventArgs e) => OverflowClick?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets the ordered avatar collection.</summary>
    [Category("Data"), Description("The ordered collection of avatar items.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public AvatarItemCollection Items { get; }

    /// <summary>Gets or sets the maximum number of portraits, from zero upward. The default is five.</summary>
    /// <remarks>Zero shows only the overflow count when items exist. Increasing the limit never removes stored items.</remarks>
    [DefaultValue(5), Category("Behavior"), Description("The maximum visible portraits; zero shows only the overflow count.")]
    public int MaxVisible { get => (int)GetValue(MaxVisibleProperty); set => SetValue(MaxVisibleProperty, value); }

    /// <summary>Gets or sets the portrait diameter from 16 to 256 pixels. The default is 40.</summary>
    [DefaultValue(40), Category("Appearance"), Description("The portrait diameter in pixels, from 16 to 256.")]
    public int AvatarSize { get => (int)GetValue(AvatarSizeProperty); set => SetValue(AvatarSizeProperty, value); }

    /// <summary>Gets or sets the overlap in pixels, from zero to 255. The default is 10.</summary>
    /// <remarks>Effective overlap is capped at AvatarSize minus eight pixels so every visible portrait retains a hit target.</remarks>
    [DefaultValue(10), Category("Appearance"), Description("The overlap in pixels, capped visually to leave eight pixels of each portrait exposed.")]
    public int Overlap { get => (int)GetValue(OverlapProperty); set => SetValue(OverlapProperty, value); }

    /// <summary>Gets or sets the localized override for the "online" text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “online”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string OnlineText { get => (string)GetValue(OnlineTextProperty); set => SetValue(OnlineTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "away" text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “away”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string AwayText { get => (string)GetValue(AwayTextProperty); set => SetValue(AwayTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "busy" text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “busy”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string BusyText { get => (string)GetValue(BusyTextProperty); set => SetValue(BusyTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "offline" text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “offline”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string OfflineText { get => (string)GetValue(OfflineTextProperty); set => SetValue(OfflineTextProperty, value); }

    #endregion

    #region Portraits

    /// <summary>The distance between the origins of adjacent portraits (at least eight exposed pixels each).</summary>
    internal static int Stride(int size, int overlap) => size - Math.Min(Math.Max(0, overlap), size - 8);

    /// <summary>The portrait controls in display order (the overflow portrait last).</summary>
    internal IReadOnlyList<Avatar> Portraits
    {
        get
        {
            List<Avatar> list = [];
            for (int i = 0; i < Math.Min(Items.Count, MaxVisible); i++)
            {
                if (_portraits.TryGetValue(Items[i], out Avatar avatar))
                {
                    list.Add(avatar);
                }
            }

            if (_overflow is not null)
            {
                list.Add(_overflow);
            }

            return list;
        }
    }

    private void SyncPortraits()
    {
        if (Items is null || _syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            int visible = Math.Min(Items.Count, MaxVisible);
            HashSet<AvatarItem> wanted = new(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < visible; i++)
            {
                wanted.Add(Items[i]);
            }

            foreach (AvatarItem stale in _portraits.Keys.Where(k => !wanted.Contains(k)).ToArray())
            {
                _host.Children.Remove(_portraits[stale]);
                _portraits.Remove(stale);
            }

            int hidden = Math.Max(0, Items.Count - MaxVisible);
            if (hidden == 0 && _overflow is not null)
            {
                _host.Children.Remove(_overflow);
                _overflow = null;
            }

            int size = AvatarSize, stride = Stride(size, Overlap);
            List<Avatar> ordered = [];
            for (int i = 0; i < visible + (hidden > 0 ? 1 : 0); i++)
            {
                Avatar avatar;
                if (i < visible)
                {
                    AvatarItem item = Items[i];
                    if (!_portraits.TryGetValue(item, out avatar))
                    {
                        avatar = CreatePortrait();
                        _portraits[item] = avatar;
                    }

                    avatar.Text = item.Text;
                    avatar.ImageSource = item.ImageSource;
                    avatar.Image = item.Image;
                    avatar.Shape = item.Shape;
                    avatar.Presence = item.Presence;
                    avatar.AutoColor = item.AutoColor;
                    avatar.InitialsOverride = null;
                    string tip = string.Join(" · ", new[] { item.Label.Length > 0 ? item.Label : item.Text, item.SubLabel }.Where(s => s.Length > 0));
                    avatar.ToolTip = tip.Length > 0 ? tip : null;
                    AutomationProperties.SetName(avatar, tip);
                }
                else
                {
                    avatar = _overflow ??= CreatePortrait();
                    avatar.Text = "+" + hidden;
                    avatar.InitialsOverride = "+" + hidden;
                    avatar.Shape = AvatarShape.Circle;
                    avatar.AutoColor = false;
                    avatar.Presence = AvatarPresence.None;
                    avatar.Image = null;
                    avatar.ImageSource = "";
                    avatar.ToolTip = null;
                }

                avatar.OnlineText = OnlineText;
                avatar.AwayText = AwayText;
                avatar.BusyText = BusyText;
                avatar.OfflineText = OfflineText;
                avatar.AvatarSize = size;
                avatar.Width = size;
                avatar.Height = size;
                Canvas.SetLeft(avatar, i * stride);
                Canvas.SetTop(avatar, 0);
                ordered.Add(avatar);
            }

            // Later portraits are drawn above earlier ones (z-index i + 1 in the widget) and come later in tab order.
            for (int i = 0; i < ordered.Count; i++)
            {
                if (_host.Children.IndexOf(ordered[i]) != i)
                {
                    _host.Children.Remove(ordered[i]);
                    _host.Children.Insert(i, ordered[i]);
                }
            }
        }
        finally
        {
            _syncing = false;
        }

        InvalidateMeasure();
    }

    private Avatar CreatePortrait()
    {
        var avatar = new Avatar { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        avatar.Click += OnPortraitClick;
        _host.Children.Add(avatar);
        return avatar;
    }

    private void OnPortraitClick(object sender, EventArgs e)
    {
        if (!IsEnabled || sender is not Avatar avatar)
        {
            return;
        }

        if (ReferenceEquals(avatar, _overflow))
        {
            if (Items.Count > MaxVisible)
            {
                OnOverflowClick(EventArgs.Empty);
            }

            return;
        }

        for (int i = 0; i < Math.Min(Items.Count, MaxVisible); i++)
        {
            if (_portraits.TryGetValue(Items[i], out Avatar match) && ReferenceEquals(match, avatar))
            {
                OnItemClick(new AvatarItemEventArgs(Items[i], i));
                return;
            }
        }
    }

    #endregion

    #region Layout

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => index == 0 ? _host : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size constraint)
    {
        _host.Measure(constraint);
        int count = Math.Min(Items.Count, MaxVisible) + (Items.Count > MaxVisible ? 1 : 0);
        return count == 0 ? new Size(0, AvatarSize) : new Size(AvatarSize + ((count - 1) * Stride(AvatarSize, Overlap)), AvatarSize);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _host.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    #endregion
}
