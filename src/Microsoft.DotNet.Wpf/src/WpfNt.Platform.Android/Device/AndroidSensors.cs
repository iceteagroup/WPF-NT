// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using ASensor = Android.Hardware.Sensor;
using ASensorDelay = Android.Hardware.SensorDelay;
using ASensorEvent = Android.Hardware.SensorEvent;
using ASensorManager = Android.Hardware.SensorManager;
using ASensorStatus = Android.Hardware.SensorStatus;
using ASensorType = Android.Hardware.SensorType;

namespace WpfNt.Platform.Android;

/// <summary>
///  The motion and environment sensors with <c>SensorManager</c> (no permission). The accelerometer reports in g; the
///  compass is the azimuth of the rotation from the accelerometer and the magnetometer; the orientation is the rotation
///  vector as a quaternion. The readings arrive on the Android main thread.
/// </summary>
internal sealed class AndroidSensors : IPlatformSensors
{
    private readonly AndroidDevice _device;
    private readonly object _lock = new();
    private readonly Dictionary<SensorType, List<Listener>> _listeners = [];

    internal AndroidSensors(AndroidDevice device) => _device = device;

    private ASensorManager? Manager => _device.Context.GetSystemService(global::Android.Content.Context.SensorService) as ASensorManager;

    public bool IsSupported(SensorType sensor)
    {
        if (Manager is not { } manager)
        {
            return false;
        }

        foreach (ASensorType type in NativeTypes(sensor))
        {
            if (manager.GetDefaultSensor(type) is null)
            {
                return false;
            }
        }

        return true;
    }

    public bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed)
    {
        Stop(sensor);
        if (Manager is not { } manager || !IsSupported(sensor))
        {
            return false;
        }

        ASensorDelay delay = speed switch
        {
            SensorSpeed.UI => ASensorDelay.Ui,
            SensorSpeed.Game => ASensorDelay.Game,
            SensorSpeed.Fastest => ASensorDelay.Fastest,
            _ => ASensorDelay.Normal,
        };

        List<Listener> listeners = [];
        if (sensor == SensorType.Compass)
        {
            // The azimuth of the rotation that the accelerometer (gravity) and the magnetometer give.
            CompassState state = new(changed);
            listeners.Add(new Listener(e => state.Gravity(e)));
            listeners.Add(new Listener(e => state.Field(e)));
        }
        else
        {
            listeners.Add(new Listener(e => changed(Convert(sensor, e))));
        }

        ASensorType[] types = NativeTypes(sensor);
        bool started = true;
        for (int i = 0; i < types.Length; i++)
        {
            started &= manager.RegisterListener(listeners[i], manager.GetDefaultSensor(types[i]), delay);
        }

        lock (_lock)
        {
            _listeners[sensor] = listeners;
        }

        if (!started)
        {
            Stop(sensor);
        }

        return started;
    }

    public void Stop(SensorType sensor)
    {
        List<Listener>? listeners;
        lock (_lock)
        {
            if (!_listeners.Remove(sensor, out listeners))
            {
                return;
            }
        }

        if (Manager is { } manager)
        {
            foreach (Listener listener in listeners)
            {
                manager.UnregisterListener(listener);
                listener.Dispose();
            }
        }
    }

    private static ASensorType[] NativeTypes(SensorType sensor) => sensor switch
    {
        SensorType.Accelerometer => [ASensorType.Accelerometer],
        SensorType.Gyroscope => [ASensorType.Gyroscope],
        SensorType.Magnetometer => [ASensorType.MagneticField],
        SensorType.Compass => [ASensorType.Accelerometer, ASensorType.MagneticField],
        SensorType.Barometer => [ASensorType.Pressure],
        SensorType.OrientationSensor => [ASensorType.RotationVector],
        _ => throw new ArgumentOutOfRangeException(nameof(sensor)),
    };

    private static SensorSample Convert(SensorType sensor, ASensorEvent e)
    {
        IList<float> v = e.Values!;
        Vector4 values = sensor switch
        {
            // m/s² to g.
            SensorType.Accelerometer => new Vector4(v[0], v[1], v[2], 0) / ASensorManager.StandardGravity,
            SensorType.Barometer => new Vector4(v[0], 0, 0, 0),
            SensorType.OrientationSensor => Quaternion(v),
            _ => new Vector4(v[0], v[1], v[2], 0),
        };
        return new SensorSample(sensor, values, DateTimeOffset.UtcNow);
    }

    private static Vector4 Quaternion(IList<float> vector)
    {
        float[] rotation = new float[Math.Min(vector.Count, 4)];
        for (int i = 0; i < rotation.Length; i++)
        {
            rotation[i] = vector[i];
        }

        // getQuaternionFromVector: w, x, y, z.
        float[] q = new float[4];
        ASensorManager.GetQuaternionFromVector(q, rotation);
        return new Vector4(q[1], q[2], q[3], q[0]);
    }

    /// <summary>The last gravity and magnetic field, and the heading they give.</summary>
    private sealed class CompassState(Action<SensorSample> changed)
    {
        private readonly float[] _gravity = new float[3];
        private readonly float[] _field = new float[3];
        private readonly float[] _rotation = new float[9];
        private readonly float[] _orientation = new float[3];
        private bool _hasGravity;
        private bool _hasField;

        internal void Gravity(ASensorEvent e)
        {
            Copy(e, _gravity);
            _hasGravity = true;
            Report();
        }

        internal void Field(ASensorEvent e)
        {
            Copy(e, _field);
            _hasField = true;
            Report();
        }

        private static void Copy(ASensorEvent e, float[] target)
        {
            IList<float> v = e.Values!;
            for (int i = 0; i < 3; i++)
            {
                target[i] = v[i];
            }
        }

        private void Report()
        {
            if (!_hasGravity || !_hasField || !ASensorManager.GetRotationMatrix(_rotation, null, _gravity, _field))
            {
                return;
            }

            ASensorManager.GetOrientation(_rotation, _orientation);
            double degrees = (_orientation[0] * 180 / Math.PI + 360) % 360;
            changed(new SensorSample(SensorType.Compass, new Vector4((float)degrees, 0, 0, 0), DateTimeOffset.UtcNow));
        }
    }

    private sealed class Listener(Action<ASensorEvent> changed) : Java.Lang.Object, global::Android.Hardware.ISensorEventListener
    {
        public void OnAccuracyChanged(ASensor? sensor, ASensorStatus accuracy)
        {
        }

        public void OnSensorChanged(ASensorEvent? e)
        {
            if (e?.Values is { Count: > 0 })
            {
                changed(e);
            }
        }
    }
}

/// <summary>
///  The flashlight with <c>CameraManager.setTorchMode</c> (Android 6+, no permission): the torch of the first back camera
///  that has a flash.
/// </summary>
internal sealed class AndroidFlashlight : IPlatformFlashlight
{
    private readonly AndroidDevice _device;
    private string? _cameraId;
    private bool _searched;
    private bool _on;

    internal AndroidFlashlight(AndroidDevice device) => _device = device;

    private global::Android.Hardware.Camera2.CameraManager? Manager
        => _device.Context.GetSystemService(global::Android.Content.Context.CameraService) as global::Android.Hardware.Camera2.CameraManager;

    public bool IsSupported => CameraId is not null;

    public bool IsOn => _on;

    private string? CameraId
    {
        get
        {
            if (!_searched)
            {
                _searched = true;
                _cameraId = FindCamera();
            }

            return _cameraId;
        }
    }

    public bool Switch(bool on)
    {
        if (CameraId is not { } id || Manager is not { } manager)
        {
            return false;
        }

        try
        {
            manager.SetTorchMode(id, on);
            _on = on;
            return true;
        }
        catch (Java.Lang.Exception ex)
        {
            // The camera is in use, or disconnected.
            AndroidDevice.Log($"Flashlight: {ex.Message}");
            return false;
        }
    }

    private string? FindCamera()
    {
        if (Manager is not { } manager)
        {
            return null;
        }

        string? any = null;
        try
        {
            foreach (string id in manager.GetCameraIdList())
            {
                global::Android.Hardware.Camera2.CameraCharacteristics characteristics = manager.GetCameraCharacteristics(id);
                if (characteristics.Get(global::Android.Hardware.Camera2.CameraCharacteristics.FlashInfoAvailable!) is not Java.Lang.Boolean { } flash || !flash.BooleanValue())
                {
                    continue;
                }

                if (characteristics.Get(global::Android.Hardware.Camera2.CameraCharacteristics.LensFacing!) is Java.Lang.Integer { } facing
                    && facing.IntValue() == (int)global::Android.Hardware.Camera2.LensFacing.Back)
                {
                    return id;
                }

                any ??= id;
            }
        }
        catch (Java.Lang.Exception ex)
        {
            AndroidDevice.Log($"Flashlight: {ex.Message}");
        }

        return any;
    }
}

/// <summary>
///  Geocoding with <c>android.location.Geocoder</c>, on the thread pool (it blocks on the network). It needs a geocoding
///  service on the device (Google's, on devices with Google Play): without one, <see cref="IsPresent"/> is false.
/// </summary>
internal sealed class AndroidGeocoding : IPlatformGeocoding
{
    private const int MaxResults = 10;
    private readonly AndroidDevice _device;

    internal AndroidGeocoding(AndroidDevice device) => _device = device;

    /// <summary>Gets whether the device has a geocoding service.</summary>
    internal static bool IsPresent
    {
        get
        {
            try
            {
                return global::Android.Locations.Geocoder.IsPresent;
            }
            catch (Java.Lang.Exception)
            {
                return false;
            }
        }
    }

    public Task<IReadOnlyList<Location>> GetLocationsAsync(string address, CancellationToken cancellationToken)
        => Task.Run<IReadOnlyList<Location>>(
            () =>
            {
                List<Location> locations = [];
                foreach (global::Android.Locations.Address result in Lookup(g => g.GetFromLocationName(address, MaxResults)))
                {
                    if (result.HasLatitude && result.HasLongitude)
                    {
                        locations.Add(new Location(result.Latitude, result.Longitude));
                    }
                }

                return locations;
            },
            cancellationToken);

    public Task<IReadOnlyList<Placemark>> GetPlacemarksAsync(double latitude, double longitude, CancellationToken cancellationToken)
        => Task.Run<IReadOnlyList<Placemark>>(
            () =>
            {
                List<Placemark> placemarks = [];
                foreach (global::Android.Locations.Address result in Lookup(g => g.GetFromLocation(latitude, longitude, MaxResults)))
                {
                    placemarks.Add(new Placemark
                    {
                        Location = result.HasLatitude && result.HasLongitude ? new Location(result.Latitude, result.Longitude) : new Location(latitude, longitude),
                        FeatureName = result.FeatureName,
                        Thoroughfare = result.Thoroughfare,
                        SubThoroughfare = result.SubThoroughfare,
                        Locality = result.Locality,
                        SubLocality = result.SubLocality,
                        AdminArea = result.AdminArea,
                        SubAdminArea = result.SubAdminArea,
                        PostalCode = result.PostalCode,
                        CountryName = result.CountryName,
                        CountryCode = result.CountryCode,
                    });
                }

                return placemarks;
            },
            cancellationToken);

#pragma warning disable CS0618 // The synchronous lookups: deprecated on API 33 for the listener variants, the only ones before.
    private IList<global::Android.Locations.Address> Lookup(Func<global::Android.Locations.Geocoder, IList<global::Android.Locations.Address>?> lookup)
    {
        try
        {
            using global::Android.Locations.Geocoder geocoder = new(_device.Context);
            return lookup(geocoder) ?? [];
        }
        catch (Java.IO.IOException ex)
        {
            // No network, or no geocoding service.
            AndroidDevice.Log($"Geocoding: {ex.Message}");
            return [];
        }
    }
#pragma warning restore CS0618
}

/// <summary>
///  The shortcuts of the application with <c>ShortcutManager</c>'s dynamic shortcuts (Android 7.1+): each opens the
///  activity with an intent that carries its identifier (<see cref="ExtraId"/>, read by <see cref="WpfNtActivity"/>).
/// </summary>
internal sealed class AndroidAppShortcuts : IPlatformAppShortcuts
{
    /// <summary>The extra of the intent of a shortcut: its identifier.</summary>
    internal const string ExtraId = "wpfnt.shortcut";
    private const string ExtraIcon = "wpfnt.shortcut.icon";
    private const string ActionShortcut = "wpfnt.intent.action.SHORTCUT";

    private readonly AndroidDevice _device;

    internal AndroidAppShortcuts(AndroidDevice device) => _device = device;

    private global::Android.Content.PM.ShortcutManager? Manager
        => OperatingSystem.IsAndroidVersionAtLeast(25)
            ? _device.Context.GetSystemService(Java.Lang.Class.FromType(typeof(global::Android.Content.PM.ShortcutManager))) as global::Android.Content.PM.ShortcutManager
            : null;

    public bool IsSupported => Manager is not null;

    public IReadOnlyList<AppShortcut> Get()
    {
        List<AppShortcut> shortcuts = [];
        if (Manager?.DynamicShortcuts is { } dynamic)
        {
            foreach (global::Android.Content.PM.ShortcutInfo info in dynamic)
            {
                if (info.Id is { } id)
                {
                    string title = info.ShortLabel?.ToString() ?? id;
                    string? subtitle = info.LongLabel?.ToString();
                    shortcuts.Add(new AppShortcut(id, title, subtitle == title ? null : subtitle, info.Extras?.GetString(ExtraIcon)));
                }
            }
        }

        return shortcuts;
    }

    public bool Set(IReadOnlyList<AppShortcut> shortcuts)
    {
        if (Manager is not { } manager)
        {
            return false;
        }

        try
        {
            global::Android.Content.Context context = _device.Context;
            string? activity = _device.Platform.CurrentActivity?.ComponentName?.ClassName;
            List<global::Android.Content.PM.ShortcutInfo> infos = [];
            foreach (AppShortcut shortcut in shortcuts.Take(Math.Max(1, manager.MaxShortcutCountPerActivity)))
            {
                global::Android.Content.Intent intent = new(ActionShortcut);
                if (activity is not null)
                {
                    intent.SetClassName(context, activity);
                }
                else if (context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!)?.Component is { } component)
                {
                    intent.SetComponent(component);
                }

                intent.PutExtra(ExtraId, shortcut.Id);
                global::Android.OS.PersistableBundle extras = new();
                extras.PutString(ExtraIcon, shortcut.Icon);
                global::Android.Content.PM.ShortcutInfo.Builder builder = new global::Android.Content.PM.ShortcutInfo.Builder(context, shortcut.Id)
                    .SetShortLabel(shortcut.Title)
                    .SetLongLabel(shortcut.Subtitle ?? shortcut.Title)
                    .SetIntent(intent)
                    .SetExtras(extras);
                int icon = shortcut.Icon is { } name ? context.Resources?.GetIdentifier(name, "drawable", context.PackageName) ?? 0 : 0;
                if (icon != 0)
                {
                    builder.SetIcon(global::Android.Graphics.Drawables.Icon.CreateWithResource(context, icon));
                }

                infos.Add(builder.Build());
            }

            return manager.SetDynamicShortcuts(infos);
        }
        catch (Java.Lang.Exception ex)
        {
            // Rate limited, or too many shortcuts.
            AndroidDevice.Log($"AppShortcuts: {ex.Message}");
            return false;
        }
    }
}
