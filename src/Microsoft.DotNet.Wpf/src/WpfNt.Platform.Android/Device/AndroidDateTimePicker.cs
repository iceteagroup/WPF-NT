// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform.Android;

/// <summary>
/// The system date and time pickers (<c>DatePickerDialog</c>, <c>TimePickerDialog</c>, with the theme of the activity)
/// for <c>DatePicker</c> and <c>TimePicker</c>.
/// </summary>
internal sealed class AndroidDateTimePicker : IPlatformDateTimePicker
{
    // DatePicker supports 1900-2100 by default.
    private static readonly DateTime s_minimum = new(1900, 1, 1);
    private static readonly DateTime s_maximum = new(2100, 12, 31);

    private readonly AndroidDevice _device;

    internal AndroidDateTimePicker(AndroidDevice device) => _device = device;

    private static long ToMillis(DateTime date)
        => new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date)).ToUnixTimeMilliseconds();

    public Task<DateTime?> PickDateAsync(DateTime value, DateTime minimum, DateTime maximum)
    {
        var completion = new TaskCompletionSource<DateTime?>(TaskCreationOptions.RunContinuationsAsynchronously);
        DateTime min = minimum < s_minimum ? s_minimum : minimum.Date;
        DateTime max = maximum > s_maximum ? s_maximum : maximum.Date;
        DateTime date = value < min ? min : value > max ? max : value;
        _device.RunOnMainThread(() =>
        {
            try
            {
                var dialog = new global::Android.App.DatePickerDialog(_device.Activity, (s, e) => completion.TrySetResult(new DateTime(e.Year, e.Month + 1, e.DayOfMonth)), date.Year, date.Month - 1, date.Day);
                dialog.DatePicker.MinDate = ToMillis(min);
                dialog.DatePicker.MaxDate = ToMillis(max.AddDays(1).AddMilliseconds(-1));
                dialog.DismissEvent += (s, e) => completion.TrySetResult(null);
                dialog.Show();
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
            {
                AndroidDevice.Log($"Cannot show the date picker: {ex.Message}");
                completion.TrySetException(new NotSupportedException(ex.Message, ex));
            }
        });
        return completion.Task;
    }

    public Task<TimeSpan?> PickTimeAsync(TimeSpan value, bool is24Hour)
    {
        var completion = new TaskCompletionSource<TimeSpan?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _device.RunOnMainThread(() =>
        {
            try
            {
                var dialog = new global::Android.App.TimePickerDialog(_device.Activity, (s, e) => completion.TrySetResult(new TimeSpan(e.HourOfDay, e.Minute, 0)), value.Hours, value.Minutes, is24Hour);
                dialog.DismissEvent += (s, e) => completion.TrySetResult(null);
                dialog.Show();
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
            {
                AndroidDevice.Log($"Cannot show the time picker: {ex.Message}");
                completion.TrySetException(new NotSupportedException(ex.Message, ex));
            }
        });
        return completion.Task;
    }
}
