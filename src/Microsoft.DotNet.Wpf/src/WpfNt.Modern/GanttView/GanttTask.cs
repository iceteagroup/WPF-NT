// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace System.Windows.Controls;
/// <summary>
/// A dated project task, milestone, or summary row.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	gantt.Tasks.Add(new GanttTask { Id = "design", Text = "Design", Start = DateTime.Today, End = DateTime.Today.AddDays(5) });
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
/// Gets or sets the stable identity; it cannot change while owned.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Text" /></term><description>
/// Gets or sets the plain task title.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Start" /></term><description>
/// Gets or sets the start date. Date portions are used; End is exclusive.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class GanttTask : INotifyPropertyChanged
{

    #region Events

    /// <summary>
    /// Occurs after a task property changes.
    /// </summary>
    public event PropertyChangedEventHandler PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the stable identity; it cannot change while owned.
    /// </summary>
    [Category("Data"), Description("Gets or sets the stable identity; it cannot change while owned.")]
    public string Id
    {
        get => id;
        set { if (Owner != null && value != id) throw new InvalidOperationException("Owned task identities cannot change."); if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Identity is required."); Set(ref id, value); }
    }

    /// <summary>
    /// Gets or sets the plain task title.
    /// </summary>
    [Category("Data"), Description("Gets or sets the plain task title.")]
    public string Text
    {
        get => text;
        set { value ??= ""; Set(ref text, value); }
    }

    /// <summary>
    /// Gets or sets the start date. Date portions are used; End is exclusive.
    /// </summary>
    [Category("Data"), Description("Gets or sets the start date. Date portions are used; End is exclusive.")]
    public DateTime Start
    {
        get => start;
        set { value = value.Date; if (Owner != null && !Milestone && value >= End) throw new ArgumentOutOfRangeException(nameof(value), "Start must precede End."); Set(ref start, value); }
    }

    /// <summary>
    /// Gets or sets the exclusive end date. Use RescheduleTask to change both endpoints atomically.
    /// </summary>
    [Category("Data"), Description("Gets or sets the exclusive end date. Use RescheduleTask to change both endpoints atomically.")]
    public DateTime End
    {
        get => end;
        set { value = value.Date; if (Owner != null && !Milestone && value <= Start) throw new ArgumentOutOfRangeException(nameof(value), "End must follow Start."); Set(ref end, value); }
    }

    /// <summary>
    /// Gets or sets completed work as a percentage from zero through 100.
    /// </summary>
    [Category("Data"), Description("Gets or sets completed work as a percentage from zero through 100.")]
    public double Progress
    {
        get => progress;
        set { if (!double.IsFinite(value) || value < 0 || value > 100) throw new ArgumentOutOfRangeException(nameof(value)); Set(ref progress, value); }
    }

    /// <summary>
    /// Gets or sets the semantic bar color.
    /// </summary>
    [Category("Data"), Description("Gets or sets the semantic bar color.")]
    public MeterTone Tone
    {
        get => tone;
        set { if (!Enum.IsDefined(value)) throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(MeterTone)); Set(ref tone, value); }
    }

    /// <summary>
    /// Gets or sets whether this task is a zero-duration diamond at Start.
    /// </summary>
    [Category("Data"), Description("Gets or sets whether this task is a zero-duration diamond at Start.")]
    public bool Milestone
    {
        get => milestone;
        set {  Set(ref milestone, value); }
    }

    /// <summary>
    /// Gets or sets a parent task identity. Unknown parents appear as roots.
    /// </summary>
    [Category("Data"), Description("Gets or sets a parent task identity. Unknown parents appear as roots.")]
    public string ParentId
    {
        get => parentId;
        set { value ??= ""; Owner?.Validate(this, value, dependsOn); Set(ref parentId, value); }
    }

    /// <summary>
    /// Gets or sets finish-to-start predecessor identities; cycles and self-links are rejected.
    /// </summary>
    [Category("Data"), Description("Gets or sets finish-to-start predecessor identities; cycles and self-links are rejected.")]
    public string[] DependsOn
    {
        get => (string[])dependsOn.Clone();
        set { value = (string[])(value ?? Array.Empty<string>()).Clone(); Owner?.Validate(this, parentId, value); Set(ref dependsOn, value); }
    }

    /// <summary>
    /// Gets or sets application data retained on the server.
    /// </summary>
    [Category("Data"), Description("Gets or sets application data retained on the server.")]
    public object Tag
    {
        get => tag;
        set {  Set(ref tag, value); }
    }

    #endregion

    #region Implementation

    private string id = Guid.NewGuid().ToString("N");
    private string text = "";
    private DateTime start = DateTime.Today;
    private DateTime end = DateTime.Today.AddDays(1);
    private double progress = 0;
    private MeterTone tone = MeterTone.Primary;
    private bool milestone = false;
    private string parentId = "";
    private string[] dependsOn = Array.Empty<string>();
    private object tag = null;

    internal GanttTaskCollection Owner { get; set; }

    /// <summary>The predecessor identities without a defensive copy (drawing and validation).</summary>
    internal string[] Links => dependsOn;

    internal void SetDates(DateTime from, DateTime to) { start = from.Date; end = to.Date; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Start))); }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (Equals(field, value)) return;
        field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    #endregion

}
