// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Drawing helpers shared by the Planning controls (KanbanBoard, GanttView, SchedulerView, OrgChart, MapView):
/// rounded shapes, color blending, cached pens, single-line text, initials, soft shadows and the detail fonts.
/// </summary>
internal static class PlanningGraphics
{
    private static readonly ConcurrentDictionary<(uint Color, double Width, int Dash), Pen> s_pens = new();
    private static FontFamily s_mono;

    /// <summary>A shared frozen brush.</summary>
    internal static SolidColorBrush Brush(Color color) => ModernTheme.Brush(color);

    /// <summary>A shared frozen pen (<paramref name="dash"/>: 0 solid, 1 dashed, 2 dotted).</summary>
    internal static Pen Pen(Color color, double width = 1, int dash = 0)
    {
        uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        return s_pens.GetOrAdd((key, width, dash), static (k, c) =>
        {
            var pen = new Pen(ModernTheme.Brush(c), k.Width) { LineJoin = PenLineJoin.Round };
            if (k.Dash == 1)
            {
                pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);
            }
            else if (k.Dash == 2)
            {
                pen.DashStyle = new DashStyle(new double[] { 1, 2 }, 0);
            }

            pen.Freeze();
            return pen;
        }, color);
    }

    /// <summary>Fills a rounded rectangle.</summary>
    internal static void FillRound(DrawingContext dc, Color color, Rect r, double radius)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        radius = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        dc.DrawRoundedRectangle(Brush(color), null, r, radius, radius);
    }

    /// <summary>Strokes a rounded rectangle inside <paramref name="r"/> (the pen is centered half its width in).</summary>
    internal static void DrawRound(DrawingContext dc, Color color, double width, Rect r, double radius, int dash = 0)
    {
        if (color.A == 0 || r.Width <= width || r.Height <= width)
        {
            return;
        }

        Rect inner = new(r.X + (width / 2), r.Y + (width / 2), r.Width - width, r.Height - width);
        radius = Math.Max(0, Math.Min(radius - (width / 2), Math.Min(inner.Width, inner.Height) / 2));
        dc.DrawRoundedRectangle(null, Pen(color, width, dash), inner, radius, radius);
    }

    /// <summary>Fills a rectangle.</summary>
    internal static void Fill(DrawingContext dc, Color color, Rect r)
    {
        if (color.A != 0 && r.Width > 0 && r.Height > 0)
        {
            dc.DrawRectangle(Brush(color), null, r);
        }
    }

    /// <summary>Fills a circle.</summary>
    internal static void FillCircle(DrawingContext dc, Color color, Point center, double radius)
    {
        if (color.A != 0 && radius > 0)
        {
            dc.DrawEllipse(Brush(color), null, center, radius, radius);
        }
    }

    /// <summary>Draws a line.</summary>
    internal static void Line(DrawingContext dc, Color color, double width, double x1, double y1, double x2, double y2, int dash = 0)
    {
        if (color.A != 0)
        {
            dc.DrawLine(Pen(color, width, dash), new Point(x1, y1), new Point(x2, y2));
        }
    }

    /// <summary>A crisp horizontal 1px line at the pixel row <paramref name="y"/> (integer).</summary>
    internal static void HLine(DrawingContext dc, Color color, double x1, double x2, double y) => Fill(dc, color, new Rect(Math.Min(x1, x2), Math.Floor(y), Math.Abs(x2 - x1), 1));

    /// <summary>A crisp vertical 1px line at the pixel column <paramref name="x"/> (integer).</summary>
    internal static void VLine(DrawingContext dc, Color color, double x, double y1, double y2) => Fill(dc, color, new Rect(Math.Floor(x), Math.Min(y1, y2), 1, Math.Abs(y2 - y1)));

    /// <summary><paramref name="color"/> with <paramref name="alpha"/> (0..1) opacity.</summary>
    internal static Color WithAlpha(Color color, double alpha) => ModernTheme.WithOpacity(color, alpha);

    /// <summary>The opaque mix of <paramref name="color"/> over <paramref name="background"/> at <paramref name="amount"/>.</summary>
    internal static Color Blend(Color color, Color background, double amount)
    {
        Color c = ModernTheme.Mix(background, color, amount);
        return Color.FromRgb(c.R, c.G, c.B);
    }

    /// <summary>
    /// Draws single-line text in <paramref name="bounds"/>: vertically centered, aligned horizontally, ending with an
    /// ellipsis when it does not fit. Returns the drawn width.
    /// </summary>
    internal static double Text(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Color color, Rect bounds, TextAlignment alignment = TextAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0 || color.A == 0)
        {
            return 0;
        }

        return ModernDraw.TextLine(dc, visual, text, typeface, size, Brush(color), bounds, alignment);
    }

    /// <summary>Draws single-line text with its top-left corner at <paramref name="origin"/> (no trimming).</summary>
    internal static double TextAt(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Color color, Point origin)
    {
        if (string.IsNullOrEmpty(text) || color.A == 0)
        {
            return 0;
        }

        FormattedText ft = ModernDraw.Text(visual, text, typeface, size, Brush(color));
        ModernDraw.DrawText(dc, visual, ft, origin);
        return ft.WidthIncludingTrailingWhitespace;
    }

    /// <summary>
    /// Draws word-wrapped text limited to <paramref name="maxLines"/> lines at <paramref name="origin"/> and returns
    /// the drawn height. WPF NT: FormattedText collapses its last line (MaxLineCount, MaxTextHeight, trimming) through
    /// the native line services, which are not available, so the text is wrapped without limits and clipped instead.
    /// </summary>
    internal static double DrawWrapped(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Color color, Point origin, double width, int maxLines, bool measureOnly = false)
    {
        if (string.IsNullOrEmpty(text) || width <= 0)
        {
            return 0;
        }

        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, ModernDraw.TextDirection(text), typeface, Math.Max(1, size), Brush(color), VisualTreeHelper.GetDpi(visual).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, width),
        };
        ApplyFallback(ft, text, typeface);
        double line = new FormattedText("Ag", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, Math.Max(1, size), Brushes.Black, VisualTreeHelper.GetDpi(visual).PixelsPerDip).Height;
        double height = maxLines > 0 ? Math.Min(ft.Height, maxLines * line) : ft.Height;
        if (!measureOnly && dc is not null)
        {
            dc.PushClip(new RectangleGeometry(new Rect(origin.X - 1, origin.Y, width + 2, height)));
            ModernDraw.DrawText(dc, visual, ft, origin);
            dc.Pop();
        }

        return height;
    }

    /// <summary>
    /// Draws the characters the typeface has no glyph for (symbols such as ↻) with an installed family that has them
    /// (WPF NT has no font fallback yet).
    /// </summary>
    internal static void ApplyFallback(FormattedText ft, string text, Typeface typeface)
    {
        if (!typeface.TryGetGlyphTypeface(out GlyphTypeface glyphs))
        {
            return;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x2000 || char.IsSurrogate(c) || glyphs.CharacterToGlyphMap.ContainsKey(c))
            {
                continue;
            }

            if (SymbolTypeface(c, typeface) is Typeface fallback)
            {
                ft.SetFontTypeface(fallback, i, 1);
            }
        }
    }

    private static readonly ConcurrentDictionary<(char, string), Typeface> s_symbols = new();

    private static Typeface SymbolTypeface(char c, Typeface typeface) => s_symbols.GetOrAdd((c, typeface.FontFamily.Source), static (key, tf) =>
    {
        foreach (string name in new[] { "DejaVu Sans", "FreeSerif", "Noto Sans Symbols", "OpenSymbol", "FreeSans" })
        {
            var candidate = new Typeface(new FontFamily(name), tf.Style, tf.Weight, tf.Stretch);
            if (candidate.TryGetGlyphTypeface(out GlyphTypeface g) && g.CharacterToGlyphMap.ContainsKey(key.Item1)
                && g.FamilyNames.Values.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return null;
    }, typeface);

    /// <summary>The width of single-line text.</summary>
    internal static double Measure(Visual visual, string text, Typeface typeface, double size)
        => string.IsNullOrEmpty(text) ? 0 : ModernDraw.Measure(visual, text, typeface, size).Width;

    /// <summary>The line height of a font.</summary>
    internal static double LineHeight(Typeface typeface, double size) => Math.Ceiling(size * (typeface.FontFamily.LineSpacing > 0 ? typeface.FontFamily.LineSpacing : 1.2));

    /// <summary>Up to two initials (first and last word) of a display name, upper case.</summary>
    internal static string Initials(string name)
    {
        string[] words = (name ?? "").Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "";
        }

        string first = StringInfo.GetNextTextElement(words[0], 0);
        string last = words.Length > 1 ? StringInfo.GetNextTextElement(words[^1], 0) : "";
        return (first + last).ToUpper(CultureInfo.CurrentCulture);
    }

    /// <summary>The mixins' monospace detail font family (Consolas, or an installed monospace family).</summary>
    internal static FontFamily MonoFamily => s_mono ??= FindFamily("Consolas", "JetBrains Mono", "DejaVu Sans Mono", "Liberation Mono") ?? new FontFamily("Courier New");

    /// <summary>The monospace detail typeface.</summary>
    internal static Typeface Mono(FontWeight? weight = null) => new(MonoFamily, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal);

    private static FontFamily FindFamily(params string[] names)
    {
        foreach (string name in names)
        {
            try
            {
                var family = new FontFamily(name);
                if (new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out GlyphTypeface glyphs)
                    && glyphs.FamilyNames.Values.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return family;
                }
            }
            catch (Exception)
            {
                // Try the next family.
            }
        }

        return null;
    }

    /// <summary>A soft drop shadow under a rounded rectangle (a few translucent layers; WPF NT has no Effect yet).</summary>
    internal static void Shadow(DrawingContext dc, Rect r, double radius, Color color, int size = 6, double alpha = 0.022)
    {
        for (int i = size; i >= 1; i--)
        {
            Rect layer = r;
            layer.Inflate(i, i);
            layer.Offset(0, size / 2.0);
            FillRound(dc, WithAlpha(color, alpha), layer, radius + i);
        }
    }

    /// <summary>A small chevron (direction: 0 left, 1 right, 2 up, 3 down) centered on <paramref name="c"/>.</summary>
    internal static void Chevron(DrawingContext dc, Color color, Point c, double size, int direction, double thickness = 1.5)
    {
        double h = size / 2, q = size / 4;
        Point a, b, e;
        switch (direction)
        {
            case 0: a = new(c.X + q, c.Y - h); b = new(c.X - q, c.Y); e = new(c.X + q, c.Y + h); break;
            case 1: a = new(c.X - q, c.Y - h); b = new(c.X + q, c.Y); e = new(c.X - q, c.Y + h); break;
            case 2: a = new(c.X - h, c.Y + q); b = new(c.X, c.Y - q); e = new(c.X + h, c.Y + q); break;
            default: a = new(c.X - h, c.Y - q); b = new(c.X, c.Y + q); e = new(c.X + h, c.Y - q); break;
        }

        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(a, false, false);
            ctx.LineTo(b, true, true);
            ctx.LineTo(e, true, true);
        }

        g.Freeze();
        var pen = new Pen(Brush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>A polyline.</summary>
    internal static void Polyline(DrawingContext dc, Pen pen, params Point[] points)
    {
        if (points.Length < 2)
        {
            return;
        }

        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length; i++)
            {
                ctx.LineTo(points[i], true, true);
            }
        }

        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>A filled polygon.</summary>
    internal static void Polygon(DrawingContext dc, Color fill, params Point[] points)
    {
        if (points.Length < 3 || fill.A == 0)
        {
            return;
        }

        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; i++)
            {
                ctx.LineTo(points[i], true, true);
            }
        }

        g.Freeze();
        dc.DrawGeometry(Brush(fill), null, g);
    }

    /// <summary>The union of two rectangles (empty-safe).</summary>
    internal static Rect Union(Rect a, Rect b)
    {
        if (a.IsEmpty)
        {
            return b;
        }

        if (b.IsEmpty)
        {
            return a;
        }

        return Rect.Union(a, b);
    }

    /// <summary>A rectangle from left/top/right/bottom.</summary>
    internal static Rect LTRB(double l, double t, double r, double b) => new(l, t, Math.Max(0, r - l), Math.Max(0, b - t));
}
