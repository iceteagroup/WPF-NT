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
    // milcore's geometry utilities (MilUtility_*), on WPF NT's geometry model and the SDM stroker.
    // Bounds, hit tests and areas are computed on flattened curves (WPF's tolerance); boolean operations, widening and
    // outlining come with the port of WpfGfx/core/geometry (docs/PLAN.md, section 4.6).
    internal static unsafe partial class MilCore
    {
        internal static int MilUtility_PathGeometryBounds(
            MIL_PEN_DATA* pPenData,
            double* pDashArray,
            MilMatrix3x2D* pWorldMatrix,
            FillRule fillRule,
            byte* pPathData,
            uint nSize,
            MilMatrix3x2D* pGeometryMatrix,
            double rTolerance,
            bool fRelative,
            bool fSkipHollows,
            MilRectD* pBounds)
        {
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule);
            *pBounds = ToMilRect(Bounds(path, pPenData, pDashArray, pWorldMatrix, pGeometryMatrix, rTolerance));
            return HResult.Ok;
        }

        internal static int MilUtility_PolygonBounds(
            MilMatrix3x2D* pWorldMatrix,
            MIL_PEN_DATA* pPenData,
            double* pDashArray,
            Point* pPoints,
            byte* pTypes,
            uint pointCount,
            uint segmentCount,
            MilMatrix3x2D* pGeometryMatrix,
            double rTolerance,
            bool fRelative,
            bool fSkipHollows,
            Rect* pBounds)
        {
            WpfPath path = FromPolygon(pPoints, pTypes, pointCount, segmentCount);
            *pBounds = Bounds(path, pPenData, pDashArray, pWorldMatrix, pGeometryMatrix, rTolerance);
            return HResult.Ok;
        }

        internal static int MilUtility_PathGeometryHitTest(
            MilMatrix3x2D* pMatrix,
            MIL_PEN_DATA* pPenData,
            double* pDashArray,
            FillRule fillRule,
            byte* pPathData,
            uint nSize,
            double rTolerance,
            bool fRelative,
            Point* pHitPoint,
            out bool pDoesContain)
        {
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule);
            pDoesContain = HitTest(path, pMatrix, pPenData, pDashArray, rTolerance, *pHitPoint);
            return HResult.Ok;
        }

        internal static int MilUtility_PolygonHitTest(
            MilMatrix3x2D* pGeometryMatrix,
            MIL_PEN_DATA* pPenData,
            double* pDashArray,
            Point* pPoints,
            byte* pTypes,
            uint cPoints,
            uint cSegments,
            double rTolerance,
            bool fRelative,
            Point* pHitPoint,
            out bool pDoesContain)
        {
            WpfPath path = FromPolygon(pPoints, pTypes, cPoints, cSegments);
            pDoesContain = HitTest(path, pGeometryMatrix, pPenData, pDashArray, rTolerance, *pHitPoint);
            return HResult.Ok;
        }

        internal static int MilUtility_GeometryGetArea(FillRule fillRule, byte* pPathData, uint nSize, MilMatrix3x2D* pMatrix, double rTolerance, bool fRelative, double* pArea)
        {
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule).Transformed(ToMatrix(pMatrix));
            Engine.Polygon polygon = path.ToPolygon(Tolerance(rTolerance));
            double area = 0;
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                double sum = 0;
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    sum += ((double)contour[j].X * contour[i].Y) - ((double)contour[i].X * contour[j].Y);
                }

                area += sum / 2;
            }

            *pArea = Math.Abs(area);
            return HResult.Ok;
        }

        internal static void MilUtility_ArcToBezier(Point ptStart, Size rRadii, double rRotation, bool fLargeArc, SweepDirection fSweepUp, Point ptEnd, MilMatrix3x2D* pMatrix, Point* pPt, out int cPieces)
        {
            Point[] points = WpfPath.ArcToBeziers(ptStart, ptEnd, rRadii, rRotation, fLargeArc, fSweepUp == SweepDirection.Clockwise);
            if (points.Length == 0)
            {
                // A straight line: milcore reports -1 pieces and the end point.
                cPieces = -1;
                pPt[0] = ptEnd;
                return;
            }

            Matrix matrix = ToMatrix(pMatrix);
            cPieces = points.Length / 3;
            for (int i = 0; i < points.Length; i++)
            {
                pPt[i] = matrix.Transform(points[i]);
            }
        }

        private static Rect Bounds(WpfPath path, MIL_PEN_DATA* pen, double* dashes, MilMatrix3x2D* world, MilMatrix3x2D* geometry, double tolerance)
        {
            Matrix toOutput = ToMatrix(geometry) * ToMatrix(world);
            if (pen != null && pen->Thickness > 0)
            {
                Engine.Polygon outline = PenStroker.Outline(path.Transformed(ToMatrix(geometry)), PenData.FromMil(pen, dashes), ToMatrix(world), Tolerance(tolerance));
                return PolygonBounds(outline);
            }

            return path.Transformed(toOutput).GetBounds(Tolerance(tolerance));
        }

        private static bool HitTest(WpfPath path, MilMatrix3x2D* matrix, MIL_PEN_DATA* pen, double* dashes, double tolerance, Point point)
        {
            Engine.Polygon polygon = pen != null
                ? PenStroker.Outline(path, PenData.FromMil(pen, dashes), ToMatrix(matrix), Tolerance(tolerance))
                : path.Transformed(ToMatrix(matrix)).ToPolygon(Tolerance(tolerance));
            return Contains(polygon, point);
        }

        /// <summary>Whether a point is inside a polygon (its fill rule).</summary>
        internal static bool Contains(Engine.Polygon polygon, Point point)
        {
            int winding = 0;
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
                {
                    double x0 = contour[j].X, y0 = contour[j].Y, x1 = contour[i].X, y1 = contour[i].Y;
                    if ((y0 <= point.Y) != (y1 <= point.Y))
                    {
                        double x = x0 + ((point.Y - y0) * (x1 - x0) / (y1 - y0));
                        if (x > point.X)
                        {
                            winding += y1 > y0 ? 1 : -1;
                        }
                    }
                }
            }

            return polygon.FillRule == Engine.FillRule.EvenOdd ? (winding & 1) != 0 : winding != 0;
        }

        private static Rect PolygonBounds(Engine.Polygon polygon)
        {
            if (polygon.Contours.Count == 0)
            {
                return Rect.Empty;
            }

            System.Drawing.RectangleF b = polygon.GetBounds();
            return new Rect(b.X, b.Y, b.Width, b.Height);
        }

        /// <summary>Builds a single-figure path from milcore's polygon form (points and per-segment types).</summary>
        private static WpfPath FromPolygon(Point* points, byte* types, uint pointCount, uint segmentCount)
        {
            var path = new WpfPath { FillRule = FillRule.Nonzero };
            if (pointCount == 0)
            {
                return path;
            }

            var figure = new PathFigureData { Start = points[0] };
            uint p = 1;
            for (uint s = 0; s < segmentCount && p < pointCount; s++)
            {
                var flags = (MILCoreSegFlags)types[s];
                bool stroked = (flags & MILCoreSegFlags.SegIsAGap) == 0;
                if (s == 0 && (flags & MILCoreSegFlags.SegClosed) != 0)
                {
                    figure.IsClosed = true;
                }

                if ((flags & MILCoreSegFlags.SegTypeMask) == MILCoreSegFlags.SegTypeBezier && p + 2 < pointCount)
                {
                    figure.Segments.Add(PathSegmentData.Bezier(points[p], points[p + 1], points[p + 2], stroked));
                    p += 3;
                }
                else
                {
                    figure.Segments.Add(PathSegmentData.Line(points[p], stroked));
                    p++;
                }
            }

            path.Figures.Add(figure);
            return path;
        }

        /// <summary>WPF's default flattening tolerance (0.25) when none is given.</summary>
        private static double Tolerance(double tolerance) => tolerance > 0 && double.IsFinite(tolerance) ? tolerance : 0.25;

        internal static Matrix ToMatrix(MilMatrix3x2D* m) =>
            m == null ? Matrix.Identity : new Matrix(m->S_11, m->S_12, m->S_21, m->S_22, m->DX, m->DY);

        private static MilRectD ToMilRect(Rect rect) =>
            rect.IsEmpty ? MilRectD.Empty : new MilRectD(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }
}

namespace MS.Internal.WpfNt.Interop
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Media;
    using System.Windows.Media.Composition;
    using MS.Internal.WpfNt.Geometry;
    using Engine = System.Drawing.Engine.Geometry;

    // Geometry operations producing figures (combine, flatten, widen, outline): results are flattened polygons
    // (docs/PLAN.md, section 4.6: curve-preserving results come with the WpfGfx geometry port). Combine and outline
    // return the result's boundary (PolygonOutline), so the figures can be stroked.
    internal static unsafe partial class MilCore
    {
        internal static int MilUtility_PathGeometryCombine(MilMatrix3x2D* pMatrix, MilMatrix3x2D* pMatrix1, FillRule fillRule1, byte* pPathData1, uint nSize1, MilMatrix3x2D* pMatrix2, FillRule fillRule2, byte* pPathData2, uint nSize2, double rTolerance, bool fRelative, PathGeometry.AddFigureToListDelegate addFigureCallback, GeometryCombineMode combineMode, out FillRule resultFillRule)
        {
            System.Windows.Media.Matrix world = ToMatrix(pMatrix);
            double tolerance = Tolerance(rTolerance);
            Engine.Polygon a = WpfPath.FromMilData(pPathData1, nSize1, fillRule1).Transformed(ToMatrix(pMatrix1) * world).ToPolygon(tolerance);
            Engine.Polygon b = WpfPath.FromMilData(pPathData2, nSize2, fillRule2).Transformed(ToMatrix(pMatrix2) * world).ToPolygon(tolerance);
            EmitContours(PolygonOutline.Combine(a, b, combineMode), addFigureCallback, closed: true);
            resultFillRule = FillRule.Nonzero;
            return HResult.Ok;
        }

        internal static int MilUtility_PathGeometryFlatten(MilMatrix3x2D* pMatrix, FillRule fillRule, byte* pPathData, uint nSize, double rTolerance, bool fRelative, PathGeometry.AddFigureToListDelegate addFigureCallback, out FillRule resultFillRule)
        {
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule).Transformed(ToMatrix(pMatrix));
            var points = new List<System.Drawing.PointF>();
            foreach (PathFigureData figure in path.Figures)
            {
                points.Clear();
                WpfPath.Flatten(figure, Tolerance(rTolerance), points);
                EmitFigure(points.ToArray(), addFigureCallback, figure.IsFilled, figure.IsClosed);
            }

            resultFillRule = fillRule;
            return HResult.Ok;
        }

        internal static int MilUtility_PathGeometryWiden(MIL_PEN_DATA* pPenData, double* pDashArray, MilMatrix3x2D* pMatrix, FillRule fillRule, byte* pPathData, uint nSize, double rTolerance, bool fRelative, PathGeometry.AddFigureToListDelegate addFigureCallback, out FillRule widenedFillRule)
        {
            WpfPath path = WpfPath.FromMilData(pPathData, nSize, fillRule);
            Engine.Polygon outline = PenStroker.Outline(path, PenData.FromMil(pPenData, pDashArray), ToMatrix(pMatrix), Tolerance(rTolerance));
            EmitContours(outline.Contours, addFigureCallback, closed: true);
            widenedFillRule = FillRule.Nonzero;
            return HResult.Ok;
        }

        internal static int MilUtility_PathGeometryOutline(MilMatrix3x2D* pMatrix, FillRule fillRule, byte* pPathData, uint nSize, double rTolerance, bool fRelative, PathGeometry.AddFigureToListDelegate addFigureCallback, out FillRule outlinedFillRule)
        {
            Engine.Polygon polygon = WpfPath.FromMilData(pPathData, nSize, fillRule).Transformed(ToMatrix(pMatrix)).ToPolygon(Tolerance(rTolerance));
            EmitContours(PolygonOutline.Combine(polygon, new Engine.Polygon(Engine.FillRule.NonZero), GeometryCombineMode.Union), addFigureCallback, closed: true);
            outlinedFillRule = FillRule.Nonzero;
            return HResult.Ok;
        }

        private static void EmitContours(IEnumerable<System.Drawing.PointF[]> contours, PathGeometry.AddFigureToListDelegate callback, bool closed)
        {
            foreach (System.Drawing.PointF[] contour in contours)
            {
                EmitFigure(contour, callback, isFilled: true, closed);
            }
        }

        private static void EmitFigure(System.Drawing.PointF[] points, PathGeometry.AddFigureToListDelegate callback, bool isFilled, bool closed)
        {
            if (points.Length < 2)
            {
                return;
            }

            var milPoints = new MilPoint2F[points.Length];
            var types = new byte[points.Length - 1];
            for (int i = 0; i < points.Length; i++)
            {
                milPoints[i] = new MilPoint2F { X = points[i].X, Y = points[i].Y };
            }

            types.AsSpan().Fill((byte)MILCoreSegFlags.SegTypeLine);
            fixed (MilPoint2F* p = milPoints)
            fixed (byte* t = types)
            {
                callback(isFilled, closed, p, (uint)milPoints.Length, t, (uint)types.Length);
            }
        }
    }
}
