// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Describes one observable choice shared by SegmentedButton and ChipGroup.
/// </summary>
/// <remarks>
/// A segment belongs to one collection. Value remains on the server and is never serialized to the browser.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// choices.Items.Add(new Segment { Text = "Europe", Value = "EU", Count = 18 });
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter)), DefaultProperty(nameof(Text))]
public class Segment : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a segment property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the plain-text option label.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("Plain-text option label.")]
    [Localizable(true)]
    public string Text
    {
        get => text;
        set { value ??= ""; if (Equals(text, value)) return; text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
    }

    /// <summary>
    /// Gets or sets an image URL or theme image name.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("Image URL or theme image name.")]
    public string Icon
    {
        get => icon;
        set { value ??= ""; if (Equals(icon, value)) return; icon = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon))); }
    }

    /// <summary>
    /// Gets or sets the application value retained only on the server.
    /// </summary>
    [DefaultValue(null), Category("Data"), Description("Application value retained on the server.")]
    public object Value
    {
        get => value;
        set { if (Equals(this.value, value)) return; this.value = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value))); }
    }

    /// <summary>
    /// Gets or sets whether the user can activate or close this option.
    /// </summary>
    [DefaultValue(true), Category("Behavior"), Description("Whether users can activate or close the option.")]
    public bool Enabled
    {
        get => enabled;
        set {  if (Equals(enabled, value)) return; enabled = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled))); }
    }

    /// <summary>
    /// Gets or sets the plain-text option tooltip.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("Plain-text option tooltip.")]
    [Localizable(true)]
    public string ToolTipText
    {
        get => tooltiptext;
        set { value ??= ""; if (Equals(tooltiptext, value)) return; tooltiptext = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToolTipText))); }
    }

    /// <summary>
    /// Gets or sets the optional nonnegative count displayed by ChipGroup when ShowCounts is enabled.
    /// </summary>
    [DefaultValue(null), Category("Data"), Description("Optional nonnegative chip count.")]
    public int? Count
    {
        get => count;
        set { if (value < 0) throw new ArgumentOutOfRangeException(nameof(value)); if (Equals(count, value)) return; count = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count))); }
    }

    internal string Key { get; } = Guid.NewGuid().ToString("N");
    internal SegmentCollection Owner { get; set; }

    #endregion

    #region Implementation

    private string text = "", icon = "", tooltiptext = "";
    private object value;
    private bool enabled = true;
    private int? count;

    #endregion

}
