// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AIntent = Android.Content.Intent;

namespace WpfNt.Platform.Android;

/// <summary>
///  Push notifications on Android (<see cref="Device.PushNotifications"/>). WPF NT has no built-in push service on
///  Android: Firebase Cloud Messaging needs the Google services libraries (<c>Xamarin.Firebase.Messaging</c>) and the
///  app's <c>google-services.json</c>, which the package does not bundle. The application provides an
///  <see cref="IPushNotificationProvider"/> over FCM (set <see cref="DevicePushNotifications.Provider"/>) and calls these
///  methods from its <c>FirebaseMessagingService</c> (see docs/MOBILE-NATIVE.md, Push notifications). Taps on FCM
///  notifications shown by the system while the app was in the background open the launcher activity with the message
///  data as extras: <see cref="WpfNtActivity"/> recognizes them and raises
///  <see cref="DevicePushNotifications.NotificationTapped"/> without any provider code.
/// </summary>
public static class AndroidPushNotifications
{
    /// <summary>The extra FCM puts in the intent of a notification it shows (the message identifier).</summary>
    public const string MessageIdExtra = "google.message_id";

    /// <summary>
    ///  Reports a new FCM registration token (<c>FirebaseMessagingService.OnNewToken</c>). Callable from any thread,
    ///  also before the activity runs.
    /// </summary>
    public static void OnNewToken(string token) => PlatformDeviceEvents.RaisePushTokenChanged(token);

    /// <summary>
    ///  Reports a message (<c>FirebaseMessagingService.OnMessageReceived</c>: a data message, or a notification message
    ///  while the app is in the foreground): <c>message.GetNotification()?.Title</c>, <c>Body</c>, <c>message.Data</c>,
    ///  <c>message.MessageId</c>.
    /// </summary>
    public static void OnMessageReceived(string? title, string? body, IDictionary<string, string>? data, string? messageId = null)
        => PlatformDeviceEvents.RaisePushMessageReceived(new PushNotificationMessage(title, body, data is null ? null : new Dictionary<string, string>(data), messageId));

    /// <summary>Reports a registration failure (for example Google Play services missing).</summary>
    public static void OnRegistrationFailed(string error) => PlatformDeviceEvents.RaisePushRegistrationFailed(error);

    /// <summary>
    ///  The message of an FCM notification tap: the intent extras of the launcher activity (the data of the message;
    ///  FCM's own <c>google.*</c>, <c>gcm.*</c>, <c>from</c> and <c>collapse_key</c> keys left out). <see langword="null"/>
    ///  when the intent is not one.
    /// </summary>
    internal static PushNotificationMessage? FromIntent(AIntent intent)
    {
        global::Android.OS.Bundle? extras = intent.Extras;
        string? messageId = extras?.GetString(MessageIdExtra);
        if (extras is null || messageId is null)
        {
            return null;
        }

        Dictionary<string, string> data = [];
        foreach (string key in extras.KeySet() ?? [])
        {
            if (key.StartsWith("google.", StringComparison.Ordinal) || key.StartsWith("gcm.", StringComparison.Ordinal) || key is "from" or "collapse_key")
            {
                continue;
            }

#pragma warning disable CS0618 // Bundle.Get(string) is obsolete on API 33+, its typed replacement needs the type.
            if (extras.Get(key) is { } value)
#pragma warning restore CS0618
            {
                data[key] = value.ToString() ?? string.Empty;
            }
        }

        return new PushNotificationMessage(null, null, data, messageId);
    }
}
