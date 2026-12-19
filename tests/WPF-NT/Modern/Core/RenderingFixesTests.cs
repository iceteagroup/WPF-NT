// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The rendering gaps of docs/ROADMAP.md (wave 1): animated transform sub-properties drawn by the composition engine,
/// hit testing of elements with effects, glyph outlines, point-at-length and geometry-to-geometry hit tests, and
/// render targets made from a bitmap (<c>RenderTargetBitmap.Clone</c>).
/// </summary>
public sealed class RenderingFixesTests : ModernTest
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly Color Red = Color.FromRgb(0xFF, 0, 0);

    private static bool IsRed(Color c) => c.R > 200 && c.G < 60 && c.B < 60;

    private static bool IsWhite(Color c) => c.R > 230 && c.G > 230 && c.B > 230;

    // 1. Animations of transform sub-properties inside templates.

    /// <summary>
    /// A template whose trigger animates <c>RenderTransform.(TranslateTransform.X)</c> of a part: the part is drawn at
    /// the animated position (the composition engine reads the animated value resource, not the base value).
    /// </summary>
    [Test]
    public void TemplateTranslateAnimation_IsDrawnAtTheAnimatedPosition()
    {
        var toggle = (ToggleButton)XamlReader.Parse($$"""
            <ToggleButton xmlns="{{Presentation}}" Width="200" Height="40" HorizontalAlignment="Left" VerticalAlignment="Top">
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <Grid Background="White">
                    <Border x:Name="Thumb" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Width="20" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top" Background="Red">
                      <Border.RenderTransform><TranslateTransform X="0" /></Border.RenderTransform>
                    </Border>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True">
                      <Trigger.EnterActions>
                        <BeginStoryboard>
                          <Storyboard>
                            <DoubleAnimation Storyboard.TargetName="Thumb" Storyboard.TargetProperty="RenderTransform.(TranslateTransform.X)"
                                             To="100" Duration="0:0:0.1" />
                          </Storyboard>
                        </BeginStoryboard>
                      </Trigger.EnterActions>
                      <Trigger.ExitActions>
                        <BeginStoryboard>
                          <Storyboard>
                            <DoubleAnimation Storyboard.TargetName="Thumb" Storyboard.TargetProperty="RenderTransform.(TranslateTransform.X)"
                                             To="0" Duration="0:0:0.1" />
                          </Storyboard>
                        </BeginStoryboard>
                      </Trigger.ExitActions>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            """);
        HeadlessWindow window = Host(toggle, 240, 60);
        True(IsRed(PixelAt(window, 10, 10)), "the thumb starts at the left");
        True(IsWhite(PixelAt(window, 110, 10)), "nothing is drawn at the end position yet");

        toggle.IsChecked = true;
        Wait(400);
        var thumb = (Border)toggle.Template.FindName("Thumb", toggle);
        Near(100, ((TranslateTransform)thumb.RenderTransform).X, 0.01);
        Snapshot(window, "Core", "rendering-template-translate");
        True(IsRed(PixelAt(window, 110, 10)), "the thumb is drawn at the animated position");
        True(IsWhite(PixelAt(window, 10, 10)), "the thumb is no longer drawn at the left");

        toggle.IsChecked = false;
        Wait(400);
        True(IsRed(PixelAt(window, 10, 10)), "the thumb is drawn back at the left");
        True(IsWhite(PixelAt(window, 110, 10)), "the end position is cleared");
    }

    /// <summary>A storyboard animating <c>(RotateTransform.Angle)</c> and <c>(ScaleTransform.ScaleX)</c> of a transform group.</summary>
    [Test]
    public void RotateAndScaleAnimations_InATransformGroup_AreDrawn()
    {
        var bar = new Rectangle { Width = 80, Height = 10, Fill = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 45, 0, 0) };
        var rotate = new RotateTransform(0, 40, 5);
        var scale = new ScaleTransform(1, 1, 40, 5);
        bar.RenderTransform = new TransformGroup { Children = { scale, rotate } };
        var root = new Grid { Background = Brushes.White, Children = { bar } };
        HeadlessWindow window = Host(root, 100, 100);
        True(IsRed(PixelAt(window, 15, 50)), "horizontal bar before the animation");

        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(90, TimeSpan.FromMilliseconds(100)));
        Wait(400);
        Snapshot(window, "Core", "rendering-rotate");
        True(IsWhite(PixelAt(window, 15, 50)), "the bar's left end moved");
        True(IsRed(PixelAt(window, 50, 15)), "the bar is vertical");

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.5, TimeSpan.FromMilliseconds(100)));
        Wait(400);
        True(IsWhite(PixelAt(window, 50, 15)), "the vertical bar is half as long");
        True(IsRed(PixelAt(window, 50, 35)), "its middle is still drawn");
    }

    /// <summary>DrawingContext's overloads with animation clocks (the <c>Draw*Animate</c> render data instructions).</summary>
    [Test]
    public void DrawingContextClockAnimations_AreDrawn()
    {
        var center = new PointAnimation(new Point(20, 30), new Point(80, 30), TimeSpan.FromMilliseconds(100)).CreateClock();
        var radius = new DoubleAnimation(5, 10, TimeSpan.FromMilliseconds(100)).CreateClock();
        var rect = new RectAnimation(new Rect(0, 50, 10, 10), new Rect(60, 50, 30, 10), TimeSpan.FromMilliseconds(100)).CreateClock();
        var element = new ClockDrawing(dc =>
        {
            dc.DrawEllipse(Brushes.Red, null, new Point(20, 30), center, 5, radius, 5, radius);
            dc.DrawRectangle(Brushes.Red, null, new Rect(0, 50, 10, 10), rect);
        });
        HeadlessWindow window = Host(new Grid { Background = Brushes.White, Children = { element } }, 100, 80);
        Wait(400);
        True(IsWhite(PixelAt(window, 20, 30)), "the ellipse left its start");
        True(IsRed(PixelAt(window, 80, 30)) && IsRed(PixelAt(window, 88, 30)), "the ellipse is at its end, with the end radius");
        True(IsWhite(PixelAt(window, 5, 55)), "the rectangle left its start");
        True(IsRed(PixelAt(window, 85, 55)), "the rectangle is at its end");
    }

    private sealed class ClockDrawing : FrameworkElement
    {
        private readonly Action<DrawingContext> _draw;

        public ClockDrawing(Action<DrawingContext> draw) => _draw = draw;

        protected override void OnRender(DrawingContext drawingContext) => _draw(drawingContext);
    }

    // 2. Hit testing of elements with effects.

    [Test]
    public void ButtonWithDropShadowEffect_ReceivesClicks()
    {
        int clicks = 0;
        var button = new Button
        {
            Content = "Shadow",
            Width = 120,
            Height = 40,
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 3, Opacity = 0.5 },
        };
        button.Click += (_, _) => clicks++;
        var border = new Border { Width = 80, Height = 30, Background = Brushes.LightBlue, Effect = new DropShadowEffect(), Margin = new Thickness(0, 10, 0, 0) };
        int downs = 0;
        border.MouseLeftButtonDown += (_, _) => downs++;
        HeadlessWindow window = Host(new StackPanel { Margin = new Thickness(20), Children = { button, border } }, 200, 160);

        Equal(button, VisualTreeHelper.HitTest((Visual)PresentationSource.FromVisual(button).RootVisual, PointIn(button, new Point(60, 20)))?.VisualHit is DependencyObject d ? FindAncestor<Button>(d) : null);
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);

        p = CenterOf(border);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, downs);
    }

    /// <summary>
    /// A switch-like template whose thumb (a rounded border with a shared, frozen drop shadow from resources) sits over
    /// the track: clicks on the thumb toggle the button.
    /// </summary>
    [Test]
    public void TemplatePartWithSharedDropShadow_ReceivesClicks()
    {
        var toggle = (ToggleButton)XamlReader.Parse($$"""
            <ToggleButton xmlns="{{Presentation}}" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" HorizontalAlignment="Left" SnapsToDevicePixels="True">
              <ToggleButton.Resources>
                <DropShadowEffect x:Key="Shadow" BlurRadius="8" ShadowDepth="3" Direction="270" Opacity="0.18" Color="Black" />
              </ToggleButton.Resources>
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <Grid Background="Transparent">
                    <Grid x:Name="Switch" Width="51" Height="31">
                      <Border x:Name="Track" CornerRadius="15.5" Background="LightGray" />
                      <Border x:Name="Thumb" Width="27" Height="27" Margin="2,2,0,2" CornerRadius="13.5" HorizontalAlignment="Left"
                              Background="White" BorderBrush="#20000000" BorderThickness="0.5" Effect="{StaticResource Shadow}" />
                    </Grid>
                  </Grid>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            """);
        HeadlessWindow window = Host(new StackPanel { Margin = new Thickness(10), Children = { toggle } }, 120, 60);
        var thumb = (Border)toggle.Template.FindName("Thumb", toggle);
        Point p = CenterOf(thumb);
        var hit = VisualTreeHelper.HitTest((Visual)PresentationSource.FromVisual(toggle).RootVisual, p)?.VisualHit;
        True(hit is not null && FindAncestor<Border>((DependencyObject)hit) == thumb, $"hit {hit}");
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(true, toggle.IsChecked);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(false, toggle.IsChecked);
    }

    /// <summary>A button inside a shadowed card of a transparent popup.</summary>
    [Test]
    public void ButtonInShadowedPopupCard_ReceivesClicks()
    {
        var target = new Button { Content = "In popup", Width = 100, Height = 30, Margin = new Thickness(12) };
        int clicks = 0;
        target.Click += (_, _) => clicks++;
        var card = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(13), Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Opacity = 0.2 }, Child = target };
        var anchor = new Button { Content = "Anchor" };
        var popup = new Popup { AllowsTransparency = true, PlacementTarget = anchor, Child = new Grid { Margin = new Thickness(8), Children = { card } } };
        Host(new StackPanel { Children = { anchor } }, 300, 200);
        popup.IsOpen = true;
        DoEvents();
        HeadlessWindow popupWindow = Windowing.Windows.Last();
        Equal(PlatformWindowKind.Popup, popupWindow.Kind);
        Point p = PointIn(target, new Point(50, 15));
        popupWindow.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
        popup.IsOpen = false;
    }

    private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        while (d is not null and not T)
        {
            d = VisualTreeHelper.GetParent(d);
        }

        return d as T;
    }

    // 3. Glyph outlines.

    [Test]
    public void FormattedText_BuildGeometry_ReturnsGlyphOutlines()
    {
        var text = new FormattedText("Hello", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, TestTypeface(), 40, Brushes.Black, 1.0);
        Geometry geometry = text.BuildGeometry(new Point(10, 5));
        True(!geometry.IsEmpty(), "the geometry has the glyph outlines");
        Rect bounds = geometry.Bounds;
        True(bounds.Left >= 10 && bounds.Left < 20, $"left {bounds.Left}");
        True(bounds.Width > 60 && bounds.Width <= text.Width + 2, $"width {bounds.Width} of {text.Width}");
        True(bounds.Top > 5 && bounds.Bottom <= 5 + text.Height + 1, $"vertical {bounds}");
        True(bounds.Height > 20, $"height {bounds.Height}");

        // The outline is filled where the glyphs are: the stem of the 'H'.
        Rect h = text.BuildHighlightGeometry(new Point(10, 5), 0, 1).Bounds;
        True(geometry.FillContains(new Point(h.Left + (h.Width * 0.2), bounds.Top + (bounds.Height / 2))), "inside the H's stem");
        True(!geometry.FillContains(new Point(h.Left + (h.Width / 2), bounds.Top + 2)), "between the H's stems, at the top");

        // Drawn as a Path, it matches the text's ink.
        var path = new System.Windows.Shapes.Path { Data = geometry, Fill = Brushes.Red };
        HeadlessWindow window = Host(new Canvas { Background = Brushes.White, Children = { path } }, 200, 70);
        Snapshot(window, "Core", "rendering-text-geometry");
        int red = 0;
        for (int y = 0; y < 70; y++)
        {
            for (int x = 0; x < 200; x++)
            {
                red += IsRed(PixelAt(window, x, y)) ? 1 : 0;
            }
        }

        True(red > 300, $"red pixels: {red}");
    }

    [Test]
    public void GlyphRun_BuildGeometry_IsPlacedAtTheBaselineOrigin()
    {
        True(TestTypeface().TryGetGlyphTypeface(out GlyphTypeface glyphs), "a glyph typeface");
        ushort index = glyphs.CharacterToGlyphMap['I'];
        double advance = glyphs.AdvanceWidths[index] * 50;
        var run = new GlyphRun(glyphs, 0, false, 50, 1.0f, new[] { index, index }, new Point(20, 60), new[] { advance, advance }, null, null, null, null, null, null);
        Geometry geometry = run.BuildGeometry();
        True(!geometry.IsEmpty(), "outline");
        Rect bounds = geometry.Bounds;
        Near(60, bounds.Bottom, 1.5);
        True(bounds.Top < 60 - (glyphs.CapsHeight * 50 * 0.9), $"cap height: {bounds}");
        True(bounds.Left >= 20 && bounds.Right <= 20 + (2 * advance), $"horizontal: {bounds}");

        // Two glyphs: two separate stems.
        // Two glyphs: two stems, with the side bearings between them.
        True(!geometry.FillContains(new Point(20 + advance, bounds.Top + (bounds.Height / 2))), "between the glyphs");
        True(geometry.FillContains(new Point(20 + (advance / 2), bounds.Top + (bounds.Height / 2))), "the first stem");
        True(geometry.FillContains(new Point(20 + (advance * 1.5), bounds.Top + (bounds.Height / 2))), "the second stem");
        Geometry single = glyphs.GetGlyphOutline(index, 50, 50);
        True(!single.IsEmpty() && single.Bounds.Bottom <= 0.5 && single.Bounds.Top < -30, $"glyph outline relative to the baseline: {single.Bounds}");

        // Sideways (vertical text): the glyph lies along the run, its top at the run's start, across the baseline.
        var sideways = new GlyphRun(glyphs, 0, true, 50, 1.0f, new[] { index }, new Point(0, 0), new[] { glyphs.AdvanceHeights[index] * 50 }, null, null, null, null, null, null);
        Rect rotated = sideways.BuildGeometry().Bounds;
        True(rotated.Width > rotated.Height * 2, $"rotated: {rotated}");
        True(rotated.Left >= -0.5 && rotated.Top < 0 && rotated.Bottom > 0, $"placed: {rotated}");
    }

    /// <summary>A typeface with outlines on this machine: DejaVu Sans, else the first installed one.</summary>
    private static Typeface TestTypeface()
    {
        var dejaVu = new Typeface("DejaVu Sans");
        if (dejaVu.TryGetGlyphTypeface(out _))
        {
            return dejaVu;
        }

        return Fonts.SystemTypefaces.First(t => t.TryGetGlyphTypeface(out GlyphTypeface g) && g.CharacterToGlyphMap.ContainsKey('H'));
    }

    // 4. Point at length and geometry-to-geometry hit testing.

    [Test]
    public void PathGeometry_GetPointAtFractionLength()
    {
        PathGeometry line = PathGeometry.CreateFromGeometry(new LineGeometry(new Point(0, 0), new Point(100, 0)));
        line.GetPointAtFractionLength(0.25, out Point point, out Point tangent);
        Near(25, point.X, 0.01);
        Near(0, point.Y, 0.01);
        Near(1, tangent.X, 0.001);
        Near(0, tangent.Y, 0.001);

        // A rectangle's perimeter: 400; three-eighths is 150, on the right side going down.
        PathGeometry rect = PathGeometry.CreateFromGeometry(new RectangleGeometry(new Rect(0, 0, 100, 100)));
        rect.GetPointAtFractionLength(0.375, out point, out tangent);
        Near(100, point.X, 0.01);
        Near(50, point.Y, 0.01);
        Near(0, tangent.X, 0.001);
        Near(1, tangent.Y, 0.001);
        rect.GetPointAtFractionLength(1.0, out point, out _);
        Near(0, point.X, 0.01);
        Near(0, point.Y, 0.01);

        // A transform applies; a circle's quarter.
        var circle = new PathGeometry { Figures = { new PathFigure(new Point(100, 0), new PathSegment[] { new ArcSegment(new Point(-100, 0), new Size(100, 100), 0, false, SweepDirection.Clockwise, true), new ArcSegment(new Point(100, 0), new Size(100, 100), 0, false, SweepDirection.Clockwise, true) }, false) } };
        circle.Transform = new TranslateTransform(200, 200);
        circle.GetPointAtFractionLength(0.25, out point, out tangent);
        Near(200, point.X, 0.5);
        Near(300, point.Y, 0.5);
        Near(-1, tangent.X, 0.01);
        Near(0, tangent.Y, 0.05);
    }

    [Test]
    public void PathAnimations_FollowThePath()
    {
        // Halfway along a line: a long animation that began half its duration ago.
        var geometry = PathGeometry.CreateFromGeometry(new LineGeometry(new Point(10, 20), new Point(110, 20)));
        var translate = new TranslateTransform();
        var rect = new Rectangle { Width = 10, Height = 10, Fill = Brushes.Red, RenderTransform = translate };
        Host(new Canvas { Children = { rect } }, 200, 100);
        translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimationUsingPath
        {
            PathGeometry = geometry,
            Source = PathAnimationSource.X,
            Duration = TimeSpan.FromSeconds(10000),
            BeginTime = TimeSpan.FromSeconds(-5000),
        });
        DoEvents();

        // The running animation keeps rendering, so DoEvents can take up to its 10 s limit: 0.01 px per second.
        Near(60, translate.X, 0.2);

        // Along a path turning downwards, rotating with its tangent: at the end, 90 degrees.
        var corner = new PathGeometry { Figures = { new PathFigure(new Point(0, 0), new PathSegment[] { new LineSegment(new Point(50, 0), true), new LineSegment(new Point(50, 50), true) }, false) } };
        var matrix = new MatrixTransform();
        rect.RenderTransform = matrix;
        matrix.BeginAnimation(MatrixTransform.MatrixProperty, new MatrixAnimationUsingPath { PathGeometry = corner, DoesRotateWithTangent = true, Duration = TimeSpan.FromMilliseconds(50) });
        Wait(300);
        Matrix m = matrix.Matrix;
        Near(50, m.OffsetX, 0.01);
        Near(50, m.OffsetY, 0.01);
        Near(0, m.M11, 0.001);
        Near(1, m.M12, 0.001);

        corner.GetPointAtFractionLength(0.25, out Point point, out Point tangent);
        Near(25, point.X, 0.01);
        Near(0, point.Y, 0.01);
        Near(1, tangent.X, 0.001);
    }

    [Test]
    public void Geometry_FillContainsWithDetail()
    {
        var big = new RectangleGeometry(new Rect(0, 0, 100, 100));
        var small = new EllipseGeometry(new Point(50, 50), 10, 10);
        var crossing = new RectangleGeometry(new Rect(80, 80, 40, 40));
        var outside = new RectangleGeometry(new Rect(200, 200, 10, 10));
        Equal(IntersectionDetail.FullyContains, big.FillContainsWithDetail(small));
        Equal(IntersectionDetail.FullyInside, small.FillContainsWithDetail(big));
        Equal(IntersectionDetail.Intersects, big.FillContainsWithDetail(crossing));
        Equal(IntersectionDetail.Empty, big.FillContainsWithDetail(outside));
        True(big.FillContains(small), "FillContains(geometry)");
        True(!big.FillContains(crossing), "not fully contained");

        // A transformed geometry, and the stroke of a geometry (its widened outline).
        var moved = new EllipseGeometry(new Point(50, 50), 10, 10) { Transform = new TranslateTransform(300, 0) };
        Equal(IntersectionDetail.Empty, big.FillContainsWithDetail(moved));
        var pen = new Pen(Brushes.Black, 10);
        Equal(IntersectionDetail.Intersects, big.StrokeContainsWithDetail(pen, new RectangleGeometry(new Rect(-10, 40, 20, 20))));
        Equal(IntersectionDetail.FullyContains, big.StrokeContainsWithDetail(pen, new RectangleGeometry(new Rect(-2, 40, 4, 4))));
        Equal(IntersectionDetail.Empty, big.StrokeContainsWithDetail(pen, small));
    }

    [Test]
    public void VisualTreeHelper_GeometryHitTest_ReportsIntersectionDetails()
    {
        var a = new Rectangle { Width = 40, Height = 40, Fill = Brushes.Red };
        var b = new Rectangle { Width = 40, Height = 40, Fill = Brushes.Blue };
        Canvas.SetLeft(a, 10);
        Canvas.SetTop(a, 10);
        Canvas.SetLeft(b, 100);
        Canvas.SetTop(b, 10);
        var canvas = new Canvas { Background = Brushes.Transparent, Width = 200, Height = 100, Children = { a, b } };
        Host(canvas, 220, 120);

        var hits = new Dictionary<object, IntersectionDetail>();
        VisualTreeHelper.HitTest(
            canvas,
            null,
            r =>
            {
                hits[r.VisualHit] = ((GeometryHitTestResult)r).IntersectionDetail;
                return HitTestResultBehavior.Continue;
            },
            new GeometryHitTestParameters(new RectangleGeometry(new Rect(0, 0, 80, 80))));
        Equal(IntersectionDetail.FullyInside, hits.GetValueOrDefault(a));
        True(!hits.ContainsKey(b), "b is outside the hit area");
        // The canvas's background fully contains the hit geometry.
        Equal(IntersectionDetail.FullyContains, hits.GetValueOrDefault(canvas));
    }

    /// <summary>
    /// A Viewport3D's 2D bounds come from the projection of its models' 3D bounds (MIL3DCalcProjected2DBounds):
    /// laying out and hit testing a window with a Viewport3D works, though 3D content is not drawn yet.
    /// </summary>
    [Test]
    public void Viewport3D_ProjectedBounds()
    {
        var mesh = new System.Windows.Media.Media3D.MeshGeometry3D
        {
            Positions = new System.Windows.Media.Media3D.Point3DCollection { new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0) },
            TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
        };
        var model = new System.Windows.Media.Media3D.GeometryModel3D(mesh, new System.Windows.Media.Media3D.DiffuseMaterial(Brushes.Red));
        var viewport = new System.Windows.Controls.Viewport3D
        {
            Width = 200,
            Height = 200,
            Camera = new System.Windows.Media.Media3D.PerspectiveCamera(new System.Windows.Media.Media3D.Point3D(0, 0, 5), new System.Windows.Media.Media3D.Vector3D(0, 0, -1), new System.Windows.Media.Media3D.Vector3D(0, 1, 0), 90),
            Children = { new System.Windows.Media.Media3D.ModelVisual3D { Content = model } },
        };
        Host(new Canvas { Children = { viewport } }, 220, 220);

        // At distance 5 with a 90-degree field of view, the 2-unit square spans a fifth of the 200-pixel width.
        Rect bounds = VisualTreeHelper.GetDescendantBounds(viewport);
        Near(80, bounds.Left, 0.5);
        Near(120, bounds.Right, 0.5);
        Near(80, bounds.Top, 0.5);
        Near(120, bounds.Bottom, 0.5);

        // Behind the camera: nothing.
        model.Transform = new System.Windows.Media.Media3D.TranslateTransform3D(0, 0, 10);
        DoEvents();
        True(VisualTreeHelper.GetDescendantBounds(viewport).IsEmpty, "a model behind the camera has no 2D bounds");
    }

    // 5. Render targets made from bitmaps.

    [Test]
    public void RenderTargetBitmap_Clone_KeepsThePixels_AndRenders()
    {
        var rtb = new RenderTargetBitmap(20, 20, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Red, null, new Rect(0, 0, 10, 20));
        }

        rtb.Render(visual);
        var clone = (RenderTargetBitmap)rtb.Clone();
        Equal(Red, Pixel(clone, 5, 5));
        Equal(Colors.Transparent, Pixel(clone, 15, 5));

        var blue = new DrawingVisual();
        using (DrawingContext dc = blue.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Blue, null, new Rect(10, 0, 10, 20));
        }

        clone.Render(blue);
        Equal(Red, Pixel(clone, 5, 5));
        Equal(Colors.Blue, Pixel(clone, 15, 5));
        Equal(Colors.Transparent, Pixel(rtb, 15, 5));
    }

    private static Color Pixel(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[3] == 0 ? Colors.Transparent : Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }
}
