// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace System.Windows.Controls
{

    /// <summary>
    /// An ordered, observable activity collection. Bound collection structure is managed by DataSource.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var timeline = new ActivityTimeline();
    ///    timeline.Items.Add(new TimelineItem(DateTime.Now, "Service started"));
    ///    timeline.Prepend(new TimelineItem(DateTime.Now, "Service ready"));
    ///    timeline.Items[0].Tone = TimelineTone.Success;
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="Collection{TimelineItem}" />.
    /// </para>
    /// </remarks>
    public class TimelineItemCollection : Collection<TimelineItem>, System.Collections.Specialized.INotifyCollectionChanged
    {

        /// <summary>
        /// Occurs when an item is added, removed or replaced, or the collection is cleared.
        /// </summary>
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler CollectionChanged;

        private void RaiseCollectionChanged(System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => CollectionChanged?.Invoke(this, e);


        #region Constructors

        /// <summary>
        /// Initializes an independent, empty collection.
        /// </summary>
        public TimelineItemCollection() { }

        internal TimelineItemCollection(ActivityTimeline owner) { this.owner = owner; }

        #endregion

        #region Events

        internal event EventHandler Changed;

        #endregion

        #region Methods

        /// <summary>
        /// Inserts and observes a non-null item not owned by another collection.
        /// </summary>
        /// <param name="index">Insertion index.</param>
        /// <param name="item">New item.</param>
        protected override void InsertItem(int index, TimelineItem item)
        {
            EnsureMutable();
            Validate(item, -1);
            base.InsertItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, index));
            Attach(item);
            Notify();
        }

        /// <summary>
        /// Replaces an item and transfers observation.
        /// </summary>
        /// <param name="index">Replacement index.</param>
        /// <param name="item">New item.</param>
        protected override void SetItem(int index, TimelineItem item)
        {
            EnsureMutable();
            if (ReferenceEquals(this[index], item)) return;
            Validate(item, index);
            var old = this[index];
            base.SetItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Replace, item, old, index));
            Detach(old);
            Attach(item);
            Notify();
        }

        /// <summary>
        /// Removes an item and stops observing it.
        /// </summary>
        /// <param name="index">Removal index.</param>
        protected override void RemoveItem(int index)
        {
            EnsureMutable();
            var old = this[index];
            base.RemoveItem(index);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Remove, old, index));
            Detach(old);
            Notify();
        }

        /// <summary>
        /// Clears items and their property-change subscriptions.
        /// </summary>
        protected override void ClearItems()
        {
            EnsureMutable();
            foreach (var item in this) Detach(item);
            base.ClearItems();
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            Notify();
        }

        internal void ReplaceAll(IReadOnlyList<TimelineItem> items)
        {
            replacing = true;
            try { Clear(); foreach (var item in items) Add(item); }
            finally { replacing = false; }
            Notify();
        }

        internal void ValidateContent(TimelineItem item, UIElement content)
        {
            if (content == null) return;
            if (this.Any(x => !ReferenceEquals(x, item) && ReferenceEquals(x.Content, content)))
                throw new ArgumentException("Content cannot be shared by multiple items.", nameof(content));
            if (owner != null && (ReferenceEquals(owner, content) || owner.IsDescendantOf(content)))
                throw new ArgumentException("Content cannot contain the timeline itself.", nameof(content));
            var parent = System.Windows.Controls.Modern.WorkflowControl.ParentOf(content);
            if (parent != null && !ReferenceEquals(parent, owner))
                throw new ArgumentException("Content already belongs to another element.", nameof(content));
        }
        internal void Release()
        {
            foreach (var item in this) Detach(item);
            Changed = null;
            owner = null;
        }

        #endregion

        #region Implementation

        private ActivityTimeline owner;

        private bool replacing;

        private void Validate(TimelineItem item, int index)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            if (item.Owner != null) throw new ArgumentException("The item already belongs to a collection.", nameof(item));
            ValidateContent(index >= 0 ? this[index] : item, item.Content);
        }

        private void EnsureMutable()
        {
            if (!replacing && owner?.DataSource != null)
                throw new InvalidOperationException("Modify the data source while the timeline is bound.");
        }

        private void Attach(TimelineItem item) { item.Owner = this; item.PropertyChanged += ItemChanged; }

        private void Detach(TimelineItem item) { item.Owner = null; item.PropertyChanged -= ItemChanged; }

        private void ItemChanged(object sender, PropertyChangedEventArgs e) => Notify();

        private void Notify() { if (!replacing) Changed?.Invoke(this, EventArgs.Empty); }

        #endregion

    }
}
