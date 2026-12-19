// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoreLocation;
using Foundation;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Location with <c>CLLocationManager</c> (main thread): one-shot requests (<c>requestLocation</c>, with the timeout of
///  the request), continuous updates, and the when-in-use authorization (asked when needed; Info.plist needs
///  <c>NSLocationWhenInUseUsageDescription</c>). In the simulator, <c>xcrun simctl location</c> sets the position.
/// </summary>
internal sealed class IosGeolocation : IPlatformGeolocation
{
    private readonly IosDevice _device;
    private readonly List<TaskCompletionSource<Location?>> _pending = [];
    private readonly List<TaskCompletionSource<bool>> _authorization = [];
    private CLLocationManager? _manager;
    private Action<Location>? _changed;
    private Action<string>? _failed;

    internal IosGeolocation(IosDevice device) => _device = device;

    private CLLocationManager Manager
    {
        get
        {
            if (_manager is null)
            {
                _manager = new CLLocationManager { Delegate = new LocationDelegate(this) };
            }

            return _manager;
        }
    }

    internal PermissionStatus Status(bool always) => IosPermissions.Map(Manager.AuthorizationStatus, always);

    /// <summary>Asks for the when-in-use (or always) authorization; completes when the user answered.</summary>
    internal async Task<PermissionStatus> RequestAuthorizationAsync(bool always)
    {
        if (Manager.AuthorizationStatus != CLAuthorizationStatus.NotDetermined && !(always && Manager.AuthorizationStatus == CLAuthorizationStatus.AuthorizedWhenInUse))
        {
            return Status(always);
        }

        if (!IosDevice.HasInfoKey(always ? "NSLocationAlwaysAndWhenInUseUsageDescription" : "NSLocationWhenInUseUsageDescription"))
        {
            return PermissionStatus.Denied;
        }

        TaskCompletionSource<bool> answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _authorization.Add(answered);
        if (always)
        {
            Manager.RequestAlwaysAuthorization();
        }
        else
        {
            Manager.RequestWhenInUseAuthorization();
        }

        await answered.Task;
        PermissionStatus status = Status(always);
        return status == PermissionStatus.Unknown ? PermissionStatus.Denied : status;
    }

    private static double Accuracy(GeolocationAccuracy accuracy) => accuracy switch
    {
        GeolocationAccuracy.Lowest => CLLocation.AccuracyThreeKilometers,
        GeolocationAccuracy.Low => CLLocation.AccuracyKilometer,
        GeolocationAccuracy.Medium or GeolocationAccuracy.Default => CLLocation.AccuracyHundredMeters,
        GeolocationAccuracy.High => CLLocation.AccuracyNearestTenMeters,
        _ => CLLocation.AccuracyBest,
    };

    public Location? GetLastKnownLocation() => Manager.Location is { } location ? Convert(location) : null;

    public async Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
    {
        if (await RequestAuthorizationAsync(always: false) is not (PermissionStatus.Granted or PermissionStatus.Limited))
        {
            return null;
        }

        TaskCompletionSource<Location?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Add(completion);
        Manager.DesiredAccuracy = Accuracy(request.DesiredAccuracy);
        if (_changed is null)
        {
            Manager.RequestLocation();
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (request.Timeout > TimeSpan.Zero)
        {
            timeout.CancelAfter(request.Timeout);
        }

        using CancellationTokenRegistration registration = timeout.Token.Register(() => completion.TrySetResult(null));
        Location? result = await completion.Task;
        _pending.Remove(completion);
        return result;
    }

    public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed)
    {
        CLAuthorizationStatus status = Manager.AuthorizationStatus;
        if (status is CLAuthorizationStatus.Denied or CLAuthorizationStatus.Restricted)
        {
            return false;
        }

        if (status == CLAuthorizationStatus.NotDetermined)
        {
            if (!IosDevice.HasInfoKey("NSLocationWhenInUseUsageDescription"))
            {
                return false;
            }

            Manager.RequestWhenInUseAuthorization();
        }

        _changed = changed;
        _failed = failed;
        Manager.DesiredAccuracy = Accuracy(request.DesiredAccuracy);
        Manager.DistanceFilter = CLLocationDistance.FilterNone;
        Manager.StartUpdatingLocation();
        return true;
    }

    public void StopListening()
    {
        _changed = null;
        _failed = null;
        _manager?.StopUpdatingLocation();
    }

    private static Location Convert(CLLocation location) => new(location.Coordinate.Latitude, location.Coordinate.Longitude,
        new DateTimeOffset(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(location.Timestamp.SecondsSinceReferenceDate)))
    {
        Altitude = location.VerticalAccuracy >= 0 ? location.Altitude : null,
        Accuracy = location.HorizontalAccuracy >= 0 ? location.HorizontalAccuracy : null,
        VerticalAccuracy = location.VerticalAccuracy >= 0 ? location.VerticalAccuracy : null,
        Speed = location.Speed >= 0 ? location.Speed : null,
        Course = location.Course >= 0 ? location.Course : null,
        IsFromMockProvider = OperatingSystem.IsIOSVersionAtLeast(15) && location.SourceInformation?.IsSimulatedBySoftware == true,
    };

    private void OnLocations(CLLocation[] locations)
    {
        if (locations.Length == 0)
        {
            return;
        }

        Location location = Convert(locations[^1]);
        foreach (TaskCompletionSource<Location?> pending in _pending.ToArray())
        {
            pending.TrySetResult(location);
        }

        _changed?.Invoke(location);
    }

    private void OnFailed(NSError error)
    {
        // kCLErrorLocationUnknown: still trying.
        if (error.Code == (int)CLError.LocationUnknown && _changed is not null)
        {
            return;
        }

        IosDevice.Log($"Location: {error.LocalizedDescription}");
        foreach (TaskCompletionSource<Location?> pending in _pending.ToArray())
        {
            pending.TrySetResult(null);
        }

        _failed?.Invoke(error.LocalizedDescription);
    }

    private void OnAuthorizationChanged()
    {
        if (Manager.AuthorizationStatus == CLAuthorizationStatus.NotDetermined)
        {
            return;
        }

        foreach (TaskCompletionSource<bool> answered in _authorization.ToArray())
        {
            answered.TrySetResult(true);
        }

        _authorization.Clear();
    }

    private sealed class LocationDelegate : CLLocationManagerDelegate
    {
        private readonly IosGeolocation _owner;

        internal LocationDelegate(IosGeolocation owner) => _owner = owner;

        public override void LocationsUpdated(CLLocationManager manager, CLLocation[] locations) => _owner.OnLocations(locations);

        public override void Failed(CLLocationManager manager, NSError error) => _owner.OnFailed(error);

        public override void DidChangeAuthorization(CLLocationManager manager) => _owner.OnAuthorizationChanged();
    }
}
