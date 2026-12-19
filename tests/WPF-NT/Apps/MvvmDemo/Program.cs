// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;

namespace WpfNt.Apps.MvvmDemo;

/// <summary>Runs the MVVM demo window (on the platform WPF NT selects).</summary>
/// <remarks><c>--exit-after &lt;ms&gt;</c> closes the window after a delay (scripted runs).</remarks>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application();
        var window = (Window)XamlReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MainWindow.xaml")));
        window.DataContext = new MainViewModel();

        var originTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        originTimer.Tick += (_, _) =>
        {
            originTimer.Stop();
            Point origin = window.PointToScreen(new Point(0, 0));
            Console.WriteLine(FormattableString.Invariant($"ORIGIN {origin.X:0} {origin.Y:0}"));
        };
        originTimer.Start();

        int exitAfter = args.Length >= 2 && args[0] == "--exit-after" ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (exitAfter > 0)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(exitAfter) };
            timer.Tick += (_, _) => window.Close();
            timer.Start();
        }

        return app.Run(window);
    }
}
