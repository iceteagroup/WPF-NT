// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using ALocation = Android.Locations.Location;
using ALocationManager = Android.Locations.LocationManager;
using ALooper = Android.OS.Looper;

namespace WpfNt.Platform.Android;

/// <summary>
///  Location with <c>LocationManager</c> (GPS for High/Best accuracy, else the network provider, then any enabled
///  provider): no Google Play Services dependency. The callbacks run on the Android main thread.
/// </summary>
internal sealed class AndroidGeolocation : IPlatformGeolocation
{
    private readonly AndroidDevice _device;
    private Listener? _listener;

    internal AndroidGeolocation(AndroidDevice device) => _device = device;

    private ALocationManager? Manager => _device.Context.GetSystemService(global::Android.Content.Context.LocationService) as ALocationManager;

    internal static Location Convert(ALocation location)
    {
        Location result = new(location.Latitude, location.Longitude, DateTimeOffset.FromUnixTimeMilliseconds(location.Time))
        {
            Altitude = location.HasAltitude ? location.Altitude : null,
            Accuracy = location.HasAccuracy ? location.Accuracy : null,
            Speed = location.HasSpeed ? location.Speed : null,
            Course = location.HasBearing ? location.Bearing : null,
        };
        if (AndroidDevice.SdkInt >= 26 && location.HasVerticalAccuracy)
        {
            result.VerticalAccuracy = location.VerticalAccuracyMeters;
        }

#pragma warning disable CS0618 // IsFromMockProvider: deprecated on API 31 (IsMock), the only one before.
        result.IsFromMockProvider = AndroidDevice.SdkInt >= 31 ? location.Mock : location.IsFromMockProvider;
#pragma warning restore CS0618
        return result;
    }

    /// <summary>The enabled providers to use for <paramref name="accuracy"/>, best first.</summary>
    private List<string> Providers(GeolocationAccuracy accuracy)
    {
        ALocationManager? manager = Manager;
        if (manager is null)
        {
            return [];
        }

        IEnumerable<string> order = accuracy is GeolocationAccuracy.High or GeolocationAccuracy.Best
            ? [ALocationManager.GpsProvider, ALocationManager.NetworkProvider]
            : [ALocationManager.NetworkProvider, ALocationManager.GpsProvider];
        List<string> enabled = [.. order.Where(p => SafeEnabled(manager, p))];
        return enabled;
    }

    private static bool SafeEnabled(ALocationManager manager, string provider)
    {
        try
        {
            return manager.IsProviderEnabled(provider);
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    public Location? GetLastKnownLocation()
    {
        ALocationManager? manager = Manager;
        if (manager is null)
        {
            return null;
        }

        ALocation? best = null;
        foreach (string provider in new[] { ALocationManager.GpsProvider, ALocationManager.NetworkProvider, ALocationManager.PassiveProvider })
        {
            try
            {
                if (manager.GetLastKnownLocation(provider) is { } location && (best is null || location.Time > best.Time))
                {
                    best = location;
                }
            }
            catch (Java.Lang.Exception)
            {
                // Not allowed or no such provider.
            }
        }

        return best is null ? null : Convert(best);
    }

    public Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
    {
        TaskCompletionSource<Location?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> providers = Providers(request.DesiredAccuracy);
        if (providers.Count == 0 || Manager is not { } manager)
        {
            AndroidDevice.Log("Geolocation: no location provider is enabled");
            return Task.FromResult<Location?>(null);
        }

        List<Listener> listeners = [];
        CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(request.Timeout);

        void Finish(Location? location)
        {
            if (completion.TrySetResult(location))
            {
                _device.RunOnMainThread(() =>
                {
                    foreach (Listener listener in listeners)
                    {
                        manager.RemoveUpdates(listener);
                    }
                });
                timeout.Dispose();
            }
        }

        timeout.Token.Register(() => Finish(null));
        _device.RunOnMainThread(() =>
        {
            foreach (string provider in providers)
            {
                try
                {
                    Listener listener = new(location => Finish(Convert(location)), _ => { });
                    listeners.Add(listener);
                    manager.RequestLocationUpdates(provider, 0, 0f, listener, ALooper.MainLooper);
                }
                catch (Java.Lang.Exception ex)
                {
                    AndroidDevice.Log($"Geolocation: {provider}: {ex.Message}");
                }
            }

            if (listeners.Count == 0)
            {
                Finish(null);
            }
        });
        return completion.Task;
    }

    public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed)
    {
        StopListening();
        List<string> providers = Providers(request.DesiredAccuracy);
        if (providers.Count == 0 || Manager is not { } manager)
        {
            return false;
        }

        Listener listener = new(location => changed(Convert(location)), provider => failed($"The {provider} location provider was disabled."));
        _listener = listener;
        long minimumTime = (long)Math.Max(0, request.MinimumTime.TotalMilliseconds);
        string provider = providers[0];
        _device.RunOnMainThread(() =>
        {
            try
            {
                manager.RequestLocationUpdates(provider, minimumTime, 0f, listener, ALooper.MainLooper);
            }
            catch (Java.Lang.Exception ex)
            {
                failed(ex.Message ?? "Location updates are not allowed.");
            }
        });
        return true;
    }

    public void StopListening()
    {
        if (_listener is { } listener && Manager is { } manager)
        {
            _listener = null;
            _device.RunOnMainThread(() => manager.RemoveUpdates(listener));
        }
    }

    private sealed class Listener : Java.Lang.Object, global::Android.Locations.ILocationListener
    {
        private readonly Action<ALocation> _changed;
        private readonly Action<string> _disabled;

        internal Listener(Action<ALocation> changed, Action<string> disabled)
        {
            _changed = changed;
            _disabled = disabled;
        }

        public void OnLocationChanged(ALocation location) => _changed(location);

        public void OnProviderDisabled(string provider) => _disabled(provider);

        public void OnProviderEnabled(string provider)
        {
        }

        public void OnStatusChanged(string? provider, [global::Android.Runtime.GeneratedEnum] global::Android.Locations.Availability status, global::Android.OS.Bundle? extras)
        {
        }
    }
}
