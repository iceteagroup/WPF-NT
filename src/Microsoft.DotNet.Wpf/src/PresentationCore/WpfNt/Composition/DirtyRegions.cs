// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition.Resources;
using Engine = System.Drawing.Engine.Geometry;
using Rect = System.Windows.Rect;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Dirty regions of a window's frames (milcore's <c>CDirtyRegion2</c> and the precompute walk): which visuals a set
    /// of changed resources affects, the few device rectangles that cover where they were and where they are, and
    /// scrolling: when the content of a clipped viewport moved by whole device pixels, the pixels that stay visible are
    /// shifted and only what the move uncovered is redrawn.
    /// </summary>
    /// <remarks>
    /// A resource affects the visuals that draw with it: the resources that resolved it while processing a command
    /// (<see cref="ServerResource.GetDependents"/>, e.g. a pen of a brush, a visual's transform or content) and the visuals
    /// that looked it up while drawing (<see cref="ServerResource.GetUsers"/>, e.g. a brush in render data), transitively.
    /// A visual changes its parent's subtree but not the parent's own drawing, so the walk goes on through parents
    /// (a visual brush showing an ancestor must redraw) without marking them dirty. One instance per window target: the
    /// collections are reused from frame to frame.
    /// </remarks>
    internal sealed class DirtyRegions
    {
        /// <summary>The most rectangles a frame redraws separately; more are merged (WPF keeps a few, too).</summary>
        private const int MaxRectangles = 6;

        /// <summary>From this many rectangles on, whether they cover most of the window is found out before merging them (fewer merge faster).</summary>
        private const int MinCoverageRectangles = 64;

        private static long s_pass;

        private static readonly bool s_traceScroll = global::WpfNt.Platform.Diagnostics.TraceOutput.IsOn("WPFNT_TRACE_SCROLL");

        internal static bool TraceScroll => s_traceScroll;

        /// <summary>The visuals whose drawing changed (their subtrees redraw where they were and where they are).</summary>
        internal HashSet<VisualResource> Dirty { get; } = new();

        /// <summary>The dirty visuals that only moved (offset or transform): candidates for scrolling.</summary>
        internal HashSet<VisualResource> Moved { get; } = new();

        private readonly HashSet<VisualResource> _reachedOther = new();
        private readonly HashSet<ServerResource> _seen = new();
        private readonly Queue<ServerResource> _queue = new();
        private readonly List<VisualResource> _users = new();
        private readonly List<ServerResource> _dependents = new();

        /// <summary>The damage of the current pass (device rectangles, unclipped).</summary>
        internal List<Rect> Damage { get; } = new();

        /// <summary>The damage of the current pass when the chosen viewport scrolls.</summary>
        private readonly List<Rect> _scrollDamage = new();

        /// <summary>The moved visuals that can scroll: the clip owner they move in and how far.</summary>
        private readonly Dictionary<VisualResource, Candidate> _candidates = new();
        private readonly Dictionary<(VisualResource Owner, int X, int Y), double> _groups = new();

        private List<Rectangle> _rectangles = new();
        private List<Rectangle> _scrollRectangles = new();

        /// <summary>This pass and the target's previous one (<see cref="VisualResource.LastDamagePass"/>).</summary>
        internal long Pass { get; private set; }

        internal long PreviousPass { get; private set; }

        /// <summary>Gets the rectangles to redraw (after <see cref="Collect"/>).</summary>
        internal List<Rectangle> Rectangles => _rectangles;

        /// <summary>Gets whether the frame scrolls: the pixels of <see cref="ScrollSource"/> move by (<see cref="ScrollX"/>, <see cref="ScrollY"/>) first.</summary>
        internal bool Scrolls { get; private set; }

        /// <summary>Gets whether a viewport's content moved by whole pixels but shifting its pixels would not redraw less.</summary>
        internal bool ScrollRejected { get; private set; }

        internal Rectangle ScrollSource { get; private set; }

        internal int ScrollX { get; private set; }

        internal int ScrollY { get; private set; }

        /// <summary>The chosen viewport (the clip owner) of the current pass, its whole device pixels inside the clip, and the move.</summary>
        private VisualResource _owner;
        private Rect _inner;
        private Rect _outer;
        private Rect _destination;
        private int _dx;
        private int _dy;

        private readonly record struct Candidate(VisualResource Owner, int X, int Y, Rect Clip);

        /// <summary>
        /// Records where every visual is (always, for the next frame) and computes the rectangles to redraw for what
        /// <paramref name="changed"/> affects (none when it is null: a whole redraw), with a scroll when it costs less.
        /// </summary>
        internal void Collect(RenderWalker walker, VisualResource root, IReadOnlyCollection<ServerResource> changed, int width, int height)
        {
            Pass = Interlocked.Increment(ref s_pass);
            LayerCopies.Clear();
            _layerDirty.Clear();
            _layerRemoved.Clear();
            LayerOver.Clear();
            LayerFresh = false;
            _layerBehindChanged = false;
            _layerMoved = false;
            _layerViewportNow = Rectangle.Empty;
            if (changed is null || !ScrollLayer.Enabled || NoLayer)
            {
                // Changes not tracked: what the layer holds is not known to be current.
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.ChangesNotTracked, "changes not tracked");
            }

            if (changed is null)
            {
                // Nor what the bitmap caches hold.
                Caches.InvalidateAll();
            }

            _layerBlocked = false;
            FindDirty(changed);
            Caches.Promote(_movedOnly ??= visual => Dirty.Contains(visual) && !InvalidatesCache(visual));
            Damage.Clear();
            _candidates.Clear();
            Scrolls = false;
            var window = new Rect(0, 0, width, height);
            _window = window;
            _glass.Clear();
            _glassDrawn.Clear();
            _glassDamage.Clear();
            bool tracked = changed is not null && Dirty.Count + _removedCount > 0;
            walker.CollectDamage(root, this, tracked, window);
            SettleGlass(whole: changed is null, tracked);
            Caches.InvalidateUnreached(Pass);
            if (_layerBlocked)
            {
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.BitmapCache, "its content is drawn through a bitmap cache");
            }

            ToRectangles(Damage, window, _rectangles);
            bool scrolls = _candidates.Count > 0 && ChooseScroll(window);
            _groups.Clear();
            UpdateLayer();
            if (scrolls)
            {
                _scrollDamage.Clear();
                _seenScrolled = false;
                AddExposed();
                walker.CollectScrollDamage(root, this);
                foreach (Rect pane in _glassDamage)
                {
                    AddChanged(pane, pane);
                }

                ToRectangles(_scrollDamage, window, _scrollRectangles);
                if (s_traceScroll)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll: viewport {_inner} by ({_dx}, {_dy}): {Area(_scrollRectangles)} px against {Area(_rectangles)} px; {string.Join("; ", _scrollDamage)}");
                }
                if (Area(_scrollRectangles) + (CopiedArea() / 8) < Area(_rectangles))
                {
                    (_rectangles, _scrollRectangles) = (_scrollRectangles, _rectangles);
                    Scrolls = true;
                    Rect source = _inner;
                    source.Intersect(Rect.Offset(_inner, -_dx, -_dy));
                    ScrollSource = Rectangle.FromLTRB((int)source.Left, (int)source.Top, (int)source.Right, (int)source.Bottom);
                    ScrollX = _dx;
                    ScrollY = _dy;
                }
            }

            if (!Scrolls)
            {
                LayerCopies.Clear();
            }

            ScrollRejected = scrolls && !Scrolls;
            if (ScrollRejected && global::WpfNt.Platform.Diagnostics.RenderStatistics.TraceRender)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll: viewport {_inner} by ({_dx}, {_dy}) not shifted: {Area(_scrollRectangles)} px to redraw with the shift against {Area(_rectangles)} px without");
            }

            CreateLayer(scrolls);
            _owner = null;
            PreviousPass = Pass;
        }

        /// <summary>Gets the rectangle the scrolled pixels land in.</summary>
        internal Rectangle ScrollDestination => Scrolls ? new Rectangle(ScrollSource.X + ScrollX, ScrollSource.Y + ScrollY, ScrollSource.Width, ScrollSource.Height) : Rectangle.Empty;

        private int _removedCount;

        // The visuals whose drawing the changed resources affect, and those of them that only moved.
        private void FindDirty(IReadOnlyCollection<ServerResource> changed)
        {
            Dirty.Clear();
            Moved.Clear();
            _contentChanges.Clear();
            _contentDamage.Clear();
            _contentRects.Clear();
            _contentEqual.Clear();
            _reachedOther.Clear();
            _seen.Clear();
            _queue.Clear();
            _removedCount = 0;
            if (changed is null)
            {
                return;
            }

            foreach (ServerResource resource in changed)
            {
                if (resource is VisualResource visual)
                {
                    if ((visual.Changes & (ChangeKinds.Move | ChangeKinds.Other | ChangeKinds.Content | ChangeKinds.Alpha)) != 0)
                    {
                        Dirty.Add(visual);
                        if (visual.Changes is ChangeKinds.Move or (ChangeKinds.Move | ChangeKinds.Children))
                        {
                            Moved.Add(visual);
                        }

                        // New render data: what differs from the last redraws (RenderDataDiff).
                        if ((visual.Changes & ~ChangeKinds.Children) == ChangeKinds.Content && visual.HasPreviousContent &&
                            visual.PreviousContent is null or RenderDataResource && visual.Content is null or RenderDataResource)
                        {
                            var previous = visual.PreviousContent as RenderDataResource;
                            _contentChanges[visual] = (previous?.PreviousInstructions ?? previous?.Instructions, previous?.Channel ?? visual.Channel);
                        }
                    }

                    // Children inserted draw where they are now, removed ones are redrawn where they were; the parent's
                    // own drawing did not change.
                    if (visual.HasPreviousChildren)
                    {
                        CompareChildren(visual);
                    }

                    _removedCount += visual.RemovedBounds?.Count ?? 0;
                }

                _queue.Enqueue(resource);
            }

            while (_queue.Count > 0)
            {
                ServerResource resource = _queue.Dequeue();
                if (!_seen.Add(resource))
                {
                    continue;
                }

                bool visual = resource is VisualResource;
                if (!visual)
                {
                    _users.Clear();
                    resource.GetUsers(_users);
                    foreach (VisualResource user in _users)
                    {
                        Dirty.Add(user);
                        _reachedOther.Add(user);
                        _queue.Enqueue(user);
                    }
                }

                _dependents.Clear();
                resource.GetDependents(_dependents);
                foreach (ServerResource dependent in _dependents)
                {
                    if (!visual && dependent is VisualResource dependentVisual)
                    {
                        Dirty.Add(dependentVisual);
                        if (resource is TransformResource && dependentVisual.Transform == resource)
                        {
                            // Its transform changed: it moved.
                            Moved.Add(dependentVisual);
                        }
                        else if (resource is RenderDataResource renderData && dependentVisual.Content == renderData && renderData.PreviousInstructions is not null)
                        {
                            // Its render data was replaced in place.
                            _contentChanges.TryAdd(dependentVisual, (renderData.PreviousInstructions, renderData.Channel));
                        }
                        else
                        {
                            _reachedOther.Add(dependentVisual);
                        }
                    }

                    _queue.Enqueue(dependent);
                }
            }

            Moved.ExceptWith(_reachedOther);
            foreach (VisualResource visual in _reachedOther)
            {
                _contentChanges.Remove(visual);
            }

            _users.Clear();
            _dependents.Clear();
            _seen.Clear();
        }

        /// <summary>The bitmap caches of the window (<see cref="BitmapCacheStore"/>).</summary>
        internal BitmapCacheStore Caches { get; } = new();

        /// <summary>
        /// Gets whether a visual's change makes its own bitmap cache out of date: its content, clip, children or a
        /// resource its drawing uses changed (not only its offset, transform or opacity, which apply when the cache is
        /// composited).
        /// </summary>
        internal bool InvalidatesCache(VisualResource visual) =>
            Dirty.Contains(visual) && (_reachedOther.Contains(visual) || _contentChanges.ContainsKey(visual) || (visual.Changes & (ChangeKinds.Other | ChangeKinds.Content)) != 0);

        private bool _layerBlocked;
        private Func<VisualResource, bool> _movedOnly;

        /// <summary>The scroll layer's content is drawn through a bitmap cache: the layer is released after the damage pass.</summary>
        internal void BlockLayer() => _layerBlocked = true;

        /// <summary>Gets or sets whether the window has no scroll layer: its frame is on the GPU.</summary>
        internal bool NoLayer { get; set; }

        /// <summary>
        /// A visual with glass (<see cref="GlassState"/>) that the damage pass reached: what it reads, what it draws inside its
        /// clip, and the damage before it. Visuals are visited in the order they are drawn, so only that damage is behind it.
        /// </summary>
        private readonly record struct Pane(VisualResource Visual, Rect Reads, Rect Drawn, Rect Damage, int Before, bool Behind);

        private readonly List<Pane> _glass = new();

        /// <summary>Where the glass is drawn whose background did not change.</summary>
        private readonly Dictionary<VisualResource, Rect> _glassDrawn = new();

        /// <summary>Where glass is drawn again.</summary>
        private readonly List<Rect> _glassDamage = new();

        /// <summary>The damage pass reached a visual with glass, after its own damage was recorded.</summary>
        internal void AddGlass(VisualResource visual, Rect reads, Rect drawn, Rect damage, bool layerContent)
        {
            _glass.Add(new Pane(visual, reads, drawn, damage, Damage.Count, _layerPhase != 2));
            if (layerContent)
            {
                // What is behind it depends on where it is scrolled to: the layer cannot hold it.
                BlockLayer();
            }
        }

        /// <summary>Gets where a visual's glass is drawn in this frame (inside its clip), if what is behind it did not change.</summary>
        internal bool TryGetGlass(VisualResource visual, out Rect drawn) => _glassDrawn.TryGetValue(visual, out drawn);

        // After the damage pass: glass over something that changed is drawn again, and so is glass over that glass.
        private void SettleGlass(bool whole, bool tracked)
        {
            int original = Damage.Count;
            foreach (Pane pane in _glass)
            {
                bool changed = whole;
                if (tracked)
                {
                    for (int i = 0; i < Damage.Count && !changed; i++)
                    {
                        changed = (i < pane.Before || i >= original) && Damage[i].IntersectsWith(pane.Reads);
                    }
                }

                if (changed)
                {
                    pane.Visual.GlassPicture = null;
                    Damage.Add(pane.Damage);
                    _glassDamage.Add(pane.Damage);
                    if (pane.Behind && Layer is { } layer)
                    {
                        Rectangle v = layer.Viewport;
                        _layerBehindChanged |= pane.Drawn.IntersectsWith(new Rect(v.X, v.Y, v.Width, v.Height));
                    }
                }
                else
                {
                    _glassDrawn[pane.Visual] = pane.Drawn;
                }
            }
        }

        /// <summary>A visual's bitmap cache changed (damage pass): the scroll layer forgets where it is, as for a change of it.</summary>
        internal void LayerCacheChanged(VisualResource visual, bool content, Rect unclipped)
        {
            if (Layer is null)
            {
                return;
            }

            if (content)
            {
                if (visual.LayerPass == Pass && !_layerDirty.Contains(visual))
                {
                    _layerDirty.Add(visual);
                }
            }
            else
            {
                LayerVisit(visual, false, true, unclipped);
            }
        }

        /// <summary>The visuals whose only change is new render data, with the instructions they drew at the last render.</summary>
        private readonly Dictionary<VisualResource, (byte[] Instructions, Channel Channel)> _contentChanges = new();

        /// <summary>The device rectangles of what differs in the content of those visuals (where it was, where it is): the indices in <see cref="_contentRects"/>.</summary>
        private readonly Dictionary<VisualResource, (int Start, int Old, int New)> _contentDamage = new();
        private readonly List<Rect> _contentRects = new();
        private readonly List<Rect> _oldLocal = new();
        private readonly List<Rect> _newLocal = new();
        private readonly RenderDataDiff _diff = new();

        /// <summary>
        /// For a dirty visual whose only change is new render data (damage pass): the device rectangles of the records that
        /// differ, where they were and where they are; false when the whole visual redraws.
        /// </summary>
        internal bool ContentDamage(VisualResource visual, out int start, out int oldCount, out int newCount)
        {
            start = oldCount = newCount = 0;
            if (s_traceScroll)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  content {visual.GetHashCode():x8}: changes {visual.Changes} candidate {_contentChanges.ContainsKey(visual)} other {_reachedOther.Contains(visual)} pass {visual.PrevDamagePass}/{PreviousPass} bounds {visual.LastDeviceBounds}");
            }

            if (!_contentChanges.TryGetValue(visual, out (byte[] Instructions, Channel Channel) previous) ||
                visual.PrevDamagePass != PreviousPass || PreviousPass == 0 || visual.Effect is not null || visual.AlphaMask is not null)
            {
                return false;
            }

            if (_contentDamage.TryGetValue(visual, out (int Start, int Old, int New) known))
            {
                (start, oldCount, newCount) = known;
                return true;
            }

            var current = visual.Content as RenderDataResource;
            _oldLocal.Clear();
            _newLocal.Clear();
            bool compared;
            using (Channel.Reading(current))
            {
                // The new records' handles as the render data names them (the old ones resolve as at the last render).
                compared = _diff.Compare(previous.Instructions, previous.Channel, current?.Instructions, current?.Channel ?? visual.Channel, _oldLocal, _newLocal);
            }

            if (s_traceScroll)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  diff {compared} {_diff.Reason}: {previous.Instructions?.Length} -> {current?.Instructions.Length} bytes, old {string.Join(" ", _oldLocal)} new {string.Join(" ", _newLocal)}");
            }

            if (!compared)
            {
                return false;
            }

            if (_oldLocal.Count == 0 && _newLocal.Count == 0)
            {
                _contentEqual.Add(visual);
            }

            start = _contentRects.Count;
            foreach (Rect local in _oldLocal)
            {
                AddContentRect(local, visual.PrevDeviceTransform, visual.PrevDeviceBounds);
            }

            oldCount = _contentRects.Count - start;
            foreach (Rect local in _newLocal)
            {
                AddContentRect(local, visual.LastDeviceTransform, visual.LastDeviceBounds);
            }

            newCount = _contentRects.Count - start - oldCount;
            _contentDamage[visual] = (start, oldCount, newCount);
            return true;
        }

        /// <summary>The visuals whose new render data draws exactly what the last did (<see cref="ContentDamage"/>).</summary>
        private readonly HashSet<VisualResource> _contentEqual = new();

        /// <summary>Gets whether a visual's only change is new render data that draws what the last did (after <see cref="ContentDamage"/>).</summary>
        internal bool ContentUnchanged(VisualResource visual) => _contentEqual.Contains(visual);

        /// <summary>Gets a rectangle of <see cref="ContentDamage"/>.</summary>
        internal Rect ContentRect(int index) => _contentRects[index];

        // A record's bounds on the device: snapping and antialiasing reach two pixels further; within the visual's bounds then.
        private void AddContentRect(Rect local, Matrix transform, Rect within)
        {
            Rect device = Rect.Transform(local, transform);
            device.Inflate(2, 2);
            device.Intersect(within);
            if (!device.IsEmpty)
            {
                _contentRects.Add(device);
            }
        }

        private readonly Dictionary<VisualResource, int> _previousIndex = new();
        private readonly HashSet<VisualResource> _currentChildren = new();
        private readonly List<int> _sequence = new();
        private readonly List<int> _sequenceChild = new();
        private readonly List<int> _tails = new();
        private readonly List<int> _predecessors = new();

        /// <summary>
        /// Compares a visual's children with those of the last render (WPF removes all children and inserts them again
        /// when any changed): new children are dirty, removed ones leave their last bounds to redraw, and of the children
        /// kept, those whose order relative to the others changed (outside the longest sequence kept in order) are dirty.
        /// </summary>
        private void CompareChildren(VisualResource visual)
        {
            List<VisualResource> previous = visual.PreviousChildren;
            List<VisualResource> children = visual.Children;
            visual.RemovedBounds?.Clear();
            _previousIndex.Clear();
            _currentChildren.Clear();
            for (int i = 0; i < previous.Count; i++)
            {
                _previousIndex.TryAdd(previous[i], i);
            }

            _sequence.Clear();
            _sequenceChild.Clear();
            for (int j = 0; j < children.Count; j++)
            {
                VisualResource child = children[j];
                _currentChildren.Add(child);
                if (_previousIndex.TryGetValue(child, out int i))
                {
                    _sequence.Add(i);
                    _sequenceChild.Add(j);
                }
                else
                {
                    Dirty.Add(child);
                    _reachedOther.Add(child);
                }
            }

            foreach (VisualResource child in previous)
            {
                if (!_currentChildren.Contains(child) && !child.LastDeviceBounds.IsEmpty)
                {
                    (visual.RemovedBounds ??= new()).Add(child.LastDeviceBounds);
                }

                if (!_currentChildren.Contains(child) && Layer is not null && child.LayerPass == PreviousPass && PreviousPass != 0)
                {
                    // Removed content of the scroll layer: not painted there any more.
                    _layerRemoved.Add(child.LayerDevice);
                }
            }

            // The longest increasing sequence of previous indices (patience sorting): those children kept their order.
            _tails.Clear();
            _predecessors.Clear();
            for (int k = 0; k < _sequence.Count; k++)
            {
                int value = _sequence[k];
                int lo = 0, hi = _tails.Count;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (_sequence[_tails[mid]] < value)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                _predecessors.Add(lo > 0 ? _tails[lo - 1] : -1);
                if (lo == _tails.Count)
                {
                    _tails.Add(k);
                }
                else
                {
                    _tails[lo] = k;
                }
            }

            if (_tails.Count == _sequence.Count)
            {
                return;
            }

            // Mark the kept ones (by negating their previous index), then the others are dirty.
            for (int k = _tails.Count > 0 ? _tails[^1] : -1; k >= 0; k = _predecessors[k])
            {
                _sequence[k] = -1;
            }

            for (int k = 0; k < _sequence.Count; k++)
            {
                if (_sequence[k] >= 0)
                {
                    VisualResource child = children[_sequenceChild[k]];
                    Dirty.Add(child);
                    _reachedOther.Add(child);
                }
            }
        }

        /// <summary>
        /// Records a moved visual (damage pass): it can scroll when its device transform moved by whole pixels inside
        /// the exact rectangular clip of its nearest clipping ancestor.
        /// </summary>
        internal void AddCandidate(VisualResource visual, VisualResource owner, Rect ownerClip, Matrix previous, Matrix current, Rect changed)
        {
            if (previous.M11 != current.M11 || previous.M12 != current.M12 || previous.M21 != current.M21 || previous.M22 != current.M22)
            {
                return;
            }

            double dx = current.OffsetX - previous.OffsetX, dy = current.OffsetY - previous.OffsetY;
            double rx = Math.Round(dx), ry = Math.Round(dy);

            // A move by a fraction of a pixel changes how everything is antialiased: redrawn.
            if (Math.Abs(dx - rx) > 1e-7 || Math.Abs(dy - ry) > 1e-7 || (rx == 0 && ry == 0) || Math.Abs(rx) > 1e6 || Math.Abs(ry) > 1e6)
            {
                return;
            }

            var candidate = new Candidate(owner, (int)rx, (int)ry, ownerClip);
            _candidates[visual] = candidate;
            changed.Intersect(ownerClip);
            double area = changed.IsEmpty ? 0 : changed.Width * changed.Height;
            _groups[(owner, candidate.X, candidate.Y)] = _groups.GetValueOrDefault((owner, candidate.X, candidate.Y)) + area;
        }

        /// <summary>Gets whether a dirty visual moves with the chosen scroll: its pixels are shifted, not redrawn.</summary>
        internal bool IsScrolled(VisualResource visual) =>
            _candidates.TryGetValue(visual, out Candidate c) && c.Owner == _owner && c.X == _dx && c.Y == _dy;

        // The viewport and move that cover the most moved area.
        private bool ChooseScroll(Rect window)
        {
            double best = 0, bestLayer = -1;
            foreach (KeyValuePair<(VisualResource Owner, int X, int Y), double> group in _groups)
            {
                if (group.Value > best)
                {
                    best = group.Value;
                    (_owner, _dx, _dy) = group.Key;
                }

                // The scroll layer's content moved (its viewport need not be the one chosen).
                if (Layer is not null && group.Key.Owner == Layer.Owner && group.Value > bestLayer)
                {
                    bestLayer = group.Value;
                    _layerMoved = true;
                    (_, _layerDx, _layerDy) = group.Key;
                }
            }

            if (_owner is null)
            {
                return false;
            }

            Rect clip = Rect.Empty;
            foreach (Candidate c in _candidates.Values)
            {
                if (c.Owner == _owner)
                {
                    clip = c.Clip;
                    break;
                }
            }

            clip.Intersect(window);
            if (clip.IsEmpty)
            {
                return false;
            }

            _outer = new Rect(Math.Floor(clip.Left), Math.Floor(clip.Top), 0, 0);
            _outer.Width = Math.Ceiling(clip.Right) - _outer.X;
            _outer.Height = Math.Ceiling(clip.Bottom) - _outer.Y;
            double left = Math.Ceiling(clip.Left), top = Math.Ceiling(clip.Top), right = Math.Floor(clip.Right), bottom = Math.Floor(clip.Bottom);
            if (right - left <= Math.Abs(_dx) || bottom - top <= Math.Abs(_dy))
            {
                // Everything visible moved out: nothing to shift.
                return false;
            }

            _inner = new Rect(left, top, right - left, bottom - top);
            _destination = Rect.Offset(_inner, _dx, _dy);
            _destination.Intersect(_inner);
            return true;
        }

        // What the move uncovers (strips of the viewport no shifted pixel lands in), and the viewport's partly covered
        // edge pixels when its clip is not on whole pixels.
        private void AddExposed()
        {
            Rect destination = Rect.Offset(_inner, _dx, _dy);
            destination.Intersect(_inner);
            if (_dy > 0)
            {
                AddStrip(new Rect(_inner.Left, _inner.Top, _inner.Width, destination.Top - _inner.Top));
            }
            else if (_dy < 0)
            {
                AddStrip(new Rect(_inner.Left, destination.Bottom, _inner.Width, _inner.Bottom - destination.Bottom));
            }

            if (_dx > 0)
            {
                AddStrip(new Rect(_inner.Left, _inner.Top, destination.Left - _inner.Left, _inner.Height));
            }
            else if (_dx < 0)
            {
                AddStrip(new Rect(destination.Right, _inner.Top, _inner.Right - destination.Right, _inner.Height));
            }

            if (_outer != _inner)
            {
                _scrollDamage.Add(new Rect(_outer.Left, _outer.Top, _outer.Width, _inner.Top - _outer.Top));
                _scrollDamage.Add(new Rect(_outer.Left, _inner.Bottom, _outer.Width, _outer.Bottom - _inner.Bottom));
                _scrollDamage.Add(new Rect(_outer.Left, _outer.Top, _inner.Left - _outer.Left, _outer.Height));
                _scrollDamage.Add(new Rect(_inner.Right, _outer.Top, _outer.Right - _inner.Right, _outer.Height));
            }
        }

        /// <summary>
        /// Scroll damage of something that changed: where it was outside the viewport (inside it, every pixel is a
        /// shifted pixel, which comes from elsewhere, or in the strip the move uncovers, which is drawn or copied from
        /// the scroll layer whole: a row whose hover highlight went off as it scrolled up from the strip need not be
        /// drawn again where it was), where the shift moved what it drew, and where it is now.
        /// </summary>
        internal void AddChanged(Rect previous, Rect current)
        {
            AddOutside(previous, _inner);
            if (!current.IsEmpty)
            {
                _scrollDamage.Add(current);
            }

            AddShifted(previous);
        }

        /// <summary>
        /// Scroll damage of something unchanged that does not move with the scrolled content and draws differently
        /// across the viewport (an overlay, a gradient behind it): where it draws among the shifted pixels, and where the
        /// shift moved the pixels it drew.
        /// </summary>
        internal void AddUnchanged(Rect bounds)
        {
            Rect inside = bounds;
            inside.Intersect(_destination);
            if (!inside.IsEmpty)
            {
                _scrollDamage.Add(inside);
            }

            AddShifted(bounds);
            AddOverCopies(bounds);
        }

        /// <summary>
        /// Scroll damage of something that moved with the scrolled content but does not draw exactly the same pixels
        /// moved (a gradient, an image): where the shifted pixels put it.
        /// </summary>
        internal void AddMoved(Rect bounds)
        {
            AddOverCopies(bounds);
            bounds.Intersect(_destination);
            if (!bounds.IsEmpty)
            {
                _scrollDamage.Add(bounds);
            }
        }

        // The parts of a rectangle outside another.
        private void AddOutside(Rect a, Rect b)
        {
            if (a.IsEmpty)
            {
                return;
            }

            if (!a.IntersectsWith(b))
            {
                _scrollDamage.Add(a);
                return;
            }

            if (a.Top < b.Top)
            {
                _scrollDamage.Add(new Rect(a.Left, a.Top, a.Width, b.Top - a.Top));
            }

            if (a.Bottom > b.Bottom)
            {
                _scrollDamage.Add(new Rect(a.Left, b.Bottom, a.Width, a.Bottom - b.Bottom));
            }

            double top = Math.Max(a.Top, b.Top), bottom = Math.Min(a.Bottom, b.Bottom);
            if (a.Left < b.Left)
            {
                _scrollDamage.Add(new Rect(a.Left, top, b.Left - a.Left, bottom - top));
            }

            if (a.Right > b.Right)
            {
                _scrollDamage.Add(new Rect(b.Right, top, a.Right - b.Right, bottom - top));
            }
        }

        /// <summary>Gets the whole device pixels of the scrolled viewport (empty when the frame does not scroll).</summary>
        internal Rect Viewport => _owner is null ? Rect.Empty : _inner;

        /// <summary>Gets the horizontal move of the chosen scroll (device pixels).</summary>
        internal int ScrollDx => _dx;

        private void AddShifted(Rect bounds)
        {
            bounds.Intersect(_inner);
            if (bounds.IsEmpty)
            {
                return;
            }

            bounds.Offset(_dx, _dy);
            bounds.Intersect(_inner);
            if (!bounds.IsEmpty)
            {
                _scrollDamage.Add(bounds);
            }
        }

        /// <summary>The window's scroll layer (<see cref="ScrollLayer"/>), or null.</summary>
        internal ScrollLayer Layer { get; private set; }

        /// <summary>The device rectangles of the frame that are copied from the scroll layer (after the shift, before drawing).</summary>
        internal List<Rectangle> LayerCopies { get; } = new();

        /// <summary>Gets the number of scroll layers created (tests).</summary>
        internal static int LayersCreated { get; private set; }

        private readonly List<VisualResource> _layerDirty = new();
        private readonly List<Rect> _layerRemoved = new();

        /// <summary>Gets whether the layer was created in this frame (what is drawn over its content is not known yet).</summary>
        internal bool LayerFresh { get; private set; }

        /// <summary>Where something is drawn over the layer's content in the viewport in this frame (device).</summary>
        internal List<Rect> LayerOver { get; } = new();
        private bool _layerBehindChanged;
        private bool _layerMoved;
        private int _layerDx;
        private int _layerDy;
        private Rectangle _layerViewportNow;
        private bool _seenScrolled;
        private Rect _window;

        /// <summary>Where the damage pass is relative to the layer's scrolled children: before them (0, behind), among them (1), after them (2, over).</summary>
        private int _layerPhase;

        internal void ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease kind, string reason)
        {
            if (Layer is null)
            {
                return;
            }

            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollLayerRelease(kind);
            if (TraceScroll || global::WpfNt.Platform.Diagnostics.RenderStatistics.TraceRender)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: released ({reason})");
            }

            Layer = null;
        }

        /// <summary>Gets the visual whose children the layer holds (damage pass).</summary>
        internal VisualResource LayerParent => Layer?.Parent;

        /// <summary>Gets the clipping visual of the layer's viewport (damage pass).</summary>
        internal VisualResource LayerOwner => Layer?.Owner;

        /// <summary>The damage pass reached the layer's owner: its viewport now (whole pixels inside its clip).</summary>
        internal void LayerOwnerReached(Rect ownerClip)
        {
            Rect clip = ownerClip;
            clip.Intersect(_window);
            _layerViewportNow = clip.IsEmpty ? Rectangle.Empty : Inner(clip);
        }

        /// <summary>The damage pass enters (1) or leaves (2) the children of the layer's parent.</summary>
        internal void LayerPhase(int phase) => _layerPhase = phase;

        /// <summary>
        /// The damage pass visited a visual. Content of the layer (under a scrolled child of its parent): its device bounds
        /// not clipped by the viewport (<paramref name="unclipped"/>) are recorded, and if it changed, the layer forgets
        /// where it was and where it is. Another visual that changed behind the content inside the viewport makes the
        /// layer forget everything.
        /// </summary>
        internal void LayerVisit(VisualResource visual, bool content, bool dirty, Rect unclipped)
        {
            if (!content && _layerPhase != 0 && visual != Layer.Parent && (visual.Content is not null || visual.Glass is not null || visual.Effect is not null || visual.IsViewport3D) &&
                !visual.LastDeviceBounds.IsEmpty)
            {
                // Drawn over the content (or a child of the parent that does not scroll): not taken from frames.
                Rectangle viewport = Layer.Viewport;
                if (visual.LastDeviceBounds.IntersectsWith(new Rect(viewport.X, viewport.Y, viewport.Width, viewport.Height)))
                {
                    LayerOver.Add(visual.LastDeviceBounds);
                }
            }

            if (content)
            {
                visual.PrevLayerDevice = visual.LayerDevice;
                visual.PrevLayerPass = visual.LayerPass;
                visual.LayerDevice = unclipped;
                visual.LayerPass = Pass;
                if (dirty)
                {
                    _layerDirty.Add(visual);
                }
            }
            else if (dirty && _layerPhase != 2 && !_layerBehindChanged)
            {
                // Behind the content (or a child of the parent that does not scroll): drawn into the layer where it is.
                Rect bounds = visual.PrevDeviceBounds;
                bounds.Union(visual.LastDeviceBounds);
                Rectangle viewport = Layer.Viewport;
                if (bounds.IntersectsWith(new Rect(viewport.X, viewport.Y, viewport.Width, viewport.Height)))
                {
                    _layerBehindChanged = true;
                    if (TraceScroll)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  layer: changed behind {visual.GetHashCode():x8} {bounds} changes {visual.Changes} parent {visual == Layer.Parent} owner {visual == Layer.Owner} content {visual.Content?.GetType().Name} children {visual.Children.Count} moved {Moved.Contains(visual)} other {_reachedOther.Contains(visual)}");
                    }
                }
            }
        }

        /// <summary>Gets whether a visual's only change is the move of the layer's content.</summary>
        private bool IsLayerScrolled(VisualResource visual) =>
            _layerMoved && _candidates.TryGetValue(visual, out Candidate c) && c.Owner == Layer.Owner && c.X == _layerDx && c.Y == _layerDy;

        // After the damage pass: the layer follows the content's move and forgets what changed.
        private void UpdateLayer()
        {
            ScrollLayer layer = Layer;
            if (layer is null)
            {
                return;
            }

            bool expired = layer.Expired(System.Diagnostics.Stopwatch.GetTimestamp());
            if (layer.Owner.LastDamagePass != Pass || layer.Parent.LastDamagePass != Pass || _layerViewportNow != layer.Viewport || expired)
            {
                // Gone, hidden, resized or moved, or not scrolled for a while.
                if (TraceScroll)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: owner reached {layer.Owner.LastDamagePass == Pass}, parent reached {layer.Parent.LastDamagePass == Pass}, viewport {_layerViewportNow}");
                }

                ReleaseLayer(expired ? global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.Expired : global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.ViewportChanged, expired ? "expired" : $"viewport gone or changed (owner reached {layer.Owner.LastDamagePass == Pass}, parent reached {layer.Parent.LastDamagePass == Pass}, viewport {_layerViewportNow} was {layer.Viewport})");
                return;
            }

            if (_layerMoved && layer.ShouldWiden)
            {
                // A finger on a layer made for the wheel: a layer with a finger's margin is made for this scroll.
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.Widened, "a finger pans a layer made for the wheel");
                return;
            }

            if (_layerMoved && _layerDx != 0)
            {
                // Moved sideways: what the layer holds was painted at other horizontal places (see CreateLayer).
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.ViewportChanged, "its content moved sideways");
                return;
            }

            int oldX = layer.OffsetX, oldY = layer.OffsetY;
            if (_layerMoved)
            {
                layer.Move(_layerDx, _layerDy);

                // A child of the parent that stayed while the others scrolled does not scroll (an adorner layer): it is
                // drawn where it is, and the layer painted it moved.
                foreach (VisualResource child in layer.Parent.Children)
                {
                    if (!layer.Static.Contains(child) && child.LastDamagePass == Pass && !IsLayerScrolled(child) && !Dirty.Contains(child) &&
                        !child.LastDeviceBounds.IsEmpty)
                    {
                        layer.Static.Add(child);
                        _layerBehindChanged = true;
                    }
                }
            }

            // The layer follows the viewport (keeping what it holds of its new extent).
            layer.Follow();
            if (_layerBehindChanged)
            {
                layer.InvalidateAll();
                global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollLayerInvalidation();
                if (global::WpfNt.Platform.Diagnostics.RenderStatistics.TraceRender)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine("WPF NT scroll layer: everything unpainted (something behind the content changed in the viewport)");
                }
            }
            else
            {
                foreach (VisualResource visual in _layerDirty)
                {
                    if (IsLayerScrolled(visual))
                    {
                        continue;
                    }

                    if (TraceScroll)
                    {
                        global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  layer: changed {visual.GetHashCode():x8} {visual.Changes} was {visual.PrevLayerDevice} is {visual.LayerDevice} candidate {(_candidates.TryGetValue(visual, out Candidate cc) ? $"{cc.X},{cc.Y}" : "-")} moved {Moved.Contains(visual)} other {_reachedOther.Contains(visual)} content {_contentChanges.ContainsKey(visual)} child {visual.DamageParent == Layer.Parent}");
                    }

                    if (visual.PrevLayerPass == PreviousPass)
                    {
                        layer.InvalidateDevice(visual.PrevLayerDevice, oldX, oldY);
                    }

                    layer.InvalidateDevice(visual.LayerDevice, layer.OffsetX, layer.OffsetY);
                }

                foreach (Rect removed in _layerRemoved)
                {
                    layer.InvalidateDevice(removed, oldX, oldY);
                }
            }

            if (TraceScroll && (_layerMoved || _layerBehindChanged || _layerDirty.Count > 0))
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: moved {(_layerMoved ? $"({_layerDx}, {_layerDy})" : "no")}, offset ({layer.OffsetX}, {layer.OffsetY}), {_layerDirty.Count} changed, behind changed {_layerBehindChanged}, complete {layer.IsComplete}");
            }
        }

        // A frame that scrolled a viewport without a layer gives it one.
        private void CreateLayer(bool scrolls)
        {
            if (!scrolls || !ScrollLayer.Enabled || Layer?.Owner == _owner)
            {
                return;
            }

            // The visual whose children scrolled: the parent of the scrolled visuals that are not inside another one.
            VisualResource parent = null;
            foreach (KeyValuePair<VisualResource, Candidate> pair in _candidates)
            {
                Candidate c = pair.Value;
                if (c.Owner != _owner || c.X != _dx || c.Y != _dy || pair.Key.DamageParent is not { } p)
                {
                    continue;
                }

                if (_candidates.TryGetValue(p, out Candidate pc) && pc.Owner == _owner && pc.X == _dx && pc.Y == _dy)
                {
                    continue;
                }

                if (parent is not null && parent != p)
                {
                    return;
                }

                parent = p;
            }

            if (parent is null)
            {
                return;
            }

            if (NoLayer)
            {
                return;
            }

            ScrollLayer layer = ScrollLayer.Create(_owner, parent, Inner(_inner), _dx, _dy);
            if (layer is null)
            {
                return;
            }

            foreach (VisualResource child in parent.Children)
            {
                if (child.LastDamagePass == Pass && !IsScrolled(child) && !Dirty.Contains(child) && !child.LastDeviceBounds.IsEmpty)
                {
                    layer.Static.Add(child);
                }
            }

            foreach (Pane pane in _glass)
            {
                for (VisualResource child = pane.Visual; child?.DamageParent is { } above; child = above)
                {
                    if (above == parent && !layer.Static.Contains(child))
                    {
                        // Glass among the scrolled content (AddGlass).
                        return;
                    }
                }
            }

            Layer = layer;
            LayerFresh = true;
            LayersCreated++;
            if (TraceScroll)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: created for viewport {layer.Viewport}, extent {layer.Extent}, {layer.Bytes / 1024} KB{(layer.ForWheel ? " (wheel)" : "")}, {layer.Static.Count} static children");
            }
        }

        private static Rectangle Inner(Rect clip) =>
            Rectangle.FromLTRB((int)Math.Ceiling(clip.Left), (int)Math.Ceiling(clip.Top), (int)Math.Floor(clip.Right), (int)Math.Floor(clip.Bottom));

        // A strip the scroll uncovered: copied from the layer where it holds it, drawn elsewhere.
        private void AddStrip(Rect strip)
        {
            if (Layer is { } layer && _owner == layer.Owner && _layerMoved && _layerDx == _dx && _layerDy == _dy && layer.Viewport == Inner(_inner))
            {
                layer.Split(Rectangle.FromLTRB((int)strip.Left, (int)strip.Top, (int)strip.Right, (int)strip.Bottom), LayerCopies, _scrollDamage);
                return;
            }

            _scrollDamage.Add(strip);
        }

        /// <summary>
        /// Scroll damage of something drawn over the scrolled content (scroll damage pass, after the first scrolled visual)
        /// or that the layer does not hold exactly: where it is in the strips copied from the layer.
        /// </summary>
        internal void AddOverCopies(Rect bounds)
        {
            if (bounds.IsEmpty)
            {
                return;
            }

            foreach (Rectangle copy in LayerCopies)
            {
                Rect inside = bounds;
                inside.Intersect(new Rect(copy.X, copy.Y, copy.Width, copy.Height));
                if (!inside.IsEmpty && inside.Width > 0 && inside.Height > 0)
                {
                    _scrollDamage.Add(inside);
                }
            }
        }

        /// <summary>Gets or sets whether the scroll damage pass has reached a scrolled visual (what follows is drawn over the content).</summary>
        internal bool SeenScrolled
        {
            get => _seenScrolled;
            set => _seenScrolled = value;
        }

        private long CopiedArea()
        {
            long area = 0;
            foreach (Rectangle r in LayerCopies)
            {
                area += (long)r.Width * r.Height;
            }

            return area;
        }

        private static void ToRectangles(List<Rect> damage, Rect window, List<Rectangle> rectangles)
        {
            rectangles.Clear();
            foreach (Rect rect in damage)
            {
                if (rect.IsEmpty)
                {
                    continue;
                }

                Rect r = rect;
                r.Intersect(window);
                if (r.IsEmpty || r.Width <= 0 || r.Height <= 0)
                {
                    continue;
                }

                rectangles.Add(Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom)));
            }

            if (rectangles.Count >= MinCoverageRectangles && CoverMoreThanHalf(rectangles, (int)window.Width, (int)window.Height))
            {
                // The frame is drawn whole whatever they merge to: merging adds area and never removes any.
                rectangles.Clear();
                rectangles.Add(new Rectangle(0, 0, (int)window.Width, (int)window.Height));
                return;
            }

            Merge(rectangles);
        }

        /// <summary>
        /// Gets whether rectangles inside a window cover more than half of its pixels, each pixel counted once: a bit per
        /// pixel, up to the rectangle that passes the half. The time grows with the pixels they cover, not with their pairs.
        /// </summary>
        internal static bool CoverMoreThanHalf(List<Rectangle> rectangles, int width, int height)
        {
            long half = (long)width * height / 2;
            if (Area(rectangles) <= half)
            {
                return false;
            }

            int stride = (width + 63) >> 6;
            int length = stride * height;
            ulong[] pixels = System.Buffers.ArrayPool<ulong>.Shared.Rent(length);
            Array.Clear(pixels, 0, length);
            long covered = 0;
            foreach (Rectangle r in rectangles)
            {
                if (r.Width <= 0 || r.Height <= 0)
                {
                    continue;
                }

                int first = r.Left >> 6, last = (r.Right - 1) >> 6;
                ulong left = ulong.MaxValue << (r.Left & 63), right = ulong.MaxValue >> (63 - ((r.Right - 1) & 63));
                for (int y = r.Top; y < r.Bottom; y++)
                {
                    Span<ulong> row = pixels.AsSpan(y * stride, stride);
                    for (int i = first; i <= last; i++)
                    {
                        ulong mask = (i == first ? left : ulong.MaxValue) & (i == last ? right : ulong.MaxValue);
                        covered += System.Numerics.BitOperations.PopCount(mask & ~row[i]);
                        row[i] |= mask;
                    }
                }

                if (covered > half)
                {
                    break;
                }
            }

            System.Buffers.ArrayPool<ulong>.Shared.Return(pixels);
            return covered > half;
        }

        /// <summary>
        /// Merges the pairs of rectangles whose union covers no more than they do (contained, adjacent or overlapping
        /// much), then the pairs whose union adds the least area until a few remain. Rectangles that overlap a little
        /// stay apart (a thin strip along a scroll bar does not turn a viewport and the bar into their bounding box); the
        /// overlap is drawn twice, which gives the same pixels.
        /// </summary>
        internal static void Merge(List<Rectangle> rectangles)
        {
            for (int i = rectangles.Count - 1; i >= 0; i--)
            {
                if (rectangles[i].Width <= 0 || rectangles[i].Height <= 0)
                {
                    rectangles.RemoveAt(i);
                }
            }

            int count = rectangles.Count, left = count;
            if (count < 2)
            {
                return;
            }

            // For every rectangle, the later one that is cheapest to merge it with: a merge changes few of them, so only
            // those are searched again. Merged rectangles keep their places (partner -1: gone) until the end.
            int[] partners = System.Buffers.ArrayPool<int>.Shared.Rent(count);
            long[] costs = System.Buffers.ArrayPool<long>.Shared.Rent(count);
            Span<Rectangle> all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rectangles);
            for (int i = 0; i < count; i++)
            {
                partners[i] = 0;
            }

            for (int i = 0; i < count; i++)
            {
                FindPartner(all, partners, costs, i);
            }

            while (left > 1)
            {
                int bi = -1;
                long best = long.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    if (partners[i] >= 0 && costs[i] < best)
                    {
                        best = costs[i];
                        bi = i;
                    }
                }

                if (best > 0 && left <= MaxRectangles)
                {
                    break;
                }

                int bj = partners[bi];
                all[bi] = Rectangle.Union(all[bi], all[bj]);
                partners[bj] = -1;
                left--;
                for (int i = 0; i < bj; i++)
                {
                    int partner = partners[i];
                    if (partner < 0)
                    {
                        continue;
                    }

                    if (i == bi || partner == bi || partner == bj)
                    {
                        FindPartner(all, partners, costs, i);
                    }
                    else if (i < bi)
                    {
                        long cost = MergeCost(all[i], all[bi]);
                        if (cost < costs[i] || (cost == costs[i] && bi < partner))
                        {
                            costs[i] = cost;
                            partners[i] = bi;
                        }
                    }
                }
            }

            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                if (partners[i] >= 0)
                {
                    all[kept++] = all[i];
                }
            }

            rectangles.RemoveRange(kept, count - kept);
            System.Buffers.ArrayPool<int>.Shared.Return(partners);
            System.Buffers.ArrayPool<long>.Shared.Return(costs);
        }

        // The later rectangle that is cheapest to merge a rectangle with (the first of equal ones); none: the highest cost.
        private static void FindPartner(ReadOnlySpan<Rectangle> all, int[] partners, long[] costs, int i)
        {
            Rectangle a = all[i];
            long best = long.MaxValue;
            int partner = 0;
            for (int j = i + 1; j < all.Length; j++)
            {
                if (partners[j] >= 0)
                {
                    long cost = MergeCost(a, all[j]);
                    if (cost < best)
                    {
                        best = cost;
                        partner = j;
                    }
                }
            }

            costs[i] = best;
            partners[i] = partner;
        }

        // What the union of two rectangles covers that they do not.
        private static long MergeCost(Rectangle a, Rectangle b)
        {
            Rectangle u = Rectangle.Union(a, b);
            Rectangle overlap = Rectangle.Intersect(a, b);
            return ((long)u.Width * u.Height) - ((long)a.Width * a.Height) - ((long)b.Width * b.Height) + ((long)overlap.Width * overlap.Height);
        }

        /// <summary>Gets the total area of rectangles (overlaps counted twice, as they are drawn).</summary>
        internal static long Area(List<Rectangle> rectangles)
        {
            long area = 0;
            foreach (Rectangle r in rectangles)
            {
                area += (long)r.Width * r.Height;
            }

            return area;
        }

        /// <summary>A rectangle as a polygon (a clip).</summary>
        internal static Engine.Polygon Polygon(Rectangle r)
        {
            var polygon = new Engine.Polygon(Engine.FillRule.NonZero);
            polygon.Contours.Add(new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) });
            return polygon;
        }
    }
}
