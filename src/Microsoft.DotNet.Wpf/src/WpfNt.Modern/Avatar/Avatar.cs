// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays an image or generated initials, a presence indicator, and optional inline labels.
/// </summary>
/// <remarks>
/// AvatarSize is the portrait diameter in pixels; Width/Height control the entire surface including labels (by
/// default the avatar sizes to the portrait and labels). Text uses the first grapheme of the first and last name.
/// Empty names display a neutral placeholder.
/// </remarks>
[DefaultProperty(nameof(Text)), DefaultEvent(nameof(Click))]
[Description("Displays a portrait or initials with presence and optional labels.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class Avatar : VisualControl
{
    private const double LabelGap = 10;

    /// <summary>Identifies the <see cref="Text"/> property.</summary>
    public static readonly DependencyProperty TextProperty = VisualProps.Register<Avatar, string>(nameof(Text), "", VisualProps.Measure, (a, _, v) => a.model.Text = v, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="ImageSource"/> property.</summary>
    public static readonly DependencyProperty ImageSourceProperty = VisualProps.Register<Avatar, string>(nameof(ImageSource), "", VisualProps.Render, (a, _, v) => a.model.ImageSource = v, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Image"/> property.</summary>
    public static readonly DependencyProperty ImageProperty = VisualProps.Register<Avatar, Media.ImageSource>(nameof(Image), null, VisualProps.Render, (a, _, v) => a.model.Image = v);

    /// <summary>Identifies the <see cref="Shape"/> property.</summary>
    public static readonly DependencyProperty ShapeProperty = VisualProps.Register<Avatar, AvatarShape>(nameof(Shape), AvatarShape.Circle, VisualProps.Render, (a, _, v) => a.model.Shape = v);

    /// <summary>Identifies the <see cref="Presence"/> property.</summary>
    public static readonly DependencyProperty PresenceProperty = VisualProps.Register<Avatar, AvatarPresence>(nameof(Presence), AvatarPresence.None, VisualProps.Render, (a, _, v) => a.model.Presence = v);

    /// <summary>Identifies the <see cref="AutoColor"/> property.</summary>
    public static readonly DependencyProperty AutoColorProperty = VisualProps.Register<Avatar, bool>(nameof(AutoColor), true, VisualProps.Render, (a, _, v) => a.model.AutoColor = v);

    /// <summary>Identifies the <see cref="Label"/> property.</summary>
    public static readonly DependencyProperty LabelProperty = VisualProps.Register<Avatar, string>(nameof(Label), "", VisualProps.Measure, (a, _, v) => a.model.Label = v, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="SubLabel"/> property.</summary>
    public static readonly DependencyProperty SubLabelProperty = VisualProps.Register<Avatar, string>(nameof(SubLabel), "", VisualProps.Measure, (a, _, v) => a.model.SubLabel = v, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="AvatarSize"/> property.</summary>
    public static readonly DependencyProperty AvatarSizeProperty = VisualProps.Register<Avatar, int>(nameof(AvatarSize), 40, VisualProps.Measure, validate: IsValidSize);

    /// <summary>Identifies the <see cref="OnlineText"/> property.</summary>
    public static readonly DependencyProperty OnlineTextProperty = VisualProps.Register<Avatar, string>(nameof(OnlineText), null, VisualProps.Render, (a, _, _) => a.UpdateAutomationName());

    /// <summary>Identifies the <see cref="AwayText"/> property.</summary>
    public static readonly DependencyProperty AwayTextProperty = VisualProps.Register<Avatar, string>(nameof(AwayText), null, VisualProps.Render, (a, _, _) => a.UpdateAutomationName());

    /// <summary>Identifies the <see cref="BusyText"/> property.</summary>
    public static readonly DependencyProperty BusyTextProperty = VisualProps.Register<Avatar, string>(nameof(BusyText), null, VisualProps.Render, (a, _, _) => a.UpdateAutomationName());

    /// <summary>Identifies the <see cref="OfflineText"/> property.</summary>
    public static readonly DependencyProperty OfflineTextProperty = VisualProps.Register<Avatar, string>(nameof(OfflineText), null, VisualProps.Render, (a, _, _) => a.UpdateAutomationName());

    internal readonly AvatarItem model = new();
    private string _initialsOverride;

    static Avatar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Avatar), new FrameworkPropertyMetadata(typeof(Avatar)));
    }

    /// <summary>Creates a focusable portrait with a 40 pixel diameter.</summary>
    public Avatar()
    {
        model.PropertyChanged += (_, _) =>
        {
            InvalidateVisual();
            UpdateAutomationName();
        };
    }

    #region Properties

    /// <summary>Gets or sets the name used to derive up to two initials.</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The name used to generate initials.")]
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Gets or sets an image source (a file path, file or pack URL, or data URI).</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The image URL, relative path, or theme image name.")]
    public string ImageSource { get => (string)GetValue(ImageSourceProperty); set => SetValue(ImageSourceProperty, value); }

    /// <summary>Gets or sets the image displayed in preference to ImageSource. The caller retains ownership.</summary>
    [DefaultValue(null), Bindable(true), Localizable(true), Category("Appearance"), Description("The image displayed in preference to ImageSource; the caller retains ownership.")]
    public Media.ImageSource Image { get => (Media.ImageSource)GetValue(ImageProperty); set => SetValue(ImageProperty, value); }

    /// <summary>Gets or sets the outline shape.</summary>
    [DefaultValue(AvatarShape.Circle), Category("Appearance"), Description("The portrait outline: circle, rounded rectangle, or square.")]
    public AvatarShape Shape { get => (AvatarShape)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    /// <summary>Gets or sets the presence indicator.</summary>
    [DefaultValue(AvatarPresence.None), Category("Appearance"), Description("The presence indicator displayed on the portrait.")]
    public AvatarPresence Presence { get => (AvatarPresence)GetValue(PresenceProperty); set => SetValue(PresenceProperty, value); }

    /// <summary>Gets or sets whether a deterministic color is chosen from Text.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Selects a deterministic theme color from Text.")]
    public bool AutoColor { get => (bool)GetValue(AutoColorProperty); set => SetValue(AutoColorProperty, value); }

    /// <summary>Gets or sets the primary label displayed beside the portrait.</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The primary text displayed beside the portrait.")]
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>Gets or sets the secondary label displayed beside the portrait.</summary>
    [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The secondary text displayed beside the portrait.")]
    public string SubLabel { get => (string)GetValue(SubLabelProperty); set => SetValue(SubLabelProperty, value); }

    /// <summary>Gets or sets the portrait diameter, from 16 to 256 pixels. The default is 40.</summary>
    /// <remarks>Use AvatarSizePreset values cast to int for standard sizes.</remarks>
    [DefaultValue(40), Category("Appearance"), Description("The portrait diameter in pixels, from 16 to 256.")]
    public int AvatarSize { get => (int)GetValue(AvatarSizeProperty); set => SetValue(AvatarSizeProperty, value); }

    /// <summary>Gets or sets the localized override for the "online" text (null: built-in text; empty: no text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “online”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string OnlineText { get => (string)GetValue(OnlineTextProperty); set => SetValue(OnlineTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "away" text (null: built-in text; empty: no text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “away”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string AwayText { get => (string)GetValue(AwayTextProperty); set => SetValue(AwayTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "busy" text (null: built-in text; empty: no text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “busy”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string BusyText { get => (string)GetValue(BusyTextProperty); set => SetValue(BusyTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "offline" text (null: built-in text; empty: no text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “offline”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string OfflineText { get => (string)GetValue(OfflineTextProperty); set => SetValue(OfflineTextProperty, value); }

    /// <summary>Initials shown instead of the ones derived from Text (the "+N" overflow portrait of AvatarGroup).</summary>
    internal string InitialsOverride
    {
        get => _initialsOverride;
        set
        {
            _initialsOverride = value;
            InvalidateVisual();
        }
    }

    #endregion

    #region Model helpers

    internal static bool IsValidSize(int value) => value is >= 16 and <= 256;

    internal static void ValidateSize(int value)
    {
        if (!IsValidSize(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "AvatarSize must be between 16 and 256 pixels.");
        }
    }

    /// <summary>
    /// Derives up to two initials (Unicode text elements) from a name: the first two of a single word, or the first of
    /// the first and last words. Empty names give a neutral placeholder.
    /// </summary>
    internal static string GetInitials(string text)
    {
        string[] words = (text ?? "").Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "•";
        }

        static string[] Graphemes(string word)
        {
            List<string> result = [];
            TextElementEnumerator e = StringInfo.GetTextElementEnumerator(word);
            while (e.MoveNext())
            {
                result.Add(e.GetTextElement());
            }

            return [.. result];
        }

        string[] first = Graphemes(words[0]);
        string initials = words.Length == 1 ? string.Concat(first.Take(2)) : first[0] + Graphemes(words[^1])[0];
        return initials.ToUpper(CultureInfo.CurrentCulture);
    }

    /// <summary>A stable palette index (0-5) from the name: FNV-1a over the code points of the trimmed, NFC, upper-case text.</summary>
    internal static int GetColorIndex(string text)
    {
        uint hash = 2166136261;
        string normalized = (text ?? "").Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();
        foreach (Rune rune in normalized.EnumerateRunes())
        {
            hash = unchecked((hash ^ (uint)rune.Value) * 16777619);
        }

        return (int)(hash % 6);
    }

    internal static (Color Back, Color Fore) PaletteColors(DependencyObject e, int index) => index switch
    {
        0 => (ModernTheme.Get(e, "Avatar.Back0", "#DDE4FF", "#2E3366"), ModernTheme.Get(e, "Avatar.Fore0", "#424BDB", "#AEB4FF")),
        1 => (ModernTheme.Get(e, "Avatar.Back1", "#D7F2ED", "#1C3D3A"), ModernTheme.Get(e, "Avatar.Fore1", "#008C92", "#5FD3CF")),
        2 => (ModernTheme.Get(e, "Avatar.Back2", "#FFEAD2", "#47331F"), ModernTheme.Get(e, "Avatar.Fore2", "#B76320", "#F2B37A")),
        3 => (ModernTheme.Get(e, "Avatar.Back3", "#F3DFF2", "#43263F"), ModernTheme.Get(e, "Avatar.Fore3", "#9F4099", "#E39ADB")),
        4 => (ModernTheme.Get(e, "Avatar.Back4", "#E5EDCD", "#33401F"), ModernTheme.Get(e, "Avatar.Fore4", "#628125", "#B5D66E")),
        5 => (ModernTheme.Get(e, "Avatar.Back5", "#DCEAF6", "#1F3448"), ModernTheme.Get(e, "Avatar.Fore5", "#28678D", "#8CC3EA")),
        _ => (ModernTheme.Get(e, "Avatar.Background", "#E5E8EF", "#3A4152"), ModernTheme.Get(e, "Avatar.Foreground", "#58627A", "#C3CBDA")),
    };

    internal static Color PresenceColor(DependencyObject e, AvatarPresence presence) => presence switch
    {
        AvatarPresence.Online => ModernTheme.Get(e, "Avatar.Online", "#00B56A", "#22C77F"),
        AvatarPresence.Away => ModernTheme.Get(e, "Avatar.Away", "#F49A26", "#F5A83F"),
        AvatarPresence.Busy => ModernTheme.Get(e, "Avatar.Busy", "#EF4454", "#F25C6A"),
        _ => ModernTheme.Get(e, "Avatar.Offline", "#9AA4B5", "#7C8597"),
    };

    /// <summary>The localized presence text ("online"...), or empty.</summary>
    internal string PresenceText => Presence switch
    {
        AvatarPresence.Online => ControlText.Get("AvatarDefaultOnlineText", OnlineText),
        AvatarPresence.Away => ControlText.Get("AvatarDefaultAwayText", AwayText),
        AvatarPresence.Busy => ControlText.Get("AvatarDefaultBusyText", BusyText),
        AvatarPresence.Offline => ControlText.Get("AvatarDefaultOfflineText", OfflineText),
        _ => "",
    };

    private void UpdateAutomationName()
    {
        string name = Label.Length > 0 ? Label : Text.Length > 0 ? Text : ControlText.Get("AvatarDefaultAccessibleText", null);
        string presence = PresenceText;
        AutomationProperties.SetName(this, presence.Length > 0 ? $"{name} ({presence})" : name);
    }

    #endregion

    #region Layout and painting

    private VisualFont LabelFont => ControlFont;

    /// <summary>The bounds of the portrait in local (logical) coordinates.</summary>
    internal Rect PortraitBounds
    {
        get
        {
            int size = AvatarSize;
            return new Rect(0, Math.Round((ActualHeight - size) / 2), size, size);
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double width = AvatarSize, height = AvatarSize;
        if (Label.Length > 0 || SubLabel.Length > 0)
        {
            Size label = VisualPaint.Measure(this, Label, LabelFont), sub = VisualPaint.Measure(this, SubLabel, LabelFont);
            width += LabelGap + Math.Ceiling(Math.Max(label.Width, sub.Width));
            height = Math.Max(height, Math.Ceiling(label.Height + sub.Height + 2));
        }

        return new Size(width, height);
    }

    protected override void Paint(DrawingContext dc)
    {
        Rect portrait = PortraitBounds;
        PaintPortrait(dc, this, portrait, model, AvatarSize, InitialsOverride, ShowFocus, RingColor(this));

        if (Label.Length == 0 && SubLabel.Length == 0)
        {
            return;
        }

        Rect labels = new(portrait.Right + LabelGap, 0, Math.Max(0, ActualWidth - portrait.Right - LabelGap), ActualHeight);
        Size label = VisualPaint.Measure(this, Label, LabelFont), sub = VisualPaint.Measure(this, SubLabel, LabelFont);
        double total = (Label.Length > 0 ? label.Height : 0) + (SubLabel.Length > 0 ? sub.Height : 0) + (Label.Length > 0 && SubLabel.Length > 0 ? 2 : 0);
        double y = Math.Round((ActualHeight - total) / 2);
        if (Label.Length > 0)
        {
            VisualPaint.Text(dc, this, Label, LabelFont, new Rect(labels.X, y, labels.Width, label.Height), ModernTheme.Get(this, "Avatar.Label", "#14213A", "#E6EAF2"));
            y += label.Height + 2;
        }

        if (SubLabel.Length > 0)
        {
            VisualPaint.Text(dc, this, SubLabel, LabelFont, new Rect(labels.X, y, labels.Width, sub.Height), ModernTheme.Get(this, "Avatar.SubLabel", "#8290A8", "#8D99AE"));
        }
    }

    /// <summary>The ring around the presence dot: the color of the surface below the avatar.</summary>
    internal static Color RingColor(FrameworkElement element)
    {
        for (DependencyObject d = VisualTreeHelper.GetParent(element); d is not null; d = VisualTreeHelper.GetParent(d))
        {
            Brush background = d switch
            {
                Panel p => p.Background,
                Border b => b.Background,
                Control c => c.Background,
                _ => null,
            };
            if (background is SolidColorBrush { Color.A: 255 } solid && (background.Opacity >= 1))
            {
                return ModernTheme.Get(element, "Avatar.Ring", solid.Color, solid.Color);
            }
        }

        return ModernTheme.Get(element, "Avatar.Ring", "#FFFFFF", "#1E2026");
    }

    /// <summary>Paints a portrait (face, image or initials, focus border and presence dot) into <paramref name="bounds"/>.</summary>
    internal static void PaintPortrait(DrawingContext dc, FrameworkElement owner, Rect bounds, AvatarItem item, int size, string initialsOverride, bool focused, Color ring)
    {
        double radius = item.Shape switch { AvatarShape.Circle => size / 2.0, AvatarShape.Rounded => size * 0.25, _ => 0 };
        int colorIndex = item.AutoColor && item.Text.Length > 0 && initialsOverride is null ? GetColorIndex(item.Text) : -1;
        (Color back, Color fore) = PaletteColors(owner, colorIndex);

        Geometry shape = VisualPaint.RoundRect(bounds, radius);
        dc.DrawGeometry(VisualPaint.Brush(back), null, shape);

        Media.ImageSource image = item.Image ?? VisualPaint.ResolveImage(item.ImageSource);
        if (image is not null)
        {
            VisualPaint.DrawImage(dc, image, bounds, cover: true, clip: shape);
        }
        else if (VisualSvgIcon.Resolve(item.ImageSource) is { } svg)
        {
            // An SVG portrait (or icon) on the face color, tinted with the initials color.
            Rect inner = bounds;
            inner.Inflate(-size * 0.2, -size * 0.2);
            dc.PushClip(shape);
            svg.Draw(dc, inner, fore);
            dc.Pop();
        }
        else
        {
            string initials = initialsOverride ?? GetInitials(item.Text);
            var font = new VisualFont(new Typeface(((Control)owner).FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), Math.Max(10, Math.Round(size * 0.32)));
            VisualPaint.Text(dc, owner, initials, font, bounds, fore, TextAlignment.Center);
        }

        if (focused)
        {
            Rect inner = bounds;
            inner.Inflate(-1, -1);
            double r = Math.Max(0, radius - 1);
            dc.DrawRoundedRectangle(null, VisualPaint.Pen(ModernTheme.Get(owner, "Avatar.Focus", "#4F46E5", "#8B85FF"), 2), inner, r, r);
        }

        if (item.Presence != AvatarPresence.None)
        {
            double dot = Math.Max(8, Math.Round(size * 0.28));
            Rect r = new(bounds.Right - dot, bounds.Bottom - dot, dot, dot);
            VisualPaint.FillEllipse(dc, ring, r);
            r.Inflate(-2, -2);
            VisualPaint.FillEllipse(dc, PresenceColor(owner, item.Presence), r);
        }
    }

    #endregion

    #region Input

    private void Activate()
    {
        if (IsEnabled)
        {
            OnClick(EventArgs.Empty);
        }
    }

    /// <summary>Raises Click as a mouse click would.</summary>
    public void PerformClick() => Activate();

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
            Activate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            Activate();
        }
    }

    #endregion
}
