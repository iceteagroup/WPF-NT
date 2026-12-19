// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Owns ordered segments and observes their property changes.
/// </summary>
/// <remarks>
/// A segment belongs to one collection. Removing it releases ownership.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// choices.Items.Add(new Segment { Text = "Account" });
/// choices.Items.Add(new Segment { Text = "Review" });
/// choices.SelectedIndex = 0;
/// ]]>
/// </code>
/// </example>
public class SegmentCollection : ObservableCollection<Segment>
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Inserts and observes a segment.
    /// </summary>
    /// <param name="index">Insertion index.</param>
    /// <param name="item">An unowned segment.</param>
    protected override void InsertItem(int index, Segment item)
    {
        Validate(item);
        base.InsertItem(index, item);
        Attach(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces a segment and transfers observation.
    /// </summary>
    /// <param name="index">Replacement index.</param>
    /// <param name="item">An unowned segment.</param>
    protected override void SetItem(int index, Segment item)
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
    /// Removes a segment and releases ownership.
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
    /// Releases all segments and clears the collection.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) Detach(item);
        base.ClearItems();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    private static void Validate(Segment item)
    {
        ArgumentNullException.ThrowIfNull(item, nameof(item));
        if (item.Owner != null) throw new ArgumentException("The segment already belongs to a collection.", nameof(item));
    }
    private void Attach(Segment item) { item.Owner = this; item.PropertyChanged += ItemChanged; }
    private void Detach(Segment item) { item.Owner = null; item.PropertyChanged -= ItemChanged; }
    private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    #endregion

}
