// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using UserNotifications;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Local notifications with <c>UNUserNotificationCenter</c>: shown now or at a date (a time interval trigger), also while
///  the app is in the foreground (banner); a tap raises <see cref="DeviceLocalNotification.Responded"/>, also when it
///  launched the app (the delegate is installed while the app finishes launching). Push notifications go through the
///  same delegate to <see cref="IosPushNotifications"/>. The authorization (alert, sound,
///  badge) is asked by the first notification, or by <see cref="DevicePermissions"/> (<see cref="PermissionType.Notifications"/>).
/// </summary>
internal sealed class IosNotifications : IPlatformLocalNotifications
{
    private const string IdKey = "wpfnt.id";
    private const string DataKey = "wpfnt.data";

    private readonly IosDevice _device;
    private UNAuthorizationStatus _status = UNAuthorizationStatus.NotDetermined;

    internal IosNotifications(IosDevice device) => _device = device;

    private static UNUserNotificationCenter Center => UNUserNotificationCenter.Current;

    /// <summary>Installs the delegate (before the launch completes, so that the tap that launched the app is delivered).</summary>
    internal void Initialize()
    {
        Center.Delegate = new CenterDelegate();
        Refresh();
    }

    /// <summary>Reads the authorization status again (it changes in the Settings app).</summary>
    internal void Refresh() => Center.GetNotificationSettings(settings => _status = settings.AuthorizationStatus);

    internal PermissionStatus Status() => IosPermissions.Map(_status);

    internal async Task<PermissionStatus> RequestAuthorizationAsync()
    {
        (bool granted, NSError? error) = await Center.RequestAuthorizationAsync(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge);
        if (error is not null)
        {
            IosDevice.Log($"Notifications: {error.LocalizedDescription}");
        }

        UNNotificationSettings settings = await Center.GetNotificationSettingsAsync();
        _status = settings.AuthorizationStatus;
        return granted ? PermissionStatus.Granted : Status();
    }

    public bool Show(PlatformNotification notification) => Add(notification, null);

    public bool Schedule(PlatformNotification notification, DateTime when)
    {
        double seconds = (when.ToUniversalTime() - DateTime.UtcNow).TotalSeconds;
        return Add(notification, seconds > 0.5 ? UNTimeIntervalNotificationTrigger.CreateTrigger(seconds, false) : null);
    }

    private bool Add(PlatformNotification notification, UNNotificationTrigger? trigger)
    {
        UNMutableNotificationContent content = new()
        {
            Title = notification.Title,
            Body = notification.Body,
            Sound = UNNotificationSound.Default,
        };
        NSMutableDictionary info = new() { [(NSString)IdKey] = NSNumber.FromInt32(notification.Id) };
        if (notification.Data is not null)
        {
            info[(NSString)DataKey] = (NSString)notification.Data;
        }

        content.UserInfo = info;
        if (notification.Badge >= 0)
        {
            content.Badge = NSNumber.FromInt32(notification.Badge);
        }

        UNNotificationRequest request = UNNotificationRequest.FromIdentifier(notification.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), content, trigger);
        void Post() => Center.AddNotificationRequest(request, error =>
        {
            if (error is not null)
            {
                IosDevice.Log($"Notification {notification.Id}: {error.LocalizedDescription}");
            }
        });

        if (_status == UNAuthorizationStatus.NotDetermined)
        {
            // The first notification asks for the authorization, then is posted.
            _ = RequestAuthorizationAsync().ContinueWith(_ => Post(), TaskScheduler.Default);
        }
        else
        {
            Post();
        }

        return _status != UNAuthorizationStatus.Denied;
    }

    public void Cancel(int id)
    {
        string identifier = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Center.RemovePendingNotificationRequests([identifier]);
        Center.RemoveDeliveredNotifications([identifier]);
    }

    public void CancelAll()
    {
        Center.RemoveAllPendingNotificationRequests();
        Center.RemoveAllDeliveredNotifications();
    }

    /// <summary>iOS has no channels (the user configures the app's notifications as a whole).</summary>
    public void CreateChannel(string id, string name, bool important)
    {
    }

    private static (int Id, string? Data) Read(UNNotification notification)
    {
        NSDictionary info = notification.Request.Content.UserInfo;
        int id = info[(NSString)IdKey] is NSNumber number ? number.Int32Value : 0;
        string? data = info[(NSString)DataKey]?.ToString();
        return (id, data);
    }

    private sealed class CenterDelegate : UNUserNotificationCenterDelegate
    {
        /// <summary>The app is in the foreground: show the banner anyway, and raise Presented.</summary>
        public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler)
        {
            if (IosPushNotifications.IsPush(notification))
            {
                completionHandler(IosPushNotifications.OnPresent(notification));
                return;
            }

            (int id, string? data) = Read(notification);
            PlatformDeviceEvents.RaiseNotificationPresented(id, notification.Request.Content.Title, notification.Request.Content.Body, data);
            completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List | UNNotificationPresentationOptions.Sound);
        }

        /// <summary>The user tapped the notification.</summary>
        public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
        {
            UNNotification notification = response.Notification;
            if (IosPushNotifications.IsPush(notification))
            {
                IosPushNotifications.OnTapped(notification);
                completionHandler();
                return;
            }

            (int id, string? data) = Read(notification);
            PlatformDeviceEvents.RaiseNotificationResponded(id, notification.Request.Content.Title, notification.Request.Content.Body, data);
            completionHandler();
        }
    }
}
