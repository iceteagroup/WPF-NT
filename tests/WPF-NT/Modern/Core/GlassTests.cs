// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>Glass (<see cref="Glass"/>): what it shows, when it is light, dark or solid, and that partial frames equal whole ones.</summary>
public sealed class GlassTests : ModernTest
{
    private static readonly Type WindowTarget = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;

    private static PropertyInfo Target(string name) => WindowTarget.GetProperty(name, BindingFlags.Static | BindingFlags.NonPublic)!;

    private static HeadlessSystemSettings Settings => (HeadlessSystemSettings)Platform.SystemSettings;

    private Window _window;

    private HeadlessWindow Show(UIElement content, string theme = "iOS.Light", double width = 400, double height = 300)
    {
        _window = new Window { Width = width, Height = height, Left = 20, Top = 20, WindowStyle = WindowStyle.None, Background = Brushes.White, Content = content };
        _window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
        _window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents(50);
        return headless;
    }

    private void Close()
    {
        _window?.Close();
        _window = null;
        CloseWindows();
    }

    private static T Styled<T>(T element, string key) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, key);
        return element;
    }

    private static Border Bar(UIElement child, string style = "GlassBarStyle")
    {
        Border bar = Styled(new Border { Child = child, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24) }, style);
        return bar;
    }

    private static Button IconButton(string text)
    {
        Button button = Styled(new Button { Content = text, FontFamily = TestFonts.DejaVuSans }, "SubtleButtonStyle");
        button.SetResourceReference(Control.ForegroundProperty, Glass.ForegroundResource);
        return button;
    }

    private static Brush Stripes(Color a, Color b) => new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(8, 0), SpreadMethod = GradientSpreadMethod.Repeat,
        GradientStops = { new GradientStop(a, 0), new GradientStop(a, 0.5), new GradientStop(b, 0.5), new GradientStop(b, 1) },
    };

    private static double Spread(HeadlessWindow window, int x0, int x1, int y)
    {
        var reds = Enumerable.Range(x0, x1 - x0).Select(x => (double)PixelAt(window, x, y).R).ToList();
        return reds.Max() - reds.Min();
    }

    /// <summary>The stripes behind a bar are blurred, a shadow is under it, and the rest of the page is not touched.</summary>
    [Test]
    public void GlassBlursWhatIsBehindIt()
    {
        try
        {
            Border bar = Bar(new Border { Width = 200, Height = 50 });
            HeadlessWindow window = Show(new Grid { Background = Stripes(Colors.Black, Colors.White), Children = { bar } });
            True(Glass.GetIsActive(bar));
            Point center = PointIn(bar, new Point(bar.ActualWidth / 2, bar.ActualHeight / 2));
            int x = (int)center.X, y = (int)center.Y;
            Equal(255.0, Spread(window, 4, 60, 40));
            True(Spread(window, x - 30, x + 30, y) < 90, $"blurred: {Spread(window, x - 30, x + 30, y)}");

            // What is on a border of glass is hit, and the glass itself.
            True(_window.InputHitTest(_window.PointFromScreen(bar.PointToScreen(new Point(5, bar.ActualHeight / 2)))) is not null);

            // Without the material the border draws its background again.
            bar.ClearValue(FrameworkElement.StyleProperty);
            bar.Background = Brushes.Red;
            DoEvents(30);
            Equal(Colors.Red, PixelAt(window, x, y));
            True(!Glass.GetIsActive(bar) && !bar.Resources.Contains(Glass.ForegroundResource));
        }
        finally
        {
            Close();
        }
    }

    /// <summary>A bar turns dark over something dark and light over something bright, in between it stays as it is; a sheet follows the theme.</summary>
    [Test]
    public void GlassAdaptsToWhatIsBehindIt()
    {
        try
        {
            var text = new TextBlock { Text = "Edit", Margin = new Thickness(16, 8, 16, 8) };
            Border bar = Bar(text), sheet = Bar(new TextBlock { Text = "Info" }, "GlassSheetStyle");
            sheet.VerticalAlignment = VerticalAlignment.Top;
            var page = new Grid { Background = Brushes.White, Children = { bar, sheet } };
            Show(page);
            True(!Glass.GetIsDark(bar) && !Glass.GetIsDark(sheet));
            Equal(Brushes.Black, text.Foreground);

            void Behind(byte gray, bool dark)
            {
                page.Background = new SolidColorBrush(Color.FromRgb(gray, gray, gray));
                DoEvents(260);
                Equal(dark, Glass.GetIsDark(bar));
                Equal(dark ? Brushes.White : Brushes.Black, text.Foreground);
                True(!Glass.GetIsDark(sheet), "a sheet follows the theme");
            }

            Behind(20, true);
            Behind(110, true);
            Behind(200, false);
            Behind(110, false);

            Glass.SetAppearance(bar, GlassAppearance.Dark);
            True(Glass.GetIsDark(bar));
            Glass.SetAppearance(bar, GlassAppearance.Automatic);

            _window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString("iOS.Dark");
            DoEvents(60);
            True(Glass.GetIsDark(sheet), "the sheet in the dark theme");
        }
        finally
        {
            Close();
        }
    }

    /// <summary>Reduced transparency, <see cref="Glass.PreferSolid"/> and a theme without glass give the same views as solid surfaces.</summary>
    [Test]
    public void GlassIsSolidWhereItShouldBe()
    {
        try
        {
            var text = new TextBlock { Text = "Edit", Margin = new Thickness(16, 8, 16, 8) };
            Border bar = Bar(text);
            HeadlessWindow window = Show(new Grid { Background = Stripes(Colors.Black, Colors.White), Children = { bar } });
            Point at = PointIn(bar, new Point(10, bar.ActualHeight / 2));
            Color Surface() => PixelAt(window, (int)at.X, (int)at.Y);
            void Solid(string why)
            {
                DoEvents(40);
                True(!Glass.GetIsActive(bar), why);
                Equal(((SolidColorBrush)bar.Background).Color, Surface());
                True(ReferenceEquals(text.Foreground, Glass.GetSolidForeground(bar)), why);
            }

            True(Glass.GetIsActive(bar));
            Settings.SetReduceTransparency(true);
            Solid("reduced transparency");
            Settings.SetReduceTransparency(false);
            DoEvents(40);
            True(Glass.GetIsActive(bar));
            Glass.PreferSolid = true;
            Solid("PreferSolid");
            Glass.PreferSolid = false;
            _window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString("Bootstrap.Dark");
            Solid("a theme without glass");
            _window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString("iOS.Dark");
            DoEvents(40);
            True(Glass.GetIsActive(bar));
        }
        finally
        {
            Settings.SetReduceTransparency(false);
            Glass.PreferSolid = false;
            Close();
        }
    }

    /// <summary>
    /// Every partial frame equals a whole redraw: a list scrolling under a bar with buttons, changes behind, on and beside
    /// the glass, glass on glass, a moving and a fading one, a list on a sheet, and glass that scrolls itself.
    /// </summary>
    [Test]
    public void PartialFramesWithGlassEqualWholeOnes()
    {
        bool verify = (bool)Target("VerifyDirtyRegions").GetValue(null)!;
        Target("VerifyDirtyRegions").SetValue(null, true);
        try
        {
            int Failures() => (int)Target("VerifyFailures").GetValue(null)!;
            int Verified() => (int)Target("VerifiedFrames").GetValue(null)!;
            int failures = Failures(), verified = Verified();
            void Same(string step)
            {
                DoEvents(30);
                True(Failures() == failures, step);
            }

            StackPanel Rows(int count, int glassEvery = 0)
            {
                var rows = new StackPanel();
                for (int i = 0; i < count; i++)
                {
                    var row = new Border { Height = 24, Background = new SolidColorBrush(Color.FromRgb((byte)(i * 37), (byte)(i * 11), (byte)(255 - (i * 5)))), Child = new TextBlock { Text = $"Row {i}", FontFamily = TestFonts.DejaVuSans } };
                    rows.Children.Add(glassEvery > 0 && i % glassEvery == 1
                        ? new Grid { Children = { row, Styled(new Border { Width = 90, Height = 18, HorizontalAlignment = HorizontalAlignment.Right }, "GlassBarStyle") } }
                        : row);
                }

                return rows;
            }

            StackPanel rows = Rows(60), inSheet = Rows(40), withGlass = Rows(40, 5);
            var list = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            Button first = IconButton("One"), second = Styled(new Button { Content = "Two", FontFamily = TestFonts.DejaVuSans }, "GlassButtonStyle");
            Border bar = Bar(new StackPanel { Orientation = Orientation.Horizontal, Children = { first, second } });
            var sheetList = new ScrollViewer { Height = 110, Width = 120, Content = inSheet, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            Border sheet = Bar(sheetList, "GlassSheetStyle");
            sheet.VerticalAlignment = VerticalAlignment.Top;
            sheet.HorizontalAlignment = HorizontalAlignment.Left;
            sheet.Margin = new Thickness(20);
            var glassList = new ScrollViewer { Width = 180, Height = 130, Content = withGlass, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            Show(new Grid { Children = { list, glassList, sheet, bar } }, width: 460, height: 360);
            Same("first frames");

            foreach (ScrollViewer viewer in new[] { list, sheetList, glassList })
            {
                for (int i = 1; i <= 5; i++)
                {
                    viewer.ScrollToVerticalOffset(i * 21);
                    Same($"scroll {Array.IndexOf(new[] { list, sheetList, glassList }, viewer)} step {i}");
                }
            }

            ((Border)rows.Children[16]).Background = Brushes.Orange;
            Same("a row behind the bar");
            ((Border)rows.Children[6]).Background = Brushes.Lime;
            Same("a row behind the sheet");
            list.ScrollToVerticalOffset(130);
            Same("scrolled after changes");
            first.Opacity = 0.5;
            Same("a button on the bar");
            second.Content = "Three";
            Same("glass on glass");
            bar.RenderTransform = new TranslateTransform(13, -9);
            Same("moved");
            bar.Opacity = 0.6;
            Same("faded");
            ((Border)rows.Children[17]).Background = Brushes.Black;
            Same("a row behind the faded bar");
            sheet.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6 };
            Same("an effect");
            ((Border)rows.Children[7]).Background = Brushes.Yellow;
            Same("a row behind the effect");
            sheet.RenderTransform = new RotateTransform(5);
            Same("turned: a plain pane");
            bar.Visibility = Visibility.Collapsed;
            Same("gone");
            bar.Visibility = Visibility.Visible;
            bar.Opacity = 1;
            Same("back");
            True(Verified() > verified + 20, $"partial frames were checked: {Verified() - verified}");
        }
        finally
        {
            Target("VerifyDirtyRegions").SetValue(null, verify);
            Close();
        }
    }

    /// <summary>A RenderTargetBitmap shows the glass too, over what is behind it in the picture.</summary>
    [Test]
    public void RenderTargetBitmapHasGlass()
    {
        try
        {
            Border bar = Bar(new Border { Width = 200, Height = 50 });
            var page = new Grid { Background = Stripes(Colors.Black, Colors.White), Children = { bar } };
            Show(page);
            var bitmap = new RenderTargetBitmap((int)page.ActualWidth, (int)page.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(page);
            Point center = bar.TranslatePoint(new Point(bar.ActualWidth / 2, bar.ActualHeight / 2), page);
            var row = new byte[60 * 4];
            bitmap.CopyPixels(new Int32Rect((int)center.X - 30, (int)center.Y, 60, 1), row, 240, 0);
            List<byte> reds = Enumerable.Range(0, 60).Select(i => row[(i * 4) + 2]).ToList();
            True(reds.Max() - reds.Min() < 90 && reds.Min() > 40, $"{reds.Min()}..{reds.Max()}");
        }
        finally
        {
            Close();
        }
    }

    /// <summary>Pictures of the styles over bright and dark content.</summary>
    [Test]
    public void GlassSnapshots()
    {
        try
        {
            foreach (string theme in new[] { "iOS.Light", "iOS.Dark", "Bootstrap.Light" })
            {
                UIElement Half(Brush behind, int column)
                {
                    var lines = new StackPanel();
                    for (int i = 0; i < 9; i++)
                    {
                        lines.Children.Add(new TextBlock { Text = "Liquid glass over text", FontSize = 22, FontWeight = FontWeights.Bold, FontFamily = TestFonts.DejaVuSans, Foreground = column == 0 ? Brushes.DarkSlateBlue : Brushes.Gold, Margin = new Thickness(8, 4, 0, 4) });
                    }

                    Border sheet = Bar(new StackPanel { Children = { new TextBlock { Text = "Panel", FontSize = 18, FontFamily = TestFonts.DejaVuSans }, new TextBlock { Text = "Thicker glass for text", FontFamily = TestFonts.DejaVuSans } } }, "GlassSheetStyle");
                    sheet.VerticalAlignment = VerticalAlignment.Top;
                    sheet.Margin = new Thickness(0, 24, 0, 0);
                    Border bar = Bar(new StackPanel { Orientation = Orientation.Horizontal, Children = { IconButton("Cut"), IconButton("Copy"), IconButton("Paste") } });
                    bar.HorizontalAlignment = HorizontalAlignment.Left;
                    bar.Margin = new Thickness(16, 0, 0, 24);
                    Button button = Styled(new Button { Content = "Share", FontFamily = TestFonts.DejaVuSans, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 16, 24) }, "GlassButtonStyle");
                    var half = new Grid { Background = behind, Children = { lines, sheet, bar, button } };
                    Grid.SetColumn(half, column);
                    return half;
                }

                var page = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() } };
                page.Children.Add(Half(new LinearGradientBrush(Colors.LightSkyBlue, Colors.MistyRose, 60), 0));
                page.Children.Add(Half(new LinearGradientBrush(Colors.MidnightBlue, Colors.Black, 60), 1));
                HeadlessWindow window = Show(page, theme, 720, 340);
                DoEvents(260);
                Snapshot(window, "Glass", theme);
                Close();
            }
        }
        finally
        {
            Close();
        }
    }
}
