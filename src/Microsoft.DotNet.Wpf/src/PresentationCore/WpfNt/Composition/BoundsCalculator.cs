// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Geometry;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Bounds of drawings, render data and visual subtrees on the composition side (the content bounds of drawing
    /// images, drawing brushes and visual brushes): milcore's <c>CMilBoundsCalculator</c>, approximated (pens inflate
    /// by half their thickness).
    /// </summary>
    internal static class BoundsCalculator
    {
        private const double Tolerance = 0.25;

        /// <summary>A rectangle standing for "anywhere" (content whose extent is not known, such as a pushed effect).</summary>
        internal static Rect Unbounded { get; } = new(-1e7, -1e7, 2e7, 2e7);

        /// <summary>
        /// Set while computing culling bounds (<see cref="Conservative"/>): pens grow by their miter extent, glyph runs by
        /// half their em size, pushed effects make the bounds <see cref="Unbounded"/>.
        /// </summary>
        [ThreadStatic]
        private static bool s_conservative;

        /// <summary>Conservative bounds of render data in its own space, for culling: never smaller than what it draws.</summary>
        internal static Rect ConservativeRenderData(RenderDataResource renderData)
        {
            s_conservative = true;
            try
            {
                return RenderData(renderData, Matrix.Identity);
            }
            finally
            {
                s_conservative = false;
            }
        }

        /// <summary>Conservative bounds of a drawing in its own space, for culling.</summary>
        internal static Rect ConservativeDrawing(DrawingResource drawing)
        {
            s_conservative = true;
            try
            {
                return Drawing(drawing, Matrix.Identity);
            }
            finally
            {
                s_conservative = false;
            }
        }

        private static Rect GlyphRunBounds(GlyphRunResource glyphRun, Matrix transform)
        {
            Rect local = glyphRun.Bounds.IsEmpty ? glyphRun.GetOutline().GetBounds(Tolerance) : glyphRun.Bounds;
            if (s_conservative && !local.IsEmpty)
            {
                // Overhangs of italic and bold glyphs, accents and grid fitting beyond the run's box.
                double margin = Math.Max(glyphRun.EmSize * 0.5, 1);
                local.Inflate(margin, margin);
            }

            return Transform(local, transform);
        }

        internal static Rect Drawing(DrawingResource drawing, Matrix transform, int depth = 0)
        {
            if (depth > 64)
            {
                return Rect.Empty;
            }

            switch (drawing)
            {
                case GeometryDrawingResource geometry when geometry.Geometry is not null:
                    return Shape(geometry.Brush is not null, geometry.Pen, geometry.Geometry.GetPath(), transform);

                case GlyphRunDrawingResource glyphRun when glyphRun.GlyphRun is not null:
                    return GlyphRunBounds(glyphRun.GlyphRun, transform);

                case ImageDrawingResource image:
                    return Transform(image.Rect, transform);

                case VideoDrawingResource video:
                    return Transform(video.Rect, transform);

                case DrawingGroupResource group:
                {
                    Matrix inner = group.Transform is { } t ? t.Value * transform : transform;
                    Rect bounds = Rect.Empty;
                    foreach (DrawingResource child in group.Children)
                    {
                        if (child != group)
                        {
                            bounds.Union(Drawing(child, inner, depth + 1));
                        }
                    }

                    if (group.Clip is { } clip)
                    {
                        bounds.Intersect(clip.GetPath().Transformed(inner).GetBounds(Tolerance));
                    }

                    return bounds;
                }

                default:
                    return Rect.Empty;
            }
        }

        /// <summary>Bounds of a visual's content and descendants in the visual's own space (offset and transform not applied).</summary>
        internal static Rect VisualContent(VisualResource visual, Matrix transform, int depth = 0)
        {
            if (depth > 256)
            {
                return Rect.Empty;
            }

            Rect bounds = visual.Content switch
            {
                RenderDataResource renderData => RenderData(renderData, transform),
                DrawingResource drawing => Drawing(drawing, transform),
                _ => Rect.Empty,
            };

            // A Viewport3DVisual's 3D content stays within its viewport (a conservative bound).
            if (visual.IsViewport3D && visual.Child3D is not null && !visual.Viewport.IsEmpty)
            {
                bounds.Union(Rect.Transform(visual.Viewport, transform));
            }

            if (visual.Glass is { } glass)
            {
                bounds.Union(Rect.Transform(glass.Reach, transform));
            }

            foreach (VisualResource child in visual.Children)
            {
                Matrix childTransform = child.LocalTransform * transform;
                Rect childBounds = VisualContent(child, childTransform, depth + 1);
                if (child.Clip is { } clip)
                {
                    childBounds = Intersect(childBounds, clip.GetPath().Transformed(childTransform).GetBounds(Tolerance));
                }

                bounds.Union(childBounds);
            }

            return bounds;
        }

        /// <summary>Bounds of render data, or of its records from <paramref name="start"/> up to the pop that closes a push before it.</summary>
        internal static unsafe Rect RenderData(RenderDataResource renderData, Matrix transform, int start = 0, bool untilPop = false)
        {
            byte[] instructions = renderData.Instructions;
            Channel channel = renderData.Channel;
            using Channel.ReadingScope reading = Channel.Reading(renderData);
            var stack = new Stack<Matrix>();
            Rect bounds = Rect.Empty;
            fixed (byte* first = instructions)
            {
                int offset = start;
                while (offset + sizeof(System.Windows.Media.RenderData.RecordHeader) <= instructions.Length)
                {
                    var header = (System.Windows.Media.RenderData.RecordHeader*)(first + offset);
                    byte* record = first + offset + sizeof(System.Windows.Media.RenderData.RecordHeader);
                    if (untilPop && header->Id == MILCMD.MilPop && stack.Count == 0)
                    {
                        break;
                    }

                    switch (header->Id)
                    {
                        case MILCMD.MilPushTransform:
                        {
                            stack.Push(transform);
                            if (channel.GetResource<TransformResource>(((MILCMD_PUSH_TRANSFORM*)record)->hTransform) is { } pushed)
                            {
                                transform = pushed.Value * transform;
                            }

                            break;
                        }

                        case MILCMD.MilPushEffect when s_conservative:
                            return Unbounded;

                        case MILCMD.MilPushClip:
                        case MILCMD.MilPushOpacity:
                        case MILCMD.MilPushOpacityAnimate:
                        case MILCMD.MilPushOpacityMask:
                        case MILCMD.MilPushGuidelineSet:
                        case MILCMD.MilPushGuidelineY1:
                        case MILCMD.MilPushGuidelineY2:
                        case MILCMD.MilPushEffect:
                            stack.Push(transform);
                            break;

                        case MILCMD.MilPop:
                            if (stack.Count > 0)
                            {
                                transform = stack.Pop();
                            }

                            break;

                        default:
                            bounds.Union(Record(channel, header->Id, record, transform));
                            break;
                    }

                    offset += Math.Max(header->Size, sizeof(System.Windows.Media.RenderData.RecordHeader));
                }
            }

            return bounds;
        }

        /// <summary>The bounds of one drawing record of render data (empty for pushes and pops).</summary>
        internal static unsafe Rect Record(Channel channel, MILCMD id, byte* record, Matrix transform)
        {
            switch (id)
            {
                case MILCMD.MilDrawLine:
                {
                    var cmd = (MILCMD_DRAW_LINE*)record;
                    return Shape(false, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Line(cmd->point0, cmd->point1), transform);
                }

                case MILCMD.MilDrawRectangle:
                {
                    var cmd = (MILCMD_DRAW_RECTANGLE*)record;
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(cmd->rectangle), transform);
                }

                case MILCMD.MilDrawRoundedRectangle:
                {
                    var cmd = (MILCMD_DRAW_ROUNDED_RECTANGLE*)record;
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(cmd->rectangle), transform);
                }

                case MILCMD.MilDrawEllipse:
                {
                    var cmd = (MILCMD_DRAW_ELLIPSE*)record;
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Ellipse(cmd->center, cmd->radiusX, cmd->radiusY), transform);
                }

                case MILCMD.MilDrawLineAnimate:
                {
                    var cmd = (MILCMD_DRAW_LINE_ANIMATE*)record;
                    return Shape(false, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Line(ValueResource.AnimatedPoint(channel, cmd->hPoint0Animations, cmd->point0), ValueResource.AnimatedPoint(channel, cmd->hPoint1Animations, cmd->point1)), transform);
                }

                case MILCMD.MilDrawRectangleAnimate:
                {
                    var cmd = (MILCMD_DRAW_RECTANGLE_ANIMATE*)record;
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(ValueResource.AnimatedRect(channel, cmd->hRectangleAnimations, cmd->rectangle)), transform);
                }

                case MILCMD.MilDrawRoundedRectangleAnimate:
                {
                    var cmd = (MILCMD_DRAW_ROUNDED_RECTANGLE_ANIMATE*)record;
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(ValueResource.AnimatedRect(channel, cmd->hRectangleAnimations, cmd->rectangle)), transform);
                }

                case MILCMD.MilDrawEllipseAnimate:
                {
                    var cmd = (MILCMD_DRAW_ELLIPSE_ANIMATE*)record;
                    WpfPath path = WpfPath.Ellipse(
                        ValueResource.AnimatedPoint(channel, cmd->hCenterAnimations, cmd->center),
                        ValueResource.AnimatedDouble(channel, cmd->hRadiusXAnimations, cmd->radiusX),
                        ValueResource.AnimatedDouble(channel, cmd->hRadiusYAnimations, cmd->radiusY));
                    return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), path, transform);
                }

                case MILCMD.MilDrawGeometry:
                {
                    var cmd = (MILCMD_DRAW_GEOMETRY*)record;
                    if (channel.GetResource<GeometryResource>(cmd->hGeometry) is { } geometry)
                    {
                        return Shape(cmd->hBrush != 0, channel.GetResource<PenResource>(cmd->hPen), geometry.GetPath(), transform);
                    }

                    return Rect.Empty;
                }

                case MILCMD.MilDrawGlyphRun:
                {
                    var cmd = (MILCMD_DRAW_GLYPH_RUN*)record;
                    if (channel.GetResource<GlyphRunResource>(cmd->hGlyphRun) is { } glyphRun)
                    {
                        return GlyphRunBounds(glyphRun, transform);
                    }

                    return Rect.Empty;
                }

                case MILCMD.MilDrawImage:
                    return Transform(((MILCMD_DRAW_IMAGE*)record)->rectangle, transform);

                case MILCMD.MilDrawImageAnimate:
                {
                    var cmd = (MILCMD_DRAW_IMAGE_ANIMATE*)record;
                    Rect rect = channel.GetResource<ValueResource>(cmd->hRectangleAnimations)?.Rect ?? cmd->rectangle;
                    return Transform(rect, transform);
                }

                case MILCMD.MilDrawVideo:
                    return Transform(((MILCMD_DRAW_VIDEO*)record)->rectangle, transform);

                case MILCMD.MilDrawVideoAnimate:
                {
                    var cmd = (MILCMD_DRAW_VIDEO_ANIMATE*)record;
                    Rect rect = channel.GetResource<ValueResource>(cmd->hRectangleAnimations)?.Rect ?? cmd->rectangle;
                    return Transform(rect, transform);
                }

                case MILCMD.MilDrawDrawing:
                {
                    var cmd = (MILCMD_DRAW_DRAWING*)record;
                    if (channel.GetResource<DrawingResource>(cmd->hDrawing) is { } drawing)
                    {
                        return Drawing(drawing, transform);
                    }

                    return Rect.Empty;
                }

                default:
                    return Rect.Empty;
            }
        }

        /// <summary>Conservative bounds of one drawing record (<see cref="Record"/> as culling computes it).</summary>
        internal static unsafe Rect ConservativeRecord(Channel channel, MILCMD id, byte* record, Matrix transform)
        {
            s_conservative = true;
            try
            {
                return Record(channel, id, record, transform);
            }
            finally
            {
                s_conservative = false;
            }
        }

        private static Rect Shape(bool filled, PenResource pen, WpfPath path, Matrix transform)
        {
            if (path.IsEmpty)
            {
                return Rect.Empty;
            }

            Rect local = path.GetBounds(Tolerance);
            if (pen?.Brush is not null && pen.CurrentThickness > 0)
            {
                double half = pen.CurrentThickness / 2;
                if (s_conservative)
                {
                    // Miter joins reach up to the miter limit; square caps half a diagonal; antialiasing a pixel.
                    half *= pen.LineJoin == PenLineJoin.Miter ? Math.Max(pen.MiterLimit, 1.5) : 1.5;
                }

                local.Inflate(half, half);
            }
            else if (!filled)
            {
                return Rect.Empty;
            }

            return Transform(local, transform);
        }

        private static Rect Transform(Rect rect, Matrix transform)
        {
            if (rect.IsEmpty)
            {
                return rect;
            }

            rect.Transform(transform);
            return rect;
        }

        private static Rect Intersect(Rect a, Rect b)
        {
            a.Intersect(b);
            return a;
        }
    }
}
