// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
namespace System.Windows.Controls;

/// <summary>
/// Owns ordered markers and observes their property changes.
/// </summary>
/// <remarks>
/// A marker belongs to one collection. Removing it releases ownership.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	map.Markers.Add(new MapMarker { Text = "Account" });
///	map.Markers.Add(new MapMarker { Text = "Review" });
///	map.FitBounds();
/// ]]>
/// </code>
/// </example>
public class MapMarkerCollection : ObservableCollection<MapMarker>
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Inserts and observes a marker.
    /// </summary>
    /// <param name="index">Insertion index.</param>
    /// <param name="item">An unowned marker.</param>
    protected override void InsertItem(int index, MapMarker item)
    {
        Validate(item);
        base.InsertItem(index, item);
        Attach(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces a marker and transfers observation.
    /// </summary>
    /// <param name="index">Replacement index.</param>
    /// <param name="item">An unowned marker.</param>
    protected override void SetItem(int index, MapMarker item)
    {
        if (ReferenceEquals(this[index], item)) return;
        Validate(item);
        var old = this[index];
        base.SetItem(index, item);
        Detach(old);
        Attach(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes a marker and releases ownership.
    /// </summary>
    /// <param name="index">Removal index.</param>
    protected override void RemoveItem(int index)
    {
        var old = this[index];
        base.RemoveItem(index);
        Detach(old);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Releases all markers and clears the collection.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) Detach(item);
        base.ClearItems();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    private static void Validate(MapMarker item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner != null) throw new ArgumentException("The marker already belongs to a collection.", nameof(item));
    }
    private void Attach(MapMarker item) { item.Owner = this; item.PropertyChanged += ItemChanged; }
    private void Detach(MapMarker item) { item.Owner = null; item.PropertyChanged -= ItemChanged; }
    private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    #endregion

}
