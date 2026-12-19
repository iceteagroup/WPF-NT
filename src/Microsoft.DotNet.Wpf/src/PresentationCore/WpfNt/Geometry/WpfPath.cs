// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Geometry
{
    /// <summary>A path segment: a line or a cubic Bézier (quadratic curves and arcs are converted on input).</summary>
    internal struct PathSegmentData
    {
        public bool IsBezier;
        public Point P1;
        public Point P2;
        public Point P3;
        public bool IsStroked;
        public bool SmoothJoin;

        /// <summary>Gets the end point.</summary>
        public readonly Point End => IsBezier ? P3 : P1;

        public static PathSegmentData Line(Point p, bool stroked = true, bool smooth = false) =>
            new() { P1 = p, IsStroked = stroked, SmoothJoin = smooth };

        public static PathSegmentData Bezier(Point p1, Point p2, Point p3, bool stroked = true, bool smooth = false) =>
            new() { IsBezier = true, P1 = p1, P2 = p2, P3 = p3, IsStroked = stroked, SmoothJoin = smooth };
    }

    /// <summary>A figure: a start point and segments, possibly closed and fillable.</summary>
    internal sealed class PathFigureData
    {
        public Point Start;
        public bool IsClosed;
        public bool IsFilled = true;
        public readonly List<PathSegmentData> Segments = new();
    }

    /// <summary>
    /// WPF NT's geometry: the figures of a WPF geometry in one coordinate space, with WPF's fill rule. Built from the
    /// serialized path data PresentationCore sends (<c>MIL_PATHGEOMETRY</c>) or from the simple shapes.
    /// </summary>
    internal sealed class WpfPath
    {
        /// <summary>WPF's ellipse arc constant (4/3 · (√2 − 1)).</summary>
        private const double Kappa = 0.552284749831;

        public FillRule FillRule = FillRule.EvenOdd;

        public readonly List<PathFigureData> Figures = new();

        public bool IsEmpty => Figures.Count == 0;

        public static WpfPath Rectangle(Rect rect, double radiusX = 0, double radiusY = 0)
        {
            var path = new WpfPath();
            if (rect.IsEmpty)
            {
                return path;
            }

            radiusX = Math.Min(Math.Abs(radiusX), rect.Width / 2);
            radiusY = Math.Min(Math.Abs(radiusY), rect.Height / 2);
            var figure = new PathFigureData { IsClosed = true };
            if (radiusX == 0 || radiusY == 0)
            {
                figure.Start = rect.TopLeft;
                figure.Segments.Add(PathSegmentData.Line(rect.TopRight));
                figure.Segments.Add(PathSegmentData.Line(rect.BottomRight));
                figure.Segments.Add(PathSegmentData.Line(rect.BottomLeft));
            }
            else
            {
                double kx = radiusX * Kappa, ky = radiusY * Kappa;
                double l = rect.Left, t = rect.Top, r = rect.Right, b = rect.Bottom;
                figure.Start = new Point(l + radiusX, t);
                figure.Segments.Add(PathSegmentData.Line(new Point(r - radiusX, t)));
                figure.Segments.Add(PathSegmentData.Bezier(new Point(r - radiusX + kx, t), new Point(r, t + radiusY - ky), new Point(r, t + radiusY)));
                figure.Segments.Add(PathSegmentData.Line(new Point(r, b - radiusY)));
                figure.Segments.Add(PathSegmentData.Bezier(new Point(r, b - radiusY + ky), new Point(r - radiusX + kx, b), new Point(r - radiusX, b)));
                figure.Segments.Add(PathSegmentData.Line(new Point(l + radiusX, b)));
                figure.Segments.Add(PathSegmentData.Bezier(new Point(l + radiusX - kx, b), new Point(l, b - radiusY + ky), new Point(l, b - radiusY)));
                figure.Segments.Add(PathSegmentData.Line(new Point(l, t + radiusY)));
                figure.Segments.Add(PathSegmentData.Bezier(new Point(l, t + radiusY - ky), new Point(l + radiusX - kx, t), new Point(l + radiusX, t)));
            }

            path.Figures.Add(figure);
            return path;
        }

        public static WpfPath Ellipse(Point center, double radiusX, double radiusY)
        {
            var path = new WpfPath();
            radiusX = Math.Abs(radiusX);
            radiusY = Math.Abs(radiusY);
            double kx = radiusX * Kappa, ky = radiusY * Kappa, cx = center.X, cy = center.Y;
            var figure = new PathFigureData { IsClosed = true, Start = new Point(cx + radiusX, cy) };
            figure.Segments.Add(PathSegmentData.Bezier(new Point(cx + radiusX, cy + ky), new Point(cx + kx, cy + radiusY), new Point(cx, cy + radiusY)));
            figure.Segments.Add(PathSegmentData.Bezier(new Point(cx - kx, cy + radiusY), new Point(cx - radiusX, cy + ky), new Point(cx - radiusX, cy)));
            figure.Segments.Add(PathSegmentData.Bezier(new Point(cx - radiusX, cy - ky), new Point(cx - kx, cy - radiusY), new Point(cx, cy - radiusY)));
            figure.Segments.Add(PathSegmentData.Bezier(new Point(cx + kx, cy - radiusY), new Point(cx + radiusX, cy - ky), new Point(cx + radiusX, cy)));
            path.Figures.Add(figure);
            return path;
        }

        public static WpfPath Line(Point start, Point end)
        {
            var path = new WpfPath();
            var figure = new PathFigureData { Start = start, IsFilled = false };
            figure.Segments.Add(PathSegmentData.Line(end));
            path.Figures.Add(figure);
            return path;
        }

        /// <summary>Reads PresentationCore's serialized path data (<c>MIL_PATHGEOMETRY</c> and its figures).</summary>
        public static unsafe WpfPath FromMilData(byte* data, uint size, FillRule fillRule)
        {
            var path = new WpfPath { FillRule = fillRule };
            if (data == null || size < sizeof(MIL_PATHGEOMETRY))
            {
                return path;
            }

            var geometry = (MIL_PATHGEOMETRY*)data;
            byte* end = data + Math.Min(size, geometry->Size == 0 ? size : geometry->Size);
            byte* p = data + sizeof(MIL_PATHGEOMETRY);
            for (uint f = 0; f < geometry->FigureCount && p + sizeof(MIL_PATHFIGURE) <= end; f++)
            {
                var milFigure = (MIL_PATHFIGURE*)p;
                var figure = new PathFigureData
                {
                    Start = milFigure->StartPoint,
                    IsClosed = (milFigure->Flags & MilPathFigureFlags.IsClosed) != 0,
                    IsFilled = (milFigure->Flags & MilPathFigureFlags.IsFillable) != 0,
                };

                byte* s = p + sizeof(MIL_PATHFIGURE);
                Point current = figure.Start;
                for (uint i = 0; i < milFigure->Count && s + sizeof(MIL_SEGMENT) <= end; i++)
                {
                    var segment = (MIL_SEGMENT*)s;
                    bool stroked = (segment->Flags & MILCoreSegFlags.SegIsAGap) == 0;
                    bool smooth = (segment->Flags & MILCoreSegFlags.SegSmoothJoin) != 0;
                    switch (segment->Type)
                    {
                        case MIL_SEGMENT_TYPE.MilSegmentLine:
                            current = ((MIL_SEGMENT_LINE*)s)->Point;
                            figure.Segments.Add(PathSegmentData.Line(current, stroked, smooth));
                            s += sizeof(MIL_SEGMENT_LINE);
                            break;
                        case MIL_SEGMENT_TYPE.MilSegmentBezier:
                        {
                            var b = (MIL_SEGMENT_BEZIER*)s;
                            figure.Segments.Add(PathSegmentData.Bezier(b->Point1, b->Point2, b->Point3, stroked, smooth));
                            current = b->Point3;
                            s += sizeof(MIL_SEGMENT_BEZIER);
                            break;
                        }

                        case MIL_SEGMENT_TYPE.MilSegmentQuadraticBezier:
                        {
                            var q = (MIL_SEGMENT_QUADRATICBEZIER*)s;
                            figure.Segments.Add(Quadratic(current, q->Point1, q->Point2, stroked, smooth));
                            current = q->Point2;
                            s += sizeof(MIL_SEGMENT_QUADRATICBEZIER);
                            break;
                        }

                        case MIL_SEGMENT_TYPE.MilSegmentArc:
                        {
                            var a = (MIL_SEGMENT_ARC*)s;
                            AddArc(figure.Segments, current, a->Point, a->Size, a->XRotation, a->LargeArc != 0, a->Sweep != 0, stroked, smooth);
                            current = a->Point;
                            s += sizeof(MIL_SEGMENT_ARC);
                            break;
                        }

                        case MIL_SEGMENT_TYPE.MilSegmentPolyLine:
                        case MIL_SEGMENT_TYPE.MilSegmentPolyBezier:
                        case MIL_SEGMENT_TYPE.MilSegmentPolyQuadraticBezier:
                        {
                            var poly = (MIL_SEGMENT_POLY*)s;
                            var points = (Point*)(s + sizeof(MIL_SEGMENT_POLY));
                            uint count = poly->Count;
                            if (segment->Type == MIL_SEGMENT_TYPE.MilSegmentPolyLine)
                            {
                                for (uint k = 0; k < count; k++)
                                {
                                    figure.Segments.Add(PathSegmentData.Line(points[k], stroked, smooth));
                                }
                            }
                            else if (segment->Type == MIL_SEGMENT_TYPE.MilSegmentPolyBezier)
                            {
                                for (uint k = 0; k + 2 < count; k += 3)
                                {
                                    figure.Segments.Add(PathSegmentData.Bezier(points[k], points[k + 1], points[k + 2], stroked, smooth));
                                }
                            }
                            else
                            {
                                Point from = current;
                                for (uint k = 0; k + 1 < count; k += 2)
                                {
                                    figure.Segments.Add(Quadratic(from, points[k], points[k + 1], stroked, smooth));
                                    from = points[k + 1];
                                }
                            }

                            if (count > 0)
                            {
                                current = points[count - 1];
                            }

                            s += sizeof(MIL_SEGMENT_POLY) + (count * sizeof(Point));
                            break;
                        }

                        default:
                            s = end;
                            break;
                    }
                }

                path.Figures.Add(figure);
                p += milFigure->Size == 0 ? (s - p) : milFigure->Size;
            }

            return path;
        }

        /// <summary>Applies a transform to every point.</summary>
        public WpfPath Transformed(Matrix matrix)
        {
            if (matrix.IsIdentity)
            {
                return this;
            }

            var result = new WpfPath { FillRule = FillRule };
            foreach (PathFigureData figure in Figures)
            {
                var copy = new PathFigureData { Start = matrix.Transform(figure.Start), IsClosed = figure.IsClosed, IsFilled = figure.IsFilled };
                foreach (PathSegmentData s in figure.Segments)
                {
                    PathSegmentData t = s;
                    t.P1 = matrix.Transform(s.P1);
                    t.P2 = matrix.Transform(s.P2);
                    t.P3 = matrix.Transform(s.P3);
                    copy.Segments.Add(t);
                }

                result.Figures.Add(copy);
            }

            return result;
        }

        /// <summary>Appends the figures of another path (geometry groups).</summary>
        public void Append(WpfPath other) => Figures.AddRange(other.Figures);

        /// <summary>Flattens the fillable figures into a polygon (closing each figure), with a tolerance in output units.</summary>
        public Engine.Polygon ToPolygon(double tolerance)
        {
            var polygon = new Engine.Polygon(FillRule == FillRule.Nonzero ? Engine.FillRule.NonZero : Engine.FillRule.EvenOdd);
            List<System.Drawing.PointF> points = s_points ??= new List<System.Drawing.PointF>();
            foreach (PathFigureData figure in Figures)
            {
                if (!figure.IsFilled)
                {
                    continue;
                }

                points.Clear();
                Flatten(figure, tolerance, points);
                if (points.Count >= 3)
                {
                    polygon.Contours.Add(points.ToArray());
                }
            }

            return polygon;
        }

        /// <summary>
        /// <see cref="Transformed"/> then <see cref="ToPolygon(double)"/>, the same points, without building the
        /// transformed path (drawing flattens every shape every frame).
        /// </summary>
        public Engine.Polygon ToPolygon(double tolerance, Matrix matrix)
        {
            if (matrix.IsIdentity)
            {
                return ToPolygon(tolerance);
            }

            var polygon = new Engine.Polygon(FillRule == FillRule.Nonzero ? Engine.FillRule.NonZero : Engine.FillRule.EvenOdd);
            List<System.Drawing.PointF> points = s_points ??= new List<System.Drawing.PointF>();
            foreach (PathFigureData figure in Figures)
            {
                if (!figure.IsFilled)
                {
                    continue;
                }

                points.Clear();
                Point current = matrix.Transform(figure.Start);
                points.Add(F(current));
                foreach (PathSegmentData s in figure.Segments)
                {
                    Point p1 = matrix.Transform(s.P1);
                    if (s.IsBezier)
                    {
                        Point p2 = matrix.Transform(s.P2), p3 = matrix.Transform(s.P3);
                        FlattenBezier(current, p1, p2, p3, tolerance, points);
                        current = p3;
                    }
                    else
                    {
                        points.Add(F(p1));
                        current = p1;
                    }
                }

                if (points.Count >= 3)
                {
                    polygon.Contours.Add(points.ToArray());
                }
            }

            return polygon;
        }

        [ThreadStatic]
        private static List<System.Drawing.PointF> s_points;

        /// <summary>
        /// Converts to an SDM path for stroking: unstroked segments (gaps) end the current figure; smooth joins are not
        /// represented (the pen's join applies).
        /// </summary>
        public Engine.PathGeometry ToStrokePath()
        {
            var path = new Engine.PathGeometry(Engine.FillRule.NonZero);
            foreach (PathFigureData figure in Figures)
            {
                bool allStroked = figure.Segments.TrueForAll(s => s.IsStroked);
                Point current = figure.Start;
                bool open = false;
                foreach (PathSegmentData s in figure.Segments)
                {
                    if (!s.IsStroked)
                    {
                        open = false;
                        current = s.End;
                        continue;
                    }

                    if (!open)
                    {
                        path.StartFigure();
                        open = true;
                    }

                    if (s.IsBezier)
                    {
                        path.AddBezier(F(current), F(s.P1), F(s.P2), F(s.P3));
                    }
                    else
                    {
                        path.AddLine(F(current), F(s.P1));
                    }

                    current = s.End;
                }

                if (open && figure.IsClosed && allStroked)
                {
                    path.CloseFigure();
                }
            }

            return path;
        }

        /// <summary>Gets the bounds of the flattened fillable and stroked figures (all points), or <see cref="Rect.Empty"/>.</summary>
        public Rect GetBounds(double tolerance)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            List<System.Drawing.PointF> points = s_points ??= new List<System.Drawing.PointF>();
            foreach (PathFigureData figure in Figures)
            {
                points.Clear();
                Flatten(figure, tolerance, points);
                foreach (System.Drawing.PointF p in points)
                {
                    minX = Math.Min(minX, p.X);
                    minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X);
                    maxY = Math.Max(maxY, p.Y);
                }
            }

            return double.IsPositiveInfinity(minX) ? Rect.Empty : new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>Flattens one figure (start point, then segment end points and curve subdivisions).</summary>
        public static void Flatten(PathFigureData figure, double tolerance, List<System.Drawing.PointF> output)
        {
            output.Add(F(figure.Start));
            Point current = figure.Start;
            foreach (PathSegmentData s in figure.Segments)
            {
                if (s.IsBezier)
                {
                    FlattenBezier(current, s.P1, s.P2, s.P3, tolerance, output);
                }
                else
                {
                    output.Add(F(s.P1));
                }

                current = s.End;
            }
        }

        private static void FlattenBezier(Point p0, Point p1, Point p2, Point p3, double tolerance, List<System.Drawing.PointF> output)
        {
            // Number of segments from the control polygon's deviation (Wang's formula), double precision.
            double dx = Math.Max(Math.Abs(p0.X - (2 * p1.X) + p2.X), Math.Abs(p1.X - (2 * p2.X) + p3.X));
            double dy = Math.Max(Math.Abs(p0.Y - (2 * p1.Y) + p2.Y), Math.Abs(p1.Y - (2 * p2.Y) + p3.Y));
            double d = Math.Sqrt((dx * dx) + (dy * dy));
            int n = (int)Math.Ceiling(Math.Sqrt(3 * d / (4 * Math.Max(tolerance, 1e-3))));
            n = Math.Clamp(n, 1, 1024);
            for (int i = 1; i <= n; i++)
            {
                double t = (double)i / n, u = 1 - t;
                double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, e = t * t * t;
                output.Add(new System.Drawing.PointF(
                    (float)((a * p0.X) + (b * p1.X) + (c * p2.X) + (e * p3.X)),
                    (float)((a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (e * p3.Y))));
            }
        }

        private static PathSegmentData Quadratic(Point p0, Point control, Point end, bool stroked, bool smooth) =>
            PathSegmentData.Bezier(
                new Point(p0.X + (2.0 / 3 * (control.X - p0.X)), p0.Y + (2.0 / 3 * (control.Y - p0.Y))),
                new Point(end.X + (2.0 / 3 * (control.X - end.X)), end.Y + (2.0 / 3 * (control.Y - end.Y))),
                end,
                stroked,
                smooth);

        /// <summary>Appends an elliptical arc as cubic Béziers (endpoint parameterization, SVG/WPF semantics).</summary>
        public static void AddArc(List<PathSegmentData> segments, Point start, Point end, Size size, double rotationDegrees, bool largeArc, bool sweepClockwise, bool stroked, bool smooth)
        {
            Point[] points = ArcToBeziers(start, end, size, rotationDegrees, largeArc, sweepClockwise);
            if (points.Length == 0)
            {
                segments.Add(PathSegmentData.Line(end, stroked, smooth));
                return;
            }

            for (int i = 0; i + 2 < points.Length; i += 3)
            {
                segments.Add(PathSegmentData.Bezier(points[i], points[i + 1], points[i + 2], stroked, smooth));
            }
        }

        /// <summary>
        /// Converts an arc to cubic Bézier control points (3 per curve, the start point excluded), at most 4 curves.
        /// Returns no points when the arc is a straight line (zero radius or coincident end points).
        /// </summary>
        public static Point[] ArcToBeziers(Point start, Point end, Size size, double rotationDegrees, bool largeArc, bool sweepClockwise)
        {
            double rx = Math.Abs(size.Width), ry = Math.Abs(size.Height);
            if (rx == 0 || ry == 0 || start == end)
            {
                return Array.Empty<Point>();
            }

            double phi = rotationDegrees * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx2 = (start.X - end.X) / 2, dy2 = (start.Y - end.Y) / 2;
            double x1 = (cos * dx2) + (sin * dy2), y1 = (-sin * dx2) + (cos * dy2);

            double lambda = ((x1 * x1) / (rx * rx)) + ((y1 * y1) / (ry * ry));
            if (lambda > 1)
            {
                double s = Math.Sqrt(lambda);
                rx *= s;
                ry *= s;
            }

            double num = (rx * rx * ry * ry) - (rx * rx * y1 * y1) - (ry * ry * x1 * x1);
            double den = (rx * rx * y1 * y1) + (ry * ry * x1 * x1);
            double coef = den == 0 ? 0 : Math.Sqrt(Math.Max(0, num / den));
            if (largeArc == sweepClockwise)
            {
                coef = -coef;
            }

            double cx1 = coef * (rx * y1 / ry), cy1 = coef * -(ry * x1 / rx);
            double cx = (cos * cx1) - (sin * cy1) + ((start.X + end.X) / 2);
            double cy = (sin * cx1) + (cos * cy1) + ((start.Y + end.Y) / 2);

            double theta1 = Angle(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry);
            double delta = Angle((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry);
            if (!sweepClockwise && delta > 0)
            {
                delta -= 2 * Math.PI;
            }
            else if (sweepClockwise && delta < 0)
            {
                delta += 2 * Math.PI;
            }

            int count = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1e-9));
            double step = delta / count;
            double k = 4.0 / 3 * Math.Tan(step / 4);
            var result = new Point[count * 3];
            double t = theta1;
            for (int i = 0; i < count; i++)
            {
                double c1 = Math.Cos(t), s1 = Math.Sin(t), c2 = Math.Cos(t + step), s2 = Math.Sin(t + step);
                result[(i * 3) + 0] = Map(c1 - (k * s1), s1 + (k * c1));
                result[(i * 3) + 1] = Map(c2 + (k * s2), s2 - (k * c2));
                result[(i * 3) + 2] = i == count - 1 ? end : Map(c2, s2);
                t += step;
            }

            return result;

            Point Map(double ux, double uy) => new((cos * rx * ux) - (sin * ry * uy) + cx, (sin * rx * ux) + (cos * ry * uy) + cy);

            static double Angle(double ux, double uy, double vx, double vy)
            {
                double a = Math.Atan2((ux * vy) - (uy * vx), (ux * vx) + (uy * vy));
                return a;
            }
        }

        private static System.Drawing.PointF F(Point p) => new((float)p.X, (float)p.Y);
    }
}
