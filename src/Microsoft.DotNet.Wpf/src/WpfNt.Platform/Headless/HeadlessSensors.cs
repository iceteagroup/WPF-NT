// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;

namespace WpfNt.Platform.Headless;

/// <summary>
///  The scriptable fake of <see cref="IPlatformSensors"/> (<see cref="HeadlessDevice"/>): every sensor is supported
///  (<see cref="Supported"/>), and a test reports readings with <see cref="Report"/>.
/// </summary>
public sealed class HeadlessSensors : IPlatformSensors
{
    private readonly Dictionary<SensorType, Action<SensorSample>> _listeners = [];

    /// <summary>Gets the supported sensors (all by default).</summary>
    public HashSet<SensorType> Supported { get; } = [.. Enum.GetValues<SensorType>()];

    /// <summary>Gets the speed each started sensor was started with.</summary>
    public Dictionary<SensorType, SensorSpeed> Started { get; } = [];

    /// <inheritdoc/>
    public bool IsSupported(SensorType sensor) => Supported.Contains(sensor);

    /// <inheritdoc/>
    public bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed)
    {
        if (!Supported.Contains(sensor))
        {
            return false;
        }

        lock (_listeners)
        {
            _listeners[sensor] = changed;
            Started[sensor] = speed;
        }

        return true;
    }

    /// <inheritdoc/>
    public void Stop(SensorType sensor)
    {
        lock (_listeners)
        {
            _listeners.Remove(sensor);
            Started.Remove(sensor);
        }
    }

    /// <summary>Reports a reading of a started sensor (from the calling thread, as a platform does from its own). Returns whether it was started.</summary>
    public bool Report(SensorType sensor, Vector4 values, DateTimeOffset? timestamp = null)
    {
        Action<SensorSample>? listener;
        lock (_listeners)
        {
            _listeners.TryGetValue(sensor, out listener);
        }

        listener?.Invoke(new SensorSample(sensor, values, timestamp ?? DateTimeOffset.UtcNow));
        return listener is not null;
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformFlashlight"/> (<see cref="HeadlessDevice"/>).</summary>
public sealed class HeadlessFlashlight : IPlatformFlashlight
{
    /// <summary>Gets or sets whether the device has a flashlight.</summary>
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc/>
    public bool IsOn { get; private set; }

    /// <summary>Gets the number of times the flashlight was switched.</summary>
    public int Switches { get; private set; }

    /// <inheritdoc/>
    public bool Switch(bool on)
    {
        if (!IsSupported)
        {
            return false;
        }

        Switches++;
        IsOn = on;
        return true;
    }
}

/// <summary>The scriptable fake of <see cref="IPlatformGeocoding"/> (<see cref="HeadlessDevice"/>): a small gazetteer.</summary>
public sealed class HeadlessGeocoding : IPlatformGeocoding
{
    /// <summary>Gets the known places: an address and its location.</summary>
    public List<Placemark> Places { get; } = [];

    /// <inheritdoc/>
    public Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken)
    {
        List<Location> found = [];
        foreach (Placemark place in Places)
        {
            if (place.Location is { } location && place.ToAddress().Contains(address, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(location);
            }
        }

        return Task.Run<IReadOnlyList<Location>>(() => found, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        List<Placemark> found = [];
        foreach (Placemark place in Places)
        {
            if (place.Location is { } location && Location.CalculateDistance(location, new Location(latitude, longitude)) < 1)
            {
                found.Add(place);
            }
        }

        return Task.Run<IReadOnlyList<Placemark>>(() => found, cancellationToken);
    }
}

/// <summary>
///  The scriptable fake of <see cref="IPlatformAppShortcuts"/> (<see cref="HeadlessDevice"/>): keeps the shortcuts;
///  <see cref="Activate"/> picks one as the user would.
/// </summary>
public sealed class HeadlessAppShortcuts : IPlatformAppShortcuts
{
    private List<AppShortcut> _shortcuts = [];

    /// <summary>Gets or sets whether the platform has shortcuts.</summary>
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc/>
    public IReadOnlyList<AppShortcut> Get() => [.. _shortcuts];

    /// <inheritdoc/>
    public bool Set(IReadOnlyList<AppShortcut> shortcuts)
    {
        _shortcuts = [.. shortcuts];
        return true;
    }

    /// <summary>The user picks a shortcut (<paramref name="launched"/>: it starts the application).</summary>
    public void Activate(string id, bool launched = false) => PlatformDeviceEvents.RaiseAppShortcutActivated(id, launched);
}
