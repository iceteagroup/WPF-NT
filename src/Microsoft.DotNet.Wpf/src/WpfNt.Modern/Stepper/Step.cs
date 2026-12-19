// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;
namespace System.Windows.Controls
{

    /// <summary>
    /// Describes an observable step in a wizard or process tracker.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    stepper.Steps.Add(new Step { Text = "Delivery", Description = "Choose a date", Optional = true });
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="INotifyPropertyChanged" />.
    /// </para>
    /// <list type="bullet">
    /// <item>
    /// <term><see cref="Text" /></term><description>
    /// Gets or sets the plain-text title.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Description" /></term><description>
    /// Gets or sets the optional plain-text detail.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Icon" /></term><description>
    /// Gets or sets the image URL or theme image replacing marker text.
    /// </description>
    /// </item>
    /// </list>
    /// </remarks>
    [TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
    public class Step : INotifyPropertyChanged
    {

        #region Events

        /// <summary>
        /// Occurs after a property changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the plain-text title.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The plain-text step title.")]
        [Localizable(true)]
        public string Text
        {
            get => text;
            set
            {
                value ??= "";
                if (text == value) return;
                text = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }

        /// <summary>
        /// Gets or sets the optional plain-text detail.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The optional plain-text detail below the title.")]
        [Localizable(true)]
        public string Description
        {
            get => description;
            set
            {
                value ??= "";
                if (description == value) return;
                description = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description)));
            }
        }

        /// <summary>
        /// Gets or sets the image URL or theme image replacing marker text.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("The image URL or theme image replacing the marker text.")]
        public string Icon
        {
            get => icon;
            set
            {
                value ??= "";
                if (icon == value) return;
                icon = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
            }
        }

        /// <summary>
        /// Gets or sets the stored process status; ActiveIndex temporarily overlays Active.
        /// </summary>
        [DefaultValue(StepState.Pending), Category("Appearance"), Description("The stored process status, temporarily overlaid by ActiveIndex.")]
        public StepState State
        {
            get => state;
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(StepState));
                if (state == value) return;
                state = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
            }
        }

        /// <summary>
        /// Gets or sets whether linear navigation may pass this step without completion.
        /// </summary>
        [DefaultValue(false), Category("Behavior"), Description("Whether linear navigation may pass this step without completion.")]
        public bool Optional
        {
            get => optional;
            set
            {
                if (optional == value) return;
                optional = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Optional)));
            }
        }
        internal string Key { get; } = Guid.NewGuid().ToString("N");
        internal StepCollection Owner { get; set; }

        #endregion

        #region Implementation

        private string text = "";
        private string description = "";
        private string icon = "";
        private StepState state = StepState.Pending;
        private bool optional = false;

        #endregion

    }
}
