// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Geometry;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the geometries: figures in the geometry's space, with its transform applied.</summary>
    internal abstract class GeometryResource : ServerResource
    {
        protected GeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal TransformResource Transform { get; private protected set; }

        /// <summary>The cached figures and their bounds, as one immutable object (read without a lock, any thread).</summary>
        private sealed record PathCache(WpfPath Path, long Epoch, Rect Bounds, double BoundsTolerance);

        private PathCache _cache;

        /// <summary>
        /// Gets the figures, transformed by the geometry's transform (not to be modified: cached until a resource that
        /// geometries can refer to changes, <see cref="ServerResource.ContentEpoch"/>).
        /// </summary>
        internal WpfPath GetPath()
        {
            long epoch = ContentEpoch;
            PathCache cache = System.Threading.Volatile.Read(ref _cache);
            if (cache is not null && cache.Epoch == epoch)
            {
                return cache.Path;
            }

            WpfPath path = BuildPath();
            path = Transform is null ? path : path.Transformed(Transform.Value);
            System.Threading.Volatile.Write(ref _cache, new PathCache(path, epoch, Rect.Empty, -1));
            return path;
        }

        /// <summary>Gets the bounds of <see cref="GetPath"/> flattened to <paramref name="tolerance"/> (cached likewise).</summary>
        internal Rect GetBounds(double tolerance)
        {
            WpfPath path = GetPath();
            PathCache cache = System.Threading.Volatile.Read(ref _cache);
            if (cache is not null && cache.Path == path && cache.BoundsTolerance == tolerance)
            {
                return cache.Bounds;
            }

            Rect bounds = path.GetBounds(tolerance);
            if (cache is not null && cache.Path == path)
            {
                // Another thread may have replaced it meanwhile: then this one is not stored (a later call computes it).
                System.Threading.Interlocked.CompareExchange(ref _cache, cache with { Bounds = bounds, BoundsTolerance = tolerance }, cache);
            }

            return bounds;
        }

        protected abstract WpfPath BuildPath();

        protected T ResolveValue<T>(DUCE.ResourceHandle handle) where T : ServerResource => handle.IsNull ? null : Resolve<T>(handle);
    }

    internal sealed class RectangleGeometryResource : GeometryResource
    {
        private protected override bool KeepsCommand => true;

        private DUCE.MILCMD_RECTANGLEGEOMETRY _data;

        internal RectangleGeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_RECTANGLEGEOMETRY*)data;
            Transform = Resolve<TransformResource>(_data.hTransform);
        }

        /// <summary>Gets the rectangle and corner radii when the geometry has no transform.</summary>
        internal bool TryGetRoundedRectangle(out Rect rect, out double radiusX, out double radiusY)
        {
            rect = ResolveValue<ValueResource>(_data.hRectAnimations)?.Rect ?? _data.Rect;
            radiusX = Math.Abs(ResolveValue<ValueResource>(_data.hRadiusXAnimations)?.Double ?? _data.RadiusX);
            radiusY = Math.Abs(ResolveValue<ValueResource>(_data.hRadiusYAnimations)?.Double ?? _data.RadiusY);
            return Transform is null && !rect.IsEmpty;
        }

        /// <summary>Gets the rectangle when the geometry is a plain one (no corner radii, no transform): scrolling viewports.</summary>
        internal bool TryGetRectangle(out Rect rect)
        {
            rect = ResolveValue<ValueResource>(_data.hRectAnimations)?.Rect ?? _data.Rect;
            double rx = ResolveValue<ValueResource>(_data.hRadiusXAnimations)?.Double ?? _data.RadiusX;
            double ry = ResolveValue<ValueResource>(_data.hRadiusYAnimations)?.Double ?? _data.RadiusY;
            return Transform is null && (rx == 0 || ry == 0) && !rect.IsEmpty;
        }

        protected override WpfPath BuildPath()
        {
            Rect rect = ResolveValue<ValueResource>(_data.hRectAnimations)?.Rect ?? _data.Rect;
            double rx = ResolveValue<ValueResource>(_data.hRadiusXAnimations)?.Double ?? _data.RadiusX;
            double ry = ResolveValue<ValueResource>(_data.hRadiusYAnimations)?.Double ?? _data.RadiusY;
            return WpfPath.Rectangle(rect, rx, ry);
        }
    }

    internal sealed class EllipseGeometryResource : GeometryResource
    {
        private protected override bool KeepsCommand => true;

        private DUCE.MILCMD_ELLIPSEGEOMETRY _data;

        internal EllipseGeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_ELLIPSEGEOMETRY*)data;
            Transform = Resolve<TransformResource>(_data.hTransform);
        }

        protected override WpfPath BuildPath()
        {
            Point center = ResolveValue<ValueResource>(_data.hCenterAnimations)?.Point ?? _data.Center;
            double rx = ResolveValue<ValueResource>(_data.hRadiusXAnimations)?.Double ?? _data.RadiusX;
            double ry = ResolveValue<ValueResource>(_data.hRadiusYAnimations)?.Double ?? _data.RadiusY;
            return WpfPath.Ellipse(center, rx, ry);
        }
    }

    internal sealed class LineGeometryResource : GeometryResource
    {
        private protected override bool KeepsCommand => true;

        private DUCE.MILCMD_LINEGEOMETRY _data;

        internal LineGeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_LINEGEOMETRY*)data;
            Transform = Resolve<TransformResource>(_data.hTransform);
        }

        protected override WpfPath BuildPath() => WpfPath.Line(
            ResolveValue<ValueResource>(_data.hStartPointAnimations)?.Point ?? _data.StartPoint,
            ResolveValue<ValueResource>(_data.hEndPointAnimations)?.Point ?? _data.EndPoint);
    }

    internal sealed class PathGeometryResource : GeometryResource
    {
        private WpfPath _path = new();

        internal PathGeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_PATHGEOMETRY*)data;
            Transform = Resolve<TransformResource>(cmd->hTransform);
            int header = sizeof(DUCE.MILCMD_PATHGEOMETRY);
            uint figures = Math.Min(cmd->FiguresSize, (uint)Math.Max(0, size - header));
            _path = WpfPath.FromMilData(data + header, figures, cmd->FillRule);
        }

        protected override WpfPath BuildPath() => _path;
    }

    internal sealed class GeometryGroupResource : GeometryResource
    {
        private FillRule _fillRule;
        private uint[] _children = Array.Empty<uint>();

        internal GeometryGroupResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_GEOMETRYGROUP*)data;
            Transform = Resolve<TransformResource>(cmd->hTransform);
            _fillRule = cmd->FillRule;
            int count = (int)Math.Min(cmd->ChildrenSize / sizeof(uint), (uint)Math.Max(0, (size - sizeof(DUCE.MILCMD_GEOMETRYGROUP)) / sizeof(uint)));
            var handles = (uint*)(data + sizeof(DUCE.MILCMD_GEOMETRYGROUP));
            _children = new uint[count];
            for (int i = 0; i < count; i++)
            {
                _children[i] = handles[i];
            }
        }

        protected override WpfPath BuildPath()
        {
            var path = new WpfPath { FillRule = _fillRule };
            foreach (uint handle in _children)
            {
                if (Channel.GetResource<GeometryResource>(handle) is { } child)
                {
                    path.Append(child.GetPath());
                }
            }

            return path;
        }
    }

    /// <summary>
    /// A combined geometry: the outline of the boolean combination of its two geometries (flattened), so it fills and
    /// strokes like WPF's (milcore combines the shapes and strokes the result).
    /// </summary>
    internal sealed class CombinedGeometryResource : GeometryResource
    {
        /// <summary>Flattening tolerance of the operands, in geometry units.</summary>
        private const double CombineTolerance = 0.02;

        private DUCE.MILCMD_COMBINEDGEOMETRY _data;
        private long _cachedKey;
        private WpfPath _cached;
        private readonly object _combineLock = new();

        internal CombinedGeometryResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_COMBINEDGEOMETRY*)data;
            Transform = Resolve<TransformResource>(_data.hTransform);
            _cached = null;
        }

        protected override WpfPath BuildPath()
        {
            WpfPath first = Resolve<GeometryResource>(_data.hGeometry1)?.GetPath() ?? new WpfPath();
            WpfPath second = Resolve<GeometryResource>(_data.hGeometry2)?.GetPath() ?? new WpfPath();
            Engine.Polygon a = first.ToPolygon(CombineTolerance);
            Engine.Polygon b = second.ToPolygon(CombineTolerance);

            // The operands may be animated or changed in place: the combination is cached by their flattened points.
            long key = Hash(a, Hash(b, (long)_data.GeometryCombineMode));
            lock (_combineLock)
            {
                if (_cached is not null && key == _cachedKey)
                {
                    return _cached;
                }

                _cached = PolygonOutline.ToPath(PolygonOutline.Combine(a, b, _data.GeometryCombineMode));
                _cachedKey = key;
                return _cached;
            }
        }

        private static long Hash(Engine.Polygon polygon, long seed)
        {
            var hash = new HashCode();
            hash.Add(seed);
            hash.Add(polygon.FillRule);
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                hash.Add(contour.Length);
                foreach (System.Drawing.PointF p in contour)
                {
                    hash.Add(p.X);
                    hash.Add(p.Y);
                }
            }

            return ((long)hash.ToHashCode() << 32) ^ polygon.Contours.Count;
        }
    }
}
