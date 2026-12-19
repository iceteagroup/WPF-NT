// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform;

/// <summary>
///  The motion and environment sensors. See <c>Device.Accelerometer</c>, <c>Device.Gyroscope</c>,
///  <c>Device.Magnetometer</c>, <c>Device.Compass</c>, <c>Device.Barometer</c> and <c>Device.OrientationSensor</c>.
/// </summary>
public interface IPlatformSensors
{
    /// <summary>Whether the device has the sensor.</summary>
    bool IsSupported(SensorType sensor);

    /// <summary>
    ///  Starts reporting the readings of <paramref name="sensor"/> to <paramref name="changed"/> (any thread; at most one
    ///  listener per sensor: a second start replaces the first). Returns whether the sensor started.
    /// </summary>
    bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed);

    /// <summary>Stops reporting the readings of <paramref name="sensor"/>.</summary>
    void Stop(SensorType sensor);
}

/// <summary>The flashlight (the torch of the camera). See <c>Device.Flashlight</c>.</summary>
public interface IPlatformFlashlight
{
    /// <summary>Gets whether the device has a flashlight.</summary>
    bool IsSupported { get; }

    /// <summary>Gets whether the flashlight is on.</summary>
    bool IsOn { get; }

    /// <summary>Turns the flashlight on or off. Returns whether it could.</summary>
    bool Switch(bool on);
}

/// <summary>
///  Geocoding: addresses to locations and back. See <c>Device.Geocoding</c>. An application can set its own (an online
///  service) with <c>Device.Geocoding.Provider</c>.
/// </summary>
public interface IPlatformGeocoding
{
    /// <summary>The locations of an address (empty when none is found).</summary>
    Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken);

    /// <summary>The addresses at a location (empty when none is found).</summary>
    Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken);
}

/// <summary>The shortcuts of the application on the home screen. See <c>Device.AppShortcuts</c>.</summary>
public interface IPlatformAppShortcuts
{
    /// <summary>Gets whether the platform has shortcuts (Android 7.1+, iOS).</summary>
    bool IsSupported { get; }

    /// <summary>The shortcuts that the application set.</summary>
    IReadOnlyList<AppShortcut> Get();

    /// <summary>Replaces the shortcuts of the application (the platform shows the first few: four on most). Returns whether it could.</summary>
    bool Set(IReadOnlyList<AppShortcut> shortcuts);
}
