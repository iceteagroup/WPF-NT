// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace System.Windows.Controls
{
    /// <summary>
    /// Combines rules and child groups using conjunction or disjunction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="QueryLogic.And" />, <see cref="QueryLogic.Or" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum QueryLogic
    {
        /// <summary>
        /// Every child must match.
        /// </summary>
        And,

        /// <summary>
        /// At least one child must match.
        /// </summary>
        Or
    }

    /// <summary>
    /// Specifies a field comparison, validated against the field's type.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="QueryOperator.Equal" />, <see cref="QueryOperator.NotEqual" />, <see cref="QueryOperator.GreaterThan" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum QueryOperator
    {
        /// <summary>
        /// Matches the value.
        /// </summary>
        Equal,

        /// <summary>
        /// Does not match the value.
        /// </summary>
        NotEqual,

        /// <summary>
        /// Is greater than the value.
        /// </summary>
        GreaterThan,

        /// <summary>
        /// Is greater than or equal to the value.
        /// </summary>
        GreaterThanOrEqual,

        /// <summary>
        /// Is less than the value.
        /// </summary>
        LessThan,

        /// <summary>
        /// Is less than or equal to the value.
        /// </summary>
        LessThanOrEqual,

        /// <summary>
        /// Contains the specified text.
        /// </summary>
        Contains,

        /// <summary>
        /// Starts with the specified text.
        /// </summary>
        StartsWith,

        /// <summary>
        /// Has no value.
        /// </summary>
        IsNull,

        /// <summary>
        /// Has a value.
        /// </summary>
        IsNotNull,

    }

    /// <summary>
    /// One comparison in a QueryBuilder tree.
    /// </summary>
    /// <remarks>
    /// Values are strings: invariant numbers, yyyy-MM-dd dates, true/false booleans,
    /// or literal text and choice keys. Attached rules validate each edit atomically.
    /// Use a new QueryRule to change field, operator, and value together.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    builder.Root.Rules.Add(new QueryRule("CPU", QueryOperator.GreaterThan, "80"));
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public sealed class QueryRule
    {

        #region Constructors

        /// <summary>
        /// Creates an unattached comparison.
        /// </summary>
        /// <param name="field">Stable field name.</param>
        /// <param name="comparison">Comparison operator.</param>
        /// <param name="value">Invariant literal, or null for a null comparison.</param>
        public QueryRule(string field, QueryOperator comparison = QueryOperator.Equal, string value = "")
        {
            this.fieldName = field ?? throw new ArgumentNullException(nameof(field));
            this.comparison = comparison;
            this.literal = value;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the stable field name.
        /// </summary>
        [Category("Data"), Description("The stable field key used by this rule.")]
        public string Field
        {
            get => fieldName;
            set
            {
                var old = fieldName;
                if (Equals(old, value)) return;
                Change(() => fieldName = value, () => fieldName = old);
            }
        }

        /// <summary>
        /// Gets or sets the comparison operator.
        /// </summary>
        [Category("Data"), Description("The comparison applied to the field value.")]
        public QueryOperator Operator
        {
            get => comparison;
            set
            {
                var old = comparison;
                if (Equals(old, value)) return;
                Change(() => comparison = value, () => comparison = old);
            }
        }

        /// <summary>
        /// Gets or sets the invariant literal value.
        /// </summary>
        [Category("Data"), Description("The invariant literal string compared with the field.")]
        public string Value
        {
            get => literal;
            set
            {
                var old = literal;
                if (Equals(old, value)) return;
                Change(() => literal = value, () => literal = old);
            }
        }

        #endregion

        #region Implementation

        private string fieldName;
        private QueryOperator comparison;
        private string literal;
        internal Action Validate;
        internal Action Changed;
        internal object Owner;

        private void Change(Action apply, Action undo)
        {
            apply();
            try { Validate?.Invoke(); } catch { undo(); throw; }
            Changed?.Invoke();
        }

        #endregion

    }

    /// <summary>
    /// A nested group of rules and child groups.
    /// </summary>
    /// <remarks>
    /// A group can belong to only one tree. The root has depth zero. Attached edits
    /// refresh the control automatically; invalid edits leave the previous tree intact.
    /// Empty groups are retained in JSON and omitted from the expression preview.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var group = new QueryGroup { Logic = QueryLogic.Or };
    ///    group.Rules.Add(new QueryRule("Region", QueryOperator.Equal, "EU"));
    ///    group.Rules.Add(new QueryRule("Region", QueryOperator.Equal, "APAC"));
    ///    builder.Root.Groups.Add(group);
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public sealed class QueryGroup
    {

        #region Constructors

        /// <summary>
        /// Creates an empty AND group.
        /// </summary>
        public QueryGroup()
        {
            Rules = new QueryRuleCollection(Change);
            Groups = new QueryGroupCollection(Change);
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the conjunction for every rule and child group.
        /// </summary>
        [DefaultValue(QueryLogic.And), Category("Data"), Description("Combines the rules and child groups using AND or OR.")]
        public QueryLogic Logic
        {
            get => logic;
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(QueryLogic));
                if (logic == value) return;
                var old = logic;
                Change(() => logic = value, () => logic = old);
            }
        }

        /// <summary>
        /// Gets the rules evaluated before child groups in the expression preview.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Rules belonging directly to this group.")]
        public QueryRuleCollection Rules { get; }

        /// <summary>
        /// Gets the nested groups.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Nested child groups.")]
        public QueryGroupCollection Groups { get; }

        #endregion

        #region Implementation

        private QueryLogic logic;
        internal Action Validate;
        internal Action Changed;
        internal object Owner;

        private void Change(Action apply, Action undo)
        {
            apply();
            try { Validate?.Invoke(); } catch { undo(); throw; }
            Changed?.Invoke();
        }

        #endregion

    }

    /// <summary>
    /// An ordered collection of queryrules owned by a QueryGroup.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    builder.Root.Rules.Add(new QueryRule("Status", QueryOperator.Equal, "Critical"));
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="Collection{QueryRule}" />.
    /// </para>
    /// </remarks>
    public sealed class QueryRuleCollection : Collection<QueryRule>
    {

        #region Implementation

        private readonly Action<Action, Action> change;

        internal QueryRuleCollection(Action<Action, Action> change) => this.change = change;

        /// <inheritdoc />
        protected override void InsertItem(int index, QueryRule item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            change(() => base.InsertItem(index, item), () => base.RemoveItem(index));
        }

        /// <inheritdoc />
        protected override void SetItem(int index, QueryRule item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            var old = this[index];
            change(() => base.SetItem(index, item), () => base.SetItem(index, old));
        }

        /// <inheritdoc />
        protected override void RemoveItem(int index)
        {
            var old = this[index];
            change(() => base.RemoveItem(index), () => base.InsertItem(index, old));
        }

        /// <inheritdoc />
        protected override void ClearItems()
        {
            var old = new List<QueryRule>(this);
            change(() => base.ClearItems(), () => { foreach (var item in old) base.InsertItem(Count, item); });
        }

        #endregion

    }

    /// <summary>
    /// An ordered collection of querygroups owned by a QueryGroup.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    builder.Root.Groups.Add(new QueryGroup { Logic = QueryLogic.Or });
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="Collection{QueryGroup}" />.
    /// </para>
    /// </remarks>
    public sealed class QueryGroupCollection : Collection<QueryGroup>
    {

        #region Implementation

        private readonly Action<Action, Action> change;

        internal QueryGroupCollection(Action<Action, Action> change) => this.change = change;

        /// <inheritdoc />
        protected override void InsertItem(int index, QueryGroup item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            change(() => base.InsertItem(index, item), () => base.RemoveItem(index));
        }

        /// <inheritdoc />
        protected override void SetItem(int index, QueryGroup item)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(item));
            var old = this[index];
            change(() => base.SetItem(index, item), () => base.SetItem(index, old));
        }

        /// <inheritdoc />
        protected override void RemoveItem(int index)
        {
            var old = this[index];
            change(() => base.RemoveItem(index), () => base.InsertItem(index, old));
        }

        /// <inheritdoc />
        protected override void ClearItems()
        {
            var old = new List<QueryGroup>(this);
            change(() => base.ClearItems(), () => { foreach (var item in old) base.InsertItem(Count, item); });
        }

        #endregion

    }

    /// <summary>
    /// Identifies a rule added to or removed from the accepted query.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    builder.RuleAdded += (sender, e) => Console.WriteLine(e.Rule.Field);
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="EventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Rule" /> to access the event data.
    /// </para>
    /// </remarks>
    public sealed class QueryRuleEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Creates event data for a rule.
        /// </summary>
        /// <param name="rule">The added or removed rule.</param>
        public QueryRuleEventArgs(QueryRule rule) => Rule = rule ?? throw new ArgumentNullException(nameof(rule));

        #endregion

        #region Properties

        /// <summary>
        /// Gets the added or removed rule.
        /// </summary>
        public QueryRule Rule { get; }

        #endregion

    }
}
