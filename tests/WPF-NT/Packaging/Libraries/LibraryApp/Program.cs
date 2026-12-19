// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CodeLibrary;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using XamlLibrary;

namespace LibraryApp;

/// <summary>
/// Shows a window with a control of each class library on the headless platform and checks that it rendered: exit
/// code 0 when it did.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main()
    {
        var headless = new HeadlessPlatform();
        PlatformServices.Use(headless);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var greeting = new Greeting();
        var badge = new Badge { Count = 3 };
        var window = new Window { Width = 320, Height = 160, Content = new StackPanel { Children = { greeting, badge } } };
        int result = 1;
        app.Startup += (_, _) =>
        {
            window.Show();
            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Settle(headless);
                HeadlessWindow main = headless.HeadlessWindows.Windows.Single(w => w.Kind == PlatformWindowKind.TopLevel);
                bool framed = main.GetFrame() is not null;
                bool ok = framed && greeting.Text == "Hello from a XAML library" && greeting.ConvertedText == "Converted: library" && greeting.ActualHeight > 0 && badge.Text == "3" && badge.ActualWidth > 0;
                string wpf = typeof(Window).Assembly.Location;
                Console.WriteLine($"frame {framed}; converted \"{greeting.ConvertedText}\"; greeting \"{greeting.Text}\" {greeting.ActualWidth}x{greeting.ActualHeight}; badge \"{badge.Text}\" {badge.ActualWidth}x{badge.ActualHeight}");
                Console.WriteLine($"PresentationFramework: {wpf}");
                Console.WriteLine(ok ? "LibraryApp: OK" : "LibraryApp: FAILED");
                result = ok ? 0 : 1;
                app.Shutdown(result);
            }));
        };

        app.Run();
        return result;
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
