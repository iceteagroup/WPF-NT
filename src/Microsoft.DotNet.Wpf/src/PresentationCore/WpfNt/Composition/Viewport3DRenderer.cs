// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Media3D;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Software rendering of a <c>Viewport3DVisual</c>, following milcore's 3D pipeline as it runs in software
    /// (RenderTargetBitmap: Direct3D's RGB rasterizer with WPF's own lighting): per-vertex lighting on the CPU in camera
    /// space (<c>CMILLightData::GetLightContribution</c>: ambient, directional, point and spot lights, sRGB colors,
    /// specular half vectors), Gouraud-interpolated 8-bit vertex colors, materials drawn as passes (back material first,
    /// then the front one; a <c>MaterialGroup</c> flattened in order, diffuse passes blended over, specular and emissive
    /// passes added), brushes realized as textures over the bounding box of the texture coordinates and sampled
    /// bilinearly with perspective correction, a depth buffer, near/far clipping, and Direct3D's pixel-center sampling
    /// with the top-left fill rule. Like WPF, edges are aliased in RenderTargetBitmap (milcore's software path) and
    /// multisampled (4x) in windows (the GPU path).
    /// </summary>
    internal sealed class Viewport3DRenderer
    {
        private const int MaxTextureSize = 2048;

        private readonly RenderWalker _walker;
        private readonly Layer _layer;
        private readonly float[] _depth;

        /// <summary>Samples per pixel: 1 (aliased, as WPF's software path), or 4 (multisampled edges, as WPF on the GPU).</summary>
        private readonly int _samples;

        /// <summary>The per-sample colors when multisampling.</summary>
        private readonly uint[] _colors;

        // Sample positions within a pixel: its center, or Direct3D's standard 4x pattern.
        private static readonly double[][] s_sampleX = { null, new[] { 0.5 }, null, null, new[] { 0.5 - (2 / 16.0), 0.5 + (6 / 16.0), 0.5 - (6 / 16.0), 0.5 + (2 / 16.0) } };
        private static readonly double[][] s_sampleY = { null, new[] { 0.5 }, null, null, new[] { 0.5 - (6 / 16.0), 0.5 - (2 / 16.0), 0.5 + (2 / 16.0), 0.5 + (6 / 16.0) } };
        private readonly Matrix _toLayer;
        private readonly Rect _viewport;
        private readonly Matrix3D _view;
        private readonly Matrix3D _projection;
        private readonly CameraResource _camera;
        private readonly bool _mirrored2D;

        // Lights in camera space.
        private Vector3D _ambient;
        private readonly List<Light> _lights = new();

        private sealed class Light
        {
            internal LightKind Kind { get; set; }
            internal Vector3D Color { get; set; }
            internal Vector3D InverseDirection { get; set; }
            internal Point3D Position { get; set; }
            internal double Range { get; set; }
            internal double A0 { get; set; }
            internal double A1 { get; set; }
            internal double A2 { get; set; }
            internal double CosTheta { get; set; }
            internal double CosPhi { get; set; }
        }

        private Viewport3DRenderer(RenderWalker walker, Layer layer, Matrix toLayer, Rect viewport, CameraResource camera, bool multisample)
        {
            _walker = walker;
            _layer = layer;
            _toLayer = toLayer;
            _viewport = viewport;
            _camera = camera;
            _view = camera.ViewMatrix;
            _projection = camera.ProjectionMatrix(viewport.Width / viewport.Height);
            _mirrored2D = (toLayer.M11 * toLayer.M22) - (toLayer.M12 * toLayer.M21) < 0;
            _samples = multisample ? 4 : 1;
            _depth = new float[layer.Width * layer.Height * _samples];
            Array.Fill(_depth, float.PositiveInfinity);
            _colors = multisample ? new uint[layer.Width * layer.Height * _samples] : null;
        }

        /// <summary>Renders the 3D content of <paramref name="visual"/> into <paramref name="layer"/> (cleared, premultiplied).</summary>
        /// <param name="toLayer">The visual's 2D transform to the layer's pixels.</param>
        /// <param name="multisample">Whether edges are antialiased with 4x multisampling.</param>
        internal static void Render(RenderWalker walker, VisualResource visual, Matrix toLayer, Layer layer, bool multisample)
        {
            Rect viewport = visual.Viewport;
            if (visual.Camera is null || visual.Child3D is null || viewport.IsEmpty || !(viewport.Width > 0) || !(viewport.Height > 0))
            {
                return;
            }

            var renderer = new Viewport3DRenderer(walker, layer, toLayer, viewport, visual.Camera, multisample);
            if (!IsFinite(renderer._view) || !IsFinite(renderer._projection))
            {
                return;
            }

            renderer.CollectLights(visual.Child3D, Matrix3D.Identity, 0);
            renderer.RenderVisual3D(visual.Child3D, Matrix3D.Identity, 0);
            renderer.Resolve();
        }

        private static bool IsFinite(Matrix3D m) =>
            double.IsFinite(m.M11 + m.M12 + m.M13 + m.M14 + m.M21 + m.M22 + m.M23 + m.M24 + m.M31 + m.M32 + m.M33 + m.M34 + m.OffsetX + m.OffsetY + m.OffsetZ + m.M44);

        // ---- Lights ----

        private void CollectLights(Visual3DResource visual, Matrix3D parent, int depth)
        {
            if (depth > 64)
            {
                return;
            }

            Matrix3D world = visual.Transform is { } t ? t.Value * parent : parent;
            if (visual.Content is not null)
            {
                CollectLights(visual.Content, world, depth);
            }

            foreach (Visual3DResource child in visual.Children)
            {
                CollectLights(child, world, depth + 1);
            }
        }

        private void CollectLights(Model3DResource model, Matrix3D parent, int depth)
        {
            if (depth > 64)
            {
                return;
            }

            Matrix3D world = model.Transform is { } t ? t.Value * parent : parent;
            switch (model)
            {
                case Model3DGroupResource group:
                    foreach (Model3DResource child in group.Children)
                    {
                        if (child != group)
                        {
                            CollectLights(child, world, depth + 1);
                        }
                    }

                    break;

                case LightResource light:
                {
                    light.Update();
                    Vector3D color = Srgb(light.Color);
                    Matrix3D worldView = world * _view;
                    switch (light.Kind)
                    {
                        case LightKind.Ambient:
                            _ambient += color;
                            break;

                        case LightKind.Directional:
                        {
                            Vector3D inverse = -worldView.Transform(light.Direction);
                            if (Normalize(ref inverse))
                            {
                                _lights.Add(new Light { Kind = LightKind.Directional, Color = color, InverseDirection = inverse });
                            }

                            break;
                        }

                        case LightKind.Point:
                        case LightKind.Spot:
                        {
                            // Range and attenuation scale with a uniform scale of the transform (CMILLightPoint::Transform).
                            double scale = Math.Cbrt(Math.Abs(Determinant3(worldView)));
                            if (!(scale > 0) || !double.IsFinite(scale))
                            {
                                break;
                            }

                            double range = Math.Max(Math.Min(light.Range, Math.Sqrt(float.MaxValue)), 0);
                            var l = new Light
                            {
                                Kind = light.Kind,
                                Color = color,
                                Position = worldView.Transform(light.Position),
                                Range = range * scale,
                                A0 = light.ConstantAttenuation,
                                A1 = light.LinearAttenuation / scale,
                                A2 = light.QuadraticAttenuation / (scale * scale),
                            };
                            if (l.A0 < 0 || l.A1 < 0 || l.A2 < 0 || !double.IsFinite(l.A0 + l.A1 + l.A2))
                            {
                                break;
                            }

                            if (light.Kind == LightKind.Spot)
                            {
                                Vector3D inverse = -worldView.Transform(light.Direction);
                                if (!Normalize(ref inverse))
                                {
                                    break;
                                }

                                l.InverseDirection = inverse;
                                double phi = Math.Clamp(light.OuterConeAngle * Math.PI / 180, 0, Math.PI);
                                double theta = Math.Clamp(light.InnerConeAngle * Math.PI / 180, 0, phi);
                                l.CosTheta = Math.Cos(0.5 * theta);
                                l.CosPhi = Math.Cos(0.5 * phi);
                            }

                            _lights.Add(l);
                            break;
                        }
                    }

                    break;
                }
            }
        }

        private static double Determinant3(Matrix3D m) =>
            (m.M11 * ((m.M22 * m.M33) - (m.M23 * m.M32))) - (m.M12 * ((m.M21 * m.M33) - (m.M23 * m.M31))) + (m.M13 * ((m.M21 * m.M32) - (m.M22 * m.M31)));

        private static bool Normalize(ref Vector3D v)
        {
            double length = v.Length;
            if (!(length > 0) || !double.IsFinite(length))
            {
                return false;
            }

            v /= length;
            return true;
        }

        /// <summary>An scRGB color as the sRGB floats milcore lights with (Convert_MilColorF_scRGB_To_MilColorF_sRGB).</summary>
        private static Vector3D Srgb(MilColorF c) => new(ToSrgb(c.r), ToSrgb(c.g), ToSrgb(c.b));

        private static double ToSrgb(float value) => value <= 0 ? 0 : value >= 1 ? 1 : ColorConversion.LinearToSrgb(value);

        // ---- Models ----

        private void RenderVisual3D(Visual3DResource visual, Matrix3D parent, int depth)
        {
            if (depth > 64)
            {
                return;
            }

            Matrix3D world = visual.Transform is { } t ? t.Value * parent : parent;
            if (visual.Content is not null)
            {
                RenderModel(visual.Content, world, depth);
            }

            foreach (Visual3DResource child in visual.Children)
            {
                RenderVisual3D(child, world, depth + 1);
            }
        }

        private void RenderModel(Model3DResource model, Matrix3D parent, int depth)
        {
            if (depth > 64)
            {
                return;
            }

            Matrix3D world = model.Transform is { } t ? t.Value * parent : parent;
            switch (model)
            {
                case Model3DGroupResource group:
                    foreach (Model3DResource child in group.Children)
                    {
                        if (child != group)
                        {
                            RenderModel(child, world, depth + 1);
                        }
                    }

                    break;

                case GeometryModel3DResource geometryModel when geometryModel.Geometry is { } mesh:
                    RenderMesh(mesh, geometryModel.Material, geometryModel.BackMaterial, world);
                    break;
            }
        }

        /// <summary>A vertex in camera space with its lighting inputs.</summary>
        private struct Vertex
        {
            internal Point3D View { get; set; }
            internal Vector3D Normal { get; set; }
            internal double U { get; set; }
            internal double V { get; set; }
        }

        private void RenderMesh(MeshGeometry3DResource mesh, MaterialResource front, MaterialResource back, Matrix3D world)
        {
            bool drawFront = front?.ShouldRender() == true, drawBack = back?.ShouldRender() == true;
            MilPoint3F[] positions = mesh.Positions;
            if ((!drawFront && !drawBack) || positions.Length == 0)
            {
                return;
            }

            // Triangles: the indices, or consecutive positions without them; a mesh with an invalid index draws nothing.
            int[] indices = mesh.Indices;
            if (indices.Length == 0)
            {
                indices = new int[positions.Length - (positions.Length % 3)];
                for (int i = 0; i < indices.Length; i++)
                {
                    indices[i] = i;
                }
            }

            int triangleCount = indices.Length / 3;
            foreach (int index in indices)
            {
                if ((uint)index >= (uint)positions.Length)
                {
                    return;
                }
            }

            Vector3D[] normals = Normals(mesh, indices, triangleCount);
            Matrix3D worldView = world * _view;
            Matrix3D normalMatrix = worldView;
            normalMatrix.OffsetX = normalMatrix.OffsetY = normalMatrix.OffsetZ = 0;
            if (!normalMatrix.HasInverse)
            {
                return;
            }

            normalMatrix.Invert();
            Point[] uv = mesh.TextureCoordinates.Length == positions.Length ? mesh.TextureCoordinates : null;
            var vertices = new Vertex[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                MilPoint3F p = positions[i];
                vertices[i].View = worldView.Transform(new Point3D(p.X, p.Y, p.Z));

                // Normals transform by the inverse transpose (row vectors: n * (M^-1)^T).
                Vector3D n = normals[i];
                var tn = new Vector3D(
                    (n.X * normalMatrix.M11) + (n.Y * normalMatrix.M12) + (n.Z * normalMatrix.M13),
                    (n.X * normalMatrix.M21) + (n.Y * normalMatrix.M22) + (n.Z * normalMatrix.M23),
                    (n.X * normalMatrix.M31) + (n.Y * normalMatrix.M32) + (n.Z * normalMatrix.M33));
                Normalize(ref tn);
                vertices[i].Normal = tn;
                if (uv is not null)
                {
                    vertices[i].U = uv[i].X;
                    vertices[i].V = uv[i].Y;
                }
            }

            // The texture coordinates' bounding box: brushes are realized over it (milcore's 3D brush context).
            Rect uvBounds = Rect.Empty;
            if (uv is not null)
            {
                foreach (Point p in uv)
                {
                    uvBounds.Union(p);
                }
            }

            if (uvBounds.IsEmpty)
            {
                uvBounds = new Rect(0, 0, 1, 1);
            }

            bool mirrored = Determinant3(world) < 0;
            Rect screenBounds = ScreenBounds(vertices, worldView);
            if (drawBack)
            {
                RenderMaterial(back, vertices, indices, triangleCount, uvBounds, screenBounds, backFaces: true, mirrored);
            }

            if (drawFront)
            {
                RenderMaterial(front, vertices, indices, triangleCount, uvBounds, screenBounds, backFaces: false, mirrored);
            }
        }

        /// <summary>The mesh's normals, or (without one per position) the face normals averaged per vertex (CMILMesh3D::CalculateNormals).</summary>
        private static Vector3D[] Normals(MeshGeometry3DResource mesh, int[] indices, int triangleCount)
        {
            MilPoint3F[] positions = mesh.Positions;
            var normals = new Vector3D[positions.Length];
            if (mesh.Normals.Length == positions.Length)
            {
                for (int i = 0; i < normals.Length; i++)
                {
                    normals[i] = new Vector3D(mesh.Normals[i].X, mesh.Normals[i].Y, mesh.Normals[i].Z);
                }

                return normals;
            }

            for (int t = 0; t < triangleCount; t++)
            {
                int i0 = indices[t * 3], i1 = indices[(t * 3) + 1], i2 = indices[(t * 3) + 2];
                Vector3D p0 = Media3DValues.Vector(positions[i0]), p1 = Media3DValues.Vector(positions[i1]), p2 = Media3DValues.Vector(positions[i2]);
                Vector3D n = Vector3D.CrossProduct(p0 - p1, p0 - p2);
                Normalize(ref n);
                normals[i0] += n;
                normals[i1] += n;
                normals[i2] += n;
            }

            for (int i = 0; i < normals.Length; i++)
            {
                Normalize(ref normals[i]);
            }

            return normals;
        }

        /// <summary>The device bounds of the mesh's vertices in front of the camera (to size brush textures).</summary>
        private Rect ScreenBounds(Vertex[] vertices, Matrix3D worldView)
        {
            Rect bounds = Rect.Empty;
            foreach (Vertex v in vertices)
            {
                Point4D clip = new Point4D(v.View.X, v.View.Y, v.View.Z, 1) * _projection;
                if (clip.W > 1e-6)
                {
                    bounds.Union(ToLayer(clip));
                }
            }

            return bounds;
        }

        private Point ToLayer(Point4D clip)
        {
            double x = clip.X / clip.W, y = clip.Y / clip.W;
            var p = new Point(_viewport.X + ((x + 1) * _viewport.Width / 2), _viewport.Y + ((1 - y) * _viewport.Height / 2));
            return _toLayer.Transform(p);
        }

        // ---- Materials ----

        private enum Blend
        {
            Over,
            Add,
        }

        /// <summary>A brush realized as a texture over the texture coordinates' bounding box.</summary>
        private sealed class Texture
        {
            internal uint[] Texels { get; set; }
            internal int Width { get; set; }
            internal int Height { get; set; }
            internal Rect Bounds { get; set; }
        }

        private void RenderMaterial(MaterialResource material, Vertex[] vertices, int[] indices, int triangleCount, Rect uvBounds, Rect screenBounds, bool backFaces, bool mirrored)
        {
            var passes = new List<MaterialResource>();
            material.Flatten(passes);
            if (passes.Count == 0)
            {
                return;
            }

            // Per-vertex light sums (the material colors multiply them per pass); back faces light with the reflected normal.
            double normalScale = backFaces ? -1 : 1;
            var diffuseSums = new Vector3D[vertices.Length];
            var specularSums = new Dictionary<double, Vector3D[]>();
            for (int i = 0; i < vertices.Length; i++)
            {
                diffuseSums[i] = DiffuseSum(vertices[i], normalScale);
            }

            foreach (MaterialResource pass in passes)
            {
                Texture texture = Realize(pass.Brush, uvBounds, screenBounds);
                if (texture is null)
                {
                    continue;
                }

                var colors = new (float R, float G, float B, float A)[vertices.Length];
                Blend blend = Blend.Add;
                switch (pass.Kind)
                {
                    case MaterialKind.Diffuse:
                    {
                        blend = Blend.Over;
                        (double r, double g, double b, double a) diffuse = Premultiplied(pass.Color);
                        (double r, double g, double b, double a) ambient = Premultiplied(pass.AmbientColor);
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            Vector3D sum = diffuseSums[i];
                            colors[i] = (
                                Quantize((sum.X * diffuse.r) + (_ambient.X * ambient.r)),
                                Quantize((sum.Y * diffuse.g) + (_ambient.Y * ambient.g)),
                                Quantize((sum.Z * diffuse.b) + (_ambient.Z * ambient.b)),
                                Quantize(diffuse.a));
                        }

                        break;
                    }

                    case MaterialKind.Specular:
                    {
                        (double r, double g, double b, double a) specular = Premultiplied(pass.Color);
                        if (!specularSums.TryGetValue(pass.SpecularPower, out Vector3D[] sums))
                        {
                            sums = new Vector3D[vertices.Length];
                            for (int i = 0; i < vertices.Length; i++)
                            {
                                sums[i] = SpecularSum(vertices[i], normalScale, pass.SpecularPower);
                            }

                            specularSums[pass.SpecularPower] = sums;
                        }

                        for (int i = 0; i < vertices.Length; i++)
                        {
                            colors[i] = (Quantize(sums[i].X * specular.r), Quantize(sums[i].Y * specular.g), Quantize(sums[i].Z * specular.b), 0);
                        }

                        break;
                    }

                    case MaterialKind.Emissive:
                    {
                        (double r, double g, double b, double a) emissive = Premultiplied(pass.Color);
                        var color = (Quantize(emissive.r), Quantize(emissive.g), Quantize(emissive.b), 0f);
                        Array.Fill(colors, color);
                        break;
                    }
                }

                for (int t = 0; t < triangleCount; t++)
                {
                    DrawTriangle(vertices, colors, indices[t * 3], indices[(t * 3) + 1], indices[(t * 3) + 2], texture, blend, backFaces, mirrored);
                }
            }
        }

        /// <summary>A material color: scRGB to sRGB, premultiplied by its alpha (CMILLightData::SetMaterial*Color).</summary>
        private static (double R, double G, double B, double A) Premultiplied(MilColorF c)
        {
            double a = Math.Clamp(c.a, 0, 1);
            return (ToSrgb(c.r) * a, ToSrgb(c.g) * a, ToSrgb(c.b) * a, a);
        }

        /// <summary>A lit color channel as a D3DCOLOR byte (clamped), back as a float.</summary>
        private static float Quantize(double value) => (float)(Math.Round(Math.Clamp(value, 0, 1) * 255) / 255);

        private Vector3D DiffuseSum(in Vertex vertex, double normalScale)
        {
            Vector3D sum = default;
            Vector3D n = vertex.Normal;
            foreach (Light light in _lights)
            {
                if (light.Kind == LightKind.Directional)
                {
                    double nDotL = Vector3D.DotProduct(n, light.InverseDirection) * normalScale;
                    if (nDotL > 0)
                    {
                        sum += light.Color * nDotL;
                    }

                    continue;
                }

                if (PointContribution(light, vertex, normalScale, out Vector3D _, out double factor, out double nDotL2))
                {
                    sum += light.Color * (nDotL2 * factor);
                }
            }

            return sum;
        }

        private Vector3D SpecularSum(in Vertex vertex, double normalScale, double power)
        {
            Vector3D sum = default;
            Vector3D n = vertex.Normal;
            var toCamera = new Vector3D(-vertex.View.X, -vertex.View.Y, -vertex.View.Z);
            Normalize(ref toCamera);
            foreach (Light light in _lights)
            {
                Vector3D l;
                double factor = 1;
                if (light.Kind == LightKind.Directional)
                {
                    l = light.InverseDirection;
                    if (!(Vector3D.DotProduct(n, l) * normalScale > 0))
                    {
                        continue;
                    }
                }
                else if (!PointContribution(light, vertex, normalScale, out l, out factor, out _))
                {
                    continue;
                }

                Vector3D h = toCamera + l;
                Normalize(ref h);
                double nDotH = Vector3D.DotProduct(n, h) * normalScale;
                if (nDotH > 0)
                {
                    sum += light.Color * ((float)Math.Pow(nDotH, power) * factor);
                }
            }

            return sum;
        }

        /// <summary>A point or spot light at a vertex: direction to the light, attenuation times spot factor, N.L (false when unlit).</summary>
        private static bool PointContribution(Light light, in Vertex vertex, double normalScale, out Vector3D toLight, out double factor, out double nDotL)
        {
            toLight = light.Position - vertex.View;
            factor = 0;
            nDotL = 0;
            double distance = toLight.Length;
            if (!(distance > 0))
            {
                return false;
            }

            toLight /= distance;
            nDotL = Vector3D.DotProduct(vertex.Normal, toLight) * normalScale;
            if (!(nDotL > 0) || distance > light.Range)
            {
                return false;
            }

            double attenuation = 1 / Math.Max(light.A0 + (light.A1 * distance) + (light.A2 * distance * distance), 1);
            double spot = 1;
            if (light.Kind == LightKind.Spot)
            {
                double rho = Vector3D.DotProduct(toLight, light.InverseDirection);
                spot = rho > light.CosTheta ? 1 : rho <= light.CosPhi ? 0 : (rho - light.CosPhi) / (light.CosTheta - light.CosPhi);
            }

            factor = attenuation * spot;
            return true;
        }

        /// <summary>Renders a brush into a texture over the texture coordinates' bounding box, sized by the mesh's projection.</summary>
        private Texture Realize(BrushResource brush, Rect uvBounds, Rect screenBounds)
        {
            if (brush is null)
            {
                return null;
            }

            if (brush is SolidColorBrushResource)
            {
                return new Texture { Texels = _walker.RenderBrushToTexels(brush, 1, 1), Width = 1, Height = 1, Bounds = new Rect(0, 0, 1, 1) };
            }

            int width = 1, height = 1;
            if (!screenBounds.IsEmpty)
            {
                width = (int)Math.Clamp(Math.Ceiling(screenBounds.Width), 1, MaxTextureSize);
                height = (int)Math.Clamp(Math.Ceiling(screenBounds.Height), 1, MaxTextureSize);
            }

            // An image is used at its own resolution (milcore samples the bitmap itself, magnified or reduced bilinearly).
            if (brush is ImageBrushResource image && image.ImageSize is { IsEmpty: false } imageSize)
            {
                width = (int)Math.Clamp(Math.Ceiling(imageSize.Width), 1, MaxTextureSize);
                height = (int)Math.Clamp(Math.Ceiling(imageSize.Height), 1, MaxTextureSize);
            }

            Rect bounds = uvBounds;
            if (!(bounds.Width > 0) || !(bounds.Height > 0))
            {
                // Degenerate texture coordinates: the brush's color at that point (one texel of a small realization).
                bounds = new Rect(bounds.X - 0.5, bounds.Y - 0.5, 1, 1);
                width = height = 1;
            }

            return new Texture { Texels = _walker.RenderBrushToTexels(brush, width, height, bounds), Width = width, Height = height, Bounds = bounds };
        }

        // ---- Rasterization ----

        /// <summary>A clipped vertex: homogeneous position, camera-space depth, color and texture coordinates.</summary>
        private struct ClipVertex
        {
            internal double X { get; set; }
            internal double Y { get; set; }
            internal double Z { get; set; }
            internal double W { get; set; }
            internal double ViewZ { get; set; }
            internal double R { get; set; }
            internal double G { get; set; }
            internal double B { get; set; }
            internal double A { get; set; }
            internal double U { get; set; }
            internal double V { get; set; }

            internal static ClipVertex Lerp(in ClipVertex a, in ClipVertex b, double t) => new()
            {
                X = a.X + ((b.X - a.X) * t),
                Y = a.Y + ((b.Y - a.Y) * t),
                Z = a.Z + ((b.Z - a.Z) * t),
                W = a.W + ((b.W - a.W) * t),
                ViewZ = a.ViewZ + ((b.ViewZ - a.ViewZ) * t),
                R = a.R + ((b.R - a.R) * t),
                G = a.G + ((b.G - a.G) * t),
                B = a.B + ((b.B - a.B) * t),
                A = a.A + ((b.A - a.A) * t),
                U = a.U + ((b.U - a.U) * t),
                V = a.V + ((b.V - a.V) * t),
            };
        }

        private ClipVertex ToClip(in Vertex v, (float R, float G, float B, float A) color)
        {
            Point4D clip = new Point4D(v.View.X, v.View.Y, v.View.Z, 1) * _projection;
            return new ClipVertex
            {
                X = clip.X,
                Y = clip.Y,
                Z = clip.Z,
                W = clip.W,
                ViewZ = v.View.Z,
                R = color.R,
                G = color.G,
                B = color.B,
                A = color.A,
                U = v.U,
                V = v.V,
            };
        }

        /// <summary>Signed distances to the clipping planes (inside when >= 0).</summary>
        private double Plane(int plane, in ClipVertex v)
        {
            switch (plane)
            {
                case 0:
                    return v.W - 1e-7;
                case 1:
                    // Near plane: camera-space distance (projection cameras), or z >= 0 (matrix cameras, Direct3D's clip space).
                    return _camera is MatrixCameraResource ? v.Z : -v.ViewZ - _camera.NearPlane;
                default:
                    return _camera is MatrixCameraResource ? v.W - v.Z : _camera.FarPlane + v.ViewZ;
            }
        }

        private void DrawTriangle(Vertex[] vertices, (float R, float G, float B, float A)[] colors, int i0, int i1, int i2, Texture texture, Blend blend, bool backFaces, bool mirrored)
        {
            Span<ClipVertex> polygon = stackalloc ClipVertex[9];
            Span<ClipVertex> scratch = stackalloc ClipVertex[9];
            polygon[0] = ToClip(vertices[i0], colors[i0]);
            polygon[1] = ToClip(vertices[i1], colors[i1]);
            polygon[2] = ToClip(vertices[i2], colors[i2]);
            int count = 3;
            for (int plane = 0; plane < 3 && count >= 3; plane++)
            {
                if (plane == 2 && _camera is not MatrixCameraResource && double.IsPositiveInfinity(_camera.FarPlane))
                {
                    continue;
                }

                int n = 0;
                for (int i = 0; i < count; i++)
                {
                    ref ClipVertex a = ref polygon[i];
                    ref ClipVertex b = ref polygon[(i + 1) % count];
                    double da = Plane(plane, a), db = Plane(plane, b);
                    if (da >= 0)
                    {
                        scratch[n++] = a;
                    }

                    if ((da >= 0) != (db >= 0) && n < scratch.Length)
                    {
                        scratch[n++] = ClipVertex.Lerp(a, b, da / (da - db));
                    }
                }

                scratch[..n].CopyTo(polygon);
                count = n;
            }

            if (count < 3)
            {
                return;
            }

            // Screen positions (layer pixels).
            Span<double> sx = stackalloc double[count];
            Span<double> sy = stackalloc double[count];
            for (int i = 0; i < count; i++)
            {
                Point p = ToLayer(new Point4D(polygon[i].X, polygon[i].Y, polygon[i].Z, polygon[i].W));
                sx[i] = p.X;
                sy[i] = p.Y;
            }

            // Facing: front faces wind counterclockwise in normalized device coordinates (y up), clockwise in pixels
            // (y down, a negative shoelace area); a mirroring world or 2D transform flips it, as milcore flips the cull mode.
            double area = 0;
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                area += (sx[i] * sy[j]) - (sx[j] * sy[i]);
            }

            bool front = (area < 0) ^ mirrored ^ _mirrored2D;
            if (area == 0 || front == backFaces)
            {
                return;
            }

            for (int i = 1; i + 1 < count; i++)
            {
                Rasterize(polygon[0], polygon[i], polygon[i + 1], sx[0], sy[0], sx[i], sy[i], sx[i + 1], sy[i + 1], texture, blend);
            }
        }

        private void Rasterize(in ClipVertex a, in ClipVertex b, in ClipVertex c, double ax, double ay, double bx, double by, double cx, double cy, Texture texture, Blend blend)
        {
            double area = ((bx - ax) * (cy - ay)) - ((cx - ax) * (by - ay));
            if (area == 0 || !double.IsFinite(area))
            {
                return;
            }

            // Orient counterclockwise in pixel space (positive area) for the edge functions.
            if (area < 0)
            {
                Rasterize(a, c, b, ax, ay, cx, cy, bx, by, texture, blend);
                return;
            }

            int w = _layer.Width, h = _layer.Height;
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)) - 0.5));
            int maxX = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx)) - 0.5));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)) - 0.5));
            int maxY = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy)) - 0.5));
            if (minX > maxX || minY > maxY)
            {
                return;
            }

            // Perspective-correct interpolation: attributes over w and 1/w are linear in screen space. With
            // multisampling, coverage and depth are per sample and the color is computed once per pixel, at its center.
            double iwa = 1 / a.W, iwb = 1 / b.W, iwc = 1 / c.W;
            int samples = _samples;
            uint[] colors = _colors;
            Span<uint> texels = _layer.Texels;
            Span<float> sampleDepth = stackalloc float[samples];
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int pixel = (y * w) + x;
                    int covered = 0;
                    for (int s = 0; s < samples; s++)
                    {
                        double px = x + s_sampleX[samples][s], py = y + s_sampleY[samples][s];
                        double e0 = Edge(bx, by, cx, cy, px, py), e1 = Edge(cx, cy, ax, ay, px, py), e2 = Edge(ax, ay, bx, by, px, py);
                        if (!Inside(e0, bx, by, cx, cy) || !Inside(e1, cx, cy, ax, ay) || !Inside(e2, ax, ay, bx, by))
                        {
                            continue;
                        }

                        double k0 = e0 / area * iwa, k1 = e1 / area * iwb, k2 = e2 / area * iwc;
                        double sum = k0 + k1 + k2;
                        if (!(sum > 0))
                        {
                            continue;
                        }

                        float depth = (float)(-((k0 * a.ViewZ) + (k1 * b.ViewZ) + (k2 * c.ViewZ)) / sum);
                        if (depth <= _depth[(pixel * samples) + s])
                        {
                            sampleDepth[s] = depth;
                            covered |= 1 << s;
                        }
                    }

                    if (covered == 0)
                    {
                        continue;
                    }

                    double cxp = x + 0.5, cyp = y + 0.5;
                    double w0 = Edge(bx, by, cx, cy, cxp, cyp), w1 = Edge(cx, cy, ax, ay, cxp, cyp), w2 = Edge(ax, ay, bx, by, cxp, cyp);
                    double l0 = w0 / area * iwa, l1 = w1 / area * iwb, l2 = w2 / area * iwc;
                    double inverseW = l0 + l1 + l2;
                    if (!(inverseW > 0))
                    {
                        continue;
                    }

                    l0 /= inverseW;
                    l1 /= inverseW;
                    l2 /= inverseW;
                    double u = (l0 * a.U) + (l1 * b.U) + (l2 * c.U), v = (l0 * a.V) + (l1 * b.V) + (l2 * c.V);
                    (double tr, double tg, double tb, double ta) = Sample(texture, u, v);
                    double r = tr * ((l0 * a.R) + (l1 * b.R) + (l2 * c.R));
                    double g = tg * ((l0 * a.G) + (l1 * b.G) + (l2 * c.G));
                    double bl = tb * ((l0 * a.B) + (l1 * b.B) + (l2 * c.B));
                    double al = ta * ((l0 * a.A) + (l1 * b.A) + (l2 * c.A));
                    for (int s = 0; s < samples; s++)
                    {
                        if ((covered & (1 << s)) == 0)
                        {
                            continue;
                        }

                        int index = (pixel * samples) + s;
                        _depth[index] = sampleDepth[s];
                        if (samples == 1)
                        {
                            texels[pixel] = Compose(texels[pixel], r, g, bl, al, blend);
                        }
                        else
                        {
                            colors[index] = Compose(colors[index], r, g, bl, al, blend);
                        }
                    }
                }
            }
        }

        /// <summary>Averages the samples of each pixel into the layer (multisampling only).</summary>
        private void Resolve()
        {
            if (_samples == 1)
            {
                return;
            }

            Span<uint> texels = _layer.Texels;
            for (int pixel = 0; pixel < texels.Length; pixel++)
            {
                uint a = 0, r = 0, g = 0, b = 0;
                for (int s = 0; s < _samples; s++)
                {
                    uint c = _colors[(pixel * _samples) + s];
                    a += c >> 24;
                    r += (c >> 16) & 0xFF;
                    g += (c >> 8) & 0xFF;
                    b += c & 0xFF;
                }

                uint half = (uint)_samples / 2;
                texels[pixel] = (((a + half) / (uint)_samples) << 24) | (((r + half) / (uint)_samples) << 16) | (((g + half) / (uint)_samples) << 8) | ((b + half) / (uint)_samples);
            }
        }

        private static double Edge(double x0, double y0, double x1, double y1, double px, double py) => ((x1 - x0) * (py - y0)) - ((y1 - y0) * (px - x0));

        /// <summary>The top-left rule: a pixel center on an edge belongs to the triangle on a top or left edge only.</summary>
        private static bool Inside(double value, double x0, double y0, double x1, double y1)
        {
            if (value > 0)
            {
                return true;
            }

            if (value < 0)
            {
                return false;
            }

            double dy = y1 - y0, dx = x1 - x0;
            return dy < 0 || (dy == 0 && dx > 0);
        }

        /// <summary>Bilinear sampling of a premultiplied texture at texture coordinates (clamped to the edges).</summary>
        private static (double R, double G, double B, double A) Sample(Texture texture, double u, double v)
        {
            uint[] t = texture.Texels;
            int w = texture.Width, h = texture.Height;
            if (w == 1 && h == 1)
            {
                return Channels(t[0]);
            }

            double fx = ((u - texture.Bounds.X) / texture.Bounds.Width * w) - 0.5;
            double fy = ((v - texture.Bounds.Y) / texture.Bounds.Height * h) - 0.5;
            if (!double.IsFinite(fx) || !double.IsFinite(fy))
            {
                return default;
            }

            fx = Math.Clamp(fx, 0, w - 1);
            fy = Math.Clamp(fy, 0, h - 1);
            int x0 = (int)fx, y0 = (int)fy;
            int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
            double ax = fx - x0, ay = fy - y0;
            var c00 = Channels(t[(y0 * w) + x0]);
            var c10 = Channels(t[(y0 * w) + x1]);
            var c01 = Channels(t[(y1 * w) + x0]);
            var c11 = Channels(t[(y1 * w) + x1]);
            static double L(double p00, double p10, double p01, double p11, double ax, double ay) =>
                ((1 - ay) * (p00 + ((p10 - p00) * ax))) + (ay * (p01 + ((p11 - p01) * ax)));
            return (L(c00.R, c10.R, c01.R, c11.R, ax, ay), L(c00.G, c10.G, c01.G, c11.G, ax, ay), L(c00.B, c10.B, c01.B, c11.B, ax, ay), L(c00.A, c10.A, c01.A, c11.A, ax, ay));
        }

        private static (double R, double G, double B, double A) Channels(uint c) =>
            (((c >> 16) & 0xFF) / 255.0, ((c >> 8) & 0xFF) / 255.0, (c & 0xFF) / 255.0, (c >> 24) / 255.0);

        /// <summary>Blends a premultiplied color into a texel: over (diffuse) or added (specular, emissive), saturating.</summary>
        private static uint Compose(uint destination, double r, double g, double b, double a, Blend blend)
        {
            (double dr, double dg, double db, double da) = Channels(destination);
            if (blend == Blend.Over)
            {
                double inverse = 1 - a;
                r += dr * inverse;
                g += dg * inverse;
                b += db * inverse;
                a += da * inverse;
            }
            else
            {
                r += dr;
                g += dg;
                b += db;
                a += da;
            }

            static uint B(double v) => (uint)Math.Round(Math.Clamp(v, 0, 1) * 255);
            return (B(a) << 24) | (B(r) << 16) | (B(g) << 8) | B(b);
        }
    }
}
