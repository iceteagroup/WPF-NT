// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Devices;
using WpfNt.Web;

namespace RemoteProbe;

/// <summary>
/// The application of tests/remote/scroll.js: a page (a scroll viewer) of rows that differ from each other, with a list
/// inside it (a ListBox that scrolls by items, 320 high) after the first rows; and of tests/remote/browser.js: its
/// "Probe the browser" button runs the browser API (Browser, every module of Device the page implements) and writes what it found as JSON in a text box.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new MainWindow();
        app.MainWindow = window;
        window.Show();
        return app.Run();
    }
}

/// <summary>The main window: the page.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Name = "mainWindow";
        Title = "Remote Probe";
        Width = 640;
        Height = 480;
        Background = Brushes.White;

        var rows = new StackPanel { Name = "rows" };
        var result = new TextBox { Name = "result", Height = 40, Margin = new Thickness(12, 8, 12, 8), IsReadOnly = true };
        var probe = new Button { Name = "probeButton", Content = "Probe the browser", Height = 36, Margin = new Thickness(12, 8, 12, 0) };
        probe.Click += async (_, _) => result.Text = await ProbeAsync();
        rows.Children.Add(probe);
        rows.Children.Add(result);
        for (int i = 0; i < 12; i++)
        {
            rows.Children.Add(Row($"Page row {i}", i));
        }

        var list = new ListBox { Name = "list", Height = 320, Margin = new Thickness(12, 8, 12, 8) };
        for (int i = 0; i < 300; i++)
        {
            list.Items.Add(new TextBlock { Text = $"List item {i} " + new string('·', i % 23), Padding = new Thickness(4, 6, 4, 6), FontSize = 15 });
        }

        rows.Children.Add(list);
        for (int i = 12; i < 80; i++)
        {
            rows.Children.Add(Row($"Page row {i}", i));
        }

        Content = new ScrollViewer { Name = "page", Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // The browser API, as tests/remote/browser.js checks it: what each member gave.
    private static async Task<string> ProbeAsync()
    {
        var found = new Dictionary<string, object?>();
        async Task<string?> Eval(string script)
        {
            try
            {
                return await Browser.EvalAsync(script);
            }
            catch (BrowserScriptException e)
            {
                return "error: " + e.Message;
            }
        }

        found["available"] = Browser.IsAvailable;
        BrowserInfo info = Browser.Info;
        found["ua"] = info.UserAgent;
        found["url"] = info.Url;
        found["referrer"] = info.Referrer;
        found["os"] = info.OperatingSystem;
        found["languages"] = info.Languages;
        found["timeZone"] = info.TimeZone;
        found["mobile"] = info.IsMobile;
        found["features"] = info.Features;
        found["query"] = Browser.QueryParameters;
        found["culture"] = Browser.Culture?.Name;
        found["sum"] = await Eval("1 + 2");
        found["promise"] = await Eval("Promise.resolve({ a: 1 })");
        found["undefined"] = await Eval("undefined");
        found["throws"] = await Eval("throw new Error('boom')");
        found["title"] = await Eval("document.title");
        found["seed"] = Browser.Storage["seed"];
        Browser.Storage["written"] = "by the application";
        found["keys"] = Browser.Storage.Keys.Order().ToArray();
        Browser.Storage["gone"] = "soon";
        Browser.Storage.Remove("gone");
        // Device: the page's modules (WebDeviceModules), on the server's side.
        found["valid"] = Device.Valid;
        Device.Preferences.Set("theme", "dark");
        found["preference"] = Device.Preferences.Get("theme", "");
        Device.Preferences.Set("count", 42);
        Device.Preferences.Set("ratio", 0.25);
        Device.Preferences.Set("name", "Ada", "profile");
        found["typed"] = $"{Device.Preferences.Get("count", 0)} {Device.Preferences.Get("ratio", 0.0).ToString(System.Globalization.CultureInfo.InvariantCulture)} {Device.Preferences.Get("name", "", "profile")}";
        Device.Preferences.Clear("profile");
        found["cleared"] = !Device.Preferences.ContainsKey("name", "profile") && Device.Preferences.ContainsKey("count");
        found["vibrate"] = Device.Vibration.IsSupported;
        found["share"] = Device.Sharing.IsSupported;
        found["geolocation"] = Device.Geolocation.IsSupported;
        found["download"] = Browser.Download("probe.txt", System.Text.Encoding.UTF8.GetBytes("probe"), "text/plain");
        found["open"] = await Device.Launcher.OpenAsync("https://example.com/opened");
        found["openScript"] = await Device.Launcher.OpenAsync("javascript:alert(1)");
        found["canOpen"] = $"{await Device.Launcher.CanOpenAsync("tel:123")} {await Device.Launcher.CanOpenAsync("lyft://ride")}";
        string file = Path.Combine(Path.GetTempPath(), "launched.txt");
        File.WriteAllText(file, "launched");
        found["openFile"] = await Device.Launcher.OpenFileAsync(file);
        if (Device.Sharing.IsSupported)
        {
            found["shared"] = await Device.Sharing.ShareTextAsync("Probe", "shared text");
            found["sharedUri"] = await Device.Sharing.ShareUriAsync("Link", "https://example.com/shared");
        }

        if (Device.Vibration.IsSupported)
        {
            Device.Vibration.Vibrate(200);
            Device.HapticFeedback.Perform(HapticFeedbackType.Heavy);
        }

        Location? location = await Device.Geolocation.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(10)));
        found["location"] = location is null ? null : $"{location.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)} {location.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        found["lastLocation"] = Device.Geolocation.GetLastKnownLocation()?.Latitude;
        found["listening"] = await Device.Geolocation.StartListeningForegroundAsync();
        found["sms"] = $"{Device.Sms.IsSupported} {Device.Sms.IsComposeSupported} {await Device.Sms.ComposeAsync("hello there", "+1555")}";
        found["email"] = await Device.Email.ComposeAsync("Subject", "Body", "a@example.com");
        found["dialer"] = await Device.PhoneDialer.OpenAsync("+1 (555) 010");
        found["map"] = await Device.Map.OpenAsync(41.9, 12.5, new MapLaunchOptions { Name = "Rome" });
        found["unsupported"] = !Device.Media.IsSupported && !Device.SecureStorage.IsSupported && !Device.Contacts.IsSupported
            && !Device.LocalNotification.IsSupported && !Device.BarcodeScanner.IsSupported && !Device.Authentication.IsAvailable
            && Device.Permissions.Check(PermissionType.Camera) == PermissionStatus.Unknown;
        return JsonSerializer.Serialize(found);
    }

    // A row whose pixels differ from every other row's (the tests measure how far the content moved by matching rows).
    private static Border Row(string text, int i) => new()
    {
        Height = 56,
        Margin = new Thickness(12, 0, 12, 4),
        Background = new SolidColorBrush(Color.FromRgb((byte)(230 - (i * 7 % 60)), (byte)(235 - (i * 13 % 50)), (byte)(245 - (i * 5 % 40)))),
        Child = new TextBlock { Text = text + "  " + new string('■', 1 + (i % 17)), FontSize = 18, Margin = new Thickness(10, 14, 10, 0) },
    };
}
