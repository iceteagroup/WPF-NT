// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// An ordered collection that observes avatar changes and enforces unique ownership.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var items = new AvatarItemCollection();
/// items.Add(new AvatarItem { Text = "Nadia Duarte" });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="Collection{AvatarItem}" />.
/// </para>
/// </remarks>
public class AvatarItemCollection : ObservableCollection<AvatarItem>
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Inserts a non-null, unowned item and observes changes.
    /// </summary>
    /// <param name="index">Insertion index.</param>
    /// <param name="item">New item.</param>
    protected override void InsertItem(int index, AvatarItem item)
    {
        Validate(item);
        base.InsertItem(index, item);
        Attach(item);
        Notify();
    }

    /// <summary>
    /// Replaces an item and transfers its observation.
    /// </summary>
    /// <param name="index">Replacement index.</param>
    /// <param name="item">New item.</param>
    protected override void SetItem(int index, AvatarItem item)
    {
        if (ReferenceEquals(this[index], item)) return;
        if (item is not null && ReferenceEquals(item.Owner, this)) throw new ArgumentException("An item can belong to only one collection and cannot be repeated.", nameof(item));
        Validate(item);
        var old = this[index];
        base.SetItem(index, item);
        Detach(old);
        Attach(item);
        Notify();
    }

    /// <summary>
    /// Removes an item and releases its ownership.
    /// </summary>
    /// <param name="index">Removal index.</param>
    protected override void RemoveItem(int index)
    {
        var old = this[index];
        base.RemoveItem(index);
        Detach(old);
        Notify();
    }

    /// <summary>
    /// Releases all items without disposing their images.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var item in this) Detach(item);
        base.ClearItems();
        Notify();
    }

    #endregion

    #region Implementation

    private void Validate(AvatarItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        if (item.Owner != null) throw new ArgumentException("An item can belong to only one collection and cannot be repeated.", nameof(item));
    }

    private void Attach(AvatarItem item) { item.Owner = this; item.PropertyChanged += OnItemChanged; }
    private void Detach(AvatarItem item) { item.Owner = null; item.PropertyChanged -= OnItemChanged; }
    private void OnItemChanged(object sender, PropertyChangedEventArgs e) => Notify();
    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    #endregion

}
