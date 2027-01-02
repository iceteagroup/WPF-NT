// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>The damage passes of window frames (<see cref="DirtyRegions"/>).</summary>
    internal sealed partial class RenderWalker
    {
        /// <summary>An effect of an ancestor: what a descendant changes spreads as far as the effect reaches (a blur's radius, a shadow's offset).</summary>
        private sealed record EnclosingEffect(EffectResource Effect, double Scale, Rect Bounds, EnclosingEffect Outer);

        /// <summary>
        /// The damage pass of a window frame: records every visual's device bounds (clipped by its ancestors) and
        /// transform, and adds to <see cref="DirtyRegions.Damage"/>, for each dirty visual, where it was in the last frame
        /// and where it is now (nothing with <paramref name="track"/> false: a whole redraw). Moved visuals that can
        /// scroll are recorded (<see cref="DirtyRegions.AddCandidate"/>).
        /// </summary>
        internal void CollectDamage(VisualResource root, DirtyRegions regions, bool track, Rect window)
        {
            regions.LayerPhase(0);
            Damage(root, Matrix.Identity, window, regions, !track, null, null, window, false, 0, null, false, null);
        }

        /// <summary>
        /// The bitmap cache a damage pass is inside: a change of a visual inside it makes the cache out of date (it is
        /// rendered again and the cached visual redrawn where it was and where it is) instead of damaging the window.
        /// </summary>
        private sealed class CacheScope
        {
            internal bool Invalid { get; set; }
        }

        /// <summary>
        /// The second damage pass of a frame that scrolls (<see cref="DirtyRegions"/> chose a viewport and a move): what
        /// the shifted pixels do not show correctly is added to the scroll damage (changed visuals, and unchanged ones
        /// that do not move with the content but draw differently across the viewport).
        /// </summary>
        internal void CollectScrollDamage(VisualResource root, DirtyRegions regions) => ScrollDamage(root, regions, false, null, 0);

        private void Damage(VisualResource visual, Matrix parent, Rect clip, DirtyRegions regions, bool covered, EnclosingEffect effects, VisualResource clipOwner, Rect ownerClip, bool layered, int depth, VisualResource parentVisual, bool layerContent, CacheScope cacheScope)
        {
            Matrix transform = visual.LocalTransform * parent;
            visual.DamageParent = parentVisual;

            // Bitmap caches: inside one, changes make the cache out of date rather than damaging the window themselves.
            bool cached = IsCacheActive(visual);
            if (!cached && IsCachePending(visual))
            {
                Caches.MarkPending(visual);
            }

            bool inCache = cacheScope is not null;
            bool projected = cached && IsProjected(visual);
            if (inCache && (regions.Dirty.Contains(visual) || visual.RemovedBounds is { Count: > 0 }))
            {
                cacheScope.Invalid = true;
            }

            if ((cached || inCache) && (visual == regions.LayerParent || visual == regions.LayerOwner))
            {
                // A scroll layer's content drawn through a cache: the layer cannot be painted moved.
                regions.BlockLayer();
            }

            bool outside = covered;
            covered |= inCache;

            // Hidden and collapsed elements (opacity 0) draw nothing: their subtrees are not walked.
            bool hidden = IsHidden(visual);
            Rect local = hidden ? Rect.Empty : SubtreeBounds(visual, 0);
            bool clipped = visual.Clip is not null;
            Rect clipLocal = clipped ? visual.Clip.GetBounds(Tolerance) : Rect.Empty;
            Rect device = Rect.Empty;
            Rect unclipped = Rect.Empty;
            if (layerContent && !local.IsEmpty)
            {
                // Scroll layer content: where it is also outside the viewport (rows realized beyond it).
                if (local == BoundsCalculator.Unbounded)
                {
                    unclipped = new Rect(-1e6, -1e6, 2e6, 2e6);
                }
                else
                {
                    Rect own = local;
                    if (clipped && visual.Effect is null)
                    {
                        own.Intersect(clipLocal);
                    }

                    if (!own.IsEmpty)
                    {
                        unclipped = projected ? Rect.Transform(ToParent(visual, own), parent) : Rect.Transform(own, transform);
                        unclipped.Inflate(2, 2);
                    }
                }
            }

            if (!local.IsEmpty && !clip.IsEmpty)
            {
                if (local == BoundsCalculator.Unbounded)
                {
                    device = clip;
                }
                else
                {
                    if (clipped && visual.Effect is null)
                    {
                        local.Intersect(clipLocal);
                    }

                    if (!local.IsEmpty)
                    {
                        device = projected ? Rect.Transform(ToParent(visual, local), parent) : Rect.Transform(local, transform);

                        // Pixel snapping moves drawings by up to half a pixel; antialiasing reaches the next pixel.
                        device.Inflate(2, 2);
                        device.Intersect(clip);
                    }
                }
            }

            visual.PrevDeviceBounds = visual.LastDeviceBounds;
            visual.PrevDeviceTransform = visual.LastDeviceTransform;
            visual.PrevDamagePass = visual.LastDamagePass;
            if (!covered && visual.RemovedBounds is { Count: > 0 } removed)
            {
                foreach (Rect bounds in removed)
                {
                    regions.Damage.Add(Spread(bounds, effects));
                }
            }

            bool isDirty = !covered && regions.Dirty.Contains(visual);
            visual.LastDeviceBounds = device;
            visual.LastDeviceTransform = transform;
            bool wasDirty = isDirty;
            bool ownCacheInvalid = cached && (regions.InvalidatesCache(visual) || visual.RemovedBounds is { Count: > 0 });
            if (isDirty && !cached && regions.ContentDamage(visual, out int start, out int oldCount, out int newCount))
            {
                // Only its render data changed: what differs redraws, where it was and where it is; the children are
                // not covered (they redraw only if they changed themselves).
                for (int k = start; k < start + oldCount + newCount; k++)
                {
                    regions.Damage.Add(Spread(regions.ContentRect(k), effects));
                }

                isDirty = false;
            }
            else if (isDirty)
            {
                Rect changed = visual.PrevDeviceBounds;
                changed.Union(device);
                changed = Spread(changed, effects);
                regions.Damage.Add(changed);
                if (!layered && effects is null && !projected && clipOwner is not null && !ownerClip.IsEmpty && regions.Moved.Contains(visual) &&
                    visual.PrevDamagePass == regions.PreviousPass && regions.PreviousPass != 0)
                {
                    regions.AddCandidate(visual, clipOwner, ownerClip, visual.PrevDeviceTransform, transform, changed);
                }
            }

            if (visual.Glass is { } glass && !hidden && !inCache && !cached)
            {
                // What changes behind the glass changes the glass: DirtyRegions.SettleGlass.
                Rect reach = GlassReach(glass, transform);
                Rect drawn = Rect.Intersect(reach, clip);
                if (!drawn.IsEmpty)
                {
                    regions.AddGlass(visual, reach, drawn, Spread(drawn, effects), layerContent);
                }
                else
                {
                    visual.GlassPicture = null;
                }
            }

            if (regions.LayerParent is not null)
            {
                // Scroll layer: content that changed (unless its new render data draws the same) is painted again there;
                // a change behind the content makes it paint everything again.
                bool changed = wasDirty && !regions.ContentUnchanged(visual);
                regions.LayerVisit(visual, layerContent, changed || (!covered && !layerContent && visual != regions.LayerParent && visual.RemovedBounds is { Count: > 0 }), unclipped);
            }

            visual.LastDamagePass = regions.Pass;
            Rect childClip = clip;
            if (clipped)
            {
                childClip.Intersect(clipLocal.IsEmpty ? Rect.Empty : Rect.Transform(clipLocal, transform));

                // Scrolling needs the viewport's exact clip: axis-aligned rectangles all the way up.
                clipOwner = visual;
                if (!ownerClip.IsEmpty && visual.Clip is RectangleGeometryResource rectangle && rectangle.TryGetRectangle(out Rect r) && transform.M12 == 0 && transform.M21 == 0)
                {
                    ownerClip.Intersect(Rect.Transform(r, transform));
                }
                else
                {
                    ownerClip = Rect.Empty;
                }
            }

            if (visual == regions.LayerOwner)
            {
                regions.LayerOwnerReached(clipped ? ownerClip : Rect.Empty);
            }

            visual.DeviceClip = childClip;
            if (visual.Effect is { } effect)
            {
                effects = new EnclosingEffect(effect, Scale(transform), device, effects);
            }

            layered |= visual.Effect is not null || visual.AlphaMask is not null;
            CacheScope scope = cached ? new CacheScope() : cacheScope;
            if (depth < 256 && !hidden)
            {
                bool isLayerParent = visual == regions.LayerParent;
                if (isLayerParent)
                {
                    regions.LayerPhase(1);
                }

                foreach (VisualResource child in visual.Children)
                {
                    bool content = layerContent || (isLayerParent && !regions.Layer.Static.Contains(child));
                    Damage(child, transform, childClip, regions, covered || isDirty, effects, clipOwner, ownerClip, layered, depth + 1, visual, content, scope);
                }

                if (isLayerParent)
                {
                    regions.LayerPhase(2);
                }
            }

            if (cached)
            {
                // Hidden (its inside is not walked) or too deep: not known to be current.
                bool invalid = ownCacheInvalid || scope.Invalid || hidden || depth >= 256;
                if (invalid)
                {
                    visual.CacheInvalidPass = regions.Pass;
                    Caches.Invalidate(visual);
                    if (inCache)
                    {
                        cacheScope.Invalid = true;
                    }
                    else if (!outside && !wasDirty)
                    {
                        Rect changed = visual.PrevDeviceBounds;
                        changed.Union(device);
                        regions.Damage.Add(Spread(changed, effects));
                    }

                    if (regions.LayerParent is not null && !hidden)
                    {
                        regions.LayerCacheChanged(visual, layerContent, unclipped);
                    }
                }
            }
        }

        // What a change under effects reaches.
        private static Rect Spread(Rect changed, EnclosingEffect effects)
        {
            for (EnclosingEffect e = effects; e is not null && !changed.IsEmpty; e = e.Outer)
            {
                changed = e.Effect.NeedsWholeInput ? e.Bounds : e.Effect.Inflate(changed, e.Scale);
                if (!changed.IsEmpty)
                {
                    changed.Inflate(1, 1);
                }
            }

            return changed;
        }

        private void ScrollDamage(VisualResource visual, DirtyRegions regions, bool scrolled, EnclosingEffect effects, int depth)
        {
            if (visual.LastDamagePass != regions.Pass)
            {
                // Not reached by the damage pass (too deep).
                return;
            }

            bool cached = IsCacheActive(visual);
            if (cached && visual.CacheInvalidPass == regions.Pass)
            {
                // Its cache is rendered again: redrawn where it was and where it is.
                regions.AddChanged(Spread(visual.PrevDeviceBounds, effects), Spread(visual.LastDeviceBounds, effects));
                return;
            }

            if (visual.RemovedBounds is { Count: > 0 } removed)
            {
                foreach (Rect bounds in removed)
                {
                    regions.AddChanged(Spread(bounds, effects), Rect.Empty);
                }
            }

            if (regions.Dirty.Contains(visual) && !cached && regions.ContentDamage(visual, out int start, out int oldCount, out int newCount))
            {
                for (int k = start; k < start + oldCount; k++)
                {
                    regions.AddChanged(Spread(regions.ContentRect(k), effects), Rect.Empty);
                }

                for (int k = start + oldCount; k < start + oldCount + newCount; k++)
                {
                    regions.AddChanged(Rect.Empty, Spread(regions.ContentRect(k), effects));
                }
            }
            else if (regions.Dirty.Contains(visual))
            {
                if (regions.IsScrolled(visual))
                {
                    // Its pixels are shifted; what changed inside it still redraws.
                    scrolled = true;
                    regions.SeenScrolled = true;
                }
                else
                {
                    // Redrawn where it was, where the shift moved what it drew, and where it is: its subtree with it.
                    regions.AddChanged(Spread(visual.PrevDeviceBounds, effects), Spread(visual.LastDeviceBounds, effects));
                    return;
                }
            }

            if (IsHidden(visual))
            {
                return;
            }

            Rect viewport = regions.Viewport;
            bool whole = visual.Effect is not null || visual.AlphaMask is not null || visual.IsViewport3D || cached;
            if (!scrolled && regions.SeenScrolled && regions.LayerCopies.Count > 0)
            {
                // Drawn over the scrolled content: the strips copied from the scroll layer do not show it.
                regions.AddOverCopies(whole ? visual.LastDeviceBounds : ContentDeviceBounds(visual));
            }

            if (visual.Glass is not null && !whole && regions.TryGetGlass(visual, out Rect glass))
            {
                // Its pixels are those of what is behind it, which the shift does not know.
                glass = Spread(glass, effects);
                if (scrolled)
                {
                    regions.AddMoved(glass);
                }
                else if (glass.IntersectsWith(viewport))
                {
                    regions.AddUnchanged(glass);
                }
            }

            if (scrolled)
            {
                // Shifted pixels are what drawing it again gives only where its drawing is exact under whole-pixel moves
                // (RenderWalker.ToDevice): solid fills and outlines, text. Others (gradients, images, effects, caches)
                // redraw.
                if (whole)
                {
                    regions.AddMoved(visual.LastDeviceBounds);
                    if (DirtyRegions.TraceScroll)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  moved whole: {visual.GetHashCode():x8} {visual.LastDeviceBounds} (effect {visual.Effect is not null}, mask {visual.AlphaMask is not null}, 3D {visual.IsViewport3D}, cached {cached})");
                    }

                    return;
                }

                if (visual.Content is not null && !IsTranslationExact(visual))
                {
                    regions.AddMoved(ContentDeviceBounds(visual));
                    if (DirtyRegions.TraceScroll)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  moved not exact: {visual.GetHashCode():x8} {ContentDeviceBounds(visual)} transform {visual.LastDeviceTransform}");
                    }
                }
            }
            else
            {
                if (whole)
                {
                    // What it draws depends on more than its own content: its pixels in the viewport are redrawn.
                    if (visual.LastDeviceBounds.IntersectsWith(viewport))
                    {
                        regions.AddUnchanged(Spread(visual.LastDeviceBounds, effects));
                        return;
                    }

                    if (cached)
                    {
                        // Its inside is in the cache.
                        return;
                    }
                }
                else if (visual.Content is not null && !IsInvariantOver(visual, viewport, out Rect content))
                {
                    regions.AddUnchanged(Spread(content, effects));
                    if (DirtyRegions.TraceScroll)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  not invariant: {visual.GetHashCode():x8} {content}");
                    }
                }
            }

            if (visual.Effect is { } effect)
            {
                effects = new EnclosingEffect(effect, Scale(visual.LastDeviceTransform), visual.LastDeviceBounds, effects);
            }

            if (depth < 256)
            {
                foreach (VisualResource child in visual.Children)
                {
                    ScrollDamage(child, regions, scrolled, effects, depth + 1);
                }
            }
        }

        private Stack<(Matrix Transform, bool Uniform, SnappingFrame Snap)> _invariantStack;

        /// <summary>
        /// Whether a visual's own content draws the same on every pixel of <paramref name="area"/> (or nothing there): a
        /// shift of the pixels inside it keeps what the content contributes. Otherwise <paramref name="bounds"/> are the
        /// content's device bounds.
        /// </summary>
        private unsafe bool IsInvariantOver(VisualResource visual, Rect area, out Rect bounds)
        {
            Matrix transform = visual.LastDeviceTransform;
            bounds = ContentDeviceBounds(visual);
            if (bounds.IsEmpty || !bounds.IntersectsWith(area))
            {
                return true;
            }

            if (visual.Content is not RenderDataResource data)
            {
                return false;
            }

            // Every record either misses the area or fills it with one color (a background behind the content).
            byte[] instructions = data.Instructions;
            Channel channel = data.Channel;
            using Channel.ReadingScope reading = Channel.Reading(data);
            Stack<(Matrix Transform, bool Uniform, SnappingFrame Snap)> stack = _invariantStack ??= new();
            stack.Clear();
            bool uniform = true;
            SnappingFrame snap = visual.GetSnappingFrame(transform);
            fixed (byte* start = instructions)
            {
                int offset = 0;
                while (offset + sizeof(RenderData.RecordHeader) <= instructions.Length)
                {
                    var header = (RenderData.RecordHeader*)(start + offset);
                    byte* record = start + offset + sizeof(RenderData.RecordHeader);
                    offset += Math.Max(header->Size, sizeof(RenderData.RecordHeader));
                    switch (header->Id)
                    {
                        case MILCMD.MilPushTransform:
                            stack.Push((transform, uniform, snap));
                            if (channel.GetResource<TransformResource>(((MILCMD_PUSH_TRANSFORM*)record)->hTransform) is { } pushed)
                            {
                                transform = pushed.Value * transform;
                            }

                            continue;

                        case MILCMD.MilPushEffect:
                            // Spreads beyond what it draws.
                            if (DirtyRegions.TraceScroll)
                            {
                                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  not invariant: {visual.GetHashCode():x8} pushes an effect");
                            }

                            return false;

                        case MILCMD.MilPushClip:
                        case MILCMD.MilPushOpacityMask:
                            stack.Push((transform, uniform, snap));
                            uniform = false;
                            continue;

                        case MILCMD.MilPushOpacity:
                        case MILCMD.MilPushOpacityAnimate:
                            stack.Push((transform, uniform, snap));
                            continue;

                        // Snapping as the drawing does it (RenderData).
                        case MILCMD.MilPushGuidelineSet:
                        {
                            stack.Push((transform, uniform, snap));
                            var cmd = (MILCMD_PUSH_GUIDELINE_SET*)record;
                            if (cmd->hGuidelines != 0)
                            {
                                snap = channel.GetResource<GuidelineSetResource>(cmd->hGuidelines)?.CreateFrame(transform);
                            }

                            continue;
                        }

                        case MILCMD.MilPushGuidelineY1:
                            stack.Push((transform, uniform, snap));
                            snap = SnappingFrame.Create(default, new float[] { (float)((MILCMD_PUSH_GUIDELINE_Y1*)record)->coordinate, 0 }, dynamic: true, transform);
                            continue;

                        case MILCMD.MilPushGuidelineY2:
                        {
                            stack.Push((transform, uniform, snap));
                            var cmd = (MILCMD_PUSH_GUIDELINE_Y2*)record;
                            snap = SnappingFrame.Create(default, new float[] { (float)cmd->leadingCoordinate, (float)cmd->offsetToDrivenCoordinate }, dynamic: true, transform);
                            continue;
                        }

                        case MILCMD.MilPop:
                            if (stack.Count > 0)
                            {
                                (transform, uniform, snap) = stack.Pop();
                            }

                            continue;
                    }

                    Rect reach = BoundsCalculator.ConservativeRecord(channel, header->Id, record, transform);
                    if (reach.IsEmpty)
                    {
                        continue;
                    }

                    reach.Inflate(2, 2);
                    if (!reach.IntersectsWith(area))
                    {
                        continue;
                    }

                    // Conservative bounds reach a pixel or two further than a rectangle or a straight line draws (pen
                    // and antialiasing margins): a header's bottom line or a scroll bar's track that ends where the
                    // viewport starts draws nothing in it. Its exact device rectangle (as drawn: rounded to 1/256
                    // pixel and snapped) decides; under a clip or opacity mask too (they only take away).
                    if (ExactOuter(channel, header->Id, record, transform, snap, out Rect outer) && !Overlaps(outer, area))
                    {
                        continue;
                    }

                    if (!uniform || !FillsUniformly(channel, header->Id, record, transform, snap, area))
                    {
                        if (DirtyRegions.TraceScroll)
                        {
                            string detail = header->Id == MILCMD.MilDrawRectangle
                                ? $" rect {((MILCMD_DRAW_RECTANGLE*)record)->rectangle} brush {channel.GetResource<BrushResource>(((MILCMD_DRAW_RECTANGLE*)record)->hBrush)?.GetType().Name} pen {channel.GetResource<PenResource>(((MILCMD_DRAW_RECTANGLE*)record)->hPen)?.CurrentThickness} transform {transform} snap {snap is not null}"
                                : "";
                            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  not invariant: {visual.GetHashCode():x8} {header->Id} reaching {reach}{(uniform ? "" : " under a clip or opacity mask")} over {area}{detail}");
                        }

                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Whether a rectangle record covers every pixel of <paramref name="area"/> (whole pixels) completely with one
        /// solid color, its outline outside them: where its edges land after pixel snapping, as the drawing snaps them.
        /// </summary>
        private static unsafe bool FillsUniformly(Channel channel, MILCMD id, byte* record, Matrix transform, SnappingFrame snap, Rect area)
        {
            Rect rect;
            double radiusX = 0, radiusY = 0;
            uint brushHandle, penHandle;
            switch (id)
            {
                case MILCMD.MilDrawRectangle:
                {
                    var cmd = (MILCMD_DRAW_RECTANGLE*)record;
                    rect = cmd->rectangle;
                    brushHandle = cmd->hBrush;
                    penHandle = cmd->hPen;
                    break;
                }

                case MILCMD.MilDrawRoundedRectangle:
                {
                    var cmd = (MILCMD_DRAW_ROUNDED_RECTANGLE*)record;
                    rect = cmd->rectangle;
                    radiusX = Math.Abs(cmd->radiusX);
                    radiusY = Math.Abs(cmd->radiusY);
                    brushHandle = cmd->hBrush;
                    penHandle = cmd->hPen;
                    break;
                }

                default:
                    return false;
            }

            if (transform.M12 != 0 || transform.M21 != 0 || rect.IsEmpty)
            {
                return false;
            }

            if (brushHandle != 0 && channel.GetResource<BrushResource>(brushHandle) is not SolidColorBrushResource)
            {
                return false;
            }

            double sx = Math.Abs(transform.M11), sy = Math.Abs(transform.M22);
            double pen = 0;
            if (penHandle != 0 && channel.GetResource<PenResource>(penHandle) is { } penResource && penResource.Brush is not null)
            {
                pen = Math.Max(0, penResource.CurrentThickness) / 2;
            }

            // The fill's edges (or the outline's inner edges) as drawn: transformed to device pixels, rounded to
            // 1/256 pixel relative to the whole pixel of the transform's origin (RenderWalker.ToDevice), then snapped.
            // Without the rounding a fill whose edge lies at a fraction of a pixel and snaps onto the viewport's edge
            // (a DataGrid's background 454.37 pixels high) missed it by the rounding of the snapping offset (up to
            // 1/512 pixel) and every scroll of the viewport redrew all of it.
            Rect device = Rect.Transform(rect, transform);
            double wholeX = Math.Floor(transform.OffsetX), wholeY = Math.Floor(transform.OffsetY);
            if (!DeviceEdge(device.Left + (pen * sx), wholeX, out float left) || !DeviceEdge(device.Top + (pen * sy), wholeY, out float top) ||
                !DeviceEdge(device.Right - (pen * sx), wholeX, out float right) || !DeviceEdge(device.Bottom - (pen * sy), wholeY, out float bottom))
            {
                return false;
            }

            if (pen > 0 || snap is not null)
            {
                // The drawing snaps the fill's points and the widened outline's points (its inner edges among them) by
                // the nearest guideline: the same edges snap the same way here. An outline's inner edges are straight
                // lines at the rectangle's sides less half the pen, exact under the 1/256 pixel rounding of device
                // polygons (RenderWalker.ToDevice), so no margin is needed for a pen of a pixel or more: a viewport that
                // starts where a border ends (a DataGrid's rows inside its 1-pixel border) is invariant. A pixel of
                // margin made every scroll of such a viewport redraw all of it whenever its edges lay on whole pixels
                // (which depends on the layout above it, such as the fonts' metrics). Thinner pens keep the pixel of
                // margin.
                float margin = pen > 0 && (pen * 2 * sx < 1 || pen * 2 * sy < 1) ? 1 : 0;
                snap?.SnapPoint(ref left, ref top);
                snap?.SnapPoint(ref right, ref bottom);
                left += margin;
                top += margin;
                right -= margin;
                bottom -= margin;
            }

            const double Epsilon = 1.0 / 1024;
            var inner = new Rect(left - Epsilon, top - Epsilon, Math.Max(0, right - left + (2 * Epsilon)), Math.Max(0, bottom - top + (2 * Epsilon)));
            if (!Contains(inner, area))
            {
                return false;
            }

            if (radiusX > 0 && radiusY > 0)
            {
                // The rounded corners: the area misses the corner squares of the radius (and a pixel) where the fill or
                // the outline's inner edge curves.
                double rx = (radiusX * sx) + 1, ry = (radiusY * sy) + 1;
                return !Overlaps(area, new Rect(inner.Left, inner.Top, rx, ry)) &&
                    !Overlaps(area, new Rect(Math.Max(inner.Left, inner.Right - rx), inner.Top, rx, ry)) &&
                    !Overlaps(area, new Rect(inner.Left, Math.Max(inner.Top, inner.Bottom - ry), rx, ry)) &&
                    !Overlaps(area, new Rect(Math.Max(inner.Left, inner.Right - rx), Math.Max(inner.Top, inner.Bottom - ry), rx, ry));
            }

            return true;
        }

        /// <summary>
        /// A device coordinate of a polygon point as <see cref="RenderWalker.ToDevice"/> gives it: rounded to 1/256 pixel
        /// relative to the whole pixel <paramref name="whole"/>. False when it lies too close to the middle between two
        /// steps to be sure which way the drawing rounds it.
        /// </summary>
        private static bool DeviceEdge(double device, double whole, out float value)
        {
            double fraction = device - whole;
            double steps = fraction * 256;
            if (!(Math.Abs(fraction) < 1 << 14) || Math.Abs(steps - Math.Floor(steps) - 0.5) < 1.0 / 64)
            {
                value = 0;
                return false;
            }

            value = RenderWalker.Quantize((float)fraction) + (float)whole;
            return true;
        }

        /// <summary>
        /// The exact device rectangle a rectangle or an axis-aligned straight line covers (its outline's outer edges as
        /// drawn: rounded to 1/256 pixel and snapped), when the record is one whose drawn points all lie on that
        /// rectangle's sides or inside it: no rounded corners, round joins, round, square or triangle caps, or dashes,
        /// whose curved or extended points could snap differently.
        /// </summary>
        private static unsafe bool ExactOuter(Channel channel, MILCMD id, byte* record, Matrix transform, SnappingFrame snap, out Rect outer)
        {
            outer = Rect.Empty;
            if (transform.M12 != 0 || transform.M21 != 0)
            {
                return false;
            }

            Rect rect;
            uint penHandle;
            bool line = false;
            switch (id)
            {
                case MILCMD.MilDrawRectangle:
                {
                    var cmd = (MILCMD_DRAW_RECTANGLE*)record;
                    rect = cmd->rectangle;
                    penHandle = cmd->hPen;
                    break;
                }

                case MILCMD.MilDrawLine:
                {
                    var cmd = (MILCMD_DRAW_LINE*)record;
                    if (cmd->point0.X != cmd->point1.X && cmd->point0.Y != cmd->point1.Y)
                    {
                        return false;
                    }

                    rect = new Rect(cmd->point0, cmd->point1);
                    penHandle = cmd->hPen;
                    line = true;
                    break;
                }

                default:
                    return false;
            }

            if (rect.IsEmpty)
            {
                return false;
            }

            double pen = 0;
            if (penHandle != 0 && channel.GetResource<PenResource>(penHandle) is { Brush: not null } penResource)
            {
                if (penResource.DashStyle is { Dashes.Length: > 0 } || penResource.LineJoin == PenLineJoin.Round ||
                    (line && (penResource.StartLineCap != PenLineCap.Flat || penResource.EndLineCap != PenLineCap.Flat)))
                {
                    return false;
                }

                pen = Math.Max(0, penResource.CurrentThickness) / 2;
            }
            else if (line)
            {
                // A line without a pen draws nothing.
                return true;
            }

            double sx = Math.Abs(transform.M11), sy = Math.Abs(transform.M22);
            Rect device = Rect.Transform(rect, transform);
            double wholeX = Math.Floor(transform.OffsetX), wholeY = Math.Floor(transform.OffsetY);

            // A line's ends are flat: along it the outline ends at its points.
            double growX = line && rect.Height == 0 ? 0 : pen * sx, growY = line && rect.Width == 0 ? 0 : pen * sy;
            if (!DeviceEdge(device.Left - growX, wholeX, out float left) || !DeviceEdge(device.Top - growY, wholeY, out float top) ||
                !DeviceEdge(device.Right + growX, wholeX, out float right) || !DeviceEdge(device.Bottom + growY, wholeY, out float bottom))
            {
                return false;
            }

            snap?.SnapPoint(ref left, ref top);
            snap?.SnapPoint(ref right, ref bottom);
            if (!(right >= left) || !(bottom >= top))
            {
                return false;
            }

            outer = new Rect(left, top, right - left, bottom - top);
            return true;
        }

        // Whether two rectangles share an area (not only an edge).
        private static bool Overlaps(Rect a, Rect b) =>
            !a.IsEmpty && !b.IsEmpty && a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

        private static bool Contains(Rect outer, Rect inner) =>
            !outer.IsEmpty && outer.Left <= inner.Left && outer.Top <= inner.Top && outer.Right >= inner.Right && outer.Bottom >= inner.Bottom;

        /// <summary>Where a visual's own content draws in the current frame (device pixels, conservative), or empty.</summary>
        private Rect ContentDeviceBounds(VisualResource visual)
        {
            Rect local = visual.Content switch
            {
                RenderDataResource renderData => ContentBounds(renderData),
                DrawingResource => visual.CullDrawingEpoch == _epoch ? visual.CullDrawingBounds : BoundsCalculator.Unbounded,
                _ => Rect.Empty,
            };

            if (local.IsEmpty || visual.DeviceClip.IsEmpty)
            {
                return Rect.Empty;
            }

            Rect bounds = local == BoundsCalculator.Unbounded ? visual.DeviceClip : Rect.Transform(local, visual.LastDeviceTransform);
            bounds.Inflate(2, 2);
            bounds.Intersect(visual.DeviceClip);
            return bounds;
        }

        /// <summary>
        /// Whether a visual's own content draws exactly the same pixels when it moves by whole pixels: solid fills and
        /// outlines (<see cref="ToDevice"/>), upright text, clips and opacity; not gradients, images, drawings, opacity
        /// masks or effects (their sampling depends on where they are). Cached per render data and content epoch.
        /// </summary>
        private unsafe bool IsTranslationExact(VisualResource visual)
        {
            if (visual.Content is not RenderDataResource data)
            {
                return visual.Content is null;
            }

            if (visual.LastDeviceTransform.M12 != 0 || visual.LastDeviceTransform.M21 != 0)
            {
                return false;
            }

            if (data.ExactVersion == data.Version && data.ExactEpoch == _epoch)
            {
                return data.IsTranslationExact;
            }

            bool exact = true;
            Channel channel = data.Channel;
            using Channel.ReadingScope reading = Channel.Reading(data);
            byte[] instructions = data.Instructions;
            fixed (byte* start = instructions)
            {
                int offset = 0;
                while (exact && offset + sizeof(RenderData.RecordHeader) <= instructions.Length)
                {
                    var header = (RenderData.RecordHeader*)(start + offset);
                    byte* record = start + offset + sizeof(RenderData.RecordHeader);
                    offset += Math.Max(header->Size, sizeof(RenderData.RecordHeader));
                    exact = header->Id switch
                    {
                        MILCMD.MilDrawLine => IsSolid(channel, 0, ((MILCMD_DRAW_LINE*)record)->hPen),
                        MILCMD.MilDrawRectangle => IsSolid(channel, ((MILCMD_DRAW_RECTANGLE*)record)->hBrush, ((MILCMD_DRAW_RECTANGLE*)record)->hPen),
                        MILCMD.MilDrawRoundedRectangle => IsSolid(channel, ((MILCMD_DRAW_ROUNDED_RECTANGLE*)record)->hBrush, ((MILCMD_DRAW_ROUNDED_RECTANGLE*)record)->hPen),
                        MILCMD.MilDrawEllipse => IsSolid(channel, ((MILCMD_DRAW_ELLIPSE*)record)->hBrush, ((MILCMD_DRAW_ELLIPSE*)record)->hPen),
                        MILCMD.MilDrawGeometry => IsSolid(channel, ((MILCMD_DRAW_GEOMETRY*)record)->hBrush, ((MILCMD_DRAW_GEOMETRY*)record)->hPen),
                        MILCMD.MilDrawGlyphRun => channel.GetResource<BrushResource>(((MILCMD_DRAW_GLYPH_RUN*)record)->hForegroundBrush) is null or SolidColorBrushResource,
                        MILCMD.MilPushTransform => channel.GetResource<TransformResource>(((MILCMD_PUSH_TRANSFORM*)record)->hTransform) is not { } t || (t.Value.M12 == 0 && t.Value.M21 == 0),
                        MILCMD.MilPushClip or MILCMD.MilPushOpacity or MILCMD.MilPushOpacityAnimate or MILCMD.MilPushGuidelineSet
                            or MILCMD.MilPushGuidelineY1 or MILCMD.MilPushGuidelineY2 or MILCMD.MilPop => true,
                        _ => false,
                    };
                }
            }

            data.IsTranslationExact = exact;
            data.ExactVersion = data.Version;
            data.ExactEpoch = _epoch;
            return exact;
        }

        private static bool IsSolid(Channel channel, uint brush, uint pen) =>
            (brush == 0 || channel.GetResource<BrushResource>(brush) is null or SolidColorBrushResource) &&
            (pen == 0 || channel.GetResource<PenResource>(pen) is not { Brush: { } penBrush } || penBrush is SolidColorBrushResource);

        /// <summary>The conservative bounds of render data (culling's cache).</summary>
        private Rect ContentBounds(RenderDataResource renderData)
        {
            if (renderData.CullVersion != renderData.Version || renderData.CullEpoch != _epoch)
            {
                renderData.CullBounds = BoundsCalculator.ConservativeRenderData(renderData);
                renderData.CullVersion = renderData.Version;
                renderData.CullEpoch = _epoch;
            }

            return renderData.CullBounds;
        }
    }
}
