// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MediaProbe;

/// <summary>
/// Opens a clip in a <see cref="MediaElement"/> (320 x 240, stretched), plays it for a moment, pauses, renders the
/// window to <c>mediaprobe.png</c> and checks the SMPTE colour bars of the test clips; holds the window open (for a
/// desktop screenshot), then plays to the end. Prints KEY=value lines and RESULT=PASS or RESULT=FAIL.
/// </summary>
public static class Program
{
    // The top bars of GStreamer's SMPTE pattern, left to right (100% intensity).
    private static readonly (string Name, Color Color)[] s_bars =
    [
        ("white", Color.FromRgb(255, 255, 255)),
        ("yellow", Color.FromRgb(255, 255, 0)),
        ("cyan", Color.FromRgb(0, 255, 255)),
        ("green", Color.FromRgb(0, 255, 0)),
        ("magenta", Color.FromRgb(255, 0, 255)),
        ("red", Color.FromRgb(255, 0, 0)),
        ("blue", Color.FromRgb(0, 0, 255)),
    ];

    [STAThread]
    public static int Main(string[] args)
    {
        string clip = Path.Combine(AppContext.BaseDirectory, "Media", OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? "bars.mp4" : "bars.webm");
        string output = Directory.GetCurrentDirectory();
        double hold = 3;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--out":
                    output = args[++i];
                    break;
                case "--hold":
                    hold = double.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                default:
                    clip = Path.GetFullPath(args[i]);
                    break;
            }
        }

        Directory.CreateDirectory(output);
        int exitCode = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var media = new MediaElement { Width = 320, Height = 240, Stretch = Stretch.Fill, LoadedBehavior = MediaState.Manual, ScrubbingEnabled = true };
        var status = new TextBlock { Margin = new Thickness(0, 8, 0, 0), FontSize = 14, Text = "Opening " + Path.GetFileName(clip) };
        var root = new StackPanel { Margin = new Thickness(16), Children = { media, status } };
        var window = new Window { Title = "WPF NT MediaProbe", Width = 400, Height = 340, Background = Brushes.White, Content = root, Left = 80, Top = 80 };
        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30 + hold) };
        watchdog.Tick += (_, _) =>
        {
            Console.WriteLine("RESULT=FAIL (timeout)");
            window.Close();
        };

        void After(double seconds, Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                action();
            };
            timer.Start();
        }

        bool barsOk = false;
        media.MediaFailed += (_, e) =>
        {
            Console.WriteLine("FAILED=" + e.ErrorException.GetType().Name + ": " + e.ErrorException.Message);
            Console.WriteLine("RESULT=FAIL");
            status.Text = "Failed: " + e.ErrorException.Message;
            After(hold, window.Close);
        };
        media.MediaEnded += (_, _) =>
        {
            Console.WriteLine("ENDED position=" + media.Position.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture));
            exitCode = barsOk ? 0 : 1;
            Console.WriteLine("RESULT=" + (barsOk ? "PASS" : "FAIL"));
            status.Text = "Ended";
            After(0.5, window.Close);
        };
        media.MediaOpened += (_, _) =>
        {
            Console.WriteLine($"MEDIA={WpfNt.Platform.Media.PlatformMedia.Current.Name} PLATFORM={WpfNt.Platform.PlatformServices.Current.Name}");
            Console.WriteLine($"OPENED size={media.NaturalVideoWidth}x{media.NaturalVideoHeight} duration={(media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) : "?")} video={media.HasVideo} audio={media.HasAudio}");
            status.Text = $"{media.NaturalVideoWidth} x {media.NaturalVideoHeight}, {media.NaturalDuration}";
            media.Play();
            After(0.8, () =>
            {
                media.Pause();
                Console.WriteLine("PAUSED position=" + media.Position.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture));
                After(0.5, () =>
                {
                    barsOk = CheckBars(window, root, media, Path.Combine(output, "mediaprobe.png"));
                    status.Text = "Bars " + (barsOk ? "OK" : "wrong") + "; holding";
                    After(hold, () =>
                    {
                        status.Text = "Playing to the end";
                        media.Play();
                    });
                });
            });
        };
        media.Source = new Uri(clip);

        // LoadedBehavior Manual: the first Pause (or Play) opens the media.
        window.Loaded += (_, _) => media.Pause();
        watchdog.Start();
        app.Run(window);
        return exitCode;
    }

    private static bool CheckBars(Window window, FrameworkElement root, MediaElement media, string path)
    {
        int width = (int)Math.Ceiling(window.ActualWidth), height = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new RenderTargetBitmap(Math.Max(1, width), Math.Max(1, height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)window.Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        Console.WriteLine("SNAPSHOT=" + path);
        byte[] pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        Point origin = media.TranslatePoint(new Point(0, 0), root);
        bool ok = true;
        for (int i = 0; i < s_bars.Length; i++)
        {
            int x = (int)(origin.X + ((i + 0.5) * media.ActualWidth / s_bars.Length));
            int y = (int)(origin.Y + (media.ActualHeight * 0.25));
            int index = ((y * width) + x) * 4;
            Color actual = Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]);
            Color expected = s_bars[i].Color;
            bool match = Math.Abs(actual.R - expected.R) <= 40 && Math.Abs(actual.G - expected.G) <= 40 && Math.Abs(actual.B - expected.B) <= 40;
            ok &= match;
            Console.WriteLine($"BAR {s_bars[i].Name} at {x},{y}: {actual} {(match ? "ok" : "MISMATCH")}");
        }

        return ok;
    }
}
