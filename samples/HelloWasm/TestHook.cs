// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;

namespace HelloWasm;

/// <summary>
/// What the browser smoke test (eng/WPF-NT/wasm/smoke.js) reads from the console when the page is opened with ?test:
/// a "WPFNT-LAYOUT" line with the page position of every named element of each window that loads or changes, and
/// "WPFNT-LOG" lines for what the application did. The test clicks and types at those positions like a user; nothing
/// here drives the application.
/// </summary>
internal static class TestHook
{
    private static readonly Dictionary<Window, string> s_last = new();
    private static bool s_enabled;

    internal static void Install()
    {
        s_enabled = true;

        // The scroll viewers' offsets when they scroll (touch.js measures pans, flings and scroll chaining with them).
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ScrollViewer), System.Windows.Controls.ScrollViewer.ScrollChangedEvent,
            new System.Windows.Controls.ScrollChangedEventHandler((sender, e) =>
            {
                if (ReferenceEquals(sender, e.OriginalSource) && (e.VerticalChange != 0 || e.HorizontalChange != 0) && sender is System.Windows.Controls.ScrollViewer viewer)
                {
                    string owner = (viewer.TemplatedParent as FrameworkElement)?.Name is { Length: > 0 } name ? name : viewer.Name;
                    Log(string.Create(CultureInfo.InvariantCulture, $"scroll {owner} {viewer.VerticalOffset:0.###} {viewer.ViewportHeight:0.###} {viewer.ActualHeight:0.#} {viewer.CanContentScroll} {viewer.HorizontalOffset:0.###} {viewer.ViewportWidth:0.###} {viewer.ActualWidth:0.#}"));
                }
            }));
        // The text boxes' selections (touch.js: a double tap on a word selects it).
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.TextBox), System.Windows.Controls.Primitives.TextBoxBase.SelectionChangedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is System.Windows.Controls.TextBox { SelectionLength: > 0 } box)
                {
                    Log($"selection {box.Name} '{box.SelectedText}'");
                }
            }));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window window)
            {
                window.LayoutUpdated += (_, _) => Layout(window);
                window.Closed += (_, _) =>
                {
                    s_last.Remove(window);
                    Log("closed " + window.Title);
                };
                Log("loaded " + window.Title);
            }
        }));
    }

    // Only when the page was opened with ?test.
    internal static void Log(string text)
    {
        if (s_enabled)
        {
            Console.WriteLine("WPFNT-LOG " + text);
        }
    }

    // The browser API as the page answers it (eng/WPF-NT/wasm/browser-api.js), as JSON.
    internal static async Task<string> BrowserApiAsync()
    {
        var found = new Dictionary<string, object?>();
        async Task<string?> Eval(string script)
        {
            try
            {
                return await WpfNt.Web.Browser.EvalAsync(script);
            }
            catch (WpfNt.Web.BrowserScriptException e)
            {
                return "error: " + e.Message;
            }
        }

        WpfNt.Web.BrowserInfo info = WpfNt.Web.Browser.Info;
        found["available"] = WpfNt.Web.Browser.IsAvailable;
        found["ua"] = info.UserAgent;
        found["url"] = info.Url;
        found["languages"] = info.Languages;
        found["timeZone"] = info.TimeZone;
        found["query"] = WpfNt.Web.Browser.QueryParameters;
        found["sum"] = await Eval("1 + 2");
        found["promise"] = await Eval("Promise.resolve({ a: 1 })");
        found["throws"] = await Eval("throw new Error('boom')");
        WpfNt.Web.Browser.Storage["written"] = "by the application";
        found["stored"] = WpfNt.Web.Browser.Storage["written"];
        found["keys"] = WpfNt.Web.Browser.Storage.Keys;
        found["valid"] = WpfNt.Devices.Device.Valid;
        WpfNt.Devices.Device.Preferences.Set("theme", "dark");
        found["preference"] = WpfNt.Devices.Device.Preferences.Get("theme", "");
        WpfNt.Devices.Device.Preferences.Set("count", 42);
        found["count"] = WpfNt.Devices.Device.Preferences.Get("count", 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        found["geolocation"] = WpfNt.Devices.Device.Geolocation.IsSupported;
        found["canOpen"] = await WpfNt.Devices.Device.Launcher.CanOpenAsync("tel:123") && !await WpfNt.Devices.Device.Launcher.CanOpenAsync("lyft://ride");
        WpfNt.Devices.Location? location = await WpfNt.Devices.Device.Geolocation.GetLocationAsync(new WpfNt.Devices.GeolocationRequest(WpfNt.Devices.GeolocationAccuracy.High, TimeSpan.FromSeconds(10)));
        found["location"] = location is null ? null : location.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + location.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
        found["shared"] = WpfNt.Devices.Device.Sharing.IsSupported && await WpfNt.Devices.Device.Sharing.ShareTextAsync("Probe", "shared text");
        // Written by hand: the trimmed page has no reflection-based serializer.
        using var stream = new MemoryStream();
        using (var json = new System.Text.Json.Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            foreach ((string key, object? value) in found)
            {
                json.WritePropertyName(key);
                switch (value)
                {
                    case null:
                        json.WriteNullValue();
                        break;
                    case bool b:
                        json.WriteBooleanValue(b);
                        break;
                    case string text:
                        json.WriteStringValue(text);
                        break;
                    case IReadOnlyDictionary<string, string> map:
                        json.WriteStartObject();
                        foreach ((string k, string v) in map)
                        {
                            json.WriteString(k, v);
                        }

                        json.WriteEndObject();
                        break;
                    case IEnumerable<string> list:
                        json.WriteStartArray();
                        foreach (string item in list)
                        {
                            json.WriteStringValue(item);
                        }

                        json.WriteEndArray();
                        break;
                    default:
                        json.WriteStringValue(value.ToString());
                        break;
                }
            }

            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    // The named elements of the window's logical tree (what the XAML names; open menus and drop-downs included).
    private static void Layout(Window window)
    {
        var parts = new List<string>();
        Collect(window, parts);
        string line = string.Join(";", parts);
        if (!s_last.TryGetValue(window, out string? last) || last != line)
        {
            s_last[window] = line;
            Console.WriteLine($"WPFNT-LAYOUT {window.Title}|{line}");
        }
    }

    private static void Collect(DependencyObject parent, List<string> parts)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is FrameworkElement { Name.Length: > 0, IsVisible: true, ActualWidth: > 0 } element
                && PresentationSource.FromVisual(element) is { CompositionTarget: { } target })
            {
                // PointToScreen gives device pixels of the page; the test clicks in CSS pixels.
                double scale = target.TransformToDevice.M11;
                Point origin = element.PointToScreen(new Point(0, 0));
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{element.Name}={origin.X / scale:0.#},{origin.Y / scale:0.#},{element.ActualWidth:0.#},{element.ActualHeight:0.#}"));
            }

            Collect(node, parts);
        }
    }
}
