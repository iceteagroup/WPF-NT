// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Threading;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A resource on the partition side of a channel (milcore's "slave" resource): updated by the
    /// <c>MILCMD_*</c> commands PresentationCore sends for it, and read by the renderer.
    /// </summary>
    internal abstract class ServerResource
    {
        private int _references = 1;

        /// <summary>
        /// Incremented whenever a resource that render data can refer to changes (brushes, pens, geometries,
        /// transforms, animated values, drawings...): cached content bounds (<see cref="RenderWalker"/>'s culling) older
        /// than it are recomputed. Visuals, render data and glyph runs do not count: visuals' bounds are combined every
        /// frame, render data has its own version and glyph runs never change after they are created.
        /// </summary>
        internal static long s_contentEpoch;

        internal static long ContentEpoch => Interlocked.Read(ref s_contentEpoch);

        protected ServerResource(Channel channel)
        {
            Channel = channel;
        }

        /// <summary>Gets the channel the resource was created on (its handles resolve there).</summary>
        internal Channel Channel { get; }

        /// <summary>Applies a command addressed to this resource.</summary>
        internal abstract unsafe void Process(Partition partition, MILCMD command, byte* data, int size);

        internal void AddReference() => Interlocked.Increment(ref _references);

        internal void ReleaseReference()
        {
            if (Interlocked.Decrement(ref _references) == 0)
            {
                OnDeleted();
            }
        }

        /// <summary>Called when the last handle naming the resource is deleted.</summary>
        protected virtual void OnDeleted()
        {
        }

        /// <summary>The channel whose command is being processed (partition thread), or null.</summary>
        [System.ThreadStatic]
        private static Channel s_commandChannel;

        /// <summary>
        /// Resolves a handle: on the channel of the command being processed (a resource duplicated onto several
        /// channels receives handles of each), otherwise on the channel that created the resource.
        /// </summary>
        protected T Resolve<T>(DUCE.ResourceHandle handle) where T : ServerResource
        {
            T resource;
            using (Channel.Reading(null))
            {
                // The resource's own handle, not one of the render data being read (Channel.Reading).
                resource = (s_commandChannel ?? Channel).GetResource<T>(handle);
            }

            resource?.AddDependent(this);
            return resource;
        }

        private HashSet<ServerResource> _dependents;
        private System.Collections.Concurrent.ConcurrentDictionary<VisualResource, byte> _users;
        private int _dependentsLimit = 64;
        private int _usersLimit = 64;

        /// <summary>Gets whether the last handle naming the resource was deleted.</summary>
        internal bool IsDeleted => Volatile.Read(ref _references) <= 0;

        /// <summary>
        /// Adds to <paramref name="relations"/> the resources that refer to this one (they resolved it while processing
        /// a command): a change of this resource changes them too (dirty regions, <see cref="DirtyRegions"/>). Entries
        /// are removed when they are deleted; a stale one only makes an area redraw that did not need to.
        /// </summary>
        internal void GetDependents(List<ServerResource> relations)
        {
            if (_dependents is { } dependents)
            {
                lock (dependents)
                {
                    relations.AddRange(dependents);
                }
            }
        }

        /// <summary>
        /// Adds to <paramref name="relations"/> the visuals whose drawing looked this resource up (render data handles,
        /// lazily resolved resources): a change of this resource redraws them (dirty regions). Recorded while windows
        /// render.
        /// </summary>
        internal void GetUsers(List<VisualResource> relations)
        {
            if (Volatile.Read(ref _users) is { } users)
            {
                relations.AddRange(users.Keys);
            }
        }

        internal void AddDependent(ServerResource dependent)
        {
            if (dependent != this)
            {
                Add(ref _dependents, ref _dependentsLimit, dependent);
            }
        }

        internal void AddUser(VisualResource visual)
        {
            // Most resources are looked up by one visual, frame after frame (each control makes its brushes, pens and
            // glyph runs anew): the last user recorded is not added again (a lock and a set lookup per handle drawn).
            if (ReferenceEquals(Volatile.Read(ref _lastUser), visual))
            {
                return;
            }

            // A resource many visuals draw with (a theme's brush) is looked up by each again every frame: the users are
            // a concurrent set, whose lookup takes no lock (bands of a frame are drawn on several threads).
            System.Collections.Concurrent.ConcurrentDictionary<VisualResource, byte> users = Volatile.Read(ref _users);
            if (users is null)
            {
                Interlocked.CompareExchange(ref _users, new System.Collections.Concurrent.ConcurrentDictionary<VisualResource, byte>(), null);
                users = _users;
            }

            if (!users.ContainsKey(visual) && users.TryAdd(visual, 0) && users.Count > Volatile.Read(ref _usersLimit))
            {
                // Deleted entries are dropped as the set grows.
                lock (users)
                {
                    foreach (VisualResource user in users.Keys)
                    {
                        if (user.IsDeleted)
                        {
                            users.TryRemove(user, out _);
                        }
                    }

                    Volatile.Write(ref _usersLimit, System.Math.Max(64, users.Count * 2));
                }
            }

            Volatile.Write(ref _lastUser, visual);
        }

        /// <summary>The last visual recorded as a user (<see cref="AddUser"/>), which is in <see cref="_users"/>.</summary>
        private VisualResource _lastUser;

        // Thread-safe (a resource can be resolved on several partitions); deleted entries are dropped as the set grows.
        private static void Add<T>(ref HashSet<T> set, ref int limit, T item) where T : ServerResource
        {
            HashSet<T> target = Volatile.Read(ref set);
            if (target is null)
            {
                Interlocked.CompareExchange(ref set, new HashSet<T>(), null);
                target = set;
            }

            lock (target)
            {
                if (target.Add(item) && target.Count > limit)
                {
                    target.RemoveWhere(static r => r.IsDeleted);
                    limit = System.Math.Max(64, target.Count * 2);
                }
            }
        }

        /// <summary>
        /// Gets whether the resource keeps its command (<see cref="LastCommand"/>): resources compared by value when render
        /// data is compared with the last frame's (<see cref="RenderDataDiff"/>; brushes, pens, glyph runs, transforms and
        /// simple geometries are created anew whenever a control renders again).
        /// </summary>
        private protected virtual bool KeepsCommand => false;

        /// <summary>The command that made the resource, when it got exactly one and keeps it (<see cref="KeepsCommand"/>).</summary>
        internal byte[] LastCommand { get; private set; }

        private int Commands { get; set; }

        /// <summary>Compares with a resource of the same type by value when its command does not tell (null: compare the commands).</summary>
        private protected virtual bool? DrawsSameAs(ServerResource other) => null;

        /// <summary>Gets whether two resources draw the same: the same resource, or of the same type made by equal commands that name no handle rebound since the last render.</summary>
        internal static unsafe bool SameValue(ServerResource a, ServerResource b, Channel channel)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a is null || b is null || a.GetType() != b.GetType())
            {
                return false;
            }

            if (a.DrawsSameAs(b) is bool same)
            {
                return same;
            }

            if (a.LastCommand is not { } x || b.LastCommand is not { } y || !x.AsSpan().SequenceEqual(y))
            {
                return false;
            }

            if (channel.HasRebound)
            {
                for (int k = 0; k + 4 <= y.Length; k += 4)
                {
                    uint word = System.BitConverter.ToUInt32(y, k);
                    if (word != 0 && channel.WasRebound(word))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Applies a command that arrived on <paramref name="channel"/>.</summary>
        internal unsafe void ProcessFrom(Channel channel, Partition partition, MILCMD command, byte* data, int size)
        {
            Channel previous = s_commandChannel;
            s_commandChannel = channel;
            try
            {
                Process(partition, command, data, size);
                if (KeepsCommand)
                {
                    // Without the command type and the resource's own handle (the first two words).
                    LastCommand = Commands++ == 0 && size >= 8 ? new System.ReadOnlySpan<byte>(data + 8, size - 8).ToArray() : null;
                }
            }
            finally
            {
                s_commandChannel = previous;
            }
        }

        internal static ServerResource Create(DUCE.ResourceType type, Channel channel) => type switch
        {
            DUCE.ResourceType.TYPE_VISUAL => new VisualResource(channel),
            DUCE.ResourceType.TYPE_RENDERDATA => new RenderDataResource(channel),
            DUCE.ResourceType.TYPE_SOLIDCOLORBRUSH => new SolidColorBrushResource(channel),
            DUCE.ResourceType.TYPE_PEN => new PenResource(channel),
            DUCE.ResourceType.TYPE_MATRIXTRANSFORM => new TransformResource(channel),
            DUCE.ResourceType.TYPE_TRANSLATETRANSFORM => new TransformResource(channel),
            DUCE.ResourceType.TYPE_SCALETRANSFORM => new TransformResource(channel),
            DUCE.ResourceType.TYPE_ROTATETRANSFORM => new TransformResource(channel),
            DUCE.ResourceType.TYPE_SKEWTRANSFORM => new TransformResource(channel),
            DUCE.ResourceType.TYPE_TRANSFORMGROUP => new TransformResource(channel),
            DUCE.ResourceType.TYPE_GENERICRENDERTARGET => new GenericRenderTargetResource(channel),
            DUCE.ResourceType.TYPE_HWNDRENDERTARGET => new WindowRenderTargetResource(channel),
            DUCE.ResourceType.TYPE_LINEARGRADIENTBRUSH => new LinearGradientBrushResource(channel),
            DUCE.ResourceType.TYPE_RADIALGRADIENTBRUSH => new RadialGradientBrushResource(channel),
            DUCE.ResourceType.TYPE_IMAGEBRUSH => new ImageBrushResource(channel),
            DUCE.ResourceType.TYPE_DRAWINGBRUSH => new DrawingBrushResource(channel),
            DUCE.ResourceType.TYPE_VISUALBRUSH => new VisualBrushResource(channel),
            DUCE.ResourceType.TYPE_BITMAPCACHEBRUSH => new UnsupportedBrushResource(channel),
            DUCE.ResourceType.TYPE_BITMAPCACHE => new BitmapCacheResource(channel),
            DUCE.ResourceType.TYPE_BLUREFFECT => new BlurEffectResource(channel),
            DUCE.ResourceType.TYPE_DROPSHADOWEFFECT => new DropShadowEffectResource(channel),
            DUCE.ResourceType.TYPE_SHADEREFFECT => new ShaderEffectResource(channel),
            DUCE.ResourceType.TYPE_PIXELSHADER => new PixelShaderResource(channel),
            DUCE.ResourceType.TYPE_IMPLICITINPUTBRUSH => new ImplicitInputBrushResource(channel),
            DUCE.ResourceType.TYPE_BITMAPSOURCE => new BitmapSourceResource(channel),
            DUCE.ResourceType.TYPE_DOUBLEBUFFEREDBITMAP => new DoubleBufferedBitmapResource(channel),
            DUCE.ResourceType.TYPE_DRAWINGIMAGE => new DrawingImageResource(channel),
            DUCE.ResourceType.TYPE_IMAGEDRAWING => new ImageDrawingResource(channel),
            DUCE.ResourceType.TYPE_MEDIAPLAYER => new MediaPlayerResource(channel),
            DUCE.ResourceType.TYPE_VIDEODRAWING => new VideoDrawingResource(channel),
            DUCE.ResourceType.TYPE_DASHSTYLE => new DashStyleResource(channel),
            DUCE.ResourceType.TYPE_GUIDELINESET => new GuidelineSetResource(channel),
            DUCE.ResourceType.TYPE_RECTANGLEGEOMETRY => new RectangleGeometryResource(channel),
            DUCE.ResourceType.TYPE_ELLIPSEGEOMETRY => new EllipseGeometryResource(channel),
            DUCE.ResourceType.TYPE_LINEGEOMETRY => new LineGeometryResource(channel),
            DUCE.ResourceType.TYPE_PATHGEOMETRY => new PathGeometryResource(channel),
            DUCE.ResourceType.TYPE_GEOMETRYGROUP => new GeometryGroupResource(channel),
            DUCE.ResourceType.TYPE_COMBINEDGEOMETRY => new CombinedGeometryResource(channel),
            DUCE.ResourceType.TYPE_GLYPHRUN => new GlyphRunResource(channel),
            DUCE.ResourceType.TYPE_GEOMETRYDRAWING => new GeometryDrawingResource(channel),
            DUCE.ResourceType.TYPE_GLYPHRUNDRAWING => new GlyphRunDrawingResource(channel),
            DUCE.ResourceType.TYPE_DRAWINGGROUP => new DrawingGroupResource(channel),
            DUCE.ResourceType.TYPE_DOUBLERESOURCE or DUCE.ResourceType.TYPE_COLORRESOURCE or DUCE.ResourceType.TYPE_POINTRESOURCE
                or DUCE.ResourceType.TYPE_RECTRESOURCE or DUCE.ResourceType.TYPE_SIZERESOURCE
                or DUCE.ResourceType.TYPE_MATRIXRESOURCE or DUCE.ResourceType.TYPE_POINT3DRESOURCE or DUCE.ResourceType.TYPE_VECTOR3DRESOURCE
                or DUCE.ResourceType.TYPE_QUATERNIONRESOURCE => new ValueResource(channel),
            DUCE.ResourceType.TYPE_VIEWPORT3DVISUAL => new VisualResource(channel),
            DUCE.ResourceType.TYPE_VISUAL3D => new Visual3DResource(channel),
            DUCE.ResourceType.TYPE_MODEL3DGROUP => new Model3DGroupResource(channel),
            DUCE.ResourceType.TYPE_GEOMETRYMODEL3D => new GeometryModel3DResource(channel),
            DUCE.ResourceType.TYPE_MESHGEOMETRY3D => new MeshGeometry3DResource(channel),
            DUCE.ResourceType.TYPE_AMBIENTLIGHT => new LightResource(channel, LightKind.Ambient),
            DUCE.ResourceType.TYPE_DIRECTIONALLIGHT => new LightResource(channel, LightKind.Directional),
            DUCE.ResourceType.TYPE_POINTLIGHT => new LightResource(channel, LightKind.Point),
            DUCE.ResourceType.TYPE_SPOTLIGHT => new LightResource(channel, LightKind.Spot),
            DUCE.ResourceType.TYPE_DIFFUSEMATERIAL => new MaterialResource(channel, MaterialKind.Diffuse),
            DUCE.ResourceType.TYPE_SPECULARMATERIAL => new MaterialResource(channel, MaterialKind.Specular),
            DUCE.ResourceType.TYPE_EMISSIVEMATERIAL => new MaterialResource(channel, MaterialKind.Emissive),
            DUCE.ResourceType.TYPE_MATERIALGROUP => new MaterialResource(channel, MaterialKind.Group),
            DUCE.ResourceType.TYPE_PERSPECTIVECAMERA => new PerspectiveCameraResource(channel),
            DUCE.ResourceType.TYPE_ORTHOGRAPHICCAMERA => new OrthographicCameraResource(channel),
            DUCE.ResourceType.TYPE_MATRIXCAMERA => new MatrixCameraResource(channel),
            DUCE.ResourceType.TYPE_TRANSLATETRANSFORM3D => new TranslateTransform3DResource(channel),
            DUCE.ResourceType.TYPE_SCALETRANSFORM3D => new ScaleTransform3DResource(channel),
            DUCE.ResourceType.TYPE_ROTATETRANSFORM3D => new RotateTransform3DResource(channel),
            DUCE.ResourceType.TYPE_MATRIXTRANSFORM3D => new MatrixTransform3DResource(channel),
            DUCE.ResourceType.TYPE_TRANSFORM3DGROUP => new Transform3DGroupResource(channel),
            DUCE.ResourceType.TYPE_AXISANGLEROTATION3D or DUCE.ResourceType.TYPE_QUATERNIONROTATION3D => new Rotation3DResource(channel),
            _ => new UnsupportedResource(channel, type),
        };
    }

    /// <summary>A resource type the engine does not implement yet: its commands are accepted and ignored.</summary>
    internal sealed class UnsupportedResource : ServerResource
    {
        internal UnsupportedResource(Channel channel, DUCE.ResourceType type)
            : base(channel)
        {
            Type = type;
        }

        internal DUCE.ResourceType Type { get; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
        }
    }
}
