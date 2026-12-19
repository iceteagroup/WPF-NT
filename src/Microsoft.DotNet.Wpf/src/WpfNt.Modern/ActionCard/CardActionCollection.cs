// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Ordered commands that notify their card about collection and property changes.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var card = new ActionCard();
    ///    card.Actions.Add(new CardAction { Text = "Snooze", Name = "snooze" });
    ///    card.Actions.Add(new CardAction { Text = "Run now", Name = "run", Primary = true });
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="Collection{CardAction}" />.
    /// </para>
    /// </remarks>
    public class CardActionCollection : Collection<CardAction>, System.Collections.Specialized.INotifyCollectionChanged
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
        /// Adds a non-null command not owned by another collection.
        /// </summary>
        /// <param name="index">Insertion index.</param>
        /// <param name="item">Command.</param>
        protected override void InsertItem(int index, CardAction item)
        {
            Validate(item);
            base.InsertItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, index));
            Attach(item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Replaces a command and transfers property observation.
        /// </summary>
        /// <param name="index">Replacement index.</param>
        /// <param name="item">New command.</param>
        protected override void SetItem(int index, CardAction item)
        {
            if (ReferenceEquals(this[index], item)) return;
            Validate(item);
            var old = this[index];
            base.SetItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Replace, item, old, index));
            Detach(old);
            Attach(item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Removes a command and its change subscription.
        /// </summary>
        /// <param name="index">Removal index.</param>
        protected override void RemoveItem(int index)
        {
            var old = this[index];
            base.RemoveItem(index);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Remove, old, index));
            Detach(old);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Removes all commands and change subscriptions.
        /// </summary>
        protected override void ClearItems()
        {
            foreach (var item in this) Detach(item);
            base.ClearItems();
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal void Release()
        {
            foreach (var item in this) Detach(item);
            Changed = null;
        }

        #endregion

        #region Implementation

        private static void Validate(CardAction item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            if (item.Owner != null) throw new ArgumentException("The action already belongs to a collection.", nameof(item));
        }

        private void Attach(CardAction item) { item.Owner = this; item.PropertyChanged += ItemChanged; }
        private void Detach(CardAction item) { item.PropertyChanged -= ItemChanged; item.Owner = null; }
        private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

        #endregion

    }
}
