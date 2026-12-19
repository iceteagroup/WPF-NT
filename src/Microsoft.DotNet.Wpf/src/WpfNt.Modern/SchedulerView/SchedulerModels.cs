// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// An appointment with wall-clock dates and an optional recurrence rule.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	var appointment = new SchedulerAppointment { Text = "Review", Start = DateTime.Today.AddHours(10), End = DateTime.Today.AddHours(11) };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="INotifyPropertyChanged" />.
/// </para>
/// <list type="bullet">
/// <item>
/// <term><see cref="Id" /></term><description>
/// Stable identity. It cannot change while the appointment belongs to a collection.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Start" /></term><description>
/// Inclusive start in application-local wall-clock time.
/// </description>
/// </item>
/// <item>
/// <term><see cref="End" /></term><description>
/// Exclusive end in application-local wall-clock time.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class SchedulerAppointment : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a model property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Stable identity. It cannot change while the appointment belongs to a collection.
    /// </summary>
    [Category("Data"), Description("Stable identity. It cannot change while the appointment belongs to a collection.")]
    public string Id
    {
        get => id;
        set { if (Owner != null && value != id) throw new InvalidOperationException("Owned identities cannot change."); if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Identity is required.", nameof(value)); value ??= ""; if (Equals(id, value)) return; id = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Id))); }
    }

    /// <summary>
    /// Inclusive start in application-local wall-clock time.
    /// </summary>
    [Category("Data"), Description("Inclusive start in application-local wall-clock time.")]
    public DateTime Start
    {
        get => start;
        set { value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified); if (Equals(start, value)) return; start = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Start))); }
    }

    /// <summary>
    /// Exclusive end in application-local wall-clock time.
    /// </summary>
    [Category("Data"), Description("Exclusive end in application-local wall-clock time.")]
    public DateTime End
    {
        get => end;
        set { value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified); if (Equals(end, value)) return; end = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(End))); }
    }

    /// <summary>
    /// Appointment subject shown as plain text.
    /// </summary>
    [Category("Data"), Description("Appointment subject shown as plain text."), DefaultValue("")]
    public string Text
    {
        get => text;
        set { value ??= ""; if (Equals(text, value)) return; text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
    }

    /// <summary>
    /// Semantic color of the appointment.
    /// </summary>
    [Category("Data"), Description("Semantic color of the appointment."), DefaultValue(MeterTone.Primary)]
    public MeterTone Tone
    {
        get => tone;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone)); if (Equals(tone, value)) return; tone = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tone))); }
    }

    /// <summary>
    /// Identity of the assigned resource; empty means unassigned.
    /// </summary>
    [Category("Data"), Description("Identity of the assigned resource; empty means unassigned."), DefaultValue("")]
    public string ResourceId
    {
        get => resourceId;
        set { value ??= ""; if (Equals(resourceId, value)) return; resourceId = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResourceId))); }
    }

    /// <summary>
    /// Optional recurrence rule. Dragging an occurrence detaches only that occurrence.
    /// </summary>
    [Category("Data"), Description("Optional recurrence rule. Dragging an occurrence detaches only that occurrence."), DefaultValue(null)]
    public SchedulerRecurrence Recurrence
    {
        get => recurrence;
        set { if (Equals(recurrence, value)) return; if (recurrence != null) recurrence.PropertyChanged -= RecurrenceChanged; recurrence = value; if (recurrence != null) recurrence.PropertyChanged += RecurrenceChanged; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Recurrence))); }
    }

    /// <summary>
    /// Whether this appointment occupies whole calendar dates. End is exclusive.
    /// </summary>
    [Category("Data"), Description("Whether this appointment occupies whole calendar dates. End is exclusive."), DefaultValue(false)]
    public bool AllDay
    {
        get => allDay;
        set { if (Equals(allDay, value)) return; allDay = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AllDay))); }
    }

    /// <summary>
    /// Application data (not displayed).
    /// </summary>
    [Category("Data"), Description("Application data (not displayed)."), DefaultValue(null)]
    public object Tag
    {
        get => tag;
        set { if (Equals(tag, value)) return; tag = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tag))); }
    }

    #endregion

    #region Implementation

    private string id = Guid.NewGuid().ToString("N");
    private DateTime start = DateTime.Today.AddHours(9);
    private DateTime end = DateTime.Today.AddHours(10);
    private string text = "";
    private MeterTone tone = MeterTone.Primary;
    private string resourceId = "";
    private SchedulerRecurrence recurrence = null;
    private bool allDay = false;
    private object tag = null;
    internal object Owner;
    internal readonly System.Collections.Generic.HashSet<DateTime> ExcludedStarts = new System.Collections.Generic.HashSet<DateTime>();

    private void RecurrenceChanged(object sender, PropertyChangedEventArgs e) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Recurrence)));

    #endregion

}

/// <summary>
/// A resource row in the scheduler timeline.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	var resource = new SchedulerResource { Id = "room-a", Text = "Room A" };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="INotifyPropertyChanged" />.
/// </para>
/// <list type="bullet">
/// <item>
/// <term><see cref="Id" /></term><description>
/// Stable resource identity; immutable while owned.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Text" /></term><description>
/// Resource display name.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Tone" /></term><description>
/// Resource semantic color.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class SchedulerResource : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a model property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Stable resource identity; immutable while owned.
    /// </summary>
    [Category("Data"), Description("Stable resource identity; immutable while owned.")]
    public string Id
    {
        get => id;
        set { if (Owner != null && value != id) throw new InvalidOperationException("Owned identities cannot change."); if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Identity is required.", nameof(value)); value ??= ""; if (Equals(id, value)) return; id = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Id))); }
    }

    /// <summary>
    /// Resource display name.
    /// </summary>
    [Category("Data"), Description("Resource display name."), DefaultValue("")]
    public string Text
    {
        get => text;
        set { value ??= ""; if (Equals(text, value)) return; text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
    }

    /// <summary>
    /// Resource semantic color.
    /// </summary>
    [Category("Data"), Description("Resource semantic color."), DefaultValue(MeterTone.Primary)]
    public MeterTone Tone
    {
        get => tone;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone)); if (Equals(tone, value)) return; tone = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tone))); }
    }

    /// <summary>
    /// Application data (not displayed).
    /// </summary>
    [Category("Data"), Description("Application data (not displayed)."), DefaultValue(null)]
    public object Tag
    {
        get => tag;
        set { if (Equals(tag, value)) return; tag = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tag))); }
    }

    #endregion

    #region Implementation

    private string id = Guid.NewGuid().ToString("N");
    private string text = "";
    private MeterTone tone = MeterTone.Primary;
    private object tag = null;
    internal object Owner;

    #endregion

}

/// <summary>
/// A bounded daily, weekly, monthly or yearly recurrence rule.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	var rule = new SchedulerRecurrence { Frequency = SchedulerRecurrenceFrequency.Weekly, Count = 12 };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="INotifyPropertyChanged" />.
/// </para>
/// <list type="bullet">
/// <item>
/// <term><see cref="Frequency" /></term><description>
/// Calendar unit used by the repeat interval.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Interval" /></term><description>
/// Positive number of calendar units between occurrences.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Count" /></term><description>
/// Maximum occurrences including the first. Zero means no count limit.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class SchedulerRecurrence : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a model property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Calendar unit used by the repeat interval.
    /// </summary>
    [Category("Data"), Description("Calendar unit used by the repeat interval."), DefaultValue(SchedulerRecurrenceFrequency.Weekly)]
    public SchedulerRecurrenceFrequency Frequency
    {
        get => frequency;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(SchedulerRecurrenceFrequency)); if (Equals(frequency, value)) return; frequency = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Frequency))); }
    }

    /// <summary>
    /// Positive number of calendar units between occurrences.
    /// </summary>
    [Category("Data"), Description("Positive number of calendar units between occurrences."), DefaultValue(1)]
    public int Interval
    {
        get => interval;
        set { if (value < 1 || value > 10000) throw new ArgumentOutOfRangeException(nameof(value)); if (Equals(interval, value)) return; interval = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Interval))); }
    }

    /// <summary>
    /// Maximum occurrences including the first. Zero means no count limit.
    /// </summary>
    [Category("Data"), Description("Maximum occurrences including the first. Zero means no count limit."), DefaultValue(0)]
    public int Count
    {
        get => count;
        set { if (value < 0) throw new ArgumentOutOfRangeException(nameof(value)); if (Equals(count, value)) return; count = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count))); }
    }

    /// <summary>
    /// Last permitted occurrence start date, inclusive. Null means no date limit.
    /// </summary>
    [Category("Data"), Description("Last permitted occurrence start date, inclusive. Null means no date limit."), DefaultValue(null)]
    public DateTime? Until
    {
        get => until;
        set { if (Equals(until, value)) return; until = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Until))); }
    }

    #endregion

    #region Implementation

    private SchedulerRecurrenceFrequency frequency = SchedulerRecurrenceFrequency.Weekly;
    private int interval = 1;
    private int count = 0;
    private DateTime? until = null;

    #endregion

}

