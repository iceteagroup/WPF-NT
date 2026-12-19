// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// WPF's tile brush mapping (milcore's <c>CTileBrushUtils::CalculateTileBrushMapping</c>): viewport and viewbox
    /// in absolute units, the viewbox-to-viewport transform from Stretch and alignment, and the brush transforms.
    /// </summary>
    internal readonly struct TileBrushMapping
    {
        /// <summary>Gets the tile (the viewport) in the shape's space, before the brush transforms.</summary>
        internal Rect Viewport { get; init; }

        /// <summary>Gets the viewbox in content space.</summary>
        internal Rect Viewbox { get; init; }

        /// <summary>Gets the content-to-viewport transform (Stretch and alignment).</summary>
        internal Matrix ContentToViewport { get; init; }

        /// <summary>Gets the brush transforms (relative transform, then transform) in the shape's space.</summary>
        internal Matrix BrushTransform { get; init; }

        /// <summary>Gets whether nothing is drawn (empty viewport or viewbox).</summary>
        internal bool IsEmpty { get; init; }

        /// <summary>Gets the content-to-shape transform (content, then viewport placement, then the brush transforms).</summary>
        internal Matrix ContentToShape => ContentToViewport * BrushTransform;

        internal static TileBrushMapping Calculate(
            Rect shapeBounds,
            Rect contentBounds,
            Rect viewport,
            BrushMappingMode viewportUnits,
            Rect viewbox,
            BrushMappingMode viewboxUnits,
            Stretch stretch,
            AlignmentX alignmentX,
            AlignmentY alignmentY,
            Matrix transform,
            Matrix relativeTransform)
        {
            if (viewportUnits == BrushMappingMode.RelativeToBoundingBox)
            {
                viewport = shapeBounds.IsEmpty ? Rect.Empty : Relative(viewport, shapeBounds);
            }

            if (viewboxUnits == BrushMappingMode.RelativeToBoundingBox)
            {
                viewbox = contentBounds.IsEmpty ? Rect.Empty : Relative(viewbox, contentBounds);
            }

            // The relative transform applies in bounding-box units, then the transform in the shape's space.
            Matrix brush = Matrix.Identity;
            if (!relativeTransform.IsIdentity && !shapeBounds.IsEmpty)
            {
                var box = new Matrix(shapeBounds.Width, 0, 0, shapeBounds.Height, shapeBounds.X, shapeBounds.Y);
                if (box.HasInverse)
                {
                    Matrix inverse = box;
                    inverse.Invert();
                    brush = inverse * relativeTransform * box;
                }
            }

            brush *= transform;

            if (viewport.IsEmpty || viewbox.IsEmpty || !(viewport.Width > 0) || !(viewport.Height > 0) || !(viewbox.Width > 0) || !(viewbox.Height > 0))
            {
                return new TileBrushMapping { IsEmpty = true, Viewport = viewport, Viewbox = viewbox, ContentToViewport = Matrix.Identity, BrushTransform = brush };
            }

            double sx = viewport.Width / viewbox.Width, sy = viewport.Height / viewbox.Height;
            switch (stretch)
            {
                case Stretch.None:
                    sx = sy = 1;
                    break;
                case Stretch.Uniform:
                    sx = sy = Math.Min(sx, sy);
                    break;
                case Stretch.UniformToFill:
                    sx = sy = Math.Max(sx, sy);
                    break;
            }

            double width = viewbox.Width * sx, height = viewbox.Height * sy;
            double x = viewport.X, y = viewport.Y;
            if (stretch != Stretch.Fill)
            {
                x += alignmentX switch
                {
                    AlignmentX.Center => (viewport.Width - width) / 2,
                    AlignmentX.Right => viewport.Width - width,
                    _ => 0,
                };
                y += alignmentY switch
                {
                    AlignmentY.Center => (viewport.Height - height) / 2,
                    AlignmentY.Bottom => viewport.Height - height,
                    _ => 0,
                };
            }

            var contentToViewport = new Matrix(sx, 0, 0, sy, x - (viewbox.X * sx), y - (viewbox.Y * sy));
            return new TileBrushMapping { Viewport = viewport, Viewbox = viewbox, ContentToViewport = contentToViewport, BrushTransform = brush };
        }

        private static Rect Relative(Rect r, Rect bounds) =>
            new(bounds.X + (r.X * bounds.Width), bounds.Y + (r.Y * bounds.Height), r.Width * bounds.Width, r.Height * bounds.Height);
    }
}
