// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Specifies the placement of item timestamps.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="TimelineTimePosition.Left" />, <see cref="TimelineTimePosition.Inline" />, <see cref="TimelineTimePosition.Hidden" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum TimelineTimePosition
    {

        /// <summary>
        /// Places time in a separate leading column, mirrored in RTL.
        /// </summary>
        Left,

        /// <summary>
        /// Places time above the title in the item body.
        /// </summary>
        Inline,

        /// <summary>
        /// Hides item timestamps.
        /// </summary>
        Hidden
    }

    /// <summary>
    /// Specifies whether consecutive items receive date headings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="TimelineGrouping.None" />, <see cref="TimelineGrouping.ByDay" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum TimelineGrouping
    {

        /// <summary>
        /// Displays items without headings.
        /// </summary>
        None,

        /// <summary>
        /// Adds a heading whenever the calendar date changes, preserving item order.
        /// </summary>
        ByDay
    }

    /// <summary>
    /// Specifies a semantic marker color from the timeline theme.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="TimelineTone.Neutral" />, <see cref="TimelineTone.Primary" />, <see cref="TimelineTone.Success" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum TimelineTone
    {

        /// <summary>
        /// A subdued marker.
        /// </summary>
        Neutral,

        /// <summary>
        /// The primary accent marker.
        /// </summary>
        Primary,

        /// <summary>
        /// A successful or healthy activity.
        /// </summary>
        Success,

        /// <summary>
        /// An activity requiring attention.
        /// </summary>
        Warning,

        /// <summary>
        /// A critical activity.
        /// </summary>
        Danger
    }

    /// <summary>
    /// Provides the server-side item and source record for a timeline click.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    var timeline = new ActivityTimeline();
    ///    timeline.Items.Add(new TimelineItem(DateTime.Now, "Job finished") { Tag = "job-42" });
    ///    timeline.ItemClick += (sender, e) =>
    ///        MessageBox.Show($"Item {e.Index}: {e.Item.Title}; tag: {e.Item.Tag}");
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// Derives from or implements <see cref="EventArgs" />.
    /// </para>
    /// <para>
    /// Use <see cref="Item" />, <see cref="Index" />, <see cref="DataItem" /> to access the event data.
    /// </para>
    /// </remarks>
    public sealed class TimelineItemEventArgs : EventArgs
    {

        #region Constructors

        /// <summary>
        /// Initializes item event data.
        /// </summary>
        /// <param name="item">The clicked timeline item.</param>
        /// <param name="index">Its zero-based index in Items at the time of the event.</param>
        /// <param name="dataItem">The original bound source record, or null for an unbound item.</param>
        public TimelineItemEventArgs(TimelineItem item, int index, object dataItem)
        {
            Item = item;
            Index = index;
            DataItem = dataItem;
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the clicked item; its Tag remains on the server.
        /// </summary>
        public TimelineItem Item { get; }

        /// <summary>
        /// Gets the item's zero-based index in the current collection.
        /// </summary>
        public int Index { get; }

        /// <summary>
        /// Gets the original bound record, or null for unbound items.
        /// </summary>
        public object DataItem { get; }

        #endregion

    }
}
