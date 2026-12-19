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
using AAlarmManager = Android.App.AlarmManager;
using AContext = Android.Content.Context;
using AIntent = Android.Content.Intent;
using ANotification = Android.App.Notification;
using ANotificationManager = Android.App.NotificationManager;
using APendingIntent = Android.App.PendingIntent;
using APendingIntentFlags = Android.App.PendingIntentFlags;

namespace WpfNt.Platform.Android;

/// <summary>
///  Local notifications: posted with the notification manager (channel <c>wpfnt.default</c>, named after the
///  app, on Android 8+), scheduled with <c>AlarmManager</c> (exact when allowed) and posted by
///  <see cref="WpfNtNotificationReceiver"/>, even if the app is not running. A tap opens the launcher activity of
///  the app with the notification extras; <see cref="WpfNtActivity"/> reports it
///  (<see cref="PlatformDeviceEvents.RaiseNotificationResponded"/>). Android 13+ needs POST_NOTIFICATIONS in the
///  manifest: it is requested on the first notification.
/// </summary>
internal sealed class AndroidNotifications : IPlatformLocalNotifications
{
    internal const string ExtraId = "wpfnt.notification.id";
    internal const string ExtraTitle = "wpfnt.notification.title";
    internal const string ExtraBody = "wpfnt.notification.body";
    internal const string ExtraData = "wpfnt.notification.data";
    internal const string ExtraChannel = "wpfnt.notification.channel";
    internal const string ExtraBadge = "wpfnt.notification.badge";
    internal const string DefaultChannel = "wpfnt.default";
    private const string ScheduledStore = "wpfnt.notifications";

    private readonly AndroidDevice _device;

    internal AndroidNotifications(AndroidDevice device) => _device = device;

    private static APendingIntentFlags Immutable => AndroidDevice.SdkInt >= 23 ? APendingIntentFlags.Immutable : 0;

    public bool Show(PlatformNotification notification)
    {
        if (AndroidDevice.SdkInt >= 33 && _device.Permissions.Check(PermissionType.Notifications) != PermissionStatus.Granted)
        {
            // Android 13+: ask, then post.
            _ = _device.Permissions.RequestAsync(PermissionType.Notifications).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result == PermissionStatus.Granted)
                {
                    Post(_device.Context, notification, presented: true);
                }
            }, System.Threading.Tasks.TaskScheduler.Default);
            return true;
        }

        return Post(_device.Context, notification, presented: true);
    }

    /// <summary>Posts a notification (also from <see cref="WpfNtNotificationReceiver"/>, without a running activity).</summary>
    internal static bool Post(AContext context, PlatformNotification notification, bool presented)
    {
        if (context.GetSystemService(AContext.NotificationService) is not ANotificationManager manager)
        {
            return false;
        }

        string channel = notification.ChannelId ?? DefaultChannel;
        EnsureChannel(context, manager, channel);

        AIntent tap = TapIntent(context, notification);
        APendingIntent content = APendingIntent.GetActivity(context, notification.Id, tap, APendingIntentFlags.UpdateCurrent | Immutable)!;

#pragma warning disable CS0618 // Notification.Builder(Context): API < 26.
        ANotification.Builder builder = AndroidDevice.SdkInt >= 26 ? new ANotification.Builder(context, channel) : new ANotification.Builder(context);
#pragma warning restore CS0618
        // The small icon: a drawable named "wpfnt_notification" (white on transparent) when the app has one,
        // else the app icon.
        int icon = context.Resources?.GetIdentifier("wpfnt_notification", "drawable", context.PackageName) ?? 0;
        if (icon == 0)
        {
            icon = context.ApplicationInfo?.Icon is int appIcon && appIcon != 0 ? appIcon : global::Android.Resource.Drawable.IcDialogInfo;
        }
        builder.SetSmallIcon(icon)
            .SetContentTitle(notification.Title)!
            .SetContentText(notification.Body)!
            .SetStyle(new ANotification.BigTextStyle().BigText(notification.Body))!
            .SetAutoCancel(true)!
            .SetContentIntent(content)!
            .SetWhen(Java.Lang.JavaSystem.CurrentTimeMillis())!
            .SetShowWhen(true);
        if (notification.Badge >= 0)
        {
            builder.SetNumber(notification.Badge);
        }

        try
        {
            manager.Notify(notification.Id, builder.Build());
        }
        catch (Java.Lang.Exception ex)
        {
            AndroidDevice.Log($"Cannot post the notification: {ex.Message}");
            return false;
        }

        if (presented && WpfNtActivity.CurrentPlatform is not null)
        {
            PlatformDeviceEvents.RaiseNotificationPresented(notification.Id, notification.Title, notification.Body, notification.Data);
        }

        return true;
    }

    /// <summary>The intent of a tap: the launcher activity of the app, brought to the front, with the notification.</summary>
    private static AIntent TapIntent(AContext context, PlatformNotification notification)
    {
        AIntent intent = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!) ?? new AIntent(AIntent.ActionMain);
        intent.SetPackage(context.PackageName);
        intent.AddFlags(AActivityFlags.SingleTop | AActivityFlags.ClearTop | AActivityFlags.NewTask);
        Put(intent, notification);
        return intent;
    }

    private static void Put(AIntent intent, PlatformNotification notification)
    {
        intent.PutExtra(ExtraId, notification.Id);
        intent.PutExtra(ExtraTitle, notification.Title);
        intent.PutExtra(ExtraBody, notification.Body);
        intent.PutExtra(ExtraData, notification.Data);
        intent.PutExtra(ExtraChannel, notification.ChannelId);
        intent.PutExtra(ExtraBadge, notification.Badge);
    }

    /// <summary>The notification carried by an intent, or <see langword="null"/>.</summary>
    internal static PlatformNotification? From(AIntent? intent)
    {
        if (intent is null || !intent.HasExtra(ExtraId))
        {
            return null;
        }

        return new PlatformNotification
        {
            Id = intent.GetIntExtra(ExtraId, 0),
            Title = intent.GetStringExtra(ExtraTitle) ?? string.Empty,
            Body = intent.GetStringExtra(ExtraBody) ?? string.Empty,
            Data = intent.GetStringExtra(ExtraData),
            ChannelId = intent.GetStringExtra(ExtraChannel),
            Badge = intent.GetIntExtra(ExtraBadge, -1),
        };
    }

    private static void EnsureChannel(AContext context, ANotificationManager manager, string id)
    {
        if (AndroidDevice.SdkInt < 26 || manager.GetNotificationChannel(id) is not null)
        {
            return;
        }

        string name = id == DefaultChannel ? context.ApplicationInfo?.LoadLabel(context.PackageManager!) ?? "Notifications" : id;
        manager.CreateNotificationChannel(new global::Android.App.NotificationChannel(id, name, global::Android.App.NotificationImportance.Default));
    }

    public void CreateChannel(string id, string name, bool important)
    {
        if (AndroidDevice.SdkInt < 26 || _device.Context.GetSystemService(AContext.NotificationService) is not ANotificationManager manager)
        {
            return;
        }

        manager.CreateNotificationChannel(new global::Android.App.NotificationChannel(id, name,
            important ? global::Android.App.NotificationImportance.High : global::Android.App.NotificationImportance.Default));
    }

    private static APendingIntent AlarmIntent(AContext context, PlatformNotification notification, APendingIntentFlags flags)
    {
        AIntent intent = new(context, typeof(WpfNtNotificationReceiver));
        Put(intent, notification);
        return APendingIntent.GetBroadcast(context, notification.Id, intent, flags | Immutable)!;
    }

    public bool Schedule(PlatformNotification notification, DateTime when)
    {
        AContext context = _device.Context;
        if (context.GetSystemService(AContext.AlarmService) is not AAlarmManager alarms)
        {
            return false;
        }

        if (AndroidDevice.SdkInt >= 33 && _device.Permissions.Check(PermissionType.Notifications) != PermissionStatus.Granted)
        {
            _ = _device.Permissions.RequestAsync(PermissionType.Notifications);
        }

        long at = new DateTimeOffset(when.Kind == DateTimeKind.Utc ? when.ToLocalTime() : when).ToUnixTimeMilliseconds();
        APendingIntent pending = AlarmIntent(context, notification, APendingIntentFlags.UpdateCurrent);
        bool exact = AndroidDevice.SdkInt < 31 || alarms.CanScheduleExactAlarms();
        if (exact)
        {
            alarms.SetExactAndAllowWhileIdle(global::Android.App.AlarmType.RtcWakeup, at, pending);
        }
        else
        {
            alarms.SetAndAllowWhileIdle(global::Android.App.AlarmType.RtcWakeup, at, pending);
        }

        Remember(context, notification.Id, add: true);
        return true;
    }

    public void Cancel(int id)
    {
        AContext context = _device.Context;
        (context.GetSystemService(AContext.NotificationService) as ANotificationManager)?.Cancel(id);
        if (context.GetSystemService(AContext.AlarmService) is AAlarmManager alarms)
        {
            alarms.Cancel(AlarmIntent(context, new PlatformNotification { Id = id }, APendingIntentFlags.UpdateCurrent));
        }

        Remember(context, id, add: false);
    }

    public void CancelAll()
    {
        AContext context = _device.Context;
        (context.GetSystemService(AContext.NotificationService) as ANotificationManager)?.CancelAll();
        foreach (int id in Scheduled(context))
        {
            Cancel(id);
        }
    }

    private static IEnumerable<int> Scheduled(AContext context)
        => context.GetSharedPreferences(ScheduledStore, global::Android.Content.FileCreationMode.Private)!.GetStringSet("ids", null)?
            .Select(s => int.TryParse(s, out int id) ? id : 0).Where(id => id != 0).ToArray() ?? [];

    internal static void Remember(AContext context, int id, bool add)
    {
        global::Android.Content.ISharedPreferences store = context.GetSharedPreferences(ScheduledStore, global::Android.Content.FileCreationMode.Private)!;
        HashSet<string> ids = [.. store.GetStringSet("ids", null) ?? []];
        if (add ? ids.Add(id.ToString(System.Globalization.CultureInfo.InvariantCulture)) : ids.Remove(id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        {
            store.Edit()!.PutStringSet("ids", ids)!.Apply();
        }
    }
}

/// <summary>Posts the scheduled notifications (<c>AlarmManager</c> broadcasts), also when the app is not running.</summary>
[global::Android.Content.BroadcastReceiver(Name = "org.wpfnt.WpfNtNotificationReceiver", Exported = false)]
public sealed class WpfNtNotificationReceiver : global::Android.Content.BroadcastReceiver
{
    public override void OnReceive(AContext? context, AIntent? intent)
    {
        if (context is null || AndroidNotifications.From(intent) is not { } notification)
        {
            return;
        }

        AndroidNotifications.Remember(context, notification.Id, add: false);
        AndroidNotifications.Post(context, notification, presented: true);
    }
}
