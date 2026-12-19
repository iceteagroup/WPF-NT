// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;
using System.Windows.Media;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls
{
    /// <summary>
    /// Describes a participant and recorded decision in an approval workflow.
    /// </summary>
    /// <remarks>
    /// A step belongs to one collection. Image instances remain owned by the application.
    /// Date is optional and displayed in the current server culture without time-zone conversion.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    trail.Steps.Add(new ApprovalStep { Text = "Leila Costa", State = ApprovalState.Pending });
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
    public class ApprovalStep : INotifyPropertyChanged
    {

        #region Events

        /// <summary>
        /// Occurs when a step property changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the participant name as plain text.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The participant name.")]
        [Localizable(true)]
        public string Text
        {
            get => text;
            set
            {
                value ??= "";
                Set(ref text, value);
            }
        }

        /// <summary>
        /// Gets or sets optional plain-text participant details.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Optional participant details.")]
        [Localizable(true)]
        public string SubText
        {
            get => subText;
            set
            {
                value ??= "";
                Set(ref subText, value);
            }
        }

        /// <summary>
        /// Gets or sets the portrait. The application retains ownership of the image.
        /// </summary>
        [DefaultValue(null), Category("Appearance"), Description("The portrait image, owned by the application.")]
        public ImageSource Image
        {
            get => image;
            set
            {
                Set(ref image, value);
            }
        }

        /// <summary>
        /// Gets or sets the workflow state. Changing it never advances another step.
        /// </summary>
        [DefaultValue(ApprovalState.Waiting), Category("Appearance"), Description("The recorded workflow state.")]
        public ApprovalState State
        {
            get => state;
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(ApprovalState));
                Set(ref state, value);
            }
        }

        /// <summary>
        /// Gets or sets the recorded decision or pending date, displayed without time-zone conversion.
        /// </summary>
        [DefaultValue(null), Category("Appearance"), Description("Optional decision or pending date; no time-zone conversion is applied.")]
        public DateTime? Date
        {
            get => date;
            set
            {
                Set(ref date, value);
            }
        }

        /// <summary>
        /// Gets or sets a plain-text comment. Markup is displayed literally.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The plain-text participant comment.")]
        [Localizable(true)]
        public string Comment
        {
            get => comment;
            set
            {
                value ??= "";
                Set(ref comment, value);
            }
        }

        #endregion

        #region Implementation

        private string text = "";
        private string subText = "";
        private ImageSource image = null;
        private ApprovalState state = ApprovalState.Waiting;
        private DateTime? date = null;
        private string comment = "";

        internal string Key { get; } = Guid.NewGuid().ToString("N");
        internal ApprovalStepCollection Owner { get; set; }

        private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        #endregion

    }
}
