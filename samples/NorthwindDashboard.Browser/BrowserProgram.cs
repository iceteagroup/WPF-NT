// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using NorthwindDashboard.Data;
using WpfNt.Platform.Browser;

namespace NorthwindDashboard;

/// <summary>
/// The dashboard's entry point in a web page (docs/WASM.md). Options are the page's query string:
/// <c>?view=Sales</c> starts on a view (Overview, Sales, Orders, Fulfillment, Products, Customers, Team),
/// <c>?onlineMaps</c> loads map tiles from the network, <c>?nojspi</c> makes the backend behave as in a browser
/// without JavaScript Promise Integration, <c>?test</c> prints the lines the smoke test reads.
/// </summary>
public static class BrowserProgram
{
    public static async Task Main(string[] args)
    {
        // The live app formats for en-US (dates, currency).
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;

        // A page has no system fonts: Inter (the dashboard's), Liberation Sans (for Segoe UI and Arial) and DejaVu
        // Sans (symbols) are fetched before WPF starts.
        await BrowserApplication.LoadFontsAsync(
            "fonts/Inter-Regular.ttf", "fonts/Inter-SemiBold.ttf", "fonts/Inter-Bold.ttf",
            "fonts/LiberationSans-Regular.ttf", "fonts/DejaVuSans.ttf");

        BrowserApplication.RunAsync(async () =>
        {
            bool test = args.Contains("--test");
            double start = Environment.TickCount64;

            // Map tiles are fetched from another origin: off unless asked for.
            App.OfflineMaps = !args.Contains("--onlineMaps");
            var app = new App();
            app.InitializeComponent();
            var window = new MainWindow();
            int index = Array.IndexOf(args, "--view");
            if (index >= 0 && index + 1 < args.Length && Enum.TryParse(args[index + 1], true, out DashboardArea area))
            {
                window.ShowView(area);
            }

            if (test)
            {
                // What the browser scenarios (eng/WPF-NT/wasm/northwind.js, touch.js) read: when the dashboard is shown,
                // where its navigation buttons, the Orders view's search box and grid and the Customers grid are (CSS
                // pixels of the page, printed again when they move), and the scroll viewers' vertical offsets when they
                // scroll.
                string last = string.Empty;
                void Layout()
                {
                    var parts = new List<string>();
                    foreach (string name in new[] { "overviewButton", "salesButton", "ordersButton", "fulfillmentButton", "productsButton", "customersButton", "teamButton", "searchBox", "ordersGrid", "customersGrid" })
                    {
                        if ((window.FindName(name) ?? Find(window, name)) is System.Windows.FrameworkElement { IsVisible: true } element
                            && System.Windows.PresentationSource.FromVisual(element) is { CompositionTarget: { } target })
                        {
                            double scale = target.TransformToDevice.M11;
                            System.Windows.Point origin = element.PointToScreen(default);
                            parts.Add(FormattableString.Invariant($"{name}={origin.X / scale:0.#},{origin.Y / scale:0.#},{element.ActualWidth:0.#},{element.ActualHeight:0.#}"));
                        }
                    }

                    string line = string.Join(";", parts);
                    if (line != last)
                    {
                        last = line;
                        Console.WriteLine("WPFNT-LAYOUT Northwind|" + line);
                    }
                }

                window.ContentRendered += (_, _) =>
                {
                    Console.WriteLine($"WPFNT-LOG rendered after {Environment.TickCount64 - start} ms");
                    Layout();
                    window.LayoutUpdated += (_, _) => Layout();
                };
                System.Windows.EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ScrollViewer), System.Windows.Controls.ScrollViewer.ScrollChangedEvent,
                    new System.Windows.Controls.ScrollChangedEventHandler((sender, e) =>
                    {
                        if (ReferenceEquals(sender, e.OriginalSource) && e.VerticalChange != 0 && sender is System.Windows.Controls.ScrollViewer viewer)
                        {
                            string owner = (viewer.TemplatedParent as System.Windows.FrameworkElement)?.Name is { Length: > 0 } name ? name : viewer.Name;
                            Console.WriteLine(FormattableString.Invariant($"WPFNT-LOG scroll {owner} {viewer.VerticalOffset:0.###} {viewer.ViewportHeight:0.###} {viewer.ActualHeight:0.#} {viewer.CanContentScroll}"));
                        }
                    }));
            }

            static System.Windows.FrameworkElement? Find(System.Windows.DependencyObject parent, string name)
            {
                for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    System.Windows.DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                    if (child is System.Windows.FrameworkElement { Name: var n } element && n == name)
                    {
                        return element;
                    }

                    if (Find(child, name) is { } found)
                    {
                        return found;
                    }
                }

                return null;
            }

            // The same call as on the desktop: with JavaScript Promise Integration the loop runs inside it; without,
            // it returns and the page's events drive the dispatcher.
            await app.RunAsync(window);
        });
    }
}
