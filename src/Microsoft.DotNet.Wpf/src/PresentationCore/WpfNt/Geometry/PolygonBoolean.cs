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
    /// Boolean operations on flattened polygons by a scanline sweep: the plane is cut into horizontal bands at every
    /// vertex and edge crossing, each band's spans are classified with both polygons' fill rules, and the spans that
    /// belong to the result become trapezoids, merged across bands while their edges continue. The result is exact for
    /// the area (fill, hit testing, clipping); its figures are trapezoids rather than the inputs' outlines.
    /// </summary>
    internal static class PolygonBoolean
    {
        private const double Epsilon = 1e-9;

        private readonly record struct Edge(double X0, double Y0, double X1, double Y1, int Source, int Winding)
        {
            public double XAt(double y) => Y1 == Y0 ? X0 : X0 + ((X1 - X0) * (y - Y0) / (Y1 - Y0));
        }

        /// <summary>Combines two polygons; returns the result's contours (closed, nonzero, non-overlapping).</summary>
        public static List<PointF[]> Combine(Engine.Polygon a, Engine.Polygon b, GeometryCombineMode mode)
        {
            var edges = new List<Edge>();
            AddEdges(edges, a, 0);
            AddEdges(edges, b, 1);
            bool evenOddA = a.FillRule == Engine.FillRule.EvenOdd;
            bool evenOddB = b.FillRule == Engine.FillRule.EvenOdd;

            var ys = new List<double>(edges.Count * 2);
            foreach (Edge e in edges)
            {
                ys.Add(e.Y0);
                ys.Add(e.Y1);
            }

            // Edge crossings split bands so that every band's edges keep their order.
            for (int i = 0; i < edges.Count; i++)
            {
                for (int j = i + 1; j < edges.Count; j++)
                {
                    if (Intersect(edges[i], edges[j], out double y))
                    {
                        ys.Add(y);
                    }
                }
            }

            ys.Sort();
            var bands = new List<double>(ys.Count);
            foreach (double y in ys)
            {
                if (bands.Count == 0 || y - bands[^1] > Epsilon)
                {
                    bands.Add(y);
                }
            }

            var result = new List<PointF[]>();
            var open = new Dictionary<(int, int), Trapezoid>();
            var next = new Dictionary<(int, int), Trapezoid>();
            var active = new List<(double X, int Index)>();
            for (int band = 0; band + 1 < bands.Count; band++)
            {
                double top = bands[band];
                double bottom = bands[band + 1];
                double middle = (top + bottom) / 2;
                active.Clear();
                for (int i = 0; i < edges.Count; i++)
                {
                    Edge e = edges[i];
                    if (e.Y0 <= middle && e.Y1 >= middle)
                    {
                        active.Add((e.XAt(middle), i));
                    }
                }

                active.Sort((p, q) => p.X.CompareTo(q.X));
                int windA = 0, windB = 0;
                bool inside = false;
                int left = -1;
                next.Clear();
                foreach ((double _, int index) in active)
                {
                    Edge e = edges[index];
                    if (e.Source == 0)
                    {
                        windA += e.Winding;
                    }
                    else
                    {
                        windB += e.Winding;
                    }

                    bool inA = evenOddA ? (windA & 1) != 0 : windA != 0;
                    bool inB = evenOddB ? (windB & 1) != 0 : windB != 0;
                    bool nowInside = mode switch
                    {
                        GeometryCombineMode.Union => inA || inB,
                        GeometryCombineMode.Intersect => inA && inB,
                        GeometryCombineMode.Xor => inA != inB,
                        _ => inA && !inB,
                    };

                    if (nowInside && !inside)
                    {
                        left = index;
                    }
                    else if (!nowInside && inside)
                    {
                        var key = (left, index);
                        if (open.Remove(key, out Trapezoid trapezoid) && Math.Abs(trapezoid.Bottom - top) <= Epsilon)
                        {
                            trapezoid.Bottom = bottom;
                        }
                        else
                        {
                            trapezoid = new Trapezoid { Left = left, Right = index, Top = top, Bottom = bottom };
                        }

                        next[key] = trapezoid;
                    }

                    inside = nowInside;
                }

                // Trapezoids whose edges do not continue are finished.
                foreach (Trapezoid finished in open.Values)
                {
                    Emit(result, edges, finished);
                }

                (open, next) = (next, open);
            }

            foreach (Trapezoid finished in open.Values)
            {
                Emit(result, edges, finished);
            }

            return result;
        }

        private sealed class Trapezoid
        {
            public int Left;
            public int Right;
            public double Top;
            public double Bottom;
        }

        private static void Emit(List<PointF[]> result, List<Edge> edges, Trapezoid t)
        {
            Edge left = edges[t.Left];
            Edge right = edges[t.Right];
            var points = new List<PointF>(4)
            {
                new((float)left.XAt(t.Top), (float)t.Top),
            };
            AddDistinct(points, new PointF((float)right.XAt(t.Top), (float)t.Top));
            AddDistinct(points, new PointF((float)right.XAt(t.Bottom), (float)t.Bottom));
            AddDistinct(points, new PointF((float)left.XAt(t.Bottom), (float)t.Bottom));
            if (points.Count >= 3)
            {
                result.Add(points.ToArray());
            }
        }

        private static void AddDistinct(List<PointF> points, PointF point)
        {
            if (points[^1] != point && (points.Count < 3 || points[0] != point))
            {
                points.Add(point);
            }
        }

        private static void AddEdges(List<Edge> edges, Engine.Polygon polygon, int source)
        {
            foreach (PointF[] contour in polygon.Contours)
            {
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    PointF p = contour[j];
                    PointF q = contour[i];
                    if (Math.Abs(p.Y - q.Y) <= Epsilon)
                    {
                        continue;
                    }

                    edges.Add(p.Y < q.Y
                        ? new Edge(p.X, p.Y, q.X, q.Y, source, 1)
                        : new Edge(q.X, q.Y, p.X, p.Y, source, -1));
                }
            }
        }

        private static bool Intersect(in Edge a, in Edge b, out double y)
        {
            y = 0;
            double top = Math.Max(a.Y0, b.Y0);
            double bottom = Math.Min(a.Y1, b.Y1);
            if (bottom - top <= Epsilon)
            {
                return false;
            }

            // Difference of the x positions at the shared band's ends: a sign change means a crossing inside.
            double d0 = a.XAt(top) - b.XAt(top);
            double d1 = a.XAt(bottom) - b.XAt(bottom);
            if ((d0 < 0 && d1 > 0) || (d0 > 0 && d1 < 0))
            {
                y = top + ((bottom - top) * d0 / (d0 - d1));
                return y - top > Epsilon && bottom - y > Epsilon;
            }

            return false;
        }
    }
}
