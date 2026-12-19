// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>
/// What the automation of the controls that draw their items themselves (charts, gauges, calendars, schedulers, maps,
/// media: their *.Automation.cs) shares besides PresentationFramework's PlatformAutomation: arguments of dates, times
/// and numbers, the details of a page, the texts of dates.
/// </summary>
internal static class DrawnControlAutomation
{
    internal static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "o"];

    /// <summary>A date argument: a DateTime, or text (ISO 8601, else the current culture's).</summary>
    internal static DateTime Date(IReadOnlyDictionary<string, object> arguments, string name)
        => ToDate(PlatformAutomation.Required(arguments, name), name);

    internal static DateTime? OptionalDate(IReadOnlyDictionary<string, object> arguments, string name)
        => arguments.TryGetValue(name, out object value) && value is not null ? ToDate(value, name) : null;

    internal static DateTime ToDate(object value, string name) => value switch
    {
        DateTime date => date,
        DateTimeOffset offset => offset.DateTime,
        DateOnly day => day.ToDateTime(TimeOnly.MinValue),
        _ when DateTime.TryParseExact(PlatformAutomation.Text(value), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime exact) => exact,
        _ when DateTime.TryParse(PlatformAutomation.Text(value), CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime parsed) => parsed,
        _ => throw new AutomationException($"the argument '{name}' must be a date (yyyy-MM-dd or yyyy-MM-ddTHH:mm), not '{PlatformAutomation.Text(value)}'"),
    };

    /// <summary>A number argument.</summary>
    internal static double Number(IReadOnlyDictionary<string, object> arguments, string name)
        => ToNumber(PlatformAutomation.Required(arguments, name), name);

    internal static double? OptionalNumber(IReadOnlyDictionary<string, object> arguments, string name)
        => arguments.TryGetValue(name, out object value) && value is not null ? ToNumber(value, name) : null;

    private static double ToNumber(object value, string name) => value switch
    {
        double d => d,
        string s when double.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
        IConvertible c and not string => c.ToDouble(CultureInfo.InvariantCulture),
        _ => throw new AutomationException($"the argument '{name}' must be a number, not '{PlatformAutomation.Text(value)}'"),
    };

    internal static int? OptionalInt(IReadOnlyDictionary<string, object> arguments, string name)
        => arguments.TryGetValue(name, out object value) && value is not null ? PlatformAutomation.Int(arguments, name) : null;

    /// <summary>A time argument: seconds (a number), or text as a media player shows it (m:ss, h:mm:ss).</summary>
    internal static TimeSpan Time(IReadOnlyDictionary<string, object> arguments, string name)
    {
        object value = PlatformAutomation.Required(arguments, name);
        if (value is TimeSpan span)
        {
            return span;
        }

        string text = PlatformAutomation.Text(value).Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        string[] parts = text.Split(':');
        if (parts.Length is 2 or 3 && parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
        {
            double total = parts.Aggregate(0d, (sum, p) => (sum * 60) + double.Parse(p, CultureInfo.InvariantCulture));
            return TimeSpan.FromSeconds(total);
        }

        throw new AutomationException($"the argument '{name}' must be seconds or m:ss, not '{text}'");
    }

    /// <summary>A date as automation shows it: the day (yyyy-MM-dd), with the time when there is one.</summary>
    internal static string DateText(DateTime date)
        => date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A small square around a point: the area <see cref="PlatformAutomation.ClickAt"/> clicks the centre of.</summary>
    internal static Rect Around(Point point) => new(point.X - 1, point.Y - 1, 2, 2);

    /// <summary>Whether an area is on an element (its own coordinates).</summary>
    internal static bool IsOn(FrameworkElement element, Rect area)
        => !area.IsEmpty && area.Width > 0 && area.Height > 0 && new Rect(element.RenderSize).Contains(new Point(area.X + (area.Width / 2), area.Y + (area.Height / 2)));

    /// <summary>The items of a list by index (a number) or the text <paramref name="text"/> gives (or <paramref name="id"/>, exactly, first).</summary>
    internal static int Find<T>(IReadOnlyList<T> items, object what, Func<T, string> text, string kind, Func<T, string> id = null)
    {
        if (id is not null && what is string wanted)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(id(items[i]), wanted, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return PlatformAutomation.IndexIn(items, what, text, kind);
    }

    /// <summary>An action's result: the values by name.</summary>
    internal static Dictionary<string, object> Result(params (string Name, object Value)[] values)
    {
        var result = new Dictionary<string, object>();
        foreach ((string name, object value) in values)
        {
            result[name] = value;
        }

        return result;
    }

    /// <summary>A click's result with more values.</summary>
    internal static Dictionary<string, object> With(Dictionary<string, object> clicked, params (string Name, object Value)[] values)
    {
        foreach ((string name, object value) in values)
        {
            clicked[name] = value;
        }

        return clicked;
    }

    /// <summary>A page of the rows <paramref name="row"/> gives (and <paramref name="value"/> the values of).</summary>
    internal static AutomationDataPage Page<T>(IReadOnlyList<T> items, int offset, int limit, AutomationDataOptions options, string[] columns,
        Func<T, object[]> row, Func<T, object[]> value, Dictionary<string, object> details)
        => PlatformAutomation.RowsPage(items, offset, limit, options ?? new AutomationDataOptions(), columns, row, value, details);
}
