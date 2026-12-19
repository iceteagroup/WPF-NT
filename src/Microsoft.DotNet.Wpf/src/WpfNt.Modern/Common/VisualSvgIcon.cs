// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Xml.Linq;

namespace System.Windows.Controls.Modern;

/// <summary>
/// An SVG icon as WPF geometry, for the string icon properties of the modern controls (Wisej tints its outline SVG
/// icons with the text color). <see cref="Resolve"/> accepts <c>data:image/svg+xml</c> URIs (base64 or URL-encoded),
/// <c>.svg</c> files (paths, <c>file:</c> and <c>pack:</c> URIs), inline <c>&lt;svg&gt;</c> markup and raw path data
/// (<c>"M12 4l9 16H3z"</c>, drawn as a 24 × 24 outline icon). Supported: <c>g</c>, <c>path</c>, <c>rect</c>,
/// <c>circle</c>, <c>ellipse</c>, <c>line</c>, <c>polyline</c>, <c>polygon</c>; <c>fill</c>, <c>stroke</c>,
/// <c>stroke-width</c>, <c>stroke-linecap</c>, <c>stroke-linejoin</c>, <c>opacity</c> (attributes or <c>style</c>),
/// <c>transform</c> and the <c>viewBox</c>. <c>currentColor</c> is the tint given to <see cref="Draw"/>.
/// </summary>
public sealed class VisualSvgIcon
{
    private static readonly ConcurrentDictionary<string, VisualSvgIcon> s_cache = new(StringComparer.Ordinal);
    private static readonly Regex s_pathData = new(@"^\s*[Mm][\s\d.,+\-eEMmLlHhVvCcSsQqTtAaZz]*$", RegexOptions.CultureInvariant);

    private VisualSvgIcon(Rect viewBox, IReadOnlyList<Shape> shapes)
    {
        ViewBox = viewBox;
        Shapes = shapes;
    }

    /// <summary>A marker color: a fill or stroke of <c>currentColor</c> (drawn with the tint).</summary>
    public static readonly Color CurrentColor = Color.FromArgb(1, 1, 2, 3);

    /// <summary>The coordinate space of the icon (its viewBox).</summary>
    public Rect ViewBox { get; }

    /// <summary>The shapes in document order.</summary>
    public IReadOnlyList<Shape> Shapes { get; }

    /// <summary>A shape: geometry, fill and stroke (null: none; <see cref="CurrentColor"/>: the tint), pen and opacity.</summary>
    public sealed record Shape(Geometry Geometry, Color? Fill, Color? Stroke, double StrokeWidth, PenLineCap Cap, PenLineJoin Join, double Opacity);

    /// <summary>Whether a source looks like an SVG icon (data URI, .svg file, markup or path data) rather than a bitmap.</summary>
    public static bool IsSvg(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        string s = source.Trim();
        return s.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith('<')
            || s_pathData.IsMatch(s)
            || StripQuery(s).EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The icon of an SVG source (see the class remarks), or null when it is not SVG or cannot be read.</summary>
    public static VisualSvgIcon Resolve(string source)
    {
        if (!IsSvg(source))
        {
            return null;
        }

        return s_cache.GetOrAdd(source, static s =>
        {
            try
            {
                string markup = ReadMarkup(VisualPaint.PackUri(s.Trim()));
                if (markup is null)
                {
                    return null;
                }

                if (!markup.TrimStart().StartsWith('<'))
                {
                    // Raw path data: a 24 × 24 outline icon (the Wisej/Lucide style).
                    markup = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\""
                        + WebUtility.HtmlEncode(markup) + "\"/></svg>";
                }

                return Parse(XDocument.Parse(markup));
            }
            catch (Exception)
            {
                // Malformed or unreadable SVG: the controls fall back to their default art.
                return null;
            }
        });
    }

    private static string StripQuery(string s)
    {
        int q = s.IndexOfAny(['?', '#']);
        return q > 0 && !s.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? s[..q] : s;
    }

    private static string ReadMarkup(string s)
    {
        if (s.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = s.IndexOf(',');
            if (comma < 0)
            {
                return null;
            }

            string header = s[..comma], payload = s[(comma + 1)..];
            return header.Contains(";base64", StringComparison.OrdinalIgnoreCase)
                ? Encoding.UTF8.GetString(Convert.FromBase64String(payload))
                : Uri.UnescapeDataString(payload);
        }

        if (s.StartsWith('<') || s_pathData.IsMatch(s))
        {
            return s;
        }

        if (s.StartsWith("pack:", StringComparison.OrdinalIgnoreCase))
        {
            Resources.StreamResourceInfo info = Application.GetResourceStream(new Uri(s, UriKind.Absolute));
            if (info?.Stream is null)
            {
                return null;
            }

            using var reader = new StreamReader(info.Stream);
            return reader.ReadToEnd();
        }

        string path = StripQuery(s);
        if (Uri.TryCreate(path, UriKind.Absolute, out Uri uri) && uri.IsFile)
        {
            path = uri.LocalPath;
        }
        else if (path.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    /// <summary>Parses an SVG document.</summary>
    public static VisualSvgIcon Parse(XDocument document)
    {
        XElement root = document.Root ?? throw new FormatException("Empty SVG document.");
        double[] box = Numbers(root.Attribute("viewBox")?.Value ?? "");
        Rect viewBox = box.Length == 4
            ? new Rect(box[0], box[1], Math.Max(1e-6, box[2]), Math.Max(1e-6, box[3]))
            : new Rect(0, 0, Length(root.Attribute("width")?.Value, 24), Length(root.Attribute("height")?.Value, 24));
        var shapes = new List<Shape>();

        // SVG fills shapes black (the tint here, as icons expect) and strokes nothing unless told otherwise.
        Walk(root, Inherit(root, new Style(null, CurrentColor, 1, PenLineCap.Flat, PenLineJoin.Miter, 1)), Matrix.Identity, shapes);
        return new VisualSvgIcon(viewBox, shapes);
    }

    /// <summary>Draws the icon fitted (uniformly, centered) into <paramref name="bounds"/>, tinting <c>currentColor</c> with <paramref name="tint"/>.</summary>
    public void Draw(DrawingContext dc, Rect bounds, Brush tint)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        double scale = Math.Min(bounds.Width / ViewBox.Width, bounds.Height / ViewBox.Height);
        double x = bounds.X + ((bounds.Width - (ViewBox.Width * scale)) / 2) - (ViewBox.X * scale);
        double y = bounds.Y + ((bounds.Height - (ViewBox.Height * scale)) / 2) - (ViewBox.Y * scale);
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
        foreach (Shape shape in Shapes)
        {
            Brush fill = shape.Fill is Color f ? (f == CurrentColor ? tint : ModernTheme.Brush(f)) : null;
            Pen pen = null;
            if (shape.Stroke is Color s && shape.StrokeWidth > 0)
            {
                pen = new Pen(s == CurrentColor ? tint : ModernTheme.Brush(s), shape.StrokeWidth) { StartLineCap = shape.Cap, EndLineCap = shape.Cap, LineJoin = shape.Join };
                pen.Freeze();
            }

            if (fill is null && pen is null)
            {
                continue;
            }

            if (shape.Opacity < 1)
            {
                dc.PushOpacity(shape.Opacity);
            }

            dc.DrawGeometry(fill, pen, shape.Geometry);
            if (shape.Opacity < 1)
            {
                dc.Pop();
            }
        }

        dc.Pop();
    }

    /// <summary>Draws the icon tinted with a color.</summary>
    public void Draw(DrawingContext dc, Rect bounds, Color tint) => Draw(dc, bounds, ModernTheme.Brush(tint));

    /// <summary>
    /// The icon as a frozen WPF <see cref="Drawing"/> in its viewBox coordinates (the bounds of the drawing are the
    /// viewBox), <c>currentColor</c> painted with <paramref name="tint"/>: for a <see cref="DrawingImage"/>, a
    /// <see cref="DrawingBrush"/> or an <c>Image</c> element.
    /// </summary>
    public System.Windows.Media.Drawing ToDrawing(Brush tint)
    {
        var group = new DrawingGroup();
        // A transparent rectangle keeps the viewBox as the drawing's bounds (icons rarely touch their box edges).
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(ViewBox)));
        foreach (Shape shape in Shapes)
        {
            Brush fill = shape.Fill is Color f ? (f == CurrentColor ? tint : ModernTheme.Brush(f)) : null;
            Pen pen = shape.Stroke is Color s && shape.StrokeWidth > 0
                ? new Pen(s == CurrentColor ? tint : ModernTheme.Brush(s), shape.StrokeWidth) { StartLineCap = shape.Cap, EndLineCap = shape.Cap, LineJoin = shape.Join }
                : null;
            if (fill is null && pen is null)
            {
                continue;
            }

            var drawing = new GeometryDrawing(fill, pen, shape.Geometry);
            if (shape.Opacity < 1)
            {
                group.Children.Add(new DrawingGroup { Opacity = shape.Opacity, Children = { drawing } });
            }
            else
            {
                group.Children.Add(drawing);
            }
        }

        group.Freeze();
        return group;
    }

    /// <summary>The icon as a frozen <see cref="DrawingImage"/> (vector; see <see cref="ToDrawing"/>).</summary>
    public ImageSource ToImageSource(Color tint)
    {
        var image = new DrawingImage(ToDrawing(ModernTheme.Brush(tint)));
        image.Freeze();
        return image;
    }

    private sealed record Style(Color? Stroke, Color? Fill, double Width, PenLineCap Cap, PenLineJoin Join, double Opacity);

    private static void Walk(XElement element, Style style, Matrix transform, List<Shape> shapes)
    {
        foreach (XElement child in element.Elements())
        {
            Style s = Inherit(child, style);
            Matrix m = transform;
            if (Attribute(child, "transform") is { } t)
            {
                m = Matrix.Multiply(ParseTransform(t), transform);
            }

            string name = child.Name.LocalName;
            if (name == "g")
            {
                Walk(child, s, m, shapes);
                continue;
            }

            Geometry geometry = name switch
            {
                "path" => Geometry.Parse(NormalizePath(Attribute(child, "d") ?? "")),
                "rect" => Rect(child),
                "circle" => new EllipseGeometry(new Point(D(child, "cx"), D(child, "cy")), D(child, "r"), D(child, "r")),
                "ellipse" => new EllipseGeometry(new Point(D(child, "cx"), D(child, "cy")), D(child, "rx"), D(child, "ry")),
                "line" => new LineGeometry(new Point(D(child, "x1"), D(child, "y1")), new Point(D(child, "x2"), D(child, "y2"))),
                "polyline" or "polygon" => Poly(Attribute(child, "points") ?? "", name == "polygon"),
                _ => null,
            };

            if (geometry is null || geometry.IsEmpty())
            {
                continue;
            }

            if (!m.IsIdentity)
            {
                geometry = geometry.CloneCurrentValue();
                geometry.Transform = new MatrixTransform(m);
            }

            geometry.Freeze();
            shapes.Add(new Shape(geometry, name is "line" or "polyline" && s.Fill is null ? null : s.Fill, s.Stroke, s.Width, s.Cap, s.Join, s.Opacity));
        }
    }

    private static Geometry Rect(XElement e)
    {
        double w = D(e, "width"), h = D(e, "height");
        if (w <= 0 || h <= 0)
        {
            return null;
        }

        double rx = D(e, "rx"), ry = Attribute(e, "ry") is null ? rx : D(e, "ry");
        if (Attribute(e, "rx") is null)
        {
            rx = ry;
        }

        return new RectangleGeometry(new Rect(D(e, "x"), D(e, "y"), w, h), Math.Min(rx, w / 2), Math.Min(ry, h / 2));
    }

    private static Geometry Poly(string points, bool close)
    {
        double[] n = Numbers(points);
        if (n.Length < 4)
        {
            return null;
        }

        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(new Point(n[0], n[1]), close, close);
            for (int i = 2; i + 1 < n.Length; i += 2)
            {
                c.LineTo(new Point(n[i], n[i + 1]), true, true);
            }
        }

        return g;
    }

    // An attribute, or the same property in the style attribute.
    private static string Attribute(XElement e, string name)
    {
        if (e.Attribute("style")?.Value is { } style)
        {
            foreach (string declaration in style.Split(';'))
            {
                int colon = declaration.IndexOf(':');
                if (colon > 0 && declaration[..colon].Trim() == name)
                {
                    return declaration[(colon + 1)..].Trim();
                }
            }
        }

        return e.Attribute(name)?.Value;
    }

    private static Style Inherit(XElement e, Style parent)
    {
        Color? Paint(string attribute, Color? inherited)
        {
            string value = Attribute(e, attribute);
            return value switch
            {
                null or "inherit" => inherited,
                "none" or "transparent" => null,
                "currentColor" or "currentcolor" => CurrentColor,
                _ => ParseColor(value) ?? inherited,
            };
        }

        double opacity = parent.Opacity;
        if (Attribute(e, "opacity") is { } o && double.TryParse(o, NumberStyles.Float, CultureInfo.InvariantCulture, out double ov))
        {
            opacity *= Math.Clamp(ov, 0, 1);
        }

        return new Style(
            Paint("stroke", parent.Stroke),
            Paint("fill", parent.Fill),
            Attribute(e, "stroke-width") is { } w ? Length(w, parent.Width) : parent.Width,
            Attribute(e, "stroke-linecap") switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, "butt" => PenLineCap.Flat, _ => parent.Cap },
            Attribute(e, "stroke-linejoin") switch { "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, "miter" => PenLineJoin.Miter, _ => parent.Join },
            opacity);
    }

    private static Color? ParseColor(string value)
    {
        try
        {
            if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
            {
                double[] n = Numbers(value[(value.IndexOf('(') + 1)..].TrimEnd(')'));
                if (n.Length >= 3)
                {
                    return Color.FromArgb((byte)Math.Round(255 * (n.Length > 3 ? Math.Clamp(n[3], 0, 1) : 1)), (byte)n[0], (byte)n[1], (byte)n[2]);
                }
            }

            return ModernTheme.Parse(value);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Matrix ParseTransform(string text)
    {
        Matrix result = Matrix.Identity;
        foreach (Match match in Regex.Matches(text, @"(\w+)\s*\(([^)]*)\)"))
        {
            double[] a = Numbers(match.Groups[2].Value);
            Matrix m = Matrix.Identity;
            switch (match.Groups[1].Value)
            {
                case "matrix" when a.Length == 6:
                    m = new Matrix(a[0], a[1], a[2], a[3], a[4], a[5]);
                    break;
                case "translate" when a.Length >= 1:
                    m.Translate(a[0], a.Length > 1 ? a[1] : 0);
                    break;
                case "scale" when a.Length >= 1:
                    m.Scale(a[0], a.Length > 1 ? a[1] : a[0]);
                    break;
                case "rotate" when a.Length >= 1:
                    if (a.Length >= 3)
                    {
                        m.RotateAt(a[0], a[1], a[2]);
                    }
                    else
                    {
                        m.Rotate(a[0]);
                    }

                    break;
            }

            // SVG applies the rightmost transform first.
            result = Matrix.Multiply(m, result);
        }

        return result;
    }

    private static double D(XElement e, string name) => Length(Attribute(e, name), 0);

    private static double Length(string text, double fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        text = text.Trim();
        if (text.EndsWith("px", StringComparison.Ordinal))
        {
            text = text[..^2];
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
    }

    private static double[] Numbers(string text) =>
        Regex.Matches(text ?? "", @"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>
    /// SVG path data in the form of the WPF mini-language: SVG lets numbers run together ("1.5.7" is 1.5 and .7,
    /// "-.4-1" is -.4 and -1) and arc flags go without separators ("a1 1 0 011 1").
    /// </summary>
    internal static string NormalizePath(string d)
    {
        var sb = new StringBuilder(d.Length + 16);
        bool inNumber = false, hasDot = false;
        char command = ' ';
        int argument = 0;
        for (int i = 0; i < d.Length; i++)
        {
            char c = d[i];
            if (char.IsLetter(c) && c is not ('e' or 'E'))
            {
                command = c;
                argument = 0;
                inNumber = false;
                sb.Append(' ').Append(c).Append(' ');
                continue;
            }

            if (c is ' ' or ',' or '\t' or '\n' or '\r')
            {
                if (inNumber)
                {
                    argument++;
                }

                inNumber = false;
                sb.Append(' ');
                continue;
            }

            bool arcFlag = command is 'a' or 'A' && argument % 7 is 3 or 4;
            bool startsNumber = !inNumber || (c is '-' or '+' && d[i - 1] is not ('e' or 'E')) || (c == '.' && hasDot) || arcFlag;
            if (inNumber && startsNumber)
            {
                argument++;
                sb.Append(' ');
                inNumber = false;
            }

            if (!inNumber)
            {
                inNumber = true;
                hasDot = false;
                arcFlag = command is 'a' or 'A' && argument % 7 is 3 or 4;
            }

            if (c == '.')
            {
                hasDot = true;
            }

            sb.Append(c);
            if (arcFlag)
            {
                // A flag is a single digit.
                argument++;
                inNumber = false;
                sb.Append(' ');
            }
        }

        return sb.ToString();
    }
}
