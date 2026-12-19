// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;

namespace System.Windows.Controls;

/// <summary>
/// Associates an inclusive absolute usage value with a semantic tone.
/// </summary>
/// <remarks>
/// The matching threshold with the highest From wins. For equal boundaries, the last item wins.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var meter = new MeterBar { Maximum = 200 };
/// meter.Thresholds.Add(new MeterThreshold(150, MeterTone.Warning));
/// meter.Value = 160; // Warning begins at 150 units, not at 150 percent.
/// ]]>
/// </code>
/// </example>
[TypeConverter(typeof(ExpandableObjectConverter))]
[DefaultProperty(nameof(From))]
public class MeterThreshold
{

    #region Constructors

    /// <summary>
    /// Initializes a threshold at zero with the primary tone.
    /// </summary>
    public MeterThreshold() { }

    /// <summary>
    /// Initializes a threshold with an absolute boundary and tone.
    /// </summary>
    /// <param name="from">Inclusive, nonnegative boundary in the same units as MeterBar.Value.</param>
    /// <param name="tone">Semantic tone to use at or above the boundary.</param>
    public MeterThreshold(double from, MeterTone tone)
    {
        From = from;
        Tone = tone;
    }

    #endregion

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the inclusive absolute boundary. The default is 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite or is negative.</exception>
    [Category("Behavior")]
    [Description("Inclusive absolute value at which this tone becomes active, in the meter's units.")]
    [DefaultValue(0d)]
    [NotifyParentProperty(true)]
    public double From
    {
        get => from;
        set
        {
            if (!double.IsFinite(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "From must be finite and nonnegative.");
            if (from == value) return;
            from = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets or sets the theme tone. The default is Primary.
    /// </summary>
    /// <exception cref="InvalidEnumArgumentException">The value is not a defined tone.</exception>
    [Category("Appearance")]
    [Description("Theme tone used at or above this absolute value.")]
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
    /// Returns the absolute boundary and tone for display in the designer.
    /// </summary>
    /// <returns>A readable threshold description.</returns>
    public override string ToString() => From.ToString("G", CultureInfo.CurrentCulture) + ": " + Tone;

    #endregion

    #region Implementation

    private double from;

    private MeterTone tone = MeterTone.Primary;

    #endregion

}
