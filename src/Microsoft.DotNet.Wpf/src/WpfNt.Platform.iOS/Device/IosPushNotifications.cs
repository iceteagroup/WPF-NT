// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using UIKit;
using UserNotifications;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Remote notifications with the Apple Push Notification service (<see cref="Device.PushNotifications"/>):
///  <c>registerForRemoteNotifications</c>, whose answer comes to the application delegate
///  (<see cref="WpfNtAppDelegate.RegisteredForRemoteNotifications"/>, <see cref="WpfNtAppDelegate.FailedToRegisterForRemoteNotifications"/>);
///  the device token is the hexadecimal string of its bytes. Notifications are received through the notification center
///  delegate of <see cref="IosNotifications"/> (a push has a <c>UNPushNotificationTrigger</c>): in the foreground
///  (<c>willPresentNotification</c>: <see cref="DevicePushNotifications.MessageReceived"/>, banner when
///  <see cref="DevicePushNotifications.ShowInForeground"/>) and tapped (<c>didReceiveNotificationResponse</c>:
///  <see cref="DevicePushNotifications.NotificationTapped"/>, also at launch). Data-only pushes
///  (<c>content-available</c>) come to <see cref="WpfNtAppDelegate.DidReceiveRemoteNotification"/>.
/// </summary>
/// <remarks>
///  The app needs the <c>aps-environment</c> entitlement (a provisioning profile with the Push Notifications
///  capability on a device) and, for data-only pushes, <c>remote-notification</c> in <c>UIBackgroundModes</c>; see
///  docs/MOBILE-NATIVE.md. The simulator registers on Apple silicon Macs and receives pushes from
///  <c>xcrun simctl push</c>.
/// </remarks>
internal sealed class IosPushNotifications : IPushNotificationProvider
{
    /// <summary>The time to wait for APNs' answer to a registration.</summary>
    private static readonly TimeSpan s_registrationTimeout = TimeSpan.FromSeconds(60);

    private static TaskCompletionSource<string>? s_registration;
    private static bool s_launchedByPush;

    public string Name => "APNs";

    public Task<string> RegisterAsync()
    {
        TaskCompletionSource<string> registration = s_registration ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        UIApplication.SharedApplication.RegisterForRemoteNotifications();
        NSTimer.CreateScheduledTimer(s_registrationTimeout.TotalSeconds, false, _ =>
        {
            if (registration.TrySetException(new TimeoutException("APNs did not answer the registration.")))
            {
                ClearRegistration(registration);
            }
        });
        return registration.Task;
    }

    public Task UnregisterAsync()
    {
        UIApplication.SharedApplication.UnregisterForRemoteNotifications();
        return Task.CompletedTask;
    }

    /// <summary>From <see cref="IosDevice.OnLaunching"/>: whether a tap on a push notification launched the app.</summary>
    internal static void OnLaunching(NSDictionary? options)
        => s_launchedByPush = options?[UIApplication.LaunchOptionsRemoteNotificationKey] is not null;

    /// <summary>From the scene that connects: a tap on a push notification launched the app.</summary>
    internal static void OnLaunchedByPush() => s_launchedByPush = true;

    /// <summary>The application delegate received the device token.</summary>
    internal static void OnRegistered(NSData deviceToken)
    {
        string token = Convert.ToHexStringLower(deviceToken.ToArray());
        IosLog.Info($"push: registered with APNs ({token.Length / 2} bytes token)");
        TaskCompletionSource<string>? registration = s_registration;
        if (registration is not null && registration.TrySetResult(token))
        {
            ClearRegistration(registration);
            return;
        }

        // A registration iOS renewed by itself (or answered after the timeout).
        PlatformDeviceEvents.RaisePushTokenChanged(token);
    }

    /// <summary>The application delegate was told that the registration failed.</summary>
    internal static void OnRegistrationFailed(NSError error)
    {
        string message = error.LocalizedDescription;
        IosLog.Info($"push: registration failed: {message}");
        TaskCompletionSource<string>? registration = s_registration;
        if (registration is not null && registration.TrySetException(new InvalidOperationException(message)))
        {
            ClearRegistration(registration);
            return;
        }

        PlatformDeviceEvents.RaisePushRegistrationFailed(message);
    }

    private static void ClearRegistration(TaskCompletionSource<string> registration)
    {
        if (s_registration == registration)
        {
            s_registration = null;
        }
    }

    /// <summary>Whether <paramref name="notification"/> came from APNs (not a local notification).</summary>
    internal static bool IsPush(UNNotification notification)
        => notification.Request.Trigger is UNPushNotificationTrigger
            || (notification.Request.Trigger is null && notification.Request.Content.UserInfo["aps"] is not null);

    /// <summary>A push notification is shown while the app is in the foreground: the presentation options.</summary>
    internal static UNNotificationPresentationOptions OnPresent(UNNotification notification)
    {
        PlatformDeviceEvents.RaisePushMessageReceived(Read(notification.Request.Content.UserInfo, notification.Request.Content));
        return Device.PushNotifications.ShowInForeground
            ? UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound | UNNotificationPresentationOptions.Badge
            : UNNotificationPresentationOptions.None;
    }

    /// <summary>The user tapped a push notification.</summary>
    internal static void OnTapped(UNNotification notification)
    {
        bool launched = s_launchedByPush;
        s_launchedByPush = false;
        PlatformDeviceEvents.RaisePushNotificationTapped(Read(notification.Request.Content.UserInfo, notification.Request.Content), launched);
    }

    /// <summary>
    ///  A remote notification reached the application delegate (<c>application:didReceiveRemoteNotification:fetchCompletionHandler:</c>):
    ///  data-only pushes (<c>content-available</c>), in the foreground or in the background. A push with an alert while
    ///  the app is active is reported by the notification center delegate instead (not twice).
    /// </summary>
    internal static void OnRemoteNotification(UIApplication application, NSDictionary userInfo, Action<UIBackgroundFetchResult> completionHandler)
    {
        PushNotificationMessage message = Read(userInfo, null);
        if (message.HasAlert && application.ApplicationState == UIApplicationState.Active)
        {
            completionHandler(UIBackgroundFetchResult.NoData);
            return;
        }

        IosLog.Info($"push: data message ({application.ApplicationState})");
        PlatformDeviceEvents.RaisePushMessageReceived(message);

        // The handlers run from the WPF dispatcher: leave them a few seconds (iOS allows about 30) before the app may be
        // suspended again.
        NSTimer.CreateScheduledTimer(3, false, _ => completionHandler(UIBackgroundFetchResult.NewData));
    }

    /// <summary>
    ///  The message of a push payload: the alert of <c>aps</c> (a string, or a dictionary with <c>title</c> and
    ///  <c>body</c>; else the delivered notification's content), the custom keys outside <c>aps</c> as data, the payload as
    ///  JSON.
    /// </summary>
    internal static PushNotificationMessage Read(NSDictionary userInfo, UNNotificationContent? content)
    {
        string? title = null;
        string? body = null;
        if (userInfo["aps"] is NSDictionary aps)
        {
            switch (aps["alert"])
            {
                case NSString text:
                    body = text.ToString();
                    break;
                case NSDictionary alert:
                    title = alert["title"]?.ToString();
                    body = alert["body"]?.ToString();
                    break;
            }
        }

        if (content is not null)
        {
            title = string.IsNullOrEmpty(content.Title) ? title : content.Title;
            body = string.IsNullOrEmpty(content.Body) ? body : content.Body;
        }

        Dictionary<string, string> data = [];
        foreach (KeyValuePair<NSObject, NSObject> pair in userInfo)
        {
            string? key = pair.Key?.ToString();
            if (key is null or "aps")
            {
                continue;
            }

            data[key] = pair.Value switch
            {
                NSString text => text.ToString(),
                NSDictionary or NSArray => Json(pair.Value) ?? pair.Value.ToString() ?? string.Empty,
                null => string.Empty,
                _ => pair.Value.ToString() ?? string.Empty,
            };
        }

        data.TryGetValue("gcm.message_id", out string? messageId);
        return new PushNotificationMessage(title, body, data, messageId, Json(userInfo));
    }

    private static string? Json(NSObject value)
    {
        if (!NSJsonSerialization.IsValidJSONObject(value))
        {
            return null;
        }

        NSData? json = NSJsonSerialization.Serialize(value, 0, out NSError? error);
        return error is null ? json?.ToString() : null;
    }
}
