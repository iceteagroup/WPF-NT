// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Globalization;
using System.Linq;

namespace System.Windows.Controls
{

    /// <summary>
    /// Compares named fields of two records and displays their old and new values.
    /// </summary>
    /// <remarks>
    /// Supports string-keyed IDictionary records, generic string/object dictionaries and readable
    /// component-model properties. Names use ordinal, case-sensitive matching. Empty Fields discovers
    /// the sorted union of both records' browsable properties or keys; explicit Fields preserves order.
    /// Equality uses object.Equals without coercion or recursive comparison. Missing differs from null.
    /// Objects are application-owned and are not observed; call RefreshComparison after in-place edits.
    /// Property getter or format errors propagate to the caller. Only formatted text is sent to the browser.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var viewer = new DiffViewer {
    ///        OldValue = new { Stage = "Proposal", Amount = 212000m },
    ///        NewValue = new { Stage = "Negotiation", Amount = 248000m },
    ///        AllowRevert = true
    ///    };
    ///    viewer.Fields.Add(new DiffField { Name = "Amount", Format = "{0:C0}" });
    ///    viewer.RevertClick += (sender, e) => Console.WriteLine(e.Field.Name);
    /// ]]>
    /// </code>
    /// </example>
    [DefaultProperty(nameof(Fields)), DefaultEvent(nameof(FieldClick))]
    [Description("Compares fields of two record versions.")]
    [System.Windows.Markup.ContentProperty(nameof(Fields))]
    [Category("Modern")]
    [System.ComponentModel.ToolboxItem(true)]
    public partial class DiffViewer : WorkflowControl
    {

        #region Dependency properties

        /// <summary>Identifies the <see cref="ShowUnchanged"/> dependency property.</summary>
        public static readonly DependencyProperty ShowUnchangedProperty = ViewProperty<DiffViewer>(nameof(ShowUnchanged), typeof(bool), true, (d, e) => ((DiffViewer)d).RefreshComparison(), twoWay: true);

        /// <summary>Identifies the <see cref="AllowRevert"/> dependency property.</summary>
        public static readonly DependencyProperty AllowRevertProperty = ViewProperty<DiffViewer>(nameof(AllowRevert), typeof(bool), false, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="Mode"/> dependency property.</summary>
        public static readonly DependencyProperty ModeProperty = ViewProperty<DiffViewer>(nameof(Mode), typeof(DiffViewerMode), DiffViewerMode.SideBySide, (d, e) => ((DiffViewer)d).RefreshComparison(), IsDefined<DiffViewerMode>);

        /// <summary>Identifies the <see cref="MissingText"/> dependency property.</summary>
        public static readonly DependencyProperty MissingTextProperty = ViewProperty<DiffViewer>(nameof(MissingText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="NullText"/> dependency property.</summary>
        public static readonly DependencyProperty NullTextProperty = ViewProperty<DiffViewer>(nameof(NullText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="RevertText"/> dependency property.</summary>
        public static readonly DependencyProperty RevertTextProperty = ViewProperty<DiffViewer>(nameof(RevertText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="UnchangedText"/> dependency property.</summary>
        public static readonly DependencyProperty UnchangedTextProperty = ViewProperty<DiffViewer>(nameof(UnchangedText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="ChangesText"/> dependency property.</summary>
        public static readonly DependencyProperty ChangesTextProperty = ViewProperty<DiffViewer>(nameof(ChangesText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="ShowText"/> dependency property.</summary>
        public static readonly DependencyProperty ShowTextProperty = ViewProperty<DiffViewer>(nameof(ShowText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="HideText"/> dependency property.</summary>
        public static readonly DependencyProperty HideTextProperty = ViewProperty<DiffViewer>(nameof(HideText), typeof(string), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="OldValue"/> dependency property.</summary>
        public static readonly DependencyProperty OldValueProperty = ViewProperty<DiffViewer>(nameof(OldValue), typeof(object), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="NewValue"/> dependency property.</summary>
        public static readonly DependencyProperty NewValueProperty = ViewProperty<DiffViewer>(nameof(NewValue), typeof(object), null, (d, e) => ((DiffViewer)d).RefreshComparison());

        /// <summary>Identifies the <see cref="Caption"/> dependency property.</summary>
        public static readonly DependencyProperty CaptionProperty = ViewProperty<DiffViewer>(nameof(Caption), typeof(string), "", (d, e) => ((DiffViewer)d).RefreshComparison(), coerce: (d, v) => v ?? "");

        /// <summary>Identifies the <see cref="Text"/> dependency property.</summary>
        public static readonly DependencyProperty TextProperty = ViewProperty<DiffViewer>(nameof(Text), typeof(string), "", null, coerce: (d, v) => v ?? "");

        #endregion

        #region Constructors

        static DiffViewer()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(DiffViewer), new FrameworkPropertyMetadata(typeof(DiffViewer)));
        }

        /// <summary>
        /// Creates a comparison with automatic fields and unchanged rows visible.
        /// </summary>
        public DiffViewer()
        {
            Fields.Changed += FieldsChanged;
        }

        #endregion

        #region Events

        /// <summary>
        /// Occurs when a displayed field is activated by mouse or keyboard.
        /// </summary>
        [Category("Action"), Description("Occurs when a displayed field is activated.")]
        public event EventHandler<DiffFieldEventArgs> FieldClick;

        /// <summary>
        /// Raises FieldClick.
        /// </summary>
        /// <param name="e">The rendered field comparison.</param>
        protected virtual void OnFieldClick(DiffFieldEventArgs e) =>
            FieldClick?.Invoke(this, e);

        /// <summary>
        /// Occurs when a changed field requests a revert; neither record is modified.
        /// </summary>
        [Category("Action"), Description("Requests a field revert without modifying either record.")]
        public event EventHandler<DiffFieldEventArgs> RevertClick;

        /// <summary>
        /// Raises RevertClick.
        /// </summary>
        /// <param name="e">The rendered field comparison.</param>
        protected virtual void OnRevertClick(DiffFieldEventArgs e) =>
            RevertClick?.Invoke(this, e);

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the plain-text title shown in the header.
        /// </summary>
        [DefaultValue(""), Bindable(true), Localizable(true), Category("Appearance"), Description("The plain-text title in the header.")]
        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value ?? "");
        }

        /// <summary>
        /// Gets or sets the old application-owned record. Null has no fields.
        /// </summary>
        [DefaultValue(null), Bindable(true), Category("Data"), Description("The old record.")]
        public object OldValue
        {
            get => GetValue(OldValueProperty);
            set
            {
                SetValue(OldValueProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the new application-owned record. Null has no fields.
        /// </summary>
        [DefaultValue(null), Bindable(true), Category("Data"), Description("The new record.")]
        public object NewValue
        {
            get => GetValue(NewValueProperty);
            set
            {
                SetValue(NewValueProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets whether unchanged fields are visible. The footer can toggle this property.
        /// </summary>
        [DefaultValue(true), Bindable(true), Category("Appearance"), Description("Whether unchanged fields are visible.")]
        public bool ShowUnchanged
        {
            get => (bool)GetValue(ShowUnchangedProperty);
            set
            {
                SetValue(ShowUnchangedProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets whether changed fields offer a revert request button.
        /// </summary>
        [DefaultValue(false), Bindable(true), Category("Behavior"), Description("Whether changed fields offer revert requests.")]
        public bool AllowRevert
        {
            get => (bool)GetValue(AllowRevertProperty);
            set
            {
                SetValue(AllowRevertProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the plain-text footer caption, for example the editor and timestamp.
        /// </summary>
        [DefaultValue(""), Bindable(true), Category("Appearance"), Description("The plain-text audit caption in the footer.")]
        public string Caption
        {
            get => (string)GetValue(CaptionProperty);
            set
            {
                SetValue(CaptionProperty, value ?? "");
            }
        }

        /// <summary>
        /// Gets the ordered field descriptors. Empty enables automatic discovery.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        [Category("Data"), Description("Ordered fields; empty discovers fields automatically.")]
        public DiffFieldCollection Fields { get; } = new DiffFieldCollection();

        /// <summary>
        /// Gets or sets the value layout. The default is SideBySide.
        /// </summary>
        [DefaultValue(DiffViewerMode.SideBySide)]
        [Category("Appearance"), Description("The arrangement of old and new values.")]
        public DiffViewerMode Mode
        {
            get => (DiffViewerMode)GetValue(ModeProperty);
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(DiffViewerMode));
                SetValue(ModeProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets exact field names excluded from both automatic and explicit fields.
        /// </summary>
        /// <remarks>
        /// The array is copied on assignment and retrieval. Null resets to an empty array.
        /// </remarks>
        [Category("Data"), Description("Exact field names excluded from comparison.")]
        public string[] IgnoreFields
        {
            get => (string[])ignoreFields.Clone();
            set { ignoreFields = value?.Where(x => x != null).Distinct(StringComparer.Ordinal).ToArray() ?? Array.Empty<string>(); RefreshComparison(); }
        }

        /// <summary>
        /// Gets or sets the text displayed for an absent field.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides MissingText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string MissingText
        {
            get => (string)GetValue(MissingTextProperty);
            set
            {
                SetValue(MissingTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the text displayed for a null field value.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides NullText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string NullText
        {
            get => (string)GetValue(NullTextProperty);
            set
            {
                SetValue(NullTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the revert button tooltip.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides RevertText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string RevertText
        {
            get => (string)GetValue(RevertTextProperty);
            set
            {
                SetValue(RevertTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the caption for an unchanged field.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides UnchangedText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string UnchangedText
        {
            get => (string)GetValue(UnchangedTextProperty);
            set
            {
                SetValue(UnchangedTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the composite format for the changed-field count.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// The composite format placeholder <c>{0}</c> is the number of changed, nonignored fields.
        /// Formatting uses <see cref="CultureInfo.CurrentCulture" />; translation selection uses
        /// <see cref="CultureInfo.CurrentUICulture" />. Literal braces must be escaped as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    var control = new DiffViewer();
        ///    control.ChangesText = "{0} modified fields";
        ///    control.ChangesText = null; // Restore the built-in localized text.
        /// ]]>
        /// </code>
        /// </example>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides ChangesText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string ChangesText
        {
            get => (string)GetValue(ChangesTextProperty);
            set
            {
                SetValue(ChangesTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the composite format for the show-unchanged button caption.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// The composite format placeholder <c>{0}</c> is the number of unchanged, nonignored fields.
        /// Formatting uses <see cref="CultureInfo.CurrentCulture" />. Literal braces must be escaped as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides ShowText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string ShowText
        {
            get => (string)GetValue(ShowTextProperty);
            set
            {
                SetValue(ShowTextProperty, value);
            }
        }

        /// <summary>
        /// Gets or sets the composite format for the hide-unchanged button caption.
        /// </summary>
        /// <remarks>
        /// The default is null, which uses the built-in text for the current UI culture.
        /// An empty string suppresses the text without disabling the operation.
        /// The composite format placeholder <c>{0}</c> is the number of unchanged, nonignored fields.
        /// Formatting uses <see cref="CultureInfo.CurrentCulture" />. Literal braces must be escaped as <c>{{</c> and <c>}}</c>.
        /// </remarks>
        [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides HideText. Null uses the built-in localized text; an empty string suppresses the text.")]
        public string HideText
        {
            get => (string)GetValue(HideTextProperty);
            set
            {
                SetValue(HideTextProperty, value);
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Invalidates the rendered comparison after in-place changes to either record.
        /// </summary>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    newRecord["Stage"] = "Approved";
        ///    viewer.RefreshComparison();
        /// ]]>
        /// </code>
        /// </example>
        public void RefreshComparison()
        {
            unchecked { revision++; }
            snapshot = Array.Empty<DiffFieldEventArgs>();
            UpdateView();
        }


        #endregion

        #region Implementation
        private string[] ignoreFields = Array.Empty<string>();
        private int revision;
        private DiffFieldEventArgs[] snapshot = Array.Empty<DiffFieldEventArgs>();

        internal override double DefaultWidth => 560;

        private bool ShouldSerializeFields() => Fields.Count > 0;

        private bool ShouldSerializeIgnoreFields() => ignoreFields.Length > 0;

        private void ResetIgnoreFields() => IgnoreFields = null;

        private void FieldsChanged(object sender, EventArgs e) => RefreshComparison();

        private string Localize(string key) => ControlText.Get("DiffViewerDefault" + key,
            key switch
            {
                "MissingText" => MissingText,
                "NullText" => NullText,
                "RevertText" => RevertText,
                "UnchangedText" => UnchangedText,
                "ChangesText" => ChangesText,
                "ShowText" => ShowText,
                "HideText" => HideText,
                _ => null
            });

        private static IEnumerable<string> Names(object record)
        {
            if (record == null) return Array.Empty<string>();
            if (record is IDictionary dictionary) return dictionary.Keys.Cast<object>().OfType<string>();
            if (record is IDictionary<string, object> generic) return generic.Keys;
            return System.Windows.Controls.Modern.DataMembers.Of(record).Cast<PropertyDescriptor>().Where(p => p.IsBrowsable &&
                !System.Windows.Controls.Modern.DataMembers.IsIndexer(record, p.Name)).Select(p => p.Name);
        }

        private static bool Read(object record, string name, out object value)
        {
            value = null;
            if (record == null) return false;
            if (record is IDictionary dictionary)
            {
                foreach (var key in dictionary.Keys)
                    if (key is string text && string.Equals(text, name, StringComparison.Ordinal)) { value = dictionary[key]; return true; }
                return false;
            }
            if (record is IDictionary<string, object> generic)
            {
                foreach (var pair in generic)
                    if (string.Equals(pair.Key, name, StringComparison.Ordinal)) { value = pair.Value; return true; }
                return false;
            }
            var property = System.Windows.Controls.Modern.DataMembers.Of(record).Find(name, false);
            if (property == null || System.Windows.Controls.Modern.DataMembers.IsIndexer(record, name)) return false;
            value = property.GetValue(record);
            return true;
        }

        private DiffFieldEventArgs[] BuildComparison()
        {
            IEnumerable<DiffField> fields = Fields.Count > 0 ? Fields : Names(OldValue).Concat(Names(NewValue))
                .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).Select(n => new DiffField { Name = n });
            return fields.Where(f => !string.IsNullOrEmpty(f.Name) && !ignoreFields.Contains(f.Name, StringComparer.Ordinal))
                .Select(f => {
                    bool hasOld = Read(OldValue, f.Name, out object old);
                    bool hasNew = Read(NewValue, f.Name, out object current);
                    return new DiffFieldEventArgs(f, old, current, hasOld, hasNew);
                }).ToArray();
        }

        private string FormatValue(object value, bool present, string format)
        {
            if (!present) return Localize("MissingText");
            if (value == null) return Localize("NullText");
            return string.IsNullOrEmpty(format) ? Convert.ToString(value, CultureInfo.CurrentCulture) :
                string.Format(CultureInfo.CurrentCulture, format, value);
        }

        // The web widget sends the row index with its events; the painted rows pass it directly.
        private DiffFieldEventArgs ReadField(int index)
        {
            if (!IsEnabled || index < 0 || index >= snapshot.Length) return null;
            var field = snapshot[index];
            return ShowUnchanged || field.IsChanged ? field : null;
        }

        private void ProcessFieldClick(int index)
        {
            var field = ReadField(index);
            if (field != null) OnFieldClick(field);
        }

        private void ProcessRevertClick(int index)
        {
            var field = ReadField(index);
            if (field != null && field.IsChanged && AllowRevert && field.Field.AllowRevert) OnRevertClick(field);
        }

        private void ProcessToggleUnchanged()
        {
            if (!IsEnabled) return;
            ShowUnchanged = !ShowUnchanged;
        }

        #endregion


    }
}
