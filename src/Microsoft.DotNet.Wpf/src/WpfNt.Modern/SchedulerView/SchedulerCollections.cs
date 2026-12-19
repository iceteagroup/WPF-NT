// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace System.Windows.Controls;
/// <summary>
/// Owns scheduler appointments and reports collection and item changes.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	var items = new AppointmentCollection();
///	items.Add(new SchedulerAppointment { Text = "Planning" });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="Collection{SchedulerAppointment}" />.
/// </para>
/// </remarks>
public class AppointmentCollection : ObservableCollection<SchedulerAppointment>
{

    #region Events

    /// <summary>
    /// Occurs when membership or an item changes.
    /// </summary>
    public event EventHandler Changed;

    #endregion

    #region Implementation

    private void Validate(SchedulerAppointment item, int replacing)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner != null || this.Where((x, i) => i != replacing).Any(x => x.Id == item.Id)) throw new ArgumentException("Item is owned or its identity is duplicated.", nameof(item));
    }

    private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Inserts an unowned item with a unique identity.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    /// <param name="item">The item passed to the operation.</param>
    protected override void InsertItem(int index, SchedulerAppointment item)
    {
        Validate(item, -1); base.InsertItem(index, item); item.Owner = this; item.PropertyChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces an item and transfers change subscriptions.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    /// <param name="item">The item passed to the operation.</param>
    protected override void SetItem(int index, SchedulerAppointment item)
    {
        if (ReferenceEquals(this[index], item)) return; Validate(item, index); var old = this[index]; base.SetItem(index, item); old.PropertyChanged -= ItemChanged; old.Owner = null; item.Owner = this; item.PropertyChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes an item without disposing application data.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    protected override void RemoveItem(int index)
    {
        var item = this[index]; base.RemoveItem(index); item.PropertyChanged -= ItemChanged; item.Owner = null; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes all items and releases ownership.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) { item.PropertyChanged -= ItemChanged; item.Owner = null; } base.ClearItems(); Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

}

/// <summary>
/// Owns scheduler resources and reports collection and item changes.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	var items = new ResourceCollection();
///	items.Add(new SchedulerResource { Text = "Planning" });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="Collection{SchedulerResource}" />.
/// </para>
/// </remarks>
public class ResourceCollection : ObservableCollection<SchedulerResource>
{

    #region Events

    /// <summary>
    /// Occurs when membership or an item changes.
    /// </summary>
    public event EventHandler Changed;

    #endregion

    #region Implementation

    private void Validate(SchedulerResource item, int replacing)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner != null || this.Where((x, i) => i != replacing).Any(x => x.Id == item.Id)) throw new ArgumentException("Item is owned or its identity is duplicated.", nameof(item));
    }

    private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Inserts an unowned item with a unique identity.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    /// <param name="item">The item passed to the operation.</param>
    protected override void InsertItem(int index, SchedulerResource item)
    {
        Validate(item, -1); base.InsertItem(index, item); item.Owner = this; item.PropertyChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces an item and transfers change subscriptions.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    /// <param name="item">The item passed to the operation.</param>
    protected override void SetItem(int index, SchedulerResource item)
    {
        if (ReferenceEquals(this[index], item)) return; Validate(item, index); var old = this[index]; base.SetItem(index, item); old.PropertyChanged -= ItemChanged; old.Owner = null; item.Owner = this; item.PropertyChanged += ItemChanged; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes an item without disposing application data.
    /// </summary>
    /// <param name="index">The zero-based item index.</param>
    protected override void RemoveItem(int index)
    {
        var item = this[index]; base.RemoveItem(index); item.PropertyChanged -= ItemChanged; item.Owner = null; Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes all items and releases ownership.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) { item.PropertyChanged -= ItemChanged; item.Owner = null; } base.ClearItems(); Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

}

