// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using MS.Internal.WpfNt.Automation;

// WPF NT: what automation can do with the controls that are not items controls, and read from them (docs/MCP.md,
// "Actions", "Reading data"): explicit implementations (no new public members) that derived controls inherit.

namespace System.Windows.Controls.Primitives
{
    // CheckBox, RadioButton, ToggleButton: check, uncheck and toggle by real clicks.
    public partial class ToggleButton : IAutomationActions
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.ToggleButtons.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.ToggleButtons.Invoke(this, action, arguments);
    }

    // Slider, ScrollBar, ProgressBar: the value and its range; a slider and a scroll bar also take set_value, increase, decrease.
    public abstract partial class RangeBase : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.Ranges(this).Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.Ranges(this).Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ControlsAutomation.RangeData(this);
    }
}

namespace System.Windows.Controls
{
    public partial class Expander : IAutomationActions
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.Expanders.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.Expanders.Invoke(this, action, arguments);
    }

    public partial class DatePicker : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.DatePickers.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.DatePickers.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ControlsAutomation.DatePickerData(this);
    }

    public partial class Calendar : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.Calendars.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.Calendars.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ControlsAutomation.CalendarData(this, offset, limit);
    }

    public partial class RichTextBox : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.RichTextBoxes.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.RichTextBoxes.Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ControlsAutomation.RichTextData(this, offset, limit);
    }

    // The item containers: a ListBoxItem (and ListViewItem, ComboBoxItem) and a TabItem select themselves.
    public partial class ListBoxItem : IAutomationActions
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.ListItems.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.ListItems.Invoke(this, action, arguments);
    }

    public partial class TabItem : IAutomationActions
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ControlsAutomation.TabItems.Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ControlsAutomation.TabItems.Invoke(this, action, arguments);
    }
}

namespace MS.Internal.WpfNt.Automation
{
    using System;
    using System.Windows;
    using System.Windows.Controls;
    using static PlatformAutomation;

    /// <summary>The actions and data of the controls that are not items controls (Controls.Automation.cs).</summary>
    internal static class ControlsAutomation
    {
        private static readonly AutomationActionParameter s_checked = Parameter("checked", typeof(bool), "Checked (true, default) or not (false).", required: false);
        private static readonly AutomationActionParameter s_value = Parameter("value", typeof(double), "The value (kept within Minimum and Maximum).");
        private static readonly AutomationActionParameter s_times = Parameter("times", typeof(int), "How many steps (default 1).", required: false);
        private static readonly AutomationActionParameter s_large = Parameter("large", typeof(bool), "The large step (LargeChange, a page) instead of the small one.", required: false);
        private static readonly AutomationActionParameter s_date = Parameter("date", typeof(string), "The date: ISO (2026-05-31) or as the current culture writes it.");
        private static readonly AutomationActionParameter s_text = Parameter("text", typeof(string), "The text, typed as keys.");

        // ---------------------------------------------------------------------------------------------------------
        // Check boxes and toggle buttons
        // ---------------------------------------------------------------------------------------------------------

        internal static readonly AutomationActionTable ToggleButtons = new(
            AutomationActionTable.Action<ToggleButton>("check", "Checks it (or, with checked false, clears it) by real clicks; nothing when it already is.", [s_checked],
                (b, a) => Check(b, Bool(a, "checked", true))),
            AutomationActionTable.Action<ToggleButton>("uncheck", "Clears it by real clicks; nothing when it already is.", [], (b, _) => Check(b, false)),
            AutomationActionTable.Action<ToggleButton>("toggle", "A real click: the next state.", [], (b, _) =>
            {
                Click(b, twice: false);
                return new Dictionary<string, object?> { ["checked"] = b.IsChecked };
            }));

        /// <summary>Clicks a toggle button until it has the state asked for (a three-state box takes up to two clicks).</summary>
        internal static Dictionary<string, object?> Check(ToggleButton button, bool wanted)
        {
            if (button is RadioButton && !wanted && button.IsChecked == true)
            {
                throw new AutomationException("a radio button is cleared by checking another one of its group");
            }

            for (int clicks = 0; button.IsChecked != wanted; clicks++)
            {
                if (clicks == 3 || !button.IsEnabled)
                {
                    throw new AutomationException($"{button.GetType().Name} does not become {(wanted ? "checked" : "unchecked")} ({(button.IsEnabled ? "its clicks do not change it" : "it is disabled")})");
                }

                Click(button, twice: false);
            }

            return new Dictionary<string, object?> { ["checked"] = button.IsChecked };
        }

        /// <summary>The check box of an item (a list or tree item whose template or content has one), by real clicks.</summary>
        internal static Dictionary<string, object?> CheckItem(DependencyObject container, bool wanted)
        {
            DependencyObject scope = container is TreeViewItem tree && tree.Template?.FindName("PART_Header", tree) is DependencyObject header ? header : container;
            CheckBox box = Descendants(scope).OfType<CheckBox>().FirstOrDefault()
                ?? throw new AutomationException($"the item has no check box ({container.GetType().Name})");
            return Check(box, wanted);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Expanders
        // ---------------------------------------------------------------------------------------------------------

        internal static readonly AutomationActionTable Expanders = new(
            AutomationActionTable.Action<Expander>("expand", "Expands it with a real click on its header.", [], (e, _) => Expand(e, true)),
            AutomationActionTable.Action<Expander>("collapse", "Collapses it with a real click on its header.", [], (e, _) => Expand(e, false)));

        private static Dictionary<string, object?> Expand(Expander expander, bool wanted)
        {
            if (expander.IsExpanded != wanted)
            {
                if ((expander.Template?.FindName("HeaderSite", expander) as ToggleButton ?? Descendants(expander).OfType<ToggleButton>().FirstOrDefault()) is { IsVisible: true } header)
                {
                    Click(header, twice: false);
                }

                if (expander.IsExpanded != wanted)
                {
                    expander.IsExpanded = wanted;
                }
            }

            return new Dictionary<string, object?> { ["expanded"] = expander.IsExpanded };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Ranges
        // ---------------------------------------------------------------------------------------------------------

        private static readonly AutomationActionTable s_noActions = new();

        private static readonly AutomationActionTable s_ranges = new(
            AutomationActionTable.Action<RangeBase>("set_value", "Sets the value, as dragging the thumb there does.", [s_value], (r, a) => SetValue(r, Double(a, "value"))),
            AutomationActionTable.Action<RangeBase>("increase", "Steps the value up (SmallChange, or LargeChange with large), as the arrow keys and page keys do.", [s_times, s_large],
                (r, a) => Step(r, a, +1)),
            AutomationActionTable.Action<RangeBase>("decrease", "Steps the value down.", [s_times, s_large], (r, a) => Step(r, a, -1)));

        /// <summary>A progress bar shows a value; only the controls a user moves take actions.</summary>
        internal static AutomationActionTable Ranges(RangeBase range) => range is ProgressBar ? s_noActions : s_ranges;

        private static Dictionary<string, object?> SetValue(RangeBase range, double value)
        {
            if (!range.IsEnabled)
            {
                throw new AutomationException($"{range.GetType().Name} is disabled");
            }

            range.Value = range is Slider { IsSnapToTickEnabled: true } slider && slider.TickFrequency > 0
                ? Math.Round(value / slider.TickFrequency) * slider.TickFrequency
                : value;
            return new Dictionary<string, object?> { ["value"] = range.Value };
        }

        private static Dictionary<string, object?> Step(RangeBase range, IReadOnlyDictionary<string, object?> arguments, int direction)
        {
            int times = arguments.ContainsKey("times") ? Int(arguments, "times") : 1;
            double step = Bool(arguments, "large", false) ? range.LargeChange : range.SmallChange;
            return SetValue(range, range.Value + (direction * step * times));
        }

        internal static AutomationDataPage RangeData(RangeBase range)
            => new(["Value", "Minimum", "Maximum", "SmallChange", "LargeChange"], [[range.Value, range.Minimum, range.Maximum, range.SmallChange, range.LargeChange]], 1)
            {
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = range switch { Slider => "slider", ScrollBar => "scroll_bar", ProgressBar => "progress", _ => "range" },
                    ["indeterminate"] = range is ProgressBar { IsIndeterminate: true } ? true : null,
                },
            };

        private static double Double(IReadOnlyDictionary<string, object?> arguments, string name) => Required(arguments, name) switch
        {
            double number => number,
            IConvertible convertible and not string => convertible.ToDouble(CultureInfo.InvariantCulture),
            object other when double.TryParse(Text(other), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
            object other => throw new AutomationException($"{name} must be a number, not '{Text(other)}'"),
        };

        // ---------------------------------------------------------------------------------------------------------
        // Dates
        // ---------------------------------------------------------------------------------------------------------

        internal static DateTime Date(IReadOnlyDictionary<string, object?> arguments, string name)
        {
            object value = Required(arguments, name);
            if (value is DateTime date)
            {
                return date.Date;
            }

            string text = Text(value);
            return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime iso) ? iso.Date
                : DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime local) ? local.Date
                : throw new AutomationException($"{name} is not a date: '{text}' (2026-05-31, or as {CultureInfo.CurrentCulture.Name} writes it)");
        }

        private static string? DateText(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        internal static readonly AutomationActionTable DatePickers = new(
            AutomationActionTable.Action<DatePicker>("select_date", "Selects a date (as picking it in the drop-down does).", [s_date], (p, a) =>
            {
                DateTime date = Date(a, "date");
                if (p.BlackoutDates.Contains(date) || p.DisplayDateStart > date || p.DisplayDateEnd < date)
                {
                    throw new AutomationException($"{DateText(date)} cannot be selected (blacked out, or outside the dates shown)");
                }

                p.SelectedDate = date;
                return new Dictionary<string, object?> { ["selected"] = DateText(p.SelectedDate), ["text"] = p.Text };
            }),
            AutomationActionTable.Action<DatePicker>("type", "Types a date into its text box (real keys) and presses Enter, as the user does; the picker parses it.", [s_text], (p, a) =>
            {
                TextBox box = p.Template?.FindName("PART_TextBox", p) as TextBox ?? throw new AutomationException("the date picker has no text box (PART_TextBox)");
                box.Focus();
                box.SelectAll();
                Type(box, RequiredText(a, "text"));
                PlatformAutomationInput.Press(PlatformAutomationInput.ActiveSource(), PlatformAutomationInput.ParseKeys("Enter"));
                return new Dictionary<string, object?> { ["selected"] = DateText(p.SelectedDate), ["text"] = p.Text };
            }),
            AutomationActionTable.Action<DatePicker>("expand", "Opens the drop-down calendar.", [], (p, _) =>
            {
                p.IsDropDownOpen = true;
                return null;
            }),
            AutomationActionTable.Action<DatePicker>("collapse", "Closes the drop-down calendar.", [], (p, _) =>
            {
                p.IsDropDownOpen = false;
                return null;
            }));

        internal static AutomationDataPage DatePickerData(DatePicker picker)
            => new(["SelectedDate", "Text"], [[DateText(picker.SelectedDate), picker.Text]], 1)
            {
                Values = [[picker.SelectedDate, picker.Text]],
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = "date_picker",
                    ["first"] = DateText(picker.DisplayDateStart),
                    ["last"] = DateText(picker.DisplayDateEnd),
                    ["format"] = picker.SelectedDateFormat.ToString(),
                    ["open"] = picker.IsDropDownOpen,
                },
            };

        internal static readonly AutomationActionTable Calendars = new(
            AutomationActionTable.Action<Calendar>("select_date", "Selects a date (shown if it is not).", [s_date], (c, a) =>
            {
                DateTime date = Date(a, "date");
                Selectable(c, date);
                c.DisplayDate = date;
                c.SelectedDate = date;
                return new Dictionary<string, object?> { ["selected"] = DateText(c.SelectedDate) };
            }),
            AutomationActionTable.Action<Calendar>("select_dates", "Selects a range of dates (a calendar whose SelectionMode allows it).",
                [Parameter("start", typeof(string), "The first date."), Parameter("end", typeof(string), "The last date.")], (c, a) =>
            {
                if (c.SelectionMode is not (CalendarSelectionMode.SingleRange or CalendarSelectionMode.MultipleRange))
                {
                    throw new AutomationException($"the calendar selects {c.SelectionMode}, not a range");
                }

                DateTime start = Date(a, "start"), end = Date(a, "end");
                c.SelectedDates.Clear();
                c.SelectedDates.AddRange(start <= end ? start : end, start <= end ? end : start);
                return new Dictionary<string, object?> { ["selected"] = c.SelectedDates.Count };
            }),
            AutomationActionTable.Action<Calendar>("show_month", "Shows the month of a date.", [s_date], (c, a) =>
            {
                c.DisplayMode = CalendarMode.Month;
                c.DisplayDate = Date(a, "date");
                return new Dictionary<string, object?> { ["shown"] = c.DisplayDate.ToString("yyyy-MM", CultureInfo.InvariantCulture) };
            }),
            AutomationActionTable.Action<Calendar>("click_day", "A real click on a day of the month shown (it is shown first).",
                [s_date, Parameter("double", typeof(bool), "A double click.", required: false)], (c, a) =>
            {
                DateTime date = Date(a, "date");
                c.DisplayMode = CalendarMode.Month;
                c.DisplayDate = date;
                c.UpdateLayout();
                CalendarDayButton day = Descendants(c).OfType<CalendarDayButton>()
                    .FirstOrDefault(b => b.DataContext is DateTime shown && shown.Date == date && b.IsVisible && !b.IsInactive)
                    ?? throw new AutomationException($"{DateText(date)} is not a day shown by the calendar");
                return Click(day, Bool(a, "double", false));
            }));

        private static void Selectable(Calendar calendar, DateTime date)
        {
            if (calendar.SelectionMode == CalendarSelectionMode.None || calendar.BlackoutDates.Contains(date) || calendar.DisplayDateStart > date || calendar.DisplayDateEnd < date)
            {
                throw new AutomationException($"{DateText(date)} cannot be selected (no selection, blacked out, or outside the dates shown)");
            }
        }

        /// <summary>The days of the month shown: Date, Selected, Today, Blackout.</summary>
        internal static AutomationDataPage CalendarData(Calendar calendar, int offset, int limit)
        {
            DateTime first = new(calendar.DisplayDate.Year, calendar.DisplayDate.Month, 1);
            int days = DateTime.DaysInMonth(first.Year, first.Month);
            var rows = new List<IReadOnlyList<object?>>();
            for (int i = Math.Max(0, offset); i < days && rows.Count < limit; i++)
            {
                DateTime day = first.AddDays(i);
                rows.Add([DateText(day), calendar.SelectedDates.Contains(day), day == DateTime.Today, calendar.BlackoutDates.Contains(day)]);
            }

            return new AutomationDataPage(["Date", "Selected", "Today", "Blackout"], rows, days)
            {
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = "calendar",
                    ["month"] = first.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    ["mode"] = calendar.DisplayMode.ToString(),
                    ["selection_mode"] = calendar.SelectionMode.ToString(),
                    ["selected"] = calendar.SelectedDates.Select(d => (object?)DateText(d)).ToList(),
                },
            };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Rich text
        // ---------------------------------------------------------------------------------------------------------

        internal static readonly AutomationActionTable RichTextBoxes = new(
            AutomationActionTable.Action<RichTextBox>("type", "Types text where the caret is (real keys; Enter starts a paragraph).", [s_text], (r, a) =>
            {
                if (r.IsReadOnly)
                {
                    throw new AutomationException("the rich text box is read-only");
                }

                Type(r, RequiredText(a, "text"));
                return null;
            }),
            AutomationActionTable.Action<RichTextBox>("select_all", "Selects all the text (typing then replaces it).", [], (r, _) =>
            {
                r.Focus();
                r.SelectAll();
                return null;
            }),
            AutomationActionTable.Action<RichTextBox>("clear", "Removes all the text, as select all and Delete do.", [], (r, _) =>
            {
                if (r.IsReadOnly)
                {
                    throw new AutomationException("the rich text box is read-only");
                }

                r.Focus();
                r.SelectAll();
                PlatformAutomationInput.Press(PlatformAutomationInput.ActiveSource(), PlatformAutomationInput.ParseKeys("Delete"));
                return null;
            }));

        /// <summary>The blocks of the document as rows: Index, Kind (Paragraph, List, Table, Section), Text.</summary>
        internal static AutomationDataPage RichTextData(RichTextBox box, int offset, int limit)
        {
            List<Block> blocks = [.. box.Document.Blocks];
            var rows = new List<IReadOnlyList<object?>>();
            for (int i = Math.Max(0, offset); i < blocks.Count && rows.Count < limit; i++)
            {
                string text = new TextRange(blocks[i].ContentStart, blocks[i].ContentEnd).Text.TrimEnd('\r', '\n');
                rows.Add([i, blocks[i].GetType().Name, Shorten(text)]);
            }

            var all = new TextRange(box.Document.ContentStart, box.Document.ContentEnd);
            return new AutomationDataPage(["Index", "Kind", "Text"], rows, blocks.Count)
            {
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = "rich_text",
                    ["characters"] = all.Text.Length,
                    ["selection"] = Shorten(box.Selection.Text),
                    ["read_only"] = box.IsReadOnly,
                },
            };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Item containers
        // ---------------------------------------------------------------------------------------------------------

        internal static readonly AutomationActionTable ListItems = new(
            AutomationActionTable.Action<ListBoxItem>("select", "Selects this item (the others are deselected, as a click does).", [], (i, _) =>
            {
                if (ItemsControl.ItemsControlFromItemContainer(i) is Selector owner)
                {
                    owner.SelectedItem = owner.ItemContainerGenerator.ItemFromContainer(i);
                }
                else
                {
                    i.IsSelected = true;
                }

                return new Dictionary<string, object?> { ["selected"] = i.IsSelected };
            }),
            AutomationActionTable.Action<ListBoxItem>("check", "Checks the item's check box by real clicks (or clears it, with checked false).", [s_checked],
                (i, a) => CheckItem(i, Bool(a, "checked", true))));

        internal static readonly AutomationActionTable TabItems = new(
            AutomationActionTable.Action<TabItem>("select", "Selects this tab.", [], (t, _) =>
            {
                t.IsSelected = true;
                return new Dictionary<string, object?> { ["selected"] = t.IsSelected };
            }));
    }
}
