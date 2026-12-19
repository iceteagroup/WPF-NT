// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Drawing helpers shared by the modern controls (DrawingContext): rounded shapes, text with alignment and ellipsis,
/// and pens. Group-specific helpers go in <c>Common/&lt;Group&gt;*.cs</c>.
/// </summary>
internal static class ModernDraw
{
    /// <summary>Fills and/or strokes a rectangle with uniform corner radius (pixel-aligned for odd pen widths).</summary>
    internal static void RoundedRect(DrawingContext dc, Brush fill, Pen stroke, Rect rect, double radius)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        if (stroke is not null)
        {
            double half = stroke.Thickness / 2;
            rect = new Rect(rect.X + half, rect.Y + half, Math.Max(0, rect.Width - stroke.Thickness), Math.Max(0, rect.Height - stroke.Thickness));
        }

        radius = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        dc.DrawRoundedRectangle(fill, stroke, rect, radius, radius);
    }

    /// <summary>A rectangle geometry with individual corner radii (top-left, top-right, bottom-right, bottom-left).</summary>
    internal static Geometry RoundedRect(Rect r, double tl, double tr, double br, double bl)
    {
        double max = Math.Min(r.Width, r.Height) / 2;
        tl = Math.Min(tl, max);
        tr = Math.Min(tr, max);
        br = Math.Min(br, max);
        bl = Math.Min(bl, max);
        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(new Point(r.Left + tl, r.Top), true, true);
            c.LineTo(new Point(r.Right - tr, r.Top), true, false);
            if (tr > 0)
            {
                c.ArcTo(new Point(r.Right, r.Top + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, true, false);
            }

            c.LineTo(new Point(r.Right, r.Bottom - br), true, false);
            if (br > 0)
            {
                c.ArcTo(new Point(r.Right - br, r.Bottom), new Size(br, br), 0, false, SweepDirection.Clockwise, true, false);
            }

            c.LineTo(new Point(r.Left + bl, r.Bottom), true, false);
            if (bl > 0)
            {
                c.ArcTo(new Point(r.Left, r.Bottom - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, true, false);
            }

            c.LineTo(new Point(r.Left, r.Top + tl), true, false);
            if (tl > 0)
            {
                c.ArcTo(new Point(r.Left + tl, r.Top), new Size(tl, tl), 0, false, SweepDirection.Clockwise, true, false);
            }
        }

        g.Freeze();
        return g;
    }

    /// <summary>A frozen pen.</summary>
    internal static Pen Pen(Brush brush, double thickness, PenLineCap cap = PenLineCap.Flat, DoubleCollection dashes = null)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        if (dashes is not null)
        {
            pen.DashStyle = new DashStyle(dashes, 0);
        }

        pen.Freeze();
        return pen;
    }

    /// <summary>The typeface of a control (its FontFamily, FontStyle, FontWeight, FontStretch) with another weight.</summary>
    internal static Typeface Typeface(Control control, FontWeight? weight = null) =>
        new(control.FontFamily, control.FontStyle, weight ?? control.FontWeight, control.FontStretch);

    /// <summary>Whether a visual draws in a mirrored (right-to-left) coordinate space.</summary>
    internal static bool IsMirrored(Visual visual) => visual is FrameworkElement { FlowDirection: FlowDirection.RightToLeft };

    /// <summary>
    /// The paragraph direction of a text the modern controls draw: right to left when its first strong character is
    /// right to left (Hebrew, Arabic and the other right-to-left scripts), otherwise left to right (UAX #9 rules P2
    /// and P3). Mixed text is then ordered by the bidi algorithm for its own reading direction in elements of either
    /// flow direction: a Hebrew label reads right to left with its numbers and punctuation in place, and English data
    /// in a right-to-left layout keeps its punctuation at its end. The element's FlowDirection decides the alignment
    /// (see <see cref="DrawText"/>).
    /// </summary>
    internal static FlowDirection TextDirection(string text)
    {
        foreach (char c in text ?? string.Empty)
        {
            if (c is '\u200F' or (>= '\u0590' and < '\u0900') or (>= '\uFB1D' and < '\uFE00') or (>= '\uFE70' and < '\uFF00'))
            {
                if (c == '\u200F' || char.IsLetter(c))
                {
                    return FlowDirection.RightToLeft;
                }
            }
            else if (c == '\u200E' || char.IsLetter(c))
            {
                return FlowDirection.LeftToRight;
            }
        }

        return FlowDirection.LeftToRight;
    }

    /// <summary>
    /// Draws formatted text at <paramref name="origin"/> so that it reads correctly and starts at the element's start
    /// edge. In a right-to-left element WPF mirrors the drawing, so the text is drawn mirrored back around its own
    /// extent (the line for single-line text, the MaxTextWidth box for wrapped text) and keeps its logical position:
    /// start-aligned text appears at the right edge of its box. A right-to-left paragraph (<see cref="TextDirection"/>)
    /// starts at the right edge of its box: in a left-to-right element its Left and Right alignment swap, as a
    /// left-to-right paragraph's do in a right-to-left element.
    /// </summary>
    internal static void DrawText(DrawingContext dc, Visual visual, FormattedText ft, Point origin)
    {
        bool mirrored = IsMirrored(visual);
        bool rightToLeft = ft.FlowDirection == FlowDirection.RightToLeft;
        if (!mirrored && !rightToLeft)
        {
            dc.DrawText(ft, origin);
            return;
        }

        TextAlignment alignment = ft.TextAlignment;
        double left, right;
        if (ft.MaxTextWidth > 0)
        {
            left = origin.X;
            right = origin.X + ft.MaxTextWidth;
            if (mirrored != rightToLeft)
            {
                ft.TextAlignment = alignment switch
                {
                    TextAlignment.Left => TextAlignment.Right,
                    TextAlignment.Right => TextAlignment.Left,
                    _ => alignment,
                };
            }
        }
        else
        {
            double w = ft.WidthIncludingTrailingWhitespace;
            left = alignment switch
            {
                TextAlignment.Right => origin.X - w,
                TextAlignment.Center => origin.X - (w / 2),
                _ => origin.X,
            };
            right = left + w;
            if (rightToLeft)
            {
                // Without a paragraph width a right-to-left line ends at the origin (it extends to the left of it).
                ft.TextAlignment = TextAlignment.Left;
                origin.X = right;
            }
        }

        if (mirrored)
        {
            dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, left + right, 0));
        }

        dc.DrawText(ft, origin);
        if (mirrored)
        {
            dc.Pop();
        }

        ft.TextAlignment = alignment;
    }

    /// <summary>
    /// In a right-to-left element, mirrors the drawing back inside <paramref name="bounds"/> (icons, check marks and
    /// other symbols whose meaning does not follow the reading direction) and returns true: the caller pops it.
    /// </summary>
    internal static bool PushUnmirror(DrawingContext dc, Visual visual, Rect bounds)
    {
        if (!IsMirrored(visual) || bounds.IsEmpty)
        {
            return false;
        }

        dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, bounds.Left + bounds.Right, 0));
        return true;
    }

    /// <summary>Formats single-line or wrapped text. <paramref name="maxWidth"/> &gt; 0 trims with an ellipsis (single line) or wraps.</summary>
    internal static FormattedText Text(Visual visual, string text, Typeface typeface, double size, Brush brush, double maxWidth = 0, bool wrap = false, TextAlignment alignment = TextAlignment.Left, int maxLines = 0)
    {
        var ft = new FormattedText(text ?? string.Empty, CultureInfo.CurrentUICulture, TextDirection(text), typeface, Math.Max(1, size), brush, VisualTreeHelper.GetDpi(visual).PixelsPerDip)
        {
            TextAlignment = alignment,
        };
        if (maxWidth > 0)
        {
            ft.MaxTextWidth = maxWidth;
            if (!wrap)
            {
                ft.MaxLineCount = 1;
                ft.Trimming = TextTrimming.CharacterEllipsis;
            }
            else if (maxLines > 0)
            {
                ft.MaxLineCount = maxLines;
                ft.Trimming = TextTrimming.WordEllipsis;
            }
        }

        return ft;
    }

    /// <summary>
    /// Draws a single line of text in <paramref name="bounds"/>, ellipsized to its width, aligned horizontally and
    /// centered vertically. Returns the drawn width.
    /// </summary>
    internal static double TextLine(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Brush brush, Rect bounds, TextAlignment alignment = TextAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0)
        {
            return 0;
        }

        FormattedText ft = Line(visual, text, typeface, size, brush);
        if (ft.WidthIncludingTrailingWhitespace > bounds.Width)
        {
            ft = Ellipsize(visual, text, typeface, size, brush, bounds.Width);
        }

        double w = ft.WidthIncludingTrailingWhitespace;
        double x = alignment switch
        {
            TextAlignment.Center => bounds.Left + ((bounds.Width - w) / 2),
            TextAlignment.Right => bounds.Right - w,
            _ => bounds.Left,
        };
        DrawText(dc, visual, ft, new Point(x, bounds.Top + ((bounds.Height - ft.Height) / 2)));
        return w;
    }

    /// <summary>Text cut to fit <paramref name="maxWidth"/> with a trailing ellipsis (never wraps mid-word).</summary>
    internal static FormattedText Ellipsize(Visual visual, string text, Typeface typeface, double size, Brush brush, double maxWidth)
    {
        FormattedText ft = Line(visual, text, typeface, size, brush);
        if (ft.WidthIncludingTrailingWhitespace <= maxWidth)
        {
            return ft;
        }

        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Line(visual, text.Substring(0, mid).TrimEnd() + "…", typeface, size, brush).WidthIncludingTrailingWhitespace <= maxWidth)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return Line(visual, lo == 0 ? "…" : text.Substring(0, lo).TrimEnd() + "…", typeface, size, brush);
    }

    /// <summary>Measures single-line text.</summary>
    internal static Size Measure(Visual visual, string text, Typeface typeface, double size)
    {
        FormattedText ft = Line(visual, text, typeface, size, Brushes.Black);
        return new Size(ft.WidthIncludingTrailingWhitespace, ft.Height);
    }

    /// <summary>
    /// A single line of text (<see cref="Text"/> without a width), formatted once per thread for the same text, font,
    /// size, color, DPI and culture: cells and labels render again on every resize step and ellipsize by measuring
    /// prefixes, and formatting text is most of their layout. Callers here only read and draw it (<see cref="DrawText"/>
    /// restores what it changes).
    /// </summary>
    private static FormattedText Line(Visual visual, string text, Typeface typeface, double size, Brush brush)
    {
        double pixelsPerDip = VisualTreeHelper.GetDpi(visual).PixelsPerDip;
        object color = brush is SolidColorBrush { IsFrozen: true } solid ? solid.Color : brush;
        var key = new LineKey(text ?? string.Empty, typeface, size, color, pixelsPerDip, CultureInfo.CurrentUICulture);
        Dictionary<LineKey, FormattedText> lines = s_lines ??= new Dictionary<LineKey, FormattedText>();
        if (lines.TryGetValue(key, out FormattedText ft))
        {
            return ft;
        }

        if (lines.Count >= 4096)
        {
            lines.Clear();
        }

        ft = Text(visual, text, typeface, size, brush);
        lines[key] = ft;
        return ft;
    }

    private readonly record struct LineKey(string Text, Typeface Typeface, double Size, object Color, double PixelsPerDip, CultureInfo Culture);

    [ThreadStatic]
    private static Dictionary<LineKey, FormattedText> s_lines;

    /// <summary>Pushes a clip intersected with the current one (WPF clips always intersect; never replace a parent's clip).</summary>
    internal static void PushClip(DrawingContext dc, Rect rect) => dc.PushClip(new RectangleGeometry(rect));

    /// <summary>Snaps a coordinate to the pixel grid (for 1px lines: add 0.5).</summary>
    internal static double Snap(double value) => Math.Round(value);
}
