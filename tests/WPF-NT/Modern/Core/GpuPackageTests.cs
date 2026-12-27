// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

extern alias sdmgpu;

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;
using GpuAcceleration = sdmgpu::System.Drawing.GpuAcceleration;
using GpuMode = sdmgpu::System.Drawing.GpuMode;

namespace WpfNt.Modern.Tests;

/// <summary>
/// SDM's optional GPU package (docs/PERFORMANCE.md, "GPU package"): turned on, large blurs, shadows and rotated images go
/// through it, look the same, and partial and banded frames still equal a whole redraw.
/// </summary>
public sealed class GpuPackageTests : ModernTest
{
    private static readonly Type Engine = typeof(GpuAcceleration).Assembly.GetType("System.Drawing.Gpu.GpuEngine", throwOnError: true)!;
    private static readonly Type WindowTarget = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;

    private static long Completed => (long)Engine.GetProperty("Completed")!.GetValue(Engine.GetProperty("Instance")!.GetValue(null))!;

    private static T Get<T>(string name) => (T)WindowTarget.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static void Set(string name, object value) => WindowTarget.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);

    /// <summary>
    /// Runs a test with the package on: on its CPU form (<paramref name="gpu"/> false), or with every operation on the GPU,
    /// a software renderer included. False when the machine has neither (nothing ran). The package is off again after it.
    /// </summary>
    private static bool WithPackage(bool gpu, Action test)
    {
        try
        {
            Engine.GetProperty("ForceForTests")!.SetValue(null, gpu);
            Engine.GetProperty("AllowSoftwareForTests")!.SetValue(null, gpu);
            GpuAcceleration.Mode = GpuMode.Auto;
            if (!gpu)
            {
                GpuAcceleration.Mode = GpuMode.Off;
            }
            else if (!GpuAcceleration.WarmUp())
            {
                return false;
            }

            test();
            return true;
        }
        finally
        {
            Engine.GetProperty("ForceForTests")!.SetValue(null, false);
            Engine.GetProperty("AllowSoftwareForTests")!.SetValue(null, false);
            Engine.GetMethod("ResetForTests", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Engine.GetProperty("Instance")!.GetValue(null), null);
        }
    }

    private static BitmapSource Photo(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            int x = i % width, y = i / width;
            pixels[i * 4] = (byte)(x * 255 / width);
            pixels[(i * 4) + 1] = (byte)(y * 255 / height);
            pixels[(i * 4) + 2] = (byte)(((x / 20) + (y / 20)) % 2 * 255);
            pixels[(i * 4) + 3] = 255;
        }

        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
    }

    private static readonly Dictionary<string, Func<FrameworkElement>> Scenes = new()
    {
        ["blur"] = () => new Rectangle { Width = 420, Height = 320, Fill = Brushes.SteelBlue, Stroke = Brushes.Black, StrokeThickness = 20, Effect = new BlurEffect { Radius = 24 } },
        ["shadow"] = () => new Border { Width = 420, Height = 320, CornerRadius = new CornerRadius(20), Background = Brushes.White, Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 12, Opacity = 0.6 } },
        ["rotated image"] = () => new Image { Width = 420, Height = 320, Stretch = Stretch.Fill, Source = Photo(500, 400), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(7) },
        ["reduced image"] = () => Reduced(),
        ["translucent image brush"] = () => new Rectangle { Width = 420, Height = 320, Fill = new ImageBrush(Photo(500, 400)) { Opacity = 0.5 }, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new SkewTransform(9, 4) },
    };

    private static Image Reduced()
    {
        var image = new Image { Width = 420, Height = 320, Stretch = Stretch.Fill, Source = Photo(1700, 1300), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-20) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static byte[] Draw(Func<FrameworkElement> create)
    {
        FrameworkElement element = create();
        element.Margin = new Thickness(40);
        var root = new Grid { Background = Brushes.Beige, Children = { element } };
        root.Measure(new Size(560, 480));
        root.Arrange(new Rect(0, 0, 560, 480));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(560, 480, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var pixels = new byte[560 * 480 * 4];
        bitmap.CopyPixels(pixels, 560 * 4, 0);
        return pixels;
    }

    private static (int Largest, double Mean) Difference(byte[] a, byte[] b)
    {
        int largest = 0;
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int d = Math.Abs(a[i] - b[i]);
            largest = Math.Max(largest, d);
            sum += d;
        }

        return (largest, (double)sum / a.Length);
    }

    [Test]
    public void PackageOn_PicturesLookTheSame()
    {
        foreach ((string name, Func<FrameworkElement> create) in Scenes)
        {
            byte[] off = Draw(create), cpu = null, gpu = null;
            WithPackage(gpu: false, () => cpu = Draw(create));
            long before = 0, after = 0;
            bool ran = WithPackage(gpu: true, () =>
            {
                before = Completed;
                gpu = Draw(create);
                after = Completed;
            });

            (int largest, double mean) = Difference(off, cpu);
            Console.WriteLine($"  {name}: package on, largest difference {largest}, mean {mean:0.000}");
            True(largest <= 10 && mean < 0.5, $"{name}: {largest}, {mean}");
            if (ran)
            {
                True(after > before, $"{name} ran on the GPU");
                (largest, mean) = Difference(cpu, gpu);
                Console.WriteLine($"  {name}: GPU against CPU, largest difference {largest}, mean {mean:0.000}");
                True(largest <= 1, $"{name}, GPU against CPU: {largest}");
            }
            else
            {
                Console.WriteLine("  no GPU or software renderer: " + GpuAcceleration.Status);
            }
        }
    }

    /// <summary>A small blur and an upright image never go to the package: not one pixel changes.</summary>
    [Test]
    public void PackageOn_SmallBlursAndUprightImagesDoNotChange()
    {
        FrameworkElement Scene() => new StackPanel
        {
            Children =
            {
                new Rectangle { Width = 300, Height = 100, Fill = Brushes.Teal, Effect = new BlurEffect { Radius = 5 } },
                new Rectangle { Width = 300, Height = 100, Fill = Brushes.Teal, Effect = new BlurEffect { Radius = 12, KernelType = KernelType.Box } },
                new Image { Width = 333, Height = 210, Stretch = Stretch.Fill, Source = Photo(500, 400) },
            },
        };
        byte[] off = Draw(Scene), on = null;
        WithPackage(gpu: false, () => on = Draw(Scene));
        Equal(0, Difference(off, on).Largest);
    }

    /// <summary>
    /// Frames in bands on several threads, which share the layers and images, and partial frames equal one walk over the
    /// whole frame (verification mode compares them), with the package and without it.
    /// </summary>
    [Test]
    public void PackageOnAndOff_BandsAndPartialFramesEqualWholeRedraw()
    {
        bool verify = Get<bool>("VerifyDirtyRegions");
        int threads = Get<int>("RenderThreads");
        Set("VerifyDirtyRegions", true);
        Set("RenderThreads", 4);
        try
        {
            Check();
            WithPackage(gpu: false, Check);

            void Check()
            {
                int failures = Get<int>("VerifyFailures"), banded = Get<int>("BandedFrames");
                var inner = new Rectangle { Width = 60, Height = 40, Fill = Brushes.Navy };
                var blurred = new Border { Width = 500, Height = 260, Background = Brushes.LightGreen, Child = inner, Effect = new BlurEffect { Radius = 18 } };
                var content = new Rectangle { Width = 50, Height = 30, Fill = Brushes.Crimson, HorizontalAlignment = HorizontalAlignment.Left };
                var card = new Border { Width = 500, Height = 260, Margin = new Thickness(20), Background = Brushes.White, Opacity = 0.9, Child = content, Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 9 } };
                var rotation = new RotateTransform(6);
                var image = new Image { Width = 460, Height = 320, Stretch = Stretch.Fill, Source = Photo(500, 400), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = rotation };
                var over = new Rectangle { Width = 40, Height = 40, Fill = Brushes.Orange };
                var panel = new WrapPanel { Children = { blurred, card, new Grid { Children = { image, over } } } };
                HeadlessWindow window = Host(panel, 1100, 760);
                DoEvents(50);
                inner.Fill = Brushes.Gold;
                DoEvents(30);
                content.Width = 90;
                DoEvents(30);
                over.Fill = Brushes.Purple;
                DoEvents(30);
                rotation.Angle = 11;
                DoEvents(30);
                window.Resize(1160, 800);
                DoEvents(30);
                Equal(failures, Get<int>("VerifyFailures"));
                True(Get<int>("BandedFrames") > banded, "frames were drawn in bands");
            }
        }
        finally
        {
            Set("VerifyDirtyRegions", verify);
            Set("RenderThreads", threads);
        }
    }
}
