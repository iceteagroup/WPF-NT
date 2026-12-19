// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NorthwindDashboard.Data;
using NorthwindDashboard.Dialogs;
using WpfNt.Platform.iOS;

namespace NorthwindDashboard;

/// <summary>
/// The scripted tour of the iOS sample (<c>--tour</c>), for screenshots in the iOS Simulator: it shows the Overview,
/// scrolls it, shows Orders, opens the order dialog of the latest order as a real modal dialog (<c>ShowDialog</c>, a
/// nested dispatcher frame on WPF's UI thread), closes it, and shows Sales. Before each screenshot it writes
/// <c>WPFNT-SHOT name</c> to standard output and holds still: the CI script (.github/workflows/wpfnt-ios.yml) takes
/// the screenshot when it reads the line. With <c>--shot-ack</c> the tour holds until the script has taken it and
/// created <c>wpfnt-shot-name.done</c> in the app's temporary folder (the simulator's console output can arrive a
/// minute late, so fixed pauses desynchronised the screenshots); without it, for a few seconds. It also writes the
/// accessibility elements VoiceOver sees (Orders, the dialog) and <c>WPFNT-TOUR done</c> at the end.
/// </summary>
internal static class Tour
{
    private const int HoldMs = 4000;
    private const int AckTimeoutMs = 120_000;

    private static bool s_waitForAck;

    public static void Start(MainWindow window, bool waitForAck)
    {
        s_waitForAck = waitForAck;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Run(window)));
    }

    private static async void Run(MainWindow window)
    {
        try
        {
            await Settle(window, 4000);
            await Shot(window, "overview");

            if (FindScrollViewer(window.CurrentView) is ScrollViewer viewer)
            {
                viewer.ScrollToVerticalOffset(Math.Min(viewer.ScrollableHeight, Math.Max(400, viewer.ViewportHeight * 0.8)));
                await Settle(window, 1500);
                await Shot(window, "overview-scrolled");
                viewer.ScrollToVerticalOffset(0);
            }
            else
            {
                Console.WriteLine("WPFNT-TOUR: no scroll viewer in the Overview");
            }

            window.ShowView(DashboardArea.Orders);
            await Settle(window, 2500);
            WpfNtAppDelegate.DumpAccessibility();
            await Shot(window, "orders");

            Order order = window.Dashboard.Database.Orders[^1];
            OrderDialog dialog = OrderDialog.Create(window, window.Dashboard, order);
            bool closed = false;
            dialog.Closed += (s, e) => closed = true;

            // A real modal dialog: ShowDialog runs a nested dispatcher frame; the tour goes on inside it.
            _ = window.Dispatcher.BeginInvoke(new Action(() =>
            {
                Console.WriteLine("WPFNT-TOUR: ShowDialog");
                bool? result = dialog.ShowDialog();
                Console.WriteLine($"WPFNT-TOUR: ShowDialog returned {result?.ToString() ?? "null"}");
            }));
            await Settle(window, 2500);
            WpfNtAppDelegate.DumpAccessibility();
            await Shot(window, "order-dialog");
            dialog.Close();
            await Settle(window, 1000);
            Console.WriteLine($"WPFNT-TOUR: dialog closed: {closed}");

            window.ShowView(DashboardArea.Sales);
            await Settle(window, 2500);
            await Shot(window, "sales");

            window.ShowView(DashboardArea.Overview);
            await Settle(window, 1500);
        }
        catch (Exception e)
        {
            Console.WriteLine("WPFNT-TOUR: failed: " + e);
        }

        Console.WriteLine("WPFNT-TOUR done");
    }

    // Waits until WPF is idle (layout and rendering done), then for the frame to reach the screen.
    private static async Task Settle(Window window, int milliseconds)
    {
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(milliseconds);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static async Task Shot(Window window, string name)
    {
        WpfNtAppDelegate.DumpPresentation();
        Console.WriteLine("WPFNT-SHOT " + name);
        Console.Out.Flush();
        if (!s_waitForAck)
        {
            await Task.Delay(HoldMs);
            return;
        }

        string ack = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wpfnt-shot-" + name + ".done");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!System.IO.File.Exists(ack))
        {
            if (watch.ElapsedMilliseconds > AckTimeoutMs)
            {
                Console.WriteLine("WPFNT-TOUR: no screenshot acknowledgement for " + name);
                return;
            }

            await Task.Delay(250);
        }
    }

    private static ScrollViewer FindScrollViewer(DependencyObject root)
    {
        if (root is null)
        {
            return null;
        }

        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            DependencyObject d = queue.Dequeue();
            if (d is ScrollViewer { ScrollableHeight: > 100 } viewer)
            {
                return viewer;
            }

            int count = d is Visual ? VisualTreeHelper.GetChildrenCount(d) : 0;
            for (int i = 0; i < count; i++)
            {
                queue.Enqueue(VisualTreeHelper.GetChild(d, i));
            }
        }

        return null;
    }
}
