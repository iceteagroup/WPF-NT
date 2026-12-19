// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace System.Windows.Controls
{
    /// <summary>
    /// Edits nested, typed AND/OR query rules with an optional expression preview.
    /// </summary>
    /// <remarks>
    /// Fields use the reusable FilterField model. All accepted edits are validated on the
    /// server. The expression is a display DSL, not executable SQL. Translate the model to
    /// parameterized queries in application code. Root depth is zero; MaxDepth counts child levels.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var builder = new QueryBuilder { Dock = DockStyle.Fill };
    ///    builder.Fields.Add(new FilterField("CPU", "CPU", FilterFieldType.Number));
    ///    builder.Root.Rules.Add(new QueryRule("CPU", QueryOperator.GreaterThan, "80"));
    ///    builder.QueryChanged += (sender, e) => Console.WriteLine(builder.ToExpression());
    ///    Controls.Add(builder);
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Root)), DefaultEvent(nameof(QueryChanged))]
    [Description("Edits nested AND/OR rule groups with typed field values.")]
    [System.Windows.Markup.ContentProperty(nameof(Fields))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class QueryBuilder : WorkflowControl
    {

        #region Dependency properties

        /// <summary>Identifies the <see cref="ShowPreview"/> dependency property.</summary>
        public static readonly DependencyProperty ShowPreviewProperty = ViewProperty<QueryBuilder>(nameof(ShowPreview), typeof(bool), true, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="AllText"/> dependency property.</summary>
        public static readonly DependencyProperty AllTextProperty = ViewProperty<QueryBuilder>(nameof(AllText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="AnyText"/> dependency property.</summary>
        public static readonly DependencyProperty AnyTextProperty = ViewProperty<QueryBuilder>(nameof(AnyText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="GroupConditionText"/> dependency property.</summary>
        public static readonly DependencyProperty GroupConditionTextProperty = ViewProperty<QueryBuilder>(nameof(GroupConditionText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="NestedGroupText"/> dependency property.</summary>
        public static readonly DependencyProperty NestedGroupTextProperty = ViewProperty<QueryBuilder>(nameof(NestedGroupText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="NoRulesText"/> dependency property.</summary>
        public static readonly DependencyProperty NoRulesTextProperty = ViewProperty<QueryBuilder>(nameof(NoRulesText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="AddRuleText"/> dependency property.</summary>
        public static readonly DependencyProperty AddRuleTextProperty = ViewProperty<QueryBuilder>(nameof(AddRuleText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="AddGroupText"/> dependency property.</summary>
        public static readonly DependencyProperty AddGroupTextProperty = ViewProperty<QueryBuilder>(nameof(AddGroupText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="EqualText"/> dependency property.</summary>
        public static readonly DependencyProperty EqualTextProperty = ViewProperty<QueryBuilder>(nameof(EqualText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="NotEqualText"/> dependency property.</summary>
        public static readonly DependencyProperty NotEqualTextProperty = ViewProperty<QueryBuilder>(nameof(NotEqualText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="ContainsText"/> dependency property.</summary>
        public static readonly DependencyProperty ContainsTextProperty = ViewProperty<QueryBuilder>(nameof(ContainsText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="StartsWithText"/> dependency property.</summary>
        public static readonly DependencyProperty StartsWithTextProperty = ViewProperty<QueryBuilder>(nameof(StartsWithText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="IsEmptyText"/> dependency property.</summary>
        public static readonly DependencyProperty IsEmptyTextProperty = ViewProperty<QueryBuilder>(nameof(IsEmptyText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="IsNotEmptyText"/> dependency property.</summary>
        public static readonly DependencyProperty IsNotEmptyTextProperty = ViewProperty<QueryBuilder>(nameof(IsNotEmptyText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="TrueText"/> dependency property.</summary>
        public static readonly DependencyProperty TrueTextProperty = ViewProperty<QueryBuilder>(nameof(TrueText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="FalseText"/> dependency property.</summary>
        public static readonly DependencyProperty FalseTextProperty = ViewProperty<QueryBuilder>(nameof(FalseText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="FieldAccessibleText"/> dependency property.</summary>
        public static readonly DependencyProperty FieldAccessibleTextProperty = ViewProperty<QueryBuilder>(nameof(FieldAccessibleText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="ComparisonAccessibleText"/> dependency property.</summary>
        public static readonly DependencyProperty ComparisonAccessibleTextProperty = ViewProperty<QueryBuilder>(nameof(ComparisonAccessibleText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="ValueAccessibleText"/> dependency property.</summary>
        public static readonly DependencyProperty ValueAccessibleTextProperty = ViewProperty<QueryBuilder>(nameof(ValueAccessibleText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="RemoveGroupText"/> dependency property.</summary>
        public static readonly DependencyProperty RemoveGroupTextProperty = ViewProperty<QueryBuilder>(nameof(RemoveGroupText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        /// <summary>Identifies the <see cref="RemoveRuleText"/> dependency property.</summary>
        public static readonly DependencyProperty RemoveRuleTextProperty = ViewProperty<QueryBuilder>(nameof(RemoveRuleText), typeof(string), null, (d, e) => ((QueryBuilder)d).RebuildView());

        #endregion

        #region Constructors

        static QueryBuilder()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(QueryBuilder), new FrameworkPropertyMetadata(typeof(QueryBuilder)));
        }

        /// <summary>
        /// Creates an empty AND query with up to three nested group levels.
        /// </summary>
        public QueryBuilder()
        {
            Fields = new FilterFieldCollection { Validate = () => ValidateTree(root), Changed = ModelChanged };
            Attach();
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs after an accepted query or field metadata change.
        /// </summary>
        [Category("Property Changed"), Description("Occurs after the accepted query or field metadata changes.")]
        public event EventHandler QueryChanged;

        /// <summary>
        /// Raises the QueryChanged event.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnQueryChanged(EventArgs e) =>
            QueryChanged?.Invoke(this, e);

        /// <summary>
        /// Occurs for each rule entering the query, including rules in a newly added group.
        /// </summary>
        [Category("Action"), Description("Occurs when a rule enters the query tree.")]
        public event EventHandler<QueryRuleEventArgs> RuleAdded;

        /// <summary>
        /// Raises the RuleAdded event.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnRuleAdded(QueryRuleEventArgs e) =>
            RuleAdded?.Invoke(this, e);

        /// <summary>
        /// Occurs for each rule leaving the query, including rules in a removed group.
        /// </summary>
        [Category("Action"), Description("Occurs when a rule leaves the query tree.")]
        public event EventHandler<QueryRuleEventArgs> RuleRemoved;

        /// <summary>
        /// Raises the RuleRemoved event.
        /// </summary>
        /// <param name="e">Event data.</param>
        protected virtual void OnRuleRemoved(QueryRuleEventArgs e) =>
            RuleRemoved?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets the shared field metadata. Removing a field used by a rule is rejected.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Reusable field definitions available in the query editor.")]
        public FilterFieldCollection Fields { get; }

        /// <summary>
        /// Gets or sets the live query tree.
        /// </summary>
        /// <remarks>
        /// Attached edits notify automatically. Invalid assignments and edits are rolled back.
        /// A group or rule cannot be shared between trees or occur twice in a tree. Replacing
        /// Root raises RuleRemoved for old rules and RuleAdded for new rules before QueryChanged.
        /// </remarks>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("The live, validated root query group.")]
        public QueryGroup Root
        {
            get => root;
            set
            {
                if (value == null)
                    throw new ArgumentNullException(nameof(value));
                if (ReferenceEquals(root, value)) return;
                ValidateTree(value);
                root = value;
                ModelChanged();
            }
        }

        /// <summary>
        /// Gets or sets the maximum child-group depth, from zero to sixteen. The root has depth zero.
        /// </summary>
        [DefaultValue(3), Category("Behavior"), Description("Maximum nested child-group depth; the root has depth zero.")]
        public int MaxDepth
        {
            get => maxDepth;
            set
            {
                if (value < 0 || value > 16) throw new ArgumentOutOfRangeException(nameof(value));
                if (maxDepth == value) return;
                int old = maxDepth;
                maxDepth = value;
                try { ValidateTree(root); } catch { maxDepth = old; throw; }
                revision++;
                RebuildView();
            }
        }

        /// <summary>
        /// Gets or sets whether to display the read-only expression preview.
        /// </summary>
        [DefaultValue(true), Category("Appearance"), Description("Shows the read-only expression preview.")]
        public bool ShowPreview
        {
            get => (bool)GetValue(ShowPreviewProperty);
            set => SetValue(ShowPreviewProperty, value);
        }

        /// <inheritdoc />
        internal override double DefaultWidth => 520;

        /// <summary>
        /// Gets or sets the localized override for the "ALL" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “ALL”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string AllText
        {
            get => (string)GetValue(AllTextProperty);
            set
            {
                SetValue(AllTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "ANY" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “ANY”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string AnyText
        {
            get => (string)GetValue(AnyTextProperty);
            set
            {
                SetValue(AnyTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "of the following are true" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “of the following are true”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string GroupConditionText
        {
            get => (string)GetValue(GroupConditionTextProperty);
            set
            {
                SetValue(GroupConditionTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "nested group" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “nested group”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string NestedGroupText
        {
            get => (string)GetValue(NestedGroupTextProperty);
            set
            {
                SetValue(NestedGroupTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "No rules" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No rules”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string NoRulesText
        {
            get => (string)GetValue(NoRulesTextProperty);
            set
            {
                SetValue(NoRulesTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "+ Rule" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “+ Rule”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string AddRuleText
        {
            get => (string)GetValue(AddRuleTextProperty);
            set
            {
                SetValue(AddRuleTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "+ Group" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “+ Group”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string AddGroupText
        {
            get => (string)GetValue(AddGroupTextProperty);
            set
            {
                SetValue(AddGroupTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "is" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “is”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string EqualText
        {
            get => (string)GetValue(EqualTextProperty);
            set
            {
                SetValue(EqualTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "is not" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “is not”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string NotEqualText
        {
            get => (string)GetValue(NotEqualTextProperty);
            set
            {
                SetValue(NotEqualTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "contains" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “contains”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string ContainsText
        {
            get => (string)GetValue(ContainsTextProperty);
            set
            {
                SetValue(ContainsTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "starts with" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “starts with”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string StartsWithText
        {
            get => (string)GetValue(StartsWithTextProperty);
            set
            {
                SetValue(StartsWithTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "is empty" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “is empty”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string IsEmptyText
        {
            get => (string)GetValue(IsEmptyTextProperty);
            set
            {
                SetValue(IsEmptyTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "is not empty" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “is not empty”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string IsNotEmptyText
        {
            get => (string)GetValue(IsNotEmptyTextProperty);
            set
            {
                SetValue(IsNotEmptyTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "true" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “true”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string TrueText
        {
            get => (string)GetValue(TrueTextProperty);
            set
            {
                SetValue(TrueTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "false" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “false”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string FalseText
        {
            get => (string)GetValue(FalseTextProperty);
            set
            {
                SetValue(FalseTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Field" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Field”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string FieldAccessibleText
        {
            get => (string)GetValue(FieldAccessibleTextProperty);
            set
            {
                SetValue(FieldAccessibleTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Comparison" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Comparison”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string ComparisonAccessibleText
        {
            get => (string)GetValue(ComparisonAccessibleTextProperty);
            set
            {
                SetValue(ComparisonAccessibleTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "{0} value" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// {0} is the field caption. Literal braces can be written as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} value”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string ValueAccessibleText
        {
            get => (string)GetValue(ValueAccessibleTextProperty);
            set
            {
                SetValue(ValueAccessibleTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Remove group" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Remove group”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string RemoveGroupText
        {
            get => (string)GetValue(RemoveGroupTextProperty);
            set
            {
                SetValue(RemoveGroupTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the localized override for the "Remove rule" text.
        /// </summary>
        /// <remarks>
        /// The default is null, which selects the built-in translation for the current UI culture.
        /// The getter returns the configured override. An empty string suppresses the text without changing the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Remove rule”. Null selects the current UI culture; an empty string suppresses the caption.")]
        public string RemoveRuleText
        {
            get => (string)GetValue(RemoveRuleTextProperty);
            set
            {
                SetValue(RemoveRuleTextProperty, value);
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Formats the query as a human-readable expression, omitting empty groups.
        /// </summary>
        /// <remarks>
        /// Field keys are bracketed with closing brackets escaped by doubling. Text, choice,
        /// and date literals are single-quoted with quotes doubled. Numeric and boolean literals
        /// are invariant. CONTAINS and STARTS WITH are display operators. An empty query returns
        /// an empty string. This is not a SQL, LINQ, or executable expression generator.
        /// </remarks>
        /// <returns>The display expression.</returns>
        public string ToExpression() => Expression(root);

        /// <summary>
        /// Serializes the rule tree using stable field keys and invariant string literals.
        /// </summary>
        /// <returns>A JSON object with logic, rules, and groups arrays; metadata is not included.</returns>
        public string ToJson()
        {
            // Written directly (no reflection-based serialization: trimming and NativeAOT safe), as
            // {"logic":..,"rules":[{"field":..,"operator":..,"value":..}],"groups":[..]}.
            using var stream = new System.IO.MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteGroup(writer, root);
            }

            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// Atomically replaces the query with a validated JSON tree.
        /// </summary>
        /// <remarks>
        /// Configure Fields before importing. Unknown fields, invalid operators and literals,
        /// extra properties, more than 512 nodes, and excess nesting are rejected. The existing
        /// query is preserved on failure. Payloads are limited to 1 MB of characters.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    string savedQuery = builder.ToJson();
        ///    builder.FromJson(savedQuery);
        /// ]]>
        /// </code>
        /// </example>
        /// <param name="json">JSON previously produced by ToJson, or the equivalent documented structure.</param>
        public void FromJson(string json)
        {
            if (json == null || json.Length > 1048576) throw new ArgumentException("Invalid query JSON size.", nameof(json));
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            int count = 0;
            Root = ParseGroup(document.RootElement, 0, ref count);
        }

        #endregion

        #region Implementation

        private QueryGroup root = new QueryGroup();
        private int maxDepth = 3;
        private int revision;
        private readonly HashSet<QueryGroup> attachedGroups = new HashSet<QueryGroup>();
        private readonly HashSet<QueryRule> attachedRules = new HashSet<QueryRule>();

        private void ValidateTree(QueryGroup candidate)
        {
            var seen = new HashSet<object>();
            void Visit(QueryGroup group, int depth)
            {
                if (depth > MaxDepth || !seen.Add(group) || seen.Count > 512 || (group.Owner != null && group.Owner != this))
                    throw new ArgumentException("The query exceeds MaxDepth, contains a cycle, or shares a node.");
                if (!Enum.IsDefined(group.Logic)) throw new ArgumentException("Invalid group logic.");
                foreach (var rule in group.Rules)
                {
                    if (!seen.Add(rule) || seen.Count > 512 || (rule.Owner != null && rule.Owner != this)) throw new ArgumentException("Rules cannot be shared; at most 512 nodes are allowed.");
                    ValidateRule(rule);
                }
                foreach (var child in group.Groups) Visit(child, depth + 1);
            }
            Visit(candidate, 0);
        }

        private void ValidateRule(QueryRule rule)
        {
            var field = Fields.FirstOrDefault(f => f.Name == rule.Field) ?? throw new ArgumentException("Unknown query field: " + rule.Field);
            if (!Enum.IsDefined(rule.Operator)) throw new ArgumentException("Unknown comparison.");
            bool ordered = rule.Operator >= QueryOperator.GreaterThan && rule.Operator <= QueryOperator.LessThanOrEqual;
            bool text = rule.Operator == QueryOperator.Contains || rule.Operator == QueryOperator.StartsWith;
            if (ordered && field.Type != FilterFieldType.Number && field.Type != FilterFieldType.Date) throw new ArgumentException("Ordered comparisons require a number or date field.");
            if (text && field.Type != FilterFieldType.Text) throw new ArgumentException("Text comparisons require a text field.");
            if (rule.Operator == QueryOperator.IsNull || rule.Operator == QueryOperator.IsNotNull) return;
            if (rule.Value == null || rule.Value.Length > 4096) throw new ArgumentException("A literal must contain at most 4096 characters.");
            bool valid = field.Type switch
            {
                FilterFieldType.Number => double.TryParse(rule.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number),
                FilterFieldType.Date => DateTime.TryParseExact(rule.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                FilterFieldType.Boolean => rule.Value == "true" || rule.Value == "false",
                FilterFieldType.Choice => field.Choices.Contains(rule.Value),
                _ => true
            };
            if (!valid) throw new ArgumentException("The literal does not match the field type or choices.");
        }

        private void Attach()
        {
            foreach (var group in attachedGroups) { group.Validate = null; group.Changed = null; group.Owner = null; }
            foreach (var rule in attachedRules) { rule.Validate = null; rule.Changed = null; rule.Owner = null; }
            attachedGroups.Clear();
            attachedRules.Clear();
            void Visit(QueryGroup group)
            {
                attachedGroups.Add(group);
                group.Owner = this;
                group.Validate = () => ValidateTree(root);
                group.Changed = ModelChanged;
                foreach (var rule in group.Rules)
                {
                    attachedRules.Add(rule);
                    rule.Owner = this;
                    rule.Validate = () => ValidateTree(root);
                    rule.Changed = ModelChanged;
                }
                foreach (var child in group.Groups) Visit(child);
            }
            Visit(root);
        }

        private void ModelChanged()
        {
            var old = attachedRules.ToArray();
            Attach();
            var removed = old.Where(r => !attachedRules.Contains(r)).ToArray();
            var added = attachedRules.Where(r => !old.Contains(r)).ToArray();
            revision++;
            RebuildView();
            foreach (var rule in removed) OnRuleRemoved(new QueryRuleEventArgs(rule));
            foreach (var rule in added) OnRuleAdded(new QueryRuleEventArgs(rule));
            OnQueryChanged(EventArgs.Empty);
        }

        private static void WriteGroup(Utf8JsonWriter writer, QueryGroup group)
        {
            writer.WriteStartObject();
            writer.WriteString("logic", group.Logic.ToString());
            writer.WriteStartArray("rules");
            foreach (QueryRule rule in group.Rules)
            {
                writer.WriteStartObject();
                writer.WriteString("field", rule.Field);
                writer.WriteString("operator", rule.Operator.ToString());
                writer.WriteString("value", rule.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("groups");
            foreach (QueryGroup child in group.Groups)
            {
                WriteGroup(writer, child);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private QueryGroup ParseGroup(JsonElement node, int depth, ref int count)
        {
            if (depth > MaxDepth || ++count > 512) throw new ArgumentException("Query limits exceeded.");
            CheckKeys(node, "logic", "rules", "groups");
            if (!Enum.TryParse<QueryLogic>(node.GetProperty("logic").GetString(), false, out var logic) || !Enum.IsDefined(logic)) throw new ArgumentException("Invalid logic.");
            var group = new QueryGroup { Logic = logic };
            foreach (var item in node.GetProperty("rules").EnumerateArray())
            {
                if (++count > 512) throw new ArgumentException("Query limits exceeded.");
                CheckKeys(item, "field", "operator", "value");
                if (!Enum.TryParse<QueryOperator>(item.GetProperty("operator").GetString(), false, out var op) || !Enum.IsDefined(op)) throw new ArgumentException("Invalid operator.");
                group.Rules.Add(new QueryRule(item.GetProperty("field").GetString(), op, item.GetProperty("value").GetString()));
            }
            foreach (var child in node.GetProperty("groups").EnumerateArray()) group.Groups.Add(ParseGroup(child, depth + 1, ref count));
            return group;
        }

        private static void CheckKeys(JsonElement node, params string[] keys)
        {
            if (node.ValueKind != JsonValueKind.Object) throw new ArgumentException("Expected an object.");
            var names = node.EnumerateObject().Select(x => x.Name).ToArray();
            if (names.Length != keys.Length || names.Distinct().Count() != keys.Length || names.Except(keys).Any()) throw new ArgumentException("Unexpected or missing query property.");
        }

        private string Expression(QueryGroup group)
        {
            var parts = group.Rules.Select(r =>
            {
                string field = "[" + r.Field.Replace("]", "]]") + "]";
                string op = r.Operator switch { QueryOperator.Equal => "=", QueryOperator.NotEqual => "!=", QueryOperator.GreaterThan => ">", QueryOperator.GreaterThanOrEqual => ">=", QueryOperator.LessThan => "<", QueryOperator.LessThanOrEqual => "<=", QueryOperator.Contains => "CONTAINS", QueryOperator.StartsWith => "STARTS WITH", QueryOperator.IsNull => "IS NULL", _ => "IS NOT NULL" };
                if (r.Operator == QueryOperator.IsNull || r.Operator == QueryOperator.IsNotNull) return field + " " + op;
                var type = Fields.First(f => f.Name == r.Field).Type;
                string literal = type == FilterFieldType.Number || type == FilterFieldType.Boolean ? r.Value : "'" + r.Value.Replace("'", "''") + "'";
                return field + " " + op + " " + literal;
            }).Concat(group.Groups.Select(Expression).Where(s => s.Length > 0)).ToArray();
            return parts.Length == 0 ? "" : "(" + string.Join(group.Logic == QueryLogic.And ? " AND " : " OR ", parts) + ")";
        }

        private QueryGroup ResolveGroup(string path)
        {
            var group = root;
            if (string.IsNullOrEmpty(path)) return group;
            var segments = path.Split('/');
            if (segments.Length > MaxDepth) throw new ArgumentException("Invalid group path.");
            foreach (string segment in segments)
            {
                if (!int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 0 || index >= group.Groups.Count) throw new ArgumentException("Invalid group path.");
                group = group.Groups[index];
            }
            return group;
        }

        // The web widget's "edit" event, sent by the editors of the view (Send).
        private void ProcessEdit(int version, string action, string path, int index = 0, string logic = null, string fieldName = null, string comparison = null, string literal = null)
        {
            if (!IsEnabled) return;
            try
            {
                if (version != revision) { RebuildView(); return; }
                var group = ResolveGroup(path);
                switch (action)
                {
                    case "logic":
                        if (!Enum.TryParse<QueryLogic>(logic, false, out var parsedLogic)) throw new ArgumentException("Invalid logic.");
                        group.Logic = parsedLogic; break;
                    case "addGroup": group.Groups.Add(new QueryGroup()); break;
                    case "removeGroup": if (index < 0 || index >= group.Groups.Count) throw new ArgumentException("Invalid item index."); group.Groups.RemoveAt(index); break;
                    case "removeRule": if (index < 0 || index >= group.Rules.Count) throw new ArgumentException("Invalid item index."); group.Rules.RemoveAt(index); break;
                    case "addRule":
                        if (Fields.Count == 0) return;
                        var field = Fields[0];
                        string initial = field.Type switch { FilterFieldType.Number => "0", FilterFieldType.Boolean => "false", FilterFieldType.Date => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), FilterFieldType.Choice => field.Choices[0], _ => "" };
                        group.Rules.Add(new QueryRule(field.Name, QueryOperator.Equal, initial)); break;
                    case "rule":
                        if (!Enum.TryParse<QueryOperator>(comparison, false, out var op)) throw new ArgumentException("Invalid operator.");
                        if (index < 0 || index >= group.Rules.Count) throw new ArgumentException("Invalid item index.");
                        var replacement = new QueryRule(fieldName, op, literal);
                        ValidateRule(replacement);
                        // Preserve identity and emit one QueryChanged for an edit, not remove/add events.
                        var existing = group.Rules[index];
                        existing.Validate = null;
                        existing.Changed = null;
                        existing.Field = replacement.Field;
                        existing.Operator = replacement.Operator;
                        existing.Value = replacement.Value;
                        ModelChanged(); break;
                }
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidCastException || error is FormatException || error is OverflowException)
            {
                // Re-send the accepted tree when client input is stale or invalid.
                RebuildView();
            }
        }

        /// <inheritdoc />

        #endregion


    }
}
