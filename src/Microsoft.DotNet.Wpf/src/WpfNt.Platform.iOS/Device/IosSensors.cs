// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AVFoundation;
using CoreLocation;
using CoreMotion;
using Foundation;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  The motion and environment sensors with Core Motion (the accelerometer, gyroscope, magnetometer, the attitude of the
///  device motion, the altimeter's pressure) and Core Location (the compass heading). The readings arrive on a
///  background queue (the compass: on the main thread), with the axes and units of Android: the acceleration in g with
///  the sign of Android (a device lying flat reads +1 on z), the pressure in hectopascals.
///  The barometer needs <c>NSMotionUsageDescription</c> in Info.plist.
/// </summary>
internal sealed class IosSensors : IPlatformSensors
{
    private readonly object _lock = new();
    private readonly HashSet<SensorType> _started = [];
    private CMMotionManager? _motion;
    private CMAltimeter? _altimeter;
    private NSOperationQueue? _queue;
    private CLLocationManager? _heading;

    private CMMotionManager Motion => _motion ??= new CMMotionManager();

    private NSOperationQueue Queue => _queue ??= new NSOperationQueue { Name = "WpfNt.Sensors", MaxConcurrentOperationCount = 1 };

    public bool IsSupported(SensorType sensor) => sensor switch
    {
        SensorType.Accelerometer => Motion.AccelerometerAvailable,
        SensorType.Gyroscope => Motion.GyroAvailable,
        SensorType.Magnetometer => Motion.MagnetometerAvailable,
        SensorType.OrientationSensor => Motion.DeviceMotionAvailable,
        // The altimeter needs the motion usage description (iOS terminates the application without it).
        SensorType.Barometer => CMAltimeter.IsRelativeAltitudeAvailable && IosDevice.HasInfoKey("NSMotionUsageDescription"),
        SensorType.Compass => CLLocationManager.HeadingAvailable,
        _ => false,
    };

    public bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed)
    {
        Stop(sensor);
        if (!IsSupported(sensor))
        {
            return false;
        }

        double interval = speed switch
        {
            SensorSpeed.UI => 1.0 / 16,
            SensorSpeed.Game => 1.0 / 50,
            SensorSpeed.Fastest => 1.0 / 100,
            _ => 1.0 / 5,
        };

        switch (sensor)
        {
            case SensorType.Accelerometer:
                Motion.AccelerometerUpdateInterval = interval;
                Motion.StartAccelerometerUpdates(Queue, (data, error) =>
                {
                    if (data is not null)
                    {
                        CMAcceleration a = data.Acceleration;
                        changed(Sample(sensor, -a.X, -a.Y, -a.Z));
                    }
                });
                break;
            case SensorType.Gyroscope:
                Motion.GyroUpdateInterval = interval;
                Motion.StartGyroUpdates(Queue, (data, error) =>
                {
                    if (data is not null)
                    {
                        CMRotationRate r = data.RotationRate;
                        changed(Sample(sensor, r.x, r.y, r.z));
                    }
                });
                break;
            case SensorType.Magnetometer:
                Motion.MagnetometerUpdateInterval = interval;
                Motion.StartMagnetometerUpdates(Queue, (data, error) =>
                {
                    if (data is not null)
                    {
                        CMMagneticField m = data.MagneticField;
                        changed(Sample(sensor, m.X, m.Y, m.Z));
                    }
                });
                break;
            case SensorType.OrientationSensor:
                Motion.DeviceMotionUpdateInterval = interval;
                Motion.StartDeviceMotionUpdates(CMAttitudeReferenceFrame.XArbitraryCorrectedZVertical, Queue, (data, error) =>
                {
                    if (data?.Attitude is { } attitude)
                    {
                        CMQuaternion q = attitude.Quaternion;
                        changed(new SensorSample(sensor, new Vector4((float)q.x, (float)q.y, (float)q.z, (float)q.w), DateTimeOffset.UtcNow));
                    }
                });
                break;
            case SensorType.Barometer:
                _altimeter ??= new CMAltimeter();
                _altimeter.StartRelativeAltitudeUpdates(Queue, (data, error) =>
                {
                    if (data?.Pressure is { } pressure)
                    {
                        // kPa to hPa.
                        changed(Sample(sensor, pressure.DoubleValue * 10, 0, 0));
                    }
                });
                break;
            case SensorType.Compass:
                _heading ??= new CLLocationManager();
                _heading.HeadingFilter = speed is SensorSpeed.Default ? 5 : 1;
                _heading.Delegate = new HeadingDelegate(changed);
                _heading.StartUpdatingHeading();
                break;
        }

        lock (_lock)
        {
            _started.Add(sensor);
        }

        return true;
    }

    public void Stop(SensorType sensor)
    {
        lock (_lock)
        {
            if (!_started.Remove(sensor))
            {
                return;
            }
        }

        switch (sensor)
        {
            case SensorType.Accelerometer:
                _motion?.StopAccelerometerUpdates();
                break;
            case SensorType.Gyroscope:
                _motion?.StopGyroUpdates();
                break;
            case SensorType.Magnetometer:
                _motion?.StopMagnetometerUpdates();
                break;
            case SensorType.OrientationSensor:
                _motion?.StopDeviceMotionUpdates();
                break;
            case SensorType.Barometer:
                _altimeter?.StopRelativeAltitudeUpdates();
                break;
            case SensorType.Compass:
                _heading?.StopUpdatingHeading();
                break;
        }
    }

    private static SensorSample Sample(SensorType sensor, double x, double y, double z)
        => new(sensor, new Vector4((float)x, (float)y, (float)z, 0), DateTimeOffset.UtcNow);

    private sealed class HeadingDelegate(Action<SensorSample> changed) : CLLocationManagerDelegate
    {
        public override void UpdatedHeading(CLLocationManager manager, CLHeading newHeading)
        {
            if (newHeading.HeadingAccuracy >= 0)
            {
                changed(Sample(SensorType.Compass, newHeading.MagneticHeading, 0, 0));
            }
        }

        public override bool ShouldDisplayHeadingCalibration(CLLocationManager manager) => false;
    }
}

/// <summary>The flashlight with the torch of the default video <c>AVCaptureDevice</c> (no permission).</summary>
internal sealed class IosFlashlight : IPlatformFlashlight
{
    private static AVCaptureDevice? Camera => AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video);

    public bool IsSupported => Camera is { HasTorch: true };

    public bool IsOn => Camera is { HasTorch: true } camera && camera.TorchMode == AVCaptureTorchMode.On;

    public bool Switch(bool on)
    {
        if (Camera is not { HasTorch: true, TorchAvailable: true } camera || !camera.LockForConfiguration(out NSError? _))
        {
            return false;
        }

        try
        {
            camera.TorchMode = on ? AVCaptureTorchMode.On : AVCaptureTorchMode.Off;
            return true;
        }
        finally
        {
            camera.UnlockForConfiguration();
        }
    }
}

/// <summary>Geocoding with <c>CLGeocoder</c> (Apple's online service).</summary>
internal sealed class IosGeocoding : IPlatformGeocoding
{
    public async Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken)
    {
        List<Location> locations = [];
        foreach (CLPlacemark placemark in await LookupAsync(geocoder => geocoder.GeocodeAddressAsync(address), cancellationToken).ConfigureAwait(false))
        {
            if (placemark.Location is { } location)
            {
                locations.Add(new Location(location.Coordinate.Latitude, location.Coordinate.Longitude));
            }
        }

        return locations;
    }

    public async Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        using CLLocation at = new(latitude, longitude);
        List<Placemark> placemarks = [];
        foreach (CLPlacemark placemark in await LookupAsync(geocoder => geocoder.ReverseGeocodeLocationAsync(at), cancellationToken).ConfigureAwait(false))
        {
            placemarks.Add(new Placemark
            {
                Location = placemark.Location is { } location ? new Location(location.Coordinate.Latitude, location.Coordinate.Longitude) : new Location(latitude, longitude),
                FeatureName = placemark.Name,
                Thoroughfare = placemark.Thoroughfare,
                SubThoroughfare = placemark.SubThoroughfare,
                Locality = placemark.Locality,
                SubLocality = placemark.SubLocality,
                AdminArea = placemark.AdministrativeArea,
                SubAdminArea = placemark.SubAdministrativeArea,
                PostalCode = placemark.PostalCode,
                CountryName = placemark.Country,
                CountryCode = placemark.IsoCountryCode,
            });
        }

        return placemarks;
    }

    private static async Task<CLPlacemark[]> LookupAsync(Func<CLGeocoder, Task<CLPlacemark[]>> lookup, CancellationToken cancellationToken)
    {
        using CLGeocoder geocoder = new();
        using CancellationTokenRegistration registration = cancellationToken.Register(geocoder.CancelGeocode);
        try
        {
            return await lookup(geocoder).ConfigureAwait(false) ?? [];
        }
        catch (NSErrorException)
        {
            // No result, no network, or cancelled.
            return [];
        }
    }
}

/// <summary>
///  The shortcuts of the application with <c>UIApplication.shortcutItems</c> (the menu of the icon on the home screen): a
///  pick comes back through the application delegate (<c>performActionForShortcutItem</c>).
/// </summary>
internal sealed class IosAppShortcuts : IPlatformAppShortcuts
{
    private const string IconKey = "wpfnt.icon";

    public bool IsSupported => true;

    public IReadOnlyList<AppShortcut> Get()
    {
        List<AppShortcut> shortcuts = [];
        foreach (UIKit.UIApplicationShortcutItem item in UIKit.UIApplication.SharedApplication.ShortcutItems ?? [])
        {
            string? icon = item.UserInfo?.ObjectForKey(new NSString(IconKey))?.ToString();
            shortcuts.Add(new AppShortcut(item.Type, item.LocalizedTitle, item.LocalizedSubtitle, icon));
        }

        return shortcuts;
    }

    public bool Set(IReadOnlyList<AppShortcut> shortcuts)
    {
        List<UIKit.UIApplicationShortcutItem> items = [];
        foreach (AppShortcut shortcut in shortcuts)
        {
            UIKit.UIApplicationShortcutIcon? icon = null;
            NSDictionary<NSString, NSObject>? info = null;
            if (shortcut.Icon is { } name)
            {
                icon = UIKit.UIImage.GetSystemImage(name) is not null
                    ? UIKit.UIApplicationShortcutIcon.FromSystemImageName(name)
                    : UIKit.UIApplicationShortcutIcon.FromTemplateImageName(name);
                info = new NSDictionary<NSString, NSObject>(new NSString(IconKey), new NSString(name));
            }

            items.Add(new UIKit.UIApplicationShortcutItem(shortcut.Id, shortcut.Title, shortcut.Subtitle, icon, info));
        }

        UIKit.UIApplication.SharedApplication.ShortcutItems = [.. items];
        return true;
    }
}
