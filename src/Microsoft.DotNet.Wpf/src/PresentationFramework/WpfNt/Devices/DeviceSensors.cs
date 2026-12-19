// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
///  A motion or environment sensor of the device (<see cref="Device.Accelerometer"/>, <see cref="Device.Gyroscope"/>,
///  <see cref="Device.Magnetometer"/>, <see cref="Device.Compass"/>, <see cref="Device.Barometer"/>,
///  <see cref="Device.OrientationSensor"/>), with the members of MAUI Essentials' sensors. Android:
///  <c>SensorManager</c>; iOS: Core Motion (the compass: Core Location's heading); a web page: the
///  <c>devicemotion</c> and <c>deviceorientation</c> events. Not supported on desktop.
/// </summary>
/// <remarks>
///  <see cref="ReadingChanged"/> is raised on the UI thread. When the sensor reports faster than the UI thread handles the
///  readings, the readings in between are skipped: the handler always receives the latest one.
/// </remarks>
/// <typeparam name="TReading">The reading type.</typeparam>
[CLSCompliant(false)]
public class DeviceSensor<TReading>
    where TReading : struct
{
    private readonly SensorType _type;
    private readonly Func<SensorSample, TReading> _convert;
    private readonly object _lock = new();
    private bool _monitoring;
    private bool _posted;
    private TReading _latest;
    private TReading? _last;
    private int _generation;

    internal DeviceSensor(SensorType type, Func<SensorSample, TReading> convert)
    {
        _type = type;
        _convert = convert;
    }

    private static IPlatformSensors? Native => Device.Native?.Sensors;

    /// <summary>Gets the sensor.</summary>
    public SensorType Type => _type;

    /// <summary>Gets whether the device has the sensor.</summary>
    public bool IsSupported => Native?.IsSupported(_type) ?? false;

    /// <summary>Gets whether the sensor is started (<see cref="Start"/>).</summary>
    public bool IsMonitoring => _monitoring;

    /// <summary>Gets the last reading raised by <see cref="ReadingChanged"/>, or <see langword="null"/>.</summary>
    public TReading? LastReading => _last;

    /// <summary>Raised on the UI thread with the readings of the sensor while it is started.</summary>
    public event EventHandler<SensorReadingChangedEventArgs<TReading>>? ReadingChanged;

    /// <summary>
    ///  Starts the sensor: <see cref="ReadingChanged"/> is raised with its readings until <see cref="Stop"/>. Starting a
    ///  started sensor changes its speed.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The device does not have the sensor (<see cref="IsSupported"/>).</exception>
    public void Start(SensorSpeed speed = SensorSpeed.Default)
    {
        if (Native is not { } native || !native.IsSupported(_type))
        {
            throw Device.NotSupported(_type.ToString());
        }

        int generation;
        lock (_lock)
        {
            generation = ++_generation;
            _posted = false;
        }

        OnStarting();
        _monitoring = native.Start(_type, speed, sample => Received(sample, generation));
        if (!_monitoring)
        {
            throw Device.NotSupported(_type.ToString());
        }
    }

    /// <summary>Stops the sensor.</summary>
    public void Stop()
    {
        if (!_monitoring)
        {
            return;
        }

        _monitoring = false;
        lock (_lock)
        {
            _generation++;
        }

        Native?.Stop(_type);
    }

    /// <summary>Called on the thread of the platform with each reading, before it is raised on the UI thread.</summary>
    private protected virtual TReading OnReading(TReading reading) => reading;

    /// <summary>Called when the sensor starts.</summary>
    private protected virtual void OnStarting()
    {
    }

    private void Received(SensorSample sample, int generation)
    {
        TReading reading = OnReading(_convert(sample));
        lock (_lock)
        {
            if (generation != _generation)
            {
                return;
            }

            _latest = reading;
            if (_posted)
            {
                return;
            }

            _posted = true;
        }

        Device.Post(() => Raise(generation));
    }

    private void Raise(int generation)
    {
        TReading reading;
        lock (_lock)
        {
            if (generation != _generation)
            {
                return;
            }

            _posted = false;
            reading = _latest;
        }

        _last = reading;
        ReadingChanged?.Invoke(this, new SensorReadingChangedEventArgs<TReading>(reading));
    }
}

/// <summary>
///  The accelerometer (<see cref="Device.Accelerometer"/>): the acceleration of the device in g, gravity included, and
///  shakes (<see cref="ShakeDetected"/>, as MAUI Essentials detects them).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceAccelerometer : DeviceSensor<AccelerometerReading>
{
    // A shake (MAUI Essentials' detector): in a window of 0.25 to 0.5 s with at least 4 readings, three quarters of the
    // readings accelerate by more than 13 m/s².
    private const double ShakeThreshold = 13.0 / 9.80665;
    private static readonly TimeSpan s_maxWindow = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_minWindow = TimeSpan.FromMilliseconds(250);
    private readonly Queue<(DateTimeOffset Time, bool Accelerating)> _samples = new();
    private int _accelerating;

    internal DeviceAccelerometer()
        : base(SensorType.Accelerometer, static s => new AccelerometerReading(new Vector3(s.Values.X, s.Values.Y, s.Values.Z), s.Timestamp))
    {
    }

    /// <summary>Raised on the UI thread when the user shakes the device (while the accelerometer is started).</summary>
    public event EventHandler? ShakeDetected;

    private protected override void OnStarting()
    {
        lock (_samples)
        {
            _samples.Clear();
            _accelerating = 0;
        }
    }

    private protected override AccelerometerReading OnReading(AccelerometerReading reading)
    {
        bool shake = false;
        lock (_samples)
        {
            bool accelerating = reading.Acceleration.Length() > ShakeThreshold;
            _samples.Enqueue((reading.Timestamp, accelerating));
            _accelerating += accelerating ? 1 : 0;
            while (_samples.Count > 0 && reading.Timestamp - _samples.Peek().Time > s_maxWindow)
            {
                _accelerating -= _samples.Dequeue().Accelerating ? 1 : 0;
            }

            int count = _samples.Count;
            if (count >= 4 && reading.Timestamp - _samples.Peek().Time >= s_minWindow && _accelerating >= (count >> 1) + (count >> 2))
            {
                _samples.Clear();
                _accelerating = 0;
                shake = true;
            }
        }

        if (shake)
        {
            Device.Post(() =>
            {
                if (IsMonitoring)
                {
                    ShakeDetected?.Invoke(this, EventArgs.Empty);
                }
            });
        }

        return reading;
    }
}

/// <summary>
///  The compass (<see cref="Device.Compass"/>): the heading of the device from the magnetic north. Android: the
///  accelerometer and the magnetometer; iOS: Core Location's heading.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceCompass : DeviceSensor<CompassReading>
{
    // The low-pass filter of MAUI Essentials: the mean direction of the last 10 headings.
    private const int FilterLength = 10;
    private readonly Queue<(double Sin, double Cos)> _filter = new();
    private double _sin;
    private double _cos;
    private bool _applyLowPassFilter;

    internal DeviceCompass()
        : base(SensorType.Compass, static s => new CompassReading(s.Values.X, s.Timestamp))
    {
    }

    /// <summary>
    ///  Starts the compass; with <paramref name="applyLowPassFilter"/>, each heading is the mean of the last ones, which
    ///  steadies a needle.
    /// </summary>
    public void Start(SensorSpeed speed, bool applyLowPassFilter)
    {
        _applyLowPassFilter = applyLowPassFilter;
        Start(speed);
    }

    private protected override void OnStarting()
    {
        lock (_filter)
        {
            _filter.Clear();
            _sin = _cos = 0;
        }
    }

    private protected override CompassReading OnReading(CompassReading reading)
    {
        if (!_applyLowPassFilter)
        {
            return reading;
        }

        lock (_filter)
        {
            double radians = reading.HeadingMagneticNorth * Math.PI / 180;
            (double sin, double cos) = Math.SinCos(radians);
            _filter.Enqueue((sin, cos));
            _sin += sin;
            _cos += cos;
            if (_filter.Count > FilterLength)
            {
                (double oldSin, double oldCos) = _filter.Dequeue();
                _sin -= oldSin;
                _cos -= oldCos;
            }

            double heading = (Math.Atan2(_sin, _cos) * 180 / Math.PI + 360) % 360;
            return reading with { HeadingMagneticNorth = heading };
        }
    }
}

/// <summary>
///  The flashlight (<see cref="Device.Flashlight"/>): the torch of the camera. Android: <c>CameraManager.setTorchMode</c>
///  (no permission); iOS: the torch of <c>AVCaptureDevice</c>. Not supported on desktop or in a web page.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceFlashlight
{
    internal DeviceFlashlight()
    {
    }

    private static IPlatformFlashlight Native => Device.Native?.Flashlight ?? throw Device.NotSupported(nameof(Device.Flashlight));

    /// <summary>Gets whether the device has a flashlight.</summary>
    public bool IsSupported => Device.Native?.Flashlight?.IsSupported ?? false;

    /// <summary>Gets whether the flashlight is on.</summary>
    public bool IsOn => Device.Native?.Flashlight?.IsOn ?? false;

    /// <summary>Turns the flashlight on. Returns whether it could.</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no flashlight module.</exception>
    public bool TurnOn() => Native.Switch(true);

    /// <summary>Turns the flashlight off. Returns whether it could.</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no flashlight module.</exception>
    public bool TurnOff() => Native.Switch(false);

    /// <summary>The same as <see cref="TurnOn"/> (MAUI Essentials' name).</summary>
    public Task<bool> TurnOnAsync() => Task.FromResult(TurnOn());

    /// <summary>The same as <see cref="TurnOff"/> (MAUI Essentials' name).</summary>
    public Task<bool> TurnOffAsync() => Task.FromResult(TurnOff());
}

/// <summary>
///  Geocoding (<see cref="Device.Geocoding"/>): the locations of an address and the addresses at a location. Android:
///  <c>Geocoder</c> (needs a geocoding service on the device, as Google's); iOS: <c>CLGeocoder</c> (online). Elsewhere,
///  the application can set its own service (<see cref="Provider"/>), for example one over a web API.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceGeocoding
{
    private IPlatformGeocoding? _provider;
    private bool _providerSet;

    internal DeviceGeocoding()
    {
    }

    /// <summary>
    ///  Gets or sets the geocoding service: by default the platform's (<see langword="null"/> where there is none); an
    ///  application can set its own. Setting <see langword="null"/> restores the platform's.
    /// </summary>
    public IPlatformGeocoding? Provider
    {
        get => _providerSet ? _provider : Device.Native?.Geocoding;
        set
        {
            _provider = value;
            _providerSet = value is not null;
        }
    }

    private IPlatformGeocoding Native => Provider ?? throw Device.NotSupported(nameof(Device.Geocoding));

    /// <summary>Gets whether a geocoding service is available (<see cref="Provider"/>).</summary>
    public bool IsSupported => Provider is not null;

    /// <summary>
    ///  The locations of <paramref name="address"/>, best first. Completes on the UI thread; empty when none is found or
    ///  on cancellation.
    /// </summary>
    public Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return DeviceTasks.OnUIThread(Native.GetLocationsAsync(address, cancellationToken), []);
    }

    /// <summary>
    ///  The addresses at a location, best first. Completes on the UI thread; empty when none is found or on cancellation.
    /// </summary>
    public Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
        => DeviceTasks.OnUIThread(Native.GetPlacemarksAsync(latitude, longitude, cancellationToken), []);

    /// <summary>The addresses at <paramref name="location"/>. See <see cref="GetPlacemarksAsync(double, double, CancellationToken)"/>.</summary>
    public Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(Location location, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        return GetPlacemarksAsync(location.Latitude, location.Longitude, cancellationToken);
    }

    /// <summary>Like <see cref="GetLocationsAsync"/>, waiting in a modal loop.</summary>
    public IReadOnlyList<Location> GetLocations(string address) => DeviceTasks.Wait(GetLocationsAsync(address));

    /// <summary>Like <see cref="GetPlacemarksAsync(double, double, CancellationToken)"/>, waiting in a modal loop.</summary>
    public IReadOnlyList<Placemark> GetPlacemarks(double latitude, double longitude) => DeviceTasks.Wait(GetPlacemarksAsync(latitude, longitude));
}

/// <summary>
///  The shortcuts of the application on the home screen (<see cref="Device.AppShortcuts"/>; MAUI Essentials'
///  <c>AppActions</c>): the actions in the menu of its icon. Android 7.1+: <c>ShortcutManager</c>'s dynamic shortcuts;
///  iOS: <c>UIApplication.shortcutItems</c>. Not supported on desktop or in a web page.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceAppShortcuts
{
    private readonly List<AppShortcutActivatedEventArgs> _pending = [];
    private EventHandler<AppShortcutActivatedEventArgs>? _activated;

    internal DeviceAppShortcuts()
    {
    }

    private static IPlatformAppShortcuts Native => Device.Native?.AppShortcuts is { IsSupported: true } native ? native : throw Device.NotSupported(nameof(Device.AppShortcuts));

    /// <summary>Gets whether the platform has shortcuts.</summary>
    public bool IsSupported => Device.Native?.AppShortcuts?.IsSupported ?? false;

    /// <summary>Gets the identifier of the shortcut that started the application, or <see langword="null"/>.</summary>
    public string? LaunchId { get; private set; }

    /// <summary>
    ///  Raised on the UI thread when the user picks a shortcut. A shortcut picked before the application handles the event
    ///  (the one that started it) is raised to the first handler.
    /// </summary>
    public event EventHandler<AppShortcutActivatedEventArgs>? Activated
    {
        add
        {
            bool first = _activated is null;
            _activated += value;
            if (first && _pending.Count > 0)
            {
                AppShortcutActivatedEventArgs[] pending = [.. _pending];
                _pending.Clear();
                Device.Post(() =>
                {
                    foreach (AppShortcutActivatedEventArgs e in pending)
                    {
                        OnActivated(e);
                    }
                });
            }
        }

        remove => _activated -= value;
    }

    /// <summary>The shortcuts of the application.</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no shortcuts (<see cref="IsSupported"/>).</exception>
    public IReadOnlyList<AppShortcut> Get() => Native.Get();

    /// <summary>Replaces the shortcuts of the application. Returns whether it could.</summary>
    /// <exception cref="PlatformNotSupportedException">The platform has no shortcuts (<see cref="IsSupported"/>).</exception>
    public bool Set(IEnumerable<AppShortcut> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        AppShortcut[] list = [.. shortcuts];
        if (list.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != list.Length)
        {
            throw new ArgumentException("The identifiers of the shortcuts must be different.", nameof(shortcuts));
        }

        return Native.Set(list);
    }

    /// <summary>Replaces the shortcuts of the application. Returns whether it could.</summary>
    public bool Set(params AppShortcut[] shortcuts) => Set((IEnumerable<AppShortcut>)shortcuts);

    /// <summary>Removes the shortcuts of the application.</summary>
    public bool Clear() => Native.Set([]);

    /// <summary>The same as <see cref="Get"/> (MAUI Essentials' name).</summary>
    public Task<IReadOnlyList<AppShortcut>> GetAsync() => Task.FromResult(Get());

    /// <summary>The same as <see cref="Set(IEnumerable{AppShortcut})"/> (MAUI Essentials' name).</summary>
    public Task<bool> SetAsync(IEnumerable<AppShortcut> shortcuts) => Task.FromResult(Set(shortcuts));

    internal void OnActivated(AppShortcutActivatedEventArgs e)
    {
        if (e.Launched)
        {
            LaunchId ??= e.Id;
        }

        if (_activated is null)
        {
            _pending.Add(e);
            return;
        }

        _activated.Invoke(this, e);
    }
}
