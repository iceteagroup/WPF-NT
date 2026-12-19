// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;

namespace WpfNt.Platform.Remote;

/// <summary>
///  The locale of the browser, from the page's hello (<c>"locale": {"languages": ["de-AT", "de", "en"], "timeZone":
///  "Europe/Vienna", "hourCycle": "h23"}</c>: <c>navigator.languages</c> and <c>Intl</c>'s resolved options). The
///  backends make it the application's culture and time zone when they start (<see cref="Apply"/>), before its first
///  window, as a desktop application has its user's: the application runs on a server whose own culture says nothing of
///  its user.
/// </summary>
internal sealed class RemoteLocale
{
    /// <summary>The browser's languages, preferred first (BCP 47 tags).</summary>
    internal IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>The browser's time zone (an IANA name), or null.</summary>
    internal string? TimeZone { get; init; }

    /// <summary>The browser's hour cycle (h11, h12, h23, h24), or null.</summary>
    internal string? HourCycle { get; init; }

    /// <summary>The locale of a hello message, or null when it has none.</summary>
    internal static RemoteLocale? FromHello(JsonElement hello)
    {
        if (hello.ValueKind != JsonValueKind.Object || !hello.TryGetProperty("locale", out JsonElement locale) || locale.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        List<string> languages = [];
        if (locale.TryGetProperty("languages", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement language in list.EnumerateArray())
            {
                if (language.ValueKind == JsonValueKind.String && language.GetString() is { Length: > 0 and < 64 } tag && !languages.Contains(tag))
                {
                    languages.Add(tag);
                }
            }
        }

        return new RemoteLocale
        {
            Languages = languages,
            TimeZone = Text(locale, "timeZone"),
            HourCycle = Text(locale, "hourCycle") is "h11" or "h12" or "h23" or "h24" ? Text(locale, "hourCycle") : null,
        };
    }

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and < 64 } text ? text : null;

    /// <summary>
    ///  The culture of the first language .NET knows (not the invariant culture), with the browser's hour cycle in its
    ///  time patterns; null when there is none (or the process runs with invariant globalization).
    /// </summary>
    internal CultureInfo? CreateCulture()
    {
        foreach (string language in Languages)
        {
            CultureInfo culture;
            try
            {
                culture = CultureInfo.GetCultureInfo(language, predefinedOnly: true);
            }
            catch (CultureNotFoundException)
            {
                continue;
            }

            if (culture.Name.Length == 0)
            {
                continue;
            }

            culture = (CultureInfo)culture.Clone();
            if (HourCycle is { } cycle)
            {
                DateTimeFormatInfo format = culture.DateTimeFormat;
                bool twelve = cycle is "h11" or "h12";
                format.ShortTimePattern = WithHourCycle(format.ShortTimePattern, twelve);
                format.LongTimePattern = WithHourCycle(format.LongTimePattern, twelve);
                if (twelve && format.AMDesignator.Length == 0)
                {
                    format.AMDesignator = "AM";
                    format.PMDesignator = "PM";
                }
            }

            return culture;
        }

        return null;
    }

    /// <summary>A time pattern with 12 hours and AM/PM, or 24 hours without them, as it has or not already.</summary>
    internal static string WithHourCycle(string pattern, bool twelve)
    {
        bool hasTwelve = pattern.Contains('h', StringComparison.Ordinal);
        bool hasTwentyFour = pattern.Contains('H', StringComparison.Ordinal);
        if (twelve && !hasTwelve && hasTwentyFour)
        {
            return pattern.Replace('H', 'h') + " tt";
        }

        if (!twelve && hasTwelve)
        {
            return pattern.Replace('h', 'H').Replace("tt", "", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal).Trim();
        }

        return pattern;
    }

    /// <summary>The time zone of the browser, as the server knows it, or null.</summary>
    internal TimeZoneInfo? FindTimeZone()
    {
        if (TimeZone is not { } id)
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    ///  Makes the browser's locale the application's, unless <paramref name="variable"/> is "server" or the application
    ///  has set a culture of its own (on this thread, or as the default of new threads): the current culture and UI
    ///  culture of this thread (the UI thread) and of new threads; the time zone through <c>TZ</c>, which .NET reads for
    ///  <see cref="TimeZoneInfo.Local"/> on Linux and macOS (its cache is cleared, so it applies even if it was read
    ///  before; on Windows the local time zone is the system's and stays). Returns the culture and the time zone applied.
    /// </summary>
    internal static (CultureInfo? Culture, TimeZoneInfo? TimeZone) Apply(RemoteLocale? locale, string variable)
    {
        if (locale is null || string.Equals(Environment.GetEnvironmentVariable(variable), "server", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null);
        }

        CultureInfo? culture = null;
        if (!ApplicationSetCulture() && locale.CreateCulture() is { } created)
        {
            culture = created;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        TimeZoneInfo? zone = null;
        if (!OperatingSystem.IsWindows() && locale.FindTimeZone() is { } found)
        {
            zone = found;
            Environment.SetEnvironmentVariable("TZ", locale.TimeZone);
            TimeZoneInfo.ClearCachedData();
        }

        return (culture, zone);
    }

    /// <summary>
    ///  Whether the application set a culture before the platform started: a default for new threads, or one on this
    ///  thread that differs from the one a new thread gets (the user's default, from the server's environment).
    /// </summary>
    private static bool ApplicationSetCulture()
    {
        if (CultureInfo.DefaultThreadCurrentCulture is not null || CultureInfo.DefaultThreadCurrentUICulture is not null)
        {
            return true;
        }

        string? culture = null, uiCulture = null;
        Thread thread = new(() =>
        {
            culture = CultureInfo.CurrentCulture.Name;
            uiCulture = CultureInfo.CurrentUICulture.Name;
        });

        // Without the execution context: a culture set on this thread flows into threads started from it.
        thread.UnsafeStart();
        thread.Join();
        return CultureInfo.CurrentCulture.Name != culture || CultureInfo.CurrentUICulture.Name != uiCulture;
    }
}
