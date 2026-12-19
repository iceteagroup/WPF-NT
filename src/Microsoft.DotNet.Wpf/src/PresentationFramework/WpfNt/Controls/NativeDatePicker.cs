// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfNt.Platform;

namespace WpfNt.Windows.Controls
{
    /// <summary>
    /// The drop-down of <see cref="DatePicker"/> on a phone or tablet: the system's date picker (Android's dialog, iOS's
    /// <c>UIDatePicker</c>, a phone or tablet browser's own; <see cref="IPlatformDevice.DateTimePicker"/>) instead of WPF's
    /// calendar, unless <see cref="NativeUI.DateTimePicker"/> is <see cref="NativeUIMode.Nt"/>. Desktops and desktop
    /// browsers keep the calendar, and so does a browser that refuses to open its picker.
    /// </summary>
    internal static class NativeDatePicker
    {
        // Set while the calendar opens instead (the system picker failed).
        [ThreadStatic]
        private static bool s_calendar;

        private static IPlatformDateTimePicker? SystemPicker
            => NativeUI.DateTimePicker == NativeUIMode.Native ? PlatformServices.Device?.DateTimePicker : null;

        /// <summary>
        /// The drop-down of <paramref name="picker"/> opens: shows the system's picker and returns true (the calendar stays
        /// closed; <see cref="DatePicker.IsDropDownOpen"/> goes back to false when the picker closes), or returns false.
        /// </summary>
        internal static bool TryOpen(DatePicker picker)
        {
            if (s_calendar || SystemPicker is not { } system)
            {
                return false;
            }

            DateTime minimum = picker.DisplayDateStart ?? DateTime.MinValue;
            DateTime maximum = picker.DisplayDateEnd ?? DateTime.MaxValue;
            DateTime value = picker.SelectedDate ?? picker.DisplayDate;
            Task<DateTime?> task;
            try
            {
                task = system.PickDateAsync(value.Date, minimum.Date, maximum.Date);
            }
            catch (NotSupportedException)
            {
                return false;
            }

            Dispatcher dispatcher = picker.Dispatcher;
            task.ContinueWith(t => dispatcher.BeginInvoke(DispatcherPriority.Input, () => Closed(picker, t)), TaskScheduler.Default);
            return true;
        }

        private static void Closed(DatePicker picker, Task<DateTime?> task)
        {
            picker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, false);
            if (task.IsFaulted && task.Exception?.GetBaseException() is NotSupportedException)
            {
                // The browser did not open its picker: WPF's calendar instead.
                s_calendar = true;
                try
                {
                    picker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, true);
                }
                finally
                {
                    s_calendar = false;
                }

                return;
            }

            if (task.IsCompletedSuccessfully && task.Result is { } date && !picker.BlackoutDates.Contains(date.Date))
            {
                picker.SetCurrentValue(DatePicker.SelectedDateProperty, date.Date);
            }

            _ = task.Exception; // observed
            picker.Focus();
        }
    }
}
