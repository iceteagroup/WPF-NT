// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// A mutable activity entry with an optional hosted Wisej control.
    /// </summary>
    /// <remarks>
    /// An item can belong to only one collection. Text is displayed literally, without HTML interpretation.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var timeline = new ActivityTimeline();
    ///    var item = new TimelineItem(DateTime.Now, "Backup completed")
    ///    {
    ///        Description = "2.3 GB copied.",
    ///        Tone = TimelineTone.Success,
    ///        Tag = "backup-42"
    ///    };
    ///    timeline.Items.Add(item);
    ///    item.Description = "Verification completed."; // Refreshes the displayed item.
    /// ]]>
    /// </code>
    /// </example>
    [TypeConverter(typeof(ExpandableObjectConverter))]
    [DefaultProperty(nameof(Title))]
    public class TimelineItem : INotifyPropertyChanged
    {

        #region Constructors

        /// <summary>
        /// Initializes an empty activity with no timestamp and the primary tone.
        /// </summary>
        public TimelineItem() { }

        /// <summary>
        /// Initializes a timestamped activity.
        /// </summary>
        /// <param name="time">Time in the application's chosen display time zone; no implicit conversion is performed.</param>
        /// <param name="title">Plain-text activity title.</param>
        public TimelineItem(DateTime time, string title) { Time = time; Title = title; }

        #endregion

        #region Events

        /// <summary>
        /// Occurs after a property changes.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Properties

        internal string Key = Guid.NewGuid().ToString("N");
        internal TimelineItemCollection Owner;
        internal object DataItem;

        /// <summary>
        /// Gets or sets the timestamp, or null when unknown. No time-zone conversion is performed.
        /// </summary>
        [Category("Data"), DefaultValue(null), NotifyParentProperty(true)]
        [Description("Activity timestamp in the application's display time zone, or null when unknown.")]
        public DateTime? Time
        {
            get => time;
            set { if (time == value) return; time = value; Changed(nameof(Time)); }
        }

        /// <summary>
        /// Gets or sets the plain-text title. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true), NotifyParentProperty(true)]
        [Description("Plain-text activity title.")]
        public string Title
        {
            get => title;
            set { value ??= ""; if (title == value) return; title = value; Changed(nameof(Title)); }
        }

        /// <summary>
        /// Gets or sets the plain-text detail. The default is empty.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), Localizable(true), NotifyParentProperty(true)]
        [Description("Wrapping plain-text detail below the title.")]
        public string Description
        {
            get => description;
            set { value ??= ""; if (description == value) return; description = value; Changed(nameof(Description)); }
        }

        /// <summary>
        /// Gets or sets an image source URL or Wisej theme image key, replacing the colored dot.
        /// </summary>
        [Category("Appearance"), DefaultValue(""), NotifyParentProperty(true)]
        [Description("Icon image source or theme image key. Empty displays the tone-colored dot.")]
        public string Icon
        {
            get => icon;
            set { value ??= ""; if (icon == value) return; icon = value; Changed(nameof(Icon)); }
        }

        /// <summary>
        /// Gets or sets the marker's semantic theme color. The default is Primary.
        /// </summary>
        [Category("Appearance"), DefaultValue(TimelineTone.Primary), NotifyParentProperty(true)]
        [Description("Semantic color of the activity marker.")]
        public TimelineTone Tone
        {
            get => tone;
            set
            {
                if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(TimelineTone));
                if (tone == value) return;
                tone = value;
                Changed(nameof(Tone));
            }
        }

        /// <summary>
        /// Gets or sets application data retained only on the server. The default is null.
        /// </summary>
        [Category("Data"), DefaultValue(null), NotifyParentProperty(true)]
        [TypeConverter(typeof(StringConverter))]
        [Description("Application data associated with this item; never serialized to the browser.")]
        public object Tag
        {
            get => tag;
            set { if (ReferenceEquals(tag, value)) return; tag = value; Changed(nameof(Tag)); }
        }

        /// <summary>
        /// Gets or sets an optional Wisej control displayed below the detail.
        /// </summary>
        /// <remarks>
        /// The timeline owns its parenting while attached. Removal detaches without disposing; disposing the timeline disposes attached content.
        /// </remarks>
        /// <example>
        /// <code>
        /// <![CDATA[
        ///    var details = new Button { Text = "Open details", Height = 32 };
        ///    details.Click += (sender, e) => MessageBox.Show("Details opened.");
        ///    item.Content = details;
        ///    timeline.Items.Add(item);
        ///    timeline.Items.Remove(item); // Detaches details without disposing it.
        ///    details.Dispose(); // Dispose it when the application no longer needs it.
        /// ]]>
        /// </code>
        /// </example>
        [Category("Appearance"), DefaultValue(null), NotifyParentProperty(true)]
        [Description("Optional hosted element below the description. Its desired height sizes the content region.")]
        public UIElement Content
        {
            get => content;
            set
            {
                if (ReferenceEquals(content, value)) return;
                Owner?.ValidateContent(this, value);
                content = value;
                Changed(nameof(Content));
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// Returns the title for collection editors.
        /// </summary>
        /// <returns>The title, or "Timeline item" when empty.</returns>
        public override string ToString() => Title.Length == 0 ? "Timeline item" : Title;

        #endregion

        #region Implementation

        private DateTime? time;

        private string title = "", description = "", icon = "";

        private TimelineTone tone = TimelineTone.Primary;

        private object tag;

        private UIElement content;

        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        #endregion

    }
}
