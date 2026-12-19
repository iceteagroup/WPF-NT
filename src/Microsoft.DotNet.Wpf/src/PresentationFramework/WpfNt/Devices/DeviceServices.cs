// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
///  The location of the device (Wisej.NET Hybrid's <c>DeviceGeolocation</c>). The methods ask for the
///  <see cref="PermissionType.LocationWhenInUse"/> permission when needed and report <see langword="null"/> when it is
///  denied. Android: <c>LocationManager</c> (GPS and network providers; no Google Play Services dependency); iOS:
///  Core Location; a web page: <c>navigator.geolocation</c> (no listening); Windows: the Windows location service
///  (<c>Windows.Devices.Geolocation</c>); macOS: Core Location. Not supported on Linux.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceGeolocation
{
    private bool _listening;

    internal DeviceGeolocation()
    {
    }

    private static IPlatformGeolocation Native => PlatformServices.Geolocation ?? throw Device.NotSupported(nameof(Device.Geolocation));

    /// <summary>Whether the platform can locate the device.</summary>
    public bool IsSupported => PlatformServices.Geolocation is not null;

    /// <summary>Whether <see cref="StartListeningForegroundAsync"/> is listening.</summary>
    public bool IsListening => _listening;

    /// <summary>Raised on the UI thread with each new location while listening.</summary>
    public event EventHandler<GeolocationLocationChangedEventArgs>? LocationChanged;

    /// <summary>Raised on the UI thread when listening stops because of an error (provider disabled...).</summary>
    public event EventHandler<GeolocationListeningFailedEventArgs>? ListeningFailed;

    /// <summary>
    ///  The last known location, without waiting (it may be old, or <see langword="null"/>). Does not request the
    ///  permission: <see langword="null"/> when it is not granted.
    /// </summary>
    public Location? GetLastKnownLocation()
        => HasPermission() ? Native.GetLastKnownLocation() : null;

    /// <summary>The same as <see cref="GetLastKnownLocation"/>.</summary>
    public Task<Location?> GetLastKnownLocationAsync() => Task.FromResult(GetLastKnownLocation());

    /// <summary>
    ///  A current location with the accuracy and timeout of <paramref name="request"/>. Completes on the UI thread
    ///  with <see langword="null"/> on timeout, cancellation, or when the permission is denied.
    /// </summary>
    public Task<Location?> GetLocationAsync(GeolocationRequest? request = null, CancellationToken cancellationToken = default)
    {
        IPlatformGeolocation native = Native;
        request ??= new GeolocationRequest();
        return DeviceTasks.OnUIThread(Locate(native, request, cancellationToken), null);

        static async Task<Location?> Locate(IPlatformGeolocation native, GeolocationRequest request, CancellationToken cancellationToken)
        {
            if (!await EnsurePermissionAsync().ConfigureAwait(false))
            {
                return null;
            }

            return await native.GetLocationAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Like <see cref="GetLocationAsync"/>, waiting in a modal loop.</summary>
    public Location? GetLocation(GeolocationRequest? request = null) => DeviceTasks.Wait(GetLocationAsync(request));

    /// <summary>
    ///  Starts raising <see cref="LocationChanged"/> while the application is in the foreground. Completes with
    ///  whether listening started (false: permission denied or no provider).
    /// </summary>
    public async Task<bool> StartListeningForegroundAsync(GeolocationRequest? request = null)
    {
        IPlatformGeolocation native = Native;
        request ??= new GeolocationRequest();
        if (_listening)
        {
            return true;
        }

        if (!await DeviceTasks.OnUIThread(EnsurePermissionAsync(), false))
        {
            return false;
        }

        _listening = native.StartListening(
            request,
            location => Device.Post(() =>
            {
                if (_listening)
                {
                    LocationChanged?.Invoke(this, new GeolocationLocationChangedEventArgs(location));
                }
            }),
            error => Device.Post(() =>
            {
                if (_listening)
                {
                    StopListening();
                    ListeningFailed?.Invoke(this, new GeolocationListeningFailedEventArgs(error));
                }
            }));
        return _listening;
    }

    /// <summary>Stops listening.</summary>
    public void StopListening()
    {
        if (_listening)
        {
            _listening = false;
            PlatformServices.Geolocation?.StopListening();
        }
    }

    private static bool HasPermission()
        => !Device.Permissions.IsSupported || Device.Permissions.Check(PermissionType.LocationWhenInUse) is PermissionStatus.Granted or PermissionStatus.Limited;

    private static async Task<bool> EnsurePermissionAsync()
    {
        if (HasPermission())
        {
            return true;
        }

        IPlatformPermissions permissions = Device.Native!.Permissions!;
        return await permissions.RequestAsync(PermissionType.LocationWhenInUse).ConfigureAwait(false) is PermissionStatus.Granted or PermissionStatus.Limited;
    }
}

/// <summary>
///  Local notifications (Wisej.NET Hybrid's <c>DeviceLocalNotification</c>): shown now or at a time, even when the
///  application is not running; a tap opens the application and raises <see cref="Responded"/>. Android: the
///  notification manager (one channel by default), <c>AlarmManager</c> for scheduled ones; iOS: the user notification
///  center. Not supported on desktop and in a web page.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceLocalNotification
{
    private static int s_nextId = Environment.TickCount & 0x3FFFFFF;

    internal DeviceLocalNotification()
    {
    }

    private static IPlatformLocalNotifications Native
        => Device.Native?.LocalNotifications ?? throw Device.NotSupported(nameof(Device.LocalNotification));

    /// <summary>Whether the platform has local notifications.</summary>
    public bool IsSupported => Device.Native?.LocalNotifications is not null;

    /// <summary>Raised on the UI thread when a notification of the application is shown while it runs.</summary>
    public event EventHandler<LocalNotificationEventArgs>? Presented;

    /// <summary>
    ///  Raised on the UI thread when the user taps a notification of the application. When the tap started the
    ///  application, the event is raised for the first handler attached.
    /// </summary>
    public event EventHandler<LocalNotificationEventArgs>? Responded
    {
        add
        {
            bool first = _responded is null;
            _responded += value;
            if (first && _pendingResponses.Count > 0)
            {
                LocalNotificationEventArgs[] pending = [.. _pendingResponses];
                _pendingResponses.Clear();
                Device.Post(() =>
                {
                    foreach (LocalNotificationEventArgs e in pending)
                    {
                        OnResponded(e);
                    }
                });
            }
        }

        remove => _responded -= value;
    }

    private EventHandler<LocalNotificationEventArgs>? _responded;
    private readonly List<LocalNotificationEventArgs> _pendingResponses = [];

    /// <summary>Shows a notification now. Returns its identifier (for <see cref="Cancel"/> and the events).</summary>
    public int Show(string title, string body, string? data = null, string? channelId = null)
    {
        IPlatformLocalNotifications native = Native;
        int id = NextId();
        native.Show(new PlatformNotification { Id = id, Title = title ?? string.Empty, Body = body ?? string.Empty, Data = data, ChannelId = channelId });
        return id;
    }

    /// <summary>
    ///  Schedules a notification at <paramref name="dateTime"/> (local time; a past time shows it now). Returns its
    ///  identifier.
    /// </summary>
    public int Schedule(string title, string body, DateTime dateTime, int badge = -1, string? data = null, string? channelId = null)
    {
        IPlatformLocalNotifications native = Native;
        int id = NextId();
        PlatformNotification notification = new() { Id = id, Title = title ?? string.Empty, Body = body ?? string.Empty, Badge = badge, Data = data, ChannelId = channelId };
        if (dateTime.ToUniversalTime() <= DateTime.UtcNow)
        {
            native.Show(notification);
        }
        else
        {
            native.Schedule(notification, dateTime.Kind == DateTimeKind.Utc ? dateTime.ToLocalTime() : dateTime);
        }

        return id;
    }

    /// <summary>Removes a shown notification or cancels a scheduled one.</summary>
    public void Cancel(int id) => Native.Cancel(id);

    /// <summary>Removes all the notifications of the application and cancels the scheduled ones.</summary>
    public void CancelAll() => Native.CancelAll();

    /// <summary>Creates or updates a notification channel (Android 8+: the user controls sound and importance per channel).</summary>
    public void CreateChannel(string id, string name, bool important = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        Native.CreateChannel(id, name ?? id, important);
    }

    internal static int NextId() => Interlocked.Increment(ref s_nextId);

    internal void OnResponded(LocalNotificationEventArgs e)
    {
        if (_responded is null)
        {
            _pendingResponses.Add(e);
            return;
        }

        _responded.Invoke(this, e);
    }

    internal void OnPresented(LocalNotificationEventArgs e) => Presented?.Invoke(this, e);
}
