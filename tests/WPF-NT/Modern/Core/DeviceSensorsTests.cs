// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Numerics;
using WpfNt.Devices;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The motion and environment sensors, the flashlight and geocoding with the fakes of <see cref="HeadlessDevice"/>
/// (WinForms-NT's DeviceSensorsTests): readings on the UI thread (the latest one when they come faster), shakes, the
/// compass filter, start and stop; the desktop without a platform device.
/// </summary>
public sealed class DeviceSensorsTests : DeviceTest
{
    [Test]
    public void WithoutPlatformDevice_SensorsFlashlightAndGeocodingAreUnsupported() => WithDevice(none =>
    {
        True(!Device.Accelerometer.IsSupported && !Device.Gyroscope.IsSupported && !Device.Magnetometer.IsSupported, "no motion sensors");
        True(!Device.Compass.IsSupported && !Device.Barometer.IsSupported && !Device.OrientationSensor.IsSupported, "no compass, barometer, orientation");
        Throws<PlatformNotSupportedException>(() => Device.Accelerometer.Start());
        True(!Device.Accelerometer.IsMonitoring, "not monitoring");
        Device.Accelerometer.Stop();

        True(!Device.Flashlight.IsSupported && !Device.Flashlight.IsOn, "no flashlight");
        Throws<PlatformNotSupportedException>(() => Device.Flashlight.TurnOn());

        True(!Device.Geocoding.IsSupported, "no geocoding");
        Throws<PlatformNotSupportedException>(() => _ = Device.Geocoding.GetLocationsAsync("Rome"));
    }, device: false);

    [Test]
    public void Accelerometer_RaisesReadingsOnTheUIThread() => WithDevice(device =>
    {
        List<AccelerometerReading> readings = [];
        Thread raisedOn = null;
        Device.Accelerometer.ReadingChanged += (s, e) =>
        {
            readings.Add(e.Reading);
            raisedOn = Thread.CurrentThread;
        };

        Device.Accelerometer.Start(SensorSpeed.Game);
        True(Device.Accelerometer.IsMonitoring, "monitoring");
        Equal(SensorSpeed.Game, device.Sensors.Started[SensorType.Accelerometer]);

        // Reported from another thread, as the platform does.
        Task.Run(() => device.Sensors.Report(SensorType.Accelerometer, new Vector4(0, 0, 1, 0))).Wait();
        Equal(0, readings.Count);
        Pump();
        Equal(1, readings.Count);
        Equal(new Vector3(0, 0, 1), readings[0].Acceleration);
        Equal(Thread.CurrentThread, raisedOn);
        Equal(readings[0], Device.Accelerometer.LastReading.Value);

        Device.Accelerometer.Stop();
        True(!Device.Accelerometer.IsMonitoring && !device.Sensors.Started.ContainsKey(SensorType.Accelerometer), "stopped");
        True(!device.Sensors.Report(SensorType.Accelerometer, new Vector4(1, 0, 0, 0)), "no listener");
        Pump();
        Equal(1, readings.Count);
    });

    [Test]
    public void Readings_FasterThanTheUIThread_RaiseTheLatest() => WithDevice(device =>
    {
        List<double> pressures = [];
        Device.Barometer.ReadingChanged += (s, e) => pressures.Add(e.Reading.PressureInHectopascals);
        Device.Barometer.Start(SensorSpeed.Fastest);
        for (int i = 1; i <= 5; i++)
        {
            device.Sensors.Report(SensorType.Barometer, new Vector4(1000 + i, 0, 0, 0));
        }

        Pump();
        Sequence([1005.0], pressures);
        device.Sensors.Report(SensorType.Barometer, new Vector4(990, 0, 0, 0));
        Pump();
        Sequence([1005.0, 990.0], pressures);
    });

    [Test]
    public void Stop_DropsTheReadingsAlreadyQueued() => WithDevice(device =>
    {
        int raised = 0;
        Device.Gyroscope.ReadingChanged += (s, e) => raised++;
        Device.Gyroscope.Start();
        device.Sensors.Report(SensorType.Gyroscope, new Vector4(1, 2, 3, 0));
        Device.Gyroscope.Stop();
        Pump();
        Equal(0, raised);

        // Started again: the readings flow again.
        Device.Gyroscope.Start();
        device.Sensors.Report(SensorType.Gyroscope, new Vector4(1, 2, 3, 0));
        Pump();
        Equal(1, raised);
        Equal(new Vector3(1, 2, 3), Device.Gyroscope.LastReading.Value.AngularVelocity);
    });

    [Test]
    public void Sensors_ConvertTheirReadings() => WithDevice(device =>
    {
        Device.Magnetometer.Start();
        Device.OrientationSensor.Start();
        Device.Compass.Start();
        device.Sensors.Report(SensorType.Magnetometer, new Vector4(10, 20, 30, 0));
        device.Sensors.Report(SensorType.OrientationSensor, new Vector4(0, 0, 0, 1));
        device.Sensors.Report(SensorType.Compass, new Vector4(90, 0, 0, 0));
        Pump();
        Equal(new Vector3(10, 20, 30), Device.Magnetometer.LastReading.Value.MagneticField);
        Equal(Quaternion.Identity, Device.OrientationSensor.LastReading.Value.Orientation);
        Equal(90.0, Device.Compass.LastReading.Value.HeadingMagneticNorth);
    });

    [Test]
    public void Compass_LowPassFilter_AveragesTheDirections() => WithDevice(device =>
    {
        Device.Compass.Start(SensorSpeed.UI, applyLowPassFilter: true);

        // 350° and 10°: the mean direction is north, not 180°.
        device.Sensors.Report(SensorType.Compass, new Vector4(350, 0, 0, 0));
        device.Sensors.Report(SensorType.Compass, new Vector4(10, 0, 0, 0));
        Pump();
        double heading = Device.Compass.LastReading.Value.HeadingMagneticNorth;
        True(heading < 0.001 || heading > 359.999, $"north, not {heading}");
    });

    [Test]
    public void Accelerometer_ShakeDetected() => WithDevice(device =>
    {
        int shakes = 0;
        Device.Accelerometer.ShakeDetected += (s, e) => shakes++;
        Device.Accelerometer.Start(SensorSpeed.Game);
        DateTimeOffset start = DateTimeOffset.UtcNow;

        // Resting: gravity only.
        for (int i = 0; i < 20; i++)
        {
            device.Sensors.Report(SensorType.Accelerometer, new Vector4(0, 0, 1, 0), start.AddMilliseconds(i * 20));
        }

        Pump();
        Equal(0, shakes);

        // Shaken: more than 2 g for 600 ms (one shake: the detector starts again after it).
        for (int i = 0; i < 30; i++)
        {
            device.Sensors.Report(SensorType.Accelerometer, new Vector4(i % 2 == 0 ? 2 : -2, 0, 1, 0), start.AddMilliseconds(400 + i * 20));
        }

        Pump();
        Equal(1, shakes);
    });

    [Test]
    public void UnsupportedSensor_ThrowsOnStart() => WithDevice(device =>
    {
        device.Sensors.Supported.Remove(SensorType.Barometer);
        True(!Device.Barometer.IsSupported, "no barometer");
        Throws<PlatformNotSupportedException>(() => Device.Barometer.Start());
        True(Device.Accelerometer.IsSupported, "an accelerometer");
    });

    [Test]
    public void Flashlight_TurnsOnAndOff() => WithDevice(device =>
    {
        True(Device.Flashlight.IsSupported && !Device.Flashlight.IsOn, "off");
        True(Device.Flashlight.TurnOn(), "turned on");
        True(Device.Flashlight.IsOn && device.Flashlight.IsOn, "on");
        True(Run(Device.Flashlight.TurnOffAsync()), "turned off");
        True(!Device.Flashlight.IsOn, "off again");
        Equal(2, device.Flashlight.Switches);

        device.Flashlight.IsSupported = false;
        True(!Device.Flashlight.IsSupported && !Device.Flashlight.TurnOn(), "no torch");
    });

    [Test]
    public void Geocoding_FindsLocationsAndAddresses_OnTheUIThread() => WithDevice(device =>
    {
        device.Geocoding.Places.Add(new Placemark { Location = new Location(41.9028, 12.4964), Locality = "Rome", CountryName = "Italy", CountryCode = "IT" });
        device.Geocoding.Places.Add(new Placemark { Location = new Location(45.4642, 9.19), Locality = "Milan", CountryName = "Italy", CountryCode = "IT" });
        True(Device.Geocoding.IsSupported, "geocoding");

        Task<IReadOnlyList<Location>> task = Device.Geocoding.GetLocationsAsync("rome");
        Thread completedOn = null;
        task.ContinueWith(_ => completedOn = Thread.CurrentThread, TaskContinuationOptions.ExecuteSynchronously);
        IReadOnlyList<Location> rome = Run(task);
        Equal(1, rome.Count);
        Equal(41.9028, rome[0].Latitude);
        Equal(Thread.CurrentThread, completedOn);

        IReadOnlyList<Placemark> milan = Run(Device.Geocoding.GetPlacemarksAsync(new Location(45.4642, 9.19)));
        Equal("Milan", milan.Single().Locality);
        Equal(0, Run(Device.Geocoding.GetPlacemarksAsync(0, 0)).Count);
        Equal(0, Run(Device.Geocoding.GetLocationsAsync("Atlantis")).Count);
    });

    [Test]
    public void Geocoding_Provider_ReplacesThePlatforms() => WithDevice(device =>
    {
        HeadlessGeocoding service = new();
        service.Places.Add(new Placemark { Location = new Location(1, 2), Locality = "Service" });
        Device.Geocoding.Provider = service;
        Equal("Service", Run(Device.Geocoding.GetPlacemarksAsync(1, 2)).Single().Locality);

        Device.Geocoding.Provider = null;
        Equal(device.Geocoding, Device.Geocoding.Provider);
        Equal(0, Run(Device.Geocoding.GetPlacemarksAsync(1, 2)).Count);
    });

    [Test]
    public void Geocoding_ProviderOnADesktop() => WithDevice(none =>
    {
        HeadlessGeocoding service = new();
        service.Places.Add(new Placemark { Location = new Location(1, 2), Locality = "Web" });
        Device.Geocoding.Provider = service;
        True(Device.Geocoding.IsSupported, "the application's service");
        Equal("Web", Run(Device.Geocoding.GetPlacemarksAsync(1, 2)).Single().Locality);
    }, device: false);

    [Test]
    public void AppShortcuts_SetGetAndActivate() => WithDevice(device =>
    {
        True(Device.AppShortcuts.IsSupported, "shortcuts");
        True(Device.AppShortcuts.Set(new AppShortcut("new", "New order", icon: "add"), new AppShortcut("search", "Search", "Find a customer")), "set");
        Sequence(["new: New order", "search: Search"], Device.AppShortcuts.Get().Select(s => s.ToString()));
        Equal("Find a customer", Run(Device.AppShortcuts.GetAsync())[1].Subtitle);
        Throws<ArgumentException>(() => Device.AppShortcuts.Set(new AppShortcut("a", "A"), new AppShortcut("a", "B")));

        List<string> activated = [];
        Device.AppShortcuts.Activated += (s, e) => activated.Add($"{e.Id} {e.Launched}");
        device.AppShortcuts.Activate("search");
        Pump();
        Sequence(["search False"], activated);
        Equal(null, Device.AppShortcuts.LaunchId);

        True(Device.AppShortcuts.Clear(), "cleared");
        Equal(0, Device.AppShortcuts.Get().Count);
    });

    [Test]
    public void AppShortcuts_TheLaunchShortcut_IsRaisedToTheFirstHandler() => WithDevice(device =>
    {
        // Picked before the application used Device (the shortcut that started it).
        device.AppShortcuts.Activate("new", launched: true);
        Pump();
        Equal("new", Device.AppShortcuts.LaunchId);

        List<string> activated = [];
        Device.AppShortcuts.Activated += (s, e) => activated.Add(e.Id);
        Pump();
        Sequence(["new"], activated);
    });

    [Test]
    public void AppShortcuts_WithoutPlatformDevice_AreUnsupported() => WithDevice(none =>
    {
        True(!Device.AppShortcuts.IsSupported, "no shortcuts");
        Throws<PlatformNotSupportedException>(() => Device.AppShortcuts.Get());
        Throws<PlatformNotSupportedException>(() => Device.AppShortcuts.Set(new AppShortcut("a", "A")));
    }, device: false);
}
