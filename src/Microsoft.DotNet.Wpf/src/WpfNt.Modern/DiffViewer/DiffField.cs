// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Describes one named field and its presentation in a DiffViewer.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    viewer.Fields.Add(new DiffField { Name = "Amount", Text = "Value", Format = "{0:C0}" });
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <list type="bullet">
    /// <item>
    /// <term><see cref="Name" /></term><description>
    /// Gets or sets the exact, case-sensitive property or dictionary key. An empty name is omitted.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Text" /></term><description>
    /// Gets or sets the displayed field label. Empty uses Name.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Format" /></term><description>
    /// Gets or sets the composite format, such as {0:C0}, applied using the current culture.
    /// </description>
    /// </item>
    /// </list>
    /// </remarks>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public class DiffField
    {

        #region Events

        internal event EventHandler Changed;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the exact, case-sensitive property or dictionary key. An empty name is omitted.
        /// </summary>
        [DefaultValue(""), Category("Data"), Description("The exact property name or dictionary key.")]
        public string Name
        {
            get => name;
            set
            {
                value ??= "";
                if (name == value) return;
                name = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Gets or sets the displayed field label. Empty uses Name.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The display label; empty uses Name.")]
        public string Text
        {
            get => text;
            set
            {
                value ??= "";
                if (text == value) return;
                text = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Gets or sets the composite format, such as {0:C0}, applied using the current culture.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Composite display format using the current culture.")]
        public string Format
        {
            get => format;
            set
            {
                value ??= "";
                if (format == value) return;
                format = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Gets or sets whether this field permits revert requests when the viewer enables them.
        /// </summary>
        [DefaultValue(true), Category("Behavior"), Description("Whether this field permits revert requests.")]
        public bool AllowRevert
        {
            get => allowRevert;
            set
            {
                if (allowRevert == value) return;
                allowRevert = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        #endregion

        #region Implementation

        private string name = "";
        private string text = "";
        private string format = "";
        private bool allowRevert = true;

        #endregion

    }
}
