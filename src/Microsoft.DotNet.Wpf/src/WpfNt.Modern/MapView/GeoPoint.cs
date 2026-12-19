// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using System.Globalization;

namespace System.Windows.Controls;

/// <summary>
/// An immutable geographic coordinate in degrees, latitude first.
/// </summary>
/// <remarks>
/// Web Mercator rendering clamps latitude to approximately 85.051129 degrees.
/// </remarks>
[TypeConverter(typeof(GeoPointConverter))]
public readonly struct GeoPoint : IEquatable<GeoPoint>
{

    #region Constructors

    /// <summary>
    /// Creates a validated geographic coordinate.
    /// </summary>
    /// <param name="latitude">Finite latitude between -90 and 90 degrees.</param>
    /// <param name="longitude">Finite longitude between -180 and 180 degrees.</param>
    public GeoPoint(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude < -90 || latitude > 90) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (!double.IsFinite(longitude) || longitude < -180 || longitude > 180) throw new ArgumentOutOfRangeException(nameof(longitude));
        Latitude = latitude;
        Longitude = longitude;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the latitude in degrees.
    /// </summary>
    public double Latitude { get; }

    /// <summary>
    /// Gets the longitude in degrees.
    /// </summary>
    public double Longitude { get; }

    #endregion

    #region Methods

    /// <summary>
    /// Compares coordinates exactly.
    /// </summary>
    /// <param name="other">The coordinate to compare.</param>
    /// <returns>Whether both components are equal.</returns>
    public bool Equals(GeoPoint other) => Latitude == other.Latitude && Longitude == other.Longitude;

    /// <summary>
    /// Compares a boxed coordinate.
    /// </summary>
    /// <param name="obj">The candidate coordinate.</param>
    /// <returns>Whether the object is an equal coordinate.</returns>
    public override bool Equals(object obj) => obj is GeoPoint point && Equals(point);

    /// <summary>
    /// Returns a coordinate hash.
    /// </summary>
    /// <returns>The combined component hash.</returns>
    public override int GetHashCode()
    {
        unchecked
        {
            return ((Latitude == 0 ? 0 : Latitude.GetHashCode()) * 397) ^ (Longitude == 0 ? 0 : Longitude.GetHashCode());
        }
    }

    /// <summary>
    /// Formats latitude and longitude using invariant culture.
    /// </summary>
    /// <returns>Latitude, longitude in degrees.</returns>
    public override string ToString() => FormattableString.Invariant($"{Latitude}, {Longitude}");

    #endregion

}

internal class GeoPointConverter : ExpandableObjectConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string text)
        {
            var parts = text.Split(',');
            if (parts.Length != 2) throw new FormatException("Expected latitude, longitude in invariant degrees.");
            return new GeoPoint(double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
        }
        return base.ConvertFrom(context, culture, value);
    }
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(InstanceDescriptor) || base.CanConvertTo(context, destinationType);
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(InstanceDescriptor) && value is GeoPoint point)
            return new InstanceDescriptor(typeof(GeoPoint).GetConstructor(new[] { typeof(double), typeof(double) }), new object[] { point.Latitude, point.Longitude });
        return base.ConvertTo(context, culture, value, destinationType);
    }
}
