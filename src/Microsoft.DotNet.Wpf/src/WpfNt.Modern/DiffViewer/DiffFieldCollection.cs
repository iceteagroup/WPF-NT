// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// A mutable collection of fields that refreshes its owning viewer when items change.
    /// </summary>
    /// <remarks>
    /// Null items and duplicate item instances are rejected. Item property changes are observed automatically.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var viewer = new DiffViewer();
    ///    viewer.Fields.Add(new DiffField { Name = "Stage" });
    ///    viewer.Fields[0].Text = "Sales stage"; // Refreshes the owning viewer.
    /// ]]>
    /// </code>
    /// </example>
    public class DiffFieldCollection : Collection<DiffField>, System.Collections.Specialized.INotifyCollectionChanged
    {

        /// <summary>
        /// Occurs when an item is added, removed or replaced, or the collection is cleared.
        /// </summary>
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler CollectionChanged;

        private void RaiseCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => CollectionChanged?.Invoke(this, e);


        #region Events

        internal event EventHandler Changed;

        #endregion

        #region Methods

        /// <summary>
        /// Inserts an item and starts observing its property changes.
        /// </summary>
        /// <param name="index">Zero-based insertion position.</param>
        /// <param name="item">Non-null item not already in this collection.</param>
        protected override void InsertItem(int index, DiffField item)
        {
            ValidateItem(item, -1);
            base.InsertItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, index));
            item.Changed += ItemChanged;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Replaces an item and transfers property-change observation.
        /// </summary>
        /// <param name="index">Zero-based position to replace.</param>
        /// <param name="item">Non-null replacement item.</param>
        protected override void SetItem(int index, DiffField item)
        {
            var old = this[index];
            if (ReferenceEquals(old, item)) return;
            ValidateItem(item, index);
            base.SetItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Replace, item, old, index));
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
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Remove, old, index));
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
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Implementation

        internal void Release()
        {
            foreach (var item in this) item.Changed -= ItemChanged;
        }

        private void ValidateItem(DiffField item, int replacing)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            for (int i = 0; i < Count; i++)
                if (i != replacing && ReferenceEquals(this[i], item))
                    throw new ArgumentException("The same item cannot be added twice.", nameof(item));
        }

        private void ItemChanged(object sender, EventArgs e) => Changed?.Invoke(this, e);

        #endregion

    }
}
