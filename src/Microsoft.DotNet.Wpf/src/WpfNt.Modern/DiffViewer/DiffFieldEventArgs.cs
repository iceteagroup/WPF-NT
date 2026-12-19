// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Contains the field and raw values captured for a rendered comparison.
    /// </summary>
    /// <remarks>
    /// Missing fields are distinguished from null values by HasOldValue and HasNewValue.
    /// Values are references, not deep clones. RevertClick never changes either record.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    viewer.RevertClick += (sender, e) => Console.WriteLine($"Requested revert of {e.Field.Name}");
    /// ]]>
    /// </code>
    /// </example>
    public class DiffFieldEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Captures one comparison result.
        /// </summary>
        /// <param name="field">Field descriptor.</param>
        /// <param name="oldValue">Raw old value.</param>
        /// <param name="newValue">Raw new value.</param>
        /// <param name="hasOldValue">Whether the old record contains the field.</param>
        /// <param name="hasNewValue">Whether the new record contains the field.</param>
        public DiffFieldEventArgs(DiffField field, object oldValue, object newValue, bool hasOldValue, bool hasNewValue)
        {
            Field = field ?? throw new ArgumentNullException(nameof(field));
            OldValue = oldValue;
            NewValue = newValue;
            HasOldValue = hasOldValue;
            HasNewValue = hasNewValue;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the explicit or automatically generated field descriptor.
        /// </summary>
        public DiffField Field { get; }

        /// <summary>
        /// Gets the raw old value, or null when missing.
        /// </summary>
        public object OldValue { get; }

        /// <summary>
        /// Gets the raw new value, or null when missing.
        /// </summary>
        public object NewValue { get; }

        /// <summary>
        /// Gets whether the old record contains this field.
        /// </summary>
        public bool HasOldValue { get; }

        /// <summary>
        /// Gets whether the new record contains this field.
        /// </summary>
        public bool HasNewValue { get; }

        /// <summary>
        /// Gets whether presence differs or object.Equals reports unequal values.
        /// </summary>
        public bool IsChanged => HasOldValue != HasNewValue || !Equals(OldValue, NewValue);

        #endregion

    }
}
