// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>SVG and bitmap icons of the visual controls, and bindable chart models.</summary>
public sealed class VisualIconTests : VisualTest
{
    private const string Triangle = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><g fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M12 4l9 16H3z\"/><path d=\"M12 10v4\"/><circle cx=\"12\" cy=\"17\" r=\".5\"/></g></svg>";

    private const string Square = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect x=\"0\" y=\"0\" width=\"10\" height=\"10\" fill=\"currentColor\"/></svg>";

    private static string Base64(string svg) => "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));

    private static string UrlEncoded(string svg) => "data:image/svg+xml," + Uri.EscapeDataString(svg);

    private static string RedPng(int size = 8)
    {
        string path = Path.Combine(SnapshotDirectory, Group, "red.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        byte[] pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        Png.Write(path, pixels, size, size);
        return path;
    }

    [Test]
    public void ResolvesAllSvgForms()
    {
        string file = Path.Combine(SnapshotDirectory, Group, "triangle.svg");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, Triangle);
        foreach (string source in new[] { Base64(Triangle), UrlEncoded(Triangle), Triangle, file, new Uri(file).AbsoluteUri })
        {
            VisualSvgIcon icon = VisualSvgIcon.Resolve(source);
            True(icon is not null, "resolved " + source[..Math.Min(40, source.Length)]);
            Equal(3, icon.Shapes.Count);
            Equal(new Rect(0, 0, 24, 24), icon.ViewBox);
            Equal<Color?>(VisualSvgIcon.CurrentColor, icon.Shapes[0].Stroke);
            Equal<Color?>(null, icon.Shapes[0].Fill);
            Near(1.8, icon.Shapes[0].StrokeWidth, 1e-9);
            Equal(PenLineCap.Round, icon.Shapes[0].Cap);
        }

        VisualSvgIcon path = VisualSvgIcon.Resolve("M3 12h18M12 3v18");
        True(path is not null);
        Equal(1, path.Shapes.Count);
        Equal<Color?>(VisualSvgIcon.CurrentColor, path.Shapes[0].Stroke);

        VisualSvgIcon shapes = VisualSvgIcon.Resolve("<svg viewBox='0 0 20 20'><line x1='0' y1='0' x2='20' y2='20' stroke='#ff0000'/><polyline points='0,0 10,10 20,0' stroke='blue' fill='none'/><polygon points='0,0 10,10 0,10' style='fill:#00ff00;opacity:.5'/><rect x='1' y='1' width='5' height='5' rx='1' transform='translate(2 2)'/></svg>");
        Equal(4, shapes.Shapes.Count);
        Equal<Color?>(Color.FromRgb(255, 0, 0), shapes.Shapes[0].Stroke);
        Equal<Color?>(Color.FromRgb(0, 255, 0), shapes.Shapes[2].Fill);
        Near(0.5, shapes.Shapes[2].Opacity, 1e-9);
        Near(3, shapes.Shapes[3].Geometry.Bounds.X, 1e-6);

        False(VisualSvgIcon.IsSvg("missing.png"));
        True(VisualSvgIcon.Resolve("<svg><path d='") is null);
        True(VisualSvgIcon.Resolve("data:image/png;base64,AAAA") is null);
        True(Geometry.Parse(VisualSvgIcon.NormalizePath("M1.5.7l-.4-1a1 1 0 011 1")).Bounds.Width > 0);
    }

    [Test]
    public void SvgIconsAreTinted()
    {
        var chip = new ChipLabel { Text = "Ready", Icon = UrlEncoded(Square), Tone = ChipTone.Success };
        var kpi = new KpiPanel { Title = "REVENUE", Value = "1", Icon = Base64(Square), Tone = KpiTone.Danger, Width = 270, Height = 120 };
        var segments = new SegmentedButton();
        segments.Items.Add(new Segment { Text = "Day", Icon = "M0 0h24v24H0z" });
        var empty = new EmptyState { Icon = Square, Width = 300, Height = 160 };
        var window = Host(new StackPanel { Children = { chip, kpi, segments, empty } }, 320, 520);
        Color success = ModernTheme.Get(chip, "ChipLabel.Success", "#008E50", "#4ADE96");

        // The chip icon (14 px, after the 10 px padding) is filled with the tone.
        Point p = PointIn(chip, new Point(11 + 7, chip.ActualHeight / 2));
        True(Close(success, PixelAt(window, (int)p.X, (int)p.Y)), "chip icon " + PixelAt(window, (int)p.X, (int)p.Y));
        Rect icon = kpi.IconBounds;
        p = PointIn(kpi, new Point(icon.X + (icon.Width / 2), icon.Y + (icon.Height / 2)));
        True(Close(KpiPanel.ToneColor(kpi, KpiTone.Danger), PixelAt(window, (int)p.X, (int)p.Y)), "kpi icon");
        True(segments.GetOptionControl(segments.Items[0]).ActualWidth > 50, "the segment measures its icon");
        p = PointIn(empty, new Point(empty.ActualWidth / 2, (empty.ActualHeight / 2) - 30));
        Color art = PixelAt(window, (int)p.X, (int)p.Y);
        True(Close(ModernTheme.Get(empty, "EmptyState.Muted", "#8994AA", "#97A2B6"), art), "empty state art " + art);
    }

    /// <summary>An SVG icon as a WPF Drawing / DrawingImage (vector) for Image elements and menus.</summary>
    [Test]
    public void SvgIconsConvertToDrawings()
    {
        VisualSvgIcon icon = VisualSvgIcon.Resolve(Triangle);
        Drawing drawing = icon.ToDrawing(Brushes.Red);
        True(drawing.IsFrozen);
        Equal(new Rect(0, 0, 24, 24), drawing.Bounds);
        ImageSource image = VisualSvgIcon.Resolve(Square).ToImageSource(Colors.Blue);
        Near(10, image.Width);
        Near(10, image.Height);

        var host = new Image { Source = image, Width = 40, Height = 40, Stretch = Stretch.Fill };
        HeadlessWindow window = Host(new Grid { Children = { host } }, 80, 80);
        Point center = CenterOf(host);
        Color c = PixelAt(window, (int)center.X, (int)center.Y);
        Equal(Colors.Blue, c);
        CloseWindows();
    }

    [Test]
    public void BitmapImagesRender()
    {
        string png = RedPng();
        var avatar = new Avatar { Text = "Nadia Duarte", ImageSource = png, AvatarSize = 40 };
        var chip = new ChipLabel { Text = "Image", Icon = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(png)) };
        var window = Host(new StackPanel { Children = { avatar, chip } }, 200, 100);
        Point p = PointIn(avatar, new Point(20, 20));
        Equal(Colors.Red, PixelAt(window, (int)p.X, (int)p.Y));
        p = PointIn(chip, new Point(11 + 7, chip.ActualHeight / 2));
        Equal(Colors.Red, PixelAt(window, (int)p.X, (int)p.Y));
    }

    [Test]
    public void ChartModelsBindInXaml()
    {
        const string xaml = """
            <m:ChartView xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:m="clr-namespace:System.Windows.Controls;assembly=WpfNt.Modern" Width="300" Height="200">
              <m:ChartView.Series>
                <m:ChartSeries Name="{Binding SeriesName}" Color="{Binding SeriesColor}" Visible="{Binding Shown}">
                  <m:ChartSeries.Points>
                    <m:ChartPoint Category="A" Value="{Binding First}" />
                    <m:ChartPoint Category="B" Value="2" />
                  </m:ChartSeries.Points>
                </m:ChartSeries>
              </m:ChartView.Series>
            </m:ChartView>
            """;
        var chart = (ChartView)XamlReader.Parse(xaml);
        var model = new { SeriesName = "Person", SeriesColor = Colors.Teal, Shown = true, First = 7d, AxisTitle = "Score" };
        chart.DataContext = model;
        System.Windows.Data.BindingOperations.SetBinding(chart.YAxis, ChartAxis.TitleProperty, new System.Windows.Data.Binding("AxisTitle"));
        Host(new StackPanel { Children = { chart } }, 320, 220);
        Equal("Person", chart.Series[0].Name);
        Equal(Colors.Teal, chart.Series[0].Color);
        Equal(7.0, chart.Series[0].Points[0].Value);
        Equal("Score", chart.YAxis.Title);
        Equal(7.0, chart.RenderedPoints[0][0].Value);

        // Code still works as before, and model edits re-render.
        chart.Series[0].Name = "Renamed";
        Equal("Renamed", chart.Series[0].Name);
        chart.Series[0].Points[1].Value = 5;
        Equal(5.0, chart.RenderedPoints[0][1].Value);
        Throws<ArgumentOutOfRangeException>(() => chart.Series[0].InnerRadius = 2);
    }

    [Test]
    public void Snapshot()
    {
        Snap("Icons", 520, 260, () =>
        {
            var chips = Row(8,
                new ChipLabel { Text = "Alert", Icon = Base64(Triangle), Tone = ChipTone.Warning },
                new ChipLabel { Text = "Path", Icon = "M3 12h18M12 3v18", Tone = ChipTone.Primary, Variant = ChipVariant.Filled },
                new ChipLabel { Text = "Image", Icon = RedPng() });
            var segments = new SegmentedButton { Appearance = SegmentAppearance.Pill };
            segments.Items.Add(new Segment { Text = "Alerts", Icon = UrlEncoded(Triangle) });
            segments.Items.Add(new Segment { Text = "Grid", Icon = "M4 4h16v16H4zM4 12h16M12 4v16" });
            segments.SelectedIndex = 0;
            var kpi = new KpiPanel { Title = "ALERTS", Value = "12", Icon = Triangle, Tone = KpiTone.Warning, Width = 240, Height = 110 };
            var avatars = Row(8, new Avatar { Text = "Red", ImageSource = RedPng() }, new Avatar { Text = "Svg", ImageSource = Base64(Triangle) });
            return Column(12, chips, segments, new WrapPanel { Children = { kpi, avatars } });
        });
    }
}
