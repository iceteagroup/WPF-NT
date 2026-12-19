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
    /// Specifies the editor and accepted literal format of a reusable filter field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="FilterFieldType.Text" />, <see cref="FilterFieldType.Number" />, <see cref="FilterFieldType.Date" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum FilterFieldType
    {
        /// <summary>
        /// Free text.
        /// </summary>
        Text,

        /// <summary>
        /// An invariant finite number.
        /// </summary>
        Number,

        /// <summary>
        /// A calendar date in yyyy-MM-dd format.
        /// </summary>
        Date,

        /// <summary>
        /// A true or false value.
        /// </summary>
        Boolean,

        /// <summary>
        /// One of the declared choice values.
        /// </summary>
        Choice,

    }

    /// <summary>
    /// Immutable field metadata reusable by query and filter editors.
    /// </summary>
    /// <remarks>
    /// Replace the collection entry to change metadata. Name is a stable identifier,
    /// while Text is its display caption. Choice strings are both keys and captions.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    builder.Fields.Add(new FilterField("Status", "Status", FilterFieldType.Choice,
    ///        new[] { "Healthy", "Critical" }));
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public sealed class FilterField
    {

        #region Constructors

        /// <summary>
        /// Creates reusable, immutable field metadata.
        /// </summary>
        /// <param name="name">Unique, nonempty field key.</param>
        /// <param name="text">Display caption.</param>
        /// <param name="type">Editor data type.</param>
        /// <param name="choices">Allowed values for Choice fields.</param>
        public FilterField(string name, string text, FilterFieldType type = FilterFieldType.Text, string[] choices = null)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 128) throw new ArgumentException("A field name must contain 1 to 128 characters.", nameof(name));
            if (!Enum.IsDefined(type)) throw new InvalidEnumArgumentException(nameof(type), (int)type, typeof(FilterFieldType));
            var options = choices == null ? Array.Empty<string>() : (string[])choices.Clone();
            if (options.Any(x => x == null) || options.Distinct(StringComparer.Ordinal).Count() != options.Length || options.Length > 256)
                throw new ArgumentException("Choices must be unique, non-null, and contain at most 256 entries.", nameof(choices));
            if (type == FilterFieldType.Choice && options.Length == 0) throw new ArgumentException("Choice fields require values.", nameof(choices));
            Name = name;
            Text = text ?? name;
            Type = type;
            Choices = Array.AsReadOnly(options);
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the stable field key.
        /// </summary>
        [Category("Data"), Description("The unique field identifier.")]
        public string Name { get; }

        /// <summary>
        /// Gets the display caption.
        /// </summary>
        [Category("Data"), Description("The field display caption.")]
        public string Text { get; }

        /// <summary>
        /// Gets the editor data type.
        /// </summary>
        [Category("Data"), Description("The field editor and literal data type.")]
        public FilterFieldType Type { get; }

        /// <summary>
        /// Gets immutable allowed values for a choice field.
        /// </summary>
        [Category("Data"), Description("The immutable allowed values for a choice field.")]
        public ReadOnlyCollection<string> Choices { get; }

        #endregion

    }

    /// <summary>
    /// Contains uniquely named field definitions reusable by filter controls.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var fields = new FilterFieldCollection();
    ///    fields.Add(new FilterField("CPU", "CPU", FilterFieldType.Number));
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="Collection{FilterField}" />.
    /// </para>
    /// </remarks>
    public sealed class FilterFieldCollection : Collection<FilterField>
    {

        #region Constructors

        /// <summary>
        /// Creates an empty field collection.
        /// </summary>
        public FilterFieldCollection() { }

        #endregion

        #region Implementation

        internal Action Validate;
        internal Action Changed;

        private void Change(Action apply, Action undo)
        {
            apply();
            try
            {
                if (Count > 256 || this.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != Count)
                    throw new ArgumentException("At most 256 uniquely named fields are allowed.");
                Validate?.Invoke();
            }
            catch { undo(); throw; }
            Changed?.Invoke();
        }

        /// <inheritdoc />
        protected override void InsertItem(int index, FilterField item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            Change(() => base.InsertItem(index, item), () => base.RemoveItem(index));
        }

        /// <inheritdoc />
        protected override void SetItem(int index, FilterField item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            var old = this[index];
            Change(() => base.SetItem(index, item), () => base.SetItem(index, old));
        }

        /// <inheritdoc />
        protected override void RemoveItem(int index)
        {
            var old = this[index];
            Change(() => base.RemoveItem(index), () => base.InsertItem(index, old));
        }

        /// <inheritdoc />
        protected override void ClearItems()
        {
            var old = new List<FilterField>(this);
            Change(() => base.ClearItems(), () => { foreach (var item in old) base.InsertItem(Count, item); });
        }

        #endregion

    }
}
