// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

/// <summary>
/// Displays appointments in day, week, work week, month, agenda and resource timeline layouts.
/// </summary>
/// <remarks>
/// Appointments and resources are owned collections. Recurring appointments expand into occurrences in the visible
/// range; dragging an occurrence detaches it. Dragging empty slots proposes a new appointment (AppointmentCreating),
/// dragging an appointment moves it (AppointmentMoving) and dragging its trailing edge resizes it (AppointmentResizing).
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	var scheduler = new SchedulerView { View = SchedulerViewMode.Week, StartHour = 8, EndHour = 18 };
///	scheduler.Appointments.Add(new SchedulerAppointment { Text = "Planning", Start = monday.AddHours(9), End = monday.AddHours(10) });
///	scheduler.AppointmentMoving += (sender, e) => e.Cancel = e.Start.Hour < 9;
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Appointments)), DefaultEvent(nameof(AppointmentClick))]
[Description("Displays appointments in calendar and resource timeline layouts.")]
[System.Windows.Markup.ContentProperty(nameof(Appointments))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class SchedulerView : ModernControl
{
    #region Constructors

    static SchedulerView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SchedulerView), new FrameworkPropertyMetadata(typeof(SchedulerView)));
        FocusableProperty.OverrideMetadata(typeof(SchedulerView), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(SchedulerView), new FrameworkPropertyMetadata(true));
    }

    /// <summary>
    /// Creates a week view of today from 8:00 to 18:00 with 30-minute slots.
    /// </summary>
    public SchedulerView()
    {
        appointments.Changed += DataChanged;
        resources.Changed += DataChanged;
        InitializeView();
        if (Date != DateTime.Today)
        {
            SetCurrentValue(DateProperty, DateTime.Today);
        }
    }

    #endregion

    #region Events

    /// <summary>Occurs before a dragged range becomes an appointment; set Cancel to reject it.</summary>
    [Category("Behavior"), Description("Occurs before a dragged range becomes an appointment; set Cancel to reject it.")]
    public event EventHandler<SchedulerAppointmentChangingEventArgs> AppointmentCreating;

    /// <summary>Raises AppointmentCreating.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentCreating(SchedulerAppointmentChangingEventArgs e) => AppointmentCreating?.Invoke(this, e);

    /// <summary>Occurs before an occurrence is moved; set Cancel to reject it.</summary>
    [Category("Behavior"), Description("Occurs before an occurrence is moved; set Cancel to reject it.")]
    public event EventHandler<SchedulerAppointmentChangingEventArgs> AppointmentMoving;

    /// <summary>Raises AppointmentMoving.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentMoving(SchedulerAppointmentChangingEventArgs e) => AppointmentMoving?.Invoke(this, e);

    /// <summary>Occurs before an occurrence is resized; set Cancel to reject it.</summary>
    [Category("Behavior"), Description("Occurs before an occurrence is resized; set Cancel to reject it.")]
    public event EventHandler<SchedulerAppointmentChangingEventArgs> AppointmentResizing;

    /// <summary>Raises AppointmentResizing.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentResizing(SchedulerAppointmentChangingEventArgs e) => AppointmentResizing?.Invoke(this, e);

    /// <summary>Occurs after an occurrence is moved.</summary>
    [Category("Behavior"), Description("Occurs after an occurrence is moved.")]
    public event EventHandler<SchedulerAppointmentEventArgs> AppointmentMoved;

    /// <summary>Raises AppointmentMoved.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentMoved(SchedulerAppointmentEventArgs e) => AppointmentMoved?.Invoke(this, e);

    /// <summary>Occurs after an occurrence is resized.</summary>
    [Category("Behavior"), Description("Occurs after an occurrence is resized.")]
    public event EventHandler<SchedulerAppointmentEventArgs> AppointmentResized;

    /// <summary>Raises AppointmentResized.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentResized(SchedulerAppointmentEventArgs e) => AppointmentResized?.Invoke(this, e);

    /// <summary>Occurs when an appointment is activated.</summary>
    [Category("Behavior"), Description("Occurs when an appointment is activated.")]
    public event EventHandler<SchedulerAppointmentEventArgs> AppointmentClick;

    /// <summary>Raises AppointmentClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentClick(SchedulerAppointmentEventArgs e) => AppointmentClick?.Invoke(this, e);

    /// <summary>Occurs when an appointment is double-clicked.</summary>
    [Category("Behavior"), Description("Occurs when an appointment is double-clicked.")]
    public event EventHandler<SchedulerAppointmentEventArgs> AppointmentDoubleClick;

    /// <summary>Raises AppointmentDoubleClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnAppointmentDoubleClick(SchedulerAppointmentEventArgs e) => AppointmentDoubleClick?.Invoke(this, e);

    /// <summary>Occurs when an empty slot is double-clicked or activated with Enter.</summary>
    [Category("Behavior"), Description("Occurs when an empty slot is double-clicked or activated with Enter.")]
    public event EventHandler<SchedulerSlotEventArgs> SlotDoubleClick;

    /// <summary>Raises SlotDoubleClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnSlotDoubleClick(SchedulerSlotEventArgs e) => SlotDoubleClick?.Invoke(this, e);

    /// <summary>Occurs after the calendar layout changes.</summary>
    [Category("Behavior"), Description("Occurs after the calendar layout changes.")]
    public event EventHandler<EventArgs> ViewChanged;

    /// <summary>Raises ViewChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnViewChanged(EventArgs e) => ViewChanged?.Invoke(this, e);

    /// <summary>Occurs after the visible date range changes.</summary>
    [Category("Behavior"), Description("Occurs after the visible date range changes.")]
    public event EventHandler<EventArgs> RangeChanged;

    /// <summary>Raises RangeChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnRangeChanged(EventArgs e) => RangeChanged?.Invoke(this, e);

    #endregion

    #region Dependency properties

    /// <summary>Identifies the <see cref="View"/> dependency property.</summary>
    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View), typeof(SchedulerViewMode), typeof(SchedulerView),
        new FrameworkPropertyMetadata(SchedulerViewMode.Week, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).OnViewPropertyChanged()),
        v => Enum.IsDefined((SchedulerViewMode)v));

    /// <summary>Identifies the <see cref="Date"/> dependency property.</summary>
    public static readonly DependencyProperty DateProperty = DependencyProperty.Register(
        nameof(Date), typeof(DateTime), typeof(SchedulerView),
        new FrameworkPropertyMetadata(DateTime.Today, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).OnDatePropertyChanged(), (_, v) => CoerceDate((DateTime)v)));

    /// <summary>Identifies the <see cref="StartHour"/> dependency property.</summary>
    public static readonly DependencyProperty StartHourProperty = DependencyProperty.Register(
        nameof(StartHour), typeof(int), typeof(SchedulerView),
        new FrameworkPropertyMetadata(8, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed(), (d, v) => CoerceStartHour(d, v)),
        v => (int)v >= 0 && (int)v <= 23);

    /// <summary>Identifies the <see cref="EndHour"/> dependency property.</summary>
    public static readonly DependencyProperty EndHourProperty = DependencyProperty.Register(
        nameof(EndHour), typeof(int), typeof(SchedulerView),
        new FrameworkPropertyMetadata(18, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed(), (d, v) => CoerceEndHour(d, v)),
        v => (int)v >= 1 && (int)v <= 24);

    /// <summary>Identifies the <see cref="SlotDuration"/> dependency property.</summary>
    public static readonly DependencyProperty SlotDurationProperty = DependencyProperty.Register(
        nameof(SlotDuration), typeof(int), typeof(SchedulerView),
        new FrameworkPropertyMetadata(30, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()),
        v => (int)v >= 1 && (int)v <= 60 && 60 % (int)v == 0);

    /// <summary>Identifies the <see cref="ShowCurrentTime"/> dependency property.</summary>
    public static readonly DependencyProperty ShowCurrentTimeProperty = DependencyProperty.Register(
        nameof(ShowCurrentTime), typeof(bool), typeof(SchedulerView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()));

    /// <summary>Identifies the <see cref="AllowCreate"/> dependency property.</summary>
    public static readonly DependencyProperty AllowCreateProperty = DependencyProperty.Register(
        nameof(AllowCreate), typeof(bool), typeof(SchedulerView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()));

    /// <summary>Identifies the <see cref="AllowMove"/> dependency property.</summary>
    public static readonly DependencyProperty AllowMoveProperty = DependencyProperty.Register(
        nameof(AllowMove), typeof(bool), typeof(SchedulerView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()));

    /// <summary>Identifies the <see cref="AllowResize"/> dependency property.</summary>
    public static readonly DependencyProperty AllowResizeProperty = DependencyProperty.Register(
        nameof(AllowResize), typeof(bool), typeof(SchedulerView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()));

    /// <summary>Identifies the <see cref="NewAppointmentText"/> dependency property.</summary>
    public static readonly DependencyProperty NewAppointmentTextProperty = DependencyProperty.Register(
        nameof(NewAppointmentText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).Changed()));

    /// <summary>Identifies the <see cref="TodayText"/> dependency property.</summary>
    public static readonly DependencyProperty TodayTextProperty = DependencyProperty.Register(
        nameof(TodayText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="DayText"/> dependency property.</summary>
    public static readonly DependencyProperty DayTextProperty = DependencyProperty.Register(
        nameof(DayText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="WeekText"/> dependency property.</summary>
    public static readonly DependencyProperty WeekTextProperty = DependencyProperty.Register(
        nameof(WeekText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="WorkWeekText"/> dependency property.</summary>
    public static readonly DependencyProperty WorkWeekTextProperty = DependencyProperty.Register(
        nameof(WorkWeekText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="MonthText"/> dependency property.</summary>
    public static readonly DependencyProperty MonthTextProperty = DependencyProperty.Register(
        nameof(MonthText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="AgendaText"/> dependency property.</summary>
    public static readonly DependencyProperty AgendaTextProperty = DependencyProperty.Register(
        nameof(AgendaText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="TimelineText"/> dependency property.</summary>
    public static readonly DependencyProperty TimelineTextProperty = DependencyProperty.Register(
        nameof(TimelineText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="AllDayText"/> dependency property.</summary>
    public static readonly DependencyProperty AllDayTextProperty = DependencyProperty.Register(
        nameof(AllDayText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="NoAppointmentsText"/> dependency property.</summary>
    public static readonly DependencyProperty NoAppointmentsTextProperty = DependencyProperty.Register(
        nameof(NoAppointmentsText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="ResourceText"/> dependency property.</summary>
    public static readonly DependencyProperty ResourceTextProperty = DependencyProperty.Register(
        nameof(ResourceText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="UnassignedText"/> dependency property.</summary>
    public static readonly DependencyProperty UnassignedTextProperty = DependencyProperty.Register(
        nameof(UnassignedText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="PreviousPeriodText"/> dependency property.</summary>
    public static readonly DependencyProperty PreviousPeriodTextProperty = DependencyProperty.Register(
        nameof(PreviousPeriodText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="NextPeriodText"/> dependency property.</summary>
    public static readonly DependencyProperty NextPeriodTextProperty = DependencyProperty.Register(
        nameof(NextPeriodText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));

    /// <summary>Identifies the <see cref="CurrentTimeText"/> dependency property.</summary>
    public static readonly DependencyProperty CurrentTimeTextProperty = DependencyProperty.Register(
        nameof(CurrentTimeText), typeof(string), typeof(SchedulerView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SchedulerView)d).InvalidateView()));
    #endregion

    #region Properties

    /// <summary>
    /// Gets the owned appointments. Item edits refresh the view automatically.
    /// </summary>
    [Category("Behavior"), Description("Owned appointments. Item edits refresh the view automatically.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public AppointmentCollection Appointments => appointments;

    /// <summary>
    /// Gets the owned resources displayed as timeline rows.
    /// </summary>
    [Category("Behavior"), Description("Owned resources displayed as timeline rows.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public ResourceCollection Resources => resources;

    /// <summary>
    /// Gets the inclusive first visible date.
    /// </summary>
    [Category("Behavior"), Description("Inclusive first visible date."), Browsable(false)]
    public DateTime RangeStart => GetRange().Start;

    /// <summary>
    /// Gets the exclusive date after the last visible date.
    /// </summary>
    [Category("Behavior"), Description("Exclusive date after the last visible date."), Browsable(false)]
    public DateTime RangeEnd => GetRange().End;

    /// <summary>
    /// Gets or sets the calendar layout.
    /// </summary>
    [Category("Behavior"), Description("Calendar layout."), DefaultValue(SchedulerViewMode.Week)]
    public SchedulerViewMode View
    {
        get => (SchedulerViewMode)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    /// <summary>
    /// Gets or sets the anchor date used to determine the visible calendar range (date portion; years 2 through 9998).
    /// </summary>
    [Category("Behavior"), Description("Anchor date used to determine the visible calendar range.")]
    public DateTime Date
    {
        get => (DateTime)GetValue(DateProperty);
        set => SetValue(DateProperty, value);
    }

    /// <summary>
    /// Gets or sets the first visible hour, inclusive, from 0 through 23 (less than EndHour).
    /// </summary>
    [Category("Behavior"), Description("First visible hour, inclusive, from 0 through 23."), DefaultValue(8)]
    public int StartHour
    {
        get => (int)GetValue(StartHourProperty);
        set => SetValue(StartHourProperty, value);
    }

    /// <summary>
    /// Gets or sets the last visible hour, exclusive, from 1 through 24 (greater than StartHour).
    /// </summary>
    [Category("Behavior"), Description("Last visible hour, exclusive, from 1 through 24."), DefaultValue(18)]
    public int EndHour
    {
        get => (int)GetValue(EndHourProperty);
        set => SetValue(EndHourProperty, value);
    }

    /// <summary>
    /// Gets or sets the slot duration in minutes; a positive divisor of 60.
    /// </summary>
    [Category("Behavior"), Description("Slot duration in minutes; a positive divisor of 60."), DefaultValue(30)]
    public int SlotDuration
    {
        get => (int)GetValue(SlotDurationProperty);
        set => SetValue(SlotDurationProperty, value);
    }

    /// <summary>
    /// Shows the current time marker using application-local time.
    /// </summary>
    [Category("Behavior"), Description("Shows the current time marker using application-local time."), DefaultValue(true)]
    public bool ShowCurrentTime
    {
        get => (bool)GetValue(ShowCurrentTimeProperty);
        set => SetValue(ShowCurrentTimeProperty, value);
    }

    /// <summary>
    /// Allows pointer range selection to create appointments.
    /// </summary>
    [Category("Behavior"), Description("Allows pointer range selection to create appointments."), DefaultValue(true)]
    public bool AllowCreate
    {
        get => (bool)GetValue(AllowCreateProperty);
        set => SetValue(AllowCreateProperty, value);
    }

    /// <summary>
    /// Allows appointments to move between times and resources.
    /// </summary>
    [Category("Behavior"), Description("Allows appointments to move between times and resources."), DefaultValue(true)]
    public bool AllowMove
    {
        get => (bool)GetValue(AllowMoveProperty);
        set => SetValue(AllowMoveProperty, value);
    }

    /// <summary>
    /// Allows appointments to be resized from their trailing edge.
    /// </summary>
    [Category("Behavior"), Description("Allows appointments to be resized from their trailing edge."), DefaultValue(true)]
    public bool AllowResize
    {
        get => (bool)GetValue(AllowResizeProperty);
        set => SetValue(AllowResizeProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "New appointment" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “New appointment”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string NewAppointmentText
    {
        get => (string)GetValue(NewAppointmentTextProperty);
        set => SetValue(NewAppointmentTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Today" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Today”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string TodayText
    {
        get => (string)GetValue(TodayTextProperty);
        set => SetValue(TodayTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Day" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Day”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string DayText
    {
        get => (string)GetValue(DayTextProperty);
        set => SetValue(DayTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Week" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Week”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string WeekText
    {
        get => (string)GetValue(WeekTextProperty);
        set => SetValue(WeekTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Work week" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Work week”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string WorkWeekText
    {
        get => (string)GetValue(WorkWeekTextProperty);
        set => SetValue(WorkWeekTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Month" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Month”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string MonthText
    {
        get => (string)GetValue(MonthTextProperty);
        set => SetValue(MonthTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Agenda" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Agenda”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string AgendaText
    {
        get => (string)GetValue(AgendaTextProperty);
        set => SetValue(AgendaTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Timeline" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Timeline”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string TimelineText
    {
        get => (string)GetValue(TimelineTextProperty);
        set => SetValue(TimelineTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "All day" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “All day”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string AllDayText
    {
        get => (string)GetValue(AllDayTextProperty);
        set => SetValue(AllDayTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "No appointments" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No appointments”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string NoAppointmentsText
    {
        get => (string)GetValue(NoAppointmentsTextProperty);
        set => SetValue(NoAppointmentsTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Resource" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Resource”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string ResourceText
    {
        get => (string)GetValue(ResourceTextProperty);
        set => SetValue(ResourceTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Unassigned" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Unassigned”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string UnassignedText
    {
        get => (string)GetValue(UnassignedTextProperty);
        set => SetValue(UnassignedTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Previous period" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Previous period”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string PreviousPeriodText
    {
        get => (string)GetValue(PreviousPeriodTextProperty);
        set => SetValue(PreviousPeriodTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Next period" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Next period”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string NextPeriodText
    {
        get => (string)GetValue(NextPeriodTextProperty);
        set => SetValue(NextPeriodTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Current time" text. Null selects the built-in text; an empty string suppresses it.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Current time”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string CurrentTimeText
    {
        get => (string)GetValue(CurrentTimeTextProperty);
        set => SetValue(CurrentTimeTextProperty, value);
    }
    #endregion

    #region Methods

    /// <summary>
    /// Moves the visible range one period back (-1) or forward (1): a month, a week or a day depending on View.
    /// </summary>
    /// <param name="direction">-1 or 1.</param>
    public void Navigate(int direction)
    {
        if (direction != -1 && direction != 1)
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        Date = View == SchedulerViewMode.Month ? Date.AddMonths(direction) : Date.AddDays(direction * (View == SchedulerViewMode.Day || View == SchedulerViewMode.Timeline ? 1 : 7));
    }

    /// <summary>
    /// Shows the period containing today.
    /// </summary>
    public void Today() => Date = DateTime.Today;

    /// <summary>
    /// Returns the appointment occurrences intersecting the visible range (recurrences expanded), by start.
    /// </summary>
    /// <returns>The visible occurrences.</returns>
    public IReadOnlyList<SchedulerAppointmentEventArgs> GetOccurrences()
    {
        (DateTime Start, DateTime End) range = GetRange();
        var result = new List<SchedulerAppointmentEventArgs>();
        foreach (SchedulerAppointment item in Appointments)
        {
            if (item.End <= item.Start)
            {
                continue;
            }

            TimeSpan duration = item.End - item.Start;
            SchedulerRecurrence rule = item.Recurrence;
            int first = 0;
            if (rule != null)
            {
                DateTime earliest = range.Start.Ticks > duration.Ticks ? range.Start - duration : DateTime.MinValue;
                double delta = Math.Max(0, (earliest - item.Start).TotalDays);
                first = rule.Frequency switch
                {
                    SchedulerRecurrenceFrequency.Daily => (int)(delta / rule.Interval),
                    SchedulerRecurrenceFrequency.Weekly => (int)(delta / (7d * rule.Interval)),
                    SchedulerRecurrenceFrequency.Monthly => Math.Max(0, ((((earliest.Year - item.Start.Year) * 12) + earliest.Month - item.Start.Month) / rule.Interval) - 1),
                    _ => Math.Max(0, ((earliest.Year - item.Start.Year) / rule.Interval) - 1),
                };
            }

            for (int i = first; ; i++)
            {
                if ((rule == null && i > 0) || (rule != null && rule.Count > 0 && i >= rule.Count))
                {
                    break;
                }

                DateTime start;
                try
                {
                    start = rule == null ? item.Start : rule.Frequency switch
                    {
                        SchedulerRecurrenceFrequency.Daily => item.Start.AddDays((double)i * rule.Interval),
                        SchedulerRecurrenceFrequency.Weekly => item.Start.AddDays((double)i * rule.Interval * 7),
                        SchedulerRecurrenceFrequency.Monthly => item.Start.AddMonths(checked(i * rule.Interval)),
                        _ => item.Start.AddYears(checked(i * rule.Interval)),
                    };
                }
                catch (ArgumentOutOfRangeException)
                {
                    break;
                }
                catch (OverflowException)
                {
                    break;
                }

                if (start >= range.End || (rule?.Until != null && start.Date > rule.Until.Value.Date))
                {
                    break;
                }

                if (DateTime.MaxValue - start < duration)
                {
                    break;
                }

                DateTime end = start + duration;
                if (end > range.Start && !item.ExcludedStarts.Contains(start))
                {
                    result.Add(new SchedulerAppointmentEventArgs(item, start, start, end, item.ResourceId));
                }

                if (result.Count > 10000)
                {
                    throw new InvalidOperationException("The visible range contains more than 10000 occurrences.");
                }
            }
        }

        return result.OrderBy(x => x.Start).ThenBy(x => x.Appointment.Id).ToArray();
    }

    #endregion

    #region Implementation

    private readonly AppointmentCollection appointments = new();
    private readonly ResourceCollection resources = new();
    private int revision;

    private static object CoerceDate(DateTime value)
    {
        value = value.Date;
        if (value.Year < 2 || value.Year > 9998)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        return value;
    }

    private static object CoerceStartHour(DependencyObject d, object value)
    {
        if ((int)value >= ((SchedulerView)d).EndHour)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "StartHour must be less than EndHour.");
        }

        return value;
    }

    private static object CoerceEndHour(DependencyObject d, object value)
    {
        if ((int)value <= ((SchedulerView)d).StartHour)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "EndHour must be greater than StartHour.");
        }

        return value;
    }

    private void OnViewPropertyChanged()
    {
        Changed();
        OnViewChanged(EventArgs.Empty);
        OnRangeChanged(EventArgs.Empty);
    }

    private void OnDatePropertyChanged()
    {
        Changed();
        OnRangeChanged(EventArgs.Empty);
    }

    private void DataChanged(object sender, EventArgs e) => Changed();

    private void Changed()
    {
        revision++;
        InvalidateView();
    }

    private (DateTime Start, DateTime End) GetRange()
    {
        DateTime start = Date.Date;
        switch (View)
        {
            case SchedulerViewMode.Week:
            case SchedulerViewMode.WorkWeek:
                start = start.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                return (start, start.AddDays(View == SchedulerViewMode.WorkWeek ? 5 : 7));
            case SchedulerViewMode.Month:
                start = new DateTime(start.Year, start.Month, 1);
                start = start.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                return (start, start.AddDays(42));
            case SchedulerViewMode.Agenda:
                return (start, start.AddDays(7));
            default:
                return (start, start.AddDays(1));
        }
    }

    // The user actions of the control (appointment click, slot double click, create, move, resize, navigate) are
    // raised by the interaction code (SchedulerView.View.cs) through these methods, with the web control's validation.
    private bool TrySlot(DateTime start, DateTime end, string resource)
    {
        resource ??= "";
        return end > start && start >= RangeStart && start < RangeEnd && (end - start).TotalDays <= 366 &&
            (resource.Length == 0 || Resources.Any(x => x.Id == resource)) && start.Second == 0 && end.Second == 0;
    }

    private void ProcessSlotDoubleClick(DateTime start, DateTime end, string resource)
    {
        if (IsEnabled && TrySlot(start, end, resource))
        {
            OnSlotDoubleClick(new SchedulerSlotEventArgs(start, end, resource ?? ""));
        }
    }

    private void ProcessCreate(DateTime start, DateTime end, string resource, bool allDay)
    {
        resource ??= "";
        if (!IsEnabled || !AllowCreate || !TrySlot(start, end, resource) || start.Minute % SlotDuration != 0 || end.Minute % SlotDuration != 0)
        {
            InvalidateView();
            return;
        }

        var item = new SchedulerAppointment { Start = start, End = end, ResourceId = resource, Text = ControlText.Get("SchedulerViewDefaultNewAppointmentText", NewAppointmentText), AllDay = View == SchedulerViewMode.Month || allDay };
        var args = new SchedulerAppointmentChangingEventArgs(item, start, start, end, resource);
        OnAppointmentCreating(args);
        if (!args.Cancel && item.End > item.Start && item.Owner == null)
        {
            Appointments.Add(item);
        }

        InvalidateView();
    }

    private void ProcessChange(SchedulerAppointmentEventArgs occurrence, DateTime start, DateTime end, string resource, bool resize)
    {
        resource ??= "";
        if (!IsEnabled || !(resize ? AllowResize : AllowMove) || !TrySlot(start, end, resource))
        {
            InvalidateView();
            return;
        }

        if (occurrence == null || (occurrence.Appointment.AllDay && (start.TimeOfDay != TimeSpan.Zero || end.TimeOfDay != TimeSpan.Zero))
            || (resize && (start != occurrence.Start || resource != occurrence.ResourceId)) || (!resize && end - start != occurrence.End - occurrence.Start))
        {
            InvalidateView();
            return;
        }

        var args = new SchedulerAppointmentChangingEventArgs(occurrence.Appointment, occurrence.Start, start, end, resource);
        int before = revision;
        if (resize)
        {
            OnAppointmentResizing(args);
        }
        else
        {
            OnAppointmentMoving(args);
        }

        if (args.Cancel || before != revision)
        {
            InvalidateView();
            return;
        }

        SchedulerAppointment item = occurrence.Appointment;
        if (item.Recurrence != null)
        {
            // Dragging an occurrence detaches it from the series.
            item.ExcludedStarts.Add(occurrence.Start);
            item = new SchedulerAppointment { Text = item.Text, Tone = item.Tone, AllDay = item.AllDay, Tag = item.Tag, Start = start, End = end, ResourceId = resource };
            Appointments.Add(item);
        }
        else
        {
            item.Start = start;
            item.End = end;
            item.ResourceId = resource;
        }

        var committed = new SchedulerAppointmentEventArgs(item, occurrence.Start, start, end, resource);
        if (resize)
        {
            OnAppointmentResized(committed);
        }
        else
        {
            OnAppointmentMoved(committed);
        }

        Changed();
    }

    private void ProcessNavigate(string action)
    {
        if (!IsEnabled)
        {
            return;
        }

        try
        {
            if (action == "today")
            {
                Today();
            }
            else if (action == "next" || action == "previous")
            {
                Navigate(action == "next" ? 1 : -1);
            }
            else if (Enum.TryParse(action, out SchedulerViewMode mode) && Enum.IsDefined(mode))
            {
                View = mode;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            InvalidateView();
        }
    }

    #endregion
}
