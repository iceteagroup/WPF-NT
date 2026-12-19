using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        WpfNt.Platform.PlatformServices.Use(new WpfNt.Platform.Headless.HeadlessPlatform());
        var panel = new StackPanel { Background = Brushes.White, Width = 220 };
        string text = "The quick brown fox jumps over the lazy dog again and again";
        panel.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4) });
        panel.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(4) });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 36, Margin = new Thickness(4) });
        panel.Children.Add(new TextBlock { Text = "Short", TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4) });
        panel.Children.Add(new TextBlock { Text = "Supercalifragilisticexpialidocious-and-more", TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(4) });
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Black, 1) { MaxTextWidth = 120, MaxLineCount = 2, Trimming = TextTrimming.WordEllipsis };
        Console.WriteLine($"FormattedText 2 lines: {ft.Width:0.0}x{ft.Height:0.0}");
        var ft2 = new FormattedText("Search commands…", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.Black, 1) { MaxTextWidth = 1 };
        Console.WriteLine($"FormattedText width 1: {ft2.Width:0.0}x{ft2.Height:0.0}");
        var size = new Size(220, 160);
        panel.Measure(size); panel.Arrange(new Rect(size));
        var rtb = new RenderTargetBitmap(220, 160, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(panel);
        var pixels = new byte[220 * 160 * 4];
        rtb.CopyPixels(pixels, 220 * 4, 0);
        Png.Write(args.Length > 0 ? args[0] : "trim.png", pixels, 220, 160);
        Console.WriteLine("ok");
        return 0;
    }
}
