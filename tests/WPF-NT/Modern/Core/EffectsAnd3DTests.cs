// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// ShaderEffect (pixel shader bytecode run by the managed interpreter) and Viewport3D (software 3D rasterizer):
/// docs/ROADMAP.md wave 3 "Effects and 3D", PLAN 4.7 and 4.8.
/// </summary>
public sealed class EffectsAnd3DTests : ModernTest
{
    // ---- Hand-assembled ps_2_0 shaders (D3D9 tokens) ----

    private const uint Version20 = 0xFFFF0200;
    private const uint End = 0x0000FFFF;
    private const uint DclT0 = 0x0200001F;  // dcl, 2 tokens follow
    private const uint DclUsage = 0x80000000;
    private const uint T0xy = 0xB0030000;  // t0.xy (destination)
    private const uint Sampler2D = 0x90000000; // dcl_2d
    private const uint S0Dst = 0xA00F0800;
    private const uint S1Dst = 0xA00F0801;
    private const uint R0 = 0x800F0000;    // r0 (destination, .xyzw)
    private const uint R1 = 0x800F0001;
    private const uint R0Src = 0x80E40000; // r0 (source, .xyzw)
    private const uint R1Src = 0x80E40001;
    private const uint T0Src = 0xB0E40000;
    private const uint S0Src = 0xA0E40800;
    private const uint S1Src = 0xA0E40801;
    private const uint C0Src = 0xA0E40000;
    private const uint OC0 = 0x800F0800;
    private const uint Texld = 0x03000042;
    private const uint Mul = 0x03000005;
    private const uint Mov = 0x02000001;

    /// <summary>texld r0, t0, s0; mul r0, r0, c0; mov oC0, r0: the input tinted by c0.</summary>
    private static readonly uint[] TintShader =
    {
        Version20,
        DclT0, DclUsage, T0xy,
        DclT0, Sampler2D, S0Dst,
        Texld, R0, T0Src, S0Src,
        Mul, R0, R0Src, C0Src,
        Mov, OC0, R0Src,
        End,
    };

    /// <summary>The product of the input (s0) and a second brush (s1).</summary>
    private static readonly uint[] MultiplyShader =
    {
        Version20,
        DclT0, DclUsage, T0xy,
        DclT0, Sampler2D, S0Dst,
        DclT0, Sampler2D, S1Dst,
        Texld, R0, T0Src, S0Src,
        Texld, R1, T0Src, S1Src,
        Mul, R0, R0Src, R1Src,
        Mov, OC0, R0Src,
        End,
    };

    /// <summary>mov oC0, c0: a constant color over the whole effect area (content and padding).</summary>
    private static readonly uint[] ConstantShader = { Version20, Mov, OC0, C0Src, End };

    private static byte[] Bytes(uint[] tokens)
    {
        var bytes = new byte[tokens.Length * 4];
        Buffer.BlockCopy(tokens, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>A shader effect with the input on s0, an optional second brush on s1 and a color in c0.</summary>
    private sealed class TestShader : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(TestShader), 0);

        public static readonly DependencyProperty Input2Property = RegisterPixelShaderSamplerProperty("Input2", typeof(TestShader), 1);

        public static readonly DependencyProperty C0Property =
            DependencyProperty.Register("C0", typeof(Color), typeof(TestShader), new UIPropertyMetadata(Colors.White, PixelShaderConstantCallback(0)));

        public TestShader(byte[] bytecode, Brush input2 = null)
        {
            var shader = new PixelShader();
            shader.SetStreamSource(new MemoryStream(bytecode));
            PixelShader = shader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(C0Property);
            if (input2 is not null)
            {
                SetValue(Input2Property, input2);
            }
        }

        public Color C0
        {
            get => (Color)GetValue(C0Property);
            set => SetValue(C0Property, value);
        }

        public double Padding
        {
            set => PaddingLeft = PaddingTop = PaddingRight = PaddingBottom = value;
        }

        public int DdxUvRegister
        {
            set => DdxUvDdyUvRegisterIndex = value;
        }

        protected override Freezable CreateInstanceCore() => new TestShader(Bytes(ConstantShader));
    }

    /// <summary>A shader compiled by fxc on the fidelity workflow's Windows runner (tests/WPF-NT/Fidelity/Scenes/Shaders).</summary>
    private static byte[] CorpusShader(string name) => File.ReadAllBytes(CorpusShaderPath(name));

    private static string CorpusShaderPath(string name) =>
        System.IO.Path.Combine(FindRepoRoot(), "tests", "WPF-NT", "Fidelity", "Scenes", "Shaders", name + ".ps");

    private static BitmapSource Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    /// <summary>The premultiplied pixel at (x, y): (A, R, G, B).</summary>
    private static (int A, int R, int G, int B) Pixel(BitmapSource bitmap, int x, int y)
    {
        var p = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return (p[3], p[2], p[1], p[0]);
    }

    private static void Close((int A, int R, int G, int B) expected, (int A, int R, int G, int B) actual, int tolerance = 2, string what = "pixel")
    {
        True(Math.Abs(expected.A - actual.A) <= tolerance && Math.Abs(expected.R - actual.R) <= tolerance
            && Math.Abs(expected.G - actual.G) <= tolerance && Math.Abs(expected.B - actual.B) <= tolerance,
            $"{what}: expected {expected}, got {actual}");
    }

    private static Canvas EffectScene(Effect effect, out Rectangle rectangle)
    {
        rectangle = new Rectangle { Width = 40, Height = 30, Fill = new SolidColorBrush(Color.FromRgb(200, 100, 50)), Effect = effect };
        Canvas.SetLeft(rectangle, 20);
        Canvas.SetTop(rectangle, 20);
        return new Canvas { Width = 80, Height = 70, Children = { rectangle } };
    }

    // ---- ShaderEffect ----

    /// <summary>The shader runs over the element's pixels: input times c0 (a dependency property of the effect).</summary>
    [Test]
    public void ShaderEffect_RunsThePixelShader_WithConstantRegisters()
    {
        var effect = new TestShader(Bytes(TintShader)) { C0 = Color.FromArgb(255, 255, 128, 0) };
        Canvas scene = EffectScene(effect, out _);
        BitmapSource bitmap = Render(scene, 80, 70);
        Close((255, 200, 50, 0), Pixel(bitmap, 30, 30), 2, "tinted content");
        Close((0, 0, 0, 0), Pixel(bitmap, 10, 10), 0, "outside the element");

        // Changing the constant re-renders with the new value.
        effect.C0 = Color.FromArgb(255, 0, 255, 255);
        bitmap = Render(scene, 80, 70);
        Close((255, 0, 100, 50), Pixel(bitmap, 30, 30), 2, "after the change");
    }

    /// <summary>A second sampler takes a brush (here a solid color): the shader multiplies the input by it.</summary>
    [Test]
    public void ShaderEffect_SecondSampler_TakesABrush()
    {
        // A one-pixel image of (0, 255, 128): samplers take image, visual or bitmap cache brushes.
        var color = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 128, 255, 0, 255 }, 4);
        var effect = new TestShader(Bytes(MultiplyShader), new ImageBrush(color));
        BitmapSource bitmap = Render(EffectScene(effect, out _), 80, 70);
        Close((255, 0, 100, 25), Pixel(bitmap, 30, 30), 2, "content times the brush");
    }

    /// <summary>The padding grows the effect's output area: a constant shader paints the padding too.</summary>
    [Test]
    public void ShaderEffect_Padding_GrowsTheOutput()
    {
        var effect = new TestShader(Bytes(ConstantShader)) { C0 = Color.FromArgb(255, 0, 0, 255), Padding = 10 };
        BitmapSource bitmap = Render(EffectScene(effect, out _), 80, 70);
        Close((255, 0, 0, 255), Pixel(bitmap, 30, 30), 1, "inside");
        Close((255, 0, 0, 255), Pixel(bitmap, 12, 12), 1, "in the padding");
        Close((0, 0, 0, 0), Pixel(bitmap, 5, 5), 0, "beyond the padding");
    }

    /// <summary>Bytecode that is not a pixel shader: the element is drawn without the effect, nothing throws.</summary>
    [Test]
    public void ShaderEffect_InvalidBytecode_DrawsTheContent()
    {
        var effect = new TestShader(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        BitmapSource bitmap = Render(EffectScene(effect, out _), 80, 70);
        Close((255, 200, 100, 50), Pixel(bitmap, 30, 30), 0, "the content");
    }

    /// <summary>The fxc-compiled corpus shaders: grayscale and invert of a known color.</summary>
    [Test]
    public void ShaderEffect_CompiledShaders_GrayscaleAndInvert()
    {
        BitmapSource gray = Render(EffectScene(new TestShader(CorpusShader("grayscale")), out _), 80, 70);
        int luminance = (int)Math.Round((0.299 * 200) + (0.587 * 100) + (0.114 * 50));
        Close((255, luminance, luminance, luminance), Pixel(gray, 30, 30), 2, "grayscale");

        BitmapSource inverted = Render(EffectScene(new TestShader(CorpusShader("invert")), out _), 80, 70);
        Close((255, 55, 155, 205), Pixel(inverted, 30, 30), 1, "inverted");
    }

    /// <summary>
    /// A ps_3_0 shader with a loop, a dynamic branch, tex2Dlod and the DdxUvDdyUv register (loopblur.fx): a horizontal
    /// box blur of radius c0.x pixels across a vertical edge.
    /// </summary>
    [Test]
    public void ShaderEffect_ShaderModel3_LoopAndBranch()
    {
        var effect = new LoopBlur(CorpusShader("loopblur")) { Radius = 2 };
        var grid = new Grid { Width = 40, Height = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new Rectangle { Fill = Brushes.Black };
        var right = new Rectangle { Fill = Brushes.White };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        grid.Effect = effect;
        BitmapSource bitmap = Render(new Canvas { Width = 40, Height = 10, Children = { grid } }, 40, 10);

        // Five samples (radius 2) around x: at x = 19 two of them are white (20 and 21), at x = 21 four.
        Close((255, 0, 0, 0), Pixel(bitmap, 10, 5), 1, "far left");
        Close((255, 102, 102, 102), Pixel(bitmap, 19, 5), 2, "left of the edge");
        Close((255, 204, 204, 204), Pixel(bitmap, 21, 5), 2, "right of the edge");
        Close((255, 255, 255, 255), Pixel(bitmap, 30, 5), 1, "far right");
    }

    /// <summary>
    /// The interpreter's speed: the ripple shader (24 instruction slots, sincos, a dependent bilinear texture read) over
    /// 512 x 512 pixels, timed after a warm-up; it prints the throughput and fails only when it is unusably slow.
    /// </summary>
    [Test]
    public void ShaderEffect_Interpreter_Throughput()
    {
        var effect = new TestShader(CorpusShader("ripple"));
        var image = new Rectangle
        {
            Width = 512,
            Height = 512,
            Fill = new LinearGradientBrush(Colors.Red, Colors.Blue, 45),
            Effect = effect,
        };
        var canvas = new Canvas { Width = 512, Height = 512, Children = { image } };
        Render(canvas, 512, 512);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        const int Frames = 3;
        for (int i = 0; i < Frames; i++)
        {
            Render(canvas, 512, 512);
        }

        double ms = watch.Elapsed.TotalMilliseconds / Frames;

        // The same scene with a one-instruction shader: the cost of everything but the interpreter's arithmetic.
        image.Effect = new TestShader(Bytes(ConstantShader));
        Render(canvas, 512, 512);
        watch.Restart();
        for (int i = 0; i < Frames; i++)
        {
            Render(canvas, 512, 512);
        }

        double baseMs = watch.Elapsed.TotalMilliseconds / Frames;
        Console.WriteLine(FormattableString.Invariant($"ShaderEffect ripple 512x512: {ms:F1} ms per frame; with a one-instruction shader {baseMs:F1} ms"));
        True(ms < 5000, $"{ms} ms per frame");
    }

    private sealed class LoopBlur : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LoopBlur), 0);

        public static readonly DependencyProperty RadiusProperty =
            DependencyProperty.Register("Radius", typeof(double), typeof(LoopBlur), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));

        public LoopBlur(byte[] bytecode)
        {
            var shader = new PixelShader();
            shader.SetStreamSource(new MemoryStream(bytecode));
            PixelShader = shader;
            DdxUvDdyUvRegisterIndex = 5;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(RadiusProperty);
        }

        public double Radius
        {
            get => (double)GetValue(RadiusProperty);
            set => SetValue(RadiusProperty, value);
        }
    }

    // ---- Viewport3D ----

    private static MeshGeometry3D Square(double z = 0, double size = 1) => new()
    {
        Positions = new Point3DCollection { new(-size, -size, z), new(size, -size, z), new(size, size, z), new(-size, size, z) },
        TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
        TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) },
    };

    private static Viewport3D Viewport(Camera camera, params Model3D[] models)
    {
        var group = new Model3DGroup();
        foreach (Model3D model in models)
        {
            group.Children.Add(model);
        }

        return new Viewport3D { Width = 100, Height = 100, Camera = camera, Children = { new ModelVisual3D { Content = group } } };
    }

    private static PerspectiveCamera Front(double distance = 5) => new(new Point3D(0, 0, distance), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 45);

    /// <summary>A square facing the camera with a diffuse material under white ambient light is drawn in the material color.</summary>
    [Test]
    public void Viewport3D_DrawsAMesh_WithAmbientLight()
    {
        Viewport3D viewport = Viewport(Front(), new AmbientLight(Colors.White), new GeometryModel3D(Square(), new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(200, 40, 40)))));
        BitmapSource bitmap = Render(viewport, 100, 100);
        Close((255, 200, 40, 40), Pixel(bitmap, 50, 50), 1, "the square's center");
        Close((0, 0, 0, 0), Pixel(bitmap, 5, 5), 0, "outside the square");

        // At distance 5 with a 45-degree horizontal field of view, the 2-unit square spans 2 / (2 * 5 * tan(22.5)) of the width.
        double half = 50 * 1 / (5 * Math.Tan(Math.PI / 8));
        Close((255, 200, 40, 40), Pixel(bitmap, (int)(50 + half - 2), 50), 1, "near the right edge");
        Close((0, 0, 0, 0), Pixel(bitmap, (int)(50 + half + 2), 50), 0, "past the right edge");
    }

    /// <summary>A directional light shading: N.L times the light color times the material color, plus ambient.</summary>
    [Test]
    public void Viewport3D_DirectionalLight_LambertShading()
    {
        // Light at 60 degrees from the normal: N.L = 0.5; gray light 0.5 (sRGB 128 ~ 0.502).
        var light = new DirectionalLight(Color.FromRgb(255, 255, 255), new Vector3D(0, -Math.Sin(Math.PI / 3), -Math.Cos(Math.PI / 3)));
        Viewport3D viewport = Viewport(Front(), light, new GeometryModel3D(Square(), new DiffuseMaterial(Brushes.White)));
        BitmapSource bitmap = Render(viewport, 100, 100);
        Close((255, 128, 128, 128), Pixel(bitmap, 50, 50), 2, "N.L = 0.5");
    }

    /// <summary>Back faces use the back material; without one they are not drawn.</summary>
    [Test]
    public void Viewport3D_BackMaterial_AndCulling()
    {
        var model = new GeometryModel3D(Square(), new DiffuseMaterial(Brushes.Red))
        {
            Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 180)),
        };
        BitmapSource culled = Render(Viewport(Front(), new AmbientLight(Colors.White), model), 100, 100);
        Close((0, 0, 0, 0), Pixel(culled, 50, 50), 0, "a back face without back material");

        var withBack = model.Clone();
        withBack.BackMaterial = new DiffuseMaterial(Brushes.Lime);
        BitmapSource back = Render(Viewport(Front(), new AmbientLight(Colors.White), withBack), 100, 100);
        Close((255, 0, 255, 0), Pixel(back, 50, 50), 1, "the back material");
    }

    /// <summary>The depth buffer: the nearer square wins whatever the drawing order.</summary>
    [Test]
    public void Viewport3D_DepthBuffer()
    {
        var near = new GeometryModel3D(Square(0.5, 0.5), new DiffuseMaterial(Brushes.Blue));
        var far = new GeometryModel3D(Square(-0.5), new DiffuseMaterial(Brushes.Red));
        BitmapSource bitmap = Render(Viewport(Front(), new AmbientLight(Colors.White), near, far), 100, 100);
        Close((255, 0, 0, 255), Pixel(bitmap, 50, 50), 1, "the near square in front");
        Close((255, 255, 0, 0), Pixel(bitmap, 50, 34), 1, "the far square around it");
    }

    /// <summary>Emissive materials add their color; specular highlights add to the diffuse color.</summary>
    [Test]
    public void Viewport3D_EmissiveAndSpecular_Add()
    {
        var material = new MaterialGroup { Children = { new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(100, 0, 0))), new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0, 0, 120))) } };
        BitmapSource bitmap = Render(Viewport(Front(), new AmbientLight(Colors.White), new GeometryModel3D(Square(), material)), 100, 100);
        Close((255, 100, 0, 120), Pixel(bitmap, 50, 50), 1, "diffuse plus emissive");

        // A light straight along the view: lighting is per vertex (Gouraud), so the square takes its corners' highlight,
        // where the half vector of the light and the direction to the camera, (-1, -1, 5) / sqrt(27), gives
        // N.H = 0.99056 and N.H^20 = 0.827 (211).
        var specular = new MaterialGroup { Children = { new DiffuseMaterial(Brushes.Black), new SpecularMaterial(Brushes.White, 20) } };
        BitmapSource shiny = Render(Viewport(Front(), new DirectionalLight(Colors.White, new Vector3D(0, 0, -1)), new GeometryModel3D(Square(), specular)), 100, 100);
        Close((255, 211, 211, 211), Pixel(shiny, 50, 50), 2, "the highlight");
        Close((255, 211, 211, 211), Pixel(shiny, 40, 60), 2, "the same off center");
    }

    /// <summary>An image brush is mapped through the texture coordinates (perspective-correct).</summary>
    [Test]
    public void Viewport3D_ImageBrushTexture()
    {
        // A 2x2 image: red, green / blue, white.
        var image = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[]
        {
            0, 0, 255, 255, 0, 255, 0, 255,
            255, 0, 0, 255, 255, 255, 255, 255,
        }, 8);
        var brush = new ImageBrush(image);
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        BitmapSource bitmap = Render(Viewport(Front(), new AmbientLight(Colors.White), new GeometryModel3D(Square(), new DiffuseMaterial(brush))), 100, 100);
        True(Pixel(bitmap, 40, 40).R > 200 && Pixel(bitmap, 40, 40).G < 60, $"top left is red: {Pixel(bitmap, 40, 40)}");
        True(Pixel(bitmap, 60, 40).G > 200 && Pixel(bitmap, 60, 40).R < 60, $"top right is green: {Pixel(bitmap, 60, 40)}");
        True(Pixel(bitmap, 40, 60).B > 200 && Pixel(bitmap, 40, 60).R < 60, $"bottom left is blue: {Pixel(bitmap, 40, 60)}");
    }

    /// <summary>Orthographic cameras: the square's size does not depend on the distance.</summary>
    [Test]
    public void Viewport3D_OrthographicCamera()
    {
        var camera = new OrthographicCamera(new Point3D(0, 0, 50), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 4);
        BitmapSource bitmap = Render(Viewport(camera, new AmbientLight(Colors.White), new GeometryModel3D(Square(), new DiffuseMaterial(Brushes.Red))), 100, 100);
        Close((255, 255, 0, 0), Pixel(bitmap, 26, 50), 1, "inside the left edge (x = 25)");
        Close((0, 0, 0, 0), Pixel(bitmap, 23, 50), 0, "outside the left edge");
    }

    /// <summary>
    /// Edges: aliased in a RenderTargetBitmap (milcore's software path renders 3D without multisampling), multisampled
    /// (4x) in a window, as WPF on the GPU.
    /// </summary>
    [Test]
    public void Viewport3D_Edges_AliasedInBitmaps_MultisampledInWindows()
    {
        GeometryModel3D Model() => new(Square(), new DiffuseMaterial(Brushes.Black))
        {
            Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), 20)),
        };

        static int Partial(Func<int, int, int> alpha)
        {
            int count = 0;
            for (int y = 10; y < 90; y++)
            {
                for (int x = 10; x < 90; x++)
                {
                    int a = alpha(x, y);
                    count += a > 20 && a < 235 ? 1 : 0;
                }
            }

            return count;
        }

        BitmapSource bitmap = Render(Viewport(Front(), new AmbientLight(Colors.White), Model()), 100, 100);
        Equal(0, Partial((x, y) => Pixel(bitmap, x, y).A));

        HeadlessWindow window = Host(new Canvas { Width = 100, Height = 100, Children = { Viewport(Front(), new AmbientLight(Colors.White), Model()) } }, 100, 100);
        int partial = Partial((x, y) => 255 - PixelAt(window, x, y).R);
        True(partial > 40, $"edge pixels partly covered in the window: {partial}");
    }

    /// <summary>
    /// Hit testing in 3D (managed, upstream): a point over the mesh hits its GeometryModel3D with the triangle and
    /// texture coordinates of the hit.
    /// </summary>
    [Test]
    public void Viewport3D_HitTest_ReturnsTheMesh()
    {
        var model = new GeometryModel3D(Square(), new DiffuseMaterial(Brushes.Red));
        Viewport3D viewport = Viewport(Front(), new AmbientLight(Colors.White), model);
        Host(new Canvas { Width = 100, Height = 100, Children = { viewport } }, 100, 100);

        RayMeshGeometry3DHitTestResult hit = null;
        VisualTreeHelper.HitTest(viewport, null, r =>
        {
            hit = r as RayMeshGeometry3DHitTestResult;
            return hit is null ? HitTestResultBehavior.Continue : HitTestResultBehavior.Stop;
        }, new PointHitTestParameters(new Point(60, 40)));
        True(hit is not null, "a 3D hit");
        True(ReferenceEquals(model, hit.ModelHit), "the model");
        Near(0, hit.PointHit.Z, 1e-6);
        True(hit.PointHit.X > 0 && hit.PointHit.Y > 0, $"upper right quadrant: {hit.PointHit}");

        // Rays in 3D (RayHitTestParameters) on the visual.
        var visual3D = (ModelVisual3D)viewport.Children[0];
        HitTestResult rayHit = null;
        VisualTreeHelper.HitTest(visual3D, null, r => { rayHit = r; return HitTestResultBehavior.Stop; }, new RayHitTestParameters(new Point3D(0.2, 0.3, 5), new Vector3D(0, 0, -1)));
        True(rayHit is RayMeshGeometry3DHitTestResult { DistanceToRayOrigin: > 4.99 and < 5.01 }, "a ray hits the square at distance 5");
    }

    /// <summary>Viewport2DVisual3D: a 2D element is drawn as the texture of a 3D mesh.</summary>
    [Test]
    public void Viewport2DVisual3D_DrawsTheVisualOnTheMesh()
    {
        var material = new DiffuseMaterial(Brushes.White);
        Viewport2DVisual3D.SetIsVisualHostMaterial(material, true);
        var host = new Viewport2DVisual3D
        {
            Geometry = Square(),
            Material = material,
            Visual = new Border { Width = 40, Height = 40, Background = Brushes.Red, Child = new Rectangle { Width = 20, Height = 20, Fill = Brushes.Blue } },
        };
        var viewport = new Viewport3D
        {
            Width = 100,
            Height = 100,
            Camera = Front(),
            Children = { new ModelVisual3D { Content = new AmbientLight(Colors.White) }, host },
        };
        HeadlessWindow window = Host(new Canvas { Width = 100, Height = 100, Children = { viewport } }, 100, 100);
        Color center = PixelAt(window, 50, 50), edge = PixelAt(window, 50, 34);
        True(center.B > 200 && center.R < 60, $"the blue rectangle at the center: {center}");
        True(edge.R > 200 && edge.B < 60, $"the red border around it: {edge}");
        Snapshot(window, "effects3d", "viewport2dvisual3d");
    }
}
