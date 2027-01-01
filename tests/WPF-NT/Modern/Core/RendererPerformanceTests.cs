// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The renderer's performance features (docs/PERFORMANCE.md) never change what is drawn: dirty-region frames equal a
/// whole redraw, culled content is what lies outside the clip, cached glyphs equal freshly rasterized ones.
/// </summary>
public sealed class RendererPerformanceTests : ModernTest
{
    private static readonly Type WindowTarget = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;

    private static bool Verify
    {
        get => (bool)WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        set => WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
    }

    private static int VerifyFailures => (int)WindowTarget.GetProperty("VerifyFailures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    /// <summary>
    /// Merging many changed rectangles gives those of comparing every pair again after each merge (the definition): the
    /// first pair whose union adds the least area, until none is free and at most six remain.
    /// </summary>
    [Test]
    public void DirtyRegions_MergedRectanglesAreThoseOfTheCheapestPairs()
    {
        var merge = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.DirtyRegions", throwOnError: true)!
            .GetMethod("Merge", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Action<List<System.Drawing.Rectangle>>>();
        var random = new Random(1);
        for (int run = 0; run < 600; run++)
        {
            // Anywhere, in the cells of a grid (many equal costs), and small ones that overlap or are empty.
            var rectangles = new List<System.Drawing.Rectangle>();
            for (int i = random.Next(60); i > 0; i--)
            {
                rectangles.Add((run % 3) switch
                {
                    0 => new(random.Next(1800), random.Next(900), random.Next(300), random.Next(200)),
                    1 => new(random.Next(8) * 225, random.Next(34) * 22, 70, 20),
                    _ => new(random.Next(12), random.Next(12), random.Next(5), random.Next(5)),
                });
            }

            var expected = rectangles.Where(r => r.Width > 0 && r.Height > 0).ToList();
            while (expected.Count > 1)
            {
                var (cost, a, b) = (from i in Enumerable.Range(0, expected.Count)
                                    from j in Enumerable.Range(i + 1, expected.Count - i - 1)
                                    select (Cost(expected[i], expected[j]), i, j)).MinBy(pair => pair.Item1);
                if (cost > 0 && expected.Count <= 6)
                {
                    break;
                }

                expected[a] = System.Drawing.Rectangle.Union(expected[a], expected[b]);
                expected.RemoveAt(b);
            }

            merge(rectangles);
            True(rectangles.SequenceEqual(expected), $"run {run}: {string.Join(" ", rectangles)} instead of {string.Join(" ", expected)}");
        }

        static long Area(System.Drawing.Rectangle r) => (long)r.Width * r.Height;
        static long Cost(System.Drawing.Rectangle a, System.Drawing.Rectangle b) =>
            Area(System.Drawing.Rectangle.Union(a, b)) - Area(a) - Area(b) + Area(System.Drawing.Rectangle.Intersect(a, b));
    }

    /// <summary>Whether rectangles cover more than half of a window counts every pixel once, wherever they are and overlap.</summary>
    [Test]
    public void DirtyRegions_CoverageCountsEachPixelOnce()
    {
        var covers = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.DirtyRegions", throwOnError: true)!
            .GetMethod("CoverMoreThanHalf", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Func<List<System.Drawing.Rectangle>, int, int, bool>>();
        var random = new Random(1);
        int more = 0;
        for (int run = 0; run < 600; run++)
        {
            // Widths on and off the 64 pixels of a word.
            int width = run % 4 == 0 ? 128 : random.Next(1, 200), height = random.Next(1, 40);
            var rectangles = new List<System.Drawing.Rectangle>();
            for (int i = random.Next(40); i > 0; i--)
            {
                int x = random.Next(width), y = random.Next(height);
                rectangles.Add(new(x, y, random.Next(Math.Min(width - x, 90) + 1), random.Next(Math.Min(height - y, 12) + 1)));
            }

            int pixels = Enumerable.Range(0, width * height).Count(p => rectangles.Exists(r => r.Contains(p % width, p / width)));
            bool expected = pixels > (long)width * height / 2;
            more += expected ? 1 : 0;
            True(covers(rectangles, width, height) == expected, $"run {run}: {pixels} of {width}x{height} covered");
        }

        True(more is > 100 and < 500, $"{more} of 600 cover more than half");
    }

    /// <summary>
    /// A frame that changes most of the window in many places is drawn whole, one that changes little is not, and both
    /// equal the whole redraw.
    /// </summary>
    [Test]
    public void DirtyRegions_ManyChangesOfMostOfTheWindowDrawItWhole()
    {
        bool verify = Verify;
        Verify = true;
        try
        {
            int failures = VerifyFailures;
            var cells = new System.Windows.Controls.Primitives.UniformGrid { Columns = 20, Rows = 10 };
            for (int i = 0; i < 200; i++)
            {
                cells.Children.Add(new Border { Background = Brushes.LightBlue, Child = new TextBlock { Text = $"{i}", FontFamily = TestFonts.DejaVuSans, FontSize = 10 } });
            }

            Host(cells, 400, 200);
            DoEvents(50);

            void Change(int count, Brush brush)
            {
                for (int i = 0; i < count; i++)
                {
                    var cell = (Border)cells.Children[i];
                    cell.Background = brush;
                    ((TextBlock)cell.Child).Text = $"{i + 1}";
                }

                DoEvents(30);
            }

            long full = RenderStatistics.FullFrames;
            Change(200, Brushes.LightGreen);
            True(RenderStatistics.FullFrames > full, "all cells changed: a whole frame");
            full = RenderStatistics.FullFrames;
            Change(70, Brushes.Khaki);
            Equal(full, RenderStatistics.FullFrames);
            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
        }
    }

    /// <summary>
    /// Text shaped before gives the same line as text shaped anew: widths and pictures of texts (kerning, ligatures, bold,
    /// sizes, wrapped at many widths) formatted once more, on this thread with its cache and on one that shaped nothing yet.
    /// </summary>
    [Test]
    public void ShapedText_ReusedEqualsShapedAnew()
    {
        static List<string> Format()
        {
            var results = new List<string>();
            foreach ((double size, FontWeight weight) in new[] { (11.0, FontWeights.Normal), (17.0, FontWeights.Normal), (11.0, FontWeights.Bold) })
            {
                for (int width = 90; width < 300; width += 30)
                {
                    var text = new TextBlock { Text = "AVATAR office difficult To We, fjord 12.5 Ta Yo \u0644\u0627 e\u0301", FontFamily = TestFonts.DejaVuSans, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
                    text.Measure(new Size(width, double.PositiveInfinity));
                    text.Arrange(new Rect(text.DesiredSize));
                    var bitmap = new RenderTargetBitmap(width, 200, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(text);
                    var pixels = new byte[width * 200 * 4];
                    bitmap.CopyPixels(pixels, width * 4, 0);
                    results.Add($"{size} {weight} {width}: {text.DesiredSize} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels))}");
                }
            }

            return results;
        }

        List<string> first = Format(), again = Format(), anew = null!;
        var thread = new Thread(() => anew = Format());
        if (OperatingSystem.IsWindows())
        {
            thread.SetApartmentState(ApartmentState.STA);
        }

        thread.Start();
        thread.Join();
        True(first.SequenceEqual(again), "formatted again");
        True(first.SequenceEqual(anew), "formatted on another thread");
        True(first.Distinct().Count() == first.Count, "the pictures differ from each other");
    }

    /// <summary>
    /// Changes of every kind (a brush of a control, text, a scroll offset, a transform in a group, an element added and
    /// removed, a visual brush's source, opacity) redraw only parts of the window, and every partial frame equals the
    /// whole redraw (verification mode renders each frame twice and compares).
    /// </summary>
    [Test]
    public void DirtyRegions_PartialFramesEqualWholeRedraw()
    {
        bool verify = Verify;
        Verify = true;
        try
        {
            int failures = VerifyFailures;
            var button = new Button { Content = "Hover me", Width = 120, Margin = new Thickness(4) };
            var text = new TextBlock { Text = "Hello", FontFamily = TestFonts.DejaVuSans, FontSize = 14 };
            var moved = new Rectangle { Width = 30, Height = 20, Fill = Brushes.SteelBlue };
            var translate = new TranslateTransform();
            moved.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), translate } };
            var list = new StackPanel();
            for (int i = 0; i < 40; i++)
            {
                list.Children.Add(new TextBlock { Text = $"Row {i}", FontFamily = TestFonts.DejaVuSans, FontSize = 12 });
            }

            var viewer = new ScrollViewer { Height = 80, Content = list, CanContentScroll = false };
            var source = new Border { Width = 40, Height = 20, Background = Brushes.Orange };
            var mirror = new Rectangle { Width = 80, Height = 40, Fill = new VisualBrush(source) };
            var canvas = new Canvas { Width = 200, Height = 60, Children = { moved } };
            // A child of a blurred and of a shadowed element: the change spreads as far as the effect reaches.
            var blurred = new Rectangle { Width = 30, Height = 16, Fill = Brushes.Navy };
            var blur = new Border { Width = 60, Height = 30, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 6 }, Child = blurred };
            var shadowed = new Rectangle { Width = 30, Height = 16, Fill = Brushes.Teal };
            var shadow = new Border { Width = 60, Height = 30, Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 5, BlurRadius = 4 }, Child = shadowed };
            var panel = new StackPanel { Children = { button, text, canvas, viewer, source, mirror, blur, shadow } };
            HeadlessWindow window = Host(panel, 320, 420);
            DoEvents(50);
            long frames = RenderStatistics.Frames, full = RenderStatistics.FullFrames;

            button.Background = Brushes.LightSkyBlue;
            DoEvents(30);
            text.Text = "Hello, world";
            DoEvents(30);
            translate.X = 50;
            DoEvents(30);
            viewer.ScrollToVerticalOffset(37);
            DoEvents(30);
            source.Background = Brushes.Green;
            DoEvents(30);
            var added = new Ellipse { Width = 20, Height = 20, Fill = Brushes.Red };
            Canvas.SetLeft(added, 150);
            canvas.Children.Add(added);
            DoEvents(30);
            canvas.Children.Remove(added);
            DoEvents(30);
            text.Opacity = 0.5;
            DoEvents(30);
            button.ClearValue(Control.BackgroundProperty);
            DoEvents(30);
            blurred.Fill = Brushes.Gold;
            DoEvents(30);
            shadowed.Width = 50;
            DoEvents(30);

            Equal(failures, VerifyFailures);
            True(RenderStatistics.Frames - frames >= 5, "frames were rendered");
            True(RenderStatistics.Frames - frames > RenderStatistics.FullFrames - full, "some frames were partial");
            True(window.GetFrame() is not null, "a frame was presented");
        }
        finally
        {
            Verify = verify;
        }
    }

    private static int ScrolledFrames => (int)WindowTarget.GetProperty("ScrolledFrames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    /// <summary>
    /// Scrolling by whole pixels shifts the pixels that stay visible and draws only what the move uncovers, and the
    /// frame equals a whole redraw: solid and gradient content, text, an overlay above the viewport, a gradient
    /// background behind it, a virtualizing list that recycles its containers, a DataGrid with a frozen column scrolled
    /// both ways, and a move by a fraction of a pixel (drawn again).
    /// </summary>
    [Test]
    public void Scrolling_ShiftsPixelsAndEqualsWholeRedraw()
    {
        bool verify = Verify;
        Verify = true;
        try
        {
            int failures = VerifyFailures, scrolled = ScrolledFrames;
            var rows = new StackPanel();
            for (int i = 0; i < 60; i++)
            {
                Brush fill = i % 7 == 3
                    ? new LinearGradientBrush(Colors.White, Colors.SteelBlue, 0)
                    : new SolidColorBrush(Color.FromRgb((byte)(i * 4), 120, (byte)(255 - (i * 4))));
                rows.Children.Add(new Border
                {
                    Height = 22,
                    Background = fill,
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = new TextBlock { Text = $"Row {i} text", FontFamily = TestFonts.DejaVuSans, FontSize = 12, Margin = new Thickness(4, 2, 0, 0) },
                });
            }

            var plain = new ScrollViewer { Height = 300, Width = 260, Content = rows, CanContentScroll = false, Background = Brushes.White };
            var overlay = new Border { Width = 60, Height = 30, Background = new SolidColorBrush(Color.FromArgb(128, 255, 0, 0)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 20, 30, 0), IsHitTestVisible = false };
            var stacked = new Grid { Children = { plain, overlay } };

            var gradientRows = new StackPanel();
            for (int i = 0; i < 40; i++)
            {
                gradientRows.Children.Add(new TextBlock { Text = $"Item {i}", FontFamily = TestFonts.DejaVuSans, FontSize = 12, Height = 20 });
            }

            var behind = new ScrollViewer { Height = 80, Width = 200, Content = gradientRows, CanContentScroll = false, Background = new LinearGradientBrush(Colors.LightYellow, Colors.LightGreen, 90) };

            var list = new ListBox { Height = 100, Width = 200, FontFamily = TestFonts.DejaVuSans };
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            list.ItemsSource = Enumerable.Range(0, 300).Select(i => $"Entry {i}").ToList();

            var grid = new DataGrid { Height = 260, Width = 300, FrozenColumnCount = 1, AutoGenerateColumns = false, RowHeight = 20, FontFamily = TestFonts.DejaVuSans, HeadersVisibility = DataGridHeadersVisibility.All };
            for (int c = 0; c < 6; c++)
            {
                grid.Columns.Add(new DataGridTextColumn { Header = $"C{c}", Width = 80, Binding = new System.Windows.Data.Binding($"[{c}]") });
            }

            grid.ItemsSource = Enumerable.Range(0, 200).Select(r => Enumerable.Range(0, 6).Select(c => $"r{r}c{c}").ToArray()).ToList();
            var panel = new StackPanel { Children = { stacked, behind, list, grid } };
            Host(panel, 340, 820);
            DoEvents(50);

            plain.ScrollToVerticalOffset(30);
            DoEvents(30);
            plain.ScrollToVerticalOffset(12);
            DoEvents(30);
            plain.ScrollToVerticalOffset(12.5);
            DoEvents(30);
            plain.ScrollToVerticalOffset(200);
            DoEvents(30);
            behind.ScrollToVerticalOffset(25);
            DoEvents(30);
            for (int i = 0; i < 4; i++)
            {
                list.ScrollIntoView(list.Items[20 + (i * 15)]);
                DoEvents(30);
            }

            if (FindChild<ScrollViewer>(grid) is { } gridViewer)
            {
                gridViewer.ScrollToVerticalOffset(5);
                DoEvents(30);
                gridViewer.ScrollToVerticalOffset(9);
                DoEvents(30);
                gridViewer.ScrollToHorizontalOffset(40);
                DoEvents(30);
                gridViewer.ScrollToHorizontalOffset(100);
                DoEvents(30);
            }

            Equal(failures, VerifyFailures);
            True(ScrolledFrames - scrolled >= 2, "frames scrolled");
        }
        finally
        {
            Verify = verify;
        }
    }

    /// <summary>
    /// A control that draws everything in OnRender (a board of cards) and moves one card redraws where the card was and
    /// where it is, not the whole control: the new render data is compared with the last record by record (new brushes
    /// and glyph runs made for the same colors and text count as equal), and the frame equals a whole redraw.
    /// </summary>
    [Test]
    public void DirtyRegions_RenderDataComparedRecordByRecord()
    {
        bool verify = Verify;
        Verify = true;
        try
        {
            int failures = VerifyFailures;
            var board = new CardBoard { Width = 400, Height = 400 };
            HeadlessWindow window = Host(board, 420, 420);
            DoEvents(50);
            long pixels = RenderStatistics.PixelsRendered, frames = RenderStatistics.Frames;
            board.Moved = new Point(150, 120);
            board.InvalidateVisual();
            DoEvents(30);
            board.Moved = new Point(170, 140);
            board.InvalidateVisual();
            DoEvents(30);
            board.Highlight = 7;
            board.InvalidateVisual();
            DoEvents(30);

            Equal(failures, VerifyFailures);
            long frameCount = RenderStatistics.Frames - frames;
            True(frameCount >= 3, "frames were rendered");
            True(RenderStatistics.PixelsRendered - pixels < frameCount * 400 * 400 / 4, "only the changed cards were redrawn");
            True(window.GetFrame() is not null, "a frame was presented");
        }
        finally
        {
            Verify = verify;
        }
    }

    // Cards drawn in OnRender, with new brushes, pens and text each time (as controls that draw themselves do).
    private sealed class CardBoard : FrameworkElement
    {
        public Point Moved { get; set; } = new(10, 10);

        public int Highlight { get; set; } = -1;

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 245, 245)), null, new Rect(0, 0, 400, 400));
            var typeface = new Typeface(TestFonts.DejaVuSans, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            for (int i = 0; i < 24; i++)
            {
                var r = new Rect(10 + (i % 4 * 95), 40 + (i / 4 * 58), 88, 50);
                dc.DrawRoundedRectangle(new SolidColorBrush(i == Highlight ? Colors.Gold : Colors.White), new Pen(new SolidColorBrush(Colors.Gray), 1), r, 4, 4);
                var text = new FormattedText($"Card {i}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, new SolidColorBrush(Colors.Black), 1.0);
                dc.DrawText(text, new Point(r.X + 6, r.Y + 6));
            }

            dc.PushTransform(new TranslateTransform(Moved.X, Moved.Y));
            dc.DrawRoundedRectangle(new SolidColorBrush(Colors.LightSkyBlue), null, new Rect(0, 0, 88, 50), 4, 4);
            dc.Pop();
        }
    }

    private static T FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found || (found = FindChild<T>(child)) is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// A partial frame is presented with its dirty rectangles (only they are copied to the surface), which cover the
    /// change and not the whole window, and the surface still holds the complete frame.
    /// </summary>
    [Test]
    public void PartialPresentation_SurfaceGetsDirtyRectanglesAndKeepsTheWholeFrame()
    {
        var changed = new Border { Width = 40, Height = 30, Background = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Left };
        var kept = new Border { Width = 40, Height = 30, Background = Brushes.Blue, HorizontalAlignment = HorizontalAlignment.Left };
        HeadlessWindow window = Host(new StackPanel { Children = { changed, kept } }, 300, 200);
        DoEvents(50);
        changed.Background = Brushes.Lime;
        DoEvents(50);

        WpfNt.Platform.PixelRect[] dirty = window.LastDirtyRects;
        True(dirty.Length > 0, "the frame was presented partially");
        True(dirty.Sum(r => (long)r.Width * r.Height) < 300 * 200 / 4, "the dirty area is small");
        True(dirty.Any(r => r.X <= 20 && r.Right >= 20 && r.Y <= 15 && r.Bottom >= 15), "the dirty area covers the change");
        Color now = PixelAt(window, 20, 15);
        Color below = PixelAt(window, 20, 45);
        True(now.G > 200 && now.R < 50, "the changed element shows its new color");
        True(below.B > 200 && below.R < 50, "the rest of the frame was kept");
    }

    /// <summary>
    /// A popup's window draws its first frame whole for that reason (not as a resize); once the popup closed, its
    /// composition target is deleted with the window: the frames of the main window that follow are its own only (the
    /// target of a closed popup used to stay without a root until the next window was created, drawing a whole frame with
    /// every frame of the other windows: on Windows, one extra frame per input).
    /// </summary>
    [Test]
    public void ClosedPopup_DrawsNoFramesWithTheMainWindow()
    {
        var button = new Button { Content = "Anchor", Width = 100, FontFamily = TestFonts.DejaVuSans };
        var popup = new System.Windows.Controls.Primitives.Popup { PlacementTarget = button, Child = new Border { Width = 80, Height = 30, Background = Brushes.Orange } };
        HeadlessWindow window = Host(new StackPanel { Children = { button } }, 240, 160);
        DoEvents(50);
        long opened = System.Diagnostics.Stopwatch.GetTimestamp();
        popup.IsOpen = true;
        DoEvents(100);
        IReadOnlyList<FrameRecord> popupFrames = RenderStatistics.FramesSince(opened).Where(f => f.Width == 80 && f.Height == 30).ToList();
        True(popupFrames.Count > 0, "the popup presented a frame");
        Equal(FullFrameReason.First, popupFrames[0].Full);

        long closed = System.Diagnostics.Stopwatch.GetTimestamp();
        long noRoot = RenderStatistics.FullFramesFor(FullFrameReason.NoRoot);
        popup.IsOpen = false;
        DoEvents(100);
        long changed = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 4; i++)
        {
            button.Background = i % 2 == 0 ? Brushes.LightGreen : Brushes.LightPink;
            DoEvents(30);
        }

        IReadOnlyList<FrameRecord> frames = RenderStatistics.FramesSince(changed);
        True(frames.Count >= 4, $"{frames.Count} frames");
        True(frames.All(f => f.Width == window.ClientSize.Width && f.Height == window.ClientSize.Height), "only the main window drew frames: " + string.Join(", ", frames.Select(f => $"{f.Window} {f.Width}x{f.Height} {f.Full}")));
        Equal(noRoot, RenderStatistics.FullFramesFor(FullFrameReason.NoRoot));
        True(RenderStatistics.FramesSince(closed).All(f => f.Full != FullFrameReason.NoRoot), "the closed popup's target drew nothing");
    }

    /// <summary>Partial copies of frames: only the dirty rectangles change, clipped to the frame.</summary>
    [Test]
    public void FrameDamage_CopiesOnlyDirtyRectangles()
    {
        byte[] source = Enumerable.Repeat((byte)7, 8 * 4 * 4).ToArray();
        byte[] target = new byte[source.Length];
        WpfNt.Platform.Windowing.FrameDamage.Copy(source, 32, target, 32, 8, 4, new[] { new WpfNt.Platform.PixelRect(6, 2, 5, 5) });
        Equal(2 * 2 * 4, target.Count(b => b == 7));
        Equal((byte)7, target[(2 * 32) + (6 * 4)]);
        var damage = new WpfNt.Platform.Windowing.FrameDamage();
        True(damage.IsAll, "everything is dirty at first");
        damage.Clear();
        damage.Add(new[] { new WpfNt.Platform.PixelRect(1, 1, 2, 2), new WpfNt.Platform.PixelRect(5, 0, 1, 1) }, 8, 4);
        Equal(new WpfNt.Platform.PixelRect(1, 0, 5, 3), damage.Bounds(8, 4));
        damage.Add(System.ReadOnlySpan<WpfNt.Platform.PixelRect>.Empty, 8, 4);
        True(damage.IsAll, "a whole frame makes everything dirty");
    }

    /// <summary>Text drawn from the glyph cache equals the text drawn when it was first rasterized, and the cache is used.</summary>
    [Test]
    public void GlyphCache_CachedTextEqualsFirstRendering()
    {
        byte[] Render()
        {
            var block = new TextBlock { Text = "Cached glyphs: The quick brown fox 0123", FontFamily = TestFonts.DejaVuSans, FontSize = 13.5, Margin = new Thickness(3.3, 2, 0, 0) };
            block.Measure(new Size(400, 60));
            block.Arrange(new Rect(0, 0, 400, 60));
            var bitmap = new RenderTargetBitmap(400, 60, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(block);
            var pixels = new byte[400 * 60 * 4];
            bitmap.CopyPixels(pixels, 400 * 4, 0);
            return pixels;
        }

        byte[] first = Render();
        long hits = RenderStatistics.GlyphCacheHits;
        byte[] second = Render();
        True(RenderStatistics.GlyphCacheHits > hits, "the second rendering used the glyph cache");
        True(first.AsSpan().SequenceEqual(second), "cached glyphs draw the same pixels");
        True(first.Any(b => b != 0), "text was drawn");
    }

    /// <summary>Culling skips what is scrolled out of view but draws what is in it, exactly as before scrolling.</summary>
    [Test]
    public void Culling_ScrolledContentDrawsLikeUnscrolled()
    {
        var panel = new StackPanel();
        for (int i = 0; i < 200; i++)
        {
            panel.Children.Add(new Border { Height = 10, Background = i % 2 == 0 ? Brushes.Black : Brushes.White });
        }

        var viewer = new ScrollViewer { Width = 50, Height = 40, Content = panel, CanContentScroll = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        HeadlessWindow window = Host(viewer, 60, 50);
        viewer.ScrollToVerticalOffset(1000);
        DoEvents(50);

        // Row 100 (black) is at the top of the viewport.
        Color top = PixelAt(window, 10, 5);
        Color next = PixelAt(window, 10, 15);
        True(top.R < 40, "a black row at the top");
        True(next.R > 200, "a white row below it");
    }

    /// <summary>The pause before the next frame is what is left of a 60th of a second, at most WPF's 10 ms and never nothing.</summary>
    [Test]
    public void Pacing_LateFramesDoNotWaitAsLong()
    {
        var delay = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext", throwOnError: true)!
            .GetMethod("NextFrameDelay", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Func<TimeSpan, TimeSpan>>();
        double Delay(double milliseconds) => delay(TimeSpan.FromMilliseconds(milliseconds)).TotalMilliseconds;

        Equal(10.0, Delay(0), "a short frame waits as before");
        Equal(10.0, Delay(6), "a short frame waits as before");
        True(Math.Abs(Delay(12) - 4.667) < 0.01, $"{Delay(12)} ms after a frame of 12 ms");
        Equal(1.0, Delay(16.5), "a late frame");
        Equal(1.0, Delay(500), "a very late frame");
    }

    /// <summary>Input, background and idle work get their turn between frames that are all late.</summary>
    [Test]
    public void Pacing_LateFramesLeaveOtherWorkItsTurn()
    {
        HeadlessWindow window = Host(new Border { Background = Brushes.White }, 60, 50);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        System.Windows.Threading.DispatcherPriority[] priorities =
        [
            System.Windows.Threading.DispatcherPriority.Input,
            System.Windows.Threading.DispatcherPriority.Background,
            System.Windows.Threading.DispatcherPriority.ContextIdle,
        ];
        int frames = 0, rounds = 0, seen = 0, starved = 0;
        var loop = new System.Windows.Threading.DispatcherFrame();

        // One operation after the other, each posted by the one before.
        void Work(int index)
        {
            if (loop.Continue)
            {
                rounds += index / priorities.Length;
                dispatcher.BeginInvoke(priorities[index % priorities.Length], () => Work((index % priorities.Length) + 1));
            }
        }

        EventHandler slow = (_, _) =>
        {
            starved += rounds == seen ? 1 : 0;
            seen = rounds;
            Thread.Sleep(25);
            loop.Continue = ++frames < 30;
        };
        CompositionTarget.Rendering += slow;
        try
        {
            Work(0);
            System.Windows.Threading.Dispatcher.PushFrame(loop);
        }
        finally
        {
            CompositionTarget.Rendering -= slow;
        }

        // Every second frame follows at once (the one prepared while the last is drawn); the others leave a pause.
        True(starved <= 20, $"no time for a round of input, background and idle work before {starved} of {frames} late frames");
    }
}
