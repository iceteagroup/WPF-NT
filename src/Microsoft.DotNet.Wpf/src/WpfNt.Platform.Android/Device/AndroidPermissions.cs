// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AManifest = Android.Manifest.Permission;
using APermission = Android.Content.PM.Permission;

namespace WpfNt.Platform.Android;

/// <summary>
///  Runtime permissions: <c>checkSelfPermission</c>, <c>requestPermissions</c>,
///  <c>shouldShowRequestPermissionRationale</c>. A permission that the app manifest does not declare is
///  <see cref="PermissionStatus.Denied"/> (and logged). Never asked yet: <see cref="PermissionStatus.Unknown"/>.
/// </summary>
internal sealed class AndroidPermissions : IPlatformPermissions
{
    private const string AskedStore = "wpfnt.permissions";
    private readonly AndroidDevice _device;
    private string[]? _declared;

    internal AndroidPermissions(AndroidDevice device) => _device = device;

    /// <summary>The Android permissions of a <see cref="PermissionType"/> on this API level (empty: nothing to grant).</summary>
    internal static string[] Map(PermissionType type)
    {
        int sdk = AndroidDevice.SdkInt;
        return type switch
        {
            PermissionType.Camera => [AManifest.Camera],
            PermissionType.LocationWhenInUse => [AManifest.AccessFineLocation, AManifest.AccessCoarseLocation],
            PermissionType.LocationAlways => sdk >= 29
                ? [AManifest.AccessFineLocation, AManifest.AccessCoarseLocation, AManifest.AccessBackgroundLocation]
                : [AManifest.AccessFineLocation, AManifest.AccessCoarseLocation],
            PermissionType.ContactsRead => [AManifest.ReadContacts],
            PermissionType.ContactsWrite => [AManifest.ReadContacts, AManifest.WriteContacts],
            PermissionType.CalendarRead => [AManifest.ReadCalendar],
            PermissionType.CalendarWrite => [AManifest.ReadCalendar, AManifest.WriteCalendar],
            PermissionType.Microphone or PermissionType.Speech => [AManifest.RecordAudio],
            PermissionType.Phone => [AManifest.ReadPhoneState],
            PermissionType.Sms => [AManifest.SendSms],
            PermissionType.Sensors => [AManifest.BodySensors],
            PermissionType.StorageRead => sdk >= 33 ? [] : [AManifest.ReadExternalStorage],
            PermissionType.StorageWrite => sdk >= 29 ? [] : [AManifest.WriteExternalStorage],
            PermissionType.Photos => sdk >= 33 ? ["android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VIDEO"] : [AManifest.ReadExternalStorage],
            PermissionType.Media => sdk >= 33
                ? ["android.permission.READ_MEDIA_IMAGES", "android.permission.READ_MEDIA_VIDEO", "android.permission.READ_MEDIA_AUDIO"]
                : [AManifest.ReadExternalStorage],
            PermissionType.Notifications => sdk >= 33 ? ["android.permission.POST_NOTIFICATIONS"] : [],
            _ => [],
        };
    }

    internal bool IsDeclared(string permission)
    {
        if (_declared is null)
        {
            try
            {
                global::Android.Content.Context context = _device.Context;
                _declared = context.PackageManager!.GetPackageInfo(context.PackageName!, global::Android.Content.PM.PackageInfoFlags.Permissions)!.RequestedPermissions?.ToArray() ?? [];
            }
            catch (Java.Lang.Exception)
            {
                _declared = [];
            }
        }

        return _declared.Contains(permission);
    }

    private bool IsGranted(string permission) => _device.Context.CheckSelfPermission(permission) == APermission.Granted;

    public PermissionStatus Check(PermissionType permission)
    {
        string[] permissions = Map(permission);
        if (permission == PermissionType.Notifications && permissions.Length == 0)
        {
            return NotificationsEnabled() ? PermissionStatus.Granted : PermissionStatus.Disabled;
        }

        if (permissions.Length == 0)
        {
            return PermissionStatus.Granted;
        }

        if (permissions.All(IsGranted))
        {
            return PermissionStatus.Granted;
        }

        // Approximate location only.
        if (permission is PermissionType.LocationWhenInUse or PermissionType.LocationAlways && IsGranted(AManifest.AccessCoarseLocation)
            && (permission == PermissionType.LocationAlways || !IsGranted(AManifest.AccessFineLocation)))
        {
            return PermissionStatus.Limited;
        }

        return WasAsked(permission) ? PermissionStatus.Denied : PermissionStatus.Unknown;
    }

    public async Task<PermissionStatus> RequestAsync(PermissionType permission)
    {
        PermissionStatus status = Check(permission);
        if (status == PermissionStatus.Granted)
        {
            return status;
        }

        string[] permissions = [.. Map(permission).Where(p => !IsGranted(p))];
        if (permissions.Length == 0)
        {
            return status;
        }

        string[] declared = [.. permissions.Where(IsDeclared)];
        if (declared.Length == 0)
        {
            AndroidDevice.Log($"{permission}: declare {string.Join(", ", permissions)} in AndroidManifest.xml (uses-permission)");
            return PermissionStatus.Denied;
        }

        SetAsked(permission);
        await _device.RequestPermissionsAsync(declared).ConfigureAwait(false);
        PermissionStatus result = Check(permission);
        return result == PermissionStatus.Unknown ? PermissionStatus.Denied : result;
    }

    public bool ShouldShowRationale(PermissionType permission)
    {
        global::Android.App.Activity activity = _device.Activity;
        return Map(permission).Any(p => !IsGranted(p) && activity.ShouldShowRequestPermissionRationale(p));
    }

    public bool OpenAppSettings()
    {
        try
        {
            global::Android.Content.Context context = _device.Context;
            global::Android.Content.Intent intent = new(global::Android.Provider.Settings.ActionApplicationDetailsSettings, global::Android.Net.Uri.FromParts("package", context.PackageName, null));
            intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            _device.RunOnMainThread(() => _device.Activity.StartActivity(intent));
            return true;
        }
        catch (Java.Lang.Exception ex)
        {
            AndroidDevice.Log($"Cannot open the app settings: {ex.Message}");
            return false;
        }
    }

    private bool NotificationsEnabled()
        => _device.Context.GetSystemService(global::Android.Content.Context.NotificationService) is global::Android.App.NotificationManager manager && manager.AreNotificationsEnabled();

    private bool WasAsked(PermissionType permission)
        => _device.Context.GetSharedPreferences(AskedStore, global::Android.Content.FileCreationMode.Private)!.GetBoolean(permission.ToString(), false);

    private void SetAsked(PermissionType permission)
        => _device.Context.GetSharedPreferences(AskedStore, global::Android.Content.FileCreationMode.Private)!.Edit()!.PutBoolean(permission.ToString(), true)!.Apply();
}
