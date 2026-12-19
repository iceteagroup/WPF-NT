// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Composition;
using System.Windows.Media.Media3D;

namespace MS.Internal.WpfNt.Composition.Resources
{
    // The 3D resources milcore keeps for Viewport3DVisual (resources/*3d*.cpp, camera, lights, materials): the values
    // PresentationCore sends, read by the software rasterizer (Rendering/Rasterizer3D.cs).

    /// <summary>Helpers for the animated values and handle arrays of the 3D commands.</summary>
    internal static class Media3DValues
    {
        internal static Vector3D Vector(MilPoint3F p) => new(p.X, p.Y, p.Z);

        internal static Point3D Point(MilPoint3F p) => new(p.X, p.Y, p.Z);

        internal static double Double(Channel channel, DUCE.ResourceHandle handle, double value) =>
            handle.IsNull ? value : channel.GetResource<ValueResource>(handle)?.Double ?? value;

        internal static MilPoint3F Point3(Channel channel, DUCE.ResourceHandle handle, MilPoint3F value) =>
            handle.IsNull ? value : channel.GetResource<ValueResource>(handle)?.Point3 ?? value;

        internal static MilColorF Color(Channel channel, DUCE.ResourceHandle handle, MilColorF value) =>
            handle.IsNull ? value : channel.GetResource<ValueResource>(handle)?.Color ?? value;

        internal static Matrix3D Matrix(D3DMATRIX m) => new(
            m._11, m._12, m._13, m._14,
            m._21, m._22, m._23, m._24,
            m._31, m._32, m._33, m._34,
            m._41, m._42, m._43, m._44);

        /// <summary>Reads an array of handles that follows a command struct.</summary>
        internal static unsafe List<T> Children<T>(Channel channel, byte* data, int size, int structSize, uint childrenSize) where T : ServerResource
        {
            var list = new List<T>();
            int count = (int)Math.Min(childrenSize / 4, (uint)Math.Max(0, (size - structSize) / 4));
            var handles = (DUCE.ResourceHandle*)(data + structSize);
            for (int i = 0; i < count; i++)
            {
                if (channel.GetResource<T>(handles[i]) is { } child)
                {
                    list.Add(child);
                }
            }

            return list;
        }
    }

    /// <summary>Base of the 3D transforms.</summary>
    internal abstract class Transform3DResource : ServerResource
    {
        protected Transform3DResource(Channel channel)
            : base(channel)
        {
        }

        internal abstract Matrix3D Value { get; }
    }

    internal sealed class TranslateTransform3DResource : Transform3DResource
    {
        private DUCE.MILCMD_TRANSLATETRANSFORM3D _data;

        internal TranslateTransform3DResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_TRANSLATETRANSFORM3D*)data;

        internal override Matrix3D Value
        {
            get
            {
                Matrix3D m = Matrix3D.Identity;
                m.Translate(new Vector3D(
                    Media3DValues.Double(Channel, _data.hOffsetXAnimations, _data.offsetX),
                    Media3DValues.Double(Channel, _data.hOffsetYAnimations, _data.offsetY),
                    Media3DValues.Double(Channel, _data.hOffsetZAnimations, _data.offsetZ)));
                return m;
            }
        }
    }

    internal sealed class ScaleTransform3DResource : Transform3DResource
    {
        private DUCE.MILCMD_SCALETRANSFORM3D _data;

        internal ScaleTransform3DResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_SCALETRANSFORM3D*)data;

        internal override Matrix3D Value
        {
            get
            {
                Matrix3D m = Matrix3D.Identity;
                m.ScaleAt(
                    new Vector3D(
                        Media3DValues.Double(Channel, _data.hScaleXAnimations, _data.scaleX),
                        Media3DValues.Double(Channel, _data.hScaleYAnimations, _data.scaleY),
                        Media3DValues.Double(Channel, _data.hScaleZAnimations, _data.scaleZ)),
                    new Point3D(
                        Media3DValues.Double(Channel, _data.hCenterXAnimations, _data.centerX),
                        Media3DValues.Double(Channel, _data.hCenterYAnimations, _data.centerY),
                        Media3DValues.Double(Channel, _data.hCenterZAnimations, _data.centerZ)));
                return m;
            }
        }
    }

    internal sealed class RotateTransform3DResource : Transform3DResource
    {
        private DUCE.MILCMD_ROTATETRANSFORM3D _data;

        internal RotateTransform3DResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_ROTATETRANSFORM3D*)data;

        internal override Matrix3D Value
        {
            get
            {
                Matrix3D m = Matrix3D.Identity;
                if (!_data.hrotation.IsNull && Channel.GetResource<Rotation3DResource>(_data.hrotation) is { } rotation)
                {
                    m.RotateAt(rotation.Quaternion, new Point3D(
                        Media3DValues.Double(Channel, _data.hCenterXAnimations, _data.centerX),
                        Media3DValues.Double(Channel, _data.hCenterYAnimations, _data.centerY),
                        Media3DValues.Double(Channel, _data.hCenterZAnimations, _data.centerZ)));
                }

                return m;
            }
        }
    }

    internal sealed class MatrixTransform3DResource : Transform3DResource
    {
        private Matrix3D _matrix = Matrix3D.Identity;

        internal MatrixTransform3DResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) =>
            _matrix = Media3DValues.Matrix(((DUCE.MILCMD_MATRIXTRANSFORM3D*)data)->matrix);

        internal override Matrix3D Value => _matrix;
    }

    internal sealed class Transform3DGroupResource : Transform3DResource
    {
        private List<Transform3DResource> _children = new();

        internal Transform3DGroupResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) =>
            _children = Media3DValues.Children<Transform3DResource>(Channel, data, size, sizeof(DUCE.MILCMD_TRANSFORM3DGROUP), ((DUCE.MILCMD_TRANSFORM3DGROUP*)data)->ChildrenSize);

        internal override Matrix3D Value
        {
            get
            {
                Matrix3D m = Matrix3D.Identity;
                foreach (Transform3DResource child in _children)
                {
                    m *= child.Value;
                }

                return m;
            }
        }
    }

    /// <summary><c>AxisAngleRotation3D</c> and <c>QuaternionRotation3D</c>.</summary>
    internal sealed class Rotation3DResource : ServerResource
    {
        private DUCE.MILCMD_AXISANGLEROTATION3D _axisAngle;
        private DUCE.MILCMD_QUATERNIONROTATION3D _quaternion;
        private bool _isQuaternion;

        internal Rotation3DResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdQuaternionRotation3D)
            {
                _quaternion = *(DUCE.MILCMD_QUATERNIONROTATION3D*)data;
                _isQuaternion = true;
            }
            else
            {
                _axisAngle = *(DUCE.MILCMD_AXISANGLEROTATION3D*)data;
                _isQuaternion = false;
            }
        }

        internal Quaternion Quaternion
        {
            get
            {
                if (_isQuaternion)
                {
                    MilQuaternionF q = _quaternion.hQuaternionAnimations.IsNull ? _quaternion.quaternion
                        : Channel.GetResource<ValueResource>(_quaternion.hQuaternionAnimations)?.Quaternion ?? _quaternion.quaternion;
                    return new Quaternion(q.X, q.Y, q.Z, q.W);
                }

                Vector3D axis = Media3DValues.Vector(Media3DValues.Point3(Channel, _axisAngle.hAxisAnimations, _axisAngle.axis));
                double angle = Media3DValues.Double(Channel, _axisAngle.hAngleAnimations, _axisAngle.angle);
                return axis.LengthSquared > 0 && double.IsFinite(angle) ? new Quaternion(axis, angle) : Quaternion.Identity;
            }
        }
    }

    /// <summary>Base of the cameras: view and projection matrices as PresentationCore computes them.</summary>
    internal abstract class CameraResource : ServerResource
    {
        protected CameraResource(Channel channel)
            : base(channel)
        {
        }

        internal abstract Matrix3D ViewMatrix { get; }

        internal abstract Matrix3D ProjectionMatrix(double aspectRatio);

        /// <summary>Gets the near plane distance (view-space clipping), or negative infinity for a matrix camera.</summary>
        internal virtual double NearPlane => double.NegativeInfinity;

        /// <summary>Gets the far plane distance, or positive infinity.</summary>
        internal virtual double FarPlane => double.PositiveInfinity;

        internal virtual bool IsPerspective => false;

        protected Matrix3D View(DUCE.ResourceHandle transform, Point3D position, Vector3D look, Vector3D up)
        {
            Transform3DResource t = transform.IsNull ? null : Channel.GetResource<Transform3DResource>(transform);
            return ProjectionCamera.CreateViewMatrix(t is null ? null : new MatrixTransform3D(t.Value), ref position, ref look, ref up);
        }
    }

    internal sealed class PerspectiveCameraResource : CameraResource
    {
        private DUCE.MILCMD_PERSPECTIVECAMERA _data;

        internal PerspectiveCameraResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_PERSPECTIVECAMERA*)data;

        internal override Matrix3D ViewMatrix => View(
            _data.htransform,
            Media3DValues.Point(Media3DValues.Point3(Channel, _data.hPositionAnimations, _data.position)),
            Media3DValues.Vector(Media3DValues.Point3(Channel, _data.hLookDirectionAnimations, _data.lookDirection)),
            Media3DValues.Vector(Media3DValues.Point3(Channel, _data.hUpDirectionAnimations, _data.upDirection)));

        internal override double NearPlane => Media3DValues.Double(Channel, _data.hNearPlaneDistanceAnimations, _data.nearPlaneDistance);

        internal override double FarPlane => Media3DValues.Double(Channel, _data.hFarPlaneDistanceAnimations, _data.farPlaneDistance);

        internal override bool IsPerspective => true;

        internal override Matrix3D ProjectionMatrix(double aspectRatio)
        {
            // PerspectiveCamera.GetProjectionMatrix: a horizontal field of view.
            double fov = Media3DValues.Double(Channel, _data.hFieldOfViewAnimations, _data.fieldOfView) * Math.PI / 180;
            double halfWidthDepthRatio = Math.Tan(fov / 2);
            double h = aspectRatio / halfWidthDepthRatio;
            double w = 1 / halfWidthDepthRatio;
            double zn = NearPlane, zf = FarPlane;
            double m22 = zf != double.PositiveInfinity ? zf / (zn - zf) : -1;
            double m32 = zn * m22;
            return new Matrix3D(w, 0, 0, 0, 0, h, 0, 0, 0, 0, m22, -1, 0, 0, m32, 0);
        }
    }

    internal sealed class OrthographicCameraResource : CameraResource
    {
        private DUCE.MILCMD_ORTHOGRAPHICCAMERA _data;

        internal OrthographicCameraResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_ORTHOGRAPHICCAMERA*)data;

        internal override Matrix3D ViewMatrix => View(
            _data.htransform,
            Media3DValues.Point(Media3DValues.Point3(Channel, _data.hPositionAnimations, _data.position)),
            Media3DValues.Vector(Media3DValues.Point3(Channel, _data.hLookDirectionAnimations, _data.lookDirection)),
            Media3DValues.Vector(Media3DValues.Point3(Channel, _data.hUpDirectionAnimations, _data.upDirection)));

        internal override double NearPlane => Media3DValues.Double(Channel, _data.hNearPlaneDistanceAnimations, _data.nearPlaneDistance);

        internal override double FarPlane => Media3DValues.Double(Channel, _data.hFarPlaneDistanceAnimations, _data.farPlaneDistance);

        internal override Matrix3D ProjectionMatrix(double aspectRatio)
        {
            // OrthographicCamera.GetProjectionMatrix; the depth terms do not matter here (clipping uses the planes).
            double w = Media3DValues.Double(Channel, _data.hWidthAnimations, _data.width);
            double h = w / aspectRatio;
            return new Matrix3D(2 / w, 0, 0, 0, 0, 2 / h, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        }
    }

    internal sealed class MatrixCameraResource : CameraResource
    {
        private DUCE.MILCMD_MATRIXCAMERA _data;

        internal MatrixCameraResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size) => _data = *(DUCE.MILCMD_MATRIXCAMERA*)data;

        internal override Matrix3D ViewMatrix
        {
            get
            {
                Matrix3D view = Media3DValues.Matrix(_data.viewMatrix);
                if (!_data.htransform.IsNull && Channel.GetResource<Transform3DResource>(_data.htransform) is { } t)
                {
                    Matrix3D inverse = t.Value;
                    if (!inverse.HasInverse)
                    {
                        return new Matrix3D(double.NaN, 0, 0, 0, 0, double.NaN, 0, 0, 0, 0, double.NaN, 0, 0, 0, 0, double.NaN);
                    }

                    inverse.Invert();
                    view = inverse * view;
                }

                return view;
            }
        }

        internal override Matrix3D ProjectionMatrix(double aspectRatio) => Media3DValues.Matrix(_data.projectionMatrix);
    }

    /// <summary>Base of the models (lights, geometry models, groups).</summary>
    internal abstract class Model3DResource : ServerResource
    {
        protected Model3DResource(Channel channel)
            : base(channel)
        {
        }

        internal Transform3DResource Transform { get; private protected set; }

        protected Transform3DResource ResolveTransform(DUCE.ResourceHandle handle) => handle.IsNull ? null : Resolve<Transform3DResource>(handle);
    }

    internal sealed class Model3DGroupResource : Model3DResource
    {
        internal Model3DGroupResource(Channel channel)
            : base(channel)
        {
        }

        internal List<Model3DResource> Children { get; private set; } = new();

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_MODEL3DGROUP*)data;
            Transform = ResolveTransform(cmd->htransform);
            Children = Media3DValues.Children<Model3DResource>(Channel, data, size, sizeof(DUCE.MILCMD_MODEL3DGROUP), cmd->ChildrenSize);
        }
    }

    internal sealed class GeometryModel3DResource : Model3DResource
    {
        internal GeometryModel3DResource(Channel channel)
            : base(channel)
        {
        }

        internal MeshGeometry3DResource Geometry { get; private set; }

        internal MaterialResource Material { get; private set; }

        internal MaterialResource BackMaterial { get; private set; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_GEOMETRYMODEL3D*)data;
            Transform = ResolveTransform(cmd->htransform);
            Geometry = cmd->hgeometry.IsNull ? null : Resolve<MeshGeometry3DResource>(cmd->hgeometry);
            Material = cmd->hmaterial.IsNull ? null : Resolve<MaterialResource>(cmd->hmaterial);
            BackMaterial = cmd->hbackMaterial.IsNull ? null : Resolve<MaterialResource>(cmd->hbackMaterial);
        }
    }

    internal enum LightKind
    {
        Ambient,
        Directional,
        Point,
        Spot,
    }

    /// <summary>The four lights (color in scRGB as sent; position, direction, attenuation, cone angles in degrees).</summary>
    internal sealed class LightResource : Model3DResource
    {
        internal LightResource(Channel channel, LightKind kind)
            : base(channel)
        {
            Kind = kind;
        }

        internal LightKind Kind { get; }

        internal MilColorF Color { get; private set; }

        internal Point3D Position { get; private set; }

        internal Vector3D Direction { get; private set; }

        internal double Range { get; private set; }

        internal double ConstantAttenuation { get; private set; }

        internal double LinearAttenuation { get; private set; }

        internal double QuadraticAttenuation { get; private set; }

        internal double InnerConeAngle { get; private set; }

        internal double OuterConeAngle { get; private set; }

        private DUCE.MILCMD_AMBIENTLIGHT _ambient;
        private DUCE.MILCMD_DIRECTIONALLIGHT _directional;
        private DUCE.MILCMD_POINTLIGHT _point;
        private DUCE.MILCMD_SPOTLIGHT _spot;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (Kind)
            {
                case LightKind.Ambient:
                    _ambient = *(DUCE.MILCMD_AMBIENTLIGHT*)data;
                    Transform = ResolveTransform(_ambient.htransform);
                    break;
                case LightKind.Directional:
                    _directional = *(DUCE.MILCMD_DIRECTIONALLIGHT*)data;
                    Transform = ResolveTransform(_directional.htransform);
                    break;
                case LightKind.Point:
                    _point = *(DUCE.MILCMD_POINTLIGHT*)data;
                    Transform = ResolveTransform(_point.htransform);
                    break;
                case LightKind.Spot:
                    _spot = *(DUCE.MILCMD_SPOTLIGHT*)data;
                    Transform = ResolveTransform(_spot.htransform);
                    break;
            }
        }

        /// <summary>Reads the current (animated) values into the properties.</summary>
        internal void Update()
        {
            Channel c = Channel;
            switch (Kind)
            {
                case LightKind.Ambient:
                    Color = Media3DValues.Color(c, _ambient.hColorAnimations, _ambient.color);
                    break;
                case LightKind.Directional:
                    Color = Media3DValues.Color(c, _directional.hColorAnimations, _directional.color);
                    Direction = Media3DValues.Vector(Media3DValues.Point3(c, _directional.hDirectionAnimations, _directional.direction));
                    break;
                case LightKind.Point:
                    Color = Media3DValues.Color(c, _point.hColorAnimations, _point.color);
                    Position = Media3DValues.Point(Media3DValues.Point3(c, _point.hPositionAnimations, _point.position));
                    Range = Media3DValues.Double(c, _point.hRangeAnimations, _point.range);
                    ConstantAttenuation = Media3DValues.Double(c, _point.hConstantAttenuationAnimations, _point.constantAttenuation);
                    LinearAttenuation = Media3DValues.Double(c, _point.hLinearAttenuationAnimations, _point.linearAttenuation);
                    QuadraticAttenuation = Media3DValues.Double(c, _point.hQuadraticAttenuationAnimations, _point.quadraticAttenuation);
                    break;
                case LightKind.Spot:
                    Color = Media3DValues.Color(c, _spot.hColorAnimations, _spot.color);
                    Position = Media3DValues.Point(Media3DValues.Point3(c, _spot.hPositionAnimations, _spot.position));
                    Direction = Media3DValues.Vector(Media3DValues.Point3(c, _spot.hDirectionAnimations, _spot.direction));
                    Range = Media3DValues.Double(c, _spot.hRangeAnimations, _spot.range);
                    ConstantAttenuation = Media3DValues.Double(c, _spot.hConstantAttenuationAnimations, _spot.constantAttenuation);
                    LinearAttenuation = Media3DValues.Double(c, _spot.hLinearAttenuationAnimations, _spot.linearAttenuation);
                    QuadraticAttenuation = Media3DValues.Double(c, _spot.hQuadraticAttenuationAnimations, _spot.quadraticAttenuation);
                    InnerConeAngle = Media3DValues.Double(c, _spot.hInnerConeAngleAnimations, _spot.innerConeAngle);
                    OuterConeAngle = Media3DValues.Double(c, _spot.hOuterConeAngleAnimations, _spot.outerConeAngle);
                    break;
            }
        }
    }

    /// <summary><c>MeshGeometry3D</c>: positions, normals, texture coordinates and triangle indices.</summary>
    internal sealed class MeshGeometry3DResource : ServerResource
    {
        internal MeshGeometry3DResource(Channel channel)
            : base(channel)
        {
        }

        internal MilPoint3F[] Positions { get; private set; } = Array.Empty<MilPoint3F>();

        internal MilPoint3F[] Normals { get; private set; } = Array.Empty<MilPoint3F>();

        internal Point[] TextureCoordinates { get; private set; } = Array.Empty<Point>();

        internal int[] Indices { get; private set; } = Array.Empty<int>();

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_MESHGEOMETRY3D*)data;
            long total = (long)cmd->PositionsSize + cmd->NormalsSize + cmd->TextureCoordinatesSize + cmd->TriangleIndicesSize;
            if (sizeof(DUCE.MILCMD_MESHGEOMETRY3D) + total > size)
            {
                return;
            }

            byte* p = data + sizeof(DUCE.MILCMD_MESHGEOMETRY3D);
            Positions = new ReadOnlySpan<MilPoint3F>(p, (int)(cmd->PositionsSize / (uint)sizeof(MilPoint3F))).ToArray();
            p += cmd->PositionsSize;
            Normals = new ReadOnlySpan<MilPoint3F>(p, (int)(cmd->NormalsSize / (uint)sizeof(MilPoint3F))).ToArray();
            p += cmd->NormalsSize;
            TextureCoordinates = new ReadOnlySpan<Point>(p, (int)(cmd->TextureCoordinatesSize / (uint)sizeof(Point))).ToArray();
            p += cmd->TextureCoordinatesSize;
            Indices = new ReadOnlySpan<int>(p, (int)(cmd->TriangleIndicesSize / 4)).ToArray();
        }
    }

    internal enum MaterialKind
    {
        Diffuse,
        Specular,
        Emissive,
        Group,
    }

    /// <summary>The materials: diffuse (color, ambient color, brush), specular (color, power, brush), emissive, groups.</summary>
    internal sealed class MaterialResource : ServerResource
    {
        internal MaterialResource(Channel channel, MaterialKind kind)
            : base(channel)
        {
            Kind = kind;
        }

        internal MaterialKind Kind { get; }

        internal MilColorF Color { get; private set; }

        internal MilColorF AmbientColor { get; private set; }

        internal double SpecularPower { get; private set; }

        internal BrushResource Brush { get; private set; }

        internal List<MaterialResource> Children { get; private set; } = new();

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (Kind)
            {
                case MaterialKind.Diffuse:
                {
                    var cmd = (DUCE.MILCMD_DIFFUSEMATERIAL*)data;
                    Color = cmd->color;
                    AmbientColor = cmd->ambientColor;
                    Brush = cmd->hbrush.IsNull ? null : Resolve<BrushResource>(cmd->hbrush);
                    break;
                }

                case MaterialKind.Specular:
                {
                    var cmd = (DUCE.MILCMD_SPECULARMATERIAL*)data;
                    Color = cmd->color;
                    SpecularPower = cmd->specularPower;
                    Brush = cmd->hbrush.IsNull ? null : Resolve<BrushResource>(cmd->hbrush);
                    break;
                }

                case MaterialKind.Emissive:
                {
                    var cmd = (DUCE.MILCMD_EMISSIVEMATERIAL*)data;
                    Color = cmd->color;
                    Brush = cmd->hbrush.IsNull ? null : Resolve<BrushResource>(cmd->hbrush);
                    break;
                }

                case MaterialKind.Group:
                {
                    var cmd = (DUCE.MILCMD_MATERIALGROUP*)data;
                    Children = Media3DValues.Children<MaterialResource>(Channel, data, size, sizeof(DUCE.MILCMD_MATERIALGROUP), cmd->ChildrenSize);
                    break;
                }
            }
        }

        /// <summary>Whether the material draws anything (milcore's ShouldRender: a brush, or a group with such a child).</summary>
        internal bool ShouldRender()
        {
            if (Kind != MaterialKind.Group)
            {
                return Brush is not null;
            }

            foreach (MaterialResource child in Children)
            {
                if (child != this && child.ShouldRender())
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The materials of a (nested) group in order, each drawn as one pass (milcore's Flatten).</summary>
        internal void Flatten(List<MaterialResource> list, int depth = 0)
        {
            if (Kind != MaterialKind.Group)
            {
                if (Brush is not null)
                {
                    list.Add(this);
                }

                return;
            }

            if (depth > 32)
            {
                return;
            }

            foreach (MaterialResource child in Children)
            {
                child.Flatten(list, depth + 1);
            }
        }
    }

    /// <summary>A <c>Visual3D</c> (ModelVisual3D, Viewport2DVisual3D, UIElement3D): content, transform, children.</summary>
    internal sealed class Visual3DResource : ServerResource
    {
        internal Visual3DResource(Channel channel)
            : base(channel)
        {
        }

        internal Model3DResource Content { get; private set; }

        internal Transform3DResource Transform { get; private set; }

        internal List<Visual3DResource> Children { get; } = new();

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdVisual3DSetContent:
                {
                    DUCE.ResourceHandle h = ((DUCE.MILCMD_VISUAL3D_SETCONTENT*)data)->hContent;
                    Content = h.IsNull ? null : Resolve<Model3DResource>(h);
                    break;
                }

                case MILCMD.MilCmdVisual3DSetTransform:
                {
                    DUCE.ResourceHandle h = ((DUCE.MILCMD_VISUAL3D_SETTRANSFORM*)data)->hTransform;
                    Transform = h.IsNull ? null : Resolve<Transform3DResource>(h);
                    break;
                }

                case MILCMD.MilCmdVisual3DInsertChildAt:
                {
                    var cmd = (DUCE.MILCMD_VISUAL3D_INSERTCHILDAT*)data;
                    if (Resolve<Visual3DResource>(cmd->hChild) is { } child)
                    {
                        Children.Insert((int)Math.Min(cmd->index, (uint)Children.Count), child);
                    }

                    break;
                }

                case MILCMD.MilCmdVisual3DRemoveChild:
                    Children.Remove(Resolve<Visual3DResource>(((DUCE.MILCMD_VISUAL3D_REMOVECHILD*)data)->hChild));
                    break;

                case MILCMD.MilCmdVisual3DRemoveAllChildren:
                    Children.Clear();
                    break;
            }
        }
    }
}
