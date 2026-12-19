// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipboardProbe;

/// <summary>
/// <c>copy [seconds]</c>: places text, HTML, two files and a 3x2 image on the system clipboard through WPF's
/// <see cref="Clipboard"/>, prints COPIED, and keeps running (serving the content) for the given time.
/// <c>paste</c>: prints what WPF's <see cref="Clipboard"/> reads (one KEY=value line each) and exits.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "paste";
        int seconds = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 20;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new Window { Width = 240, Height = 120, Title = "ClipboardProbe " + mode };
        window.Loaded += (s, e) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            try
            {
                WpfNt.Platform.IPlatform platform = WpfNt.Platform.PlatformServices.Current;
                Console.WriteLine("PLATFORM=" + platform.Name + " clipboard=" + (platform.Clipboard?.GetType().Name ?? "<none>"));
                if (mode == "copy")
                {
                    Copy();
                    Console.WriteLine("COPIED");
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
                    timer.Tick += (_, _) => window.Close();
                    timer.Start();
                }
                else
                {
                    Paste();
                    window.Close();
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("ERROR=" + error);
                window.Close();
            }
        });
        app.Run(window);
        return 0;
    }

    private static void Copy()
    {
        var data = new DataObject();
        data.SetText("Hello from WPF NT ✓");
        data.SetData(DataFormats.Html, CfHtml("<b>Bold</b> from WPF NT"));
        var files = new StringCollection { "/tmp/wpfnt-a.txt", "/tmp/wpfnt b.png" };
        data.SetFileDropList(files);
        var pixels = new byte[3 * 2 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        data.SetImage(BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 3 * 4));
        Clipboard.SetDataObject(data, copy: true);
    }

    private static void Paste()
    {
        Console.WriteLine("TEXT=" + (Clipboard.ContainsText() ? Clipboard.GetText() : "<none>"));
        string? html = Clipboard.GetData(DataFormats.Html) as string;
        int start = html?.IndexOf("<!--StartFragment-->", StringComparison.Ordinal) ?? -1;
        int end = html?.IndexOf("<!--EndFragment-->", StringComparison.Ordinal) ?? -1;
        Console.WriteLine("HTML=" + (html is null ? "<none>" : start >= 0 && end > start ? html.Substring(start + 20, end - start - 20) : html));
        Console.WriteLine("FILES=" + (Clipboard.ContainsFileDropList() ? string.Join("|", Clipboard.GetFileDropList().Cast<string>()) : "<none>"));
        BitmapSource? image = Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
        Console.WriteLine("IMAGE=" + (image is null ? "<none>" : image.PixelWidth + "x" + image.PixelHeight));
    }

    // The CF_HTML header Windows applications write.
    private static string CfHtml(string fragment)
    {
        const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string Prefix = "<html><body><!--StartFragment-->";
        const string Suffix = "<!--EndFragment--></body></html>";
        int header = string.Format(CultureInfo.InvariantCulture, Header, 0, 0, 0, 0).Length;
        int startFragment = header + Prefix.Length;
        int endFragment = startFragment + System.Text.Encoding.UTF8.GetByteCount(fragment);
        return string.Format(CultureInfo.InvariantCulture, Header, header, endFragment + Suffix.Length, startFragment, endFragment) + Prefix + fragment + Suffix;
    }
}
