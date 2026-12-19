// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing;
using System.Drawing.Engine.Paint;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Rendering;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>The common data of the tile brushes (image, drawing and visual brushes).</summary>
    internal struct TileBrushData
    {
        public double Opacity;
        public Rect Viewport;
        public Rect Viewbox;
        public DUCE.ResourceHandle OpacityAnimations;
        public DUCE.ResourceHandle Transform;
        public DUCE.ResourceHandle RelativeTransform;
        public BrushMappingMode ViewportUnits;
        public BrushMappingMode ViewboxUnits;
        public DUCE.ResourceHandle ViewportAnimations;
        public DUCE.ResourceHandle ViewboxAnimations;
        public Stretch Stretch;
        public TileMode TileMode;
        public AlignmentX AlignmentX;
        public AlignmentY AlignmentY;
        public DUCE.ResourceHandle Content;
    }

    /// <summary>
    /// Base of the tile brushes: the tile brush mapping (Viewport, Viewbox, Stretch, alignment, TileMode,
    /// transforms) over content the subclasses provide as a texture.
    /// </summary>
    internal abstract class TileBrushResource : BrushResource
    {
        protected TileBrushResource(Channel channel)
            : base(channel)
        {
        }

        protected TileBrushData Data { get; set; }

        /// <summary>Gets the bounds of the content in its own space, or empty.</summary>
        protected abstract Rect ContentBounds { get; }

        /// <summary>
        /// Returns the content's texture and where the image lies in tile space (in texels), for a tile that covers
        /// <paramref name="tileToDevice"/> on the device.
        /// </summary>
        protected abstract ImageTexture GetTexture(in TileBrushMapping mapping, Matrix tileToDevice, RenderWalker walker, out Rect tileToTexel);

        internal override IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity) => null;

        internal override IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity, RenderWalker walker, out Engine.Polygon clip)
        {
            clip = null;
            TileBrushData data = Data;
            double alpha = opacity * (ResolveValue<ValueResource>(data.OpacityAnimations)?.Double ?? data.Opacity);
            Rect content = ContentBounds;
            if (alpha <= 0 || content.IsEmpty || bounds.IsEmpty)
            {
                return null;
            }

            Rect viewport = ResolveValue<ValueResource>(data.ViewportAnimations)?.Rect ?? data.Viewport;
            Rect viewbox = ResolveValue<ValueResource>(data.ViewboxAnimations)?.Rect ?? data.Viewbox;
            TileBrushMapping mapping = TileBrushMapping.Calculate(
                bounds,
                content,
                viewport,
                data.ViewportUnits,
                viewbox,
                data.ViewboxUnits,
                data.Stretch,
                data.AlignmentX,
                data.AlignmentY,
                Transform?.Value ?? Matrix.Identity,
                RelativeTransform?.Value ?? Matrix.Identity);
            if (mapping.IsEmpty)
            {
                return null;
            }

            Rect tile = mapping.Viewport;
            Matrix shapeToDevice = mapping.BrushTransform * toDevice;
            Matrix tileToDevice = new Matrix(tile.Width, 0, 0, tile.Height, tile.X, tile.Y) * shapeToDevice;
            ImageTexture texture = GetTexture(mapping, tileToDevice, walker, out Rect tileToTexel);
            if (texture is null)
            {
                return null;
            }

            if (data.TileMode == TileMode.None)
            {
                // One tile: the content inside the viewport, clipped with antialiased edges.
                Rect visible = tile;
                Rect contentInTile = Rect.Transform(new Rect(0, 0, texture.Width, texture.Height), TexelToTile(tileToTexel));
                contentInTile = new Rect(tile.X + (contentInTile.X * tile.Width), tile.Y + (contentInTile.Y * tile.Height), contentInTile.Width * tile.Width, contentInTile.Height * tile.Height);
                visible.Intersect(contentInTile);
                if (visible.IsEmpty)
                {
                    return null;
                }

                clip = Parallelogram(visible, shapeToDevice);
            }

            return new ImagePaint(texture, tileToDevice, tileToTexel, data.TileMode, walker.BitmapScalingMode, alpha);
        }

        /// <summary>The inverse of the tile-to-texel mapping: texel space to tile space ([0, 1]²).</summary>
        private static Matrix TexelToTile(Rect tileToTexel) =>
            new(1 / tileToTexel.Width, 0, 0, 1 / tileToTexel.Height, -tileToTexel.X / tileToTexel.Width, -tileToTexel.Y / tileToTexel.Height);

        private static Engine.Polygon Parallelogram(Rect rect, Matrix toDevice)
        {
            var polygon = new Engine.Polygon(Engine.FillRule.NonZero);
            polygon.Contours.Add(new[]
            {
                Point(toDevice.Transform(rect.TopLeft)),
                Point(toDevice.Transform(rect.TopRight)),
                Point(toDevice.Transform(rect.BottomRight)),
                Point(toDevice.Transform(rect.BottomLeft)),
            });
            return polygon;
        }

        private static PointF Point(System.Windows.Point p) => new((float)p.X, (float)p.Y);

        protected unsafe void ReadTileBrush(MILCMD_TILEBRUSH_LAYOUT* cmd, DUCE.ResourceHandle content)
        {
            Data = new TileBrushData
            {
                Opacity = cmd->Opacity,
                Viewport = cmd->Viewport,
                Viewbox = cmd->Viewbox,
                OpacityAnimations = cmd->hOpacityAnimations,
                Transform = cmd->hTransform,
                RelativeTransform = cmd->hRelativeTransform,
                ViewportUnits = cmd->ViewportUnits,
                ViewboxUnits = cmd->ViewboxUnits,
                ViewportAnimations = cmd->hViewportAnimations,
                ViewboxAnimations = cmd->hViewboxAnimations,
                Stretch = cmd->Stretch,
                TileMode = cmd->TileMode,
                AlignmentX = cmd->AlignmentX,
                AlignmentY = cmd->AlignmentY,
                Content = content,
            };
            Opacity = cmd->Opacity;
            Transform = ResolveValue<TransformResource>(cmd->hTransform);
            RelativeTransform = ResolveValue<TransformResource>(cmd->hRelativeTransform);
        }

        /// <summary>The layout shared by <c>MILCMD_IMAGEBRUSH</c>, <c>MILCMD_DRAWINGBRUSH</c> and <c>MILCMD_VISUALBRUSH</c>.</summary>
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Pack = 1)]
        protected struct MILCMD_TILEBRUSH_LAYOUT
        {
            [System.Runtime.InteropServices.FieldOffset(8)]
            public double Opacity;

            [System.Runtime.InteropServices.FieldOffset(16)]
            public Rect Viewport;

            [System.Runtime.InteropServices.FieldOffset(48)]
            public Rect Viewbox;

            [System.Runtime.InteropServices.FieldOffset(96)]
            public DUCE.ResourceHandle hOpacityAnimations;

            [System.Runtime.InteropServices.FieldOffset(100)]
            public DUCE.ResourceHandle hTransform;

            [System.Runtime.InteropServices.FieldOffset(104)]
            public DUCE.ResourceHandle hRelativeTransform;

            [System.Runtime.InteropServices.FieldOffset(108)]
            public BrushMappingMode ViewportUnits;

            [System.Runtime.InteropServices.FieldOffset(112)]
            public BrushMappingMode ViewboxUnits;

            [System.Runtime.InteropServices.FieldOffset(116)]
            public DUCE.ResourceHandle hViewportAnimations;

            [System.Runtime.InteropServices.FieldOffset(120)]
            public DUCE.ResourceHandle hViewboxAnimations;

            [System.Runtime.InteropServices.FieldOffset(124)]
            public Stretch Stretch;

            [System.Runtime.InteropServices.FieldOffset(128)]
            public TileMode TileMode;

            [System.Runtime.InteropServices.FieldOffset(132)]
            public AlignmentX AlignmentX;

            [System.Runtime.InteropServices.FieldOffset(136)]
            public AlignmentY AlignmentY;

            [System.Runtime.InteropServices.FieldOffset(144)]
            public DUCE.ResourceHandle hContent;
        }

        /// <summary>Renders content into a texture for one tile (drawing and visual brushes).</summary>
        protected static ImageTexture RenderTile(in TileBrushMapping mapping, Matrix tileToDevice, RenderWalker walker, Action<RenderWalker, Matrix> draw, out Rect tileToTexel)
        {
            // The tile's size on the device (lengths of its transformed axes), bounded.
            double width = Math.Sqrt((tileToDevice.M11 * tileToDevice.M11) + (tileToDevice.M12 * tileToDevice.M12));
            double height = Math.Sqrt((tileToDevice.M21 * tileToDevice.M21) + (tileToDevice.M22 * tileToDevice.M22));
            int w = (int)Math.Clamp(Math.Ceiling(width - 0.001), 1, 4096);
            int h = (int)Math.Clamp(Math.Ceiling(height - 0.001), 1, 4096);
            tileToTexel = new Rect(0, 0, w, h);

            // Content -> viewport (shape space) -> tile [0, 1]² -> texels.
            Rect tile = mapping.Viewport;
            Matrix contentToTexel = mapping.ContentToViewport
                * new Matrix(1 / tile.Width, 0, 0, 1 / tile.Height, -tile.X / tile.Width, -tile.Y / tile.Height)
                * new Matrix(w, 0, 0, h, 0, 0);
            return walker.RenderToTexture(w, h, inner => draw(inner, contentToTexel));
        }
    }

    internal sealed class ImageBrushResource : TileBrushResource
    {
        internal ImageBrushResource(Channel channel)
            : base(channel)
        {
        }

        private ImageSourceResource Image => Data.Content.IsNull ? null : Resolve<ImageSourceResource>(Data.Content);

        /// <summary>Gets the image's size (pixels at 96 DPI), a 3D texture's natural resolution, or empty.</summary>
        internal System.Windows.Size ImageSize => Image is BitmapImageResource bitmap ? bitmap.Size : System.Windows.Size.Empty;

        protected override Rect ContentBounds => Image switch
        {
            BitmapImageResource bitmap when !bitmap.Size.IsEmpty => new Rect(bitmap.Size),
            DrawingImageResource drawing => drawing.ContentBounds,
            _ => Rect.Empty,
        };

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdImageBrush)
            {
                ReadTileBrush((MILCMD_TILEBRUSH_LAYOUT*)data, ((DUCE.MILCMD_IMAGEBRUSH*)data)->hImageSource);
            }
        }

        protected override ImageTexture GetTexture(in TileBrushMapping mapping, Matrix tileToDevice, RenderWalker walker, out Rect tileToTexel)
        {
            tileToTexel = Rect.Empty;
            switch (Image)
            {
                case BitmapImageResource bitmap:
                {
                    // Tile point -> viewport (shape space) -> content (DIPs) -> texels.
                    System.Windows.Size size = bitmap.Size;
                    Rect tile = mapping.Viewport;
                    Matrix c2v = mapping.ContentToViewport;

                    // The device size of the image (an SVG image is rendered at it): content -> viewport -> device.
                    double deviceX = Math.Sqrt((tileToDevice.M11 * tileToDevice.M11) + (tileToDevice.M12 * tileToDevice.M12)) / tile.Width;
                    double deviceY = Math.Sqrt((tileToDevice.M21 * tileToDevice.M21) + (tileToDevice.M22 * tileToDevice.M22)) / tile.Height;
                    ImageTexture texture = bitmap.GetTexture(size.Width * Math.Abs(c2v.M11) * deviceX, size.Height * Math.Abs(c2v.M22) * deviceY);
                    if (texture is null)
                    {
                        return null;
                    }

                    double kx = texture.Width / size.Width, ky = texture.Height / size.Height;
                    tileToTexel = new Rect(
                        (tile.X - c2v.OffsetX) / c2v.M11 * kx,
                        (tile.Y - c2v.OffsetY) / c2v.M22 * ky,
                        tile.Width / c2v.M11 * kx,
                        tile.Height / c2v.M22 * ky);
                    return texture;
                }

                case DrawingImageResource drawingImage when drawingImage.Drawing is { } drawing:
                    return RenderTile(mapping, tileToDevice, walker, (inner, m) => inner.RenderDrawing(drawing, m, 1), out tileToTexel);

                default:
                    return null;
            }
        }
    }

    internal sealed class DrawingBrushResource : TileBrushResource
    {
        internal DrawingBrushResource(Channel channel)
            : base(channel)
        {
        }

        private DrawingResource Drawing => Data.Content.IsNull ? null : Resolve<DrawingResource>(Data.Content);

        protected override Rect ContentBounds => Drawing is { } drawing ? BoundsCalculator.Drawing(drawing, Matrix.Identity) : Rect.Empty;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdDrawingBrush)
            {
                ReadTileBrush((MILCMD_TILEBRUSH_LAYOUT*)data, ((DUCE.MILCMD_DRAWINGBRUSH*)data)->hDrawing);
            }
        }

        protected override ImageTexture GetTexture(in TileBrushMapping mapping, Matrix tileToDevice, RenderWalker walker, out Rect tileToTexel)
        {
            DrawingResource drawing = Drawing;
            if (drawing is null)
            {
                tileToTexel = Rect.Empty;
                return null;
            }

            return RenderTile(mapping, tileToDevice, walker, (inner, m) => inner.RenderDrawing(drawing, m, 1), out tileToTexel);
        }
    }

    internal sealed class VisualBrushResource : TileBrushResource
    {
        internal VisualBrushResource(Channel channel)
            : base(channel)
        {
        }

        private VisualResource Visual => Data.Content.IsNull ? null : Resolve<VisualResource>(Data.Content);

        protected override Rect ContentBounds => Visual is { } visual ? BoundsCalculator.VisualContent(visual, Matrix.Identity) : Rect.Empty;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdVisualBrush)
            {
                ReadTileBrush((MILCMD_TILEBRUSH_LAYOUT*)data, ((DUCE.MILCMD_VISUALBRUSH*)data)->hVisual);
            }
        }

        protected override ImageTexture GetTexture(in TileBrushMapping mapping, Matrix tileToDevice, RenderWalker walker, out Rect tileToTexel)
        {
            VisualResource visual = Visual;
            if (visual is null)
            {
                tileToTexel = Rect.Empty;
                return null;
            }

            return RenderTile(mapping, tileToDevice, walker, (inner, m) => inner.RenderVisualContent(visual, m, 1), out tileToTexel);
        }
    }
}
