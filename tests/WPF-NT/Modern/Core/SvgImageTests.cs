// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfNt.Imaging;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// SVG images (docs/SVG.md): SVG works like PNG wherever WPF makes a bitmap from a URI, file or stream, stays sharp
/// at any scale (the renderer draws the document at device resolution), gives the intrinsic-size raster to the APIs
/// that read pixels, and can be tinted (<see cref="Svg"/>). Snapshot: artifacts/snapshots/modern/Svg/svg-images.png.
/// </summary>
public sealed class SvgImageTests : ModernTest
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string SavePack = "pack://application:,,,/WpfNt.Modern.Tests;component/Assets/save.svg";
    private const string BadgePack = "pack://application:,,,/WpfNt.Modern.Tests;component/Assets/badge.svgz";

    /// <summary>A black disc of radius 6 in a 16 x 16 document (antialiased edges at the intrinsic size).</summary>
    private const string Disc = """<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><circle cx="8" cy="8" r="6" fill="#000"/></svg>""";

    private static readonly Uri s_save = new(SavePack);

    private static BitmapSource Load(string svg)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(Encoding.UTF8.GetBytes(svg));
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static bool IsBlack(Color c) => c.A > 240 && c.R < 40 && c.G < 40 && c.B < 40;

    private static bool IsWhite(Color c) => c.R > 230 && c.G > 230 && c.B > 230;

    /// <summary>
    /// The number of pixels of a row that are neither background nor shape (coverage between 12% and 88%): the width
    /// of the antialiased edges. A sharp edge has one or two; a 16-pixel raster stretched 8x has about 8 per edge.
    /// </summary>
    private static int EdgePixels(HeadlessWindow window, int y, int x0, int x1)
    {
        int count = 0;
        for (int x = x0; x < x1; x++)
        {
            Color c = PixelAt(window, x, y);
            // Coverage of a dark or coloured shape on white: how far the darkest channel is from white.
            double coverage = (255 - Math.Min(c.R, Math.Min(c.G, c.B))) * c.A / 255.0;
            if (coverage > 30 && coverage < 225)
            {
                count++;
            }
        }

        return count;
    }

    private static Image ImageOf(ImageSource source, double size) =>
        new() { Source = source, Width = size, Height = size, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

    /// <summary>
    /// An SVG resource of the application, by pack URI: <c>BitmapImage</c>, <c>BitmapFrame.Create</c>, and
    /// <c>Image.Source</c> in XAML (ImageSourceConverter); 24 x 24 pixels at 96 dpi, drawn.
    /// </summary>
    [Test]
    public void PackUri_BitmapImage_BitmapFrame_AndXaml_LoadTheSvgResource()
    {
        var bitmapImage = new BitmapImage(s_save);
        Equal(24, bitmapImage.PixelWidth);
        Equal(24, bitmapImage.PixelHeight);
        Near(96, bitmapImage.DpiX, 0.01);
        Near(24, bitmapImage.Width, 0.01);
        True(Svg.IsSvg(bitmapImage), "BitmapImage over an SVG document");

        BitmapFrame frame = BitmapFrame.Create(s_save);
        Equal(24, frame.PixelWidth);
        Equal(PixelFormats.Bgra32, frame.Format);
        True(frame.Decoder.CodecInfo.MimeTypes.Contains("image/svg+xml"), "the decoder is the SVG decoder");

        var image = (Image)XamlReader.Parse($"""<Image xmlns="{Presentation}" Source="{SavePack}" Stretch="None" HorizontalAlignment="Left" VerticalAlignment="Top" />""");
        HeadlessWindow window = Host(image, 60, 60);
        Near(24, image.ActualWidth, 0.01);
        True(IsBlack(PixelAt(window, 12, 17)), "the lower rectangle of the icon is drawn");
        True(IsWhite(PixelAt(window, 12, 10)), "inside the outline, between the rectangles, is empty");
        True(IsWhite(PixelAt(window, 40, 40)), "nothing outside the image");
    }

    /// <summary>SVG from a file (BitmapFrame and BitmapDecoder by path) and from a stream (BitmapImage.StreamSource, BitmapDecoder.Create).</summary>
    [Test]
    public void FileAndStream_Load_ByContent_NotByExtension()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wpfnt-svg-{Guid.NewGuid():N}.png");
        File.WriteAllText(path, Disc);
        try
        {
            // The extension says PNG: the content decides.
            BitmapFrame frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Equal(16, frame.PixelWidth);
            BitmapDecoder decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Equal(1, decoder.Frames.Count);
            True(decoder.CodecInfo.FileExtensions.Contains(".svg"), "SVG codec info");
        }
        finally
        {
            File.Delete(path);
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Disc));
        BitmapDecoder fromStream = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Equal(16, fromStream.Frames[0].PixelHeight);

        BitmapSource image = Load(Disc);
        Equal(16, image.PixelWidth);
        HeadlessWindow window = Host(ImageOf(image, 16), 40, 40);
        True(IsBlack(PixelAt(window, 8, 8)), "the disc is drawn");
    }

    /// <summary>The intrinsic size: width/height (with units), else the viewBox, else 300 x 150; always 96 dpi.</summary>
    [Test]
    public void Size_IsTheIntrinsicSize_At96Dpi()
    {
        BitmapSource sized = Load("""<svg xmlns="http://www.w3.org/2000/svg" width="48" height="32"><rect width="48" height="32"/></svg>""");
        Equal(48, sized.PixelWidth);
        Equal(32, sized.PixelHeight);
        Near(48, sized.Width, 0.01);

        BitmapSource inches = Load("""<svg xmlns="http://www.w3.org/2000/svg" width="1in" height="0.5in"><rect width="10" height="10"/></svg>""");
        Equal(96, inches.PixelWidth);
        Equal(48, inches.PixelHeight);

        BitmapSource viewBox = Load("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 10"><rect width="20" height="10"/></svg>""");
        Equal(20, viewBox.PixelWidth);
        Equal(10, viewBox.PixelHeight);

        BitmapSource none = Load("""<svg xmlns="http://www.w3.org/2000/svg"><rect width="20" height="10"/></svg>""");
        Equal(300, none.PixelWidth);
        Equal(150, none.PixelHeight);
        Near(96, none.DpiY, 0.01);
    }

    /// <summary>
    /// Drawn 8x larger (Image size, LayoutTransform, RenderTransform, DecodePixelWidth), the SVG keeps sharp edges,
    /// while its intrinsic raster stretched the same way is blurred.
    /// </summary>
    [Test]
    public void Scaled_StaysSharp_UnlikeAStretchedRaster()
    {
        BitmapSource svg = Load(Disc);
        byte[] pixels = new byte[16 * 16 * 4];
        svg.CopyPixels(pixels, 16 * 4, 0);
        BitmapSource raster = BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, pixels, 16 * 4);

        HeadlessWindow window = Host(ImageOf(svg, 128), 140, 140);
        int sharp = EdgePixels(window, 64, 0, 128);
        CloseWindows();

        window = Host(ImageOf(raster, 128), 140, 140);
        int stretched = EdgePixels(window, 64, 0, 128);
        CloseWindows();
        True(sharp <= 4, $"vector edges: {sharp} transition pixels");
        True(stretched >= 8, $"stretched raster edges: {stretched} transition pixels");

        // Scale transforms (layout and render): the device size counts.
        Image scaled = ImageOf(svg, 16);
        scaled.LayoutTransform = new ScaleTransform(8, 8);
        window = Host(scaled, 140, 140);
        True(EdgePixels(window, 64, 0, 128) <= 4, "sharp under a LayoutTransform");
        CloseWindows();

        Image rendered = ImageOf(svg, 16);
        rendered.RenderTransform = new ScaleTransform(8, 8);
        window = Host(rendered, 140, 140);
        True(EdgePixels(window, 64, 0, 128) <= 4, "sharp under a RenderTransform");
        CloseWindows();

        // DecodePixelWidth renders the document at that size.
        var decoded = new BitmapImage();
        decoded.BeginInit();
        decoded.StreamSource = new MemoryStream(Encoding.UTF8.GetBytes(Disc));
        decoded.DecodePixelWidth = 128;
        decoded.EndInit();
        Equal(128, decoded.PixelWidth);
        byte[] row = new byte[128 * 4];
        decoded.CopyPixels(new Int32Rect(0, 64, 128, 1), row, 128 * 4, 0);
        int partial = 0;
        for (int x = 0; x < 128; x++)
        {
            byte a = row[(x * 4) + 3];
            partial += a > 30 && a < 225 ? 1 : 0;
        }

        True(partial <= 4, $"DecodePixelWidth: {partial} partially covered pixels");
    }

    /// <summary>A higher-resolution target (RenderTargetBitmap at 192 dpi, as a 2x screen) gets twice the pixels, sharp.</summary>
    [Test]
    public void HighDpi_RenderTargetBitmap_IsSharp()
    {
        Image image = ImageOf(Load(Disc), 64);
        image.Measure(new Size(64, 64));
        image.Arrange(new Rect(0, 0, 64, 64));
        var target = new RenderTargetBitmap(128, 128, 192, 192, PixelFormats.Pbgra32);
        target.Render(image);
        byte[] row = new byte[128 * 4];
        target.CopyPixels(new Int32Rect(0, 64, 128, 1), row, 128 * 4, 0);
        int partial = 0, opaque = 0;
        for (int x = 0; x < 128; x++)
        {
            byte a = row[(x * 4) + 3];
            partial += a > 30 && a < 225 ? 1 : 0;
            opaque += a >= 225 ? 1 : 0;
        }

        True(partial <= 4, $"{partial} partially covered pixels at 192 dpi");
        Near(96, opaque, 4);
    }

    /// <summary>The APIs that read pixels get the intrinsic-size raster (Bgra32): CopyPixels, WriteableBitmap, converters, encoders.</summary>
    [Test]
    public void Pixels_AreTheIntrinsicRaster()
    {
        var image = new BitmapImage(s_save);
        byte[] pixels = new byte[24 * 24 * 4];
        image.CopyPixels(pixels, 24 * 4, 0);
        int At(int x, int y) => ((y * 24) + x) * 4;
        Equal((byte)255, pixels[At(12, 17) + 3]);
        Equal((byte)0, pixels[At(12, 17)]);
        Equal((byte)0, pixels[At(12, 10) + 3]);

        var writeable = new WriteableBitmap(image);
        Equal(24, writeable.PixelWidth);
        var converted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        byte[] premultiplied = new byte[24 * 24 * 4];
        converted.CopyPixels(premultiplied, 24 * 4, 0);
        Equal((byte)255, premultiplied[At(12, 17) + 3]);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var png = new MemoryStream();
        encoder.Save(png);
        png.Position = 0;
        BitmapFrame decoded = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Equal(24, decoded.PixelWidth);
        True(!Svg.IsSvg(decoded), "a PNG made from it is a raster");
    }

    /// <summary>An ImageBrush with an SVG image fills sharply at any size; tinted through <see cref="Svg.Tinted"/>.</summary>
    [Test]
    public void ImageBrush_FillsSharply_AndTints()
    {
        BitmapSource svg = Load(Disc);
        var rectangle = new Rectangle { Width = 128, Height = 128, Fill = new ImageBrush(svg), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        HeadlessWindow window = Host(rectangle, 140, 140);
        True(IsBlack(PixelAt(window, 64, 64)), "the disc fills the rectangle");
        True(EdgePixels(window, 64, 0, 128) <= 4, "sharp brush edges");
        CloseWindows();

        rectangle = new Rectangle { Width = 128, Height = 128, Fill = new ImageBrush(Svg.Tinted(svg, Colors.Red)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        window = Host(rectangle, 140, 140);
        Color c = PixelAt(window, 64, 64);
        True(c.R > 240 && c.G < 20 && c.B < 20, $"tinted brush: {c}");
        int tintedEdges = EdgePixels(window, 64, 0, 128);
        True(tintedEdges <= 4, $"tinted stays vector-sharp: {tintedEdges}");
    }

    /// <summary>
    /// Tinting an Image: <c>Svg.TintColor</c>, <c>Svg.Tint</c> bound to a button's Foreground, and
    /// <c>Svg.TintWithForeground</c>, which follows the inherited foreground including the disabled look.
    /// </summary>
    [Test]
    public void Tint_Color_BindingToForeground_AndDisabledState()
    {
        var image = (Image)XamlReader.Parse($"""<Image xmlns="{Presentation}" xmlns:nt="clr-namespace:WpfNt.Imaging;assembly=PresentationFramework" Source="{SavePack}" Width="48" Height="48" HorizontalAlignment="Left" VerticalAlignment="Top" nt:Svg.TintColor="#FF0000" />""");
        HeadlessWindow window = Host(image, 60, 60);
        Color red = PixelAt(window, 24, 34);
        True(red.R > 240 && red.G < 20 && red.B < 20, $"TintColor: {red}");
        True(IsWhite(PixelAt(window, 24, 20)), "transparent parts stay transparent");
        CloseWindows();

        var button = (Button)XamlReader.Parse($"""
            <Button xmlns="{Presentation}" xmlns:nt="clr-namespace:WpfNt.Imaging;assembly=PresentationFramework" Foreground="#0000FF" Width="80" Height="60" Padding="0"
                    HorizontalAlignment="Left" VerticalAlignment="Top">
              <StackPanel Orientation="Horizontal">
                <Image Source="{SavePack}" Width="24" Height="24" nt:Svg.TintWithForeground="True" />
                <Image Source="{SavePack}" Width="24" Height="24" nt:Svg.Tint="{"{"}Binding Foreground, RelativeSource={"{"}RelativeSource AncestorType=Button{"}"}{"}"}" />
              </StackPanel>
            </Button>
            """);
        window = Host(button, 100, 80);
        var panel = (StackPanel)button.Content;
        var withForeground = (Image)panel.Children[0];
        var bound = (Image)panel.Children[1];
        Color Icon(Image i)
        {
            Point p = PointIn(i, new Point(12, 17));
            return PixelAt(window, (int)p.X, (int)p.Y);
        }

        Color blue = Icon(withForeground);
        True(blue.B > 240 && blue.R < 20 && blue.G < 20, $"TintWithForeground: {blue}");
        Color boundBlue = Icon(bound);
        True(boundBlue.B > 240 && boundBlue.R < 20, $"Tint bound to Foreground: {boundBlue}");

        button.Foreground = Brushes.Green;
        DoEvents();
        Color green = Icon(withForeground);
        True(green.G > 100 && green.R < 20 && green.B < 20, $"follows a new Foreground: {green}");
        True(Icon(bound).G > 100, "the binding follows too");

        Svg.SetTintWithForeground(withForeground, false);
        DoEvents();
        True(IsBlack(Icon(withForeground)), "untinted again: the icon's own black");

        // The theme's foreground, enabled and disabled (a local Foreground would win over the theme's disabled look,
        // as in WPF; this button has none).
        button.ClearValue(Control.ForegroundProperty);
        Svg.SetTintWithForeground(withForeground, true);
        DoEvents();
        Color enabled = Icon(withForeground);
        button.IsEnabled = false;
        DoEvents();
        Color disabled = Icon(withForeground);
        True(disabled != enabled && disabled.R + disabled.G + disabled.B > enabled.R + enabled.G + enabled.B + 60,
            $"follows the theme's disabled foreground: enabled {enabled}, disabled {disabled}");
    }

    /// <summary>gzip-compressed SVG (.svgz), by pack URI and from a stream.</summary>
    [Test]
    public void Svgz_Loads()
    {
        var badge = new BitmapImage(new Uri(BadgePack));
        Equal(32, badge.PixelWidth);
        True(Svg.IsSvg(badge), "SVGZ is SVG");
        HeadlessWindow window = Host(ImageOf(badge, 64), 80, 80);
        Color c = PixelAt(window, 10, 32);
        True(c.B > 180 && c.R < 40, $"the blue disc: {c}");

        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(Disc));
        }

        compressed.Position = 0;
        BitmapFrame frame = BitmapFrame.Create(compressed, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Equal(16, frame.PixelWidth);
    }

    /// <summary>
    /// A broken SVG fails like a broken PNG (same exception type), content that is no image like any unknown format,
    /// and an SVG over SDM's limits fails to load.
    /// </summary>
    [Test]
    public void Invalid_FailsLikeABrokenPng()
    {
        static Exception Error(byte[] data)
        {
            try
            {
                BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        byte[] brokenPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 1, 2, 3];
        Exception png = Error(brokenPng);
        Exception svg = Error(Encoding.UTF8.GetBytes("""<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" """));
        True(png is not null && svg is not null, "both fail");
        Equal(png.GetType(), svg.GetType());

        Exception unknown = Error(Encoding.UTF8.GetBytes("plain text, no image"));
        Exception html = Error(Encoding.UTF8.GetBytes("<html><body>not svg</body></html>"));
        True(unknown is not null && html is not null, "unknown formats fail");
        Equal(unknown.GetType(), html.GetType());

        Exception huge = Error(Encoding.UTF8.GetBytes("""<svg xmlns="http://www.w3.org/2000/svg" width="100000000" height="10"/>"""));
        True(huge is not null, "a document beyond the size limit does not load");
    }

    /// <summary>SDM's safe defaults: no external entities and no external resources (a file image next to the document is not drawn).</summary>
    [Test]
    public void External_ResourcesAndEntities_AreNotLoaded()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wpfnt-svg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            // A red PNG next to the document.
            var red = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, 16).SelectMany(b => b).ToArray(), 16);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(red));
            string pngPath = System.IO.Path.Combine(dir, "red.png");
            using (FileStream file = File.Create(pngPath))
            {
                encoder.Save(file);
            }

            string svgPath = System.IO.Path.Combine(dir, "doc.svg");
            File.WriteAllText(svgPath, $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="20" height="20"><image href="red.png" width="20" height="20"/><image xlink:href="{new Uri(pngPath)}" width="20" height="20"/></svg>""");
            BitmapFrame frame = BitmapFrame.Create(new Uri(svgPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            byte[] pixels = new byte[20 * 20 * 4];
            frame.CopyPixels(pixels, 20 * 4, 0);
            True(pixels.Where((_, i) => i % 4 == 3).All(a => a == 0), "external images are not loaded");

            string entityPath = System.IO.Path.Combine(dir, "entity.svg");
            File.WriteAllText(entityPath, $"""<?xml version="1.0"?><!DOCTYPE svg [<!ENTITY ext SYSTEM "{new Uri(pngPath)}">]><svg xmlns="http://www.w3.org/2000/svg" width="20" height="20"><text>&ext;</text></svg>""");
            try
            {
                BitmapFrame entity = BitmapFrame.Create(new Uri(entityPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Equal(20, entity.PixelWidth);
            }
            catch (Exception e) when (e is FileFormatException or NotSupportedException)
            {
                // Refusing the document is safe too.
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>An SVG window icon (BitmapFrame) is accepted; its pixels are the intrinsic raster.</summary>
    [Test]
    public void WindowIcon_AcceptsSvg()
    {
        var window = new Window { Width = 100, Height = 60, Icon = BitmapFrame.Create(s_save), WindowStyle = WindowStyle.None };
        window.Show();
        DoEvents();
        True(window.Icon is BitmapSource { PixelWidth: 24 }, "icon kept");
        window.Close();
        DoEvents();
    }

    /// <summary>
    /// The snapshot (docs/images/svg/svg-images.png): the icon at 16, 24, 48 and 96 pixels (SVG, then its 24-pixel
    /// raster stretched), tinted, in a button with its foreground (enabled and disabled), the SVGZ badge, an ImageBrush,
    /// and a 4x RenderTransform.
    /// </summary>
    [Test]
    public void Snapshot_SvgImages()
    {
        var icon = new BitmapImage(s_save);
        byte[] pixels = new byte[24 * 24 * 4];
        icon.CopyPixels(pixels, 24 * 4, 0);
        BitmapSource raster = BitmapSource.Create(24, 24, 96, 96, PixelFormats.Bgra32, null, pixels, 24 * 4);
        var root = new StackPanel { Margin = new Thickness(8) };

        StackPanel Row(string label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(row);
            return row;
        }

        FrameworkElement Cell(FrameworkElement e)
        {
            e.Margin = new Thickness(0, 0, 12, 0);
            e.VerticalAlignment = VerticalAlignment.Center;
            return e;
        }

        StackPanel svgRow = Row("SVG");
        StackPanel rasterRow = Row("PNG stretched");
        foreach (double size in new[] { 16.0, 24, 48, 96 })
        {
            svgRow.Children.Add(Cell(new Image { Source = icon, Width = size, Height = size }));
            rasterRow.Children.Add(Cell(new Image { Source = raster, Width = size, Height = size }));
        }

        StackPanel tintRow = Row("Tinted");
        foreach (Color color in new[] { Color.FromRgb(0x00, 0x78, 0xD4), Color.FromRgb(0xD1, 0x34, 0x38), Color.FromRgb(0x10, 0x7C, 0x10), Color.FromArgb(0x80, 0, 0, 0) })
        {
            var tinted = new Image { Source = icon, Width = 48, Height = 48 };
            Svg.SetTintColor(tinted, color);
            tintRow.Children.Add(Cell(tinted));
        }

        StackPanel buttonRow = Row("Foreground");
        foreach (bool enabled in new[] { true, false })
        {
            var image = new Image { Source = icon, Width = 24, Height = 24 };
            Svg.SetTintWithForeground(image, true);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(image);
            content.Children.Add(new TextBlock { Text = enabled ? " Save" : " Disabled", VerticalAlignment = VerticalAlignment.Center });
            buttonRow.Children.Add(Cell(new Button { Content = content, IsEnabled = enabled, Padding = new Thickness(8, 4, 8, 4) }));
        }

        StackPanel otherRow = Row("SVGZ, brush, 4x");
        otherRow.Children.Add(Cell(new Image { Source = new BitmapImage(new Uri(BadgePack)), Width = 96, Height = 96 }));
        otherRow.Children.Add(Cell(new Rectangle { Width = 96, Height = 96, Fill = new ImageBrush(Svg.Tinted(icon, Color.FromRgb(0x88, 0x17, 0x98))) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 32, 32), ViewportUnits = BrushMappingMode.Absolute } }));
        var transformed = new Image { Source = icon, Width = 24, Height = 24, RenderTransform = new ScaleTransform(4, 4) };
        otherRow.Children.Add(Cell(new Border { Width = 96, Height = 96, Child = transformed, HorizontalAlignment = HorizontalAlignment.Left }));
        transformed.HorizontalAlignment = HorizontalAlignment.Left;
        transformed.VerticalAlignment = VerticalAlignment.Top;

        HeadlessWindow window = Host(root, 560, 440);
        string path = Snapshot(window, "Svg", "svg-images");
        True(File.Exists(path), path);
    }
}
