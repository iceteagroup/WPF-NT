// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>A node of the composition tree (milcore's <c>CMilVisual</c>).</summary>
    internal sealed class VisualResource : ServerResource
    {
        internal VisualResource(Channel channel)
            : base(channel)
        {
        }

        internal double OffsetX { get; private set; }

        /// <summary>Conservative bounds of the visual's content and descendants in its own space (culling), cached per render pass.</summary>
        internal Rect CullBounds { get; set; }
        internal long CullStamp { get; set; }

        /// <summary>Gets or sets where the visual and its descendants were drawn in the last window frame (device pixels, clipped by its ancestors): dirty regions.</summary>
        internal Rect LastDeviceBounds { get; set; } = Rect.Empty;

        /// <summary>What the commands since the last render changed (<see cref="ChangeKinds"/>); cleared after each render.</summary>
        internal ChangeKinds Changes { get; set; }

        /// <summary>
        /// The children as they were at the last render, when they changed since (dirty regions compare them with
        /// <see cref="Children"/>: WPF sends all children again when any changed).
        /// </summary>
        internal List<VisualResource> PreviousChildren { get; private set; }

        /// <summary>The content of the last render when it was replaced since (<see cref="HasPreviousContent"/>).</summary>
        internal ServerResource PreviousContent { get; private set; }

        internal bool HasPreviousContent { get; private set; }

        /// <summary>Whether <see cref="PreviousChildren"/> holds the children of the last render.</summary>
        internal bool HasPreviousChildren { get; private set; }

        /// <summary>Where the children removed since the last render were drawn (device pixels of the last frame): computed by <see cref="DirtyRegions"/>.</summary>
        internal List<Rect> RemovedBounds { get; set; }

        /// <summary>Clears what <see cref="Changes"/>, <see cref="PreviousChildren"/> and <see cref="RemovedBounds"/> recorded.</summary>
        internal void ClearChanges()
        {
            Changes = ChangeKinds.None;
            HasPreviousContent = false;
            PreviousContent = null;
            HasPreviousChildren = false;
            PreviousChildren?.Clear();
            RemovedBounds?.Clear();
        }

        // Dirty regions: the children of the last render, before the first change of them.
        private void SnapshotChildren()
        {
            if (!HasPreviousChildren)
            {
                HasPreviousChildren = true;
                (PreviousChildren ??= new()).Clear();
                PreviousChildren.AddRange(Children);
            }
        }

        /// <summary>The transform to device pixels in the last window frame's damage pass, and that pass (scrolling).</summary>
        internal Matrix LastDeviceTransform { get; set; }
        internal long LastDamagePass { get; set; }

        /// <summary>
        /// <see cref="LastDeviceBounds"/>, <see cref="LastDeviceTransform"/> and <see cref="LastDamagePass"/> as they were
        /// before the current damage pass replaced them (where the visual was in the frame before).
        /// </summary>
        internal Rect PrevDeviceBounds { get; set; } = Rect.Empty;
        internal Matrix PrevDeviceTransform { get; set; }
        internal long PrevDamagePass { get; set; }

        /// <summary>The device clip of the visual's content and children (the bounds of its and its ancestors' clips) in the current damage pass.</summary>
        internal Rect DeviceClip { get; set; }

        /// <summary>The visual's parent in the last damage pass (scroll layers find the visual whose children scroll).</summary>
        internal VisualResource DamageParent { get; set; }

        /// <summary>
        /// For the content of a scroll layer (<see cref="ScrollLayer"/>): the device bounds of the subtree not clipped by
        /// the viewport, in the last damage pass (<see cref="LayerPass"/>), and as they were in the pass before.
        /// </summary>
        internal Rect LayerDevice { get; set; } = Rect.Empty;
        internal long LayerPass { get; set; }
        internal Rect PrevLayerDevice { get; set; } = Rect.Empty;
        internal long PrevLayerPass { get; set; }

        /// <summary>Cached conservative bounds of a drawing content (culling) and the content epoch they were computed for.</summary>
        internal Rect CullDrawingBounds { get; set; }
        internal long CullDrawingEpoch { get; set; } = -1;

        internal double OffsetY { get; private set; }

        internal TransformResource Transform { get; private set; }

        internal double Alpha { get; private set; } = 1.0;

        internal GeometryResource Clip { get; private set; }

        internal ServerResource Content { get; private set; }

        internal List<VisualResource> Children { get; } = new();

        /// <summary>Gets the effect (<c>UIElement.Effect</c>), or null.</summary>
        internal EffectResource Effect { get; private set; }

        /// <summary>Gets the bitmap cache the visual is drawn through (<c>UIElement.CacheMode</c>, <see cref="BitmapCacheStore"/>), or null.</summary>
        internal BitmapCacheResource CacheMode { get; private set; }

        /// <summary>The damage pass in which the visual's bitmap cache was found out of date (something inside it changed).</summary>
        internal long CacheInvalidPass { get; set; }

        /// <summary>Gets the opacity mask (<c>UIElement.OpacityMask</c>), or null.</summary>
        internal BrushResource AlphaMask { get; private set; }

        /// <summary>Gets the glass behind the content (<c>Glass.Material</c>), or null.</summary>
        internal GlassState Glass { get; private set; }

        /// <summary>The glass as the last window frame drew it, while what is behind it does not change (<see cref="DirtyRegions"/>).</summary>
        internal GlassPicture GlassPicture { get; set; }

        /// <summary>Gets the bitmap scaling mode set on this visual (<c>RenderOptions.BitmapScalingMode</c>), or null to inherit.</summary>
        internal BitmapScalingMode? BitmapScalingMode { get; private set; }

        /// <summary>Gets the text rendering mode set on this visual (<c>TextOptions.TextRenderingMode</c>), or null to inherit.</summary>
        internal TextRenderingMode? TextRenderingMode { get; private set; }

        /// <summary>Gets the snapping guidelines (<c>SnapsToDevicePixels</c>, <c>VisualX/YSnappingGuidelines</c>): x then y, sorted.</summary>
        internal float[] GuidelinesX { get; private set; } = System.Array.Empty<float>();

        /// <inheritdoc cref="GuidelinesX"/>
        internal float[] GuidelinesY { get; private set; } = System.Array.Empty<float>();

        /// <summary>The last snapping frame made, with what it was made for (one object: band threads read it whole).</summary>
        private sealed record SnapCache(SnappingFrame Frame, Matrix Transform, float[] X, float[] Y);

        private SnapCache _snap;

        /// <summary>Gets the snapping frame of the visual's guidelines under a transform (cached: frames are drawn again and again where they were).</summary>
        internal SnappingFrame GetSnappingFrame(Matrix transform)
        {
            if (GuidelinesX.Length == 0 && GuidelinesY.Length == 0)
            {
                return null;
            }

            SnapCache cache = System.Threading.Volatile.Read(ref _snap);
            if (cache is null || cache.X != GuidelinesX || cache.Y != GuidelinesY || cache.Transform != transform)
            {
                cache = new SnapCache(SnappingFrame.Create(GuidelinesX, GuidelinesY, dynamic: false, transform), transform, GuidelinesX, GuidelinesY);
                System.Threading.Volatile.Write(ref _snap, cache);
            }

            return cache.Frame;
        }

        /// <summary>Gets the camera of a Viewport3DVisual, or null.</summary>
        internal CameraResource Camera { get; private set; }

        /// <summary>Gets the viewport rectangle of a Viewport3DVisual.</summary>
        internal Rect Viewport { get; private set; } = Rect.Empty;

        /// <summary>Gets the 3D root of a Viewport3DVisual, or null.</summary>
        internal Visual3DResource Child3D { get; private set; }

        /// <summary>Gets whether this is a Viewport3DVisual (3D content drawn by the software rasterizer).</summary>
        internal bool IsViewport3D { get; private set; }

        /// <summary>Gets the transform from this visual's space to its parent's: transform, then offset.</summary>
        internal Matrix LocalTransform
        {
            get
            {
                Matrix m = Transform?.Value ?? Matrix.Identity;
                m.Translate(OffsetX, OffsetY);
                return m;
            }
        }

        /// <summary>Releases the content the visual held (<see cref="Content"/>, still readable).</summary>
        protected override void OnDeleted()
        {
            Content?.ReleaseReference();
            GlassPicture = null;
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command is MILCMD.MilCmdVisualInsertChildAt or MILCMD.MilCmdVisualRemoveChild or MILCMD.MilCmdVisualRemoveAllChildren)
            {
                SnapshotChildren();
            }

            ChangeKinds before = Changes;
            Changes |= command switch
            {
                MILCMD.MilCmdVisualSetOffset or MILCMD.MilCmdVisualSetTransform => ChangeKinds.Move,
                MILCMD.MilCmdVisualInsertChildAt or MILCMD.MilCmdVisualRemoveChild or MILCMD.MilCmdVisualRemoveAllChildren => ChangeKinds.Children,
                MILCMD.MilCmdVisualSetContent => ChangeKinds.Content,
                MILCMD.MilCmdVisualSetAlpha => ChangeKinds.Alpha,
                _ => ChangeKinds.Other,
            };

            switch (command)
            {
                case MILCMD.MilCmdVisualSetOffset:
                {
                    var cmd = (DUCE.MILCMD_VISUAL_SETOFFSET*)data;
                    OffsetX = cmd->offsetX;
                    OffsetY = cmd->offsetY;
                    break;
                }

                case MILCMD.MilCmdVisualSetTransform:
                    Transform = Resolve<TransformResource>(((DUCE.MILCMD_VISUAL_SETTRANSFORM*)data)->hTransform);
                    break;

                case MILCMD.MilCmdVisualSetClip:
                    Clip = Resolve<GeometryResource>(((DUCE.MILCMD_VISUAL_SETCLIP*)data)->hClip);
                    break;

                case MILCMD.MilCmdVisualSetAlpha:
                    Alpha = ((DUCE.MILCMD_VISUAL_SETALPHA*)data)->alpha;
                    break;

                case MILCMD.MilCmdVisualSetContent:
                    if (!HasPreviousContent)
                    {
                        // The content of the last render, for dirty regions (RenderDataDiff).
                        HasPreviousContent = true;
                        PreviousContent = Content;
                    }

                {
                    // The visual holds its content (milcore's visual does): the UI thread deletes the old content's
                    // handle when it closes the new content in a layout pass (UIElement.RenderClose), and sends the
                    // new content with the next render; a commit in between must not leave the visual drawing render
                    // data whose resources are gone (RenderDataResource's bindings).
                    ServerResource content = Resolve<ServerResource>(((DUCE.MILCMD_VISUAL_SETCONTENT*)data)->hContent);
                    content?.AddReference();
                    ServerResource replaced = Content;
                    Content = content;
                    replaced?.ReleaseReference();
                    break;
                }

                case MILCMD.MilCmdVisualInsertChildAt:
                {
                    var cmd = (DUCE.MILCMD_VISUAL_INSERTCHILDAT*)data;
                    VisualResource child = Resolve<VisualResource>(cmd->hChild);
                    if (child is not null)
                    {
                        Children.Insert((int)System.Math.Min(cmd->index, (uint)Children.Count), child);
                    }

                    break;
                }

                case MILCMD.MilCmdVisualRemoveChild:
                {
                    VisualResource child = Resolve<VisualResource>(((DUCE.MILCMD_VISUAL_REMOVECHILD*)data)->hChild);
                    Children.Remove(child);
                    break;
                }

                case MILCMD.MilCmdVisualRemoveAllChildren:
                    Children.Clear();
                    break;

                case MILCMD.MilCmdVisualSetRenderOptions:
                {
                    MilRenderOptions options = ((DUCE.MILCMD_VISUAL_SETRENDEROPTIONS*)data)->renderOptions;
                    BitmapScalingMode = (options.Flags & MilRenderOptionFlags.BitmapScalingMode) != 0 ? options.BitmapScalingMode : null;
                    TextRenderingMode = (options.Flags & MilRenderOptionFlags.TextRenderingMode) != 0 ? options.TextRenderingMode : null;
                    break;
                }

                case MILCMD.MilCmdVisualSetEffect:
                    Effect = Resolve<ServerResource>(((DUCE.MILCMD_VISUAL_SETEFFECT*)data)->hEffect) as EffectResource;
                    break;

                case MILCMD.MilCmdVisualSetAlphaMask:
                    AlphaMask = Resolve<BrushResource>(((DUCE.MILCMD_VISUAL_SETALPHAMASK*)data)->hAlphaMask);
                    break;

                case MILCMD.MilCmdVisualSetGuidelineCollection:
                {
                    var cmd = (DUCE.MILCMD_VISUAL_SETGUIDELINECOLLECTION*)data;
                    int countX = cmd->countX, countY = cmd->countY;
                    float[] x = System.Array.Empty<float>(), y = System.Array.Empty<float>();
                    if (countX + countY > 0 && size >= sizeof(DUCE.MILCMD_VISUAL_SETGUIDELINECOLLECTION) + ((countX + countY) * sizeof(float)))
                    {
                        var values = (float*)(data + sizeof(DUCE.MILCMD_VISUAL_SETGUIDELINECOLLECTION));
                        x = new System.ReadOnlySpan<float>(values, countX).ToArray();
                        y = new System.ReadOnlySpan<float>(values + countX, countY).ToArray();
                        if (!IsSorted(x) || !IsSorted(y))
                        {
                            // milcore rejects unsorted or NaN data (WGXERR_MALFORMED_GUIDELINE_DATA).
                            x = y = System.Array.Empty<float>();
                        }
                    }

                    if (x.AsSpan().SequenceEqual(GuidelinesX) && y.AsSpan().SequenceEqual(GuidelinesY))
                    {
                        // The same guidelines again (elements that snap set them every time they render): no change.
                        Changes = before;
                    }

                    GuidelinesX = x;
                    GuidelinesY = y;
                    break;
                }

                case MILCMD.MilCmdViewport3DVisualSetCamera:
                {
                    IsViewport3D = true;
                    DUCE.ResourceHandle h = ((DUCE.MILCMD_VIEWPORT3DVISUAL_SETCAMERA*)data)->hCamera;
                    Camera = h.IsNull ? null : Resolve<CameraResource>(h);
                    break;
                }

                case MILCMD.MilCmdViewport3DVisualSetViewport:
                    IsViewport3D = true;
                    Viewport = ((DUCE.MILCMD_VIEWPORT3DVISUAL_SETVIEWPORT*)data)->Viewport;
                    break;

                case MILCMD.MilCmdViewport3DVisualSet3DChild:
                {
                    IsViewport3D = true;
                    DUCE.ResourceHandle h = ((DUCE.MILCMD_VIEWPORT3DVISUAL_SET3DCHILD*)data)->hChild;
                    Child3D = h.IsNull ? null : Resolve<Visual3DResource>(h);
                    break;
                }

                case MILCMD.MilCmdVisualSetCacheMode:
                {
                    // A bitmap cache (BitmapCacheStore); other cache modes do not exist.
                    DUCE.ResourceHandle h = ((DUCE.MILCMD_VISUAL_SETCACHEMODE*)data)->hCacheMode;
                    CacheMode = h.IsNull ? null : Resolve<ServerResource>(h) as BitmapCacheResource;
                    break;
                }

                case GlassState.Command:
                    Glass = GlassState.Receive(data);
                    GlassPicture = null;
                    break;

                // Not rendered yet: scrollable clip.
                default:
                    break;
            }
        }

        private static bool IsSorted(float[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (float.IsNaN(values[i]) || (i > 0 && !(values[i - 1] <= values[i])))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>What changed about a visual since the last render (dirty regions).</summary>
    [System.Flags]
    internal enum ChangeKinds : byte
    {
        None = 0,

        /// <summary>Its offset or transform: it moved (scrolling shifts pixels of moved visuals).</summary>
        Move = 1,

        /// <summary>Children were inserted or removed: they are redrawn, not the parent's own content.</summary>
        Children = 2,

        /// <summary>Anything else (clip, opacity, effect...): the visual's subtree is redrawn.</summary>
        Other = 4,

        /// <summary>Its content (render data) was replaced: what differs from the last is redrawn (RenderDataDiff).</summary>
        Content = 8,

        /// <summary>Its opacity: its subtree is redrawn, its bitmap cache (if any) stays valid.</summary>
        Alpha = 16,
    }
}
