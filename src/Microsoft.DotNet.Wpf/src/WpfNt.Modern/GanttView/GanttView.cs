// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

/// <summary>
/// Displays a project timeline with hierarchical tasks, working-day scheduling, dependencies and progress.
/// </summary>
/// <remarks>
/// Tasks are owned by <see cref="Tasks"/> or projected from <see cref="DataSource"/>. Dates are whole days; End is
/// exclusive. Drag edits are proposals: TaskMoving can cancel them before the task (and its bound record) changes.
/// Only the visible rows and days are drawn, so thousands of tasks scroll smoothly.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	var gantt = new GanttView { TimeScale = GanttTimeScale.Days };
///	gantt.Tasks.Add(new GanttTask { Id = "design", Text = "Design", Start = monday, End = monday.AddDays(4) });
///	gantt.Tasks.Add(new GanttTask { Id = "build", Text = "Build", Start = monday.AddDays(7), End = monday.AddDays(11), DependsOn = new[] { "design" } });
///	gantt.TaskMoving += (sender, e) => e.Cancel = e.Start < DateTime.Today;
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Tasks)), DefaultEvent(nameof(TaskClick))]
[Description("Project timeline with task dependencies and working dates.")]
[System.Windows.Markup.ContentProperty(nameof(Tasks))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class GanttView : ModernControl
{
    #region Constructors

    static GanttView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(GanttView), new FrameworkPropertyMetadata(typeof(GanttView)));
        FocusableProperty.OverrideMetadata(typeof(GanttView), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(GanttView), new FrameworkPropertyMetadata(true));
    }

    /// <summary>
    /// Creates an empty weekly timeline with the default work calendar (Saturday and Sunday off).
    /// </summary>
    public GanttView()
    {
        // A pinch zooms it (Ctrl+wheel notches, docs/TOUCH.md).
        WpfNt.Windows.Input.TouchGestures.SetZoomsWithWheel(this, true);
        Tasks = new GanttTaskCollection();
        Tasks.Changed += TasksChanged;
        WorkCalendar = new GanttWorkCalendar();
        WorkCalendar.Changed += TasksChanged;
        InitializeView();
    }

    #endregion

    #region Events

    /// <summary>Occurs when a task is activated.</summary>
    [Category("Action"), Description("Occurs when a task is activated.")]
    public event EventHandler<GanttTaskEventArgs> TaskClick;

    /// <summary>Raises TaskClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnTaskClick(GanttTaskEventArgs e) => TaskClick?.Invoke(this, e);

    /// <summary>Occurs when a task is double-clicked.</summary>
    [Category("Action"), Description("Occurs when a task is double-clicked.")]
    public event EventHandler<GanttTaskEventArgs> TaskDoubleClick;

    /// <summary>Raises TaskDoubleClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnTaskDoubleClick(GanttTaskEventArgs e) => TaskDoubleClick?.Invoke(this, e);

    /// <summary>Occurs at drop before Move, Resize or Progress is committed; Cancel rejects the edit.</summary>
    [Category("Action"), Description("Occurs at drop before Move, Resize or Progress is committed; Cancel rejects the edit.")]
    public event EventHandler<GanttTaskChangeEventArgs> TaskMoving;

    /// <summary>Raises TaskMoving.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnTaskMoving(GanttTaskChangeEventArgs e) => TaskMoving?.Invoke(this, e);

    /// <summary>Occurs after an accepted move. Cancellation belongs to TaskMoving.</summary>
    [Category("Action"), Description("Occurs after an accepted move. Cancellation belongs to TaskMoving.")]
    public event EventHandler<GanttTaskChangeEventArgs> TaskMoved;

    /// <summary>Raises TaskMoved.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnTaskMoved(GanttTaskChangeEventArgs e) => TaskMoved?.Invoke(this, e);

    /// <summary>Occurs after an accepted resize. Cancellation belongs to TaskMoving.</summary>
    [Category("Action"), Description("Occurs after an accepted resize. Cancellation belongs to TaskMoving.")]
    public event EventHandler<GanttTaskChangeEventArgs> TaskResized;

    /// <summary>Raises TaskResized.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnTaskResized(GanttTaskChangeEventArgs e) => TaskResized?.Invoke(this, e);

    /// <summary>Occurs after an accepted completion change. Cancellation belongs to TaskMoving.</summary>
    [Category("Action"), Description("Occurs after an accepted completion change. Cancellation belongs to TaskMoving.")]
    public event EventHandler<GanttTaskChangeEventArgs> ProgressChanged;

    /// <summary>Raises ProgressChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnProgressChanged(GanttTaskChangeEventArgs e) => ProgressChanged?.Invoke(this, e);

    /// <summary>Occurs before a valid dependency is committed; Cancel rejects the link.</summary>
    [Category("Action"), Description("Occurs before a valid dependency is committed; Cancel rejects the link.")]
    public event EventHandler<GanttDependencyEventArgs> DependencyCreated;

    /// <summary>Raises DependencyCreated.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnDependencyCreated(GanttDependencyEventArgs e) => DependencyCreated?.Invoke(this, e);

    #endregion

    #region Dependency properties

    /// <summary>Identifies the <see cref="DataSource"/> dependency property.</summary>
    public static readonly DependencyProperty DataSourceProperty = DependencyProperty.Register(
        nameof(DataSource), typeof(object), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((GanttView)d).OnDataSourceChanged(e.NewValue)),
        v => v is null || v is IEnumerable || v is IListSource);

    /// <summary>Identifies the <see cref="TimeScale"/> dependency property.</summary>
    public static readonly DependencyProperty TimeScaleProperty = DependencyProperty.Register(
        nameof(TimeScale), typeof(GanttTimeScale), typeof(GanttView),
        new FrameworkPropertyMetadata(GanttTimeScale.Weeks, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()),
        v => Enum.IsDefined((GanttTimeScale)v));

    /// <summary>Identifies the <see cref="ShowToday"/> dependency property.</summary>
    public static readonly DependencyProperty ShowTodayProperty = DependencyProperty.Register(
        nameof(ShowToday), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="ShowProgress"/> dependency property.</summary>
    public static readonly DependencyProperty ShowProgressProperty = DependencyProperty.Register(
        nameof(ShowProgress), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="AllowDrag"/> dependency property.</summary>
    public static readonly DependencyProperty AllowDragProperty = DependencyProperty.Register(
        nameof(AllowDrag), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="AllowResize"/> dependency property.</summary>
    public static readonly DependencyProperty AllowResizeProperty = DependencyProperty.Register(
        nameof(AllowResize), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="AllowLink"/> dependency property.</summary>
    public static readonly DependencyProperty AllowLinkProperty = DependencyProperty.Register(
        nameof(AllowLink), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="CriticalPath"/> dependency property.</summary>
    public static readonly DependencyProperty CriticalPathProperty = DependencyProperty.Register(
        nameof(CriticalPath), typeof(bool), typeof(GanttView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateData()));

    /// <summary>Identifies the <see cref="TaskListWidth"/> dependency property.</summary>
    public static readonly DependencyProperty TaskListWidthProperty = DependencyProperty.Register(
        nameof(TaskListWidth), typeof(int), typeof(GanttView),
        new FrameworkPropertyMetadata(260, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()),
        v => (int)v >= 100 && (int)v <= 1000);

    /// <summary>Identifies the <see cref="IdMember"/> dependency property.</summary>
    public static readonly DependencyProperty IdMemberProperty = DependencyProperty.Register(
        nameof(IdMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Id", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="TextMember"/> dependency property.</summary>
    public static readonly DependencyProperty TextMemberProperty = DependencyProperty.Register(
        nameof(TextMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Text", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="StartMember"/> dependency property.</summary>
    public static readonly DependencyProperty StartMemberProperty = DependencyProperty.Register(
        nameof(StartMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Start", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="EndMember"/> dependency property.</summary>
    public static readonly DependencyProperty EndMemberProperty = DependencyProperty.Register(
        nameof(EndMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("End", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ProgressMember"/> dependency property.</summary>
    public static readonly DependencyProperty ProgressMemberProperty = DependencyProperty.Register(
        nameof(ProgressMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Progress", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ToneMember"/> dependency property.</summary>
    public static readonly DependencyProperty ToneMemberProperty = DependencyProperty.Register(
        nameof(ToneMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Tone", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="MilestoneMember"/> dependency property.</summary>
    public static readonly DependencyProperty MilestoneMemberProperty = DependencyProperty.Register(
        nameof(MilestoneMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("Milestone", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ParentIdMember"/> dependency property.</summary>
    public static readonly DependencyProperty ParentIdMemberProperty = DependencyProperty.Register(
        nameof(ParentIdMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("ParentId", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="DependsOnMember"/> dependency property.</summary>
    public static readonly DependencyProperty DependsOnMemberProperty = DependencyProperty.Register(
        nameof(DependsOnMember), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata("DependsOn", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).MemberChanged(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="TaskHeaderText"/> dependency property.</summary>
    public static readonly DependencyProperty TaskHeaderTextProperty = DependencyProperty.Register(
        nameof(TaskHeaderText), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="TodayText"/> dependency property.</summary>
    public static readonly DependencyProperty TodayTextProperty = DependencyProperty.Register(
        nameof(TodayText), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="MilestoneText"/> dependency property.</summary>
    public static readonly DependencyProperty MilestoneTextProperty = DependencyProperty.Register(
        nameof(MilestoneText), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="NoTasksText"/> dependency property.</summary>
    public static readonly DependencyProperty NoTasksTextProperty = DependencyProperty.Register(
        nameof(NoTasksText), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="WeekNumberText"/> dependency property.</summary>
    public static readonly DependencyProperty WeekNumberTextProperty = DependencyProperty.Register(
        nameof(WeekNumberText), typeof(string), typeof(GanttView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GanttView)d).InvalidateView()));
    #endregion

    #region Properties

    /// <summary>
    /// Gets the owned tasks. Assigning DataSource replaces these with bound projections.
    /// </summary>
    [Category("Data"), Description("Gets the owned tasks. Assigning DataSource replaces these with bound projections.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public GanttTaskCollection Tasks { get; }

    /// <summary>
    /// Gets the working calendar used by dragging, background shading and critical-path duration.
    /// </summary>
    [Category("Data"), Description("Gets the working calendar used by dragging, background shading and critical-path duration.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public GanttWorkCalendar WorkCalendar { get; }

    /// <summary>
    /// Gets or sets an IEnumerable or IListSource. IBindingList and INotifyCollectionChanged changes refresh task projections.
    /// </summary>
    [Category("Data"), DefaultValue(null), Description("Gets or sets an IEnumerable or IListSource. IBindingList changes refresh task projections.")]
    public object DataSource
    {
        get => GetValue(DataSourceProperty);
        set => SetValue(DataSourceProperty, value);
    }

    /// <summary>
    /// Gets or sets the timeline header scale.
    /// </summary>
    [Category("Behavior"), DefaultValue(GanttTimeScale.Weeks), Description("Gets or sets the timeline header scale.")]
    public GanttTimeScale TimeScale
    {
        get => (GanttTimeScale)GetValue(TimeScaleProperty);
        set => SetValue(TimeScaleProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the current date marker is visible.
    /// </summary>
    [Category("Behavior"), DefaultValue(true), Description("Gets or sets whether the current date marker is visible.")]
    public bool ShowToday
    {
        get => (bool)GetValue(ShowTodayProperty);
        set => SetValue(ShowTodayProperty, value);
    }

    /// <summary>
    /// Gets or sets whether completion fills and drag handles are visible.
    /// </summary>
    [Category("Behavior"), DefaultValue(true), Description("Gets or sets whether completion fills and drag handles are visible.")]
    public bool ShowProgress
    {
        get => (bool)GetValue(ShowProgressProperty);
        set => SetValue(ShowProgressProperty, value);
    }

    /// <summary>
    /// Gets or sets whether users may move task bars.
    /// </summary>
    [Category("Behavior"), DefaultValue(true), Description("Gets or sets whether users may move task bars.")]
    public bool AllowDrag
    {
        get => (bool)GetValue(AllowDragProperty);
        set => SetValue(AllowDragProperty, value);
    }

    /// <summary>
    /// Gets or sets whether users may drag bar endpoints or completion handles.
    /// </summary>
    [Category("Behavior"), DefaultValue(true), Description("Gets or sets whether users may drag bar endpoints or completion handles.")]
    public bool AllowResize
    {
        get => (bool)GetValue(AllowResizeProperty);
        set => SetValue(AllowResizeProperty, value);
    }

    /// <summary>
    /// Gets or sets whether users may drag finish-to-start dependency links.
    /// </summary>
    [Category("Behavior"), DefaultValue(true), Description("Gets or sets whether users may drag finish-to-start dependency links.")]
    public bool AllowLink
    {
        get => (bool)GetValue(AllowLinkProperty);
        set => SetValue(AllowLinkProperty, value);
    }

    /// <summary>
    /// Gets or sets whether zero-slack tasks are highlighted.
    /// </summary>
    [Category("Behavior"), DefaultValue(false), Description("Gets or sets whether zero-slack tasks are highlighted.")]
    public bool CriticalPath
    {
        get => (bool)GetValue(CriticalPathProperty);
        set => SetValue(CriticalPathProperty, value);
    }

    /// <summary>
    /// Gets or sets the task-list width in pixels (100 through 1000).
    /// </summary>
    [Category("Behavior"), DefaultValue(260), Description("Gets or sets the task-list width in pixels.")]
    public int TaskListWidth
    {
        get => (int)GetValue(TaskListWidthProperty);
        set => SetValue(TaskListWidthProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Id. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Id"), Description("Gets or sets the bound member used for Id. Empty optional mappings use defaults.")]
    public string IdMember
    {
        get => (string)GetValue(IdMemberProperty);
        set => SetValue(IdMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Text. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Text"), Description("Gets or sets the bound member used for Text. Empty optional mappings use defaults.")]
    public string TextMember
    {
        get => (string)GetValue(TextMemberProperty);
        set => SetValue(TextMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Start. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Start"), Description("Gets or sets the bound member used for Start. Empty optional mappings use defaults.")]
    public string StartMember
    {
        get => (string)GetValue(StartMemberProperty);
        set => SetValue(StartMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for End. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("End"), Description("Gets or sets the bound member used for End. Empty optional mappings use defaults.")]
    public string EndMember
    {
        get => (string)GetValue(EndMemberProperty);
        set => SetValue(EndMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Progress. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Progress"), Description("Gets or sets the bound member used for Progress. Empty optional mappings use defaults.")]
    public string ProgressMember
    {
        get => (string)GetValue(ProgressMemberProperty);
        set => SetValue(ProgressMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Tone. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Tone"), Description("Gets or sets the bound member used for Tone. Empty optional mappings use defaults.")]
    public string ToneMember
    {
        get => (string)GetValue(ToneMemberProperty);
        set => SetValue(ToneMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for Milestone. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("Milestone"), Description("Gets or sets the bound member used for Milestone. Empty optional mappings use defaults.")]
    public string MilestoneMember
    {
        get => (string)GetValue(MilestoneMemberProperty);
        set => SetValue(MilestoneMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for ParentId. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("ParentId"), Description("Gets or sets the bound member used for ParentId. Empty optional mappings use defaults.")]
    public string ParentIdMember
    {
        get => (string)GetValue(ParentIdMemberProperty);
        set => SetValue(ParentIdMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the bound member used for DependsOn. Empty optional mappings use defaults.
    /// </summary>
    [Category("Data"), DefaultValue("DependsOn"), Description("Gets or sets the bound member used for DependsOn. Empty optional mappings use defaults.")]
    public string DependsOnMember
    {
        get => (string)GetValue(DependsOnMemberProperty);
        set => SetValue(DependsOnMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "TASK" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “TASK”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string TaskHeaderText
    {
        get => (string)GetValue(TaskHeaderTextProperty);
        set => SetValue(TaskHeaderTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "TODAY" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “TODAY”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string TodayText
    {
        get => (string)GetValue(TodayTextProperty);
        set => SetValue(TodayTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "milestone" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “milestone”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string MilestoneText
    {
        get => (string)GetValue(MilestoneTextProperty);
        set => SetValue(MilestoneTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "No project tasks" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No project tasks”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string NoTasksText
    {
        get => (string)GetValue(NoTasksTextProperty);
        set => SetValue(NoTasksTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "W{0}" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “W{0}”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string WeekNumberText
    {
        get => (string)GetValue(WeekNumberTextProperty);
        set => SetValue(WeekNumberTextProperty, value);
    }
    #endregion

    #region Methods

    /// <summary>
    /// Rebuilds the task projections from DataSource (call after changing a plain list).
    /// </summary>
    public void RefreshData()
    {
        if (DataSource == null)
        {
            bound.Clear();
            InvalidateData();
            return;
        }

        var source = (DataSource is IListSource list ? list.GetList() : DataSource) as IEnumerable;
        var staged = new List<GanttTask>();
        var records = new Dictionary<GanttTask, object>();
        int index = 0;
        foreach (object record in source)
        {
            var task = new GanttTask
            {
                Id = Convert.ToString(Read(record, IdMember), CultureInfo.InvariantCulture) is string id && id.Length > 0 ? id : "row-" + index,
                Text = Convert.ToString(Read(record, TextMember), CultureInfo.CurrentCulture) ?? "",
                Start = Date(Read(record, StartMember), DateTime.Today),
                End = Date(Read(record, EndMember), DateTime.Today.AddDays(1)),
                Progress = Read(record, ProgressMember) is object progress ? Convert.ToDouble(progress, CultureInfo.InvariantCulture) : 0,
                ParentId = Convert.ToString(Read(record, ParentIdMember), CultureInfo.InvariantCulture) ?? "",
                Milestone = Read(record, MilestoneMember) is object milestone && Convert.ToBoolean(milestone, CultureInfo.InvariantCulture),
                DependsOn = Read(record, DependsOnMember) is IEnumerable<string> links ? links.ToArray() : Array.Empty<string>(),
                Tag = record,
            };
            if (Enum.TryParse(Convert.ToString(Read(record, ToneMember), CultureInfo.InvariantCulture), true, out MeterTone tone) && Enum.IsDefined(tone))
            {
                task.Tone = tone;
            }

            staged.Add(task);
            records.Add(task, record);
            index++;
        }

        // Validate the projected graph before replacing the tasks.
        var check = new GanttTaskCollection();
        foreach (GanttTask task in staged)
        {
            check.Add(task);
        }

        check.Clear();
        refreshing = true;
        try
        {
            Tasks.Clear();
            bound.Clear();
            foreach (GanttTask task in staged)
            {
                Tasks.Add(task);
                bound.Add(task, records[task]);
            }
        }
        finally
        {
            refreshing = false;
        }

        InvalidateData();
    }

    /// <summary>
    /// Proposes new dates for a task through TaskMoving. A move keeps the working-day duration; a resize uses
    /// <paramref name="end"/>. Returns true when the change commits.
    /// </summary>
    /// <param name="task">An owned task.</param>
    /// <param name="start">The proposed start date.</param>
    /// <param name="end">The proposed exclusive end date (resize).</param>
    /// <param name="resize">Whether the edit is a resize (Operation "Resize") rather than a move ("Move").</param>
    /// <returns>Whether the change committed.</returns>
    public bool RescheduleTask(GanttTask task, DateTime start, DateTime end, bool resize = false)
    {
        RequireOwned(task);
        if (start.Year >= 9999 || start.Year < 2 || end.Year >= 9999 || (end - start).TotalDays > 36525)
        {
            return false;
        }

        start = WorkCalendar.NextWorkingDay(start.Date);
        if (!resize)
        {
            end = task.Milestone ? start : WorkCalendar.AddWorkingDays(start, Math.Max(1, WorkCalendar.WorkingDays(task.Start, task.End)));
        }

        return Change(task, start, task.Milestone ? start : end.Date, task.Progress, resize ? "Resize" : "Move");
    }

    /// <summary>
    /// Proposes a completion percentage through TaskMoving (Operation "Progress").
    /// </summary>
    /// <param name="task">An owned task.</param>
    /// <param name="progress">Zero through 100.</param>
    /// <returns>Whether the change committed.</returns>
    public bool SetTaskProgress(GanttTask task, double progress)
    {
        RequireOwned(task);
        return Change(task, task.Start, task.End, progress, "Progress");
    }

    /// <summary>
    /// Adds a finish-to-start dependency after DependencyCreated; cycles throw, early successors and cancellation return false.
    /// </summary>
    /// <param name="predecessor">The task that must finish first.</param>
    /// <param name="successor">The dependent task.</param>
    /// <returns>Whether the link was added.</returns>
    public bool AddDependency(GanttTask predecessor, GanttTask successor)
    {
        RequireOwned(predecessor);
        RequireOwned(successor);
        if (successor.Links.Contains(predecessor.Id))
        {
            return false;
        }

        string[] links = successor.Links.Concat(new[] { predecessor.Id }).ToArray();
        Tasks.Validate(successor, successor.ParentId, links);
        if (successor.Start < (predecessor.Milestone ? predecessor.Start : predecessor.End))
        {
            return false;
        }

        var e = new GanttDependencyEventArgs(predecessor, successor);
        OnDependencyCreated(e);
        if (e.Cancel || successor.Owner != Tasks || predecessor.Owner != Tasks || successor.Start < (predecessor.Milestone ? predecessor.Start : predecessor.End))
        {
            return false;
        }

        Tasks.Validate(successor, successor.ParentId, links);
        if (!WriteBound(successor, new[] { DependsOnMember }, new object[] { links }))
        {
            return false;
        }

        successor.DependsOn = links;
        return true;
    }

    /// <summary>
    /// Returns the identities of the zero-slack tasks (the critical path, in working days).
    /// </summary>
    /// <returns>The critical task identities.</returns>
    public string[] GetCriticalTaskIds()
    {
        var map = new Dictionary<string, GanttTask>(StringComparer.Ordinal);
        var successors = new Dictionary<string, List<GanttTask>>(StringComparer.Ordinal);
        foreach (GanttTask task in Tasks)
        {
            map[task.Id] = task;
        }

        foreach (GanttTask task in Tasks)
        {
            foreach (string id in task.Links)
            {
                if (!successors.TryGetValue(id, out List<GanttTask> list))
                {
                    successors[id] = list = new List<GanttTask>();
                }

                list.Add(task);
            }
        }

        var early = new Dictionary<string, double>(StringComparer.Ordinal);
        var late = new Dictionary<string, double>(StringComparer.Ordinal);
        double Duration(GanttTask task) => task.Milestone ? 0 : Math.Max(1, WorkCalendar.WorkingDays(task.Start, task.End));
        double Finish(GanttTask task)
        {
            if (early.TryGetValue(task.Id, out double result))
            {
                return result;
            }

            result = task.Links.Where(map.ContainsKey).Select(id => Finish(map[id])).DefaultIfEmpty(0).Max() + Duration(task);
            early[task.Id] = result;
            return result;
        }

        double length = Tasks.Select(Finish).DefaultIfEmpty(0).Max();
        double Latest(GanttTask task)
        {
            if (late.TryGetValue(task.Id, out double result))
            {
                return result;
            }

            result = successors.TryGetValue(task.Id, out List<GanttTask> next) ? next.Select(t => Latest(t) - Duration(t)).DefaultIfEmpty(length).Min() : length;
            late[task.Id] = result;
            return result;
        }

        return Tasks.Where(t => Math.Abs(Latest(t) - Finish(t)) < 0.0001).Select(t => t.Id).ToArray();
    }

    /// <summary>
    /// Scrolls the timeline so that <paramref name="date"/> is at its left edge.
    /// </summary>
    /// <param name="date">The date to show.</param>
    public void ScrollTo(DateTime date) => ScrollToDate(date);

    /// <summary>
    /// Expands every summary task.
    /// </summary>
    public void ExpandAll()
    {
        collapsed.Clear();
        InvalidateData();
    }

    /// <summary>
    /// Expands or collapses the children of a task.
    /// </summary>
    /// <param name="task">An owned task.</param>
    /// <param name="expanded">Whether to show its children.</param>
    public void SetExpanded(GanttTask task, bool expanded)
    {
        RequireOwned(task);
        if (expanded)
        {
            collapsed.Remove(task.Id);
        }
        else
        {
            collapsed.Add(task.Id);
        }

        InvalidateData();
    }

    #endregion

    #region Implementation

    private IBindingList bindingList;
    private System.Collections.Specialized.INotifyCollectionChanged notifyList;
    private int revision;
    private bool editing, refreshing;
    private readonly Dictionary<GanttTask, object> bound = new();
    private readonly HashSet<string> collapsed = new(StringComparer.Ordinal);

    private void OnDataSourceChanged(object value)
    {
        if (bindingList != null)
        {
            bindingList.ListChanged -= BoundListChanged;
        }

        if (notifyList != null)
        {
            notifyList.CollectionChanged -= BoundCollectionChanged;
        }

        object list = value is IListSource source ? source.GetList() : value;
        bindingList = list as IBindingList;
        notifyList = bindingList == null ? list as System.Collections.Specialized.INotifyCollectionChanged : null;
        if (bindingList != null)
        {
            bindingList.ListChanged += BoundListChanged;
        }

        if (notifyList != null)
        {
            notifyList.CollectionChanged += BoundCollectionChanged;
        }

        RefreshData();
    }

    private void MemberChanged()
    {
        if (DataSource != null)
        {
            RefreshData();
        }
    }

    private static DateTime Date(object value, DateTime fallback) => value == null ? fallback : Convert.ToDateTime(value, CultureInfo.CurrentCulture).Date;

    private static object Read(object record, string member) =>
        string.IsNullOrEmpty(member) || record == null ? null : record is IDictionary dictionary ? dictionary[member] : System.Windows.Controls.Modern.DataMembers.Of(record)[member]?.GetValue(record);

    private void RequireOwned(GanttTask task)
    {
        if (task == null || task.Owner != Tasks)
        {
            throw new ArgumentException("Task must belong to this view.");
        }
    }

    private void TasksChanged(object sender, EventArgs e)
    {
        if (!refreshing)
        {
            InvalidateData();
        }
    }

    private void BoundListChanged(object sender, ListChangedEventArgs e)
    {
        if (!editing)
        {
            RefreshData();
        }
    }

    private void BoundCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (!editing)
        {
            RefreshData();
        }
    }

    private void InvalidateData()
    {
        unchecked
        {
            revision++;
        }

        InvalidateView();
    }

    private bool WriteBound(GanttTask task, string[] members, object[] values)
    {
        if (!bound.TryGetValue(task, out object record))
        {
            return true;
        }

        PropertyDescriptor[] props = members.Select(m => System.Windows.Controls.Modern.DataMembers.Of(record)[m]).ToArray();
        if (record is not IDictionary && props.Any(p => p == null || p.IsReadOnly))
        {
            return false;
        }

        if (members.Any(string.IsNullOrEmpty) || (record is IDictionary readOnly && (readOnly.IsReadOnly || (readOnly.IsFixedSize && members.Any(m => !readOnly.Contains(m))))))
        {
            return false;
        }

        object[] old = members.Select(m => Read(record, m)).ToArray();
        editing = true;
        int applied = 0;
        try
        {
            for (; applied < members.Length; applied++)
            {
                if (record is IDictionary dictionary)
                {
                    dictionary[members[applied]] = values[applied];
                }
                else
                {
                    props[applied].SetValue(record, ConvertMemberValue(values[applied], props[applied].PropertyType));
                }
            }

            return true;
        }
        catch
        {
            for (int i = applied - 1; i >= 0; i--)
            {
                if (record is IDictionary dictionary)
                {
                    dictionary[members[i]] = old[i];
                }
                else
                {
                    props[i].SetValue(record, old[i]);
                }
            }

            return false;
        }
        finally
        {
            editing = false;
        }
    }

    private static object ConvertMemberValue(object value, Type target)
    {
        target = Nullable.GetUnderlyingType(target) ?? target;
        if (value == null || target.IsInstanceOfType(value))
        {
            return value;
        }

        if (target.IsEnum)
        {
            return Enum.Parse(target, Convert.ToString(value, CultureInfo.InvariantCulture), true);
        }

        return Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
    }

    private bool Change(GanttTask task, DateTime start, DateTime end, double progress, string operation)
    {
        if (editing || !double.IsFinite(progress) || progress < 0 || progress > 100 || (!task.Milestone && end <= start))
        {
            return false;
        }

        bool ValidDates()
        {
            foreach (string id in task.Links)
            {
                if (Tasks.Find(id) is GanttTask p && start < (p.Milestone ? p.Start : p.End))
                {
                    return false;
                }
            }

            return !Tasks.Any(t => t.Links.Contains(task.Id) && t.Start < (task.Milestone ? start : end));
        }

        if (!ValidDates())
        {
            return false;
        }

        var e = new GanttTaskChangeEventArgs(task, start, end, progress, operation);
        editing = true;
        try
        {
            OnTaskMoving(e);
        }
        finally
        {
            editing = false;
        }

        if (e.Cancel || task.Owner != Tasks || !ValidDates())
        {
            return false;
        }

        if (operation == "Progress")
        {
            if (!WriteBound(task, new[] { ProgressMember }, new object[] { progress }))
            {
                return false;
            }

            task.Progress = progress;
            OnProgressChanged(e);
        }
        else
        {
            if (!WriteBound(task, new[] { StartMember, EndMember }, new object[] { start, end }))
            {
                return false;
            }

            task.SetDates(start, end);
            if (operation == "Resize")
            {
                OnTaskResized(e);
            }
            else
            {
                OnTaskMoved(e);
            }
        }

        return true;
    }

    #endregion
}
