// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace FluentMarkup;

/// <summary>
/// <c>FluentMarkup [dark]</c>: the window. <c>FluentMarkup -snapshot picture.png [dark]</c>: the window rendered on the
/// headless platform, saved as a PNG.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        int snapshot = Array.IndexOf(args, "-snapshot");
        HeadlessPlatform? headless = null;
        if (snapshot >= 0)
        {
            headless = new HeadlessPlatform();
            PlatformServices.Use(headless);
        }

        var app = new Application { ThemeMode = args.Contains("dark") ? ThemeMode.Dark : ThemeMode.Light };
        var window = new MainWindow();
        if (headless is not null)
        {
            string path = Path.GetFullPath(snapshot + 1 < args.Length ? args[snapshot + 1] : "fluent-markup.png");
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => app.Shutdown(Snapshot(headless, path))));
        }

        return app.Run(window);
    }

    private static int Snapshot(HeadlessPlatform headless, string path)
    {
        Settle(headless);
        HeadlessWindow main = headless.HeadlessWindows.Windows.Single(w => w.Kind == PlatformWindowKind.TopLevel);
        if (main.GetFrame() is not (byte[] pixels, int width, int height))
            return 3;
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path))
            encoder.Save(file);
        Console.WriteLine($"{path}: {width}x{height}");
        return 0;
    }

    // Runs the dispatcher until the window has presented its frames: at least 300 ms, then until no new frame came
    // for 400 ms (at most 20 s).
    private static void Settle(HeadlessPlatform headless)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int last = -1;
        long changed = 0;
        while ((watch.ElapsedMilliseconds < 300 || watch.ElapsedMilliseconds - changed < 400) && watch.ElapsedMilliseconds < 20000)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            int frames = headless.HeadlessWindows.Windows.Sum(w => w.FrameCount);
            if (frames != last)
            {
                last = frames;
                changed = watch.ElapsedMilliseconds;
            }

            Thread.Sleep(10);
        }
    }
}
