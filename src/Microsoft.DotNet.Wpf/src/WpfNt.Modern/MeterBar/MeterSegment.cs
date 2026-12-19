// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// A named portion of MeterBar.Value, measured in the same units as the meter.
/// </summary>
/// <remarks>
/// Segments are stacked in collection order and clipped to the meter's visible total.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var meter = new MeterBar { Maximum = 100, Value = 80 };
/// meter.Segments.Add(new MeterSegment("Applications", 50, MeterTone.Primary));
/// meter.Segments.Add(new MeterSegment("Cache", 30, MeterTone.Success));
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter))]
[DefaultProperty(nameof(Value))]
public class MeterSegment
{

    #region Constructors

    /// <summary>
    /// Initializes an empty segment with the primary tone.
    /// </summary>
    public MeterSegment() { }

    /// <summary>
    /// Initializes a named segment.
    /// </summary>
    /// <param name="label">Human-readable name, also used in the segment tooltip.</param>
    /// <param name="value">Nonnegative amount in the meter's units.</param>
    /// <param name="tone">Semantic theme tone.</param>
    public MeterSegment(string label, double value, MeterTone tone)
    {
        Label = label;
        Value = value;
        Tone = tone;
    }

    #endregion

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the segment name. The default is an empty string.
    /// </summary>
    [Category("Appearance")]
    [Description("Name displayed in the segment tooltip.")]
    [DefaultValue("")]
    [Localizable(true)]
    [NotifyParentProperty(true)]
    public string Label
    {
        get => label;
        set
        {
            value ??= "";
            if (label == value) return;
            label = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets this portion of the total, in the meter's units. The default is 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not finite.</exception>
    [Category("Behavior")]
    [Description("Amount allocated to this segment, in the same units as Value and Maximum.")]
    [DefaultValue(0d)]
    [NotifyParentProperty(true)]
    public double Value
    {
        get => value;
        set
        {
            if (!double.IsFinite(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Value must be finite and nonnegative.");
            if (this.value == value) return;
            this.value = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets the segment's theme tone. The default is Primary.
    /// </summary>
    /// <exception cref="InvalidEnumArgumentException">The value is not a defined tone.</exception>
    [Category("Appearance")]
    [Description("Theme tone of this segment; independent of the meter thresholds.")]
    [DefaultValue(MeterTone.Primary)]
    [NotifyParentProperty(true)]
    public MeterTone Tone
    {
        get => tone;
        set
        {
            if (!Enum.IsDefined(value))
                throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone));
            if (tone == value) return;
            tone = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Returns the segment name for display in the designer.
    /// </summary>
    /// <returns>The label, or the tone when no label is assigned.</returns>
    public override string ToString() => Label.Length == 0 ? Tone.ToString() : Label;

    #endregion

    #region Implementation

    private string label = "";

    private double value;

    private MeterTone tone = MeterTone.Primary;

    #endregion

}
