// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Geometry;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's point-at-length (CAnimationPath, behind PathGeometry.GetPointAtFractionLength and the path animations)
    // and geometry-to-geometry hit testing (behind Geometry.FillContainsWithDetail/StrokeContainsWithDetail and
    // VisualTreeHelper.HitTest with GeometryHitTestParameters).
    internal static unsafe partial class MilCore
    {
        /// <summary>Segments shorter than this are skipped, as milcore's FUZZ does.</summary>
        private const double LengthFuzz = 1e-6;

        internal static int MilUtility_GetPointAtLengthFraction(MilMatrix3x2D* pMatrix, FillRule fillRule, byte* pPathData, uint nSize, double rFraction, out Point pt, out Point vecTangent)
        {
            pt = default;
            vecTangent = default;
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule).Transformed(ToMatrix(pMatrix));
            var segments = new List<AnimationSegment>();
            double total = 0;
            foreach (PathFigureData figure in path.Figures)
            {
                Point start = figure.Start;
                foreach (PathSegmentData segment in figure.Segments)
                {
                    total = AddSegment(segments, start, segment, total);
                    start = segment.End;
                }

                if (figure.IsClosed && figure.Segments.Count > 0 && start != figure.Start)
                {
                    total = AddSegment(segments, start, PathSegmentData.Line(figure.Start), total);
                }
            }

            if (segments.Count == 0)
            {
                // milcore fails on a path without a segment of nonzero length.
                return HResult.InvalidArgument;
            }

            double length = double.IsNaN(rFraction) ? 0 : Math.Clamp(rFraction, 0, 1) * total;
            int index = segments.Count - 1;
            if (rFraction <= 0)
            {
                index = 0;
            }
            else if (rFraction < 1)
            {
                int low = 0, high = segments.Count - 1;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (segments[mid].BaseLength + segments[mid].Length < length)
                    {
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid;
                    }
                }

                index = low;
            }

            AnimationSegment s = segments[index];
            s.PointAt(length - s.BaseLength, out pt, out vecTangent);
            return HResult.Ok;
        }

        private static double AddSegment(List<AnimationSegment> segments, Point start, PathSegmentData data, double total)
        {
            AnimationSegment segment = data.IsBezier
                ? AnimationSegment.Curve(start, data.P1, data.P2, data.P3)
                : AnimationSegment.Line(start, data.P1);
            if (segment is null || segment.Length < LengthFuzz)
            {
                return total;
            }

            segment.BaseLength = total;
            segments.Add(segment);
            return total + segment.Length;
        }

        /// <summary>A line or cubic Bézier with its arc length (Gauss–Legendre quadrature over subintervals).</summary>
        private sealed class AnimationSegment
        {
            private const int Pieces = 16;

            // 5-point Gauss–Legendre nodes and weights on [-1, 1].
            private static readonly double[] s_nodes = { 0, -0.5384693101056831, 0.5384693101056831, -0.9061798459386640, 0.9061798459386640 };
            private static readonly double[] s_weights = { 0.5688888888888889, 0.4786286704993665, 0.4786286704993665, 0.2369268850561891, 0.2369268850561891 };

            private Point _p0, _p1, _p2, _p3;
            private bool _isCurve;
            private Vector _tangent;

            // Cumulative lengths at the piece boundaries t = i / Pieces (curves).
            private double[] _cumulative;

            internal double BaseLength { get; set; }

            internal double Length { get; private set; }

            internal static AnimationSegment Line(Point p0, Point p1)
            {
                Vector v = p1 - p0;
                double length = v.Length;
                return new AnimationSegment { _p0 = p0, _p1 = p1, Length = length, _tangent = length > 0 ? v / length : default };
            }

            internal static AnimationSegment Curve(Point p0, Point p1, Point p2, Point p3)
            {
                var segment = new AnimationSegment { _isCurve = true, _p0 = p0, _p1 = p1, _p2 = p2, _p3 = p3 };

                // The start tangent; milcore falls back to the next control points when the first coincide.
                Vector t = p1 - p0;
                if (t.Length < LengthFuzz)
                {
                    t = p2 - p1;
                }

                if (t.Length < LengthFuzz)
                {
                    t = p3 - p1;
                }

                if (t.Length < LengthFuzz)
                {
                    return null;
                }

                t.Normalize();
                segment._tangent = t;
                segment._cumulative = new double[Pieces + 1];
                for (int i = 0; i < Pieces; i++)
                {
                    segment._cumulative[i + 1] = segment._cumulative[i] + segment.Integrate((double)i / Pieces, (double)(i + 1) / Pieces);
                }

                segment.Length = segment._cumulative[Pieces];
                return segment;
            }

            internal void PointAt(double length, out Point point, out Point tangent)
            {
                if (!_isCurve)
                {
                    point = length <= 0 ? _p0 : _p0 + (_tangent * Math.Min(length, Length));
                    tangent = (Point)_tangent;
                    return;
                }

                double t = ParameterAt(Math.Clamp(length, 0, Length));
                double s = 1 - t;
                point = new Point(
                    (s * s * s * _p0.X) + (3 * s * s * t * _p1.X) + (3 * s * t * t * _p2.X) + (t * t * t * _p3.X),
                    (s * s * s * _p0.Y) + (3 * s * s * t * _p1.Y) + (3 * s * t * t * _p2.Y) + (t * t * t * _p3.Y));
                Vector d = Derivative(t);
                if (d.Length > LengthFuzz)
                {
                    d.Normalize();
                    tangent = (Point)d;
                }
                else
                {
                    tangent = (Point)_tangent;
                }
            }

            private double ParameterAt(double length)
            {
                // The piece holding the length, then Newton's method on the arc length from the piece start, kept
                // inside a shrinking bracket (bisection when a step leaves it).
                int piece = Array.BinarySearch(_cumulative, length);
                piece = piece >= 0 ? Math.Min(piece, Pieces - 1) : Math.Clamp(~piece - 1, 0, Pieces - 1);
                double start = (double)piece / Pieces, low = start, high = (double)(piece + 1) / Pieces;
                double target = length - _cumulative[piece];
                double pieceLength = _cumulative[piece + 1] - _cumulative[piece];
                double t = pieceLength > 0 ? start + ((high - start) * (target / pieceLength)) : start;
                for (int i = 0; i < 30; i++)
                {
                    double f = Integrate(start, t) - target;
                    if (Math.Abs(f) < 1e-9 * Math.Max(1, Length))
                    {
                        break;
                    }

                    if (f > 0)
                    {
                        high = t;
                    }
                    else
                    {
                        low = t;
                    }

                    double speed = Derivative(t).Length;
                    double next = speed > 1e-12 ? t - (f / speed) : double.NaN;
                    t = next > low && next < high ? next : (low + high) / 2;
                }

                return Math.Clamp(t, 0, 1);
            }

            private Vector Derivative(double t)
            {
                double s = 1 - t;
                return (3 * s * s * (_p1 - _p0)) + (6 * s * t * (_p2 - _p1)) + (3 * t * t * (_p3 - _p2));
            }

            private double Integrate(double from, double to)
            {
                double half = (to - from) / 2, mid = (to + from) / 2, sum = 0;
                for (int i = 0; i < s_nodes.Length; i++)
                {
                    sum += s_weights[i] * Derivative(mid + (half * s_nodes[i])).Length;
                }

                return sum * half;
            }
        }

        internal static int MilUtility_PathGeometryHitTestPathGeometry(MilMatrix3x2D* pMatrix1, FillRule fillRule1, byte* pPathData1, uint nSize1, MilMatrix3x2D* pMatrix2, FillRule fillRule2, byte* pPathData2, uint nSize2, double rTolerance, bool fRelative, IntersectionDetail* pDetail)
        {
            double tolerance = Tolerance(rTolerance);
            Engine.Polygon a = WpfPath.FromMilData(pPathData1, nSize1, fillRule1).Transformed(ToMatrix(pMatrix1)).ToPolygon(tolerance);
            Engine.Polygon b = WpfPath.FromMilData(pPathData2, nSize2, fillRule2).Transformed(ToMatrix(pMatrix2)).ToPolygon(tolerance);
            *pDetail = IntersectionOf(a, b);
            return HResult.Ok;
        }

        /// <summary>
        /// How the fill of <paramref name="b"/> relates to the fill of <paramref name="a"/>: from the areas of both and of
        /// their intersection (exact on the flattened polygons).
        /// </summary>
        internal static IntersectionDetail IntersectionOf(Engine.Polygon a, Engine.Polygon b)
        {
            double areaA = Area(PolygonBoolean.Combine(a, new Engine.Polygon(Engine.FillRule.NonZero), GeometryCombineMode.Union));
            double areaB = Area(PolygonBoolean.Combine(b, new Engine.Polygon(Engine.FillRule.NonZero), GeometryCombineMode.Union));
            if (areaA <= 0 || areaB <= 0)
            {
                return IntersectionDetail.Empty;
            }

            double common = Area(PolygonBoolean.Combine(a, b, GeometryCombineMode.Intersect));
            double epsilon = 1e-6 * Math.Max(areaA, areaB);
            if (common <= epsilon)
            {
                return IntersectionDetail.Empty;
            }

            if (common >= areaB - epsilon)
            {
                return IntersectionDetail.FullyContains;
            }

            if (common >= areaA - epsilon)
            {
                return IntersectionDetail.FullyInside;
            }

            return IntersectionDetail.Intersects;
        }

        /// <summary>The area of non-overlapping contours (as <see cref="PolygonBoolean.Combine"/> returns).</summary>
        private static double Area(List<System.Drawing.PointF[]> contours)
        {
            double area = 0;
            foreach (System.Drawing.PointF[] contour in contours)
            {
                double sum = 0;
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    sum += ((double)contour[j].X * contour[i].Y) - ((double)contour[i].X * contour[j].Y);
                }

                area += Math.Abs(sum / 2);
            }

            return area;
        }
    }
}
