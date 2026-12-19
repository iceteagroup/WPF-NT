// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Describes a status lane and its server-enforced work-in-progress limit.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	board.Columns.Add(new KanbanColumn { Text = "In progress", Value = "doing", WipLimit = 3 });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Text" /></term><description>
/// Gets or sets the literal heading text.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Value" /></term><description>
/// Gets or sets the unique status value matched against StatusMember using invariant conversion.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Tone" /></term><description>
/// Gets or sets the heading marker tone.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
public class KanbanColumn
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the literal heading text.
    /// </summary>
    [DefaultValue(""), NotifyParentProperty(true), Category("Appearance"), Description("Column heading.")]
    public string Text
    {
        get => text;
        set { value ??= ""; if (text == value) return; text = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>
    /// Gets or sets the unique status value matched against StatusMember using invariant conversion.
    /// </summary>
    [DefaultValue(""), NotifyParentProperty(true), Category("Data"), Description("Unique bound status value.")]
    public string Value
    {
        get => value;
        set { value ??= ""; if (this.value == value) return; this.value = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>
    /// Gets or sets the heading marker tone.
    /// </summary>
    [DefaultValue(MeterTone.Neutral), NotifyParentProperty(true), Category("Appearance"), Description("Heading marker tone.")]
    public MeterTone Tone
    {
        get => tone;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone)); if (tone == value) return; tone = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>
    /// Gets or sets the maximum card count; zero means unlimited. Existing excess cards are retained.
    /// </summary>
    [DefaultValue(0), NotifyParentProperty(true), Category("Behavior"), Description("Maximum cards; zero is unlimited.")]
    public int WipLimit
    {
        get => wipLimit;
        set { if (value < 0) throw new ArgumentOutOfRangeException(nameof(value)); if (wipLimit == value) return; wipLimit = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>
    /// Gets or sets whether moves into this lane are accepted.
    /// </summary>
    [DefaultValue(true), NotifyParentProperty(true), Category("Behavior"), Description("Whether the column accepts moves.")]
    public bool AllowDrop
    {
        get => allowDrop;
        set { if (allowDrop == value) return; allowDrop = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    #endregion

    #region Implementation

    private string text = "", value = "";
    private MeterTone tone;
    private int wipLimit;
    private bool allowDrop = true;

    #endregion

}
