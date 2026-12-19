// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the ActionCard: the layout and look of wisej.web.ActionCard.js / ActionCard.mixin.theme, drawn in
// OnRender. The card fills the control; the header row (icon, title + badge, description, meta, actions) is at the
// top and the hosted content below it.
public partial class ActionCard
{
    private const double CardPadding = 14;
    private const double IconSize = 32;

    private readonly record struct ActionView(CardAction Action, Rect Bounds);

    private static readonly object s_headerKey = new();

    private readonly List<ActionView> _actionViews = new();
    private Rect _header;
    private Rect _icon = Rect.Empty;
    private Rect _title;
    private Rect _badge = Rect.Empty;
    private Rect _description = Rect.Empty;
    private Rect _meta = Rect.Empty;
    private Rect _content = Rect.Empty;

    internal override bool CanScroll => false;

    internal override double DefaultHeight => 108;

    // ---------------------------------------------------------------------------------------------------------
    // Colors (ActionCard.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    internal Color BackgroundColor => ThemeColor("ActionCard.Background", "#FFFFFF", "#2B2D33");

    internal Color BorderColor => ThemeColor("ActionCard.Border", "#DFE4EF", "#3B4256");

    internal Color TextColor => ThemeColor("ActionCard.Text", "#14213A", "#E5E9F2");

    internal Color MutedColor => ThemeColor("ActionCard.Muted", "#8390A8", "#8D99B3");

    internal Color DetailColor => ThemeColor("ActionCard.Detail", "#61718E", "#A3AEC4");

    internal Color ShadowColor => ThemeColor("ActionCard.Shadow", "#D6DCE8", "#000000");

    internal Color ActionColor => ThemeColor("ActionCard.Action", "#ECEFF3", "#3A3D46");

    internal Color ToneColor(ActionCardTone tone) => tone switch
    {
        ActionCardTone.Primary => ThemeColor("ActionCard.Primary", "#4F46E5", "#6366F1"),
        ActionCardTone.Success => ThemeColor("ActionCard.Success", "#00A860", "#10B981"),
        ActionCardTone.Warning => ThemeColor("ActionCard.Warning", "#E57713", "#FBBF24"),
        ActionCardTone.Danger => ThemeColor("ActionCard.Danger", "#E63340", "#EF4444"),
        _ => ThemeColor("ActionCard.Neutral", "#64748B", "#A3AEC4"),
    };

    internal Color SoftColor(ActionCardTone tone)
    {
        Color dark = WorkflowDraw.Mix(BackgroundColor, ToneColor(tone), 0.18);
        return tone switch
        {
            ActionCardTone.Primary => ModernTheme.Get(this, "ActionCard.PrimarySoft", ModernTheme.Parse("#EEEDFF"), dark),
            ActionCardTone.Success => ModernTheme.Get(this, "ActionCard.SuccessSoft", ModernTheme.Parse("#E8F9EF"), dark),
            ActionCardTone.Warning => ModernTheme.Get(this, "ActionCard.WarningSoft", ModernTheme.Parse("#FFF1DF"), dark),
            ActionCardTone.Danger => ModernTheme.Get(this, "ActionCard.DangerSoft", ModernTheme.Parse("#FFECEE"), dark),
            _ => ModernTheme.Get(this, "ActionCard.NeutralSoft", ModernTheme.Parse("#F1F4F8"), dark),
        };
    }

    private Typeface TitleFont => WorkflowDraw.Font(this);

    private const double TitleSize = 14;

    private static Typeface MetaFont => WorkflowDraw.Mono();

    private const double MetaSize = 11;

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    internal override double LayoutContent(double width)
    {
        _actionViews.Clear();
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        Rect card = CardRect(new Size(width, 1000));
        Rect inner = new(card.X + CardPadding + 1, card.Y + CardPadding + 1, Math.Max(0, card.Width - ((CardPadding + 1) * 2)), 0);

        // Actions (right), measured first.
        var buttons = new List<(CardAction Action, Size Size)>();
        double actionsWidth = 0;
        double actionsHeight = 0;
        foreach (CardAction action in Actions)
        {
            Size text = WorkflowDraw.Measure(this, action.Text, font, size);
            double w = text.Width + 20 + (WorkflowDraw.HasIcon(action.Icon) ? 20 : 0);
            double h = Math.Max(text.Height, 16) + 12;
            buttons.Add((action, new Size(w, h)));
            actionsWidth += w + (actionsWidth > 0 ? 6 : 0);
            actionsHeight = Math.Max(actionsHeight, h);
        }

        double headerWidth = Math.Max(0, inner.Width - (buttons.Count > 0 ? actionsWidth + 12 : 0));
        bool hasIcon = Icon.Length > 0;
        double textX = hasIcon ? IconSize + 12 : 0;
        double textWidth = Math.Max(1, headerWidth - textX);
        Size badge = Size.Empty;
        if (Badge.Length > 0)
        {
            Size b = WorkflowDraw.Measure(this, Badge, font, size);
            badge = new Size(b.Width + 14, b.Height + 4);
        }

        double titleWidth = Math.Max(1, textWidth - (badge.IsEmpty ? 0 : badge.Width + 8));
        double titleHeight = Title.Length > 0 ? Math.Ceiling(WorkflowDraw.LineHeight(this, TitleFont, TitleSize)) : 0;
        double headingHeight = Math.Max(titleHeight, badge.IsEmpty ? 0 : badge.Height);
        double y = 0;
        _title = new Rect(textX, y + ((headingHeight - titleHeight) / 2), titleWidth, titleHeight);
        _badge = badge.IsEmpty ? Rect.Empty : new Rect(textX + textWidth - badge.Width, y + ((headingHeight - badge.Height) / 2), badge.Width, badge.Height);
        y += headingHeight;
        _description = Rect.Empty;
        if (Description.Length > 0)
        {
            double h = WorkflowDraw.Measure(this, Description, font, size, textWidth, 2).Height;
            y += y > 0 ? 3 : 0;
            _description = new Rect(textX, y, textWidth, h);
            y += h;
        }

        _meta = Rect.Empty;
        if (Meta.Length > 0)
        {
            double h = Math.Ceiling(WorkflowDraw.LineHeight(this, MetaFont, MetaSize));
            y += y > 0 ? 2 : 0;
            _meta = new Rect(textX, y, textWidth, h);
            y += h;
        }

        double textHeight = y;
        double rowHeight = Math.Max(Math.Max(hasIcon ? IconSize : 0, textHeight), actionsHeight);
        double textTop = inner.Y;
        _title.Offset(inner.X, textTop);
        Offset(ref _badge, inner.X, textTop);
        Offset(ref _description, inner.X, textTop);
        Offset(ref _meta, inner.X, textTop);
        _icon = hasIcon ? new Rect(inner.X, inner.Y + Math.Round((rowHeight - IconSize) / 2), IconSize, IconSize) : Rect.Empty;
        _header = new Rect(inner.X - 3, inner.Y - 3, headerWidth + 6, rowHeight + 6);
        double x = inner.Right - actionsWidth;
        foreach ((CardAction action, Size s) in buttons)
        {
            var bounds = new Rect(x, inner.Y, s.Width, s.Height);
            _actionViews.Add(new ActionView(action, bounds));
            x += s.Width + 6;
        }

        double bottom = inner.Y + rowHeight;
        _content = Rect.Empty;
        if (Content is { } content)
        {
            _content = new Rect(inner.X, bottom + 10, inner.Width, Math.Max(0, content.DesiredSize.Height));
            bottom = _content.Bottom;
        }

        AddPart(s_headerKey, _header, ProcessExecute, radius: 3);
        foreach (ActionView view in _actionViews)
        {
            CardAction action = view.Action;
            AddPart(action, view.Bounds, () => ProcessActionClick(action), enabled: action.Enabled, radius: 4);
        }

        return bottom + CardPadding + 1 + (1000 - card.Bottom);

        static void Offset(ref Rect r, double dx, double dy)
        {
            if (!r.IsEmpty)
            {
                r.Offset(dx, dy);
            }
        }
    }

    /// <summary>The card in a control of <paramref name="size"/> (raised cards leave room for the shadow).</summary>
    private Rect CardRect(Size size) => Elevation == ActionCardElevation.Raised
        ? new Rect(2, 1, Math.Max(0, size.Width - 4), Math.Max(0, size.Height - 5))
        : new Rect(0, 0, size.Width, size.Height);

    internal override void ArrangeHostedElements()
    {
        if (Content is { } content)
        {
            Rect r = _content;
            if (!r.IsEmpty)
            {
                // The content may use the rest of the card when the card is taller than its layout.
                Rect card = CardRect(RenderSize.Width > 0 ? RenderSize : new Size(_content.Right, _content.Bottom));
                r.Height = Math.Max(r.Height, card.Bottom - CardPadding - 1 - r.Y);
            }

            content.Arrange(r.IsEmpty ? new Rect(-10000, -10000, 0, 0) : r);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderBackground(DrawingContext dc, Size size)
    {
        bool enabled = IsEnabled;
        Rect card = CardRect(size);
        if (Elevation == ActionCardElevation.Raised)
        {
            // box-shadow: 0 2px 7px: a few translucent layers.
            Color shadow = ShadowColor;
            for (int i = 3; i >= 1; i--)
            {
                Rect layer = new(card.X - i + 1, card.Y + 2 - i + 1, card.Width + ((i - 1) * 2), card.Height + ((i - 1) * 2));
                WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(shadow, IsDark ? 0.18 : 0.32), layer, 10 + i);
            }
        }

        Color back = BackgroundColor;
        if (IsHot(s_headerKey))
        {
            back = WorkflowDraw.Mix(back, ToneColor(ActionCardTone.Primary), IsPressed(s_headerKey) ? 0.06 : 0.03);
        }

        Color border = Selected ? ToneColor(ActionCardTone.Primary) : BorderColor;
        WorkflowDraw.Fill(dc, back, card, 10);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(border, enabled), card, 10, Selected ? 1.5 : 1);
    }

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        if (!_icon.IsEmpty)
        {
            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(SoftColor(IconTone), enabled), _icon, 8);
            Rect glyph = _icon;
            glyph.Inflate(-8, -8);
            if (!WorkflowDraw.DrawIcon(dc, Icon, glyph, WorkflowDraw.Fade(ToneColor(IconTone), enabled), this))
            {
                RenderFallbackIcon(dc, WorkflowDraw.Fade(ToneColor(IconTone), enabled), glyph);
            }
        }

        WorkflowDraw.Text(dc, this, Title, TitleFont, TitleSize, _title, WorkflowDraw.Fade(TextColor, enabled));
        if (!_badge.IsEmpty)
        {
            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(SoftColor(BadgeTone), enabled), _badge, _badge.Height / 2);
            WorkflowDraw.Text(dc, this, Badge, font, size, _badge, WorkflowDraw.Fade(ToneColor(BadgeTone), enabled), WorkflowText.Center);
        }

        if (!_description.IsEmpty)
        {
            WorkflowDraw.Text(dc, this, Description, font, size, _description, WorkflowDraw.Fade(DetailColor, enabled), WorkflowText.Wrap);
        }

        if (!_meta.IsEmpty)
        {
            WorkflowDraw.Text(dc, this, Meta, MetaFont, MetaSize, _meta, WorkflowDraw.Fade(MutedColor, enabled));
        }

        if (IsFocused(s_headerKey))
        {
            WorkflowDraw.Stroke(dc, ToneColor(ActionCardTone.Primary), _header, 3, 1);
        }

        foreach (ActionView view in _actionViews)
        {
            RenderAction(dc, view, font, size, enabled);
        }
    }

    /// <summary>Theme icon names ("icon-...", font icons) have no image here: a neutral "item" glyph in the tone color.</summary>
    internal static void RenderFallbackIcon(DrawingContext dc, Color color, Rect r)
    {
        WorkflowDraw.Stroke(dc, color, r, 3, 1.5);
        double x = r.X + (r.Width * 0.3), right = r.Right - (r.Width * 0.28);
        WorkflowDraw.Line(dc, color, new Point(x, r.Y + (r.Height * 0.38)), new Point(right, r.Y + (r.Height * 0.38)), 1.5);
        WorkflowDraw.Line(dc, color, new Point(x, r.Y + (r.Height * 0.64)), new Point(right - (r.Width * 0.15), r.Y + (r.Height * 0.64)), 1.5);
    }

    private void RenderAction(DrawingContext dc, ActionView view, Typeface font, double size, bool enabled)
    {
        CardAction action = view.Action;
        bool actionEnabled = enabled && action.Enabled;
        Color back = action.Primary ? ToneColor(ActionCardTone.Primary) : ActionColor;
        Color fore = action.Primary ? Colors.White : TextColor;
        if (IsHot(action))
        {
            back = WorkflowDraw.Mix(back, action.Primary || !IsDark ? Colors.Black : Colors.White, IsPressed(action) ? 0.16 : 0.08);
        }

        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(back, actionEnabled), view.Bounds, 4);
        Rect text = view.Bounds;
        if (WorkflowDraw.DrawIcon(dc, action.Icon, new Rect(text.X + 10, text.Y + ((text.Height - 16) / 2), 16, 16), WorkflowDraw.Fade(fore, actionEnabled), this))
        {
            text = new Rect(text.X + 20, text.Y, Math.Max(0, text.Width - 20), text.Height);
        }

        WorkflowDraw.Text(dc, this, action.Text, font, size, text, WorkflowDraw.Fade(fore, actionEnabled), WorkflowText.Center);
        if (IsFocused(action))
        {
            WorkflowDraw.FocusRing(dc, ToneColor(ActionCardTone.Primary), view.Bounds, 4);
        }
    }

    /// <summary>The header bounds in control coordinates (tests, accessibility).</summary>
    internal Rect GetHeaderBounds()
    {
        EnsureLayout();
        return _header;
    }

    /// <summary>The bounds of the <paramref name="index"/>-th action button.</summary>
    internal Rect GetActionBounds(int index)
    {
        EnsureLayout();
        return _actionViews[index].Bounds;
    }
}
