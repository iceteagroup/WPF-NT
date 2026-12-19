// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using WpfNt.Platform;

namespace WpfNt.Web;

/// <summary>
/// The web page the application is shown in: with the browser backend (WebAssembly, the application runs in the page)
/// and with the remote backend (the application runs on a server, the page shows it), the same code works in both.
/// Elsewhere (desktop, mobile) <see cref="IsAvailable"/> is false, the information is empty and the methods throw
/// <see cref="PlatformNotSupportedException"/>.
/// </summary>
/// <remarks>
/// Features of the device (open a link, share, location, vibration, preferences...) are in
/// <c>WpfNt.Devices.Device</c>, implemented over the page in both backends. What only a remote application decides
/// (uploads, downloads, the clipboard) is in <c>WpfNt.Platform.Remote.Remote</c>.
/// </remarks>
public static class Browser
{
    private static BrowserStorage? s_storage;

    private static IPlatformBrowser? Page
    {
        get
        {
            try
            {
                return PlatformServices.Current.Browser;
            }
            catch (InvalidOperationException)
            {
                return null;   // no platform could start
            }
        }
    }

    /// <summary>Gets whether the application is shown in a web page.</summary>
    public static bool IsAvailable => Page is not null;

    /// <summary>Gets what the browser says about itself and the page (<see cref="BrowserInfo.Empty"/> outside a browser).</summary>
    public static BrowserInfo Info => Page?.Info ?? BrowserInfo.Empty;

    /// <summary>Gets the browser's user agent string, or empty.</summary>
    public static string UserAgent => Info.UserAgent;

    /// <summary>Gets the address of the page, or empty.</summary>
    public static string Url => Info.Url;

    /// <summary>Gets the parameters of the page's address (its query string), or none.</summary>
    public static IReadOnlyDictionary<string, string> QueryParameters
    {
        get
        {
            Dictionary<string, string> result = new(StringComparer.Ordinal);
            if (Uri.TryCreate(Url, UriKind.Absolute, out Uri? uri) && uri.Query.Length > 1)
            {
                foreach (string pair in uri.Query[1..].Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int equals = pair.IndexOf('=', StringComparison.Ordinal);
                    string key = Uri.UnescapeDataString((equals < 0 ? pair : pair[..equals]).Replace('+', ' '));
                    string value = equals < 0 ? string.Empty : Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
                    result.TryAdd(key, value);
                }
            }

            return result;
        }
    }

    /// <summary>Gets the culture of the user's preferred language in the browser, or null.</summary>
    public static CultureInfo? Culture => Page?.Culture;

    /// <summary>Gets the browser's time zone, or null (unknown here, or not in a browser).</summary>
    public static TimeZoneInfo? TimeZone => Page?.TimeZone;

    /// <summary>
    /// Runs JavaScript in the page, in its global scope (an indirect <c>eval</c>), and returns the value of its last
    /// statement as JSON (<c>JSON.stringify</c>; awaited first when it is a promise), or null for <c>undefined</c>. For
    /// example <c>await Browser.EvalAsync("navigator.onLine")</c> is <c>"true"</c>. With the remote backend the script
    /// runs in the user's browser and the result comes back over the connection (the page's Content Security Policy
    /// allows <c>eval</c> for it; inline scripts stay blocked).
    /// </summary>
    /// <exception cref="BrowserScriptException">The script threw, or its value cannot be serialized (the task faults).</exception>
    /// <exception cref="PlatformNotSupportedException">The application is not shown in a web page.</exception>
    public static Task<string?> EvalAsync(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return Required.EvalAsync(script);
    }

    /// <summary>
    /// Gets the application's part of the page's <c>localStorage</c>: kept by the user's browser for the site (not by the
    /// server), separately for each application path. <c>WpfNt.Devices.Device.Preferences</c> keeps its values
    /// there. With the remote backend the server keeps a copy for the session (what the page had when it connected, then
    /// the application's changes, which are written in the page), so reads are synchronous; the page's values must fit
    /// in 48 KB.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The application is not shown in a web page (when it is used).</exception>
    public static BrowserStorage Storage => s_storage ??= new BrowserStorage();

    internal static IPlatformBrowser Required => Page ?? throw NotInBrowser();

    /// <summary>Downloads data in the browser as a file of this name; false when it was refused (the remote backend's <c>Downloading</c>).</summary>
    /// <exception cref="PlatformNotSupportedException">The application is not shown in a web page.</exception>
    public static bool Download(string fileName, byte[] data, string contentType = "application/octet-stream")
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        ArgumentNullException.ThrowIfNull(data);
        return Required.Download(Path.GetFileName(fileName), data, contentType);
    }

    private static PlatformNotSupportedException NotInBrowser()
        => new("WPF NT: the application is not shown in a web page (Browser.IsAvailable is false).");
}

/// <summary>The application's part of the page's <c>localStorage</c> (<see cref="Browser.Storage"/>).</summary>
public sealed class BrowserStorage
{
    internal BrowserStorage()
    {
    }

    /// <summary>Gets or sets the value of a key; null when absent, and setting null removes it.</summary>
    public string? this[string key]
    {
        get => Browser.Required.GetStorageItem(key);
        set => Browser.Required.SetStorageItem(key, value);
    }

    /// <summary>Gets the keys.</summary>
    public IReadOnlyList<string> Keys => Browser.Required.StorageKeys;

    /// <summary>Whether a key has a value.</summary>
    public bool ContainsKey(string key) => this[key] is not null;

    /// <summary>Removes a key.</summary>
    public void Remove(string key) => this[key] = null;

    /// <summary>Removes every key of the application.</summary>
    public void Clear()
    {
        foreach (string key in Keys.ToList())
        {
            Remove(key);
        }
    }
}

/// <summary>What a browser says about itself and the page it shows (<see cref="Browser"/>).</summary>
/// <param name="UserAgent">The browser's user agent string (<c>navigator.userAgent</c>).</param>
/// <param name="Url">The address of the page (<c>location.href</c>).</param>
/// <param name="Referrer">The page that linked to it (<c>document.referrer</c>), or empty.</param>
/// <param name="OperatingSystem">
/// The operating system the browser reports (<c>navigator.userAgentData.platform</c>, else <c>navigator.platform</c>):
/// "Windows", "macOS", "Android", "iPhone", "Linux x86_64"...
/// </param>
/// <param name="Languages">The user's languages, the preferred first (<c>navigator.languages</c>).</param>
/// <param name="TimeZone">The IANA time zone of the browser (<c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>).</param>
/// <param name="IsMobile">Whether the browser says it runs on a phone or a tablet.</param>
/// <param name="Features">
/// The device features the browser has: "vibrate" (<c>navigator.vibrate</c>), "share" (<c>navigator.share</c>),
/// "geolocation" (<c>navigator.geolocation</c>).
/// </param>
public sealed record BrowserInfo(
    string UserAgent,
    string Url,
    string Referrer,
    string OperatingSystem,
    IReadOnlyList<string> Languages,
    string TimeZone,
    bool IsMobile,
    IReadOnlyList<string> Features)
{
    /// <summary>Gets nothing known (not in a browser).</summary>
    public static BrowserInfo Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, [], string.Empty, false, []);

    /// <summary>Whether the browser has a device feature (see <see cref="Features"/>).</summary>
    public bool Has(string name) => Features.Contains(name);

    /// <summary>The info a page sends as JSON: {"ua", "url", "ref", "os", "langs", "tz", "mobile", "caps"} (the backends).</summary>
    public static BrowserInfo FromJson(JsonElement json)
    {
        bool isObject = json.ValueKind == JsonValueKind.Object;
        string Text(string name) => isObject && json.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

        List<string> Texts(string name)
        {
            List<string> list = [];
            if (isObject && json.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array)
            {
                list.AddRange(array.EnumerateArray().Where(l => l.ValueKind == JsonValueKind.String).Select(l => l.GetString()!));
            }

            return list;
        }

        bool mobile = isObject && json.TryGetProperty("mobile", out JsonElement m) && m.ValueKind == JsonValueKind.True;
        return new(Text("ua"), Text("url"), Text("ref"), Text("os"), Texts("langs"), Text("tz"), mobile, Texts("caps"));
    }

    /// <summary>The culture of the user's preferred language, or null.</summary>
    internal CultureInfo? Culture()
    {
        foreach (string language in Languages)
        {
            try
            {
                return CultureInfo.GetCultureInfo(language);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return null;
    }

    /// <summary>The browser's time zone, or null when this system does not know it.</summary>
    internal TimeZoneInfo? FindTimeZone()
    {
        if (TimeZone.Length == 0)
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}

/// <summary>A script run in the page (<see cref="Browser.EvalAsync"/>) threw, or its value could not be serialized.</summary>
public sealed class BrowserScriptException : Exception
{
    /// <summary>Creates the exception.</summary>
    public BrowserScriptException()
    {
    }

    /// <summary>Creates the exception with the page's message.</summary>
    public BrowserScriptException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the page's message and its cause.</summary>
    public BrowserScriptException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
