// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a heatmap calendar and do with it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. The rows are the days of the range (their daily sums and intensity
// levels); click_day is a real click on the day's cell (scrolled into view first) and select_range a real drag from
// one day to another, so CellClick and RangeSelected run as for the user.
public partial class HeatmapCalendar : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_heatmapDay = PlatformAutomation.Parameter("day", typeof(object), "The day: its date (yyyy-MM-dd), or its index in the range.");

    private static readonly AutomationActionTable s_heatmapActions = new(
        AutomationActionTable.Action<HeatmapCalendar>("click_day", "A real click on a day's cell (scrolled into view): raises CellClick.", [s_heatmapDay], (h, a) =>
        {
            int index = h.AutomationDay(PlatformAutomation.Required(a, "day"));
            Rect cell = h.AutomationReveal(index);
            return DrawnControlAutomation.With(PlatformAutomation.ClickAt(h, cell, what: DrawnControlAutomation.DateText(h.startDate.AddDays(index))),
                ("date", DrawnControlAutomation.DateText(h.startDate.AddDays(index))), ("value", h.values[index]));
        }),
        AutomationActionTable.Action<HeatmapCalendar>("select_range", "Selects a range of days with a real drag from the first to the last: raises RangeSelected.",
            [PlatformAutomation.Parameter("from", typeof(object), "The first day (a date or an index)."), PlatformAutomation.Parameter("to", typeof(object), "The last day (a date or an index).")],
            (h, a) => h.AutomationSelectRange(h.AutomationDay(PlatformAutomation.Required(a, "from")), h.AutomationDay(PlatformAutomation.Required(a, "to")))),
        AutomationActionTable.Action<HeatmapCalendar>("scroll_to", "Scrolls a day into view.", [s_heatmapDay], (h, a) =>
        {
            int index = h.AutomationDay(PlatformAutomation.Required(a, "day"));
            h.AutomationReveal(index);
            return DrawnControlAutomation.Result(("date", DrawnControlAutomation.DateText(h.startDate.AddDays(index))));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_heatmapActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_heatmapActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        double[] days = values ?? [];
        double maximum = days.Length > 0 ? days.Max() : 0;
        int[] indexes = [.. Enumerable.Range(0, days.Length)];
        (int first, int last) = AutomationVisibleDays();
        var details = new Dictionary<string, object>
        {
            ["kind"] = "heatmap",
            ["start"] = DrawnControlAutomation.DateText(startDate),
            ["end"] = DrawnControlAutomation.DateText(endDate),
            ["levels"] = Levels,
            ["maximum"] = maximum,
            ["total"] = days.Sum(),
            ["tone"] = Tone.ToString(),
            ["active"] = days.Length > 0 ? DrawnControlAutomation.DateText(startDate.AddDays(Math.Clamp(_active, 0, days.Length - 1))) : null,
            ["visible_from"] = first >= 0 ? DrawnControlAutomation.DateText(startDate.AddDays(first)) : null,
            ["visible_to"] = last >= 0 ? DrawnControlAutomation.DateText(startDate.AddDays(last)) : null,
            ["tooltip_format"] = ToolTipFormat,
        };

        return DrawnControlAutomation.Page(indexes, offset, limit, options, ["Date", "Value", "Level", "Text"],
            i => [DrawnControlAutomation.DateText(startDate.AddDays(i)), days[i], Level(days[i], maximum), CellToolTip(i)],
            i => [startDate.AddDays(i), days[i], Level(days[i], maximum), CellToolTip(i)], details);
    }

    /// <summary>The first and last days whose cells are entirely in view (-1 when none).</summary>
    private (int First, int Last) AutomationVisibleDays()
    {
        int first = -1, last = -1;
        double width = ActualWidth;
        for (int i = 0; values is not null && i < values.Length; i++)
        {
            Rect cell = CellBounds(i);
            if (cell.Left >= 0 && cell.Right <= width)
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        return (first, last);
    }

    private int AutomationDay(object what)
    {
        int count = values?.Length ?? 0;
        if (what is int or long or short || (what is string digits && int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
        {
            int index = Convert.ToInt32(what, CultureInfo.InvariantCulture);
            return index >= 0 && index < count ? index : throw new AutomationException($"the day {index} is out of range (0..{count - 1})");
        }

        DateTime date = DrawnControlAutomation.ToDate(what, "day").Date;
        int day = (date - startDate.Date).Days;
        return day >= 0 && day < count
            ? day
            : throw new AutomationException($"{DrawnControlAutomation.DateText(date)} is not in the calendar ({DrawnControlAutomation.DateText(startDate)} to {DrawnControlAutomation.DateText(endDate)})");
    }

    /// <summary>Scrolls a day's cell into view (the calendar's own horizontal scrolling) and returns its local bounds.</summary>
    private Rect AutomationReveal(int index)
    {
        UpdateLayout();
        Rect cell = CellBounds(index);
        if (cell.Left < 0 || cell.Right > ActualWidth)
        {
            ScrollTo(_scrollX + cell.Left - ((ActualWidth - cell.Width) / 2));
            UpdateLayout();
            cell = CellBounds(index);
        }

        return cell;
    }

    private object AutomationSelectRange(int from, int to)
    {
        if (!IsEnabled)
        {
            throw new AutomationException("the calendar is disabled");
        }

        Rect start = AutomationReveal(from);
        Rect end = CellBounds(to);
        if (end.Left < 0 || end.Right > ActualWidth)
        {
            // The range does not fit on screen: from its end, back to its start if that fits.
            end = AutomationReveal(to);
            start = CellBounds(from);
            if (start.Left < 0 || start.Right > ActualWidth)
            {
                throw new AutomationException("the range is wider than the calendar on screen: select a shorter range, or make the calendar wider");
            }
        }

        PlatformAutomationInput.WindowPoint down = PlatformAutomationInput.At(this, start.X + (start.Width / 2), start.Y + (start.Height / 2));
        PlatformAutomationInput.WindowPoint up = PlatformAutomationInput.At(this, end.X + (end.Width / 2), end.Y + (end.Height / 2));
        PlatformAutomationInput.Drag(down, up.Screen, global::WpfNt.Platform.Windowing.PointerButton.Left, Math.Max(2, Math.Abs(to - from) + 1));
        return DrawnControlAutomation.Result(("from", DrawnControlAutomation.DateText(startDate.AddDays(Math.Min(from, to)))), ("to", DrawnControlAutomation.DateText(startDate.AddDays(Math.Max(from, to)))));
    }
}
