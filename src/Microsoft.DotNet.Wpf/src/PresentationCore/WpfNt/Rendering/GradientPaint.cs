// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing.Engine.Paint;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>A gradient stop: position and linear scRGB color (as PresentationCore sends them).</summary>
    internal readonly record struct GradientStopData(double Offset, MilColorF Color);

    /// <summary>
    /// WPF gradients as SDM paint sources: a 1024-entry premultiplied color ramp, sampled per pixel at the pixel
    /// center mapped back into gradient space. Supports Pad, Reflect and Repeat, and sRGB or scRGB interpolation.
    /// </summary>
    internal abstract class GradientPaint : ICanvasPaintSource
    {
        private const int RampSize = 1024;
        private readonly uint[] _ramp;
        private readonly GradientSpreadMethod _spread;
        private readonly Matrix _deviceToGradient;

        protected GradientPaint(IReadOnlyList<GradientStopData> stops, GradientSpreadMethod spread, ColorInterpolationMode interpolation, double opacity, Matrix gradientToDevice)
        {
            _spread = spread;
            _ramp = BuildRamp(stops, interpolation, opacity, out bool opaque);
            IsOpaque = opaque;
            if (gradientToDevice.HasInverse)
            {
                gradientToDevice.Invert();
                _deviceToGradient = gradientToDevice;
            }
        }

        public bool IsOpaque { get; }

        /// <summary>Describes the gradient for the GPU.</summary>
        public abstract bool TryDescribe(out CanvasPaint paint);

        /// <summary>The description of a gradient whose parameter is that of <paramref name="toUnit"/> of a point in gradient space.</summary>
        protected CanvasPaint Describe(CanvasPaintKind kind, Matrix toUnit)
        {
            Matrix m = _deviceToGradient * toUnit;
            return new CanvasPaint
            {
                Kind = kind,
                XX = m.M11,
                XY = m.M12,
                YX = m.M21,
                YY = m.M22,
                X0 = m.OffsetX,
                Y0 = m.OffsetY,
                Colors = _ramp,
                SpreadX = _spread switch { GradientSpreadMethod.Repeat => CanvasSpread.Repeat, GradientSpreadMethod.Reflect => CanvasSpread.Reflect, _ => CanvasSpread.Pad },
            };
        }

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            for (int i = 0; i < destination.Length; i++)
            {
                Point p = _deviceToGradient.Transform(new Point(x + i + 0.5, y + 0.5));
                destination[i] = Sample(Parameter(p));
            }
        }

        /// <summary>The gradient parameter (0 at the start, 1 at the end) of a point in gradient space.</summary>
        protected abstract double Parameter(Point p);

        private uint Sample(double t)
        {
            if (double.IsNaN(t))
            {
                return 0;
            }

            switch (_spread)
            {
                case GradientSpreadMethod.Repeat:
                    t -= Math.Floor(t);
                    break;
                case GradientSpreadMethod.Reflect:
                    t = Math.Abs(t) % 2;
                    if (t > 1)
                    {
                        t = 2 - t;
                    }

                    break;
                default:
                    t = Math.Clamp(t, 0, 1);
                    break;
            }

            return _ramp[(int)Math.Round(t * (RampSize - 1))];
        }

        private static uint[] BuildRamp(IReadOnlyList<GradientStopData> stops, ColorInterpolationMode interpolation, double opacity, out bool opaque)
        {
            var ramp = new uint[RampSize];
            opaque = opacity >= 1;
            if (stops.Count == 0)
            {
                opaque = false;
                return ramp;
            }

            var sorted = new List<GradientStopData>(stops);
            sorted.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            bool linear = interpolation == ColorInterpolationMode.ScRgbLinearInterpolation;
            for (int i = 0; i < RampSize; i++)
            {
                double t = (double)i / (RampSize - 1);
                int k = 0;
                while (k < sorted.Count && sorted[k].Offset < t)
                {
                    k++;
                }

                MilColorF c;
                if (k == 0)
                {
                    c = sorted[0].Color;
                }
                else if (k == sorted.Count)
                {
                    c = sorted[^1].Color;
                }
                else
                {
                    GradientStopData a = sorted[k - 1], b = sorted[k];
                    double span = b.Offset - a.Offset;
                    double f = span <= 0 ? 1 : (t - a.Offset) / span;
                    c = Lerp(a.Color, b.Color, f, linear);
                }

                double alpha = Math.Clamp(c.a * opacity, 0, 1);
                opaque &= alpha >= 1;
                double r = ColorConversion.LinearToSrgb(c.r), g = ColorConversion.LinearToSrgb(c.g), bl = ColorConversion.LinearToSrgb(c.b);
                ramp[i] = ((uint)Math.Round(alpha * 255) << 24)
                    | ((uint)Math.Round(r * alpha * 255) << 16)
                    | ((uint)Math.Round(g * alpha * 255) << 8)
                    | (uint)Math.Round(bl * alpha * 255);
            }

            return ramp;
        }

        /// <summary>Interpolates two linear scRGB colors in sRGB (WPF's default) or linear (scRGB) space.</summary>
        private static MilColorF Lerp(MilColorF a, MilColorF b, double f, bool linear)
        {
            if (linear)
            {
                return new MilColorF { r = (float)(a.r + ((b.r - a.r) * f)), g = (float)(a.g + ((b.g - a.g) * f)), b = (float)(a.b + ((b.b - a.b) * f)), a = (float)(a.a + ((b.a - a.a) * f)) };
            }

            static double S(float v) => ColorConversion.LinearToSrgb(v);
            static float L(double v) => (float)ColorConversion.SrgbToLinear(v);
            return new MilColorF
            {
                r = L(S(a.r) + ((S(b.r) - S(a.r)) * f)),
                g = L(S(a.g) + ((S(b.g) - S(a.g)) * f)),
                b = L(S(a.b) + ((S(b.b) - S(a.b)) * f)),
                a = (float)(a.a + ((b.a - a.a) * f)),
            };
        }
    }

    /// <summary>A linear gradient between two points.</summary>
    internal sealed class LinearGradientPaint : GradientPaint
    {
        private readonly Point _start;
        private readonly Vector _axis;
        private readonly double _lengthSquared;

        public LinearGradientPaint(Point start, Point end, IReadOnlyList<GradientStopData> stops, GradientSpreadMethod spread, ColorInterpolationMode interpolation, double opacity, Matrix gradientToDevice)
            : base(stops, spread, interpolation, opacity, gradientToDevice)
        {
            _start = start;
            _axis = end - start;
            _lengthSquared = _axis.LengthSquared;
        }

        public override bool TryDescribe(out CanvasPaint paint)
        {
            double x = _lengthSquared == 0 ? 0 : _axis.X / _lengthSquared, y = _lengthSquared == 0 ? 0 : _axis.Y / _lengthSquared;
            paint = Describe(CanvasPaintKind.Line, new Matrix(x, 0, y, 0, _lengthSquared == 0 ? 1 : -((_start.X * x) + (_start.Y * y)), 0));
            return true;
        }

        protected override double Parameter(Point p) => _lengthSquared == 0 ? 1 : Vector.Multiply(p - _start, _axis) / _lengthSquared;
    }

    /// <summary>A radial gradient: an ellipse (center, radii) with a focal point (the gradient origin).</summary>
    internal sealed class RadialGradientPaint : GradientPaint
    {
        private readonly Point _center;
        private readonly double _radiusX;
        private readonly double _radiusY;
        private readonly Point _origin;

        public RadialGradientPaint(Point center, double radiusX, double radiusY, Point origin, IReadOnlyList<GradientStopData> stops, GradientSpreadMethod spread, ColorInterpolationMode interpolation, double opacity, Matrix gradientToDevice)
            : base(stops, spread, interpolation, opacity, gradientToDevice)
        {
            _center = center;
            _radiusX = radiusX;
            _radiusY = radiusY;
            _origin = origin;
        }

        public override bool TryDescribe(out CanvasPaint paint)
        {
            if (_radiusX <= 0 || _radiusY <= 0)
            {
                paint = default;
                return false;
            }

            paint = Describe(CanvasPaintKind.Circle, new Matrix(1 / _radiusX, 0, 0, 1 / _radiusY, -_center.X / _radiusX, -_center.Y / _radiusY));
            paint.Focus = new System.Numerics.Vector2((float)((_origin.X - _center.X) / _radiusX), (float)((_origin.Y - _center.Y) / _radiusY));
            return true;
        }

        protected override double Parameter(Point p)
        {
            if (_radiusX <= 0 || _radiusY <= 0)
            {
                return 1;
            }

            // In unit-circle space, t is |p - f| / |q - f| where q is where the ray from the focal point f through p
            // meets the circle.
            double px = (p.X - _center.X) / _radiusX, py = (p.Y - _center.Y) / _radiusY;
            double fx = (_origin.X - _center.X) / _radiusX, fy = (_origin.Y - _center.Y) / _radiusY;
            double dx = px - fx, dy = py - fy;
            double distance = Math.Sqrt((dx * dx) + (dy * dy));
            if (distance == 0)
            {
                return 0;
            }

            dx /= distance;
            dy /= distance;

            // Solve |f + s·d| = 1 for s > 0.
            double b = (fx * dx) + (fy * dy);
            double c = (fx * fx) + (fy * fy) - 1;
            double disc = (b * b) - c;
            if (disc < 0)
            {
                return 1;
            }

            double s = -b + Math.Sqrt(disc);
            return s <= 0 ? 1 : distance / s;
        }
    }
}
