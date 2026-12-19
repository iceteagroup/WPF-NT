// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>A typeface at a pixel size (the fonts of the Wisej mixins are given in CSS pixels).</summary>
internal readonly record struct VisualFont(Typeface Typeface, double Size)
{
    /// <summary>The same font with another size and/or weight.</summary>
    internal VisualFont With(double? size = null, FontWeight? weight = null) =>
        new(weight is null ? Typeface : new Typeface(Typeface.FontFamily, Typeface.Style, weight.Value, Typeface.Stretch), size ?? Size);
}

/// <summary>
/// Drawing helpers shared by the visual modern controls (chips, avatars, meters, gauges, charts...): rounded shapes,
/// opacity, pixel-sized fonts, image sources and text, on a WPF <see cref="DrawingContext"/>.
/// </summary>
internal static class VisualPaint
{
    private static readonly ConcurrentDictionary<string, ImageSource> s_images = new(StringComparer.Ordinal);
    private static FontFamily s_mono;

    /// <summary><paramref name="color"/> with its alpha multiplied by <paramref name="opacity"/>.</summary>
    internal static Color Alpha(Color color, double opacity) => ModernTheme.WithOpacity(color, opacity);

    /// <summary>Mixes <paramref name="color"/> over <paramref name="background"/> with <paramref name="amount"/> of the first (opaque result).</summary>
    internal static Color Mix(Color color, Color background, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round((color.R * amount) + (background.R * (1 - amount))),
            (byte)Math.Round((color.G * amount) + (background.G * (1 - amount))),
            (byte)Math.Round((color.B * amount) + (background.B * (1 - amount))));
    }

    /// <summary>A shared frozen brush (null for a fully transparent color).</summary>
    internal static SolidColorBrush Brush(Color color) => color.A == 0 ? null : ModernTheme.Brush(color);

    /// <summary>A frozen pen of a color.</summary>
    internal static Pen Pen(Color color, double width, PenLineCap cap = PenLineCap.Flat, DoubleCollection dashes = null) =>
        ModernDraw.Pen(ModernTheme.Brush(color), width, cap, dashes);

    /// <summary>A rounded rectangle geometry; the radius is capped to half the shorter side (999 = pill).</summary>
    internal static Geometry RoundRect(Rect r, double radius) => RoundRect(r, radius, radius, radius, radius);

    /// <summary>A rounded rectangle geometry with a radius per corner (top-left, top-right, bottom-right, bottom-left).</summary>
    internal static Geometry RoundRect(Rect r, double tl, double tr, double br, double bl)
    {
        if (r.Width <= 0 || r.Height <= 0)
        {
            return Geometry.Empty;
        }

        double max = Math.Min(r.Width, r.Height) / 2;
        if (tl == tr && tr == br && br == bl)
        {
            double radius = Math.Clamp(tl, 0, max);
            var g = new RectangleGeometry(r, radius, radius);
            g.Freeze();
            return g;
        }

        return ModernDraw.RoundedRect(r, Math.Max(0, tl), Math.Max(0, tr), Math.Max(0, br), Math.Max(0, bl));
    }

    internal static void FillRound(DrawingContext dc, Color color, Rect r, double radius)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        radius = Math.Clamp(radius, 0, Math.Min(r.Width, r.Height) / 2);
        if (radius <= 0)
        {
            dc.DrawRectangle(ModernTheme.Brush(color), null, r);
        }
        else
        {
            dc.DrawRoundedRectangle(ModernTheme.Brush(color), null, r, radius, radius);
        }
    }

    /// <summary>Fills a shape with an individual radius per corner.</summary>
    internal static void FillRound(DrawingContext dc, Color color, Rect r, double tl, double tr, double br, double bl)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        dc.DrawGeometry(ModernTheme.Brush(color), null, RoundRect(r, tl, tr, br, bl));
    }

    /// <summary>Strokes a rounded rectangle whose outer edge is <paramref name="r"/>.</summary>
    internal static void StrokeRound(DrawingContext dc, Color color, Rect r, double radius, double width = 1, DoubleCollection dashes = null)
    {
        if (color.A == 0 || width <= 0 || r.Width <= width || r.Height <= width)
        {
            return;
        }

        Rect inner = new(r.X + (width / 2), r.Y + (width / 2), r.Width - width, r.Height - width);
        double rad = Math.Clamp(radius - (width / 2), 0, Math.Min(inner.Width, inner.Height) / 2);
        dc.DrawRoundedRectangle(null, Pen(color, width, PenLineCap.Flat, dashes), inner, rad, rad);
    }

    internal static void FillEllipse(DrawingContext dc, Color color, Rect r)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        dc.DrawEllipse(ModernTheme.Brush(color), null, new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)), r.Width / 2, r.Height / 2);
    }

    internal static void StrokeEllipse(DrawingContext dc, Color color, Rect r, double width)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        dc.DrawEllipse(null, Pen(color, width), new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)), Math.Max(0, (r.Width - width) / 2), Math.Max(0, (r.Height - width) / 2));
    }

    internal static void Line(DrawingContext dc, Color color, double width, Point a, Point b, PenLineCap cap = PenLineCap.Flat, DoubleCollection dashes = null)
    {
        if (color.A == 0 || width <= 0)
        {
            return;
        }

        dc.DrawLine(Pen(color, width, cap, dashes), a, b);
    }

    /// <summary>The UI font of a control (its family, style and stretch) at a pixel size and weight.</summary>
    internal static VisualFont UIFont(Control control, double pixels, FontWeight? weight = null) =>
        new(ModernDraw.Typeface(control, weight ?? FontWeights.Normal), pixels);

    /// <summary>A monospace font (Consolas when installed) at a pixel size, as used by the mixin captions.</summary>
    internal static VisualFont MonoFont(double pixels, FontWeight? weight = null)
    {
        s_mono ??= FindMonoFamily();
        return new(new Typeface(s_mono, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), pixels);
    }

    private static FontFamily FindMonoFamily()
    {
        foreach (string name in new[] { "Consolas", "Cascadia Mono", "JetBrains Mono", "DejaVu Sans Mono", "Liberation Mono", "Menlo", "Courier New" })
        {
            try
            {
                foreach (FontFamily family in Fonts.SystemFontFamilies)
                {
                    if (string.Equals(family.Source, name, StringComparison.OrdinalIgnoreCase)
                        || family.FamilyNames.Values.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        return new FontFamily(name);
                    }
                }
            }
            catch (Exception)
            {
                break;
            }
        }

        return new FontFamily("Courier New");
    }

    /// <summary>Formats a single line of text.</summary>
    internal static FormattedText Format(Visual visual, string text, VisualFont font, Color color) =>
        ModernDraw.Text(visual, text, font.Typeface, font.Size, ModernTheme.Brush(color));

    /// <summary>Draws one line of text vertically centered in <paramref name="bounds"/>, ellipsized to its width.</summary>
    internal static double Text(DrawingContext dc, Visual visual, string text, VisualFont font, Rect bounds, Color color, TextAlignment align = TextAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || color.A == 0)
        {
            return 0;
        }

        return ModernDraw.TextLine(dc, visual, text, font.Typeface, font.Size, ModernTheme.Brush(color), bounds, align);
    }

    /// <summary>Draws text anchored at a baseline point (as SVG text): start (Left), middle (Center) or end (Right).</summary>
    internal static void TextAt(DrawingContext dc, Visual visual, string text, VisualFont font, double x, double y, Color color, TextAlignment anchor = TextAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || color.A == 0)
        {
            return;
        }

        FormattedText ft = Format(visual, text, font, color);
        double w = ft.WidthIncludingTrailingWhitespace;
        double left = anchor switch
        {
            TextAlignment.Center => x - (w / 2),
            TextAlignment.Right => x - w,
            _ => x,
        };
        ModernDraw.DrawText(dc, visual, ft, new Point(left, y - ft.Baseline));
    }

    /// <summary>Draws wrapped text in <paramref name="bounds"/> (top aligned), up to <paramref name="maxLines"/> lines (0: no limit). Returns the height.</summary>
    internal static double Wrapped(DrawingContext dc, Visual visual, string text, VisualFont font, Rect bounds, Color color, TextAlignment align = TextAlignment.Left, int maxLines = 0)
    {
        if (string.IsNullOrEmpty(text) || bounds.Width <= 0)
        {
            return 0;
        }

        FormattedText ft = ModernDraw.Text(visual, text, font.Typeface, font.Size, ModernTheme.Brush(color), bounds.Width, wrap: true, align, maxLines);
        if (color.A != 0)
        {
            ModernDraw.DrawText(dc, visual, ft, bounds.TopLeft);
        }

        return ft.Height;
    }

    /// <summary>Measures single-line text.</summary>
    internal static Size Measure(Visual visual, string text, VisualFont font) =>
        string.IsNullOrEmpty(text) ? new Size(0, LineHeight(visual, font)) : ModernDraw.Measure(visual, text, font.Typeface, font.Size);

    /// <summary>Measures wrapped text.</summary>
    internal static Size MeasureWrapped(Visual visual, string text, VisualFont font, double width, int maxLines = 0)
    {
        if (string.IsNullOrEmpty(text))
        {
            return default;
        }

        FormattedText ft = ModernDraw.Text(visual, text, font.Typeface, font.Size, Brushes.Black, Math.Max(1, width), wrap: true, TextAlignment.Left, maxLines);
        return new Size(ft.Width, ft.Height);
    }

    /// <summary>The height of a line of a font.</summary>
    internal static double LineHeight(Visual visual, VisualFont font) => ModernDraw.Measure(visual, "Xg", font.Typeface, font.Size).Height;

    /// <summary>
    /// Resolves a Wisej-style image source: a file path, a <c>file:</c>/<c>pack:</c> URL or a
    /// <c>data:image/...;base64,</c> URI. Theme image names and remote URLs cannot be resolved and return null (the
    /// controls fall back to their default art). Images are cached.
    /// </summary>
    internal static ImageSource ResolveImage(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || VisualSvgIcon.IsSvg(source))
        {
            return null;
        }

        return s_images.GetOrAdd(PackUri(source), static s =>
        {
            try
            {
                if (s.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = s.IndexOf(',');
                    if (comma > 0 && s.AsSpan(0, comma).Contains(";base64", StringComparison.OrdinalIgnoreCase)
                        && !s.AsSpan(0, comma).Contains("svg", StringComparison.OrdinalIgnoreCase))
                    {
                        return Decode(new MemoryStream(Convert.FromBase64String(s[(comma + 1)..])));
                    }

                    return null;
                }

                if (s.StartsWith("pack:", StringComparison.OrdinalIgnoreCase))
                {
                    var bitmap = new BitmapImage(new Uri(s, UriKind.Absolute));
                    bitmap.Freeze();
                    return bitmap;
                }

                string path = s;
                if (Uri.TryCreate(s, UriKind.Absolute, out Uri uri) && uri.IsFile)
                {
                    path = uri.LocalPath;
                }
                else if (s.Contains("://", StringComparison.Ordinal))
                {
                    return null;
                }

                return File.Exists(path) ? Decode(File.OpenRead(path)) : null;
            }
            catch (Exception)
            {
                // Missing codecs, unreadable files and malformed data fall back to the default art.
                return null;
            }
        });
    }

    private static ImageSource Decode(Stream stream)
    {
        using (stream)
        {
            BitmapFrame frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
    }

    /// <summary>"/Assembly;component/path" (or without the slash) as a pack URI; other sources unchanged.</summary>
    internal static string PackUri(string source) =>
        source.Contains(";component/", StringComparison.OrdinalIgnoreCase) && !source.StartsWith("pack:", StringComparison.OrdinalIgnoreCase)
            ? "pack://application:,,," + (source.StartsWith('/') ? source : "/" + source)
            : source;

    /// <summary>Whether an icon source resolves to something drawable (an SVG icon or a bitmap).</summary>
    internal static bool HasIcon(string source) => VisualSvgIcon.Resolve(source) is not null || ResolveImage(source) is not null;

    /// <summary>
    /// Draws an icon source fitted into <paramref name="bounds"/>: an SVG icon (<see cref="VisualSvgIcon"/>, tinted with
    /// <paramref name="tint"/> for <c>currentColor</c>) or a bitmap. Returns false when the source resolves to nothing.
    /// </summary>
    internal static bool DrawIcon(DrawingContext dc, string source, Rect bounds, Color tint, Geometry clip = null, Visual visual = null)
    {
        if (VisualSvgIcon.Resolve(source) is { } svg)
        {
            if (clip is not null)
            {
                dc.PushClip(clip);
            }

            // Icons are not mirrored in right-to-left elements.
            bool unmirrored = ModernDraw.PushUnmirror(dc, visual, bounds);
            svg.Draw(dc, bounds, tint);
            if (unmirrored)
            {
                dc.Pop();
            }

            if (clip is not null)
            {
                dc.Pop();
            }

            return true;
        }

        if (ResolveImage(source) is { } image)
        {
            bool unmirrored = ModernDraw.PushUnmirror(dc, visual, bounds);
            DrawImage(dc, image, bounds, clip: clip);
            if (unmirrored)
            {
                dc.Pop();
            }

            return true;
        }

        return false;
    }

    /// <summary>Draws an image scaled to fit (or to cover, clipped) a rectangle.</summary>
    internal static void DrawImage(DrawingContext dc, ImageSource image, Rect bounds, bool cover = false, Geometry clip = null)
    {
        if (image is null || image.Width <= 0 || image.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        double scale = cover
            ? Math.Max(bounds.Width / image.Width, bounds.Height / image.Height)
            : Math.Min(bounds.Width / image.Width, bounds.Height / image.Height);
        double w = image.Width * scale, h = image.Height * scale;
        dc.PushClip(clip ?? new RectangleGeometry(bounds));
        dc.DrawImage(image, new Rect(bounds.X + ((bounds.Width - w) / 2), bounds.Y + ((bounds.Height - h) / 2), w, h));
        dc.Pop();
    }

    /// <summary>The theme's window text color (the mixins' "windowText").</summary>
    internal static Color WindowText(DependencyObject element) => ModernTheme.Get(element, "Modern.WindowText", "#212629", "#E6E9EF");

    /// <summary>The theme's window (surface) color (the mixins' "window").</summary>
    internal static Color Window(DependencyObject element) => ModernTheme.Get(element, "Modern.Window", "#FFFFFF", "#1E2026");

    /// <summary>The focus ring color of the modern controls (the mixins use #b5c5ff around a #4f46e5 accent).</summary>
    internal static Color FocusRing(DependencyObject element) => ModernTheme.Get(element, "Modern.FocusRing", "#B5C5FF", "#5B63D9");

    /// <summary>
    /// Whether a control shows its keyboard focus cue: it has keyboard focus and the keyboard was the last input
    /// device (as WPF's focus visuals).
    /// </summary>
    internal static bool ShowFocus(UIElement element) => element.IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;

    /// <summary>Formats a "{0}" template, returning the template itself when it is not a valid format.</summary>
    internal static string Format(string template, params object[] args)
    {
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template ?? string.Empty, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>A soft drop shadow (CSS box-shadow) drawn as a few translucent rounded rectangles.</summary>
    internal static void Shadow(DrawingContext dc, Rect r, double radius, Color color, double offsetY, double blur)
    {
        if (color.A == 0 || blur <= 0)
        {
            return;
        }

        int steps = (int)Math.Clamp(Math.Ceiling(blur / 2), 2, 6);
        for (int i = steps; i >= 1; i--)
        {
            double spread = blur * i / steps / 2;
            Rect s = new(r.X - spread, r.Y - spread + offsetY, r.Width + (spread * 2), r.Height + (spread * 2));
            FillRound(dc, Alpha(color, 1.0 / (steps + 1)), s, radius + spread);
        }
    }
}
