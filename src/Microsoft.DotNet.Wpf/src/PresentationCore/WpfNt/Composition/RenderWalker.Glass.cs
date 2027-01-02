// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Geometry;
using MS.Internal.WpfNt.Rendering;
using Bitmap = System.Drawing.Bitmap;
using Graphics = System.Drawing.Graphics;
using Matrix = System.Windows.Media.Matrix;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Rectangle = System.Drawing.Rectangle;

namespace MS.Internal.WpfNt.Composition
{
    // Glass: a pane that shows what is behind it, blurred and bent (GlassState).
    //
    // What is behind is not read from the surface: a band or a dirty rectangle has only its own rows, and inside an
    // opacity layer there is nothing behind at all. The tree is walked again over the pane, up to the visual with the
    // glass, which gives the same pixels however the frame is cut up. DirtyRegions says when that changed.
    internal sealed partial class RenderWalker
    {
        /// <summary>The most panes behind each other.</summary>
        private const int MaxGlassDepth = 16;

        /// <summary>
        /// Gets or sets what glass needs to draw what is behind it, or null: glass is then a plain translucent pane
        /// (visual brushes, bitmap caches, 3D).
        /// </summary>
        internal GlassScene Glass { get; init; }

        /// <summary>The visual whose glass is drawn: nothing from it on is.</summary>
        private VisualResource _stopAt;
        private int _glassDepth;

        /// <summary>Where the surface's first pixel is in the window (layers, what is behind a pane).</summary>
        private int _originX;
        private int _originY;

        /// <summary>The device bounds of what a visual's own glass draws and reads.</summary>
        private static Rect GlassReach(GlassState glass, Matrix transform)
        {
            Rect reach = Rect.Transform(glass.Reach, transform);
            reach.Inflate(2, 2);
            return reach;
        }

        private void DrawGlass(VisualResource visual, GlassState glass, Matrix transform, double opacity)
        {
            if (glass.Bounds.IsEmpty || glass.Bounds.Width <= 0 || glass.Bounds.Height <= 0 || !IsInClip(GlassReach(glass, transform)))
            {
                return;
            }

            if (Glass is null || _glassDepth >= MaxGlassDepth || transform.M12 != 0 || transform.M21 != 0 || !(transform.M11 > 0) || Math.Abs(transform.M11 - transform.M22) > 1e-6)
            {
                DrawPlainGlass(glass, transform, opacity);
                return;
            }

            Rect device = Rect.Transform(glass.Bounds, transform);
            device.Offset(_originX, _originY);
            if (!(Math.Abs(device.X) + Math.Abs(device.Y) + device.Width + device.Height < 1e6))
            {
                return;
            }

            static int Round(double v) => (int)Math.Floor(Quantize(v) + 0.5);
            Rectangle pane = Rectangle.FromLTRB(Round(device.Left), Round(device.Top), Round(device.Right), Round(device.Bottom));
            if (pane.Width <= 0 || pane.Height <= 0)
            {
                return;
            }

            float scale = (float)transform.M11;
            GlassPicture picture = Glass.Get(visual, () => MakeGlass(visual, glass, pane, scale));
            if (picture is not null)
            {
                Layer layer = picture.Layer;
                int x = layer.X - _originX, y = layer.Y - _originY;
                _surface.FillPolygon(DirtyRegions.Polygon(new Rectangle(x, y, layer.Width, layer.Height)), new LayerPaint(layer, opacity, x, y), antialias: false);
            }
        }

        // Without what is behind it, or turned: a translucent pane without blur, a little stronger to stay readable.
        private void DrawPlainGlass(GlassState glass, Matrix transform, double opacity)
        {
            System.Drawing.Color tint = glass.Style.Tint;
            double alpha = (255 - ((255 - tint.A) * 0.4)) / 255 * opacity;
            uint Scale(int value) => (uint)Math.Round(value * alpha);
            uint color = (Scale(255) << 24) | (Scale(tint.R) << 16) | (Scale(tint.G) << 8) | Scale(tint.B);
            double radius = Math.Min(glass.CornerRadius, Math.Min(glass.Bounds.Width, glass.Bounds.Height) / 2);
            _surface.FillPolygon(ToDevice(WpfPath.Rectangle(glass.Bounds, radius, radius), transform, Tolerance), new System.Drawing.Engine.Paint.SolidPaint(color), antialias: true);
        }

        private GlassPicture MakeGlass(VisualResource visual, GlassState glass, Rectangle pane, float scale)
        {
            if (Glass.IsWindow && visual.GlassPicture is { } kept && kept.State == glass && kept.Pane == pane)
            {
                return kept;
            }

            int margin = (int)Math.Ceiling(glass.Style.Margin * scale) + 1;
            Rectangle area = Rectangle.Intersect(Rectangle.Inflate(pane, margin, margin), new Rectangle(0, 0, Glass.Width, Glass.Height));
            if (area.Width <= 0 || area.Height <= 0 || (long)area.Width * area.Height > 64L * 1024 * 1024)
            {
                return null;
            }

            if (glass.IsMetal)
            {
                return Keep(visual, glass, pane, DrawMetal(glass, pane, area, scale));
            }

            Layer behind = Layer.Rent(area.X, area.Y, area.Width, area.Height);
            var result = new Layer(area.X, area.Y, area.Width, area.Height);
            VisualResource user = Channel.SetUser(null);
            try
            {
                if (Glass.Clear != 0)
                {
                    behind.Texels.Fill(Glass.Clear);
                }

                var walker = new RenderWalker(behind.Surface, this)
                {
                    Multisample3D = Multisample3D,
                    IgnoreAlphaOf = IgnoreAlphaOf,
                    ShiftParent = ShiftParent,
                    ShiftBy = ShiftBy,
                    ShiftStatic = ShiftStatic,
                    Glass = Glass,
                    _stopAt = visual,
                    _glassDepth = _glassDepth + 1,
                    _originX = area.X,
                    _originY = area.Y,
                };
                walker.RenderVisual(Glass.Root, new Matrix(1, 0, 0, 1, -area.X, -area.Y), 1.0);

                Rectangle inside = pane;
                inside.Offset(-area.X, -area.Y);
                using Bitmap picture = Over(behind), target = Over(result);
                using Graphics source = Graphics.FromImage(picture), output = Graphics.FromImage(target);
                output.SmoothingMode = source.SmoothingMode = SmoothingMode.AntiAlias;
                output.PixelOffsetMode = source.PixelOffsetMode = PixelOffsetMode.Half;
                if (Glass.IsWindow && glass.Measured is { } measured && ImageEffects.MeasureBrightness(source, inside) is { } brightness)
                {
                    measured(brightness);
                }

                // The shadow and the pane, without what is behind them: a layer with an opacity or a shadow of its own
                // around the glass has only them.
                float radius = Math.Min((float)glass.CornerRadius * scale, Math.Min(pane.Width, pane.Height) / 2f);
                ImageEffects.DrawGlass(source, inside, radius, glass.Scaled(scale, shadow: false));
                source.Flush();
                GlassStyle shadow = glass.Scaled(scale, shadow: true);
                shadow.BlurRadius = shadow.EdgeWidth = shadow.Refraction = shadow.Highlight = 0;
                shadow.Tint = System.Drawing.Color.Empty;
                ImageEffects.DrawGlass(output, inside, radius, shadow);

                using var shape = new GraphicsPath();
                if (radius > 0)
                {
                    shape.AddRoundedRectangle((System.Drawing.RectangleF)inside, new System.Drawing.SizeF(2 * radius, 2 * radius));
                }
                else
                {
                    shape.AddRectangle(inside);
                }

                using var pixels = new System.Drawing.TextureBrush(picture, WrapMode.Clamp);
                output.FillPath(pixels, shape);
                output.Flush();
            }
            finally
            {
                Channel.SetUser(user);
                behind.Release();
            }

            return Keep(visual, glass, pane, result);
        }

        /// <summary>A plate of metal with its shadow: nothing behind it is needed.</summary>
        private static Layer DrawMetal(GlassState metal, Rectangle pane, Rectangle area, float scale)
        {
            var result = new Layer(area.X, area.Y, area.Width, area.Height);
            using Bitmap target = Over(result);
            using Graphics output = Graphics.FromImage(target);
            output.PixelOffsetMode = PixelOffsetMode.Half;
            output.TranslateTransform(pane.X - area.X, pane.Y - area.Y);
            output.ScaleTransform(scale, scale);
            var bounds = new System.Drawing.RectangleF(0, 0, pane.Width / scale, pane.Height / scale);
            MetalPainter.Draw(output, bounds, (float)metal.CornerRadius, metal.Style.Tint, metal.IsPolished, metal.MetalHighlight);
            output.Flush();
            return result;
        }

        private GlassPicture Keep(VisualResource visual, GlassState glass, Rectangle pane, Layer layer)
        {
            var made = new GlassPicture(layer, glass, pane);
            if (Glass.IsWindow)
            {
                visual.GlassPicture = made;
            }

            return made;
        }

        private static Bitmap Over(Layer layer) =>
            new(layer.Width, layer.Height, layer.Width * 4, PixelFormat.Format32bppPArgb, Marshal.UnsafeAddrOfPinnedArrayElement(layer.Pixels, 0));
    }
}
