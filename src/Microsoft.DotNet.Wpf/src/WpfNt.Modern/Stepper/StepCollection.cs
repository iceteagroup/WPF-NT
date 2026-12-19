// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
namespace System.Windows.Controls
{

    /// <summary>
    /// Owns ordered steps and observes their property changes.
    /// </summary>
    /// <remarks>
    /// A step belongs to one collection. Removing it releases ownership.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    stepper.Steps.Add(new Step { Text = "Account" });
    ///    stepper.Steps.Add(new Step { Text = "Review" });
    ///    stepper.ActiveIndex = 0;
    /// ]]>
    /// </code>
    /// </example>
    public class StepCollection : Collection<Step>, System.Collections.Specialized.INotifyCollectionChanged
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
        /// Inserts and observes a step.
        /// </summary>
        /// <param name="index">Insertion index.</param>
        /// <param name="item">An unowned step.</param>
        protected override void InsertItem(int index, Step item)
        {
            Validate(item);
            base.InsertItem(index, item);
            RaiseCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, index));
            Attach(item);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Replaces a step and transfers observation.
        /// </summary>
        /// <param name="index">Replacement index.</param>
        /// <param name="item">An unowned step.</param>
        protected override void SetItem(int index, Step item)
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
        /// Removes a step and releases ownership.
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
        /// Releases all steps and clears the collection.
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

        private static void Validate(Step item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            if (item.Owner != null) throw new ArgumentException("The step already belongs to a collection.", nameof(item));
        }
        private void Attach(Step item) { item.Owner = this; item.PropertyChanged += ItemChanged; }
        private void Detach(Step item) { item.Owner = null; item.PropertyChanged -= ItemChanged; }
        private void ItemChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

        #endregion

    }
}
