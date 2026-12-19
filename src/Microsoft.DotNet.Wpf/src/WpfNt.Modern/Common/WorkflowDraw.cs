// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>Text layout options of <see cref="WorkflowDraw.Text"/>.</summary>
[Flags]
internal enum WorkflowText
{
    /// <summary>One line, cut with an ellipsis, centered vertically (the default).</summary>
    SingleLine = 0,

    /// <summary>Word wrapped from the top of the bounds; the last visible line ends with an ellipsis.</summary>
    Wrap = 1,

    /// <summary>Horizontally centered.</summary>
    Center = 2,

    /// <summary>Right aligned.</summary>
    Right = 4,

    /// <summary>Top aligned (single line).</summary>
    Top = 8,
}

/// <summary>
/// Drawing helpers of the workflow controls (Stepper, Timeline, ApprovalTrail, ActionCard, CommandPalette, DropZone,
/// QueryBuilder, DiffViewer) on a <see cref="DrawingContext"/>: rounded shapes, vector glyphs (the web widgets use
/// ✓ × → ↶ characters that the UI font may not have), text in CSS pixels and icon images.
/// </summary>
internal static class WorkflowDraw
{
    private static readonly ConcurrentDictionary<string, ImageSource> s_images = new(StringComparer.Ordinal);
    private static readonly FontFamily s_mono = new("Consolas, Liberation Mono, DejaVu Sans Mono, Courier New, monospace");

    // ---------------------------------------------------------------------------------------------------------
    // Colors
    // ---------------------------------------------------------------------------------------------------------

    internal static SolidColorBrush B(Color color) => ModernTheme.Brush(color);

    internal static Color Mix(Color a, Color b, double amount) => ModernTheme.Mix(a, b, amount);

    internal static Color Alpha(Color color, double opacity) => ModernTheme.WithOpacity(color, opacity);

    /// <summary>Half opacity for disabled controls (the mixins' "disabled: opacity 0.5").</summary>
    internal static Color Fade(Color color, bool enabled) => enabled ? color : Alpha(color, 0.5);

    // ---------------------------------------------------------------------------------------------------------
    // Fonts
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The control's typeface with another weight.</summary>
    internal static Typeface Font(Control control, bool bold = false) =>
        new(control.FontFamily, control.FontStyle, bold ? FontWeights.SemiBold : control.FontWeight, control.FontStretch);

    /// <summary>The control's font family at a weight.</summary>
    internal static Typeface Font(Control control, FontWeight weight) => new(control.FontFamily, control.FontStyle, weight, control.FontStretch);

    /// <summary>A monospace typeface (the mixins use Consolas for meta texts).</summary>
    internal static Typeface Mono(FontWeight? weight = null) => new(s_mono, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal);

    // ---------------------------------------------------------------------------------------------------------
    // Text
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Formats text. Trimming is off: WPF NT cannot collapse lines yet (the native line services are missing), so the
    /// helpers ellipsize by measuring prefixes.
    /// </summary>
    internal static FormattedText Format(Visual visual, string text, Typeface typeface, double size, Color color) =>
        new(text ?? string.Empty, CultureInfo.CurrentUICulture, ModernDraw.TextDirection(text), typeface, Math.Max(1, size), B(color), Dpi(visual))
        {
            Trimming = TextTrimming.None,
        };

    private static double Dpi(Visual visual)
    {
        try
        {
            return VisualTreeHelper.GetDpi(visual).PixelsPerDip;
        }
        catch (InvalidOperationException)
        {
            return 1;
        }
    }

    /// <summary>The height of one line of text.</summary>
    internal static double LineHeight(Visual visual, Typeface typeface, double size) => Format(visual, "Ag", typeface, size, Colors.Black).Height;

    /// <summary>The size of a single line of text.</summary>
    internal static Size Measure(Visual visual, string text, Typeface typeface, double size)
    {
        FormattedText ft = Format(visual, string.IsNullOrEmpty(text) ? "Ag" : text, typeface, size, Colors.Black);
        return new Size(string.IsNullOrEmpty(text) ? 0 : Math.Ceiling(ft.WidthIncludingTrailingWhitespace), Math.Ceiling(ft.Height));
    }

    /// <summary>The size of word-wrapped text in <paramref name="width"/> (at most <paramref name="maxLines"/> lines when &gt; 0).</summary>
    internal static Size Measure(Visual visual, string text, Typeface typeface, double size, double width, int maxLines = 0)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new Size(0, Math.Ceiling(LineHeight(visual, typeface, size)));
        }

        FormattedText ft = Format(visual, text, typeface, size, Colors.Black);
        ft.MaxTextWidth = Math.Max(1, width);
        if (maxLines > 0)
        {
            ft.MaxLineCount = maxLines;
        }

        return new Size(Math.Min(Math.Ceiling(ft.WidthIncludingTrailingWhitespace), Math.Max(1, width)), Math.Ceiling(Math.Max(ft.Height, LineHeight(visual, typeface, size))));
    }

    /// <summary>Draws text in <paramref name="bounds"/> (see <see cref="WorkflowText"/>). Returns the drawn width.</summary>
    internal static double Text(DrawingContext dc, Visual visual, string text, Typeface typeface, double size, Rect bounds, Color color, WorkflowText options = WorkflowText.SingleLine)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0 || color.A == 0)
        {
            return 0;
        }

        TextAlignment alignment = (options & WorkflowText.Center) != 0 ? TextAlignment.Center : (options & WorkflowText.Right) != 0 ? TextAlignment.Right : TextAlignment.Left;
        if ((options & WorkflowText.Wrap) != 0)
        {
            double line = LineHeight(visual, typeface, size);
            int lines = Math.Max(1, (int)Math.Floor((bounds.Height + 0.5) / Math.Max(1, line)));
            FormattedText ft = Wrapped(visual, text, typeface, size, color, bounds.Width, alignment);
            if (ft.Height > (lines * line) + 0.5)
            {
                // WordEllipsis by hand (WPF NT: text collapsing needs the native line services): the longest prefix
                // that ends at a word and fits the lines with a trailing ellipsis.
                int lo = 0, hi = text.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    if (Wrapped(visual, text.Substring(0, mid).TrimEnd() + "…", typeface, size, color, bounds.Width, alignment).Height <= (lines * line) + 0.5)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                int cut = lo;
                int space = text.LastIndexOf(' ', Math.Max(0, cut - 1));
                if (space > 0 && cut < text.Length && text[cut] != ' ')
                {
                    cut = space;
                }

                ft = Wrapped(visual, cut <= 0 ? "…" : text.Substring(0, cut).TrimEnd() + "…", typeface, size, color, bounds.Width, alignment);
            }

            dc.PushClip(new RectangleGeometry(bounds));
            ModernDraw.DrawText(dc, visual, ft, bounds.TopLeft);
            dc.Pop();
            return Math.Min(bounds.Width, ft.WidthIncludingTrailingWhitespace);
        }

        FormattedText one = Ellipsize(visual, text, typeface, size, color, bounds.Width);
        double w = one.WidthIncludingTrailingWhitespace;
        double x = alignment switch
        {
            TextAlignment.Center => bounds.Left + ((bounds.Width - w) / 2),
            TextAlignment.Right => bounds.Right - w,
            _ => bounds.Left,
        };
        double y = (options & WorkflowText.Top) != 0 ? bounds.Top : bounds.Top + ((bounds.Height - one.Height) / 2);
        ModernDraw.DrawText(dc, visual, one, new Point(x, y));
        return w;
    }

    private static FormattedText Wrapped(Visual visual, string text, Typeface typeface, double size, Color color, double width, TextAlignment alignment)
    {
        FormattedText ft = Format(visual, text, typeface, size, color);
        ft.MaxTextWidth = Math.Max(1, width);
        ft.TextAlignment = alignment;
        return ft;
    }

    /// <summary>Text cut to fit <paramref name="maxWidth"/> with a trailing ellipsis (never wraps).</summary>
    internal static FormattedText Ellipsize(Visual visual, string text, Typeface typeface, double size, Color color, double maxWidth)
    {
        text = text.Replace('\n', ' ').Replace("\r", string.Empty);
        FormattedText ft = Format(visual, text, typeface, size, color);
        if (ft.WidthIncludingTrailingWhitespace <= maxWidth + 0.01)
        {
            return ft;
        }

        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Format(visual, text.Substring(0, mid).TrimEnd() + "…", typeface, size, color).WidthIncludingTrailingWhitespace <= maxWidth)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return Format(visual, lo == 0 ? "…" : text.Substring(0, lo).TrimEnd() + "…", typeface, size, color);
    }

    /// <summary>The initials of a name: the first letters of the first and last words, upper case.</summary>
    internal static string Initials(string text)
    {
        string[] words = (text ?? string.Empty).Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        string first = char.ConvertFromUtf32(char.ConvertToUtf32(words[0], 0));
        string last = words.Length > 1 ? char.ConvertFromUtf32(char.ConvertToUtf32(words[^1], 0)) : string.Empty;
        return (first + last).ToUpperInvariant();
    }

    /// <summary>The avatar color index (0-5) of a name: the FNV-1a hash of wisej.web.Avatar.colorIndex.</summary>
    internal static int ColorIndex(string text)
    {
        uint hash = 2166136261;
        string value = (text ?? string.Empty).Trim().Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();
        for (int i = 0; i < value.Length; i++)
        {
            int codePoint = char.ConvertToUtf32(value, i);
            if (char.IsHighSurrogate(value[i]))
            {
                i++;
            }

            hash = unchecked((hash ^ (uint)codePoint) * 16777619);
        }

        return (int)(hash % 6);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Shapes
    // ---------------------------------------------------------------------------------------------------------

    internal static void Fill(DrawingContext dc, Color color, Rect r, double radius)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        dc.DrawRoundedRectangle(B(color), null, r, radius, radius);
    }

    /// <summary>Fills a rectangle with individual corner radii.</summary>
    internal static void Fill(DrawingContext dc, Color color, Rect r, double tl, double tr, double br, double bl)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        dc.DrawGeometry(B(color), null, ModernDraw.RoundedRect(r, tl, tr, br, bl));
    }

    /// <summary>Strokes a rounded rectangle inside <paramref name="r"/> (CSS border-box semantics).</summary>
    internal static void Stroke(DrawingContext dc, Color color, Rect r, double radius, double width = 1, bool dashed = false)
    {
        if (color.A == 0 || width <= 0 || r.Width <= width || r.Height <= width)
        {
            return;
        }

        Rect inner = new(r.X + (width / 2), r.Y + (width / 2), r.Width - width, r.Height - width);
        radius = Math.Max(0, Math.Min(radius - (width / 2), Math.Min(inner.Width, inner.Height) / 2));
        Pen pen = ModernDraw.Pen(B(color), width, PenLineCap.Flat, dashed ? new DoubleCollection { 4 / width, 3 / width } : null);
        dc.DrawRoundedRectangle(null, pen, inner, radius, radius);
    }

    internal static void Circle(DrawingContext dc, Color color, Rect r)
    {
        if (color.A != 0 && r.Width > 0)
        {
            dc.DrawEllipse(B(color), null, new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)), r.Width / 2, r.Height / 2);
        }
    }

    internal static void Ring(DrawingContext dc, Color color, Rect r, double width)
    {
        if (color.A != 0 && r.Width > width)
        {
            dc.DrawEllipse(null, ModernDraw.Pen(B(color), width), new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)), (r.Width - width) / 2, (r.Height - width) / 2);
        }
    }

    internal static void Line(DrawingContext dc, Color color, Point a, Point b, double width = 1)
    {
        if (color.A != 0)
        {
            dc.DrawLine(ModernDraw.Pen(B(color), width), a, b);
        }
    }

    /// <summary>The keyboard focus ring: a 2 pixel halo outside the shape (the mixins' focus "shadowSpreadRadius: 2").</summary>
    internal static void FocusRing(DrawingContext dc, Color color, Rect r, double radius)
    {
        r.Inflate(2, 2);
        Stroke(dc, color, r, radius + 2, 2);
    }

    /// <summary>A soft drop shadow under a rounded shape (WPF NT renders no Effect yet): stacked translucent rings.</summary>
    internal static void Shadow(DrawingContext dc, Rect r, double radius, double blur, double offsetY, Color color)
    {
        if (color.A == 0 || blur <= 0)
        {
            return;
        }

        int steps = Math.Max(2, (int)Math.Ceiling(blur / 2));
        for (int i = steps; i >= 1; i--)
        {
            double spread = blur * i / steps;
            Rect s = new(r.X - (spread / 2), r.Y + offsetY - (spread / 2) + (blur / 4), r.Width + spread, r.Height + spread);
            Fill(dc, Alpha(color, 1.0 / (steps + 1)), s, radius + (spread / 2));
        }
    }

    private static Pen GlyphPen(Color color, double width) => ModernDraw.Pen(B(color), width, PenLineCap.Round);

    private static void Polyline(DrawingContext dc, Pen pen, params Point[] points)
    {
        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length; i++)
            {
                c.LineTo(points[i], true, true);
            }
        }

        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>✓ centered in <paramref name="r"/>.</summary>
    internal static void Check(DrawingContext dc, Color color, Rect r, double width = 2)
    {
        double s = Math.Min(r.Width, r.Height);
        double x = r.X + ((r.Width - s) / 2), y = r.Y + ((r.Height - s) / 2);
        Polyline(dc, GlyphPen(color, width), new Point(x + (s * 0.2), y + (s * 0.52)), new Point(x + (s * 0.42), y + (s * 0.74)), new Point(x + (s * 0.8), y + (s * 0.3)));
    }

    /// <summary>× centered in <paramref name="r"/>.</summary>
    internal static void Cross(DrawingContext dc, Color color, Rect r, double width = 1.6)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(r.Width, r.Height) * 0.5;
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        dc.DrawLine(pen, new Point(cx - (s / 2), cy - (s / 2)), new Point(cx + (s / 2), cy + (s / 2)));
        dc.DrawLine(pen, new Point(cx + (s / 2), cy - (s / 2)), new Point(cx - (s / 2), cy + (s / 2)));
    }

    /// <summary>− (a horizontal bar) centered in <paramref name="r"/>.</summary>
    internal static void Dash(DrawingContext dc, Color color, Rect r, double width = 2)
    {
        double s = Math.Min(r.Width, r.Height) * 0.5;
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        dc.DrawLine(GlyphPen(color, width), new Point(cx - (s / 2), cy), new Point(cx + (s / 2), cy));
    }

    /// <summary>+ centered in <paramref name="r"/>.</summary>
    internal static void Plus(DrawingContext dc, Color color, Rect r, double width = 1.6)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(r.Width, r.Height) * 0.6;
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        dc.DrawLine(pen, new Point(cx - (s / 2), cy), new Point(cx + (s / 2), cy));
        dc.DrawLine(pen, new Point(cx, cy - (s / 2)), new Point(cx, cy + (s / 2)));
    }

    /// <summary>! centered in <paramref name="r"/>.</summary>
    internal static void Exclamation(DrawingContext dc, Color color, Rect r, double width = 2)
    {
        double s = Math.Min(r.Width, r.Height);
        double cx = r.X + (r.Width / 2), top = r.Y + ((r.Height - s) / 2);
        dc.DrawLine(GlyphPen(color, width), new Point(cx, top + (s * 0.22)), new Point(cx, top + (s * 0.56)));
        Circle(dc, color, new Rect(cx - (width * 0.65), top + (s * 0.72), width * 1.3, width * 1.3));
    }

    /// <summary>→ centered in <paramref name="r"/>.</summary>
    internal static void ArrowRight(DrawingContext dc, Color color, Rect r, double width = 1.5)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(Math.Min(r.Width, r.Height), 14);
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        dc.DrawLine(pen, new Point(cx - (s / 2), cy), new Point(cx + (s / 2), cy));
        Polyline(dc, pen, new Point(cx + (s / 2) - (s * 0.32), cy - (s * 0.32)), new Point(cx + (s / 2), cy), new Point(cx + (s / 2) - (s * 0.32), cy + (s * 0.32)));
    }

    /// <summary>↶ (undo) centered in <paramref name="r"/>.</summary>
    internal static void Revert(DrawingContext dc, Color color, Rect r, double width = 1.5)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(Math.Min(r.Width, r.Height), 14);
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        double rx = s * 0.4, ry = s * 0.35;
        var arc = new StreamGeometry();
        using (StreamGeometryContext c = arc.Open())
        {
            // From the left end (180°) clockwise over the top to 60° below the right.
            c.BeginFigure(new Point(cx - rx, cy), false, false);
            double end = 60 * Math.PI / 180;
            c.ArcTo(new Point(cx + (rx * Math.Cos(end)), cy + (ry * Math.Sin(end))), new Size(rx, ry), 0, true, SweepDirection.Clockwise, true, true);
        }

        arc.Freeze();
        dc.DrawGeometry(null, pen, arc);
        Point tip = new(cx - rx, cy);
        Polyline(dc, pen, new Point(tip.X - (s * 0.18), tip.Y - (s * 0.26)), tip, new Point(tip.X + (s * 0.24), tip.Y - (s * 0.16)));
    }

    /// <summary>A magnifier (the palette's search mark).</summary>
    internal static void Search(DrawingContext dc, Color color, Rect r, double width = 2)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(r.Width, r.Height);
        double x = r.X + ((r.Width - s) / 2), y = r.Y + ((r.Height - s) / 2);
        dc.DrawEllipse(null, pen, new Point(x + (s * 0.39), y + (s * 0.39)), s * 0.29, s * 0.29);
        dc.DrawLine(pen, new Point(x + (s * 0.6), y + (s * 0.6)), new Point(x + (s * 0.88), y + (s * 0.88)));
    }

    /// <summary>An upload glyph: an arrow up over a tray.</summary>
    internal static void Upload(DrawingContext dc, Color color, Rect r, double width = 2)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(r.Width, r.Height);
        double x = r.X + ((r.Width - s) / 2), y = r.Y + ((r.Height - s) / 2);
        double cx = x + (s / 2);
        dc.DrawLine(pen, new Point(cx, y + (s * 0.12)), new Point(cx, y + (s * 0.62)));
        Polyline(dc, pen, new Point(cx - (s * 0.22), y + (s * 0.32)), new Point(cx, y + (s * 0.1)), new Point(cx + (s * 0.22), y + (s * 0.32)));
        Polyline(dc, pen, new Point(x + (s * 0.12), y + (s * 0.6)), new Point(x + (s * 0.12), y + (s * 0.86)), new Point(x + (s * 0.88), y + (s * 0.86)), new Point(x + (s * 0.88), y + (s * 0.6)));
    }

    /// <summary>A document glyph (a page with a folded corner).</summary>
    internal static void Document(DrawingContext dc, Color color, Rect r, double width = 1.5)
    {
        Pen pen = GlyphPen(color, width);
        double s = Math.Min(r.Width, r.Height);
        double x = r.X + ((r.Width - (s * 0.76)) / 2), y = r.Y + ((r.Height - s) / 2);
        double w = s * 0.76, fold = s * 0.26;
        Polyline(dc, pen, new Point(x + w - fold, y), new Point(x, y), new Point(x, y + s), new Point(x + w, y + s), new Point(x + w, y + fold), new Point(x + w - fold, y), new Point(x + w - fold, y + fold), new Point(x + w, y + fold));
    }

    /// <summary>A small down chevron (dropdowns).</summary>
    internal static void Chevron(DrawingContext dc, Color color, Rect r, double width = 1.5, bool up = false)
    {
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        double d = up ? -1 : 1;
        Polyline(dc, GlyphPen(color, width), new Point(cx - 4, cy - (2 * d)), new Point(cx, cy + (2 * d)), new Point(cx + 4, cy - (2 * d)));
    }

    /// <summary>A right chevron (›).</summary>
    internal static void ChevronRight(DrawingContext dc, Color color, Rect r, double width = 1.5)
    {
        double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
        Polyline(dc, GlyphPen(color, width), new Point(cx - 2, cy - 4), new Point(cx + 2, cy), new Point(cx - 2, cy + 4));
    }

    /// <summary>
    /// A push button of the workflow controls (secondary: a bordered surface; primary: filled with
    /// <paramref name="accent"/>). Palette names: <c>Workflow.Button*</c>.
    /// </summary>
    internal static void Button(DrawingContext dc, FrameworkElement owner, Rect r, string text, Typeface font, double size, bool enabled, bool hot, bool pressed, bool focused, Color accent, bool primary = false, double radius = 6)
    {
        Color back, border, fore;
        if (primary)
        {
            back = pressed ? Mix(accent, Colors.Black, 0.18) : hot ? Mix(accent, Colors.Black, 0.1) : accent;
            border = back;
            fore = Colors.White;
        }
        else
        {
            back = pressed ? ModernTheme.Get(owner, "Workflow.ButtonPressed", "#E8ECF3", "#3A4152")
                : hot ? ModernTheme.Get(owner, "Workflow.ButtonHover", "#F3F5F9", "#333947")
                : ModernTheme.Get(owner, "Workflow.ButtonBackground", "#FFFFFF", "#2A2F3A");
            border = ModernTheme.Get(owner, "Workflow.ButtonBorder", "#D5DBE5", "#454C5E");
            fore = ModernTheme.Get(owner, "Workflow.ButtonText", "#14213A", "#E5E9F2");
        }

        Fill(dc, Fade(back, enabled), r, radius);
        if (!primary)
        {
            Stroke(dc, Fade(border, enabled), r, radius, 1);
        }

        Text(dc, owner, text, font, size, new Rect(r.X + 6, r.Y, Math.Max(0, r.Width - 12), r.Height), Fade(fore, enabled), WorkflowText.Center);
        if (focused)
        {
            FocusRing(dc, Alpha(accent, 0.45), r, radius);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Images
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The image of an icon string: a file path (absolute or relative to the application directory) or a
    /// <c>data:image/...;base64,</c> URL. Wisej theme icon names ("icon-ok") and web URLs have no image here: null is
    /// returned and the controls draw their text marker instead.
    /// </summary>
    internal static ImageSource Icon(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        return s_images.GetOrAdd(source, static source =>
        {
            try
            {
                Stream stream;
                if (source.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = source.IndexOf(',');
                    if (comma < 0 || !source.AsSpan(0, comma).Contains(";base64", StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }

                    stream = new MemoryStream(Convert.FromBase64String(source[(comma + 1)..]));
                }
                else
                {
                    if (source.Contains("://", StringComparison.Ordinal))
                    {
                        return null;
                    }

                    string path = Path.IsPathRooted(source) ? source : Path.Combine(AppContext.BaseDirectory, source);
                    if (!File.Exists(path))
                    {
                        return null;
                    }

                    stream = new MemoryStream(File.ReadAllBytes(path));
                }

                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        });
    }

    /// <summary>Whether an icon string resolves to something drawable: an SVG icon or a bitmap.</summary>
    internal static bool HasIcon(string source) => VisualSvgIcon.Resolve(source) is not null || Icon(source) is not null;

    /// <summary>
    /// Draws an icon string into <paramref name="bounds"/>: an SVG icon (<see cref="VisualSvgIcon"/>: data URI, .svg file,
    /// markup or path data) as vector geometry with <c>currentColor</c> tinted <paramref name="tint"/>, else a bitmap
    /// (<see cref="Icon"/>). Returns false when the string resolves to neither (theme icon names, web URLs).
    /// </summary>
    internal static bool DrawIcon(DrawingContext dc, string source, Rect bounds, Color tint, Visual visual = null)
    {
        VisualSvgIcon svg = VisualSvgIcon.Resolve(source);
        ImageSource image = svg is null ? Icon(source) : null;
        if (svg is null && image is null)
        {
            return false;
        }

        // Icons are not mirrored in right-to-left elements.
        bool unmirrored = ModernDraw.PushUnmirror(dc, visual, bounds);
        if (svg is not null)
        {
            svg.Draw(dc, bounds, tint);
        }
        else
        {
            dc.DrawImage(image, bounds);
        }

        if (unmirrored)
        {
            dc.Pop();
        }

        return true;
    }
}
