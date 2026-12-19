// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the ActivityTimeline (the Wisej Timeline): the layout and look of wisej.web.Timeline.js / Timeline.mixin.theme, drawn in OnRender.
// Hosted content elements are visual children placed in their rows.
public partial class ActivityTimeline
{
    private const double TimeWidth = 64;
    private const double LaneWidth = 20;
    private const double RowGap = 10;

    private sealed class RowView
    {
        public TimelineItem Item { get; init; }

        public string Heading { get; init; }

        public Rect HeadingBounds { get; set; } = Rect.Empty;

        public string Time { get; init; } = string.Empty;

        public Rect TimeBounds { get; set; } = Rect.Empty;

        public Rect Lane { get; set; }

        public Rect Header { get; set; }

        public Rect Title { get; set; }

        public Rect Description { get; set; } = Rect.Empty;

        public Rect Content { get; set; } = Rect.Empty;

        public bool Before { get; init; }

        public bool After { get; init; }
    }

    private static readonly object s_loadMoreKey = new();

    private readonly List<RowView> _rows = new();
    private Rect _loadMore = Rect.Empty;

    internal override double DefaultWidth => 420;

    // ---------------------------------------------------------------------------------------------------------
    // Colors (Timeline.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    private Color ConnectorColor => ThemeColor("Timeline.Connector", "#E0E4EE", "#3B4256");

    private Color TimeColor => ThemeColor("Timeline.Time", "#8190AC", "#8D99B3");

    private Color DetailColor => ThemeColor("Timeline.Detail", "#61718E", "#A3AEC4");

    private Color TitleColor => ThemeColor("Timeline.Title", "#14213A", "#E5E9F2");

    internal Color ToneColor(TimelineTone tone) => tone switch
    {
        TimelineTone.Neutral => ThemeColor("Timeline.Neutral", "#94A3B8", "#94A3B8"),
        TimelineTone.Success => ThemeColor("Timeline.Success", "#00AA60", "#10B981"),
        TimelineTone.Warning => ThemeColor("Timeline.Warning", "#F59A23", "#FBBF24"),
        TimelineTone.Danger => ThemeColor("Timeline.Danger", "#EF3340", "#EF4444"),
        _ => ThemeColor("Timeline.Primary", "#4F46E5", "#6366F1"),
    };

    private Color FocusColor => ThemeColor("Timeline.Primary", "#4F46E5", "#6366F1");

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    internal override double LayoutContent(double width)
    {
        _rows.Clear();
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        bool grouping = Grouping == TimelineGrouping.ByDay;
        TimelineItem[] items = Items.Take(MaxItems).ToArray();
        double y = 0;
        for (int i = 0; i < items.Length; i++)
        {
            TimelineItem item = items[i];
            string day = DayOf(item);
            bool heading = grouping && (i == 0 || DayOf(items[i - 1]) != day);
            var row = new RowView
            {
                Item = item,
                Heading = heading ? item.Time?.ToString("D", CultureInfo.CurrentCulture) ?? "—" : null,
                Time = item.Time?.ToString(TimeFormat, CultureInfo.CurrentCulture) ?? string.Empty,
                Before = i > 0 && (!grouping || DayOf(items[i - 1]) == day),
                After = i < items.Length - 1 && (!grouping || DayOf(items[i + 1]) == day),
            };

            if (heading)
            {
                double h = WorkflowDraw.Measure(this, row.Heading, font, size, width).Height;
                row.HeadingBounds = new Rect(0, y + (i == 0 ? 0 : 10), width, h);
                y += (i == 0 ? 0 : 10) + h + 12;
            }

            double x = 0;
            double top = y;
            if (TimePosition == TimelineTimePosition.Left)
            {
                double h = WorkflowDraw.Measure(this, row.Time, font, size, TimeWidth).Height;
                row.TimeBounds = new Rect(x, top, TimeWidth, h);
                x += TimeWidth + RowGap;
            }

            double laneX = x;
            x += LaneWidth + RowGap;
            double bodyWidth = Math.Max(1, width - x);

            // Header: (inline time) title, description; VBox(2) with a 1 pixel focus border.
            double hy = top + 1;
            if (TimePosition == TimelineTimePosition.Inline && row.Time.Length > 0)
            {
                double h = WorkflowDraw.Measure(this, row.Time, font, size, Math.Max(1, bodyWidth - 2)).Height;
                row.TimeBounds = new Rect(x + 1, hy, Math.Max(0, bodyWidth - 2), h);
                hy += h + 2;
            }

            double titleHeight = WorkflowDraw.Measure(this, item.Title, font, size, Math.Max(1, bodyWidth - 2)).Height;
            row.Title = new Rect(x + 1, hy, Math.Max(0, bodyWidth - 2), titleHeight);
            hy += titleHeight;
            if (item.Description.Length > 0)
            {
                double h = WorkflowDraw.Measure(this, item.Description, font, size, Math.Max(1, bodyWidth - 2)).Height;
                row.Description = new Rect(x + 1, hy + 2, Math.Max(0, bodyWidth - 2), h);
                hy += 2 + h;
            }

            row.Header = new Rect(x, top, bodyWidth, hy + 1 - top);
            double by = hy + 1;
            if (item.Content is { } content)
            {
                // Content keeps its desired width unless it stretches horizontally, like a stretched web widget.
                Size desired = content.DesiredSize;
                bool stretch = content is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Stretch } fe && double.IsNaN(fe.Width);
                double h = Math.Max(0, desired.Height);
                row.Content = new Rect(x, by + 6, stretch ? bodyWidth : Math.Min(bodyWidth, desired.Width), h);
                by += 6 + h;
            }

            double bottom = Math.Max(by + 24, row.TimeBounds.IsEmpty ? 0 : row.TimeBounds.Bottom + 24);
            row.Lane = new Rect(laneX, top, LaneWidth, bottom - top);
            y = bottom;
            _rows.Add(row);
            TimelineItem target = item;
            AddPart(item, row.Header, () => ProcessItemClick(target), radius: 3);
        }

        _loadMore = Rect.Empty;
        if (HasMoreItems)
        {
            string text = ControlText.Get("TimelineDefaultLoadMoreText", LoadMoreText);
            Size textSize = WorkflowDraw.Measure(this, text, font, size);
            double w = Math.Min(width, textSize.Width + 24);
            _loadMore = new Rect(Math.Round((width - w) / 2), y + 8, w, Math.Max(28, textSize.Height + 10));
            y = _loadMore.Bottom + 8;
            AddPart(s_loadMoreKey, _loadMore, ProcessLoadMore, radius: 4);
        }

        return Math.Max(0, y - (HasMoreItems ? 0 : 24));

        static string DayOf(TimelineItem item) => item.Time?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    internal override void ArrangeHostedElements()
    {
        foreach (UIElement element in Hosted)
        {
            RowView row = _rows.Find(r => ReferenceEquals(r.Item.Content, element));
            if (row is null || row.Content.IsEmpty)
            {
                // Content beyond MaxItems (or of removed rows) is hidden.
                element.Arrange(new Rect(-10000, -10000, 0, 0));
                continue;
            }

            ArrangeHosted(element, row.Content);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        Color background = (Background as SolidColorBrush)?.Color is { A: 255 } solid ? solid : ResolveBackground();
        foreach (RowView row in _rows)
        {
            if (row.Heading is not null)
            {
                WorkflowDraw.Text(dc, this, row.Heading, WorkflowDraw.Font(this, bold: true), size, row.HeadingBounds, WorkflowDraw.Fade(DetailColor, enabled), WorkflowText.Wrap);
            }

            if (TimePosition != TimelineTimePosition.Hidden && row.Time.Length > 0)
            {
                WorkflowDraw.Text(dc, this, row.Time, font, size, row.TimeBounds, WorkflowDraw.Fade(TimeColor, enabled), WorkflowText.Wrap);
            }

            // Lane: connector (x 9, 2 wide), then the dot (10x10 at 5,3) or the icon (16x16 at 2,0).
            Rect lane = row.Lane;
            double dotY = lane.Y + Math.Max(0, (WorkflowDraw.LineHeight(this, font, size) - 10) / 2) - 1;
            if (ShowConnector && (row.Before || row.After))
            {
                double top = row.Before ? lane.Top : dotY + 5;
                double bottom = row.After ? lane.Bottom : dotY + 5;
                dc.DrawRectangle(WorkflowDraw.B(WorkflowDraw.Fade(ConnectorColor, enabled)), null, new Rect(lane.X + 9.5, top, 1.5, Math.Max(0, bottom - top)));
            }

            Color tone = WorkflowDraw.Fade(ToneColor(row.Item.Tone), enabled);
            if (!WorkflowDraw.DrawIcon(dc, row.Item.Icon, new Rect(lane.X + 2, dotY - 3, 16, 16), tone, this))
            {
                // A ring of the background color separates the dot from the connector.
                WorkflowDraw.Circle(dc, background, new Rect(lane.X + 3, dotY - 2, 14, 14));
                WorkflowDraw.Circle(dc, tone, new Rect(lane.X + 5.5, dotY + 0.5, 9, 9));
            }

            if (IsHot(row.Item))
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(FocusColor, IsPressed(row.Item) ? 0.12 : 0.06), row.Header, 3);
            }

            WorkflowDraw.Text(dc, this, row.Item.Title, font, size, row.Title, WorkflowDraw.Fade(TitleColor, enabled), WorkflowText.Wrap);
            if (!row.Description.IsEmpty)
            {
                WorkflowDraw.Text(dc, this, row.Item.Description, font, size, row.Description, WorkflowDraw.Fade(DetailColor, enabled), WorkflowText.Wrap);
            }

            if (IsFocused(row.Item))
            {
                WorkflowDraw.Stroke(dc, FocusColor, row.Header, 3, 1);
            }
        }

        if (!_loadMore.IsEmpty)
        {
            WorkflowDraw.Button(dc, this, _loadMore, ControlText.Get("TimelineDefaultLoadMoreText", LoadMoreText), font, size,
                enabled, IsHot(s_loadMoreKey), IsPressed(s_loadMoreKey), IsFocused(s_loadMoreKey), FocusColor);
        }
    }

    /// <summary>The color behind the control (for the dot's separating ring).</summary>
    private Color ResolveBackground()
    {
        for (DependencyObject d = VisualTreeHelper.GetParent(this); d is not null; d = VisualTreeHelper.GetParent(d))
        {
            Brush brush = d switch
            {
                Panel p => p.Background,
                Border b => b.Background,
                Control c => c.Background,
                _ => null,
            };
            if (brush is SolidColorBrush { Color.A: 255 } solid)
            {
                return solid.Color;
            }
        }

        return IsDark ? Color.FromRgb(0x1E, 0x20, 0x26) : Colors.White;
    }

    /// <summary>The header bounds of a displayed item in control coordinates (tests, accessibility).</summary>
    internal Rect GetItemBounds(int index)
    {
        EnsureLayout();
        return ToControl(_rows[index].Header);
    }

    /// <summary>The bounds of the "Load more" button in control coordinates, empty when hidden.</summary>
    internal Rect GetLoadMoreBounds()
    {
        EnsureLayout();
        return ToControl(_loadMore);
    }
}
