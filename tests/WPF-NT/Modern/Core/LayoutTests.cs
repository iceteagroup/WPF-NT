// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WpfNt.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <see cref="Layout"/>: spacing, padding, the grid shorthand and corner clipping on WPF's panels. Unset, the panels
/// lay out exactly as before: <see cref="Unset_LayoutIsUnchanged"/> compares a corpus of random layouts with results
/// recorded from the unchanged panels (Assets/Layout/unset-panels.golden.txt, regenerated only from a build without
/// the change: WPFNT_LAYOUT_GOLDEN=write).
/// </summary>
public sealed class LayoutTests : ModernTest
{
    private static string GoldenPath => Path.Combine(FindRepoRoot(), "tests", "WPF-NT", "Modern", "Assets", "Layout", "unset-panels.golden.txt");

    // ---- Unset: identical to WPF ------------------------------------------------------------------------------------

    [Test]
    public void Unset_LayoutIsUnchanged()
    {
        string actual = DumpCorpus();
        if (Environment.GetEnvironmentVariable("WPFNT_LAYOUT_GOLDEN") == "write")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GoldenPath));
            File.WriteAllText(GoldenPath, actual);
            return;
        }

        string expected = File.ReadAllText(GoldenPath).Replace("\r\n", "\n");
        string[] e = expected.Split('\n'), a = actual.Split('\n');
        for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            string el = i < e.Length ? e[i] : "<end>", al = i < a.Length ? a[i] : "<end>";
            True(el == al, $"line {i + 1}: expected \"{el}\", got \"{al}\"");
        }
    }

    // ---- Set: spacing, padding, shorthand, clip ------------------------------------------------------------------------

    private static Box Fixed(double w, double h) => new Box(w, h);

    /// <summary>A leaf of a fixed desired size.</summary>
    private sealed class Box : FrameworkElement
    {
        private readonly Size _size;

        public Box(double w, double h) => _size = new Size(w, h);

        protected override Size MeasureOverride(Size availableSize) => _size;
    }

    private static void DoLayout(FrameworkElement root, double width = double.PositiveInfinity, double height = double.PositiveInfinity)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(new Size(double.IsInfinity(width) ? root.DesiredSize.Width : width, double.IsInfinity(height) ? root.DesiredSize.Height : height)));
    }

    private static Rect Slot(FrameworkElement child, Visual root)
    {
        Point p = child.TransformToAncestor(root).Transform(default);
        return new Rect(p, child.RenderSize);
    }

    [Test]
    public void StackPanel_SpacingAndPadding()
    {
        var a = Fixed(30, 20);
        var hidden = Fixed(30, 20);
        hidden.Visibility = Visibility.Collapsed;
        var b = Fixed(40, 20);
        var c = Fixed(50, 20);
        var stack = new StackPanel { Children = { a, hidden, b, c } };
        WpfNt.Windows.Controls.Layout.SetSpacing(stack, 8);
        WpfNt.Windows.Controls.Layout.SetPadding(stack, new Thickness(10, 5, 10, 5));
        DoLayout(stack);
        Equal(new Size(70, 86), stack.DesiredSize); // 20 * 3 + 8 * 2 (the collapsed child: no space, no spacing) + 10
        Equal(new Rect(10, 5, 50, 20), Slot(a, stack));
        Equal(new Rect(10, 33, 50, 20), Slot(b, stack));
        Equal(new Rect(10, 61, 50, 20), Slot(c, stack));

        stack.Orientation = Orientation.Horizontal;
        DoLayout(stack);
        Equal(new Size(156, 30), stack.DesiredSize); // 30 + 40 + 50 + 16 + 20
        Equal(new Point(48, 5), Slot(b, stack).TopLeft); // 10 + 30 + 8
    }

    [Test]
    public void StackPanel_Spacing_RightToLeft()
    {
        var a = Fixed(30, 20);
        var b = Fixed(40, 20);
        var stack = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft, Width = 200, Children = { a, b } };
        WpfNt.Windows.Controls.Layout.SetSpacing(stack, 10);
        var host = new Border { Child = stack };
        DoLayout(host);
        Point aAt = a.TransformToAncestor(host).Transform(default), bAt = b.TransformToAncestor(host).Transform(default);
        Equal(200.0, aAt.X); // mirrored: the first child's (logical) top-left is the right edge
        Equal(160.0, bAt.X); // 30 wide + 10 spacing to its left
    }

    [Test]
    public void StackPanel_Spacing_ScrollsByItems()
    {
        var stack = new StackPanel();
        for (int i = 0; i < 6; i++)
        {
            stack.Children.Add(Fixed(50, 20));
        }

        WpfNt.Windows.Controls.Layout.SetSpacing(stack, 10);
        var viewer = new ScrollViewer { CanContentScroll = true, Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        DoLayout(viewer, 100, 60);
        viewer.ScrollToVerticalOffset(2);
        viewer.UpdateLayout();
        DoLayout(viewer, 100, 60);
        Equal(2.0, viewer.VerticalOffset);
        Equal(0.0, Slot((FrameworkElement)stack.Children[2], stack).Y - Slot((FrameworkElement)stack.Children[0], stack).Y - 60);
        Equal(0.0, stack.Children[2].TranslatePoint(default, viewer).Y);
    }

    [Test]
    public void WrapPanel_SpacingLineSpacingAndPadding()
    {
        var items = Enumerable.Range(0, 5).Select(_ => Fixed(40, 20)).ToArray();
        var wrap = new WrapPanel();
        foreach (Box b in items)
        {
            wrap.Children.Add(b);
        }

        WpfNt.Windows.Controls.Layout.SetSpacing(wrap, 10);
        WpfNt.Windows.Controls.Layout.SetLineSpacing(wrap, 6);
        WpfNt.Windows.Controls.Layout.SetPadding(wrap, new Thickness(4));
        DoLayout(wrap, 148, double.PositiveInfinity); // inner 140: three items (40 + 10 + 40 + 10 + 40) per line
        Equal(new Size(148, 54), wrap.DesiredSize); // 4 + 20 + 6 + 20 + 4
        Equal(new Point(4, 4), Slot(items[0], wrap).TopLeft);
        Equal(new Point(104, 4), Slot(items[2], wrap).TopLeft);
        Equal(new Point(4, 30), Slot(items[3], wrap).TopLeft);
        Equal(new Point(54, 30), Slot(items[4], wrap).TopLeft);
    }

    [Test]
    public void DockPanel_SpacingAndPadding()
    {
        var top = Fixed(10, 20);
        var left = Fixed(30, 10);
        var fill = Fixed(10, 10);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(left, Dock.Left);
        var dock = new DockPanel { Children = { top, left, fill } };
        WpfNt.Windows.Controls.Layout.SetSpacing(dock, 5);
        WpfNt.Windows.Controls.Layout.SetPadding(dock, new Thickness(2));
        DoLayout(dock, 200, 100);
        Equal(new Rect(2, 2, 196, 20), Slot(top, dock));
        Equal(new Rect(2, 27, 30, 71), Slot(left, dock));
        Equal(new Rect(37, 27, 161, 71), Slot(fill, dock));
    }

    [Test]
    public void UniformGrid_SpacingAndPadding()
    {
        var cells = Enumerable.Range(0, 4).Select(_ => Fixed(10, 10)).ToArray();
        var grid = new UniformGrid { Columns = 2 };
        foreach (Box b in cells)
        {
            grid.Children.Add(b);
        }

        WpfNt.Windows.Controls.Layout.SetSpacing(grid, 10);
        WpfNt.Windows.Controls.Layout.SetPadding(grid, new Thickness(5));
        DoLayout(grid, 120, 80);
        Equal(new Size(40, 40), grid.DesiredSize); // 10 * 2 + 10 + 10
        Equal(new Rect(5, 5, 50, 30), Slot(cells[0], grid)); // (110 - 10) / 2 by (70 - 10) / 2
        Equal(new Rect(65, 5, 50, 30), Slot(cells[1], grid));
        Equal(new Rect(5, 45, 50, 30), Slot(cells[2], grid));
    }

    [Test]
    public void Grid_RowColumnSpacing_SpansAndStars()
    {
        var grid = new Grid();
        WpfNt.Windows.Controls.Layout.SetColumns(grid, "Auto, *, 2*");
        WpfNt.Windows.Controls.Layout.SetRows(grid, "20,*");
        WpfNt.Windows.Controls.Layout.SetColumnSpacing(grid, 10);
        WpfNt.Windows.Controls.Layout.SetRowSpacing(grid, 4);
        WpfNt.Windows.Controls.Layout.SetPadding(grid, new Thickness(8));
        Equal(3, grid.ColumnDefinitions.Count);
        Equal(new GridLength(2, GridUnitType.Star), grid.ColumnDefinitions[2].Width);
        Equal(new GridLength(20), grid.RowDefinitions[0].Height);

        var auto = Fixed(30, 10);
        var star = Fixed(5, 5);
        var spanning = Fixed(5, 5);
        Grid.SetColumn(star, 1);
        Grid.SetColumn(spanning, 1);
        Grid.SetColumnSpan(spanning, 2);
        Grid.SetRow(spanning, 1);
        grid.Children.Add(auto);
        grid.Children.Add(star);
        grid.Children.Add(spanning);
        DoLayout(grid, 256, 120);

        // Inner 240 x 104; columns: 30, (240 - 30 - 20) = 190 shared 1:2 (63.33, 126.67); rows 20 and 80.
        Equal(new Rect(8, 8, 30, 20), Slot(auto, grid));
        Rect s = Slot(star, grid);
        Near(48, s.X, 0.01);
        Near(190.0 / 3, s.Width, 0.01);
        Rect sp = Slot(spanning, grid);
        Near(48, sp.X, 0.01);
        Near(32, sp.Y, 0.01);
        Near(200, sp.Width, 0.01); // two columns and the gap between them
        Near(80, sp.Height, 0.01);

    }

    [Test]
    public void Grid_SpanningCell_DoesNotGrowItsRowsByTheGaps()
    {
        var grid = new Grid();
        WpfNt.Windows.Controls.Layout.SetRows(grid, "Auto,Auto");
        WpfNt.Windows.Controls.Layout.SetRowSpacing(grid, 10);
        var tall = Fixed(10, 50);
        Grid.SetRowSpan(tall, 2);
        grid.Children.Add(tall);
        DoLayout(grid);
        Equal(50.0, grid.DesiredSize.Height); // the span's 50 includes the 10 gap: the rows get 40 between them
    }

    [Test]
    public void Border_ClipToCornerRadius()
    {
        var border = new Border { CornerRadius = new CornerRadius(20), Width = 100, Height = 60, Child = new Border { Background = Brushes.Red } };
        DoLayout(border);
        Equal(null, LayoutInformation.GetLayoutClip(border));
        WpfNt.Windows.Controls.Layout.SetClipToCornerRadius(border, true);
        DoLayout(border);
        Geometry clip = LayoutInformation.GetLayoutClip(border);
        True(clip != null, "clipped");
        True(!clip.FillContains(new Point(2, 2)), "the corner is outside");
        True(clip.FillContains(new Point(50, 30)), "the middle is inside");

        // Rendered: the child's red does not reach the corner.
        var window = new Window { Content = new Grid { Background = Brushes.White, Children = { border } } };
        border.HorizontalAlignment = HorizontalAlignment.Left;
        border.VerticalAlignment = VerticalAlignment.Top;
        border.Margin = new Thickness(10);
        HeadlessWindowFor(window, out WpfNt.Platform.Headless.HeadlessWindow headless);
        try
        {
            Equal(Colors.White, PixelAt(headless, 11, 11));
            Equal(Colors.Red, PixelAt(headless, 60, 40));
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Xaml_UsesTheModernPrefix()
    {
        const string xaml = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:m="urn:wpf-nt:modern"
                  m:Layout.Rows="Auto,*" m:Layout.RowSpacing="6">
              <StackPanel m:Layout.Spacing="8" m:Layout.Padding="4" />
              <m:AutoLayout Grid.Row="1" Orientation="Horizontal" Spacing="12">
                <Border m:AutoLayout.PrimaryAlignment="Stretch" m:Layout.ClipToCornerRadius="True" />
              </m:AutoLayout>
            </Grid>
            """;
        var grid = (Grid)System.Windows.Markup.XamlReader.Parse(xaml);
        Equal(2, grid.RowDefinitions.Count);
        Equal(6.0, WpfNt.Windows.Controls.Layout.GetRowSpacing(grid));
        Equal(8.0, WpfNt.Windows.Controls.Layout.GetSpacing(grid.Children[0]));
        var auto = (System.Windows.Controls.Modern.AutoLayout)grid.Children[1];
        Equal(12.0, auto.Spacing);
        Equal(System.Windows.Controls.Modern.AutoLayoutSizing.Stretch, System.Windows.Controls.Modern.AutoLayout.GetPrimaryAlignment(auto.Children[0]));
    }

    private static void HeadlessWindowFor(Window window, out WpfNt.Platform.Headless.HeadlessWindow headless)
    {
        window.Width = 200;
        window.Height = 120;
        window.WindowStyle = WindowStyle.None;
        window.Show();
        headless = Windowing.Windows.Last(w => w.Kind == WpfNt.Platform.Windowing.PlatformWindowKind.TopLevel);
        DoEvents();
    }

    /// <summary>Layouts of random trees of WPF's panels (fixed seed), as text: every element's sizes and position.</summary>
    internal static string DumpCorpus()
    {
        var random = new Random(20261123);
        var text = new StringBuilder();
        for (int scenario = 0; scenario < 400; scenario++)
        {
            FrameworkElement root = RandomPanel(random, depth: 0);
            root.UseLayoutRounding = random.Next(3) == 0;
            Size constraint = random.Next(4) switch
            {
                0 => new Size(double.PositiveInfinity, double.PositiveInfinity),
                1 => new Size(Length(random, 40, 600), double.PositiveInfinity),
                2 => new Size(double.PositiveInfinity, Length(random, 40, 600)),
                _ => new Size(Length(random, 40, 600), Length(random, 40, 600)),
            };
            root.Measure(constraint);
            Size desired = root.DesiredSize;
            Size arrange = new Size(
                double.IsInfinity(constraint.Width) ? desired.Width : constraint.Width,
                double.IsInfinity(constraint.Height) ? desired.Height : constraint.Height);
            root.Arrange(new Rect(arrange));
            text.Append("scenario ").Append(scenario).Append(' ').Append(F(constraint)).Append('\n');
            Dump(root, root, text, 1);
        }

        // A stack panel that scrolls by items (ScrollViewer.CanContentScroll): extent, viewport and offset in items.
        for (int scenario = 0; scenario < 24; scenario++)
        {
            bool horizontal = random.Next(2) == 0;
            var stack = new StackPanel { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical };
            int count = random.Next(1, 12);
            for (int i = 0; i < count; i++)
            {
                var child = new Rectangle2(random);
                ApplyCommon(random, child);
                stack.Children.Add(child);
            }

            var viewer = new ScrollViewer
            {
                CanContentScroll = true,
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            Size size = new Size(Length(random, 60, 300), Length(random, 60, 300));
            viewer.Measure(size);
            viewer.Arrange(new Rect(size));
            double offset = random.Next(0, count);
            if (horizontal)
            {
                viewer.ScrollToHorizontalOffset(offset);
            }
            else
            {
                viewer.ScrollToVerticalOffset(offset);
            }

            viewer.UpdateLayout();
            viewer.Measure(size);
            viewer.Arrange(new Rect(size));
            text.Append("scroll ").Append(scenario).Append(' ').Append(F(size))
                .Append(" extent=").Append(F(new Size(viewer.ExtentWidth, viewer.ExtentHeight)))
                .Append(" viewport=").Append(F(new Size(viewer.ViewportWidth, viewer.ViewportHeight)))
                .Append(" offset=").Append(F(viewer.HorizontalOffset)).Append(',').Append(F(viewer.VerticalOffset)).Append('\n');
            Dump(stack, stack, text, 1);
        }

        return text.ToString();
    }

    private static void Dump(FrameworkElement element, Visual root, StringBuilder text, int depth)
    {
        Point at = element == root ? default : element.TransformToAncestor(root).Transform(default);
        text.Append(' ', depth * 2).Append(element.GetType().Name)
            .Append(" desired=").Append(F(element.DesiredSize))
            .Append(" render=").Append(F(element.RenderSize))
            .Append(" slot=").Append(F(LayoutInformation.GetLayoutSlot(element)))
            .Append(" at=").Append(F(at.X)).Append(',').Append(F(at.Y)).Append('\n');
        if (element is Panel panel)
        {
            foreach (UIElement child in panel.Children)
            {
                Dump((FrameworkElement)child, root, text, depth + 1);
            }
        }
        else if (element is Decorator { Child: FrameworkElement inner })
        {
            Dump(inner, root, text, depth + 1);
        }
    }

    private static string F(double d) => d.ToString("R", CultureInfo.InvariantCulture);

    private static string F(Size s) => s.IsEmpty ? "empty" : F(s.Width) + "x" + F(s.Height);

    private static string F(Rect r) => r.IsEmpty ? "empty" : F(r.X) + "," + F(r.Y) + "," + F(r.Width) + "x" + F(r.Height);

    private static double Length(Random random, int min, int max) =>
        random.Next(4) == 0 ? Math.Round(min + (random.NextDouble() * (max - min)), 2) : random.Next(min, max);

    private static FrameworkElement RandomPanel(Random random, int depth)
    {
        Panel panel = random.Next(6) switch
        {
            0 => new StackPanel { Orientation = random.Next(2) == 0 ? Orientation.Vertical : Orientation.Horizontal },
            1 => new WrapPanel
            {
                Orientation = random.Next(2) == 0 ? Orientation.Horizontal : Orientation.Vertical,
                ItemWidth = random.Next(3) == 0 ? Length(random, 10, 80) : double.NaN,
                ItemHeight = random.Next(4) == 0 ? Length(random, 10, 60) : double.NaN,
            },
            2 => new DockPanel { LastChildFill = random.Next(3) != 0 },
            3 => new UniformGrid { Rows = random.Next(4), Columns = random.Next(4), FirstColumn = random.Next(3) == 0 ? 1 : 0 },
            _ => RandomGrid(random),
        };
        ApplyCommon(random, panel);
        int count = random.Next(0, 7);
        for (int i = 0; i < count; i++)
        {
            FrameworkElement child = depth < 2 && random.Next(4) == 0 ? RandomPanel(random, depth + 1) : RandomLeaf(random);
            ApplyCommon(random, child);
            if (random.Next(8) == 0)
            {
                child.Visibility = random.Next(2) == 0 ? Visibility.Collapsed : Visibility.Hidden;
            }

            if (panel is DockPanel)
            {
                DockPanel.SetDock(child, (Dock)random.Next(4));
            }

            if (panel is Grid grid)
            {
                int rows = Math.Max(1, grid.RowDefinitions.Count), columns = Math.Max(1, grid.ColumnDefinitions.Count);
                Grid.SetRow(child, random.Next(rows + 1));
                Grid.SetColumn(child, random.Next(columns + 1));
                Grid.SetRowSpan(child, 1 + random.Next(3));
                Grid.SetColumnSpan(child, 1 + random.Next(3));
            }

            panel.Children.Add(child);
        }

        return panel;
    }

    private static Grid RandomGrid(Random random)
    {
        var grid = new Grid();
        int rows = random.Next(0, 4), columns = random.Next(0, 4);
        for (int i = 0; i < rows; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = RandomGridLength(random), MinHeight = random.Next(6) == 0 ? 20 : 0 });
        }

        for (int i = 0; i < columns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = RandomGridLength(random), MaxWidth = random.Next(6) == 0 ? 120 : double.PositiveInfinity });
        }

        return grid;
    }

    private static GridLength RandomGridLength(Random random) => random.Next(3) switch
    {
        0 => GridLength.Auto,
        1 => new GridLength(1 + random.Next(3), GridUnitType.Star),
        _ => new GridLength(Length(random, 8, 120)),
    };

    private static FrameworkElement RandomLeaf(Random random)
    {
        FrameworkElement leaf = random.Next(3) == 0
            ? new Border { BorderThickness = new Thickness(random.Next(3)), Padding = new Thickness(random.Next(4)), Child = new Rectangle2(random) }
            : new Rectangle2(random);
        return leaf;
    }

    private static void ApplyCommon(Random random, FrameworkElement element)
    {
        if (random.Next(3) == 0)
        {
            element.Margin = new Thickness(random.Next(6), random.Next(6), random.Next(6), random.Next(6));
        }

        if (random.Next(4) == 0)
        {
            element.HorizontalAlignment = (HorizontalAlignment)random.Next(4);
        }

        if (random.Next(4) == 0)
        {
            element.VerticalAlignment = (VerticalAlignment)random.Next(4);
        }

        if (random.Next(6) == 0)
        {
            element.MinWidth = random.Next(10, 60);
        }

        if (random.Next(6) == 0)
        {
            element.MaxHeight = random.Next(20, 90);
        }
    }

    /// <summary>A leaf with a desired size (fractional sometimes) and no children.</summary>
    private sealed class Rectangle2 : FrameworkElement
    {
        private readonly Size _size;

        public Rectangle2(Random random)
        {
            _size = new Size(Length(random, 0, 140), Length(random, 0, 70));
            if (random.Next(4) == 0)
            {
                Width = Length(random, 5, 100);
            }
        }

        protected override Size MeasureOverride(Size availableSize) => _size;
    }
}
