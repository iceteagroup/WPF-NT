// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls;

/// <summary>
/// An observable marker owned by one MapMarkerCollection at a time.
/// </summary>
/// <remarks>
/// Removing a marker releases ownership.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	map.Markers.Add(new MapMarker { Location = new GeoPoint(50.11, 8.68), Text = "Frankfurt", Badge = "41", Tone = ChipTone.Primary });
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
public class MapMarker : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs when a marker property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets: Geographic marker position in degrees.
    /// </summary>
    [DefaultValue(typeof(GeoPoint), "0, 0"), Category("Data"), Description("Geographic marker position in degrees.")]
    public GeoPoint Location { get => location; set { Set(ref location, value); } }

    /// <summary>
    /// Gets or sets: Literal marker label.
    /// </summary>
    [DefaultValue(""), Localizable(true), Category("Appearance"), Description("Literal marker label.")]
    public string Text { get => text; set { value ??= ""; Set(ref text, value); } }

    /// <summary>
    /// Gets or sets: Semantic color of the marker dot.
    /// </summary>
    [DefaultValue(ChipTone.Primary), Category("Appearance"), Description("Semantic marker dot color.")]
    public ChipTone Tone { get => tone; set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(ChipTone)); Set(ref tone, value); } }

    /// <summary>
    /// Gets or sets: Optional literal badge beside the label.
    /// </summary>
    [DefaultValue(""), Localizable(true), Category("Appearance"), Description("Optional literal badge beside the label.")]
    public string Badge { get => badge; set { value ??= ""; Set(ref badge, value); } }

    /// <summary>
    /// Gets or sets: Whether the marker pulses, respecting reduced motion.
    /// </summary>
    [DefaultValue(false), Category("Appearance"), Description("Pulses the dot, respecting reduced motion.")]
    public bool Pulse { get => pulse; set { Set(ref pulse, value); } }

    /// <summary>
    /// Gets or sets: Application data (not displayed).
    /// </summary>
    [DefaultValue(null), Category("Data"), Description("Application data kept by the application (not displayed).")]
    public object Tag { get => tag; set { Set(ref tag, value); } }

    internal string Key { get; } = Guid.NewGuid().ToString("N");
    internal MapMarkerCollection Owner { get; set; }

    #endregion

    #region Implementation

    private GeoPoint location = default(GeoPoint);
    private string text = "";
    private ChipTone tone = ChipTone.Primary;
    private string badge = "";
    private bool pulse = false;
    private object tag = null;

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    #endregion

}
