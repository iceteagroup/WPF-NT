// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Numerics;

namespace WpfNt.Devices;

/// <summary>The motion and environment sensors of the device.</summary>
public enum SensorType
{
    /// <summary>The acceleration of the device, in g (<see cref="AccelerometerReading"/>).</summary>
    Accelerometer,

    /// <summary>The rotation speed of the device, in radians per second (<see cref="GyroscopeReading"/>).</summary>
    Gyroscope,

    /// <summary>The magnetic field around the device, in microteslas (<see cref="MagnetometerReading"/>).</summary>
    Magnetometer,

    /// <summary>The heading of the device from the magnetic north, in degrees (<see cref="CompassReading"/>).</summary>
    Compass,

    /// <summary>The air pressure, in hectopascals (<see cref="BarometerReading"/>).</summary>
    Barometer,

    /// <summary>The orientation of the device in space, as a quaternion (<see cref="OrientationReading"/>).</summary>
    OrientationSensor,
}

/// <summary>How often a sensor reports (the names of MAUI Essentials' <c>SensorSpeed</c>).</summary>
public enum SensorSpeed
{
    /// <summary>The platform's default rate, for changes of the screen orientation (about 5 per second).</summary>
    Default,

    /// <summary>A rate for the user interface (about 16 per second).</summary>
    UI,

    /// <summary>A rate for games (about 50 per second).</summary>
    Game,

    /// <summary>As fast as the sensor reports.</summary>
    Fastest,
}

/// <summary>
///  A reading of a sensor as the platform reports it (<see cref="WpfNt.Platform.IPlatformSensors"/>): the values in the
///  units of <see cref="SensorType"/>, with the axes of Android (x to the right of the screen, y up, z out of the screen).
/// </summary>
/// <param name="Sensor">The sensor.</param>
/// <param name="Values">
///  x, y, z for the accelerometer, gyroscope and magnetometer; the heading (degrees) in X for the compass; the pressure
///  (hectopascals) in X for the barometer; the quaternion (x, y, z, w) for the orientation sensor.
/// </param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct SensorSample(SensorType Sensor, Vector4 Values, DateTimeOffset Timestamp);

/// <summary>A reading of the accelerometer.</summary>
/// <param name="Acceleration">The acceleration in g (1 g = 9.81 m/s²), gravity included: a device lying flat, screen up, reads (0, 0, 1).</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct AccelerometerReading(Vector3 Acceleration, DateTimeOffset Timestamp);

/// <summary>A reading of the gyroscope.</summary>
/// <param name="AngularVelocity">The rotation speed around each axis, in radians per second.</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct GyroscopeReading(Vector3 AngularVelocity, DateTimeOffset Timestamp);

/// <summary>A reading of the magnetometer.</summary>
/// <param name="MagneticField">The magnetic field along each axis, in microteslas.</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct MagnetometerReading(Vector3 MagneticField, DateTimeOffset Timestamp);

/// <summary>A reading of the compass.</summary>
/// <param name="HeadingMagneticNorth">The heading from the magnetic north, in degrees (0 to 360, clockwise).</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct CompassReading(double HeadingMagneticNorth, DateTimeOffset Timestamp);

/// <summary>A reading of the barometer.</summary>
/// <param name="PressureInHectopascals">The air pressure, in hectopascals (millibars).</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct BarometerReading(double PressureInHectopascals, DateTimeOffset Timestamp);

/// <summary>A reading of the orientation sensor.</summary>
/// <param name="Orientation">The rotation of the device from the reference frame of the platform.</param>
/// <param name="Timestamp">When the reading was taken.</param>
public readonly record struct OrientationReading(Quaternion Orientation, DateTimeOffset Timestamp);

/// <summary>The data of the <c>ReadingChanged</c> event of a sensor.</summary>
/// <typeparam name="TReading">The reading type.</typeparam>
public sealed class SensorReadingChangedEventArgs<TReading> : EventArgs
    where TReading : struct
{
    /// <summary>Initializes a new instance of the <see cref="SensorReadingChangedEventArgs{TReading}"/> class.</summary>
    /// <param name="reading">The reading.</param>
    public SensorReadingChangedEventArgs(TReading reading) => Reading = reading;

    /// <summary>Gets the reading.</summary>
    public TReading Reading { get; }
}

/// <summary>
///  A shortcut of the application: an action in the menu of its icon on the home screen (a long press), the "app
///  actions" of MAUI Essentials. See <c>Device.AppShortcuts</c>.
/// </summary>
public sealed class AppShortcut
{
    /// <summary>Initializes a new instance of the <see cref="AppShortcut"/> class.</summary>
    /// <param name="id">The identifier, which the application receives when the user picks the shortcut.</param>
    /// <param name="title">The title.</param>
    /// <param name="subtitle">The subtitle (iOS), or the long label (Android), or <see langword="null"/>.</param>
    /// <param name="icon">
    ///  The icon, or <see langword="null"/>: Android, the name of a drawable resource of the application; iOS, the name of
    ///  an SF Symbol or of an image of the asset catalog.
    /// </param>
    public AppShortcut(string id, string title, string? subtitle = null, string? icon = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentException.ThrowIfNullOrEmpty(title);
        Id = id;
        Title = title;
        Subtitle = subtitle;
        Icon = icon;
    }

    /// <summary>Gets the identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the title.</summary>
    public string Title { get; }

    /// <summary>Gets the subtitle, or <see langword="null"/>.</summary>
    public string? Subtitle { get; }

    /// <summary>Gets the name of the icon, or <see langword="null"/>.</summary>
    public string? Icon { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{Id}: {Title}";
}

/// <summary>The data of the <c>Device.AppShortcuts.Activated</c> event.</summary>
public sealed class AppShortcutActivatedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the <see cref="AppShortcutActivatedEventArgs"/> class.</summary>
    public AppShortcutActivatedEventArgs(string id, bool launched)
    {
        Id = id;
        Launched = launched;
    }

    /// <summary>Gets the identifier of the shortcut the user picked.</summary>
    public string Id { get; }

    /// <summary>Gets whether the shortcut started the application.</summary>
    public bool Launched { get; }
}
