// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AActivityFlags = Android.Content.ActivityFlags;
using AClipData = Android.Content.ClipData;
using AIntent = Android.Content.Intent;
using AUri = Android.Net.Uri;

namespace WpfNt.Platform.Android;

/// <summary>
///  The e-mail composer of the mail app: <c>ACTION_SENDTO</c> with a <c>mailto:</c> link (and the extras, which some
///  apps prefer), or with attachments <c>ACTION_SEND</c>/<c>ACTION_SEND_MULTIPLE</c> restricted to mail apps by a
///  <c>mailto:</c> selector, the files shared through <see cref="WpfNtFileProvider"/>. Android does not report
///  whether the mail was sent: the task completes with <see langword="true"/> once the mail app opened.
/// </summary>
internal sealed class AndroidEmail : IPlatformEmail
{
    private readonly AndroidDevice _device;

    internal AndroidEmail(AndroidDevice device) => _device = device;

    /// <summary>A mail app (Android 11+: the app's manifest declares <c>mailto</c> in <c>&lt;queries&gt;</c>).</summary>
    public bool IsComposeSupported => _device.CanStart(new AIntent(AIntent.ActionSendto, AUri.Parse("mailto:")));

    public Task<bool> ComposeAsync(EmailMessage message)
    {
        AIntent intent;
        if (message.Attachments.Count == 0)
        {
            intent = new AIntent(AIntent.ActionSendto, AUri.Parse(message.ToMailtoLink()));
        }
        else
        {
            global::Android.Content.Context context = _device.Context;
            List<AUri> uris = [.. message.Attachments.Select(a => WpfNtFileProvider.GetUriForFile(context, a.FullPath))];
            if (uris.Count == 1)
            {
                intent = new AIntent(AIntent.ActionSend);
                intent.PutExtra(AIntent.ExtraStream, uris[0]);
            }
            else
            {
                intent = new AIntent(AIntent.ActionSendMultiple);
                intent.PutParcelableArrayListExtra(AIntent.ExtraStream, [.. uris.Cast<global::Android.OS.IParcelable>()]);
            }

            intent.SetType(message.Attachments.Select(a => a.ContentType).Distinct().Count() == 1 ? message.Attachments[0].ContentType : "*/*");
            AClipData clip = AClipData.NewRawUri(message.Subject ?? string.Empty, uris[0])!;
            for (int i = 1; i < uris.Count; i++)
            {
                clip.AddItem(new AClipData.Item(uris[i]));
            }

            intent.ClipData = clip;
            intent.AddFlags(AActivityFlags.GrantReadUriPermission);

            // Only mail apps.
            intent.Selector = new AIntent(AIntent.ActionSendto, AUri.Parse("mailto:"));
        }

        if (message.To.Count > 0)
        {
            intent.PutExtra(AIntent.ExtraEmail, [.. message.To]);
        }

        if (message.Cc.Count > 0)
        {
            intent.PutExtra(AIntent.ExtraCc, [.. message.Cc]);
        }

        if (message.Bcc.Count > 0)
        {
            intent.PutExtra(AIntent.ExtraBcc, [.. message.Bcc]);
        }

        if (!string.IsNullOrEmpty(message.Subject))
        {
            intent.PutExtra(AIntent.ExtraSubject, message.Subject);
        }

        if (!string.IsNullOrEmpty(message.Body))
        {
            if (message.BodyFormat == EmailBodyFormat.Html)
            {
                intent.PutExtra(AIntent.ExtraHtmlText, message.Body);
                intent.PutExtra(AIntent.ExtraText, global::Android.Text.Html.FromHtml(message.Body, global::Android.Text.FromHtmlOptions.ModeLegacy)?.ToString() ?? message.Body);
            }
            else
            {
                intent.PutExtra(AIntent.ExtraText, message.Body);
            }
        }

        return _device.StartActivityAsync(intent);
    }
}

/// <summary>
///  The text message composer of the messaging app: <c>ACTION_SENDTO</c> with <c>smsto:</c> and <c>sms_body</c>. No
///  SMS permission is needed (the user sends the message).
/// </summary>
internal sealed class AndroidSms : IPlatformSms
{
    private readonly AndroidDevice _device;

    internal AndroidSms(AndroidDevice device) => _device = device;

    public bool IsComposeSupported => _device.CanStart(new AIntent(AIntent.ActionSendto, AUri.Parse("smsto:")));

    public Task<bool> ComposeAsync(SmsMessage message)
    {
        string recipients = string.Join(";", message.Recipients.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => AUri.Encode(r.Trim())));
        AIntent intent = new(AIntent.ActionSendto, AUri.Parse("smsto:" + recipients));
        if (!string.IsNullOrEmpty(message.Body))
        {
            intent.PutExtra("sms_body", message.Body);
        }

        return _device.StartActivityAsync(intent);
    }
}

/// <summary>The dialer: <c>ACTION_DIAL</c> with a <c>tel:</c> link (no permission; the user starts the call).</summary>
internal sealed class AndroidPhoneDialer : IPlatformPhoneDialer
{
    private readonly AndroidDevice _device;

    internal AndroidPhoneDialer(AndroidDevice device) => _device = device;

    public bool IsSupported => _device.CanStart(new AIntent(AIntent.ActionDial, AUri.Parse("tel:123")));

    public Task<bool> OpenAsync(string number)
        => _device.StartActivityAsync(new AIntent(AIntent.ActionDial, AUri.Parse("tel:" + AUri.Encode(number))));
}

/// <summary>
///  The map app: directions with Google Maps (<c>google.navigation:</c>) when it is installed, else a <c>geo:</c> link
///  (any map app), else the Google Maps web page in the browser.
/// </summary>
internal sealed class AndroidMap : IPlatformMap
{
    private readonly AndroidDevice _device;

    internal AndroidMap(AndroidDevice device) => _device = device;

    public Task<bool> OpenAsync(PlatformMapRequest request)
    {
        List<AIntent> candidates = [];
        if (MapLinks.GoogleNavigation(request) is { } navigation)
        {
            candidates.Add(new AIntent(AIntent.ActionView, AUri.Parse(navigation.OriginalString)));
        }

        candidates.Add(new AIntent(AIntent.ActionView, AUri.Parse(MapLinks.Geo(request).OriginalString)));
        foreach (AIntent intent in candidates)
        {
            if (_device.CanStart(intent))
            {
                return _device.StartActivityAsync(intent);
            }
        }

        // No map app: the web page (the browser may also hand it to a map app).
        AndroidDevice.Log("No map app for geo: links; opening the map web page");
        return _device.StartActivityAsync(new AIntent(AIntent.ActionView, AUri.Parse(MapLinks.Web(request).AbsoluteUri)));
    }
}

/// <summary>
///  The vibration motor (<c>Vibrator</c>, <c>VibrationEffect</c> on Android 8+). The app manifest must declare
///  <c>android.permission.VIBRATE</c> (a normal permission, granted at install); without it <see cref="IsSupported"/>
///  is <see langword="false"/>.
/// </summary>
internal sealed class AndroidVibration : IPlatformVibration
{
    private const string VibratePermission = "android.permission.VIBRATE";
    private readonly AndroidDevice _device;

    internal AndroidVibration(AndroidDevice device) => _device = device;

#pragma warning disable CA1422 // Vibrator service: the VibratorManager of Android 12 is not needed for the default vibrator.
    private global::Android.OS.Vibrator? Vibrator
        => _device.Context.GetSystemService(global::Android.Content.Context.VibratorService) as global::Android.OS.Vibrator;
#pragma warning restore CA1422

    public bool IsSupported
    {
        get
        {
            if (!_device.IsDeclared(VibratePermission))
            {
                AndroidDevice.Log("Device.Vibration: declare android.permission.VIBRATE in AndroidManifest.xml");
                return false;
            }

            return Vibrator?.HasVibrator == true;
        }
    }

    public void Vibrate(TimeSpan duration)
    {
        if (Vibrator is not { } vibrator)
        {
            return;
        }

        long milliseconds = (long)duration.TotalMilliseconds;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            vibrator.Vibrate(global::Android.OS.VibrationEffect.CreateOneShot(milliseconds, global::Android.OS.VibrationEffect.DefaultAmplitude));
        }
        else
        {
#pragma warning disable CA1422
            vibrator.Vibrate(milliseconds);
#pragma warning restore CA1422
        }
    }

    public void Cancel() => Vibrator?.Cancel();
}

/// <summary>
///  Haptic feedback with <c>View.performHapticFeedback</c> (no permission; follows the user's "touch feedback"
///  setting). Success and Error use <c>CONFIRM</c>/<c>REJECT</c> on Android 11+.
/// </summary>
internal sealed class AndroidHapticFeedback : IPlatformHapticFeedback
{
    // HapticFeedbackConstants.
    private const int LongPress = 0;
    private const int VirtualKey = 1;
    private const int KeyboardTap = 3;
    private const int ClockTick = 4;
    private const int ContextClick = 6;
    private const int Confirm = 16;
    private const int Reject = 17;

    private readonly AndroidDevice _device;

    internal AndroidHapticFeedback(AndroidDevice device) => _device = device;

#pragma warning disable CA1422
    public bool IsSupported
        => (_device.Context.GetSystemService(global::Android.Content.Context.VibratorService) as global::Android.OS.Vibrator)?.HasVibrator == true;
#pragma warning restore CA1422

    public void Perform(HapticFeedbackType type)
    {
        bool api30 = OperatingSystem.IsAndroidVersionAtLeast(30);
        int constant = type switch
        {
            HapticFeedbackType.Click => VirtualKey,
            HapticFeedbackType.LongPress or HapticFeedbackType.Heavy => LongPress,
            HapticFeedbackType.Light => KeyboardTap,
            HapticFeedbackType.Medium => ContextClick,
            HapticFeedbackType.Selection => ClockTick,
            HapticFeedbackType.Success => api30 ? Confirm : VirtualKey,
            HapticFeedbackType.Error => api30 ? Reject : LongPress,
            _ => LongPress,
        };
        _device.RunOnMainThread(() =>
        {
            try
            {
                _device.Platform.View.PerformHapticFeedback((global::Android.Views.FeedbackConstants)constant);
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Haptic feedback: {ex.Message}");
            }
        });
    }
}
