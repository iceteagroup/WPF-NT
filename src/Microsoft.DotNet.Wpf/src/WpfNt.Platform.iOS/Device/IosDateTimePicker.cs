// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using CoreGraphics;
using Foundation;
using WpfNt.Devices;
using UIKit;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The system date and time pickers (<c>UIDatePicker</c>: the inline calendar for dates, wheels for times) in a sheet
/// with Cancel and Done, for <c>DatePicker</c> and <c>TimePicker</c>. Called on any thread: the sheet is shown on the
/// main thread.
/// </summary>
internal sealed class IosDateTimePicker : IPlatformDateTimePicker
{
    private readonly IosPlatform _platform;

    internal IosDateTimePicker(IosPlatform platform) => _platform = platform;

    private static NSDate ToNSDate(DateTime value)
    {
        DateTime utc = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Local).ToUniversalTime();
        return NSDate.FromTimeIntervalSinceReferenceDate((utc - new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
    }

    private static DateTime FromNSDate(NSDate date)
        => new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(date.SecondsSinceReferenceDate).ToLocalTime();

    public Task<DateTime?> PickDateAsync(DateTime value, DateTime minimum, DateTime maximum)
    {
        var completion = new TaskCompletionSource<DateTime?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            var picker = new UIDatePicker
            {
                Mode = UIDatePickerMode.Date,
                PreferredDatePickerStyle = UIDatePickerStyle.Inline,
                MinimumDate = ToNSDate(minimum.Date),
                MaximumDate = ToNSDate(maximum.Date),
                Date = ToNSDate(value < minimum ? minimum : value > maximum ? maximum : value),
            };
            Show(picker, "Date", () => completion.TrySetResult(FromNSDate(picker.Date).Date), () => completion.TrySetResult(null),
                () => completion.TrySetException(new NotSupportedException("No view controller can present the date picker.")));
        });
        return completion.Task;
    }

    public Task<TimeSpan?> PickTimeAsync(TimeSpan value, bool is24Hour)
    {
        var completion = new TaskCompletionSource<TimeSpan?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            var picker = new UIDatePicker
            {
                Mode = UIDatePickerMode.Time,
                PreferredDatePickerStyle = UIDatePickerStyle.Wheels,
                Date = ToNSDate(DateTime.Today + value),
                // en_GB shows 24 hours, en_US 12 hours with AM/PM (the picker's format decides).
                Locale = is24Hour ? new NSLocale("en_GB") : new NSLocale("en_US"),
            };
            Show(picker, "Time", () =>
            {
                DateTime time = FromNSDate(picker.Date);
                completion.TrySetResult(new TimeSpan(time.Hour, time.Minute, 0));
            }, () => completion.TrySetResult(null),
                () => completion.TrySetException(new NotSupportedException("No view controller can present the time picker.")));
        });
        return completion.Task;
    }

    /// <summary>Presents <paramref name="picker"/> in a half-height sheet with Cancel and Done; swiping it away cancels.</summary>
    private void Show(UIDatePicker picker, string title, Action done, Action cancel, Action unavailable)
    {
        if (_platform.PresentingController is not { } presenter)
        {
            unavailable();
            return;
        }

        var sheet = new Sheet(cancel);
        UIView root = sheet.View!;
        root.BackgroundColor = UIColor.SystemBackground;

        var bar = new UINavigationBar { TranslatesAutoresizingMaskIntoConstraints = false };
        var item = new UINavigationItem(title)
        {
            LeftBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Cancel, (s, e) => sheet.DismissViewController(true, null)),
            RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Done, (s, e) =>
            {
                sheet.Answered = true;
                sheet.DismissViewController(true, null);
                done();
            }),
        };
        bar.SetItems([item], false);
        picker.TranslatesAutoresizingMaskIntoConstraints = false;
        root.AddSubview(bar);
        root.AddSubview(picker);
        NSLayoutConstraint.ActivateConstraints(
        [
            bar.TopAnchor.ConstraintEqualTo(root.SafeAreaLayoutGuide.TopAnchor),
            bar.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor),
            bar.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor),
            picker.TopAnchor.ConstraintEqualTo(bar.BottomAnchor, 8),
            picker.CenterXAnchor.ConstraintEqualTo(root.CenterXAnchor),
            picker.LeadingAnchor.ConstraintGreaterThanOrEqualTo(root.LeadingAnchor, 8),
            picker.TrailingAnchor.ConstraintLessThanOrEqualTo(root.TrailingAnchor, -8),
        ]);

        sheet.ModalPresentationStyle = UIModalPresentationStyle.PageSheet;
        if (sheet.SheetPresentationController is { } presentation)
        {
            presentation.Detents = picker.Mode == UIDatePickerMode.Time
                ? [UISheetPresentationControllerDetent.CreateMediumDetent()]
                : [UISheetPresentationControllerDetent.CreateMediumDetent(), UISheetPresentationControllerDetent.CreateLargeDetent()];
            presentation.PrefersGrabberVisible = true;
        }

        sheet.PreferredContentSize = new CGSize(360, picker.Mode == UIDatePickerMode.Time ? 300 : 460);
        presenter.PresentViewController(sheet, true, null);
    }

    /// <summary>The sheet: gone without Done (Cancel, a swipe down) is a cancel.</summary>
    private sealed class Sheet(Action cancel) : UIViewController
    {
        internal bool Answered { get; set; }

        public override void ViewDidDisappear(bool animated)
        {
            base.ViewDidDisappear(animated);
            if (!Answered)
            {
                Answered = true;
                cancel();
            }
        }
    }
}
