// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the ApprovalTrail: the layout and look of wisej.web.ApprovalTrail.js / ApprovalTrail.mixin.theme,
// drawn in OnRender inside a rounded card.
public partial class ApprovalTrail
{
    private const double Portrait = 40;
    private const double BodyPadding = 18;

    private sealed class StepView
    {
        public ApprovalStep Step { get; init; }

        public Rect Portrait { get; set; }

        public Rect Title { get; set; }

        public Rect SubText { get; set; } = Rect.Empty;

        public Rect Status { get; set; }

        public string StatusText { get; set; } = string.Empty;

        public bool Vertical { get; set; }
    }

    private sealed class CommentView
    {
        public ApprovalStep Step { get; init; }

        public string Text { get; init; }

        public Rect Bounds { get; set; }

        public Rect TextBounds { get; set; }
    }

    private readonly record struct PartKey(string Kind, ApprovalStep Step);

    private readonly List<StepView> _views = new();
    private readonly List<CommentView> _comments = new();
    private Rect _footer = Rect.Empty;
    private Rect _approve = Rect.Empty;
    private Rect _reject = Rect.Empty;
    private ApprovalStep _pending;

    internal override Thickness ScrollInset => new(0, 8, 4, 8);

    // ---------------------------------------------------------------------------------------------------------
    // Colors (ApprovalTrail.mixin.theme, which uses the Stepper and Avatar colors)
    // ---------------------------------------------------------------------------------------------------------

    private Color BackgroundColor => ThemeColor("ApprovalTrail.Background", "#FFFFFF", "#2B2D33");

    private Color CommentBackColor => ThemeColor("ApprovalTrail.CommentBackground", "#F4F5F9", "#34373F");

    private Color PrimaryColor => ThemeColor("Stepper.Primary", "#4F46E5", "#6366F1");

    private Color SuccessColor => ThemeColor("Stepper.Success", "#00AE60", "#10B981");

    private Color ErrorColor => ThemeColor("Stepper.Error", "#EF3340", "#EF4444");

    private Color MutedColor => ThemeColor("Stepper.Muted", "#8996AE", "#94A3B8");

    private Color TrackColor => ThemeColor("Stepper.Track", "#DFE4ED", "#3B4256");

    private Color TextColor => ThemeColor("Stepper.Text", "#14213A", "#E5E9F2");

    private static readonly string[] s_avatarBack = { "#DDE4FF", "#D7F2ED", "#FFEAD2", "#F3DFF2", "#E5EDCD", "#DCEAF6" };
    private static readonly string[] s_avatarFore = { "#424BDB", "#008C92", "#B76320", "#9F4099", "#628125", "#28678D" };
    private static readonly string[] s_avatarBackDark = { "#2E3470", "#134843", "#4D3317", "#47264A", "#34411A", "#1C3A50" };
    private static readonly string[] s_avatarForeDark = { "#C3C9FF", "#8EE3D8", "#FFC48A", "#F0B6EC", "#C8E08C", "#A9D2F1" };

    internal static Color AvatarBack(DependencyObject owner, int index) => ModernTheme.Get(owner, "Avatar.Background" + index, s_avatarBack[index], s_avatarBackDark[index]);

    internal static Color AvatarFore(DependencyObject owner, int index) => ModernTheme.Get(owner, "Avatar.Foreground" + index, s_avatarFore[index], s_avatarForeDark[index]);

    private Color StateColor(ApprovalState state) => state switch
    {
        ApprovalState.Approved => SuccessColor,
        ApprovalState.Pending => PrimaryColor,
        ApprovalState.Rejected => ErrorColor,
        _ => MutedColor,
    };

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    private static Typeface StatusFont => WorkflowDraw.Mono();

    private const double StatusSize = 10;

    private string StatusText(ApprovalStep step)
        => Localize("State" + step.State) + (step.Date is { } date ? " · " + date.ToString("g", CultureInfo.CurrentCulture) : string.Empty);

    internal override double LayoutContent(double width)
    {
        _views.Clear();
        _comments.Clear();
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        double line = Math.Ceiling(WorkflowDraw.LineHeight(this, font, size));
        double statusLine = Math.Ceiling(WorkflowDraw.LineHeight(this, StatusFont, StatusSize));
        bool vertical = Orientation == Orientation.Vertical;
        Rect body = new(BodyPadding, BodyPadding, Math.Max(1, width - (BodyPadding * 2)), 0);
        Rect chain = new(body.X + 4, body.Y + 4, Math.Max(1, body.Width - 8), 0);
        double y = chain.Y;
        int count = Steps.Count;
        if (vertical)
        {
            foreach (ApprovalStep step in Steps)
            {
                var view = new StepView { Step = step, Vertical = true, StatusText = StatusText(step) };
                Rect item = new(chain.X + 4, y + 4, Math.Max(1, chain.Width - 8), 0);
                double textX = item.X + Portrait + 12;
                double textWidth = Math.Max(1, item.Right - textX);
                double ty = item.Y;
                view.Title = new Rect(textX, ty, textWidth, line);
                ty = view.Title.Bottom + 3;
                if (step.SubText.Length > 0)
                {
                    view.SubText = new Rect(textX, ty, textWidth, line);
                    ty = view.SubText.Bottom + 3;
                }

                view.Status = new Rect(textX, ty, textWidth, statusLine);
                ty = view.Status.Bottom;
                double itemHeight = Math.Max(Portrait, ty - item.Y);
                view.Portrait = new Rect(item.X, item.Y, Portrait, Portrait);
                _views.Add(view);
                y = item.Y + itemHeight + 4 + 16;
            }

            if (count > 0)
            {
                y -= 16;
            }
        }
        else if (count > 0)
        {
            double itemWidth = Math.Max(92, (chain.Width - (14 * (count - 1))) / count);
            double bottom = y;
            for (int i = 0; i < count; i++)
            {
                ApprovalStep step = Steps[i];
                var view = new StepView { Step = step, StatusText = StatusText(step) };
                Rect item = new(chain.X + (i * (itemWidth + 14)) + 4, y + 4, itemWidth - 8, 0);
                view.Portrait = new Rect(Math.Round(item.X + ((item.Width - Portrait) / 2)), item.Y, Portrait, Portrait);
                double ty = view.Portrait.Bottom + 6;
                view.Title = new Rect(item.X, ty, item.Width, line);
                ty = view.Title.Bottom + 3;
                if (step.SubText.Length > 0)
                {
                    view.SubText = new Rect(item.X, ty, item.Width, line);
                    ty = view.SubText.Bottom + 3;
                }

                view.Status = new Rect(item.X, ty, item.Width, statusLine);
                bottom = Math.Max(bottom, view.Status.Bottom + 4);
                _views.Add(view);
            }

            y = bottom;
        }

        y += 4; // chain padding
        foreach (StepView view in _views)
        {
            ApprovalStep step = view.Step;
            AddPart(new PartKey("step", step), view.Portrait, () => ProcessStepClick(step), toolTip: step.Text, radius: Portrait / 2);
        }

        if (ShowComments)
        {
            foreach (ApprovalStep step in Steps)
            {
                if (string.IsNullOrWhiteSpace(step.Comment))
                {
                    continue;
                }

                string text = step.Comment + " — " + step.Text;
                double commentWidth = body.Width - 8;
                double textHeight = WorkflowDraw.Measure(this, text, font, size, commentWidth - 26).Height;
                y += 14;
                var comment = new CommentView { Step = step, Text = text, Bounds = new Rect(body.X + 4, y, commentWidth, textHeight + 20) };
                comment.TextBounds = new Rect(comment.Bounds.X + 13, comment.Bounds.Y + 10, commentWidth - 26, textHeight);
                _comments.Add(comment);
                y = comment.Bounds.Bottom;
                AddPart(new PartKey("comment", step), comment.Bounds, () => ProcessCommentClick(step), radius: 8);
            }
        }

        _pending = Steps.FirstOrDefault(s => s.State == ApprovalState.Pending);
        _footer = _approve = _reject = Rect.Empty;
        if (ShowActions && _pending is not null)
        {
            y += 14;
            string approve = Localize("ApproveText");
            string reject = Localize("RejectText");
            Size approveSize = WorkflowDraw.Measure(this, approve, font, size);
            Size rejectSize = WorkflowDraw.Measure(this, reject, font, size);
            double buttonHeight = 36;
            double top = y + 1 + 12;
            double approveWidth = approveSize.Width + 28;
            double rejectWidth = rejectSize.Width + 28;
            _approve = new Rect(body.Right - 4 - approveWidth, top, approveWidth, buttonHeight);
            _reject = new Rect(_approve.X - 8 - rejectWidth, top, rejectWidth, buttonHeight);
            _footer = new Rect(body.X, y, body.Width, 1 + 12 + buttonHeight);
            y = _footer.Bottom;
            ApprovalStep pending = _pending;
            AddPart(new PartKey("reject", pending), _reject, () => ProcessRejected(pending), radius: 6);
            AddPart(new PartKey("approve", pending), _approve, () => ProcessApproved(pending), radius: 6);
        }

        return y + BodyPadding;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The rounded card (background and border) over the whole bounds.</summary>
    internal override void RenderBackground(DrawingContext dc, Size size)
    {
        Rect card = new(0, 0, size.Width, size.Height);
        WorkflowDraw.Fill(dc, BackgroundColor, card, 10);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(TrackColor, IsEnabled), card, 10, 1);
    }

    internal override Rect ContentViewport(Size size) => new(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2));

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        foreach (StepView view in _views)
        {
            RenderPortrait(dc, view, enabled);
            WorkflowText align = view.Vertical ? WorkflowText.SingleLine : WorkflowText.Center;
            WorkflowDraw.Text(dc, this, view.Step.Text, font, size, view.Title, WorkflowDraw.Fade(TextColor, enabled), align);
            if (!view.SubText.IsEmpty)
            {
                WorkflowDraw.Text(dc, this, view.Step.SubText, font, size, view.SubText, WorkflowDraw.Fade(MutedColor, enabled), align);
            }

            RenderStatus(dc, view, enabled);
        }

        foreach (CommentView comment in _comments)
        {
            var key = new PartKey("comment", comment.Step);
            Color back = CommentBackColor;
            if (IsHot(key))
            {
                back = WorkflowDraw.Mix(back, PrimaryColor, IsPressed(key) ? 0.14 : 0.07);
            }

            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(back, enabled), comment.Bounds, 8);
            WorkflowDraw.Text(dc, this, comment.Text, font, size, comment.TextBounds, WorkflowDraw.Fade(MutedColor, enabled), WorkflowText.Wrap);
            if (IsFocused(key))
            {
                WorkflowDraw.FocusRing(dc, PrimaryColor, comment.Bounds, 8);
            }
        }

        if (!_footer.IsEmpty && _pending is not null)
        {
            dc.DrawRectangle(WorkflowDraw.B(WorkflowDraw.Fade(TrackColor, enabled)), null, new Rect(_footer.X - 4, _footer.Y, _footer.Width + 8, 1));
            RenderButton(dc, new PartKey("reject", _pending), _reject, Localize("RejectText"), BackgroundColor, TrackColor, ErrorColor, enabled);
            RenderButton(dc, new PartKey("approve", _pending), _approve, Localize("ApproveText"), SuccessColor, SuccessColor, Colors.White, enabled);
        }
    }

    private void RenderPortrait(DrawingContext dc, StepView view, bool enabled)
    {
        ApprovalStep step = view.Step;
        bool colored = step.State is not (ApprovalState.Waiting or ApprovalState.Skipped);
        int index = WorkflowDraw.ColorIndex(step.Text);
        Color back = colored ? AvatarBack(this, index) : ThemeColor("Avatar.Background", "#E5E8EF", "#343A4A");
        Color fore = colored ? AvatarFore(this, index) : ThemeColor("Avatar.Foreground", "#58627A", "#B4BDCE");
        var key = new PartKey("step", step);
        if (IsHot(key))
        {
            back = WorkflowDraw.Mix(back, fore, IsPressed(key) ? 0.2 : 0.1);
        }

        Rect r = view.Portrait;
        WorkflowDraw.Circle(dc, WorkflowDraw.Fade(back, enabled), r);
        if (step.Image is { } image)
        {
            Rect inner = r;
            inner.Inflate(-4, -4);
            dc.PushClip(new EllipseGeometry(inner));
            dc.DrawImage(image, inner);
            dc.Pop();
        }
        else
        {
            WorkflowDraw.Text(dc, this, WorkflowDraw.Initials(step.Text), WorkflowDraw.Font(this), 13, r, WorkflowDraw.Fade(fore, enabled), WorkflowText.Center);
        }

        if (step.State is ApprovalState.Approved or ApprovalState.Pending or ApprovalState.Rejected)
        {
            WorkflowDraw.Ring(dc, WorkflowDraw.Fade(StateColor(step.State), enabled), r, 2);
        }

        if (IsFocused(key))
        {
            Rect ring = r;
            ring.Inflate(3, 3);
            WorkflowDraw.Ring(dc, PrimaryColor, ring, 2);
        }
    }

    private void RenderStatus(DrawingContext dc, StepView view, bool enabled)
    {
        Color color = WorkflowDraw.Fade(StateColor(view.Step.State), enabled);
        bool marker = view.Step.State is ApprovalState.Approved or ApprovalState.Rejected or ApprovalState.Pending;
        double markerWidth = marker ? 11 : 0;
        FormattedText text = WorkflowDraw.Ellipsize(this, view.StatusText, StatusFont, StatusSize, color, Math.Max(1, view.Status.Width - markerWidth));
        double total = text.WidthIncludingTrailingWhitespace + markerWidth;
        double x = view.Vertical ? view.Status.X : view.Status.X + ((view.Status.Width - total) / 2);
        double cy = view.Status.Y + (view.Status.Height / 2);
        if (marker)
        {
            Rect glyph = new(x, cy - 4.5, 9, 9);
            switch (view.Step.State)
            {
                case ApprovalState.Approved:
                    bool unmirrored = ModernDraw.PushUnmirror(dc, this, glyph);
                    WorkflowDraw.Check(dc, color, glyph, 1.3);
                    if (unmirrored)
                    {
                        dc.Pop();
                    }

                    break;
                case ApprovalState.Rejected:
                    glyph.Inflate(2, 2);
                    WorkflowDraw.Cross(dc, color, glyph, 1.3);
                    break;
                default:
                    WorkflowDraw.Circle(dc, color, new Rect(x + 3, cy - 1.5, 3, 3));
                    break;
            }
        }

        ModernDraw.DrawText(dc, this, text, new Point(x + markerWidth, view.Status.Y + ((view.Status.Height - text.Height) / 2)));
    }

    private void RenderButton(DrawingContext dc, PartKey key, Rect bounds, string text, Color back, Color border, Color fore, bool enabled)
    {
        if (IsHot(key))
        {
            bool light = (back.R * 0.299) + (back.G * 0.587) + (back.B * 0.114) > 150;
            back = WorkflowDraw.Mix(back, light ? Colors.Black : Colors.White, IsPressed(key) ? 0.12 : 0.06);
        }

        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(back, enabled), bounds, 6);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(border, enabled), bounds, 6, 1);
        WorkflowDraw.Text(dc, this, text, WorkflowDraw.Font(this), FontSize, bounds, WorkflowDraw.Fade(fore, enabled), WorkflowText.Center);
        if (IsFocused(key))
        {
            WorkflowDraw.FocusRing(dc, PrimaryColor, bounds, 6);
        }
    }

    /// <summary>The portrait bounds of a step in control coordinates (tests, accessibility).</summary>
    internal Rect GetPortraitBounds(int index)
    {
        EnsureLayout();
        return ToControl(_views[index].Portrait);
    }

    /// <summary>The bounds of the comment of the <paramref name="index"/>-th commented step.</summary>
    internal Rect GetCommentBounds(int index)
    {
        EnsureLayout();
        return ToControl(_comments[index].Bounds);
    }

    /// <summary>The bounds of the approve (reject) button, empty when hidden.</summary>
    internal Rect GetActionBounds(bool approve)
    {
        EnsureLayout();
        return ToControl(approve ? _approve : _reject);
    }
}
