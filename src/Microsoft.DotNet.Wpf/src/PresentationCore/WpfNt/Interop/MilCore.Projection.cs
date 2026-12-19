// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Interop
{
    // milcore's projected bounds of a 3D box (3dutils.cpp, CalcProjectedBounds): the bounds of Viewport3DVisual and of
    // GeneralTransform3DTo2D.TransformBounds. The box's edges are clipped to the camera's near and far planes in
    // homogeneous space, then divided by w.
    internal static partial class MilCore
    {
        private static readonly int[,] s_boxEdges =
        {
            { 0, 1 }, { 1, 3 }, { 3, 2 }, { 2, 0 }, // z = min
            { 4, 5 }, { 5, 7 }, { 7, 6 }, { 6, 4 }, // z = max
            { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },
        };

        internal static int MIL3DCalcProjected2DBounds(ref D3DMATRIX pFullTransform3D, ref MILUtilities.MILRect3D pboxBounds, out MILUtilities.MilRectF prcDestRect)
        {
            // Infinite until computed (milcore's SetInfinite), for non-finite transforms.
            prcDestRect = new MILUtilities.MilRectF { Left = -float.MaxValue / 2, Top = -float.MaxValue / 2, Right = float.MaxValue / 2, Bottom = float.MaxValue / 2 };
            D3DMATRIX m = pFullTransform3D;
            MILUtilities.MILRect3D box = pboxBounds;
            Span<double> x = stackalloc double[8], y = stackalloc double[8], z = stackalloc double[8], w = stackalloc double[8];
            for (int i = 0; i < 8; i++)
            {
                double px = box.X + ((i & 1) != 0 ? box.LengthX : 0);
                double py = box.Y + ((i & 2) != 0 ? box.LengthY : 0);
                double pz = box.Z + ((i & 4) != 0 ? box.LengthZ : 0);
                x[i] = (px * m._11) + (py * m._21) + (pz * m._31) + m._41;
                y[i] = (px * m._12) + (py * m._22) + (pz * m._32) + m._42;
                z[i] = (px * m._13) + (py * m._23) + (pz * m._33) + m._43;
                w[i] = (px * m._14) + (py * m._24) + (pz * m._34) + m._44;
                if (!(double.IsFinite(x[i]) && double.IsFinite(y[i]) && double.IsFinite(z[i]) && double.IsFinite(w[i])))
                {
                    return HResult.Ok;
                }
            }

            bool first = true;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            const double Eps = 0.0001;
            for (int e = 0; e < 12; e++)
            {
                int a = s_boxEdges[e, 0], b = s_boxEdges[e, 1];

                // Boundary coordinates (inside when >= 0) for the planes z = -eps and z = 1 + eps (in units of w).
                double nearA = (Eps * w[a]) + z[a], nearB = (Eps * w[b]) + z[b];
                double farA = ((1 + Eps) * w[a]) - z[a], farB = ((1 + Eps) * w[b]) - z[b];
                double t0 = 0, t1 = 1;
                if (!ClipParameter(nearA, nearB, ref t0, ref t1) || !ClipParameter(farA, farB, ref t0, ref t1))
                {
                    continue;
                }

                foreach (double t in stackalloc double[] { t0, t1 })
                {
                    double px = x[a] + ((x[b] - x[a]) * t), py = y[a] + ((y[b] - y[a]) * t), pw = w[a] + ((w[b] - w[a]) * t);
                    if (pw == 0)
                    {
                        minX = minY = -float.MaxValue / 2;
                        maxX = maxY = float.MaxValue / 2;
                        first = false;
                        continue;
                    }

                    px /= pw;
                    py /= pw;
                    if (first)
                    {
                        minX = maxX = px;
                        minY = maxY = py;
                        first = false;
                    }
                    else
                    {
                        minX = Math.Min(minX, px);
                        maxX = Math.Max(maxX, px);
                        minY = Math.Min(minY, py);
                        maxY = Math.Max(maxY, py);
                    }
                }
            }

            // Nothing in front of the camera: an empty rectangle at the origin.
            prcDestRect = new MILUtilities.MilRectF { Left = (float)minX, Top = (float)minY, Right = (float)maxX, Bottom = (float)maxY };
            return HResult.Ok;
        }

        /// <summary>Clips the parameter range of a segment to the side of a plane where its boundary coordinate is >= 0.</summary>
        private static bool ClipParameter(double bc0, double bc1, ref double t0, ref double t1)
        {
            if (bc0 < 0 && bc1 < 0)
            {
                return false;
            }

            if (bc0 < 0)
            {
                t0 = Math.Max(t0, bc0 / (bc0 - bc1));
            }
            else if (bc1 < 0)
            {
                t1 = Math.Min(t1, bc0 / (bc0 - bc1));
            }

            return t0 <= t1;
        }
    }
}
