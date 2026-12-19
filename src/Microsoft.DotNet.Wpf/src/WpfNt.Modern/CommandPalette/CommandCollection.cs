// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
namespace System.Windows.Controls
{

    /// <summary>
    /// Owns ordered commands and observes their property changes.
    /// </summary>
    /// <remarks>
    /// A command belongs to one collection. Removing it releases ownership.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    palette.Commands.Add(new PaletteCommand { Text = "Account" });
    ///    palette.Commands.Add(new PaletteCommand { Text = "Review" });
    ///    palette.Show();
    /// ]]>
    /// </code>
    /// </example>
    public class CommandCollection : Collection<PaletteCommand>, System.Collections.Specialized.INotifyCollectionChanged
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
        /// Inserts and observes a command.
        /// </summary>
        /// <param name="index">Insertion index.</param>
        /// <param name="item">An unowned command.</param>
        protected override void InsertItem(int index, PaletteCommand item)
        {
            Validate(item);
            base.InsertItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, index));
            Attach(item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Replaces a command and transfers observation.
        /// </summary>
        /// <param name="index">Replacement index.</param>
        /// <param name="item">An unowned command.</param>
        protected override void SetItem(int index, PaletteCommand item)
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
        /// Removes a command and releases ownership.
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
        /// Releases all commands and clears the collection.
        /// </summary>
        protected override void ClearItems()
        {
            foreach (var item in this) Detach(item);
            base.ClearItems();
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Implementation

        private static void Validate(PaletteCommand item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            if (item.Owner != null) throw new ArgumentException("The command already belongs to a collection.", nameof(item));
        }
        private void Attach(PaletteCommand item) { item.Owner = this; item.PropertyChanged += ItemChanged; }
        private void Detach(PaletteCommand item) { item.Owner = null; item.PropertyChanged -= ItemChanged; }
        private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

        #endregion

    }
}
