// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Security;
using System.Text;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Writes a WPF <see cref="Drawing"/> (as recorded by a <see cref="DrawingGroup"/>) as an SVG document: geometries
/// become paths (solid fills and strokes with dashes, caps and joins), glyph runs become text, and the group
/// transforms, opacities and clips become nested groups. Used by the chart export (the vector image of the Wisej
/// ChartView download).
/// </summary>
internal static class VisualSvg
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;

    internal static string Write(Media.Drawing drawing, double width, double height)
    {
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"0 0 {N(width)} {N(height)}\">");
        int clips = 0;
        var defs = new StringBuilder();
        var body = new StringBuilder();
        WriteDrawing(drawing, body, defs, ref clips);
        if (defs.Length > 0)
        {
            svg.Append("<defs>").Append(defs).Append("</defs>");
        }

        svg.Append(body).Append("</svg>");
        return svg.ToString();
    }

    private static void WriteDrawing(Media.Drawing drawing, StringBuilder body, StringBuilder defs, ref int clips)
    {
        switch (drawing)
        {
            case DrawingGroup group:
            {
                var attributes = new StringBuilder();
                if (group.Transform is { } transform && !transform.Value.IsIdentity)
                {
                    Matrix m = transform.Value;
                    attributes.Append(CultureInfo.InvariantCulture, $" transform=\"matrix({N(m.M11)} {N(m.M12)} {N(m.M21)} {N(m.M22)} {N(m.OffsetX)} {N(m.OffsetY)})\"");
                }

                if (group.Opacity < 1)
                {
                    attributes.Append(CultureInfo.InvariantCulture, $" opacity=\"{N(group.Opacity)}\"");
                }

                if (group.ClipGeometry is { } clip)
                {
                    string id = "c" + (++clips).ToString(s_invariant);
                    defs.Append(CultureInfo.InvariantCulture, $"<clipPath id=\"{id}\"><path d=\"{PathData(clip)}\"/></clipPath>");
                    attributes.Append(CultureInfo.InvariantCulture, $" clip-path=\"url(#{id})\"");
                }

                body.Append("<g").Append(attributes).Append('>');
                foreach (Media.Drawing child in group.Children)
                {
                    WriteDrawing(child, body, defs, ref clips);
                }

                body.Append("</g>");
                break;
            }

            case GeometryDrawing geometry when geometry.Geometry is not null:
            {
                string fill = Paint(geometry.Brush, out string fillOpacity);
                body.Append(CultureInfo.InvariantCulture, $"<path d=\"{PathData(geometry.Geometry)}\" fill=\"{fill}\"{(fillOpacity is null ? "" : $" fill-opacity=\"{fillOpacity}\"")}");
                if (geometry.Geometry is PathGeometry { FillRule: FillRule.EvenOdd } || geometry.Geometry is StreamGeometry { FillRule: FillRule.EvenOdd })
                {
                    body.Append(" fill-rule=\"evenodd\"");
                }

                if (geometry.Pen is { Brush: { } } pen && pen.Thickness > 0)
                {
                    string stroke = Paint(pen.Brush, out string strokeOpacity);
                    body.Append(CultureInfo.InvariantCulture, $" stroke=\"{stroke}\" stroke-width=\"{N(pen.Thickness)}\"");
                    if (strokeOpacity is not null)
                    {
                        body.Append(CultureInfo.InvariantCulture, $" stroke-opacity=\"{strokeOpacity}\"");
                    }

                    if (pen.StartLineCap != PenLineCap.Flat)
                    {
                        body.Append(" stroke-linecap=\"").Append(pen.StartLineCap == PenLineCap.Round ? "round" : "square").Append('"');
                    }

                    if (pen.LineJoin != PenLineJoin.Miter)
                    {
                        body.Append(" stroke-linejoin=\"").Append(pen.LineJoin == PenLineJoin.Round ? "round" : "bevel").Append('"');
                    }

                    if (pen.DashStyle is { Dashes.Count: > 0 } dash)
                    {
                        body.Append(" stroke-dasharray=\"").Append(string.Join(" ", dash.Dashes.Select(d => N(d * pen.Thickness)))).Append('"');
                    }
                }

                body.Append("/>");
                break;
            }

            case GlyphRunDrawing glyphs when glyphs.GlyphRun is { } run:
            {
                string fill = Paint(glyphs.ForegroundBrush, out string opacity);
                string text = run.Characters is { Count: > 0 } characters ? new string(characters.ToArray()) : "";
                string family = run.GlyphTypeface?.FamilyNames.Values.FirstOrDefault() ?? "sans-serif";
                string weight = run.GlyphTypeface is { } face && face.Weight.ToOpenTypeWeight() >= 600 ? " font-weight=\"bold\"" : "";
                body.Append(CultureInfo.InvariantCulture, $"<text x=\"{N(run.BaselineOrigin.X)}\" y=\"{N(run.BaselineOrigin.Y)}\" font-family=\"{SecurityElement.Escape(family)}\" font-size=\"{N(run.FontRenderingEmSize)}\"{weight} fill=\"{fill}\"{(opacity is null ? "" : $" fill-opacity=\"{opacity}\"")} xml:space=\"preserve\">")
                    .Append(SecurityElement.Escape(text)).Append("</text>");
                break;
            }
        }
    }

    private static string Paint(Brush brush, out string opacity)
    {
        opacity = null;
        if (brush is SolidColorBrush solid)
        {
            Color c = solid.Color;
            double alpha = c.A / 255.0 * solid.Opacity;
            if (alpha < 1)
            {
                opacity = N(alpha);
            }

            return alpha <= 0 ? "none" : $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }

        return "none";
    }

    private static string PathData(Geometry geometry)
    {
        PathGeometry path = PathGeometry.CreateFromGeometry(geometry);
        if (path.Transform is { } transform && !transform.Value.IsIdentity)
        {
            path = path.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute);
        }

        var data = new StringBuilder();
        foreach (PathFigure figure in path.Figures)
        {
            data.Append('M').Append(P(figure.StartPoint));
            foreach (PathSegment segment in figure.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        data.Append(" L").Append(P(line.Point));
                        break;
                    case PolyLineSegment poly:
                        foreach (Point p in poly.Points)
                        {
                            data.Append(" L").Append(P(p));
                        }

                        break;
                    case BezierSegment bezier:
                        data.Append(" C").Append(P(bezier.Point1)).Append(' ').Append(P(bezier.Point2)).Append(' ').Append(P(bezier.Point3));
                        break;
                    case PolyBezierSegment polyBezier:
                        for (int i = 0; i + 2 < polyBezier.Points.Count; i += 3)
                        {
                            data.Append(" C").Append(P(polyBezier.Points[i])).Append(' ').Append(P(polyBezier.Points[i + 1])).Append(' ').Append(P(polyBezier.Points[i + 2]));
                        }

                        break;
                    case QuadraticBezierSegment quad:
                        data.Append(" Q").Append(P(quad.Point1)).Append(' ').Append(P(quad.Point2));
                        break;
                    case PolyQuadraticBezierSegment polyQuad:
                        for (int i = 0; i + 1 < polyQuad.Points.Count; i += 2)
                        {
                            data.Append(" Q").Append(P(polyQuad.Points[i])).Append(' ').Append(P(polyQuad.Points[i + 1]));
                        }

                        break;
                    case ArcSegment arc:
                        data.Append(CultureInfo.InvariantCulture, $" A{N(arc.Size.Width)} {N(arc.Size.Height)} {N(arc.RotationAngle)} {(arc.IsLargeArc ? 1 : 0)} {(arc.SweepDirection == SweepDirection.Clockwise ? 1 : 0)} ").Append(P(arc.Point));
                        break;
                }
            }

            if (figure.IsClosed)
            {
                data.Append(" Z");
            }

            data.Append(' ');
        }

        return data.ToString().TrimEnd();
    }

    private static string P(Point p) => N(p.X) + "," + N(p.Y);

    private static string N(double value) => Math.Round(value, 2).ToString("0.##", s_invariant);
}
