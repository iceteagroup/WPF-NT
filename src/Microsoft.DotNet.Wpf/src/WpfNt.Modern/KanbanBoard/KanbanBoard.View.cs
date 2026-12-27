// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// Rendering and interaction of KanbanBoard (the wisej.web.KanbanBoard.js widget and the KanbanBoard mixin): lanes
// with a tone dot heading and a count, cards drawn when the board renders (only the cards inside each lane's viewport:
// a lane of thousands of cards stays fast), a per-lane vertical scroll bar, a horizontal board scroll bar, drag and
// drop with mouse capture, a lifted preview and a placeholder drop indicator, keyboard navigation and Alt+arrow moves.
//
// Visuals (docs/PERFORMANCE.md): each lane draws into its own DrawingVisual, in the strip's coordinates (the board's
// when it is not scrolled sideways), inside a container whose offset is the sideways scroll; the horizontal scroll bar,
// the dragged card and the disabled veil have one each, above the lanes and below the card templates (the order the
// board drew them in before). Scrolling the board sideways (the wheel, the scroll bar, the auto-scroll under a dragged
// card) only moves the container, whose lanes draw the same, so the renderer shifts their pixels instead of redrawing
// the board; a drag step redraws the dragged card's old and new places and what changed in the lanes.
public partial class KanbanBoard : WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double StripPadding = 4;
    private const double LaneGap = 16;
    private const double HeadingHeight = 24;
    private const double SectionGap = 8;
    private const double CardGap = 8;
    private const double BodyPadding = 2;
    private const double CardPadding = 12;
    private const double CardMinHeight = 66;
    private const double CardRadius = 9;
    private const double MoreHeight = 28;
    private const double AvatarSize = 24;
    private const double AutoScrollMargin = 28;
    private const double TitleHeight = 16;
    private const double MetaHeight = 14;
    private const double MetaSize = 11;
    private const double FootHeight = 24;

    private sealed class Lane
    {
        public KanbanColumn Column;
        public int Index;
        public int Count;
        public int More;
        public readonly List<Card> Cards = new();
        public Rect Bounds;
        public Rect Header;
        public Rect Body;
        public Rect MoreButton = Rect.Empty;
        public double ContentHeight;
        public PlanningScrollBar Scroll;

        // The lane's rectangles in the strip's coordinates (not scrolled sideways), computed as the board's were before
        // the lanes had visuals (pixel for pixel the same when not scrolled): what the lane's visual draws.
        public Rect LocalBounds;
        public Rect LocalHeader;
        public Rect LocalBody;
        public Rect LocalMoreButton = Rect.Empty;
        public Rect LocalScroll = Rect.Empty;
    }

    private sealed class Card
    {
        public object Record;
        public int Index;
        public string Title, Tag, Avatar, Meta;
        public MeterTone Tone;
        public double? Progress;
        public double Height;
        public double Top;     // display top inside the lane content (drag aware)
        public bool Hidden;    // the card being dragged
    }

    private sealed class DragState
    {
        public Card Card;
        public Lane Source;
        public Point Start;
        public Point Offset;
        public Point Location;
        public bool Active;
        public Lane Target;
        public int Position;   // position among the target lane cards (without the dragged card)
        public int Index;      // destination index for MoveCard
        public Size Size;
    }

    private readonly List<Lane> _lanes = new();
    private PlanningScrollBar _hScroll;
    private PlanningScrollBar _scrollTracking;
    private bool _dataValid;
    private Size _arranged;
    private object _focusRecord;
    private object _hoverRecord;
    private object _pressedRecord;
    private Lane _hoverMore;
    private Lane _pressedMore;
    private DragState _drag;

    // The child visuals (see the top of the file): the lanes (in a container), the horizontal scroll bar, the dragged
    // card and the disabled veil.
    private readonly ContainerVisual _laneHost = new();
    private readonly DrawingVisual _chromeVisual = new();
    private readonly DrawingVisual _ghostVisual = new();
    private readonly DrawingVisual _veilVisual = new();
    private const int OwnVisuals = 4;

    private void InitializeView()
    {
        AddVisualChild(_laneHost);
        AddVisualChild(_chromeVisual);
        AddVisualChild(_ghostVisual);
        AddVisualChild(_veilVisual);
        _hScroll = new PlanningScrollBar(this, vertical: false) { SmallChange = 60 };
        _hScroll.ValueChanged += () => ArrangeLanes(RenderSize);
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                ReleaseMouseCapture();
                CancelDrag();
            }

            InvalidateVisual();
        };
    }

    #region Colors

    private Color TextColor => ThemeColor("KanbanBoard.Text", "#14213A", "#E6E9F2");
    private Color MutedColor => ThemeColor("KanbanBoard.Muted", "#8793AC", "#8B95AB");
    private Color BorderColor => ThemeColor("KanbanBoard.Border", "#DFE4EF", "#363D50");
    private Color CardColor => ThemeColor("KanbanBoard.Card", "#FFFFFF", "#1E2433");
    private Color PrimaryColor => ThemeColor("KanbanBoard.Primary", "#4F46E5", "#8B85FF");
    private Color HoverColor => ThemeColor("KanbanBoard.Hover", "#F6F7FF", "#262D40");
    private Color DropColor => ThemeColor("KanbanBoard.Drop", "#EEEDFF", "#2B2A52");
    private Color ProgressTrackColor => ThemeColor("KanbanBoard.ProgressTrack", "#E9ECF4", "#2C3345");
    private Color AvatarColor => ThemeColor("KanbanBoard.Avatar", "#E4E5FF", "#2E2C5C");

    private Color ToneColor(MeterTone tone) => tone switch
    {
        MeterTone.Primary => PrimaryColor,
        MeterTone.Success => ThemeColor("KanbanBoard.Success", "#00AE60", "#2BC47E"),
        MeterTone.Warning => ThemeColor("KanbanBoard.Warning", "#F58D24", "#F7A04B"),
        MeterTone.Danger => ThemeColor("KanbanBoard.Danger", "#EF3340", "#F2606B"),
        _ => ThemeColor("KanbanBoard.Neutral", "#8994A9", "#8B95AB"),
    };

    private (Color Back, Color Text) TagColors(MeterTone tone) => tone switch
    {
        MeterTone.Primary => (ThemeColor("KanbanBoard.Tag.Primary", "#EEEDFF", "#2E2C5C"), PrimaryColor),
        MeterTone.Success => (ThemeColor("KanbanBoard.Tag.Success", "#DEF6EB", "#173D2C"), ToneColor(tone)),
        MeterTone.Warning => (ThemeColor("KanbanBoard.Tag.Warning", "#FFF0DF", "#4A3420"), ToneColor(tone)),
        MeterTone.Danger => (ThemeColor("KanbanBoard.Tag.Danger", "#FFE7EA", "#4A2328"), ToneColor(tone)),
        _ => (ThemeColor("KanbanBoard.Tag.Neutral", "#EEF0F6", "#2C3345"), TextColor),
    };

    #endregion

    #region Layout

    private void InvalidateLayout()
    {
        _dataValid = false;
        InvalidateArrange();
        InvalidateVisual();
    }

    /// <summary>Reads the bound records into lanes and cards (the BuildData snapshot of the web control).</summary>
    private void BuildLanes()
    {
        _dataValid = true;
        Dictionary<KanbanColumn, double> scroll = _lanes.ToDictionary(l => l.Column, l => l.Scroll.Value);
        _lanes.Clear();
        Dictionary<KanbanColumn, List<object>> groups;
        try
        {
            ValidateRecords(boundList);
            ValidateColumns();
            groups = GroupRecords();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Duplicate column values, invalid records or members: nothing can be displayed.
            return;
        }

        int index = 0;
        foreach (KanbanColumn column in Columns)
        {
            List<object> records = groups.TryGetValue(column, out List<object> list) ? list : new List<object>();
            int shown = expanded.Contains(column) ? records.Count : Math.Min(records.Count, MaxVisibleCards);
            Lane lane = new() { Column = column, Index = index++, Count = records.Count, More = records.Count - shown };
            lane.Scroll = new PlanningScrollBar(this, vertical: true);
            Lane captured = lane;
            lane.Scroll.ValueChanged += () => PlaceTemplates(captured);
            for (int i = 0; i < shown; i++)
            {
                object record = records[i];
                object tone = Read(record, TagToneMember);
                MeterTone toneValue = tone != null && Enum.TryParse(Convert.ToString(tone, CultureInfo.InvariantCulture), true, out MeterTone parsed) && Enum.IsDefined(parsed) ? parsed : MeterTone.Neutral;
                object progressValue = ProgressMember.Length == 0 ? null : Read(record, ProgressMember);
                double? progress = progressValue == null ? null : Convert.ToDouble(progressValue, CultureInfo.InvariantCulture);
                if (progress.HasValue && !double.IsFinite(progress.Value))
                {
                    progress = null;
                }

                Card card = new()
                {
                    Record = record,
                    Index = i,
                    Title = Convert.ToString(Read(record, TitleMember), CultureInfo.CurrentCulture),
                    Tag = Convert.ToString(Read(record, TagMember), CultureInfo.CurrentCulture),
                    Tone = toneValue,
                    Avatar = Convert.ToString(Read(record, AvatarMember), CultureInfo.CurrentCulture),
                    Meta = Convert.ToString(Read(record, MetaMember), CultureInfo.CurrentCulture),
                    Progress = progress,
                };
                card.Height = MeasureCard(card);
                lane.Cards.Add(card);
            }

            if (scroll.TryGetValue(column, out double value))
            {
                lane.Scroll.SetRange(double.MaxValue / 4, 1);
                lane.Scroll.Value = value;
            }

            _lanes.Add(lane);
        }

        if (_focusRecord is not null && FindCard(_focusRecord).Card is null)
        {
            _focusRecord = null;
        }
    }

    private double MeasureCard(Card card)
    {
        if (templates.TryGetValue(card.Record, out FrameworkElement template))
        {
            template.Measure(new Size(Math.Max(0, CardWidthEstimate - (2 * CardPadding)), double.PositiveInfinity));
            return Math.Max(CardMinHeight, Math.Ceiling(template.DesiredSize.Height) + (2 * CardPadding));
        }

        double height = (2 * CardPadding) + TitleHeight;
        if (card.Progress.HasValue)
        {
            height += SectionGap + 4;
        }

        if (!string.IsNullOrEmpty(card.Meta))
        {
            height += SectionGap + MetaHeight;
        }

        if (!string.IsNullOrEmpty(card.Tag) || !string.IsNullOrEmpty(card.Avatar))
        {
            height += SectionGap + FootHeight;
        }

        return Math.Max(CardMinHeight, height);
    }

    private double CardWidthEstimate => _lanes.Count > 0 && _lanes[0].Body.Width > 0 ? CardWidth(_lanes[0]) : ColumnWidth - (2 * BodyPadding);

    private void EnsureLayout()
    {
        if (!_dataValid)
        {
            BuildLanes();
            ArrangeLanes(_arranged);
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        int count = Math.Max(1, Columns.Count);
        double width = (2 * StripPadding) + (count * ColumnWidth) + ((count - 1) * LaneGap);
        double w = double.IsInfinity(constraint.Width) ? width : Math.Min(constraint.Width, width);
        double h = double.IsInfinity(constraint.Height) ? 360 : Math.Min(constraint.Height, 360);
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _arranged = arrangeBounds;
        if (!_dataValid)
        {
            BuildLanes();
        }

        ArrangeLanes(arrangeBounds);
        return arrangeBounds;
    }

    protected override int VisualChildrenCount => base.VisualChildrenCount + OwnVisuals + templates.Count;

    protected override Visual GetVisualChild(int index)
    {
        int count = base.VisualChildrenCount;
        if (index < count)
        {
            return base.GetVisualChild(index);
        }

        return (index - count) switch
        {
            0 => _laneHost,
            1 => _chromeVisual,
            2 => _ghostVisual,
            3 => _veilVisual,
            _ => templates.Values.ElementAt(index - count - OwnVisuals),
        };
    }

    /// <summary>Computes the lane rectangles, the scroll ranges and the template bounds.</summary>
    private void ArrangeLanes(Size size)
    {
        if (!_dataValid)
        {
            BuildLanes();
        }

        int count = _lanes.Count;
        double gaps = Math.Max(0, count - 1) * LaneGap;
        double laneWidth = AutoSizeColumns && count > 0 ? Math.Max(ColumnWidth, Math.Floor((size.Width - (2 * StripPadding) - gaps) / count)) : ColumnWidth;
        double total = (2 * StripPadding) + (count * laneWidth) + gaps;
        double thickness = PlanningScrollBar.Thickness;
        bool horizontal = total > size.Width + 0.5 && size.Width > 0;
        double viewHeight = size.Height - (horizontal ? thickness : 0);
        _hScroll.SetRange(total, size.Width);
        _hScroll.Bounds = horizontal ? new Rect(0, size.Height - thickness, size.Width, thickness) : Rect.Empty;

        double x = StripPadding;
        foreach (Lane lane in _lanes)
        {
            lane.LocalBounds = new Rect(x, StripPadding, laneWidth, Math.Max(0, viewHeight - (2 * StripPadding)));
            lane.LocalHeader = new Rect(x, StripPadding, laneWidth, HeadingHeight);
            double bodyTop = lane.LocalHeader.Bottom + SectionGap;
            double moreSpace = lane.More > 0 ? MoreHeight + SectionGap : 0;
            lane.LocalBody = new Rect(x, bodyTop, laneWidth, Math.Max(60, lane.LocalBounds.Bottom - bodyTop - moreSpace));
            lane.LocalMoreButton = lane.More > 0 ? new Rect(x, lane.LocalBody.Bottom + SectionGap, laneWidth, MoreHeight) : Rect.Empty;
            lane.Bounds = InBoard(lane.LocalBounds);
            lane.Header = InBoard(lane.LocalHeader);
            lane.Body = InBoard(lane.LocalBody);
            lane.MoreButton = InBoard(lane.LocalMoreButton);
            ArrangeCards(lane);
            x += laneWidth + LaneGap;
        }

        InvalidateVisual();
    }

    /// <summary>A rectangle in the strip's coordinates in the board's (scrolled sideways).</summary>
    private Rect InBoard(Rect local) => local.IsEmpty || _hScroll.Value == 0 ? local : new Rect(local.X - _hScroll.Value, local.Y, local.Width, local.Height);

    /// <summary>Stacks the cards of a lane (leaving out the dragged card and leaving room for the placeholder).</summary>
    private void ArrangeCards(Lane lane)
    {
        double y = BodyPadding;
        int position = 0;
        DragState drag = _drag is { Active: true } ? _drag : null;
        foreach (Card card in lane.Cards)
        {
            card.Hidden = drag is not null && ReferenceEquals(drag.Card, card);
            if (card.Hidden)
            {
                continue;
            }

            if (drag is not null && drag.Target == lane && drag.Position == position)
            {
                y += drag.Size.Height + CardGap;
            }

            card.Top = y;
            y += card.Height + CardGap;
            position++;
        }

        if (drag is not null && drag.Target == lane && drag.Position >= position)
        {
            y += drag.Size.Height + CardGap;
        }

        lane.ContentHeight = y - CardGap + BodyPadding;
        lane.Scroll.SetRange(lane.ContentHeight, lane.Body.Height);
        double thickness = PlanningScrollBar.Thickness;
        lane.LocalScroll = lane.Scroll.IsNeeded ? new Rect(lane.LocalBody.Right - thickness, lane.LocalBody.Y, thickness, lane.LocalBody.Height) : Rect.Empty;
        lane.Scroll.Bounds = InBoard(lane.LocalScroll);
        PlaceTemplates(lane);
    }

    private double CardWidth(Lane lane) => lane.Body.Width - (2 * BodyPadding) - (lane.Scroll.IsNeeded ? PlanningScrollBar.Thickness + 2 : 0);

    private Rect CardBounds(Lane lane, Card card)
        => new(lane.Body.X + BodyPadding, lane.Body.Y + card.Top - lane.Scroll.Value, Math.Max(0, CardWidth(lane)), card.Height);

    private Rect PlaceholderBounds(Lane lane)
    {
        double y = BodyPadding;
        int position = 0;
        foreach (Card card in lane.Cards)
        {
            if (card.Hidden)
            {
                continue;
            }

            if (position == _drag.Position)
            {
                break;
            }

            y = card.Top + card.Height + CardGap;
            position++;
        }

        return new Rect(lane.Body.X + BodyPadding, lane.Body.Y + y - lane.Scroll.Value, Math.Max(0, CardWidth(lane)), _drag.Size.Height);
    }

    /// <summary>Positions the custom card templates of a lane over their cards (hidden when not entirely visible).</summary>
    private void PlaceTemplates(Lane lane)
    {
        if (templates.Count == 0)
        {
            return;
        }

        foreach (Card card in lane.Cards)
        {
            if (!templates.TryGetValue(card.Record, out FrameworkElement template))
            {
                continue;
            }

            Rect bounds = CardBounds(lane, card);
            bool visible = !card.Hidden && lane.Body.Contains(bounds) && new Rect(RenderSize).IntersectsWith(bounds);
            Rect inner = bounds;
            inner.Inflate(-CardPadding, -CardPadding);
            template.Measure(inner.Size);
            template.Arrange(visible ? inner : new Rect(inner.X, inner.Y, 0, 0));
            template.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>The bounds of the card of <paramref name="record"/> in control coordinates (tests).</summary>
    internal Rect GetCardBounds(object record)
    {
        EnsureLayout();
        (Lane lane, Card card) = FindCard(record);
        return card is null ? Rect.Empty : CardBounds(lane, card);
    }

    /// <summary>The bounds of the "+ N more" button of a column (tests).</summary>
    internal Rect GetMoreButtonBounds(KanbanColumn column)
    {
        EnsureLayout();
        return _lanes.FirstOrDefault(l => l.Column == column)?.MoreButton ?? Rect.Empty;
    }

    /// <summary>Whether a drag is in progress and the lane it would drop into (tests).</summary>
    internal KanbanColumn DropTarget => _drag is { Active: true } ? _drag.Target?.Column : null;

    private (Lane Lane, Card Card) FindCard(object record)
    {
        foreach (Lane lane in _lanes)
        {
            foreach (Card card in lane.Cards)
            {
                if (ReferenceEquals(card.Record, record))
                {
                    return (lane, card);
                }
            }
        }

        return default;
    }

    private (Lane Lane, Card Card, bool More) HitTest(Point p)
    {
        foreach (Lane lane in _lanes)
        {
            if (lane.MoreButton.Contains(p))
            {
                return (lane, null, true);
            }

            if (!lane.Body.Contains(p))
            {
                continue;
            }

            foreach (Card card in VisibleCards(lane))
            {
                if (CardBounds(lane, card).Contains(p))
                {
                    return (lane, card, false);
                }
            }

            return (lane, null, false);
        }

        return default;
    }

    /// <summary>The cards of a lane that intersect its body viewport (binary search on the stacked tops).</summary>
    private IEnumerable<Card> VisibleCards(Lane lane)
    {
        double top = lane.Scroll.Value;
        double bottom = top + lane.Body.Height;
        List<Card> cards = lane.Cards;
        int lo = 0, hi = cards.Count - 1, first = cards.Count;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (cards[mid].Top + cards[mid].Height >= top)
            {
                first = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        for (int i = Math.Max(0, first - 1); i < cards.Count; i++)
        {
            Card card = cards[i];
            if (card.Hidden)
            {
                continue;
            }

            if (card.Top > bottom)
            {
                break;
            }

            if (card.Top + card.Height >= top)
            {
                yield return card;
            }
        }
    }

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        EnsureLayout();
        Size size = RenderSize;
        dc.DrawRectangle(Background ?? Brushes.Transparent, null, new Rect(size));

        // The lanes, each in its visual: drawn again with the board, in the strip's coordinates, so a lane that only
        // scrolled sideways draws exactly what it drew before, and the container moves (the renderer shifts its pixels).
        var scroll = new Vector(-_hScroll.Value, 0);
        if (_laneHost.Offset != scroll)
        {
            _laneHost.Offset = scroll;
        }

        VisualCollection laneVisuals = _laneHost.Children;
        while (laneVisuals.Count > _lanes.Count)
        {
            laneVisuals.RemoveAt(laneVisuals.Count - 1);
        }

        while (laneVisuals.Count < _lanes.Count)
        {
            laneVisuals.Add(new DrawingVisual());
        }

        for (int i = 0; i < _lanes.Count; i++)
        {
            Lane lane = _lanes[i];
            var visual = (DrawingVisual)laneVisuals[i];
            using DrawingContext laneContext = visual.RenderOpen();
            DrawLane(laneContext, lane);
        }

        using (DrawingContext chrome = _chromeVisual.RenderOpen())
        {
            _hScroll.Paint(chrome);
        }

        using (DrawingContext ghostContext = _ghostVisual.RenderOpen())
        {
            if (_drag is { Active: true })
            {
                Rect ghost = new(new Point(_drag.Location.X - _drag.Offset.X, _drag.Location.Y - _drag.Offset.Y), _drag.Size);
                PlanningGraphics.Shadow(ghostContext, ghost, CardRadius, IsDark ? Colors.Black : BorderColor, 8, IsDark ? 0.05 : 0.12);
                DrawCard(ghostContext, _drag.Card, ghost, hovered: false, focused: false);
            }
        }

        using (DrawingContext veil = _veilVisual.RenderOpen())
        {
            if (!IsEnabled)
            {
                Color back = (Background as SolidColorBrush)?.Color ?? (IsDark ? Color.FromRgb(0x1E, 0x20, 0x26) : Colors.White);
                PlanningGraphics.Fill(veil, PlanningGraphics.WithAlpha(back, 0.45), new Rect(size));
            }
        }
    }

    /// <summary>Draws a lane in the strip's coordinates (its rectangles swapped for those while it draws).</summary>
    private void DrawLane(DrawingContext dc, Lane lane)
    {
        (Rect bounds, Rect header, Rect body, Rect more, Rect scroll) = (lane.Bounds, lane.Header, lane.Body, lane.MoreButton, lane.Scroll.Bounds);
        (lane.Bounds, lane.Header, lane.Body, lane.MoreButton, lane.Scroll.Bounds) = (lane.LocalBounds, lane.LocalHeader, lane.LocalBody, lane.LocalMoreButton, lane.LocalScroll);
        try
        {
            DrawHeading(dc, lane);
            DrawBody(dc, lane);
            if (lane.More > 0)
            {
                DrawMore(dc, lane);
            }
        }
        finally
        {
            (lane.Bounds, lane.Header, lane.Body, lane.MoreButton, lane.Scroll.Bounds) = (bounds, header, body, more, scroll);
        }
    }

    private void DrawHeading(DrawingContext dc, Lane lane)
    {
        Rect r = lane.Header;
        r.Inflate(-2, -2);
        KanbanColumn column = lane.Column;
        Typeface meta = PlanningGraphics.Mono();
        PlanningGraphics.FillCircle(dc, ToneColor(column.Tone), new Point(r.X + 4, r.Y + (r.Height / 2)), 4);
        string count = lane.Count.ToString(CultureInfo.CurrentCulture) + (column.WipLimit > 0 ? " / " + column.WipLimit.ToString(CultureInfo.CurrentCulture) : "");
        double countWidth = PlanningGraphics.Measure(this, count, meta, MetaSize);
        bool full = column.WipLimit > 0 && lane.Count >= column.WipLimit;
        Rect countBounds = new(r.Right - countWidth, r.Y, countWidth, r.Height);
        PlanningGraphics.Text(dc, this, count, meta, MetaSize, full ? ToneColor(MeterTone.Warning) : MutedColor, countBounds);
        Rect title = new(r.X + 16, r.Y, Math.Max(0, countBounds.X - 8 - (r.X + 16)), r.Height);
        PlanningGraphics.Text(dc, this, column.Text, ModernDraw.Typeface(this), FontSize, TextColor, title);
    }

    private void DrawBody(DrawingContext dc, Lane lane)
    {
        bool target = _drag is { Active: true } && _drag.Target == lane;
        if (target)
        {
            PlanningGraphics.FillRound(dc, DropColor, lane.Body, 6);
        }

        dc.PushClip(new RectangleGeometry(lane.Body));
        foreach (Card card in VisibleCards(lane))
        {
            bool focused = IsKeyboardFocused && ReferenceEquals(card.Record, _focusRecord);
            bool hovered = _drag is not { Active: true } && ReferenceEquals(card.Record, _hoverRecord);
            DrawCard(dc, card, CardBounds(lane, card), hovered, focused);
        }

        if (target)
        {
            // The drop indicator: a dashed placeholder where the card will land.
            Rect placeholder = PlaceholderBounds(lane);
            PlanningGraphics.FillRound(dc, DropColor, placeholder, CardRadius);
            PlanningGraphics.DrawRound(dc, PrimaryColor, 1, placeholder, CardRadius, dash: 1);
        }

        dc.Pop();
        lane.Scroll.Paint(dc);
    }

    private void DrawCard(DrawingContext dc, Card card, Rect r, bool hovered, bool focused)
    {
        PlanningGraphics.FillRound(dc, hovered ? HoverColor : CardColor, r, CardRadius);
        PlanningGraphics.DrawRound(dc, focused ? PrimaryColor : BorderColor, focused ? 2 : 1, r, CardRadius);
        if (templates.ContainsKey(card.Record))
        {
            return;
        }

        Rect inner = r;
        inner.Inflate(-CardPadding, -CardPadding);
        if (inner.Width <= 0)
        {
            return;
        }

        Typeface meta = PlanningGraphics.Mono();
        double y = inner.Y;
        PlanningGraphics.Text(dc, this, card.Title, ModernDraw.Typeface(this), FontSize, TextColor, new Rect(inner.X, y, inner.Width, TitleHeight));
        y += TitleHeight;
        if (card.Progress.HasValue)
        {
            y += SectionGap;
            Rect track = new(inner.X, y, inner.Width, 4);
            PlanningGraphics.FillRound(dc, ProgressTrackColor, track, 2);
            double value = Math.Round(Math.Clamp(card.Progress.Value, 0, 100));
            PlanningGraphics.FillRound(dc, PrimaryColor, new Rect(track.X, track.Y, track.Width * value / 100, track.Height), 2);
            y += 4;
        }

        if (!string.IsNullOrEmpty(card.Meta))
        {
            y += SectionGap;
            PlanningGraphics.Text(dc, this, card.Meta, meta, MetaSize, MutedColor, new Rect(inner.X, y, inner.Width, MetaHeight));
            y += MetaHeight;
        }

        if (!string.IsNullOrEmpty(card.Tag) || !string.IsNullOrEmpty(card.Avatar))
        {
            y += SectionGap;
            double right = inner.Right;
            if (!string.IsNullOrEmpty(card.Avatar))
            {
                Rect avatar = new(inner.Right - AvatarSize, y + ((FootHeight - AvatarSize) / 2), AvatarSize, AvatarSize);
                PlanningGraphics.FillCircle(dc, AvatarColor, new Point(avatar.X + (AvatarSize / 2), avatar.Y + (AvatarSize / 2)), AvatarSize / 2);
                PlanningGraphics.Text(dc, this, PlanningGraphics.Initials(card.Avatar), meta, MetaSize, PrimaryColor, avatar, TextAlignment.Center);
                right = avatar.X - 6;
            }

            if (!string.IsNullOrEmpty(card.Tag))
            {
                (Color back, Color text) = TagColors(card.Tone);
                double width = PlanningGraphics.Measure(this, card.Tag, meta, MetaSize);
                double height = MetaHeight + 4;
                Rect chip = new(inner.X, y, Math.Max(0, Math.Min(Math.Ceiling(width) + 16, right - inner.X)), height);
                PlanningGraphics.FillRound(dc, back, chip, 8);
                Rect label = chip;
                label.Inflate(-8, 0);
                PlanningGraphics.Text(dc, this, card.Tag, meta, MetaSize, text, label);
            }
        }
    }

    private void DrawMore(DrawingContext dc, Lane lane)
    {
        Rect r = lane.MoreButton;
        if (_hoverMore == lane)
        {
            PlanningGraphics.FillRound(dc, HoverColor, r, 3);
        }

        string format = ControlText.Get(lane.More == 1 ? "KanbanBoardDefaultMoreItemText" : "KanbanBoardDefaultMoreItemsText", lane.More == 1 ? MoreItemText : MoreItemsText);
        string text = string.Format(CultureInfo.CurrentCulture, format, lane.More);
        PlanningGraphics.Text(dc, this, text, ModernDraw.Typeface(this), FontSize, MutedColor, r, TextAlignment.Center);
    }

    #endregion

    #region Mouse

    private PlanningScrollBar ScrollBarAt(Point p)
    {
        if (_hScroll.Contains(p))
        {
            return _hScroll;
        }

        foreach (Lane lane in _lanes)
        {
            if (lane.Scroll.Contains(p))
            {
                return lane.Scroll;
            }
        }

        return null;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        EnsureLayout();
        Point p = e.GetPosition(this);
        if (Focusable && !IsKeyboardFocusWithin)
        {
            Focus();
        }

        if (ScrollBarAt(p) is PlanningScrollBar bar)
        {
            _scrollTracking = bar;
            bar.OnMouseDown(p);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        (Lane lane, Card card, bool more) = HitTest(p);
        if (more)
        {
            _pressedMore = lane;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (card is null)
        {
            return;
        }

        e.Handled = true;
        SetFocusCard(card.Record);
        if (e.ClickCount >= 2)
        {
            _pressedRecord = null;
            OnCardDoubleClick(new KanbanCardEventArgs(card.Record, lane.Column));
            return;
        }

        _pressedRecord = card.Record;
        CaptureMouse();
        if (AllowDrag)
        {
            Rect bounds = CardBounds(lane, card);
            _drag = new DragState
            {
                Card = card,
                Source = lane,
                Start = p,
                Location = p,
                Offset = new Point(p.X - bounds.X, p.Y - bounds.Y),
                Size = bounds.Size,
            };
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseMove(p);
            return;
        }

        _hScroll.OnMouseMove(p);
        foreach (Lane lane in _lanes)
        {
            lane.Scroll.OnMouseMove(p);
        }

        if (_drag is not null)
        {
            if (!_drag.Active && (Math.Abs(p.X - _drag.Start.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(p.Y - _drag.Start.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                _drag.Active = true;
                _pressedRecord = null;
                _hoverRecord = null;
                Cursor = Cursors.SizeAll;
            }

            if (_drag.Active)
            {
                _drag.Location = p;
                UpdateDropTarget();
                InvalidateVisual();
            }

            return;
        }

        (Lane hoverLane, Card card, bool more) = HitTest(p);
        object hover = card?.Record;
        Lane hoverMore = more ? hoverLane : null;
        if (!ReferenceEquals(hover, _hoverRecord) || hoverMore != _hoverMore)
        {
            _hoverRecord = hover;
            _hoverMore = hoverMore;
            Cursor = hover is not null || hoverMore is not null ? Cursors.Hand : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseUp();
            _scrollTracking = null;
            ReleaseMouseCapture();
            return;
        }

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        DragState drag = _drag;
        _drag = null;
        if (drag is { Active: true })
        {
            ReleaseMouseCapture();
            Cursor = null;
            object record = drag.Card.Record;
            Lane target = drag.Target;
            int index = drag.Index;
            ArrangeLanes(RenderSize);
            if (target is not null && IsEnabled && AllowDrag)
            {
                MoveCard(record, target.Column, index);
            }

            return;
        }

        ReleaseMouseCapture();
        if (_pressedMore is Lane pressedMore)
        {
            _pressedMore = null;
            (Lane lane, _, bool more) = HitTest(p);
            if (more && lane == pressedMore && IsEnabled)
            {
                expanded.Add(pressedMore.Column);
                InvalidateBoard();
            }

            return;
        }

        object pressed = _pressedRecord;
        _pressedRecord = null;
        if (pressed is not null && IsEnabled)
        {
            (Lane lane, Card card, _) = HitTest(p);
            if (card is not null && ReferenceEquals(card.Record, pressed))
            {
                OnCardClick(new KanbanCardEventArgs(pressed, lane.Column));
            }
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hScroll.OnMouseLeave();
        foreach (Lane lane in _lanes)
        {
            lane.Scroll.OnMouseLeave();
        }

        if (_hoverRecord is not null || _hoverMore is not null)
        {
            _hoverRecord = null;
            _hoverMore = null;
            InvalidateVisual();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _scrollTracking?.Cancel();
        _scrollTracking = null;
        CancelDrag();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        EnsureLayout();
        Point p = e.GetPosition(this);
        Lane lane = _lanes.FirstOrDefault(l => l.Body.Contains(p));
        PlanningScrollBar bar = lane is not null && (Keyboard.Modifiers & ModifierKeys.Shift) == 0 && lane.Scroll.IsNeeded ? lane.Scroll : _hScroll;

        // A notch the board cannot use goes to the scrollable element around it (scroll chaining).
        if (WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, bar.CanScroll(-e.Delta)))
        {
            return;
        }

        bar.OnWheel(e.Delta);
        WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
        e.Handled = true;
    }

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the lane under it vertically and the board
    // horizontally; a pan or a wheel notch the board cannot use goes on to the scrollable element around it.
    private PlanningScrollBar ChainBar(Orientation axis, Point position)
    {
        EnsureLayout();
        return axis == Orientation.Horizontal ? _hScroll : _lanes.FirstOrDefault(l => l.Body.Contains(position))?.Scroll;
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        EnsureLayout();
        if (_hScroll.IsNeeded)
        {
            // The wheel turns sideways where no lane takes it: with one that does, the server tells.
            areas.Add(new WpfNt.Windows.Controls.ScrollArea
            {
                Key = _hScroll,
                Bounds = new Rect(RenderSize),
                Position = new Point(_hScroll.Value, 0),
                Maximum = new Point(_hScroll.MaxValue, 0),
                WheelSideways = _hScroll.SmallChange,
                WheelTurns = !_lanes.Any(l => l.Scroll.IsNeeded),
                Thumbs = [_hScroll.ThumbArea],
                Bars = [_hScroll.DragParts],
            });
        }

        foreach (Lane lane in _lanes)
        {
            if (lane.Scroll.IsNeeded)
            {
                areas.Add(new WpfNt.Windows.Controls.ScrollArea
                {
                    Key = lane.Scroll,
                    Bounds = lane.Body,
                    Position = new Point(0, lane.Scroll.Value),
                    Maximum = new Point(0, lane.Scroll.MaxValue),
                    Wheel = lane.Scroll.SmallChange,
                    Thumbs = [lane.Scroll.ThumbArea],
                    Bars = [lane.Scroll.DragParts],
                });
            }
        }
    }

    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position) =>
        ChainBar(axis, position)?.CanScroll(delta) == true;

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position) =>
        ChainBar(axis, position) is { } bar ? bar.ScrollBy(delta) : delta;

    private void CancelDrag()
    {
        if (_drag is null)
        {
            return;
        }

        bool active = _drag.Active;
        _drag = null;
        Cursor = null;
        if (active)
        {
            ArrangeLanes(RenderSize);
        }
    }

    /// <summary>Finds the lane under the dragged card, scrolls near the edges and computes the destination index.</summary>
    private void UpdateDropTarget()
    {
        DragState drag = _drag;
        Point p = drag.Location;
        Lane previous = drag.Target;
        int previousPosition = drag.Position;
        drag.Target = null;
        Size size = RenderSize;
        if (p.X < AutoScrollMargin)
        {
            _hScroll.Value -= 12;
        }
        else if (p.X > size.Width - AutoScrollMargin)
        {
            _hScroll.Value += 12;
        }

        foreach (Lane lane in _lanes)
        {
            Rect area = Rect.Union(lane.Body, lane.Header);
            if (p.X < area.Left || p.X > area.Right || p.Y < area.Top || p.Y > lane.Bounds.Bottom)
            {
                continue;
            }

            if (!lane.Column.AllowDrop || (lane == drag.Source && !AllowReorder))
            {
                break;
            }

            if (p.Y < lane.Body.Top + AutoScrollMargin)
            {
                lane.Scroll.Value -= 12;
            }
            else if (p.Y > lane.Body.Bottom - AutoScrollMargin)
            {
                lane.Scroll.Value += 12;
            }

            // The insertion position among the other cards (a linear pass: cheap even for thousands of cards).
            int position = 0, others = 0;
            bool found = false;
            foreach (Card card in lane.Cards)
            {
                if (ReferenceEquals(card, drag.Card))
                {
                    continue;
                }

                if (!found && p.Y < lane.Body.Y + card.Top - lane.Scroll.Value + (card.Height / 2))
                {
                    position = others;
                    found = true;
                }

                others++;
            }

            if (!found)
            {
                position = others;
            }

            drag.Target = lane;
            drag.Position = position;
            drag.Index = position < others ? position : lane.Count - (lane == drag.Source ? 1 : 0);
            break;
        }

        if (drag.Target != previous || drag.Position != previousPosition || !drag.Card.Hidden)
        {
            foreach (Lane lane in _lanes)
            {
                ArrangeCards(lane);
            }
        }
    }

    #endregion

    #region Keyboard

    private void SetFocusCard(object record)
    {
        if (ReferenceEquals(_focusRecord, record))
        {
            return;
        }

        _focusRecord = record;
        if (record is not null)
        {
            EnsureCardVisible(record);
        }

        InvalidateVisual();
    }

    private void EnsureCardVisible(object record)
    {
        (Lane lane, Card card) = FindCard(record);
        if (card is null)
        {
            return;
        }

        if (card.Top - lane.Scroll.Value < 0)
        {
            lane.Scroll.Value = card.Top - BodyPadding;
        }
        else if (card.Top + card.Height - lane.Scroll.Value > lane.Body.Height)
        {
            lane.Scroll.Value = card.Top + card.Height + BodyPadding - lane.Body.Height;
        }

        if (lane.Bounds.Left < 0)
        {
            _hScroll.Value += lane.Bounds.Left - StripPadding;
        }
        else if (lane.Bounds.Right > RenderSize.Width)
        {
            _hScroll.Value += lane.Bounds.Right - RenderSize.Width + StripPadding;
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        EnsureLayout();
        _focusRecord ??= _lanes.SelectMany(l => l.Cards).FirstOrDefault()?.Record;
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        EnsureLayout();
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        // Alt+arrows move the focused card (the keyboard equivalent of drag and drop).
        if ((modifiers & ModifierKeys.Alt) != 0 && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            e.Handled = KeyboardMove(key);
            return;
        }

        // Tab moves between the cards like the focusable card widgets of the web control, then leaves the board.
        if (key == Key.Tab && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            List<object> order = _lanes.SelectMany(l => l.Cards).Select(c => c.Record).ToList();
            int i = order.FindIndex(r => ReferenceEquals(r, _focusRecord));
            int next = i + ((modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
            if (i >= 0 && next >= 0 && next < order.Count)
            {
                SetFocusCard(order[next]);
                e.Handled = true;
            }

            return;
        }

        (Lane lane, Card card) = _focusRecord is null ? default : FindCard(_focusRecord);
        switch (key)
        {
            case Key.Enter:
            case Key.Space:
                if (card is not null)
                {
                    OnCardClick(new KanbanCardEventArgs(card.Record, lane.Column));
                    e.Handled = true;
                }

                break;
            case Key.Escape:
                if (_drag is not null)
                {
                    ReleaseMouseCapture();
                    CancelDrag();
                    e.Handled = true;
                }

                break;
            case Key.Up:
            case Key.Down:
                if (card is not null)
                {
                    int i = lane.Cards.IndexOf(card) + (key == Key.Up ? -1 : 1);
                    if (i >= 0 && i < lane.Cards.Count)
                    {
                        SetFocusCard(lane.Cards[i].Record);
                    }
                }
                else
                {
                    FocusFirst();
                }

                e.Handled = true;
                break;
            case Key.Left:
            case Key.Right:
                if (card is not null)
                {
                    int step = key == Key.Right ? 1 : -1;
                    for (int l = lane.Index + step; l >= 0 && l < _lanes.Count; l += step)
                    {
                        if (_lanes[l].Cards.Count > 0)
                        {
                            Card target = _lanes[l].Cards[Math.Min(lane.Cards.IndexOf(card), _lanes[l].Cards.Count - 1)];
                            SetFocusCard(target.Record);
                            break;
                        }
                    }
                }
                else
                {
                    FocusFirst();
                }

                e.Handled = true;
                break;
            case Key.Home:
            case Key.End:
                if (lane is not null && lane.Cards.Count > 0)
                {
                    SetFocusCard((key == Key.Home ? lane.Cards[0] : lane.Cards[^1]).Record);
                }

                e.Handled = true;
                break;
        }
    }

    private void FocusFirst()
    {
        if (_lanes.SelectMany(l => l.Cards).FirstOrDefault() is Card first)
        {
            SetFocusCard(first.Record);
        }
    }

    private bool KeyboardMove(Key key)
    {
        if (!IsEnabled || !AllowDrag || _focusRecord is null)
        {
            return false;
        }

        EnsureLayout();
        (Lane lane, Card card) = FindCard(_focusRecord);
        if (card is null)
        {
            return false;
        }

        Lane destination;
        int index;
        if (key is Key.Left or Key.Right)
        {
            int target = lane.Index + ((key == Key.Right ? 1 : -1) * (FlowDirection == FlowDirection.RightToLeft ? -1 : 1));
            if (target < 0 || target >= _lanes.Count || !_lanes[target].Column.AllowDrop)
            {
                return true;
            }

            destination = _lanes[target];
            index = destination.Count;
        }
        else
        {
            if (!AllowReorder)
            {
                return true;
            }

            destination = lane;
            index = card.Index + (key == Key.Down ? 1 : -1);
            if (index < 0 || index >= lane.Count)
            {
                return true;
            }
        }

        object record = card.Record;
        MoveCard(record, destination.Column, index);
        EnsureLayout();
        EnsureCardVisible(record);
        InvalidateVisual();
        return true;
    }

    #endregion
}
