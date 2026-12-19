// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// A mutable collection of segments that refreshes its owning meter when items change.
/// </summary>
/// <remarks>
/// Null items and duplicate item instances are rejected. Item property changes are observed automatically.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var meter = new MeterBar { Maximum = 100, Value = 60 };
/// meter.Segments.Add(new MeterSegment("Used", 60, MeterTone.Primary));
/// meter.Segments[0].Tone = MeterTone.Warning; // Refreshes the owning meter.
/// ]]>
/// </code>
/// </example>
public class MeterSegmentCollection : ObservableCollection<MeterSegment>
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Inserts an item and starts observing its property changes.
    /// </summary>
    /// <param name="index">Zero-based insertion position.</param>
    /// <param name="item">Non-null item not already in this collection.</param>
    protected override void InsertItem(int index, MeterSegment item)
    {
        ValidateItem(item, -1);
        base.InsertItem(index, item);
        item.Changed += ItemChanged;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces an item and transfers property-change observation.
    /// </summary>
    /// <param name="index">Zero-based position to replace.</param>
    /// <param name="item">Non-null replacement item.</param>
    protected override void SetItem(int index, MeterSegment item)
    {
        var old = this[index];
        if (ReferenceEquals(old, item)) return;
        ValidateItem(item, index);
        base.SetItem(index, item);
        old.Changed -= ItemChanged;
        item.Changed += ItemChanged;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes an item and stops observing it.
    /// </summary>
    /// <param name="index">Zero-based position to remove.</param>
    protected override void RemoveItem(int index)
    {
        var old = this[index];
        base.RemoveItem(index);
        old.Changed -= ItemChanged;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes all items and their change subscriptions.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this)
            item.Changed -= ItemChanged;
        base.ClearItems();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    private void ValidateItem(MeterSegment item, int replacing)
    {
        ArgumentNullException.ThrowIfNull(item, nameof(item));
        for (int i = 0; i < Count; i++)
            if (i != replacing && ReferenceEquals(this[i], item))
                throw new ArgumentException("The same item cannot be added twice.", nameof(item));
    }

    private void ItemChanged(object sender, EventArgs e) => Changed?.Invoke(this, e);

    #endregion

}
