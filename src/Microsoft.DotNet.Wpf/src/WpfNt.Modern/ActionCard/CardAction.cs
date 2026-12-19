// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Describes one command displayed by an ActionCard.
    /// </summary>
    /// <remarks>
    /// A command belongs to one collection at a time. Name identifies the command in application code;
    /// the client sends a separate stable identifier, so duplicate names remain distinguishable.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    card.Actions.Add(new CardAction { Name = "run", Text = "Run now", Primary = true });
    ///    card.ActionClick += (sender, e) => MessageBox.Show(e.Action.Name);
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
    public class CardAction : INotifyPropertyChanged
    {

        #region Events

        /// <summary>
        /// Occurs after a property changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        internal readonly string Key = Guid.NewGuid().ToString("N");
        internal CardActionCollection Owner;

        /// <summary>
        /// Gets or sets plain-text command label.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), NotifyParentProperty(true), Localizable(true)]
        [Description("The plain-text command label.")]
        public string Text
        {
            get => text;
            set { value ??= ""; if (text == value) return; text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
        }

        /// <summary>
        /// Gets or sets image source URL or theme image name for the command.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), NotifyParentProperty(true)]
        [Description("The command icon URL or theme image name.")]
        public string Icon
        {
            get => icon;
            set { value ??= ""; if (icon == value) return; icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
        }

        /// <summary>
        /// Gets or sets application-defined command identifier retained on the server.
        /// </summary>
        [Category("Data"), DefaultValue(""), NotifyParentProperty(true)]
        [Description("The application-defined command identifier.")]
        public string Name
        {
            get => name;
            set { value ??= ""; if (name == value) return; name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); }
        }

        /// <summary>
        /// Gets or sets whether the command uses the primary action appearance.
        /// </summary>
        [Category("Appearance"), DefaultValue(false), NotifyParentProperty(true)]
        [Description("Whether this command uses the primary appearance.")]
        public bool Primary
        {
            get => primary;
            set { if (primary == value) return; primary = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Primary))); }
        }

        /// <summary>
        /// Gets or sets whether the user can invoke the command.
        /// </summary>
        [Category("Behavior"), DefaultValue(true), NotifyParentProperty(true)]
        [Description("Whether this command can be invoked.")]
        public bool Enabled
        {
            get => enabled;
            set { if (enabled == value) return; enabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled))); }
        }

        #endregion

        #region Implementation

        private string text = "", icon = "", name = "";
        private bool primary, enabled = true;

        #endregion

    }
}
