// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="DatePicker.SelectedDateChanged"/> for dates that are typed.</summary>
public sealed class DatePickerEventTests : ModernTest
{
    [Test]
    public void TypedDate_RaisesSelectedDateChangedOnce()
    {
        var picker = new DatePicker { Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US"), SelectedDate = new DateTime(2020, 2, 2) };
        HeadlessWindow window = Host(picker, 300, 100);
        var box = (DatePickerTextBox)picker.Template.FindName("PART_TextBox", picker);
        var events = new List<string>();
        picker.SelectedDateChanged += (_, e) =>
        {
            string One(System.Collections.IList items) => items.Count == 0 ? "-" : ((DateTime)items[0]).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            events.Add($"{One(e.RemovedItems)}>{One(e.AddedItems)}");
        };
        foreach ((string text, string expected) in new[]
        {
            ("02/03/2020", "2020-02-02>2020-02-03"), ("2/4/2020", "2020-02-03>2020-02-04"), ("March 5, 2020", "2020-02-04>2020-03-05"), ("", "2020-03-05>-"), ("2/6/2020", "->2020-02-06"),
        })
        {
            events.Clear();
            box.Focus();
            box.Text = text;
            window.Key(0x0D);
            DoEvents();
            Equal(expected, string.Join(" ", events), text);
        }

        events.Clear();
        picker.SelectedDate = new DateTime(2020, 2, 7);
        picker.SelectedDate = null;
        Equal("2020-02-06>2020-02-07 2020-02-07>-", string.Join(" ", events));
        Equal("", box.Text);
    }
}
