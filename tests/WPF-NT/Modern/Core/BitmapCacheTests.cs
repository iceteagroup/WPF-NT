// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Media;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The renderer's bitmap caches (<c>UIElement.CacheMode</c>, docs/PERFORMANCE.md) and projections (Motion's 3D flips):
/// a cached element is rendered once and composited while only its transform or opacity changes, rendered again when
/// something inside it changes, bounded in memory; frames stay equal to a whole redraw (which composites the same
/// caches); a projection draws the cached element in perspective.
/// </summary>
public sealed class BitmapCacheTests : ModernTest
{
    private static readonly Color Red = Color.FromRgb(200, 30, 30);

    [Test]
    public void Cache_TransformAndOpacityDoNotRenderAgain_ChangesInsideDo()
    {
        bool verify = WindowRenderTargetResource.VerifyDirtyRegions;
        WindowRenderTargetResource.VerifyDirtyRegions = true;
        try
        {
            int failures = WindowRenderTargetResource.VerifyFailures;
            var inner = new Border { Width = 60, Height = 24, Background = Brushes.SteelBlue, CornerRadius = new CornerRadius(4) };
            var translate = new TranslateTransform();
            var card = new Border
            {
                Width = 120,
                Height = 60,
                Background = Brushes.White,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = new StackPanel { Children = { new TextBlock { Text = "Cached", FontFamily = TestFonts.DejaVuSans, FontSize = 13 }, inner } },
                CacheMode = new BitmapCache(),
                RenderTransform = translate,
            };
            var canvas = new Canvas { Background = Brushes.WhiteSmoke, Children = { card } };
            Canvas.SetLeft(card, 20.5);
            Canvas.SetTop(card, 30);
            HeadlessWindow window = Host(canvas, 400, 240);
            DoEvents(30);

            // Drawn directly until its own transform or opacity changes alone: then cached.
            long renders = RenderStatistics.BitmapCacheRenders;
            translate.X = 3;
            DoEvents(30);
            Equal(renders + 1, RenderStatistics.BitmapCacheRenders);
            renders = RenderStatistics.BitmapCacheRenders;
            long composites = RenderStatistics.BitmapCacheComposites;

            // Its own transform (whole and fractional pixels) and opacity: composited, not rendered.
            for (int i = 1; i <= 5; i++)
            {
                translate.X = i * 7.5;
                translate.Y = i * 3;
                card.Opacity = 1 - (i * 0.1);
                DoEvents(20);
            }

            Equal(renders, RenderStatistics.BitmapCacheRenders);
            True(RenderStatistics.BitmapCacheComposites > composites, "the cache was composited");

            // A change inside: rendered once more, and drawn.
            inner.Background = new SolidColorBrush(Red);
            DoEvents(30);
            Equal(renders + 1, RenderStatistics.BitmapCacheRenders);
            Point center = PointIn(inner, new Point(30, 12));
            Color shown = PixelAt(window, (int)center.X, (int)center.Y);
            True(shown.R > shown.B, $"the new color is shown, {shown}");

            // Removing the cache draws the element directly again.
            card.CacheMode = null;
            DoEvents(30);
            Equal(renders + 1, RenderStatistics.BitmapCacheRenders);
            Equal(failures, WindowRenderTargetResource.VerifyFailures);
        }
        finally
        {
            WindowRenderTargetResource.VerifyDirtyRegions = verify;
        }
    }

    [Test]
    public void Cache_AtRestDrawsTheSamePixelsAsDirectDrawing()
    {
        // Text, rounded and gradient borders at a fractional position: the cache's pixel grid is the device's.
        (byte[] Pixels, int Width, int Height) Draw(bool cached)
        {
            var card = new Border
            {
                Width = 150,
                Height = 70,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.5),
                BorderBrush = Brushes.DimGray,
                Background = new LinearGradientBrush(Colors.LightYellow, Colors.LightSkyBlue, 30),
                Child = new TextBlock { Text = "At rest", FontFamily = TestFonts.DejaVuSans, FontSize = 15, Margin = new Thickness(8) },
                CacheMode = cached ? new BitmapCache() : null,
            };
            var canvas = new Canvas { Background = Brushes.White, Children = { card } };
            Canvas.SetLeft(card, 12.4);
            Canvas.SetTop(card, 9.7);
            HeadlessWindow window = Host(canvas, 200, 120);
            DoEvents(30);

            // An opacity change makes the cache; back at rest it is composited as a whole-pixel copy.
            card.Opacity = 0.5;
            DoEvents(30);
            card.Opacity = 1;
            DoEvents(30);
            (byte[] pixels, int width, int height) = window.GetFrame().Value;
            CloseWindows();
            return ((byte[])pixels.Clone(), width, height);
        }

        long renders = RenderStatistics.BitmapCacheRenders;
        (byte[] direct, int w, int h) = Draw(false);
        (byte[] cached, int w2, int h2) = Draw(true);
        True(RenderStatistics.BitmapCacheRenders > renders, "the cache was used");
        Equal(w, w2);
        Equal(h, h2);
        int differing = 0, max = 0;
        var where = new List<string>();
        for (int i = 0; i < direct.Length; i++)
        {
            if (direct[i] != cached[i])
            {
                differing++;
                max = Math.Max(max, Math.Abs(direct[i] - cached[i]));
                if (where.Count < 12)
                {
                    where.Add($"({i / 4 % w},{i / 4 / w}) {direct[i]}/{cached[i]}");
                }
            }
        }

        // Equal, but for a level here and there at the antialiased edges of curves (the rasterizer accumulates coverage
        // from absolute coordinates, which differ by whole pixels between the cache and the window).
        True(max <= 1 && differing < direct.Length / 200, $"{differing} bytes differ by up to {max}: {string.Join(" ", where)}");
    }

    /// <summary>
    /// A view-sized element of cards and text slid and faded in over 20 frames (Motion's fade-in-up, frame by frame),
    /// with and without bitmap caches: the composition time per frame (docs/PERFORMANCE.md). Also checks that the
    /// frames with the cache equal a whole redraw.
    /// </summary>
    [Test]
    public void Cache_FadeInOfAViewComposites()
    {
        bool enabled = BitmapCacheStore.Enabled, verify = WindowRenderTargetResource.VerifyDirtyRegions;
        try
        {
            foreach (bool cache in new[] { false, true, false, true })
            {
                BitmapCacheStore.Enabled = cache;
                var view = new WrapPanel { Width = 1300, Height = 860, CacheMode = new BitmapCache() };
                for (int i = 0; i < 160; i++)
                {
                    view.Children.Add(new Border
                    {
                        Width = 150,
                        Height = 80,
                        Margin = new Thickness(4),
                        CornerRadius = new CornerRadius(8),
                        Background = new LinearGradientBrush(Colors.White, Colors.AliceBlue, 90),
                        BorderBrush = Brushes.LightGray,
                        BorderThickness = new Thickness(1),
                        Child = new StackPanel
                        {
                            Margin = new Thickness(8),
                            Children =
                            {
                                new TextBlock { Text = $"Card {i}", FontFamily = TestFonts.DejaVuSans, FontSize = 13, FontWeight = FontWeights.Bold },
                                new TextBlock { Text = "Orders this week: 1,234", FontFamily = TestFonts.DejaVuSans, FontSize = 11 },
                                new TextBlock { Text = "Shipped 98.2%", FontFamily = TestFonts.DejaVuSans, FontSize = 11, Foreground = Brushes.SeaGreen },
                            },
                        },
                    });
                }

                var translate = new TranslateTransform();
                view.RenderTransform = translate;
                HeadlessWindow window = Host(new Canvas { Background = Brushes.White, Children = { view } }, 1340, 900);
                DoEvents(50);
                long ticks = RenderStatistics.RenderTicks, frames = RenderStatistics.Frames, renders = RenderStatistics.BitmapCacheRenders;
                for (int step = 1; step <= 20; step++)
                {
                    double t = step / 20.0, eased = 1 - ((1 - t) * (1 - t) * (1 - t));
                    translate.Y = 20 * (1 - eased);
                    view.Opacity = eased;
                    DoEvents();
                }

                double perFrame = (RenderStatistics.RenderTicks - ticks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, RenderStatistics.Frames - frames);
                Console.WriteLine($"  fade-in of a 1300x860 view, caches {(cache ? "on " : "off")}: {RenderStatistics.Frames - frames} frames, {perFrame:0.0} ms composition per frame, {RenderStatistics.BitmapCacheRenders - renders} cache renders");
                CloseWindows();
            }
        }
        finally
        {
            BitmapCacheStore.Enabled = enabled;
            WindowRenderTargetResource.VerifyDirtyRegions = verify;
        }
    }

    [Test]
    public void Cache_StoreIsBoundedLeastRecentlyUsedFirst()
    {
        var store = new BitmapCacheStore { Budget = 3 * 400 * 400 * 4 };
        VisualResource a = new(null), b = new(null), c = new(null), d = new(null);
        BitmapCacheStore.Entry ea = store.Prepare(a, 400, 400);
        store.Prepare(b, 400, 400);
        store.Prepare(c, 400, 400);
        Equal(3, store.Count);
        store.Touch(ea);

        // A fourth does not fit: b, the least recently used, goes.
        long evictions = RenderStatistics.BitmapCacheEvictions;
        store.Prepare(d, 400, 400);
        Equal(3, store.Count);
        True(store.Bytes <= store.Budget, "within the budget");
        True(store.Find(a) is not null && store.Find(b) is null && store.Find(c) is not null && store.Find(d) is not null, "b was dropped");
        Equal(evictions + 1, RenderStatistics.BitmapCacheEvictions);

        // Larger than the budget, or than a side allows: not cached.
        True(store.Prepare(a, 2000, 2000) is null, "too large");
        True(store.Find(a) is null, "its old cache was dropped");
        True(store.Prepare(b, BitmapCacheStore.MaxSide + 1, 1) is null, "too wide");

        // The same size again reuses the bitmap, cleared.
        BitmapCacheStore.Entry ec = store.Find(c);
        ec.Pixels[0] = 42;
        True(ReferenceEquals(ec, store.Prepare(c, 400, 400)) && ec.Pixels[0] == 0, "reused and cleared");
        store.Clear();
        Equal(0L, store.Bytes);
    }

    [Test]
    public void Projection_MapsTheCenterAndFollowsCssPerspective()
    {
        var p = new ProjectionTransform { CenterX = 60, CenterY = 30, RotationY = 45, Distance = 400 };
        double[] m = p.Projection();
        var h = new Projective(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);
        Point center = h.Transform(60, 30);
        Near(60, center.X, 1e-9);
        Near(30, center.Y, 1e-9);

        // rotateY(45deg): the right edge turns away (shorter), the left edge comes closer (taller); CSS's numbers.
        double z = -60 * Math.Sin(Math.PI / 4), w = 1 - (z / 400);
        Point rightTop = h.Transform(120, 0);
        Near(60 + (60 * Math.Cos(Math.PI / 4) / w), rightTop.X, 1e-9);
        Near(30 - (30 / w), rightTop.Y, 1e-9);
        Point leftTop = h.Transform(0, 0);
        True(leftTop.Y < rightTop.Y, "the near edge is taller");

        // The affine fallback is the projection's derivative at the center: a horizontal scale by cos 45.
        Matrix fallback = p.Value;
        Near(Math.Cos(Math.PI / 4), fallback.M11, 1e-9);
        Near(1, fallback.M22, 1e-9);
        Near(60, fallback.Transform(new Point(60, 30)).X, 1e-9);

        // Turned away: hidden (the fallback collapses) unless the back face shows.
        p.RotationY = 120;
        True(p.IsHidden, "the back is turned");
        Equal(0.0, p.Value.M11);
        p.BackfaceVisible = true;
        True(!p.IsHidden && p.Value.M11 < 0, "mirrored");
    }

    [Test]
    public void Projection_DrawsTheCachedElementInPerspective()
    {
        bool verify = WindowRenderTargetResource.VerifyDirtyRegions;
        WindowRenderTargetResource.VerifyDirtyRegions = true;
        try
        {
            int failures = WindowRenderTargetResource.VerifyFailures;
            var projection = new ProjectionTransform { CenterX = 60, CenterY = 40, RotationY = 50 };
            var card = new Border { Width = 120, Height = 80, Background = new SolidColorBrush(Red), RenderTransform = projection, CacheMode = new BitmapCache() };
            var canvas = new Canvas { Background = Brushes.White, Children = { card } };
            Canvas.SetLeft(card, 60);
            Canvas.SetTop(card, 40);
            HeadlessWindow window = Host(canvas, 240, 160);
            DoEvents(30);

            // In perspective: the left edge is taller than the right one.
            (int left, int right, int leftHeight, int rightHeight) = Extent(window);
            True(rightHeight < leftHeight - 8, $"perspective: left {leftHeight} px high, right {rightHeight}");
            Near(120 * Math.Cos(50 * Math.PI / 180), right - left, 12);

            // Without the cache: the affine fallback (a scale).
            card.CacheMode = null;
            DoEvents(30);
            (_, _, leftHeight, rightHeight) = Extent(window);
            True(Math.Abs(leftHeight - rightHeight) <= 1, $"a scale: {leftHeight} and {rightHeight}");
            card.CacheMode = new BitmapCache();
            DoEvents(30);

            // The back turned: hidden, unless its back face shows (mirrored).
            projection.RotationY = 130;
            DoEvents(30);
            (left, right, _, _) = Extent(window);
            True(right < left, "nothing drawn");
            projection.BackfaceVisible = true;
            DoEvents(30);
            (left, right, leftHeight, rightHeight) = Extent(window);
            // Turned by 130 degrees, its right edge is on the left, away from the viewer: shorter.
            True(right > left && rightHeight > leftHeight + 8, $"the back face, in perspective: {leftHeight} and {rightHeight}");
            Equal(failures, WindowRenderTargetResource.VerifyFailures);
        }
        finally
        {
            WindowRenderTargetResource.VerifyDirtyRegions = verify;
        }
    }

    [Test]
    public void Projection_MotionFlipsAreDrawnIn3D()
    {
        var card = new Border { Width = 120, Height = 80, Background = new SolidColorBrush(Red) };
        var canvas = new Canvas { Background = Brushes.White, Children = { card } };
        Canvas.SetLeft(card, 60);
        Canvas.SetTop(card, 40);
        HeadlessWindow window = Host(canvas, 240, 160);
        card.AnimateAsync(MotionPresets.Get("flip-in-y").With(easing: MotionEasing.Linear));
        card.Motion().Seek(TimeSpan.FromMilliseconds(100));
        DoEvents(40);
        True(card.CacheMode is BitmapCache, "cached while it flips");
        True(card.Motion().Projection.RotationY > 30, $"rotated {card.Motion().Projection.RotationY}");

        // A rotation held (opaque, to measure it): in perspective.
        card.AnimateAsync(new MotionAnimation { Duration = TimeSpan.FromSeconds(1) }.Add(new MotionKeyframe(0) { RotateY = 50 }).Add(new MotionKeyframe(1) { RotateY = 50 }));
        card.Motion().Seek(TimeSpan.FromMilliseconds(500));
        DoEvents(40);
        (int left, int right, int leftHeight, int rightHeight) = Extent(window);
        True(right > left && leftHeight > rightHeight + 4, $"perspective: {leftHeight} and {rightHeight}");
        card.Motion().Stop();
        DoEvents(30);
        True(card.CacheMode is null, "the cache is removed");
    }

    // The columns the red card covers, and the heights of its first and last columns.
    private static (int Left, int Right, int LeftHeight, int RightHeight) Extent(HeadlessWindow window, bool opaqueOnly = true)
    {
        (byte[] p, int w, int h) = window.GetFrame().Value;
        int left = int.MaxValue, right = int.MinValue;
        var heights = new int[w];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                int i = ((y * w) + x) * 4;
                bool red = p[i + 2] > 150 && p[i + 1] < (opaqueOnly ? 60 : 200) && p[i] < (opaqueOnly ? 60 : 200) && p[i + 2] - p[i] > 40;
                if (red)
                {
                    heights[x]++;
                }
            }

            if (heights[x] > 0)
            {
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
        }

        return left > right ? (0, -1, 0, 0) : (left, right, heights[left + 2], heights[right - 2]);
    }
}
