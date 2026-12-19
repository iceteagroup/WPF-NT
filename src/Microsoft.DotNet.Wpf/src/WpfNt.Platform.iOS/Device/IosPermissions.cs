// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AVFoundation;
using Contacts;
using CoreLocation;
using EventKit;
using Foundation;
using Photos;
using UIKit;
using UserNotifications;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Permissions: each kind is asked to its framework (<c>AVCaptureDevice</c>, <c>PHPhotoLibrary</c>,
///  <c>CLLocationManager</c>, <c>UNUserNotificationCenter</c>, <c>CNContactStore</c>, <c>EKEventStore</c>). Kinds that
///  need no permission on iOS (storage, phone, SMS, flashlight) are granted. A request whose usage description
///  (<c>NS...UsageDescription</c>) is missing from Info.plist is denied without asking (iOS would terminate the app).
/// </summary>
internal sealed class IosPermissions : IPlatformPermissions
{
    private readonly IosDevice _device;

    internal IosPermissions(IosDevice device) => _device = device;

    public PermissionStatus Check(PermissionType permission) => permission switch
    {
        PermissionType.Camera => Map(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video)),
        PermissionType.Microphone => Map(AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Audio)),
        PermissionType.Photos or PermissionType.Media => Map(PHPhotoLibrary.GetAuthorizationStatus(PHAccessLevel.ReadWrite)),
        PermissionType.LocationWhenInUse or PermissionType.LocationAlways => _device.Geolocation.Status(permission == PermissionType.LocationAlways),
        PermissionType.ContactsRead or PermissionType.ContactsWrite => Map(CNContactStore.GetAuthorizationStatus(CNEntityType.Contacts)),
        PermissionType.CalendarRead or PermissionType.CalendarWrite => Map(EKEventStore.GetAuthorizationStatus(EKEntityType.Event)),
        PermissionType.Reminders => Map(EKEventStore.GetAuthorizationStatus(EKEntityType.Reminder)),
        PermissionType.Notifications => _device.LocalNotifications.Status(),
        PermissionType.Speech or PermissionType.Sensors => PermissionStatus.Unknown,
        _ => PermissionStatus.Granted,
    };

    public async Task<PermissionStatus> RequestAsync(PermissionType permission)
    {
        PermissionStatus status = Check(permission);
        if (status is PermissionStatus.Granted or PermissionStatus.Restricted)
        {
            return status;
        }

        // iOS asks once: after a denial, only the Settings app can grant it.
        if (status is PermissionStatus.Denied or PermissionStatus.Disabled)
        {
            return status;
        }

        switch (permission)
        {
            case PermissionType.Camera:
                if (!IosDevice.HasInfoKey("NSCameraUsageDescription"))
                {
                    return PermissionStatus.Denied;
                }

                await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video);
                break;
            case PermissionType.Microphone:
                if (!IosDevice.HasInfoKey("NSMicrophoneUsageDescription"))
                {
                    return PermissionStatus.Denied;
                }

                await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Audio);
                break;
            case PermissionType.Photos or PermissionType.Media:
                if (!IosDevice.HasInfoKey("NSPhotoLibraryUsageDescription"))
                {
                    return PermissionStatus.Denied;
                }

                await PHPhotoLibrary.RequestAuthorizationAsync(PHAccessLevel.ReadWrite);
                break;
            case PermissionType.LocationWhenInUse or PermissionType.LocationAlways:
                return await _device.Geolocation.RequestAuthorizationAsync(permission == PermissionType.LocationAlways);
            case PermissionType.Notifications:
                return await _device.LocalNotifications.RequestAuthorizationAsync();
            case PermissionType.ContactsRead or PermissionType.ContactsWrite:
                if (!IosDevice.HasInfoKey("NSContactsUsageDescription"))
                {
                    return PermissionStatus.Denied;
                }

                using (CNContactStore store = new())
                {
                    await store.RequestAccessAsync(CNEntityType.Contacts);
                }

                break;
            default:
                return status;
        }

        PermissionStatus result = Check(permission);
        return result == PermissionStatus.Unknown ? PermissionStatus.Denied : result;
    }

    /// <summary>iOS has no rationale API: the usage description is shown in the prompt itself.</summary>
    public bool ShouldShowRationale(PermissionType permission) => false;

    /// <summary>Opens the application's page of the Settings app.</summary>
    public bool OpenAppSettings()
    {
        NSUrl? url = NSUrl.FromString(UIApplication.OpenSettingsUrlString);
        if (url is null)
        {
            return false;
        }

        UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), null);
        return true;
    }

    private static PermissionStatus Map(AVAuthorizationStatus status) => status switch
    {
        AVAuthorizationStatus.Authorized => PermissionStatus.Granted,
        AVAuthorizationStatus.Denied => PermissionStatus.Denied,
        AVAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown,
    };

    private static PermissionStatus Map(PHAuthorizationStatus status) => status switch
    {
        PHAuthorizationStatus.Authorized => PermissionStatus.Granted,
        PHAuthorizationStatus.Limited => PermissionStatus.Limited,
        PHAuthorizationStatus.Denied => PermissionStatus.Denied,
        PHAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown,
    };

    private static PermissionStatus Map(CNAuthorizationStatus status) => status switch
    {
        CNAuthorizationStatus.Authorized => PermissionStatus.Granted,
        CNAuthorizationStatus.Denied => PermissionStatus.Denied,
        CNAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        CNAuthorizationStatus.NotDetermined => PermissionStatus.Unknown,
        _ => PermissionStatus.Limited,
    };

    private static PermissionStatus Map(EKAuthorizationStatus status) => status switch
    {
        EKAuthorizationStatus.NotDetermined => PermissionStatus.Unknown,
        EKAuthorizationStatus.Denied => PermissionStatus.Denied,
        EKAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        // Write-only access to events (iOS 17) is limited.
        EKAuthorizationStatus.WriteOnly => PermissionStatus.Limited,
        _ => PermissionStatus.Granted,
    };

    /// <summary>The status of a location authorization.</summary>
    internal static PermissionStatus Map(CLAuthorizationStatus status, bool always) => status switch
    {
        CLAuthorizationStatus.AuthorizedAlways => PermissionStatus.Granted,
        CLAuthorizationStatus.AuthorizedWhenInUse => always ? PermissionStatus.Limited : PermissionStatus.Granted,
        CLAuthorizationStatus.Denied => PermissionStatus.Denied,
        CLAuthorizationStatus.Restricted => PermissionStatus.Restricted,
        _ => PermissionStatus.Unknown,
    };

    /// <summary>The status of the notification authorization.</summary>
    internal static PermissionStatus Map(UNAuthorizationStatus status) => status switch
    {
        UNAuthorizationStatus.Authorized or UNAuthorizationStatus.Ephemeral => PermissionStatus.Granted,
        UNAuthorizationStatus.Provisional => PermissionStatus.Limited,
        UNAuthorizationStatus.Denied => PermissionStatus.Denied,
        _ => PermissionStatus.Unknown,
    };
}
