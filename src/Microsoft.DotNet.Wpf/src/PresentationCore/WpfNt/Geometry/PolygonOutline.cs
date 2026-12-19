// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Media;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Geometry
{
    /// <summary>
    /// Boolean operations on flattened polygons that produce the result's outline (closed contours along its
    /// boundary, outer contours and holes wound in opposite directions), so the result can be stroked as well as
    /// filled (<c>CombinedGeometry</c>, <c>Geometry.Combine</c>, <c>GetOutlinedPathGeometry</c>). Every edge of both
    /// inputs is split where it meets other edges; a piece belongs to the boundary when the result covers one side of
    /// it and not the other (tested just beside its midpoint with both inputs' fill rules); the boundary pieces, oriented
    /// with the result on the same side, are linked into contours.
    /// </summary>
    internal static class PolygonOutline
    {
        private readonly record struct Segment(PointD P, PointD Q, int Source);

        private readonly record struct PointD(double X, double Y);

        /// <summary>Combines two polygons; returns the contours of the result's boundary (nonzero fill).</summary>
        public static List<PointF[]> Combine(Engine.Polygon a, Engine.Polygon b, GeometryCombineMode mode)
        {
            var segments = new List<Segment>();
            AddSegments(segments, a, 0);
            AddSegments(segments, b, 1);
            var result = new List<PointF[]>();
            if (segments.Count == 0)
            {
                return result;
            }

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (Segment s in segments)
            {
                minX = Math.Min(minX, Math.Min(s.P.X, s.Q.X));
                maxX = Math.Max(maxX, Math.Max(s.P.X, s.Q.X));
                minY = Math.Min(minY, Math.Min(s.P.Y, s.Q.Y));
                maxY = Math.Max(maxY, Math.Max(s.P.Y, s.Q.Y));
            }

            double extent = Math.Max(maxX - minX, maxY - minY);
            if (!(extent > 0) || double.IsInfinity(extent))
            {
                return result;
            }

            // Points closer than this are the same point; the sides of a piece are probed this far from it.
            double epsilon = extent * 1e-9;
            double probe = extent * 1e-6;

            List<(double T, PointD Point)>[] splits = Split(segments, epsilon);

            bool evenOddA = a.FillRule == Engine.FillRule.EvenOdd;
            bool evenOddB = b.FillRule == Engine.FillRule.EvenOdd;
            bool Inside(PointD p)
            {
                Winding(segments, p, out int windA, out int windB);
                bool inA = evenOddA ? (windA & 1) != 0 : windA != 0;
                bool inB = evenOddB ? (windB & 1) != 0 : windB != 0;
                return mode switch
                {
                    GeometryCombineMode.Union => inA || inB,
                    GeometryCombineMode.Intersect => inA && inB,
                    GeometryCombineMode.Xor => inA != inB,
                    _ => inA && !inB,
                };
            }

            // Boundary pieces, oriented with the result on their right (y down: clockwise outer contours).
            var pieces = new List<(PointD From, PointD To)>();
            var seen = new HashSet<(PointD, PointD)>();
            for (int i = 0; i < segments.Count; i++)
            {
                List<(double T, PointD Point)> points = splits[i];
                points.Sort((x, y) => x.T.CompareTo(y.T));
                for (int k = 0; k + 1 < points.Count; k++)
                {
                    PointD p = points[k].Point, q = points[k + 1].Point;
                    double dx = q.X - p.X, dy = q.Y - p.Y;
                    double length = Math.Sqrt((dx * dx) + (dy * dy));
                    if (length <= epsilon)
                    {
                        continue;
                    }

                    var mid = new PointD((p.X + q.X) / 2, (p.Y + q.Y) / 2);
                    double nx = -dy / length * probe, ny = dx / length * probe;
                    bool left = Inside(new PointD(mid.X - nx, mid.Y - ny));
                    bool right = Inside(new PointD(mid.X + nx, mid.Y + ny));
                    if (left == right)
                    {
                        continue;
                    }

                    (PointD from, PointD to) = right ? (q, p) : (p, q);
                    if (seen.Add((from, to)))
                    {
                        pieces.Add((from, to));
                    }
                }
            }

            Link(pieces, result, epsilon);
            return result;
        }

        /// <summary>Closed, filled line figures from contours (nonzero fill).</summary>
        public static WpfPath ToPath(List<PointF[]> contours)
        {
            var path = new WpfPath { FillRule = FillRule.Nonzero };
            foreach (PointF[] contour in contours)
            {
                var figure = new PathFigureData { Start = new System.Windows.Point(contour[0].X, contour[0].Y), IsClosed = true };
                for (int i = 1; i < contour.Length; i++)
                {
                    figure.Segments.Add(PathSegmentData.Line(new System.Windows.Point(contour[i].X, contour[i].Y)));
                }

                path.Figures.Add(figure);
            }

            return path;
        }

        private static void AddSegments(List<Segment> segments, Engine.Polygon polygon, int source)
        {
            foreach (PointF[] contour in polygon.Contours)
            {
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    PointF p = contour[j], q = contour[i];
                    if (p != q)
                    {
                        segments.Add(new Segment(new PointD(p.X, p.Y), new PointD(q.X, q.Y), source));
                    }
                }
            }
        }

        /// <summary>Winding numbers of both inputs at a point (rays to the right, crossings of upward/downward edges).</summary>
        private static void Winding(List<Segment> segments, PointD p, out int windA, out int windB)
        {
            windA = 0;
            windB = 0;
            foreach (Segment s in segments)
            {
                PointD a = s.P, b = s.Q;
                if ((a.Y <= p.Y) == (b.Y <= p.Y))
                {
                    continue;
                }

                double x = a.X + ((p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                if (x > p.X)
                {
                    int w = b.Y > a.Y ? 1 : -1;
                    if (s.Source == 0)
                    {
                        windA += w;
                    }
                    else
                    {
                        windB += w;
                    }
                }
            }
        }

        /// <summary>For every segment, its end points and the points where other segments cross or touch it (by parameter).</summary>
        private static List<(double T, PointD Point)>[] Split(List<Segment> segments, double epsilon)
        {
            int n = segments.Count;
            var splits = new List<(double T, PointD Point)>[n];
            var order = new int[n];
            for (int i = 0; i < n; i++)
            {
                splits[i] = new List<(double, PointD)> { (0, segments[i].P), (1, segments[i].Q) };
                order[i] = i;
            }

            // Sweep along x: only segments whose x ranges overlap can meet.
            Array.Sort(order, (x, y) => MinX(segments[x]).CompareTo(MinX(segments[y])));
            for (int oi = 0; oi < n; oi++)
            {
                int i = order[oi];
                Segment s = segments[i];
                double maxX = Math.Max(s.P.X, s.Q.X) + epsilon;
                double sMinY = Math.Min(s.P.Y, s.Q.Y) - epsilon, sMaxY = Math.Max(s.P.Y, s.Q.Y) + epsilon;
                for (int oj = oi + 1; oj < n; oj++)
                {
                    int j = order[oj];
                    Segment t = segments[j];
                    if (MinX(t) > maxX)
                    {
                        break;
                    }

                    if (Math.Max(t.P.Y, t.Q.Y) < sMinY || Math.Min(t.P.Y, t.Q.Y) > sMaxY)
                    {
                        continue;
                    }

                    Meet(s, t, splits[i], splits[j], epsilon);
                }
            }

            return splits;
        }

        private static double MinX(in Segment s) => Math.Min(s.P.X, s.Q.X);

        /// <summary>Records where two segments meet: a crossing, an end point on the other segment, or a collinear overlap.</summary>
        private static void Meet(in Segment s, in Segment t, List<(double T, PointD Point)> sSplits, List<(double T, PointD Point)> tSplits, double epsilon)
        {
            double rx = s.Q.X - s.P.X, ry = s.Q.Y - s.P.Y;
            double ux = t.Q.X - t.P.X, uy = t.Q.Y - t.P.Y;
            double denominator = (rx * uy) - (ry * ux);
            double lengthS = Math.Sqrt((rx * rx) + (ry * ry)), lengthT = Math.Sqrt((ux * ux) + (uy * uy));

            // End points lying on the other segment (touching, T junctions, collinear overlaps).
            bool touched = false;
            touched |= OnSegment(t.P, s, lengthS, epsilon, sSplits);
            touched |= OnSegment(t.Q, s, lengthS, epsilon, sSplits);
            touched |= OnSegment(s.P, t, lengthT, epsilon, tSplits);
            touched |= OnSegment(s.Q, t, lengthT, epsilon, tSplits);
            if (touched || Math.Abs(denominator) <= epsilon * Math.Max(lengthS, lengthT))
            {
                return;
            }

            // A proper crossing: one shared point recorded on both segments.
            double wx = t.P.X - s.P.X, wy = t.P.Y - s.P.Y;
            double a = ((wx * uy) - (wy * ux)) / denominator;
            double b = ((wx * ry) - (wy * rx)) / denominator;
            if (a <= 0 || a >= 1 || b <= 0 || b >= 1)
            {
                return;
            }

            var point = new PointD(s.P.X + (a * rx), s.P.Y + (a * ry));
            sSplits.Add((a, point));
            tSplits.Add((b, point));
        }

        /// <summary>Adds <paramref name="p"/> to a segment's split points when it lies on the segment's interior.</summary>
        private static bool OnSegment(PointD p, in Segment s, double length, double epsilon, List<(double T, PointD Point)> splits)
        {
            double rx = s.Q.X - s.P.X, ry = s.Q.Y - s.P.Y;
            double t = (((p.X - s.P.X) * rx) + ((p.Y - s.P.Y) * ry)) / (length * length);
            if (t * length <= epsilon || (1 - t) * length <= epsilon)
            {
                // At an end point: the two segments share it (or nearly); nothing to split.
                return (Distance(p, s.P) <= epsilon) || (Distance(p, s.Q) <= epsilon);
            }

            if (t <= 0 || t >= 1)
            {
                return false;
            }

            double distance = Math.Abs(((p.X - s.P.X) * ry) - ((p.Y - s.P.Y) * rx)) / length;
            if (distance > epsilon)
            {
                return false;
            }

            splits.Add((t, p));
            return true;
        }

        private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

        /// <summary>Links oriented boundary pieces into closed contours, dropping vertices where the outline runs straight on.</summary>
        private static void Link(List<(PointD From, PointD To)> pieces, List<PointF[]> result, double epsilon)
        {
            var outgoing = new Dictionary<PointD, List<int>>();
            for (int i = 0; i < pieces.Count; i++)
            {
                if (!outgoing.TryGetValue(pieces[i].From, out List<int> list))
                {
                    outgoing[pieces[i].From] = list = new List<int>(1);
                }

                list.Add(i);
            }

            var used = new bool[pieces.Count];
            var contour = new List<PointD>();
            for (int start = 0; start < pieces.Count; start++)
            {
                if (used[start])
                {
                    continue;
                }

                contour.Clear();
                int current = start;
                while (current >= 0 && !used[current])
                {
                    used[current] = true;
                    contour.Add(pieces[current].From);
                    current = Next(pieces, outgoing, used, current);
                }

                Simplify(contour, epsilon);
                if (contour.Count >= 3)
                {
                    var points = new PointF[contour.Count];
                    for (int i = 0; i < contour.Count; i++)
                    {
                        points[i] = new PointF((float)contour[i].X, (float)contour[i].Y);
                    }

                    result.Add(points);
                }
            }
        }

        /// <summary>The unused piece leaving the end of <paramref name="current"/>, turning most to the right at a shared vertex.</summary>
        private static int Next(List<(PointD From, PointD To)> pieces, Dictionary<PointD, List<int>> outgoing, bool[] used, int current)
        {
            (PointD from, PointD to) = pieces[current];
            if (!outgoing.TryGetValue(to, out List<int> candidates))
            {
                return -1;
            }

            int best = -1;
            double bestAngle = double.MaxValue;
            double inAngle = Math.Atan2(to.Y - from.Y, to.X - from.X);
            foreach (int candidate in candidates)
            {
                if (used[candidate])
                {
                    continue;
                }

                PointD next = pieces[candidate].To;
                double turn = Math.Atan2(next.Y - to.Y, next.X - to.X) - inAngle;
                while (turn <= -Math.PI)
                {
                    turn += 2 * Math.PI;
                }

                while (turn > Math.PI)
                {
                    turn -= 2 * Math.PI;
                }

                // The result lies on the right of every piece: keeping to the right separates contours that touch.
                double angle = -turn;
                if (angle < bestAngle)
                {
                    bestAngle = angle;
                    best = candidate;
                }
            }

            return best;
        }

        private static void Simplify(List<PointD> contour, double epsilon)
        {
            bool changed = true;
            while (changed && contour.Count >= 3)
            {
                changed = false;
                for (int i = 0; i < contour.Count && contour.Count >= 3; i++)
                {
                    PointD a = contour[(i + contour.Count - 1) % contour.Count], b = contour[i], c = contour[(i + 1) % contour.Count];
                    double cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
                    double dot = ((b.X - a.X) * (c.X - b.X)) + ((b.Y - a.Y) * (c.Y - b.Y));
                    double scale = Distance(a, b) + Distance(b, c);
                    if (Distance(a, b) <= epsilon || (Math.Abs(cross) <= epsilon * scale && dot > 0))
                    {
                        contour.RemoveAt(i);
                        changed = true;
                        i--;
                    }
                }
            }
        }
    }
}
