// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Themes.Neumorphic
{
    /// <summary>How a <see cref="SoftBorder"/> stands on the surface.</summary>
    public enum SoftShape
    {
        /// <summary>Level with the surface: no shadows.</summary>
        Flat,

        /// <summary>Raised from the surface: light on the top left, shade on the bottom right, outside the border.</summary>
        Raised,

        /// <summary>Sunk into the surface: shade inside the top left edge, light inside the bottom right edge.</summary>
        Inset,
    }

    /// <summary>
    /// A border of the neumorphic theme: raised from the surface or sunk into it by two soft shadows, lit from the top
    /// left. The shadows are vector drawing, layers of rounded rectangles that add up to a blurred edge, so they need no
    /// effect or bitmap and follow the DPI. A raised border draws its shadows outside its bounds, up to
    /// <see cref="Depth"/> pixels: leave room around it where a parent clips. All corners have the radius of the top
    /// left one. Without a <see cref="Border.Background"/> it draws no shadows.
    /// </summary>
    public class SoftBorder : Border
    {
        /// <summary>The key of the light of raised borders in the theme's palette, a <see cref="Color"/>.</summary>
        private const string LightKey = "Neumorphic.Color.ShadowLight";
        private const string DarkKey = "Neumorphic.Color.ShadowDark";
        private const string InsetLightKey = "Neumorphic.Color.InsetLight";
        private const string InsetDarkKey = "Neumorphic.Color.InsetDark";

        private const int MaxLayers = 14;

        // Frozen brushes by color: every border of a theme draws with the same few.
        [ThreadStatic]
        private static Dictionary<Color, SolidColorBrush> t_brushes;

        public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
            nameof(Shape), typeof(SoftShape), typeof(SoftBorder),
            new FrameworkPropertyMetadata(SoftShape.Flat, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(
            nameof(Depth), typeof(double), typeof(SoftBorder),
            new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender),
            value => value is double d && d >= 0 && !double.IsInfinity(d));

        private static readonly DependencyProperty LightProperty = RegisterColor("Light");
        private static readonly DependencyProperty DarkProperty = RegisterColor("Dark");
        private static readonly DependencyProperty InsetLightProperty = RegisterColor("InsetLight");
        private static readonly DependencyProperty InsetDarkProperty = RegisterColor("InsetDark");

        public SoftBorder()
        {
            SetResourceReference(LightProperty, LightKey);
            SetResourceReference(DarkProperty, DarkKey);
            SetResourceReference(InsetLightProperty, InsetLightKey);
            SetResourceReference(InsetDarkProperty, InsetDarkKey);
        }

        /// <summary>Flat, raised or inset.</summary>
        public SoftShape Shape
        {
            get => (SoftShape)GetValue(ShapeProperty);
            set => SetValue(ShapeProperty, value);
        }

        /// <summary>How far the shadows reach from the edge, in pixels: the height or the depth of the border.</summary>
        public double Depth
        {
            get => (double)GetValue(DepthProperty);
            set => SetValue(DepthProperty, value);
        }

        private static DependencyProperty RegisterColor(string name) => DependencyProperty.Register(
            name, typeof(Color), typeof(SoftBorder),
            new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

        protected override void OnRender(DrawingContext dc)
        {
            var bounds = new Rect(RenderSize);
            double depth = Depth;
            SoftShape shape = Background is null || depth <= 0 || bounds.Width <= 0 || bounds.Height <= 0 ? SoftShape.Flat : Shape;
            double radius = Math.Min(CornerRadius.TopLeft, Math.Min(bounds.Width, bounds.Height) / 2);

            if (shape == SoftShape.Raised)
            {
                DrawOuter(dc, bounds, radius, depth, (Color)GetValue(LightProperty), -1);
                DrawOuter(dc, bounds, radius, depth, (Color)GetValue(DarkProperty), 1);
            }

            base.OnRender(dc);

            if (shape == SoftShape.Inset)
            {
                // Within the border line.
                double line = BorderBrush is null ? 0 : BorderThickness.Left;
                Rect inside = Rect.Inflate(bounds, -Math.Min(line, bounds.Width / 2), -Math.Min(line, bounds.Height / 2));
                double r = Math.Max(0, radius - line);
                var clip = new RectangleGeometry(inside, r, r);
                clip.Freeze();
                dc.PushClip(clip);
                DrawInner(dc, inside, r, depth, (Color)GetValue(InsetDarkProperty), 1);
                DrawInner(dc, inside, r, depth, (Color)GetValue(InsetLightProperty), -1);
                dc.Pop();
            }
        }

        /// <summary>The offset of the shadow from the shape, and how far its blur reaches to each side of its edge.</summary>
        private static (double Offset, double Blur) Measure(double depth) => (depth * 0.35, depth * 0.65);

        /// <summary>How much of the shadow's color is there <paramref name="distance"/> outside the edge of the shadow.</summary>
        private static double Coverage(double distance, double blur)
        {
            double t = Math.Clamp((blur - distance) / (2 * blur), 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// The layers of a shadow, from its outer limit inwards to <paramref name="end"/>: the distance of each from the
        /// edge of the shadow and the brush that, over the layers before it, adds up to the coverage there.
        /// </summary>
        private static IEnumerable<(double Distance, Brush Brush)> Layers(double blur, double end, Color color)
        {
            int count = Math.Clamp((int)Math.Ceiling(blur - end), 2, MaxLayers);
            double step = (blur - end) / count;
            double strength = color.A / 255.0;
            double before = 0;
            for (int i = 0; i < count; i++)
            {
                double distance = blur - (i + 0.5) * step;
                double total = strength * Coverage(distance - step / 2, blur);
                double alpha = before >= 1 ? 0 : 1 - (1 - total) / (1 - before);
                before = total;
                byte a = (byte)Math.Round(alpha * 255);
                if (a > 0)
                {
                    yield return (distance, GetBrush(Color.FromArgb(a, color.R, color.G, color.B)));
                }
            }
        }

        private static void DrawOuter(DrawingContext dc, Rect bounds, double radius, double depth, Color color, int direction)
        {
            (double offset, double blur) = Measure(depth);
            Rect shadow = bounds;
            shadow.Offset(offset * direction, offset * direction);
            foreach ((double distance, Brush brush) in Layers(blur, -offset, color))
            {
                Rect layer = shadow;
                if (layer.Width + 2 * distance <= 0 || layer.Height + 2 * distance <= 0)
                {
                    break;
                }

                layer.Inflate(distance, distance);
                double r = Math.Max(0, radius + distance);
                dc.DrawRoundedRectangle(brush, null, layer, r, r);
            }
        }

        private static void DrawInner(DrawingContext dc, Rect bounds, double radius, double depth, Color color, int direction)
        {
            (double offset, double blur) = Measure(depth);
            Rect outside = Rect.Inflate(bounds, 1, 1);
            Rect opening = bounds;
            opening.Offset(offset * direction, offset * direction);
            foreach ((double distance, Brush brush) in Layers(blur, -offset, color))
            {
                // The surface around the opening, which shrinks by the distance.
                var frame = new GeometryGroup { FillRule = FillRule.EvenOdd };
                frame.Children.Add(new RectangleGeometry(outside));
                if (opening.Width > 2 * distance && opening.Height > 2 * distance)
                {
                    Rect hole = Rect.Intersect(Rect.Inflate(opening, -distance, -distance), outside);
                    double r = Math.Max(0, radius - distance);
                    if (!hole.IsEmpty)
                    {
                        frame.Children.Add(new RectangleGeometry(hole, r, r));
                    }
                }

                frame.Freeze();
                dc.DrawGeometry(brush, null, frame);
            }
        }

        private static SolidColorBrush GetBrush(Color color)
        {
            t_brushes ??= new Dictionary<Color, SolidColorBrush>();
            if (!t_brushes.TryGetValue(color, out SolidColorBrush brush))
            {
                if (t_brushes.Count >= 512)
                {
                    t_brushes.Clear();
                }

                brush = new SolidColorBrush(color);
                brush.Freeze();
                t_brushes.Add(color, brush);
            }

            return brush;
        }
    }
}
