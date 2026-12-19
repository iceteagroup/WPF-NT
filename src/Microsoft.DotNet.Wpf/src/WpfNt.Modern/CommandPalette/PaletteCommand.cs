// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Describes a searchable command or record in a CommandPalette.
    /// </summary>
    /// <remarks>
    /// Registered commands belong to one collection. Server query results may also contain unregistered commands.
    /// Tag is never sent to the browser. Text and descriptions are displayed literally.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    palette.Commands.Add(new PaletteCommand { Text = "Restart server", Category = "Actions", Tag = serverId });
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
    public class PaletteCommand : INotifyPropertyChanged
    {

        #region Events

        /// <summary>
        /// Occurs after a property changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets plain-text command title.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Plain-text command title.")]
        [Localizable(true)]
        public string Text
        {
            get => text;
            set { value ??= ""; if (Equals(text, value)) return; text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
        }

        /// <summary>
        /// Gets or sets plain-text secondary description.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Plain-text secondary description.")]
        [Localizable(true)]
        public string Description
        {
            get => description;
            set { value ??= ""; if (Equals(description, value)) return; description = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Description))); }
        }

        /// <summary>
        /// Gets or sets image URL or theme image name.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Image URL or theme image name.")]
        [Localizable(true)]
        public string Icon
        {
            get => icon;
            set { value ??= ""; if (Equals(icon, value)) return; icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
        }

        /// <summary>
        /// Gets or sets category heading used to group results.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Category heading used to group results.")]
        [Localizable(true)]
        public string Category
        {
            get => category;
            set { value ??= ""; if (Equals(category, value)) return; category = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Category))); }
        }

        /// <summary>
        /// Gets or sets display-only shortcut hint; application code owns the actual shortcut.
        /// </summary>
        [DefaultValue(""), Category("Appearance"), Description("Display-only shortcut hint; application code owns the binding.")]
        [Localizable(true)]
        public string Shortcut
        {
            get => shortcut;
            set { value ??= ""; if (Equals(shortcut, value)) return; shortcut = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shortcut))); }
        }

        /// <summary>
        /// Gets or sets additional search terms separated by spaces.
        /// </summary>
        [DefaultValue(""), Category("Data"), Description("Additional search terms separated by spaces.")]
        [Localizable(true)]
        public string Keywords
        {
            get => keywords;
            set { value ??= ""; if (Equals(keywords, value)) return; keywords = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Keywords))); }
        }

        /// <summary>
        /// Gets or sets application data.
        /// </summary>
        [DefaultValue(null), Category("Data"), Description("Application data.")]
        public object Tag
        {
            get => tag;
            set { if (Equals(tag, value)) return; tag = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tag))); }
        }

        /// <summary>
        /// Gets or sets whether this command can be executed.
        /// </summary>
        [DefaultValue(true), Category("Behavior"), Description("Whether the command can be executed.")]
        public bool Enabled
        {
            get => enabled;
            set { if (Equals(enabled, value)) return; enabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled))); }
        }

        /// <summary>
        /// Gets or sets the command executed after <see cref="CommandPalette.CommandExecuted"/> when this item is chosen.
        /// </summary>
        [DefaultValue(null), Category("Behavior"), Description("The command executed when this item is chosen.")]
        public System.Windows.Input.ICommand Command
        {
            get => command;
            set { if (Equals(command, value)) return; command = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Command))); }
        }

        /// <summary>
        /// Gets or sets the parameter passed to <see cref="Command"/>.
        /// </summary>
        [DefaultValue(null), Category("Behavior"), Description("The parameter passed to Command.")]
        public object CommandParameter
        {
            get => commandParameter;
            set { if (Equals(commandParameter, value)) return; commandParameter = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CommandParameter))); }
        }

        private System.Windows.Input.ICommand command;
        private object commandParameter;

        internal string Key { get; } = Guid.NewGuid().ToString("N");
        internal CommandCollection Owner { get; set; }

        #endregion

        #region Implementation

        private string text = "";
        private string description = "";
        private string icon = "";
        private string category = "";
        private string shortcut = "";
        private string keywords = "";
        private object tag = null;
        private bool enabled = true;

        #endregion

    }
}
