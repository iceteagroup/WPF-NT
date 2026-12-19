// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace HelloSdk;

/// <summary>
/// Starts the application: in a window (WPF NT chooses the platform: SDL on Linux and macOS), or, with
/// <c>--snapshot &lt;file.png&gt;</c>, on the headless platform: it clicks the button twice, saves the rendered window as
/// a PNG and exits with 0 when the window shows what it should.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        int snapshot = Array.IndexOf(args, "--snapshot");
        HeadlessPlatform? headless = null;
        if (snapshot >= 0)
        {
            headless = new HeadlessPlatform();
            PlatformServices.Use(headless);
        }

        var app = new App();
        app.InitializeComponent();
        if (headless is not null)
        {
            // Once the application has started (StartupUri opened the main window): the snapshot, then exit.
            string path = Path.GetFullPath(snapshot + 1 < args.Length ? args[snapshot + 1] : "hello.png");
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => app.Shutdown(Snapshot(headless, (MainWindow)app.MainWindow, path))));
        }

        return app.Run();
    }

    private static int Snapshot(HeadlessPlatform headless, MainWindow window, string path)
    {
        Settle(headless);
        for (int i = 0; i < 2; i++)
        {
            window.CountButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, window.CountButton));
        }

        Settle(headless);
        HeadlessWindow main = headless.HeadlessWindows.Windows.Single(w => w.Kind == PlatformWindowKind.TopLevel);
        (byte[] pixels, int width, int height) = main.GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");

        // The frame (premultiplied BGRA) as a PNG, with WPF's own encoder.
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path))
        {
            encoder.Save(file);
        }

        // Some pixels are the accent color of the title (App.xaml resource): the window rendered its content.
        int accent = 0;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i] == 0xEB && pixels[i + 1] == 0x63 && pixels[i + 2] == 0x25)
            {
                accent++;
            }
        }

        bool ok = window.Clicks == 2 && window.CountText.Text == "Clicked 2 times" && window.Meter.Value == 2 && accent > 0;
        Console.WriteLine($"{path}: {width}x{height}, {accent} accent pixels; clicks {window.Clicks}, \"{window.CountText.Text}\", meter {window.Meter.Value}");
        Console.WriteLine(ok ? "HelloSdk: OK" : "HelloSdk: FAILED");
        return ok ? 0 : 1;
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
