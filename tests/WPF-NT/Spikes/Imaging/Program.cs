using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Media.Effects;
using Path = System.IO.Path;

// Imaging probe: decoding (every codec), conversion, transforms, encoders, WriteableBitmap, and drawing (Image,
// DrawImage, ImageBrush tiling, scaling modes, DrawingBrush, VisualBrush) through the managed composition engine.
static class Program
{
    static int s_failures;

    static void Step(string name, Action action)
    {
        try { action(); Console.WriteLine($"ok   {name}"); }
        catch (Exception e)
        {
            s_failures++;
            Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message}\n{string.Join("\n", e.StackTrace?.Split('\n').Take(8) ?? [])}");
        }
    }

    static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Returns the straight BGRA pixels of a source (converted to Bgra32).</summary>
    static byte[] Pixels(BitmapSource source)
    {
        var bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return pixels;
    }

    static (int B, int G, int R, int A) At(byte[] pixels, int width, int x, int y)
    {
        int o = ((y * width) + x) * 4;
        return (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]);
    }

    static bool Near(int a, int b, int tolerance) => Math.Abs(a - b) <= tolerance;

    static void DoEvents(WpfNt.Platform.Headless.HeadlessPlatform platform)
    {
        var watch = Stopwatch.StartNew();
        int stable = 0, last = -1;
        while (stable < 3 && watch.ElapsedMilliseconds < 5000)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            int frames = platform.HeadlessWindows.Windows.Sum(w => w.FrameCount);
            stable = frames == last ? stable + 1 : 0;
            last = frames;
            Thread.Sleep(5);
        }
    }

    static RenderTargetBitmap Render(FrameworkElement element, int width, int height)
    {
        var size = new Size(width, height);
        element.Measure(size);
        element.Arrange(new Rect(size));
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        return rtb;
    }

    /// <summary>The probe images are a red (top) to blue (bottom) gradient with a green circle in the middle.</summary>
    static void CheckProbe(BitmapSource frame, bool exact = false)
    {
        byte[] p = Pixels(frame);
        int w = frame.PixelWidth, h = frame.PixelHeight;
        var center = At(p, w, w / 2, h / 2);
        var top = At(p, w, 1, 1);
        var bottom = At(p, w, 1, h - 2);
        int t = exact ? 4 : 40;
        Check(center.G > 100 && center.R < 160 && center.B < 160, $"center {center}");
        Check(top.R > 200 - t && top.B < 40 + t, $"top {top}");
        Check(bottom.B > 200 - t && bottom.R < 40 + t, $"bottom {bottom}");
    }

    [STAThread]
    static int Main(string[] args)
    {
        var platform = new WpfNt.Platform.Headless.HeadlessPlatform();
        WpfNt.Platform.PlatformServices.Use(platform);
        string dir = AppContext.BaseDirectory;
        BitmapSource png = null;
        BitmapSource alphaWebP = null;

        // ------------------------------------------------------------------------------------------ decoding
        foreach (string file in new[] { "probe.png", "probe.jpg", "probe.bmp", "probe.gif", "probe.tif", "probe.webp", "probe-gray.png", "probe-indexed.png", "probe-alpha.png", "probe-alpha.webp", "probe.ico" })
        {
            Step($"decode {file}", () =>
            {
                using var s = File.OpenRead(Path.Combine(dir, file));
                var decoder = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame frame = decoder.Frames[0];
                Console.WriteLine($"     {frame.PixelWidth}x{frame.PixelHeight} {frame.Format} dpi {frame.DpiX} frames {decoder.Frames.Count} decoder={decoder.GetType().Name} {decoder.CodecInfo.MimeTypes}");
                if (file == "probe.ico")
                {
                    Check(decoder is IconBitmapDecoder && decoder.Frames.Count == 2, "icon frames");
                    return;
                }

                if (file != "probe-gray.png")
                {
                    CheckProbe(frame, exact: file is "probe.png" or "probe.bmp" or "probe.tif");
                }

                if (file == "probe.png")
                {
                    png = frame;
                }

                if (file.StartsWith("probe-alpha", StringComparison.Ordinal))
                {
                    byte[] p = Pixels(frame);
                    Check(At(p, frame.PixelWidth, 0, 10).A < 8 && At(p, frame.PixelWidth, frame.PixelWidth - 1, 10).A > 247, "alpha ramp");
                    alphaWebP = frame;
                }

                if (file == "probe-gray.png")
                {
                    Check(frame.Format == PixelFormats.Gray8, "gray format");
                }

                if (file == "probe-indexed.png")
                {
                    Check(frame.Format == PixelFormats.Indexed4 && frame.Palette?.Colors.Count > 0, "indexed format and palette");
                }
            });
        }

        // 1bpp PNGs 13 pixels wide: a row (2 bytes) is shorter than its stride (4); the left 6 columns are the dark colour.
        foreach ((string file, (int B, int G, int R) dark) in new[] { ("probe-1bpp-palette.png", (0, 0, 255)), ("probe-1bpp.png", (0, 0, 0)) })
        {
            Step($"decode {file}", () =>
            {
                using var s = File.OpenRead(Path.Combine(dir, file));
                BitmapFrame frame = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                Console.WriteLine($"     {frame.PixelWidth}x{frame.PixelHeight} {frame.Format}");
                Check(frame.PixelWidth == 13 && frame.PixelHeight == 6 && frame.Format.BitsPerPixel == 1, "size and format");
                byte[] p = Pixels(frame);
                for (int y = 0; y < 6; y++)
                {
                    var left = At(p, 13, 0, y);
                    var edge = At(p, 13, 5, y);
                    var right = At(p, 13, 12, y);
                    Check((left.B, left.G, left.R) == dark && (edge.B, edge.G, edge.R) == dark, $"row {y} dark {left} {edge}");
                    Check((right.B, right.G, right.R) == (255, 255, 255), $"row {y} white {right}");
                }
            });
        }

        Step("decoder types", () =>
        {
            foreach ((string file, Type type) in new[] { ("probe.png", typeof(PngBitmapDecoder)), ("probe.jpg", typeof(JpegBitmapDecoder)), ("probe.bmp", typeof(BmpBitmapDecoder)), ("probe.gif", typeof(GifBitmapDecoder)), ("probe.tif", typeof(TiffBitmapDecoder)) })
            {
                var decoder = BitmapDecoder.Create(new Uri(Path.Combine(dir, file)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Check(decoder.GetType() == type, $"{file}: {decoder.GetType().Name}");
            }
        });

        Step("BitmapImage(uri)", () =>
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(Path.Combine(dir, "probe.png"));
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            Console.WriteLine($"     {bi.PixelWidth}x{bi.PixelHeight} {bi.Format}");
            CheckProbe(bi);
        });

        Step("BitmapImage(DecodePixelWidth)", () =>
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(Path.Combine(dir, "probe.jpg"));
            bi.DecodePixelWidth = 32;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            Console.WriteLine($"     {bi.PixelWidth}x{bi.PixelHeight} {bi.Format}");
            Check(bi.PixelWidth == 32 && bi.PixelHeight == 24, "decode size");
            CheckProbe(bi);
        });

        // ------------------------------------------------------------------------------------------ conversion
        Step("FormatConvertedBitmap (Pbgra32, Rgb24, Gray8, Indexed8, BlackWhite, Rgba64, Rgba128Float, Bgr565)", () =>
        {
            foreach (PixelFormat format in new[] { PixelFormats.Pbgra32, PixelFormats.Rgb24, PixelFormats.Gray8, PixelFormats.Indexed8, PixelFormats.BlackWhite, PixelFormats.Rgba64, PixelFormats.Rgba128Float, PixelFormats.Bgr565, PixelFormats.Cmyk32 })
            {
                BitmapPalette palette = format == PixelFormats.Indexed8 ? new BitmapPalette(png, 64) : null;
                var conv = new FormatConvertedBitmap(png, format, palette, 0);
                Check(conv.Format == format, $"format {conv.Format}");
                byte[] back = Pixels(conv);
                var center = At(back, conv.PixelWidth, 32, 24);
                if (format != PixelFormats.Gray8 && format != PixelFormats.BlackWhite)
                {
                    CheckProbe(conv);
                }

                Console.WriteLine($"     {format,-14} center BGRA {center}");
            }
        });

        Step("BitmapSource.Create + CroppedBitmap + TransformedBitmap (scale, rotate)", () =>
        {
            var raw = new byte[16 * 16 * 4];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    int o = ((y * 16) + x) * 4;
                    raw[o] = (byte)(x * 16);
                    raw[o + 1] = (byte)(y * 16);
                    raw[o + 3] = 255;
                }
            }

            var bs = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, raw, 64);
            var crop = new CroppedBitmap(bs, new Int32Rect(4, 2, 8, 6));
            var p = Pixels(crop);
            Check(At(p, 8, 0, 0) == (64, 32, 0, 255), $"crop origin {At(p, 8, 0, 0)}");
            var scaled = new TransformedBitmap(crop, new ScaleTransform(2, 2));
            Check(scaled.PixelWidth == 16 && scaled.PixelHeight == 12, "scaled size");
            var rotated = new TransformedBitmap(crop, new RotateTransform(90));
            Check(rotated.PixelWidth == 6 && rotated.PixelHeight == 8, "rotated size");
            var r = Pixels(rotated);
            // 90° clockwise: the source's bottom-left (4, 7) becomes the top-left.
            Check(At(r, 6, 0, 0) == (64, 112, 0, 255), $"rotated origin {At(r, 6, 0, 0)}");
            var flipped = new TransformedBitmap(bs, new ScaleTransform(-1, 1));
            Check(At(Pixels(flipped), 16, 0, 0).B == 240, "flipped");
            Console.WriteLine($"     crop {crop.PixelWidth}x{crop.PixelHeight}, scaled {scaled.PixelWidth}x{scaled.PixelHeight}, rotated {rotated.PixelWidth}x{rotated.PixelHeight}");
        });

        // ------------------------------------------------------------------------------------------ encoders
        foreach ((string name, Func<BitmapEncoder> create, bool lossless) in new (string, Func<BitmapEncoder>, bool)[]
        {
            ("PNG", () => new PngBitmapEncoder(), true),
            ("BMP", () => new BmpBitmapEncoder(), true),
            ("TIFF", () => new TiffBitmapEncoder(), true),
            ("GIF", () => new GifBitmapEncoder(), false),
            ("JPEG", () => new JpegBitmapEncoder { QualityLevel = 95 }, false),
        })
        {
            Step($"{name} encode round trip", () =>
            {
                var encoder = create();
                encoder.Frames.Add(BitmapFrame.Create(png));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                stream.Position = 0;
                var decoded = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                Check(decoded.PixelWidth == png.PixelWidth && decoded.PixelHeight == png.PixelHeight, "size");
                byte[] a = Pixels(png), b = Pixels(decoded);
                int maxDiff = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    maxDiff = Math.Max(maxDiff, Math.Abs(a[i] - b[i]));
                }

                Console.WriteLine($"     {stream.Length} bytes, {encoder.CodecInfo.FriendlyName}, max channel difference {maxDiff}");
                Check(lossless ? maxDiff == 0 : maxDiff < 80, $"difference {maxDiff}");
                CheckProbe(decoded);
            });
        }

        Step("large JPEG (3000x2000): encode, decode, DecodePixelWidth", () =>
        {
            const int W = 3000, H = 2000;
            var raw = new byte[W * H * 3];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int o = ((y * W) + x) * 3;
                    raw[o] = (byte)(x * 255 / W);
                    raw[o + 1] = (byte)(((x / 100) + (y / 100)) % 2 == 0 ? 220 : 40);
                    raw[o + 2] = (byte)(y * 255 / H);
                }
            }

            var source = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr24, null, raw, W * 3);
            var sw = Stopwatch.StartNew();
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            long encodeMs = sw.ElapsedMilliseconds;
            sw.Restart();
            stream.Position = 0;
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            long decodeMs = sw.ElapsedMilliseconds;
            Check(frame.PixelWidth == W && frame.PixelHeight == H, "size");
            sw.Restart();
            stream.Position = 0;
            var thumb = new BitmapImage();
            thumb.BeginInit();
            thumb.StreamSource = stream;
            thumb.DecodePixelWidth = 300;
            thumb.CacheOption = BitmapCacheOption.OnLoad;
            thumb.EndInit();
            long thumbMs = sw.ElapsedMilliseconds;
            Check(thumb.PixelWidth == 300 && thumb.PixelHeight == 200, $"thumb {thumb.PixelWidth}x{thumb.PixelHeight}");
            var t = Pixels(thumb);
            var corner = At(t, 300, 2, 2);
            Check(corner.G > 150, $"thumb corner {corner}");
            Console.WriteLine($"     {stream.Length / 1024} KB; encode {encodeMs} ms, decode {decodeMs} ms, decode to 300 px {thumbMs} ms");
        });

        // ------------------------------------------------------------------------------------------ WriteableBitmap
        WriteableBitmap writeable = null;
        Step("WriteableBitmap (WritePixels, Lock/AddDirtyRect, render)", () =>
        {
            var wb = new WriteableBitmap(32, 32, 96, 96, PixelFormats.Pbgra32, null);
            var red = new byte[32 * 32 * 4];
            for (int i = 0; i < red.Length; i += 4)
            {
                red[i + 2] = 255;
                red[i + 3] = 255;
            }

            wb.WritePixels(new Int32Rect(0, 0, 32, 32), red, 32 * 4, 0);
            var image = new Image { Source = wb, Width = 32, Height = 32, Stretch = Stretch.Fill };
            var first = Pixels(Render(image, 32, 32));
            Check(At(first, 32, 16, 16) == (0, 0, 255, 255), $"first frame {At(first, 32, 16, 16)}");

            wb.Lock();
            unsafe
            {
                var p = (uint*)wb.BackBuffer;
                for (int y = 8; y < 24; y++)
                {
                    for (int x = 8; x < 24; x++)
                    {
                        p[(y * wb.BackBufferStride / 4) + x] = 0xFF0000FF; // blue
                    }
                }
            }

            wb.AddDirtyRect(new Int32Rect(8, 8, 16, 16));
            wb.Unlock();
            var second = Pixels(Render(image, 32, 32));
            Check(At(second, 32, 16, 16) == (255, 0, 0, 255) && At(second, 32, 2, 2) == (0, 0, 255, 255), $"second frame {At(second, 32, 16, 16)} {At(second, 32, 2, 2)}");
            writeable = wb;
        });

        // ------------------------------------------------------------------------------------------ scaling modes
        BitmapSource checker = null, stripes = null;
        Step("BitmapScalingMode (NearestNeighbor, Linear, HighQuality)", () =>
        {
            var raw = new byte[8 * 8 * 4];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    int o = ((y * 8) + x) * 4;
                    bool dark = (x + y) % 2 == 0;
                    raw[o] = raw[o + 1] = raw[o + 2] = (byte)(dark ? 0 : 255);
                    raw[o + 3] = 255;
                }
            }

            checker = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, raw, 32);
            var stripeRaw = new byte[256 * 256 * 4];
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    int o = ((y * 256) + x) * 4;
                    stripeRaw[o] = stripeRaw[o + 1] = stripeRaw[o + 2] = (byte)(x % 2 == 0 ? 0 : 255);
                    stripeRaw[o + 3] = 255;
                }
            }

            stripes = BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgra32, null, stripeRaw, 1024);

            int Distinct(byte[] p) => p.Where((_, i) => i % 4 == 1).Distinct().Count();
            Image Scaled(BitmapSource source, BitmapScalingMode mode, int size)
            {
                var image = new Image { Source = source, Width = size, Height = size, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, mode);
                return image;
            }

            int nearest = Distinct(Pixels(Render(Scaled(checker, BitmapScalingMode.NearestNeighbor, 64), 64, 64)));
            int linear = Distinct(Pixels(Render(Scaled(checker, BitmapScalingMode.Linear, 64), 64, 64)));
            Check(nearest == 2 && linear > 10, $"upscale: nearest {nearest} levels, linear {linear} levels");

            static double Spread(byte[] p) { var g = p.Where((_, i) => i % 4 == 1).Select(v => (double)v).ToArray(); double m = g.Average(); return Math.Sqrt(g.Select(v => (v - m) * (v - m)).Average()); }
            double low = Spread(Pixels(Render(Scaled(stripes, BitmapScalingMode.NearestNeighbor, 37), 37, 37)));
            double high = Spread(Pixels(Render(Scaled(stripes, BitmapScalingMode.HighQuality, 37), 37, 37)));
            Check(high < 20 && low > 60, $"downscale spread: nearest {low:F1}, high quality {high:F1}");
            Console.WriteLine($"     upscale levels: nearest {nearest}, linear {linear}; downscale spread: nearest {low:F1}, high quality {high:F1}");
        });

        // ------------------------------------------------------------------------------------------ scene
        Step("render scene (Image, ImageBrush tiling/stretch/flip, scaling, DrawingBrush, VisualBrush, WriteableBitmap)", () =>
        {
            var root = new StackPanel { Background = Brushes.White };

            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            row1.Children.Add(new Image { Source = png, Width = 128, Height = 96, Stretch = Stretch.Fill });
            row1.Children.Add(new Border { Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0), CornerRadius = new CornerRadius(48), Background = new ImageBrush(png) { Stretch = Stretch.UniformToFill } });
            row1.Children.Add(new Border { Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0), Background = new ImageBrush(png) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 24, 18), ViewportUnits = BrushMappingMode.Absolute } });
            row1.Children.Add(new Border { Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0), Background = new ImageBrush(png) { TileMode = TileMode.FlipXY, Viewport = new Rect(0, 0, 0.5, 0.5) } });
            row1.Children.Add(new Rectangle { Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0), Stroke = Brushes.Gray, Fill = new ImageBrush(png) { Stretch = Stretch.Uniform, AlignmentY = AlignmentY.Bottom } });
            row1.Children.Add(new Ellipse { Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0), StrokeThickness = 12, Stroke = new ImageBrush(png), Fill = new ImageBrush(png) { Opacity = 0.4, Transform = new RotateTransform(30, 48, 48) } });
            root.Children.Add(row1);

            var row2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            foreach (BitmapScalingMode mode in new[] { BitmapScalingMode.NearestNeighbor, BitmapScalingMode.Linear, BitmapScalingMode.HighQuality })
            {
                var up = new Image { Source = checker, Width = 64, Height = 64, Stretch = Stretch.Fill, Margin = new Thickness(0, 0, 4, 0) };
                RenderOptions.SetBitmapScalingMode(up, mode);
                row2.Children.Add(up);
            }

            foreach (BitmapScalingMode mode in new[] { BitmapScalingMode.NearestNeighbor, BitmapScalingMode.Linear, BitmapScalingMode.HighQuality })
            {
                var down = new Image { Source = stripes, Width = 37, Height = 64, Stretch = Stretch.Fill, Margin = new Thickness(4, 0, 4, 0) };
                RenderOptions.SetBitmapScalingMode(down, mode);
                row2.Children.Add(down);
            }

            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Orange, new Pen(Brushes.DarkRed, 2), new EllipseGeometry(new Point(10, 10), 8, 8)));
            drawing.Children.Add(new GeometryDrawing(Brushes.SteelBlue, null, new RectangleGeometry(new Rect(18, 18, 10, 10))));
            row2.Children.Add(new Border { Width = 96, Height = 64, Margin = new Thickness(8, 0, 0, 0), Background = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 32, 32), ViewportUnits = BrushMappingMode.Absolute } });
            row2.Children.Add(new Image { Source = new DrawingImage(drawing), Width = 64, Height = 64, Margin = new Thickness(8, 0, 0, 0) });

            var visual = new Border { Background = Brushes.LightYellow, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Child = new TextBlock { Text = "WPF NT", FontSize = 14, Margin = new Thickness(4) } };
            visual.Measure(new Size(200, 200));
            visual.Arrange(new Rect(visual.DesiredSize));
            row2.Children.Add(new Border { Width = 96, Height = 64, Margin = new Thickness(8, 0, 0, 0), Background = new VisualBrush(visual) { TileMode = TileMode.FlipY, Viewport = new Rect(0, 0, 1, 0.5), Stretch = Stretch.Uniform } });
            root.Children.Add(row2);

            var row3 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            var checkerBrush = new DrawingBrush(new GeometryDrawing(Brushes.LightGray, null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 8, 8)), new RectangleGeometry(new Rect(8, 8, 8, 8)) } }))
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 16, 16),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 16, 16),
                ViewboxUnits = BrushMappingMode.Absolute,
            };
            var alphaPanel = new Grid { Width = 128, Height = 96, Background = checkerBrush };
            alphaPanel.Children.Add(new Image { Source = alphaWebP, Stretch = Stretch.Fill });
            row3.Children.Add(alphaPanel);
            row3.Children.Add(new Image { Source = writeable, Width = 96, Height = 96, Margin = new Thickness(8, 0, 0, 0) });
            row3.Children.Add(new Image { Source = new TransformedBitmap(png, new RotateTransform(90)), Width = 72, Height = 96, Margin = new Thickness(8, 0, 0, 0) });
            row3.Children.Add(new Image { Source = new CroppedBitmap(png, new Int32Rect(16, 12, 32, 24)), Width = 128, Height = 96, Margin = new Thickness(8, 0, 0, 0) });
            row3.Children.Add(new Image { Source = new FormatConvertedBitmap(png, PixelFormats.Gray8, null, 0), Width = 128, Height = 96, Margin = new Thickness(8, 0, 0, 0) });
            root.Children.Add(row3);

            const int Width = 720, Height = 320;
            var rtb = Render(root, Width, Height);
            var pixels = new byte[Width * Height * 4];
            rtb.CopyPixels(pixels, Width * 4, 0);
            string outPath = args.Length > 0 ? args[0] : Path.Combine(dir, "render.png");
            Png.Write(outPath, pixels, Width, Height);
            Console.WriteLine($"     wrote {outPath}");

            var image = At(pixels, Width, 4 + 64, 4 + 48);
            Check(image.G > 100 && image.R < 160, $"image center {image}");
        });

        // ------------------------------------------------------------------------------------------ effects
        Step("effects and opacity masks (BlurEffect, DropShadowEffect, OpacityMask, PushOpacityMask, DrawingGroup.OpacityMask)", () =>
        {
            var root = new WrapPanel { Background = Brushes.White, Width = 720 };
            FrameworkElement Cell(FrameworkElement child) { child.Margin = new Thickness(16); return child; }

            var blurred = new Rectangle { Width = 64, Height = 64, Fill = Brushes.Black, Effect = new BlurEffect { Radius = 10 } };
            root.Children.Add(Cell(blurred));
            root.Children.Add(Cell(new Rectangle { Width = 64, Height = 64, Fill = Brushes.Black, Effect = new BlurEffect { Radius = 10, KernelType = KernelType.Box } }));
            var shadowed = new Border { Width = 96, Height = 64, Background = Brushes.SteelBlue, CornerRadius = new CornerRadius(8), Effect = new DropShadowEffect { ShadowDepth = 8, BlurRadius = 12, Opacity = 0.6 } };
            root.Children.Add(Cell(shadowed));
            root.Children.Add(Cell(new TextBlock { Text = "Shadow", FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Brushes.Orange, Effect = new DropShadowEffect { Color = Colors.DarkRed, Direction = 45, ShadowDepth = 4, BlurRadius = 4 } }));
            var masked = new Image { Source = png, Width = 128, Height = 96, Stretch = Stretch.Fill, OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black, 0) };
            root.Children.Add(Cell(masked));
            root.Children.Add(Cell(new Image { Source = png, Width = 96, Height = 96, Stretch = Stretch.UniformToFill, OpacityMask = new RadialGradientBrush(Colors.Black, Colors.Transparent) }));

            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.PushOpacityMask(new LinearGradientBrush(Colors.Black, Colors.Transparent, 90));
                dc.DrawRectangle(Brushes.Purple, null, new Rect(0, 0, 96, 64));
                dc.Pop();
            }

            root.Children.Add(Cell(new Image { Source = new DrawingImage(new DrawingGroup { Children = { new GeometryDrawing(Brushes.Green, null, new RectangleGeometry(new Rect(0, 0, 96, 64))) }, OpacityMask = new RadialGradientBrush(Colors.Black, Colors.Transparent) }), Width = 96, Height = 64 }));
            var host = new Border { Width = 96, Height = 64, Child = new VisualHost(dv) };
            root.Children.Add(Cell(host));
            var nested = new Border { Width = 96, Height = 64, Background = Brushes.Gold, Opacity = 0.7, Effect = new DropShadowEffect(), Child = new Ellipse { Margin = new Thickness(8), Fill = Brushes.Crimson, Effect = new BlurEffect { Radius = 4 } } };
            root.Children.Add(Cell(nested));

            const int Width = 720, Height = 260;
            var rtb = Render(root, Width, Height);
            var pixels = new byte[Width * Height * 4];
            rtb.CopyPixels(pixels, Width * 4, 0);
            string outPath = args.Length > 1 ? args[1] : Path.Combine(dir, "render-effects.png");
            Png.Write(outPath, pixels, Width, Height);
            Console.WriteLine($"     wrote {outPath}");

            Point Origin(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), root);
            Point b = Origin(blurred);
            var center = At(pixels, Width, (int)b.X + 32, (int)b.Y + 32);
            var edge = At(pixels, Width, (int)b.X, (int)b.Y + 32);
            var outside = At(pixels, Width, (int)b.X - 8, (int)b.Y + 32);
            Check(center.G < 10 && edge.G is > 60 and < 200 && outside.G is > 150 and < 255, $"blur: center {center}, edge {edge}, outside {outside}");
            Point s = Origin(shadowed);
            var shadow = At(pixels, Width, (int)s.X + 96 + 3, (int)s.Y + 40);
            Check(shadow.G < 230, $"shadow {shadow}");
            Point m = Origin(masked);
            var left = At(pixels, Width, (int)m.X + 2, (int)m.Y + 4);
            var right = At(pixels, Width, (int)m.X + 125, (int)m.Y + 4);
            Check(left.G > 240 && left.B > 240 && right.R > 200 && right.G < 60, $"opacity mask: left {left}, right {right}");
            Point h = Origin(host);
            var top = At(pixels, Width, (int)h.X + 48, (int)h.Y + 2);
            var bottom = At(pixels, Width, (int)h.X + 48, (int)h.Y + 62);
            Check(top.G < 60 && bottom.G > 230, $"push opacity mask: top {top}, bottom {bottom}");
        });

        // ------------------------------------------------------------------------------------------ window
        Step("window: WriteableBitmap updates on the asynchronous channel", () =>
        {
            var wb = new WriteableBitmap(64, 64, 96, 96, PixelFormats.Bgr32, null);
            var window = new Window
            {
                Width = 100,
                Height = 100,
                WindowStyle = WindowStyle.None,
                Background = Brushes.White,
                Content = new StackPanel { Children = { new Image { Source = wb, Width = 64, Height = 64, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left }, new Image { Source = png, Width = 64, Height = 24, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left } } },
            };
            window.Show();
            var headless = platform.HeadlessWindows.Windows.Last();
            foreach ((uint color, int b, int g, int r) in new[] { (0xFFFF0000u, 0, 0, 255), (0xFF00FF00u, 0, 255, 0), (0xFF0000FFu, 255, 0, 0) })
            {
                wb.Lock();
                unsafe
                {
                    var p = (uint*)wb.BackBuffer;
                    for (int i = 0; i < 64 * 64; i++)
                    {
                        p[i] = color;
                    }
                }

                wb.AddDirtyRect(new Int32Rect(0, 0, 64, 64));
                wb.Unlock();
                DoEvents(platform);
                (byte[] frame, int width, _) = headless.GetFrame() ?? throw new InvalidOperationException("no frame");
                var pixel = At(frame, width, 32, 32);
                Check(pixel.B == b && pixel.G == g && pixel.R == r, $"window pixel {pixel} for 0x{color:X8}");
                var image = At(frame, width, 32, 64 + 12);
                Check(image.G > 100 && image.R < 160, $"image pixel {image}");
            }

            window.Close();
        });

        Console.WriteLine(s_failures == 0 ? "PASS" : $"{s_failures} step(s) failed");
        return s_failures == 0 ? 0 : 1;
    }
}

/// <summary>Hosts a visual as an element's child (for DrawingVisual content).</summary>
sealed class VisualHost : FrameworkElement
{
    private readonly Visual _visual;

    public VisualHost(Visual visual)
    {
        _visual = visual;
        AddVisualChild(visual);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _visual;
}
