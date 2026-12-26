// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays daily values as a contribution calendar with week columns and seven day rows.
/// </summary>
/// <remarks>
/// Dates retain their calendar date without time-zone conversion. Duplicate dates are summed.
/// Missing dates have zero value. Nonnegative values are divided into Levels intensity bands,
/// including the zero band, relative to the largest value in the displayed range.
/// Bound lists with change notifications refresh automatically; call RefreshData for other sources.
/// Clicking a day raises CellClick, dragging selects a range (RangeSelected), hovering raises CellHover and shows the
/// ToolTipFormat tip. Keyboard: arrows move the active day, Shift extends the range, Enter/Space click. When the
/// calendar is wider than the control it scrolls horizontally (mouse wheel; the keyboard follows the active day).
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var calendar = new HeatmapCalendar { Tone = MeterTone.Success };
/// calendar.SetDateRange(new DateTime(2026, 4, 1), new DateTime(2026, 9, 30));
/// calendar.DataSource = new[] { new { Date = new DateTime(2026, 4, 2), Value = 12d } };
/// calendar.CellClick += (sender, e) => MessageBox.Show($"{e.Date:d}: {e.Value}");
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(DataSource)), DefaultEvent(nameof(CellClick))]
[Description("Displays a contribution calendar with daily intensity cells.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class HeatmapCalendar : VisualControl, WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double CellGap = 3;

    /// <summary>Identifies the <see cref="DataSource"/> property.</summary>
    public static readonly DependencyProperty DataSourceProperty = VisualProps.Register<HeatmapCalendar, object>(nameof(DataSource), null, VisualProps.Render, (c, _, _) => c.RefreshData());

    /// <summary>Identifies the <see cref="Tone"/> property.</summary>
    public static readonly DependencyProperty ToneProperty = VisualProps.Register<HeatmapCalendar, MeterTone>(nameof(Tone), MeterTone.Success);

    /// <summary>Identifies the <see cref="Levels"/> property.</summary>
    public static readonly DependencyProperty LevelsProperty = VisualProps.Register<HeatmapCalendar, int>(nameof(Levels), 5, VisualProps.Measure, validate: v => v is >= 2 and <= 10);

    /// <summary>Identifies the <see cref="CellSize"/> property.</summary>
    public static readonly DependencyProperty CellSizeProperty = VisualProps.Register<HeatmapCalendar, int>(nameof(CellSize), 12, VisualProps.Measure, validate: v => v is >= 4 and <= 64);

    /// <summary>Identifies the <see cref="CellRadius"/> property.</summary>
    public static readonly DependencyProperty CellRadiusProperty = VisualProps.Register<HeatmapCalendar, int>(nameof(CellRadius), 3, validate: v => v is >= 0 and <= 32);

    /// <summary>Identifies the <see cref="ShowMonthLabels"/> property.</summary>
    public static readonly DependencyProperty ShowMonthLabelsProperty = VisualProps.Register<HeatmapCalendar, bool>(nameof(ShowMonthLabels), true, VisualProps.Measure);

    /// <summary>Identifies the <see cref="ShowDayLabels"/> property.</summary>
    public static readonly DependencyProperty ShowDayLabelsProperty = VisualProps.Register<HeatmapCalendar, bool>(nameof(ShowDayLabels), true, VisualProps.Measure);

    /// <summary>Identifies the <see cref="ToolTipFormat"/> property.</summary>
    public static readonly DependencyProperty ToolTipFormatProperty = VisualProps.Register<HeatmapCalendar, string>(nameof(ToolTipFormat), "{0:d}: {1:N0}", VisualProps.None, validate: IsValidFormat, coerce: (_, v) => v ?? "");

    private IList boundSource;
    private readonly List<INotifyPropertyChanged> observedRecords = [];
    private string dateMember = "Date", valueMember = "Value";
    private DateTime startDate, endDate;
    private double[] values;
    private int _hover = -1;
    private int _active;
    private int _anchor = -1;
    private int _end = -1;
    private bool _dragging;
    private bool _pointerFocus;
    private double _scrollX;

    static HeatmapCalendar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(HeatmapCalendar), new FrameworkPropertyMetadata(typeof(HeatmapCalendar)));
    }

    /// <summary>Initializes a calendar showing the current year with five intensity levels.</summary>
    public HeatmapCalendar()
    {
        startDate = new DateTime(DateTime.Today.Year, 1, 1);
        endDate = new DateTime(DateTime.Today.Year, 12, 31);
        values = new double[(endDate - startDate).Days + 1];
        AutomationProperties.SetName(this, ControlText.Get("HeatmapCalendarDefaultAccessibleText", null));
    }

    #region Events

    /// <summary>Occurs when a day is clicked or activated with Enter or Space.</summary>
    [Category("Action"), Description("Occurs when a day is activated.")]
    public event EventHandler<HeatmapCellEventArgs> CellClick;

    /// <summary>Occurs when the pointer enters a different day.</summary>
    [Category("Action"), Description("Occurs when the pointer enters a different day.")]
    public event EventHandler<HeatmapCellEventArgs> CellHover;

    /// <summary>Occurs when a date range is selected by dragging or Shift plus an arrow key.</summary>
    [Category("Action"), Description("Occurs when an inclusive date range is selected.")]
    public event EventHandler<HeatmapRangeEventArgs> RangeSelected;

    /// <summary>Raises the CellClick event.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCellClick(HeatmapCellEventArgs e)
    {
        CellClick?.Invoke(this, e);
        OnClick(e);
    }

    /// <summary>Raises the CellHover event.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCellHover(HeatmapCellEventArgs e) => CellHover?.Invoke(this, e);

    /// <summary>Raises the RangeSelected event.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnRangeSelected(HeatmapRangeEventArgs e) => RangeSelected?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets an enumerable source or IListSource containing daily records.</summary>
    /// <remarks>
    /// DateMember and ValueMember default to Date and Value. Date values must be DateTime, DateTimeOffset or
    /// DateOnly; values must be finite and nonnegative. INotifyCollectionChanged, IBindingList and
    /// INotifyPropertyChanged records refresh the calendar.
    /// </remarks>
    [DefaultValue(null), Category("Data"), Description("Source of daily records; duplicate dates are summed.")]
    public object DataSource
    {
        get => GetValue(DataSourceProperty);
        set
        {
            // Validate before assigning: invalid records leave the current source in place.
            _ = BuildValues(ResolveSource(value), startDate, endDate);
            SetValue(DataSourceProperty, value);
        }
    }

    /// <summary>Gets or sets the record property containing the calendar date.</summary>
    [DefaultValue("Date"), Category("Data"), Description("Record property containing the calendar date.")]
    public string DateMember
    {
        get => dateMember;
        set
        {
            value = string.IsNullOrEmpty(value) ? "Date" : value;
            if (dateMember == value)
            {
                return;
            }

            string old = dateMember;
            dateMember = value;
            try
            {
                RefreshData();
            }
            catch
            {
                dateMember = old;
                throw;
            }
        }
    }

    /// <summary>Gets or sets the record property containing the nonnegative numeric value.</summary>
    [DefaultValue("Value"), Category("Data"), Description("Record property containing the nonnegative numeric value.")]
    public string ValueMember
    {
        get => valueMember;
        set
        {
            value = string.IsNullOrEmpty(value) ? "Value" : value;
            if (valueMember == value)
            {
                return;
            }

            string old = valueMember;
            valueMember = value;
            try
            {
                RefreshData();
            }
            catch
            {
                valueMember = old;
                throw;
            }
        }
    }

    /// <summary>Gets or sets the inclusive first date. The default is the first day of the current year.</summary>
    /// <remarks>Time and DateTimeKind are discarded. Use SetDateRange to change both endpoints atomically.</remarks>
    [Category("Data"), Description("First displayed calendar date, inclusive.")]
    public DateTime StartDate { get => startDate; set => SetDateRange(value, endDate); }

    /// <summary>Gets or sets the inclusive last date. The default is the last day of the current year.</summary>
    /// <remarks>Time and DateTimeKind are discarded. Use SetDateRange to change both endpoints atomically.</remarks>
    [Category("Data"), Description("Last displayed calendar date, inclusive.")]
    public DateTime EndDate { get => endDate; set => SetDateRange(startDate, value); }

    /// <summary>Gets or sets the semantic color used for positive values.</summary>
    [DefaultValue(MeterTone.Success), Category("Appearance"), Description("Semantic color for positive values.")]
    public MeterTone Tone { get => (MeterTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets the number of intensity bands, including zero, from 2 through 10.</summary>
    [DefaultValue(5), Category("Appearance"), Description("Number of intensity bands including zero, from 2 through 10.")]
    public int Levels { get => (int)GetValue(LevelsProperty); set => SetValue(LevelsProperty, value); }

    /// <summary>Gets or sets the square cell size in pixels, from 4 through 64.</summary>
    [DefaultValue(12), Category("Appearance"), Description("Square cell size in pixels, from 4 through 64.")]
    public int CellSize { get => (int)GetValue(CellSizeProperty); set => SetValue(CellSizeProperty, value); }

    /// <summary>Gets or sets the cell corner radius in pixels, capped visually at half the cell size.</summary>
    [DefaultValue(3), Category("Appearance"), Description("Cell corner radius in pixels, visually capped at half the cell size.")]
    public int CellRadius { get => (int)GetValue(CellRadiusProperty); set => SetValue(CellRadiusProperty, value); }

    /// <summary>Gets or sets whether abbreviated month labels are shown above the grid.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Shows abbreviated month labels above the grid.")]
    public bool ShowMonthLabels { get => (bool)GetValue(ShowMonthLabelsProperty); set => SetValue(ShowMonthLabelsProperty, value); }

    /// <summary>Gets or sets whether Monday, Wednesday and Friday labels are shown beside the grid.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Shows Monday, Wednesday and Friday labels beside the grid.")]
    public bool ShowDayLabels { get => (bool)GetValue(ShowDayLabelsProperty); set => SetValue(ShowDayLabelsProperty, value); }

    /// <summary>Gets or sets the composite tooltip format: {0} is the date and {1} the daily sum.</summary>
    [DefaultValue("{0:d}: {1:N0}"), Category("Appearance"), Description("Composite tooltip format: date {0}, daily sum {1}.")]
    public string ToolTipFormat { get => (string)GetValue(ToolTipFormatProperty); set => SetValue(ToolTipFormatProperty, value); }

    #endregion

    #region Methods

    /// <summary>Sets both inclusive endpoints atomically (at most ten years).</summary>
    /// <param name="start">The first date.</param>
    /// <param name="end">The last date.</param>
    /// <exception cref="ArgumentOutOfRangeException">End precedes start or the range is longer than ten years.</exception>
    public void SetDateRange(DateTime start, DateTime end)
    {
        start = DateTime.SpecifyKind(start.Date, DateTimeKind.Unspecified);
        end = DateTime.SpecifyKind(end.Date, DateTimeKind.Unspecified);
        if (end < start || (end - start).Days >= 3660)
        {
            throw new ArgumentOutOfRangeException(nameof(end));
        }

        if (startDate == start && endDate == end)
        {
            return;
        }

        double[] snapshot = BuildValues(boundSource, start, end);
        startDate = start;
        endDate = end;
        values = snapshot;
        DataChanged();
    }

    /// <summary>Re-reads the data source (for sources without change notifications).</summary>
    public void RefreshData()
    {
        IList source = ResolveSource(DataSource);
        double[] snapshot = BuildValues(source, startDate, endDate);
        UnwireSource();
        boundSource = source;
        values = snapshot;
        WireSource();
        DataChanged();
    }

    #endregion

    #region Data

    private static bool IsValidFormat(string format)
    {
        if (format is null)
        {
            return true;
        }

        try
        {
            _ = string.Format(CultureInfo.CurrentCulture, format, DateTime.Today, 0d);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void DataChanged()
    {
        ResetInteraction();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private static IList ResolveSource(object source)
    {
        if (source is null)
        {
            return null;
        }

        if (source is IListSource listSource)
        {
            source = listSource.GetList();
        }

        if (source is IList list)
        {
            return list;
        }

        if (source is IEnumerable enumerable && source is not string)
        {
            return enumerable.Cast<object>().ToArray();
        }

        throw new ArgumentException("DataSource must be enumerable or implement IListSource.", nameof(source));
    }

    private static object ReadMember(object record, string name)
    {
        if (record is IDictionary dictionary && dictionary.Contains(name))
        {
            return dictionary[name];
        }

        PropertyDescriptor property = System.Windows.Controls.Modern.DataMembers.Of(record).Find(name, true);
        return property is null ? throw new ArgumentException("Data member not found: " + name) : property.GetValue(record);
    }

    private double[] BuildValues(IList source, DateTime start, DateTime end)
    {
        var result = new double[(end - start).Days + 1];
        if (source is null)
        {
            return result;
        }

        foreach (object record in source)
        {
            if (record is null)
            {
                continue;
            }

            object rawDate = ReadMember(record, dateMember);
            if (rawDate is null || rawDate == DBNull.Value)
            {
                continue;
            }

            DateTime date = rawDate switch
            {
                DateTime time => time.Date,
                DateTimeOffset offset => offset.Date,
                DateOnly day => day.ToDateTime(TimeOnly.MinValue),
                _ => throw new ArgumentException("DateMember must contain DateTime, DateTimeOffset, or DateOnly."),
            };
            if (date < start || date > end)
            {
                continue;
            }

            object rawValue = ReadMember(record, valueMember);
            double value = rawValue is null || rawValue == DBNull.Value ? 0 : Convert.ToDouble(rawValue, CultureInfo.CurrentCulture);
            if (!double.IsFinite(value) || value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(DataSource), "Values must be finite and nonnegative.");
            }

            int index = (date - start).Days;
            result[index] += value;
            if (!double.IsFinite(result[index]))
            {
                throw new ArgumentOutOfRangeException(nameof(DataSource), "The daily sum must be finite.");
            }
        }

        return result;
    }

    private void WireSource()
    {
        if (boundSource is IBindingList binding)
        {
            binding.ListChanged += SourceListChanged;
            return;
        }

        if (boundSource is INotifyCollectionChanged observable)
        {
            observable.CollectionChanged += SourceCollectionChanged;
        }

        if (boundSource is not null)
        {
            foreach (INotifyPropertyChanged record in boundSource.OfType<INotifyPropertyChanged>().Distinct(ReferenceEqualityComparer.Instance).Cast<INotifyPropertyChanged>())
            {
                observedRecords.Add(record);
                record.PropertyChanged += SourceItemChanged;
            }
        }
    }

    private void UnwireSource()
    {
        if (boundSource is IBindingList binding)
        {
            binding.ListChanged -= SourceListChanged;
        }
        else if (boundSource is INotifyCollectionChanged observable)
        {
            observable.CollectionChanged -= SourceCollectionChanged;
        }

        foreach (INotifyPropertyChanged record in observedRecords)
        {
            record.PropertyChanged -= SourceItemChanged;
        }

        observedRecords.Clear();
    }

    private void SourceListChanged(object sender, ListChangedEventArgs e) => RefreshData();

    private void SourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => RefreshData();

    private void SourceItemChanged(object sender, PropertyChangedEventArgs e) => RefreshData();

    /// <summary>The daily sums of the displayed range.</summary>
    internal double[] Values => values;

    #endregion

    #region Layout and painting

    private void ResetInteraction()
    {
        _hover = -1;
        _anchor = _end = -1;
        _dragging = false;
        _active = Math.Min(_active, Math.Max(0, (values?.Length ?? 1) - 1));
        SetHotPart(null);
    }

    internal static Color ToneColor(DependencyObject e, MeterTone tone) => tone switch
    {
        MeterTone.Neutral => ModernTheme.Get(e, "HeatmapCalendar.Neutral", "#94A3B8", "#8A96AB"),
        MeterTone.Primary => ModernTheme.Get(e, "HeatmapCalendar.Primary", "#4F46E5", "#7C75FF"),
        MeterTone.Warning => ModernTheme.Get(e, "HeatmapCalendar.Warning", "#F59A23", "#F5A83F"),
        MeterTone.Danger => ModernTheme.Get(e, "HeatmapCalendar.Danger", "#EF3340", "#F25C6A"),
        _ => ModernTheme.Get(e, "HeatmapCalendar.Success", "#00AE60", "#22C77F"),
    };

    /// <summary>The day-of-week offset of the first date (Monday = 0).</summary>
    private int Offset => ((int)startDate.DayOfWeek + 6) % 7;

    /// <summary>The layout of the calendar (wisej.web.HeatmapCalendar.js _geometry).</summary>
    internal readonly record struct CalendarGeometry(double Size, double Step, int Columns, double Left, double Top, double Width, double Height);

    internal CalendarGeometry GetGeometry()
    {
        double size = CellSize, step = size + CellGap;
        int columns = (int)Math.Ceiling((Offset + values.Length) / 7.0);
        double side = ShowDayLabels ? 38 : 4;
        double top = ShowMonthLabels ? 24 : 4;
        return new CalendarGeometry(size, step, columns, side, top, Math.Max((Levels + 4) * step, side + (columns * step) + 4), top + (step * 7) + size + 16);
    }

    /// <summary>The intensity band of a value (0 for none).</summary>
    internal int Level(double value, double maximum) =>
        !(value > 0) || !(maximum > 0) ? 0 : Math.Min(Levels - 1, Math.Max(1, (int)Math.Ceiling(value / maximum * (Levels - 1))));

    /// <summary>The position of a day cell in calendar coordinates (before scrolling).</summary>
    internal Point CellPosition(int index, CalendarGeometry g)
    {
        int position = index + Offset, column = position / 7;
        return new Point(g.Left + (column * g.Step), g.Top + (position % 7 * g.Step));
    }

    /// <summary>The day index under a local point, or -1.</summary>
    internal int HitIndex(Point local)
    {
        CalendarGeometry g = GetGeometry();
        double x = local.X + _scrollX - g.Left, y = local.Y - g.Top;
        if (x < 0 || y < 0 || x >= g.Columns * g.Step || y >= 7 * g.Step || x % g.Step >= g.Size || y % g.Step >= g.Size)
        {
            return -1;
        }

        int column = (int)(x / g.Step);
        int index = (column * 7) + (int)(y / g.Step) - Offset;
        return index >= 0 && index < values.Length ? index : -1;
    }

    /// <summary>The local bounds of a day cell.</summary>
    internal Rect CellBounds(int index)
    {
        CalendarGeometry g = GetGeometry();
        Point p = CellPosition(index, g);
        return new Rect(p.X - _scrollX, p.Y, g.Size, g.Size);
    }

    internal string CellToolTip(int index) => VisualPaint.Format(ToolTipFormat, startDate.AddDays(index), values[index]);

    private double MaxScroll => Math.Max(0, GetGeometry().Width - ActualWidth);

    private void ScrollTo(double x)
    {
        x = Math.Clamp(x, 0, MaxScroll);
        if (x != _scrollX)
        {
            _scrollX = x;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        CalendarGeometry g = GetGeometry();
        return new Size(Math.Min(g.Width, constraint.Width), Math.Min(g.Height, constraint.Height));
    }

    protected override void Paint(DrawingContext dc)
    {
        _scrollX = Math.Clamp(_scrollX, 0, MaxScroll);
        CalendarGeometry g = GetGeometry();
        Color color = ToneColor(this, Tone);
        Color empty = ModernTheme.Get(this, "HeatmapCalendar.Empty", "#E9EDF5", "#2C313C");
        Color label = ModernTheme.Get(this, "HeatmapCalendar.Label", "#8390A8", "#8D99AE");
        Color selection = ModernTheme.Get(this, "HeatmapCalendar.Selection", "#4F46E5", "#8B85FF");
        VisualFont font = VisualPaint.MonoFont(10);
        double maximum = values.Length > 0 ? values.Max() : 0;
        double radius = Math.Min(CellRadius, g.Size / 2);
        int levels = Levels;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        dc.PushTransform(new TranslateTransform(-_scrollX, 0));

        if (ShowMonthLabels)
        {
            int lastColumn = -10;
            for (int i = 0; i < values.Length; i++)
            {
                if (i != 0 && startDate.AddDays(i).Day != 1)
                {
                    continue;
                }

                int column = (i + Offset) / 7;
                if (column - lastColumn < (int)Math.Ceiling(32.0 / g.Step))
                {
                    continue;
                }

                lastColumn = column;
                Point p = CellPosition(i, g);
                string text = startDate.AddDays(i).ToString("MMM", CultureInfo.CurrentCulture).ToUpper(CultureInfo.CurrentCulture);
                VisualPaint.TextAt(dc, this, text, font, p.X, 14, label);
            }
        }

        if (ShowDayLabels)
        {
            DayOfWeek[] days = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];
            for (int i = 0; i < days.Length; i++)
            {
                string text = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(days[i]);
                VisualPaint.TextAt(dc, this, text, font, g.Left - 6, g.Top + (i * 2 * g.Step) + g.Size - 2, label, TextAlignment.Right);
            }
        }

        int from = Math.Min(_anchor, _end), to = Math.Max(_anchor, _end);

        // The active day is outlined while focused by the keyboard or after a click (not on the initial focus).
        bool focused = IsKeyboardFocused && (ShowFocus || _pointerFocus);
        for (int i = 0; i < values.Length; i++)
        {
            Point p = CellPosition(i, g);
            Rect cell = new(p.X, p.Y, g.Size, g.Size);
            VisualPaint.FillRound(dc, empty, cell, radius);
            int level = Level(values[i], maximum);
            if (level > 0)
            {
                VisualPaint.FillRound(dc, VisualPaint.Alpha(color, 0.2 + (0.8 * level / (levels - 1))), cell, radius);
            }

            bool active = i == _active && focused, selected = from >= 0 && i >= from && i <= to;
            if (active || selected)
            {
                Rect ring = cell;
                ring.Inflate(active ? 2 : 1, active ? 2 : 1);
                VisualPaint.StrokeRound(dc, selection, ring, Math.Min(CellRadius + 1, g.Size / 2), active ? 2 : 1);
            }
        }

        // Legend: "0", one swatch per band, the maximum.
        double legendX = Math.Max(g.Left, g.Width - (levels * g.Step) - 44), legendY = g.Top + (g.Step * 7) + 8;
        VisualPaint.TextAt(dc, this, "0", font, legendX - 6, legendY + 9, label, TextAlignment.Right);
        for (int band = 0; band < levels; band++)
        {
            Rect swatch = new(legendX + (band * g.Step), legendY, g.Size, g.Size);
            VisualPaint.FillRound(dc, empty, swatch, 2);
            if (band > 0)
            {
                VisualPaint.FillRound(dc, VisualPaint.Alpha(color, 0.2 + (0.8 * band / (levels - 1))), swatch, 2);
            }
        }

        VisualPaint.TextAt(dc, this, Compact(maximum), font, legendX + (levels * g.Step) + 3, legendY + 9, label);
        dc.Pop();

        // A thin overlay scroll indicator when the calendar is wider than the control.
        if (MaxScroll > 0)
        {
            VisualPaint.FillRound(dc, VisualPaint.Alpha(label, 0.5), ScrollThumb(g), 1.5);
        }

        dc.Pop();
    }

    /// <summary>A compact number ("22", "1.5K", "3M"), like Intl.NumberFormat with notation "compact".</summary>
    internal static string Compact(double value)
    {
        (double divisor, string suffix) = Math.Abs(value) switch
        {
            >= 1e12 => (1e12, "T"),
            >= 1e9 => (1e9, "B"),
            >= 1e6 => (1e6, "M"),
            >= 1e3 => (1e3, "K"),
            _ => (1, ""),
        };

        double scaled = value / divisor;
        return (suffix.Length == 0 && Math.Abs(scaled) >= 100 ? Math.Round(scaled) : Math.Round(scaled, 1)).ToString("0.#", CultureInfo.CurrentCulture) + suffix;
    }

    #endregion

    #region Input

    private void RaiseCellClick(int index)
    {
        if (IsEnabled && index >= 0 && index < values.Length)
        {
            OnCellClick(new HeatmapCellEventArgs(startDate.AddDays(index), values[index]));
        }
    }

    private void RaiseRange(int first, int last)
    {
        if (IsEnabled && first >= 0 && last >= 0 && first < values.Length && last < values.Length)
        {
            OnRangeSelected(new HeatmapRangeEventArgs(startDate.AddDays(Math.Min(first, last)), startDate.AddDays(Math.Max(first, last))));
        }
    }

    protected override object HitTestPart(Point point)
    {
        int index = HitIndex(point);
        return index < 0 ? null : index;
    }

    protected override object GetPartToolTip(object part) => part is int index && !_dragging && index < values.Length ? CellToolTip(index) : null;

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
        if (newPart is not int index || !IsEnabled)
        {
            _hover = -1;
            return;
        }

        if (index != _hover)
        {
            _hover = index;
            OnCellHover(new HeatmapCellEventArgs(startDate.AddDays(index), values[index]));
        }

        if (_dragging && index != _end)
        {
            _active = _end = index;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        int index = HitIndex(e.GetPosition(this));
        if (index < 0)
        {
            return;
        }

        Focus();
        _pointerFocus = true;
        _active = _anchor = _end = index;
        _dragging = true;
        ToolTip = null;
        CaptureMouse();
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleaseMouseCapture();
        ToolTip = GetPartToolTip(HotPart);
        e.Handled = true;
        if (_anchor == _end)
        {
            RaiseCellClick(_end);
        }
        else
        {
            RaiseRange(_anchor, _end);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragging = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        // A notch the calendar cannot use (at its end) goes to the scrollable element around it (scroll chaining).
        if (MaxScroll > 0 && !WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, CanScrollX(-e.Delta)))
        {
            ScrollTo(_scrollX - (e.Delta / 120.0 * GetGeometry().Step * 3));
            WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
            e.Handled = true;
        }
    }

    private Rect ScrollThumb(CalendarGeometry g)
    {
        double track = ActualWidth - 8, thumb = Math.Max(24, track * ActualWidth / g.Width);
        return new Rect(4 + ((track - thumb) * _scrollX / MaxScroll), ActualHeight - 5, thumb, 3);
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        if (MaxScroll > 0)
        {
            CalendarGeometry g = GetGeometry();
            areas.Add(new WpfNt.Windows.Controls.ScrollArea
            {
                Key = this,
                Bounds = new Rect(RenderSize),
                Position = new Point(_scrollX, 0),
                Maximum = new Point(MaxScroll, 0),
                WheelSideways = g.Step * 3,
                WheelTurns = true,
                Thumbs = [ScrollThumb(g)],
            });
        }
    }

    private bool CanScrollX(double delta) => delta != 0 && MaxScroll > 0 && (delta > 0 ? _scrollX < MaxScroll - 0.01 : _scrollX > 0.01);

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the weeks, and a pan or a wheel notch the
    // calendar cannot use goes on to the scrollable element around it.
    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position) =>
        axis == Orientation.Horizontal && CanScrollX(delta);

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position)
    {
        if (axis != Orientation.Horizontal || !CanScrollX(delta))
        {
            return delta;
        }

        double before = _scrollX;
        ScrollTo(_scrollX + delta);
        double used = _scrollX - before;
        return Math.Abs(delta - used) < 1e-9 ? 0 : delta - used;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int count = values.Length;
        if (e.Handled || !IsEnabled || count == 0)
        {
            return;
        }

        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        int index = _active, old = index;
        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                RaiseCellClick(index);
                e.Handled = true;
                return;
            case Key.Left: index += rtl ? 7 : -7; break;
            case Key.Right: index += rtl ? -7 : 7; break;
            case Key.Up: index--; break;
            case Key.Down: index++; break;
            case Key.Home: index = 0; break;
            case Key.End: index = count - 1; break;
            default: return;
        }

        e.Handled = true;
        _active = Math.Clamp(index, 0, count - 1);
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            if (_anchor < 0)
            {
                _anchor = old;
            }

            _end = _active;
            RaiseRange(_anchor, _end);
        }
        else
        {
            _anchor = _end = -1;
        }

        Point p = CellPosition(_active, GetGeometry());
        if (p.X - _scrollX < 40 || p.X - _scrollX > ActualWidth - 40)
        {
            ScrollTo(p.X - 40);
        }

        InvalidateVisual();
    }

    /// <summary>The active (keyboard) day index.</summary>
    internal int ActiveIndex => _active;

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        _pointerFocus = false;
        base.OnLostKeyboardFocus(e);
    }

    #endregion
}
