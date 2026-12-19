// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Controls the color treatment of MapView raster tile images.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="MapStyle.Light" />, <see cref="MapStyle.Dark" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum MapStyle
{
    /// <summary>
    /// Displays the provider's original tile colors without a filter.
    /// </summary>
    Light,

    /// <summary>
    /// Applies the theme's dark filter to tile images only.
    /// </summary>
    Dark
}

/// <summary>
/// Tile sources supported by MapView. All use 256-pixel Web Mercator raster tiles.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="MapProvider.OSM" />, <see cref="MapProvider.Azure" />, <see cref="MapProvider.CustomTiles" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum MapProvider
{
    /// <summary>
    /// OpenStreetMap standard raster tiles.
    /// </summary>
    OSM,

    /// <summary>
    /// Azure Maps road raster tiles; requires AzureMapsKey.
    /// </summary>
    Azure,

    /// <summary>
    /// An application-supplied XYZ URL template and attribution.
    /// </summary>
    CustomTiles
}

/// <summary>
/// Identifies the owned marker that was activated.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	map.MarkerClick += (s, e) => Console.WriteLine(e.Marker.Text);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Marker" /> to access the event data.
/// </para>
/// </remarks>
public class MapMarkerEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates marker event data.
    /// </summary>
    /// <param name="marker">The activated marker.</param>
    public MapMarkerEventArgs(MapMarker marker) { Marker = marker ?? throw new ArgumentNullException(nameof(marker)); }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the activated marker, including its Tag.
    /// </summary>
    public MapMarker Marker { get; }

    #endregion

}

/// <summary>
/// Identifies an activated GeoJSON feature and its configured numeric value.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	map.RegionClick += (s, e) => Console.WriteLine(e.FeatureId + ": " + e.Value);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="FeatureId" />, <see cref="Value" /> to access the event data.
/// </para>
/// </remarks>
public class MapRegionEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates region event data.
    /// </summary>
    /// <param name="featureId">The GeoJSON id, or zero-based feature index when absent.</param>
    /// <param name="value">The finite number read from ValueMember, or null.</param>
    public MapRegionEventArgs(string featureId, double? value) { FeatureId = featureId; Value = value; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the feature identifier supplied by the GeoJSON.
    /// </summary>
    public string FeatureId { get; }

    /// <summary>
    /// Gets the configured numeric value, or null when missing or nonnumeric.
    /// </summary>
    public double? Value { get; }

    #endregion

}

/// <summary>
/// Contains the geographic position of a map background activation.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	map.MapClick += (s, e) => map.Markers.Add(new MapMarker { Location = e.Location, Text = "New location" });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Location" /> to access the event data.
/// </para>
/// </remarks>
public class MapClickEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates map click data.
    /// </summary>
    /// <param name="location">The geographic click position.</param>
    public MapClickEventArgs(GeoPoint location) { Location = location; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the geographic click position in degrees.
    /// </summary>
    public GeoPoint Location { get; }

    #endregion

}

/// <summary>
/// Reports a completed viewport change.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	map.ViewChanged += (s, e) => Console.WriteLine(e.Center + " at zoom " + e.Zoom);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Center" />, <see cref="Zoom" /> to access the event data.
/// </para>
/// </remarks>
public class MapViewEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates viewport event data.
    /// </summary>
    /// <param name="center">The new center in degrees.</param>
    /// <param name="zoom">The integer Web Mercator zoom.</param>
    public MapViewEventArgs(GeoPoint center, int zoom) { Center = center; Zoom = zoom; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the viewport center.
    /// </summary>
    public GeoPoint Center { get; }

    /// <summary>
    /// Gets the integer zoom level.
    /// </summary>
    public int Zoom { get; }

    #endregion

}
