// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies how many segments can be selected.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SegmentSelectionMode.One" />, <see cref="SegmentSelectionMode.Multiple" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SegmentSelectionMode
{

    /// <summary>
    /// At most one selected segment.
    /// </summary>
    One,

    /// <summary>
    /// Any number of selected segments.
    /// </summary>
    Multiple
}

/// <summary>
/// Specifies the visual presentation of a segmented selector.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SegmentAppearance.Raised" />, <see cref="SegmentAppearance.Outlined" />, <see cref="SegmentAppearance.Pill" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SegmentAppearance
{

    /// <summary>
    /// Separate raised selections on a muted track.
    /// </summary>
    Raised,

    /// <summary>
    /// Bordered options with a solid selected background.
    /// </summary>
    Outlined,

    /// <summary>
    /// Rounded options on a dark pill-shaped track.
    /// </summary>
    Pill
}

/// <summary>
/// Specifies option padding and minimum height without changing Control.Size.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SegmentSize.Small" />, <see cref="SegmentSize.Medium" />, <see cref="SegmentSize.Large" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SegmentSize
{

    /// <summary>
    /// Compact 26 pixel options.
    /// </summary>
    Small,

    /// <summary>
    /// Standard 32 pixel options.
    /// </summary>
    Medium,

    /// <summary>
    /// Spacious 40 pixel options.
    /// </summary>
    Large
}

/// <summary>
/// Provides a segment and its collection index at the time of activation or removal.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// choices.ItemClick += (s, e) => MessageBox.Show(e.Item.Text);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Item" />, <see cref="Index" /> to access the event data.
/// </para>
/// </remarks>
public class SegmentEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data with the original segment and index.
    /// </summary>
    /// <param name="item">The affected segment.</param>
    /// <param name="index">The index before removal, for ChipClosed.</param>
    public SegmentEventArgs(Segment item, int index) { Item = item ?? throw new ArgumentNullException(nameof(item)); Index = index; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the affected segment.
    /// </summary>
    public Segment Item { get; }

    /// <summary>
    /// Gets the collection index captured for this event.
    /// </summary>
    public int Index { get; }

    #endregion

}
