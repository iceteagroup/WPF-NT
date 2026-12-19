// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Maps source properties to the text and semantic colors of virtualized cards.
    /// </summary>
    /// <remarks>
    /// Empty mappings use the matching conventional name, when present. Nonempty mappings must identify
    /// an existing property. Values are converted using the current culture; tone values use enum names.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    list.DisplayMembers.Title = "JobName";
    ///    list.DisplayMembers.Description = "Details";
    ///    list.DisplayMembers.Badge = "Due";
    ///    list.DataSource = jobs;
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    public class ActionCardDisplayMembers : INotifyPropertyChanged
    {

        #region Events

        /// <summary>
        /// Occurs after a mapping changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.Title. Empty uses "Title" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.Title.")]
        public string Title
        {
            get => title;
            set => SetValue(ref title, value, nameof(Title));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.Description. Empty uses "Description" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.Description.")]
        public string Description
        {
            get => description;
            set => SetValue(ref description, value, nameof(Description));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.Meta. Empty uses "Meta" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.Meta.")]
        public string Meta
        {
            get => meta;
            set => SetValue(ref meta, value, nameof(Meta));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.Icon. Empty uses "Icon" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.Icon.")]
        public string Icon
        {
            get => icon;
            set => SetValue(ref icon, value, nameof(Icon));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.Badge. Empty uses "Badge" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.Badge.")]
        public string Badge
        {
            get => badge;
            set => SetValue(ref badge, value, nameof(Badge));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.IconTone. Empty uses "IconTone" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.IconTone.")]
        public string IconTone
        {
            get => iconTone;
            set => SetValue(ref iconTone, value, nameof(IconTone));
        }

        /// <summary>
        /// Gets or sets the source property mapped to ActionCard.BadgeTone. Empty uses "BadgeTone" when present.
        /// </summary>
        [DefaultValue(""), NotifyParentProperty(true), Category("Data")]
        [Description("The source property mapped to ActionCard.BadgeTone.")]
        public string BadgeTone
        {
            get => badgeTone;
            set => SetValue(ref badgeTone, value, nameof(BadgeTone));
        }

        #endregion

        #region Implementation

        private string title = "", description = "", meta = "", icon = "", badge = "", iconTone = "", badgeTone = "";

        private void SetValue(ref string field, string value, string property)
        {
            value ??= "";
            if (field == value) return;
            string old = field;
            field = value;
            try { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property)); }
            catch { field = old; throw; }
        }

        #endregion

    }
}
