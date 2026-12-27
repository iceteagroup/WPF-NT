// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the Stepper: the layout and look of wisej.web.Stepper.js / Stepper.mixin.theme, drawn in OnRender.
// Titles and descriptions stay on one line and are cut with an ellipsis on narrow widths (never wrapped mid-word).
public partial class Stepper
{
    private const double MarkerSize = 26;
    private const double HeaderInset = 4; // 3 pixels of padding + the 1 pixel focus border
    private const double Gap = 8;

    private sealed class StepView
    {
        public Step Step { get; init; }

        public int Index { get; init; }

        public StepState State { get; init; }

        public bool Clickable { get; init; }

        public bool Last { get; init; }

        public bool Numbers { get; init; }

        public Rect Item { get; set; }

        public Rect Header { get; set; }

        public Rect Bar { get; set; } = Rect.Empty;

        public Rect Marker { get; set; } = Rect.Empty;

        public Rect Title { get; set; } = Rect.Empty;

        public Rect Description { get; set; } = Rect.Empty;

        public Rect Connector { get; set; } = Rect.Empty;
    }

    private readonly List<StepView> _views = new();

    internal override double DefaultWidth => 520;

    // ---------------------------------------------------------------------------------------------------------
    // Colors (Stepper.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    internal Color PrimaryColor => ThemeColor("Stepper.Primary", "#4F46E5", "#6366F1");

    internal Color SuccessColor => ThemeColor("Stepper.Success", "#00AE60", "#10B981");

    internal Color ErrorColor => ThemeColor("Stepper.Error", "#EF3340", "#EF4444");

    /// <summary>The number, check or icon on a filled marker.</summary>
    internal Color MarkerTextColor => ThemeColor("Stepper.MarkerText", "#FFFFFF", "#FFFFFF");

    internal Color MutedColor => ThemeColor("Stepper.Muted", "#8996AE", "#94A3B8");

    internal Color TrackColor => ThemeColor("Stepper.Track", "#DFE4ED", "#3B4256");

    internal Color TextColor => ThemeColor("Stepper.Text", "#14213A", "#E5E9F2");

    private Color StateColor(StepState state) => state switch
    {
        StepState.Active => PrimaryColor,
        StepState.Completed => SuccessColor,
        StepState.Error => ErrorColor,
        _ => TrackColor,
    };

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    internal override double LayoutContent(double width)
    {
        _views.Clear();
        bool bars = Appearance == StepperAppearance.Bars;
        bool vertical = Orientation == Orientation.Vertical;
        bool rtl = FlowDirection == FlowDirection.RightToLeft && false; // WPF mirrors the rendering itself.
        int count = Steps.Count;
        int active = ActiveIndex;
        for (int i = 0; i < count; i++)
        {
            Step step = Steps[i];
            _views.Add(new StepView
            {
                Step = step,
                Index = i,
                State = i == active ? StepState.Active : step.State,
                Clickable = AllowStepClick && CanNavigate(i),
                Last = i == count - 1,
                Numbers = Appearance == StepperAppearance.Numbers,
            });
        }

        double contentHeight = 0;
        if (vertical)
        {
            double y = 0;
            foreach (StepView view in _views)
            {
                double itemTop = y;
                double headerHeight = LayoutHeader(view, new Rect(0, y, width, 0), bars, rtl, horizontalConnector: false);
                y += headerHeight;
                if (!bars && !view.Last)
                {
                    double x = HeaderInset + (MarkerSize / 2) - 1;
                    view.Connector = new Rect(x, y + 4, 2, 20);
                    y += 4 + 20;
                }

                view.Item = new Rect(0, itemTop, width, y - itemTop);
                y += 4;
            }

            contentHeight = Math.Max(0, y - 4);
        }
        else
        {
            double itemWidth = count == 0 ? 0 : Math.Max(1, (width - (Gap * (count - 1))) / count);
            for (int i = 0; i < count; i++)
            {
                StepView view = _views[i];
                double x = Math.Round(i * (itemWidth + Gap));
                double y = 0;
                if (bars)
                {
                    view.Bar = new Rect(x, 0, itemWidth, 4);
                    y = 4 + 6;
                }

                double headerHeight = LayoutHeader(view, new Rect(x, y, itemWidth, 0), bars, rtl, horizontalConnector: !bars && !view.Last);
                view.Item = new Rect(x, 0, itemWidth, y + headerHeight);
                contentHeight = Math.Max(contentHeight, view.Item.Bottom);
            }
        }

        foreach (StepView view in _views)
        {
            int index = view.Index;
            AddPart(view.Step, view.Header, view.Clickable ? () => ProcessStepClick(index) : null, enabled: view.Clickable, radius: 3);
        }

        return contentHeight;
    }

    /// <summary>Lays out the header (marker, title, description, connector) at the top of <paramref name="bounds"/>.</summary>
    private double LayoutHeader(StepView view, Rect bounds, bool bars, bool rtl, bool horizontalConnector)
    {
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        Rect inner = new(bounds.X + HeaderInset, bounds.Y + HeaderInset, Math.Max(0, bounds.Width - (HeaderInset * 2)), 0);
        double line = Math.Ceiling(WorkflowDraw.LineHeight(this, font, size));
        double rowHeight;
        if (bars)
        {
            rowHeight = line;
            view.Title = new Rect(inner.X, inner.Y, inner.Width, line);
        }
        else
        {
            // Columns: marker | title | connector (flex). The description spans the title and connector columns.
            double available = Math.Max(0, inner.Width - MarkerSize - Gap - (horizontalConnector ? Gap + 16 : 0));
            double titleWidth = Math.Min(available, WorkflowDraw.Measure(this, view.Step.Text, font, size).Width + 1);
            rowHeight = Math.Max(MarkerSize, line);
            double markerX = rtl ? inner.Right - MarkerSize : inner.X;
            view.Marker = new Rect(markerX, inner.Y, MarkerSize, MarkerSize);
            double titleX = rtl ? markerX - Gap - titleWidth : markerX + MarkerSize + Gap;
            view.Title = new Rect(titleX, inner.Y + ((rowHeight - line) / 2), Math.Max(0, titleWidth), line);
            if (horizontalConnector)
            {
                double start = rtl ? inner.X : view.Title.Right + Gap;
                double end = rtl ? view.Title.Left - Gap : inner.Right;
                view.Connector = new Rect(start, inner.Y + Math.Floor(rowHeight / 2) - 1, Math.Max(0, end - start), 2);
            }
        }

        double height = rowHeight;
        if (!string.IsNullOrEmpty(view.Step.Description))
        {
            double descriptionX = bars ? inner.X : rtl ? inner.X : inner.X + MarkerSize + Gap;
            double descriptionWidth = bars ? inner.Width : Math.Max(1, inner.Width - MarkerSize - Gap);
            view.Description = new Rect(descriptionX, inner.Y + rowHeight + 4, descriptionWidth, line);
            height += 4 + line;
        }

        view.Header = new Rect(bounds.X, bounds.Y, bounds.Width, height + (HeaderInset * 2));
        return view.Header.Height;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        bool bars = Appearance == StepperAppearance.Bars;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        foreach (StepView view in _views)
        {
            Color state = StateColor(view.State);
            if (bars)
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Fade(state, enabled), view.Bar, 2);
            }
            else
            {
                RenderMarker(dc, view, enabled);
                if (!view.Connector.IsEmpty && view.Connector.Width > 0)
                {
                    WorkflowDraw.Fill(dc, WorkflowDraw.Fade(state, enabled), view.Connector, 1);
                }
            }

            if (IsHot(view.Step) && view.Clickable)
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(PrimaryColor, IsPressed(view.Step) ? 0.14 : 0.07), view.Header, 3);
            }

            Color titleColor = view.State == StepState.Pending ? MutedColor : TextColor;
            if (!view.Title.IsEmpty)
            {
                WorkflowDraw.Text(dc, this, view.Step.Text, font, size, view.Title, WorkflowDraw.Fade(titleColor, enabled));
            }

            if (!view.Description.IsEmpty)
            {
                WorkflowDraw.Text(dc, this, view.Step.Description, font, size, view.Description, WorkflowDraw.Fade(MutedColor, enabled));
            }

            if (IsFocused(view.Step))
            {
                WorkflowDraw.Stroke(dc, PrimaryColor, view.Header, 3, 1);
            }
        }
    }

    private void RenderMarker(DrawingContext dc, StepView view, bool enabled)
    {
        Rect marker = view.Marker;
        Color fill = view.State switch
        {
            StepState.Active => PrimaryColor,
            StepState.Completed => SuccessColor,
            StepState.Error => ErrorColor,
            StepState.Skipped => TrackColor,
            _ => Colors.Transparent,
        };
        Color border = view.State switch
        {
            StepState.Active => PrimaryColor,
            StepState.Completed => SuccessColor,
            StepState.Error => ErrorColor,
            _ => TrackColor,
        };
        Color text = view.State is StepState.Pending or StepState.Skipped ? MutedColor : MarkerTextColor;
        WorkflowDraw.Circle(dc, WorkflowDraw.Fade(fill, enabled), marker);
        WorkflowDraw.Ring(dc, WorkflowDraw.Fade(border, enabled), marker, 2);
        text = WorkflowDraw.Fade(text, enabled);
        Rect glyph = marker;
        glyph.Inflate(-7, -7);
        Rect iconBounds = marker;
        iconBounds.Inflate(-5, -5);
        if (WorkflowDraw.DrawIcon(dc, view.Step.Icon, iconBounds, text, this))
        {
            return;
        }

        switch (view.State)
        {
            case StepState.Completed:
                if (ModernDraw.PushUnmirror(dc, this, glyph))
                {
                    WorkflowDraw.Check(dc, text, glyph, 1.8);
                    dc.Pop();
                }
                else
                {
                    WorkflowDraw.Check(dc, text, glyph, 1.8);
                }

                break;
            case StepState.Error:
                WorkflowDraw.Exclamation(dc, text, glyph, 2);
                break;
            case StepState.Skipped:
                WorkflowDraw.Dash(dc, text, glyph, 2);
                break;
            default:
                // Numbers: the 1-based index; Dots: an empty circle.
                if (view.Numbers)
                {
                    WorkflowDraw.Text(dc, this, (view.Index + 1).ToString(CultureInfo.CurrentCulture), WorkflowDraw.Font(this), 12, marker, text, WorkflowText.Center);
                }

                break;
        }
    }

    /// <summary>The header bounds of a step in control coordinates (tests, accessibility).</summary>
    internal Rect GetStepBounds(int index)
    {
        EnsureLayout();
        return ToControl(_views[index].Header);
    }
}
