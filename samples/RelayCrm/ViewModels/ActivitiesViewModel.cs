// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// Activities as a calendar (the scheduler and the timeline of the selected day) or as a list, filtered by type and user
/// (the Wisej ActivitiesView). Double-clicking a slot logs an activity there; an activity opens the record it relates to.
/// </summary>
public sealed class ActivitiesViewModel : PageViewModel
{
    private bool _isList;
    private int _typeIndex;
    private int _userId;
    private DateTime _rangeStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddDays(-7);
    private DateTime _rangeEnd = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1).AddDays(7);
    private IReadOnlyList<ActivityRow> _calendarRows = [];
    private IReadOnlyList<ActivityRow> _listRows = [];
    private DateTime _selectedDay = DateTime.Today;
    private IReadOnlyList<TimelineEntry> _day = [];
    private string _dayText = "", _countText = "0 activities";
    private ActivityRow _selected;

    public ActivitiesViewModel()
    {
        Types = ["All types", "Call", "Email", "Meeting", "Note"];
        var users = new List<ListItem> { new(0, "All users") };
        Notify.Try(() =>
        {
            foreach (UserItem user in LookupService.Users())
            {
                users.Add(new ListItem(user.Id, user.Name));
                if (!CurrentUser.SeesAll && user.Id == CurrentUser.Id)
                {
                    _userId = user.Id;
                }
            }
        }, "Loading the users");
        Users = users;

        CalendarCommand = new RelayCommand(() => IsList = false);
        ListCommand = new RelayCommand(() => IsList = true);
        LogCommand = new AsyncCommand(() => LogAsync(null, SelectedType ?? ActivityType.Call));
        LogOnDayCommand = new AsyncCommand(() =>
        {
            // The day of the timeline: the morning, or now when it is today.
            DateTime date = _selectedDay == DateTime.Today ? DateTime.Now : _selectedDay.AddHours(9);
            return LogAsync(date, SelectedType ?? ActivityType.Meeting);
        });
        ExportCommand = new AsyncCommand(() => CsvExport.SaveAsync(_listRows.ToList(), "activities.csv",
            new CsvColumn<ActivityRow>("Type", r => r.TypeName), new CsvColumn<ActivityRow>("Subject", r => r.Subject),
            new CsvColumn<ActivityRow>("Details", r => r.Details), new CsvColumn<ActivityRow>("Related to", r => r.RelatedText),
            new CsvColumn<ActivityRow>("User", r => r.UserName), new CsvColumn<ActivityRow>("Date", r => r.Date)));
        OpenCommand = new AsyncCommand(p => OpenRelatedAsync(p as ActivityRow ?? Selected));
        DeleteCommand = new AsyncCommand(p => DeleteAsync(p as ActivityRow ?? Selected));
    }

    public override Page Page => Page.Activities;

    /// <summary>The list instead of the calendar.</summary>
    public bool IsList
    {
        get => _isList;
        set
        {
            if (Set(ref _isList, value))
            {
                Refresh();
            }
        }
    }

    public IReadOnlyList<string> Types { get; }

    public int TypeIndex
    {
        get => _typeIndex;
        set
        {
            if (Set(ref _typeIndex, value))
            {
                Refresh();
            }
        }
    }

    public IReadOnlyList<ListItem> Users { get; }

    public int UserId
    {
        get => _userId;
        set
        {
            if (Set(ref _userId, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>The activities of the range the calendar shows (its appointments).</summary>
    public IReadOnlyList<ActivityRow> CalendarRows { get => _calendarRows; private set => Set(ref _calendarRows, value); }

    /// <summary>The activities of the list.</summary>
    public IReadOnlyList<ActivityRow> ListRows { get => _listRows; private set => Set(ref _listRows, value); }

    /// <summary>The day the timeline shows.</summary>
    public DateTime SelectedDay
    {
        get => _selectedDay;
        set
        {
            if (Set(ref _selectedDay, value.Date))
            {
                ShowSelectedDay();
            }
        }
    }

    /// <summary>"Monday, October 19  ·  3 activities".</summary>
    public string DayText { get => _dayText; private set => Set(ref _dayText, value); }

    public IReadOnlyList<TimelineEntry> Day { get => _day; private set => Set(ref _day, value); }

    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    /// <summary>The activity the menu and the keyboard act on (the list's row, the calendar's activity clicked last).</summary>
    public ActivityRow Selected { get => _selected; set => Set(ref _selected, value); }

    public ICommand CalendarCommand { get; }

    public ICommand ListCommand { get; }

    public ICommand LogCommand { get; }

    public ICommand LogOnDayCommand { get; }

    public ICommand ExportCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand DeleteCommand { get; }

    private ActivityType? SelectedType => _typeIndex > 0 ? (ActivityType)(_typeIndex - 1) : null;

    private int? SelectedUserId => _userId == 0 ? null : _userId;

    /// <summary>The range the calendar shows changed (the scheduler's RangeChanged).</summary>
    public void SetRange(DateTime start, DateTime end)
    {
        _rangeStart = start.Date;
        _rangeEnd = end.Date.AddDays(1);
        if (!_isList)
        {
            LoadCalendar();
        }
    }

    public override void Refresh()
    {
        if (_isList)
        {
            LoadList();
        }
        else
        {
            LoadCalendar();
        }
    }

    /// <summary>A slot of the calendar was double-clicked: logs an activity there (a day of the month: in the morning).</summary>
    public Task LogAtAsync(DateTime start)
    {
        SelectedDay = start.Date;
        return LogAsync(start.TimeOfDay == TimeSpan.Zero ? start.AddHours(9) : start, SelectedType ?? ActivityType.Meeting);
    }

    private void LoadCalendar()
    {
        List<ActivityRow> rows = null;
        if (!Notify.Try(() => rows = ActivityService.Range(_rangeStart, _rangeEnd, SelectedType, SelectedUserId), "Loading the calendar"))
        {
            return;
        }

        CalendarRows = rows;
        CountText = rows.Count == 1 ? "1 activity in view" : rows.Count + " activities in view";
        ShowSelectedDay();
    }

    private void ShowSelectedDay()
    {
        DateTime start = _selectedDay, end = start.AddDays(1);
        List<ActivityRow> rows = _calendarRows.Where(r => r.Date >= start && r.Date < end).OrderBy(r => r.Date).ToList();
        DayText = start.ToString("dddd, MMMM d", Fmt.Culture) + "  ·  " + (rows.Count == 0 ? "no activities" : rows.Count == 1 ? "1 activity" : rows.Count + " activities");
        DateTime now = DateTime.Now;
        Day = rows.Select(r => TimelineEntry.Create(r.Date, r.Subject ?? r.TypeName,
            r.TypeName + (string.IsNullOrEmpty(r.RelatedText) ? "" : " · " + r.RelatedText) + " · " + r.UserName + (r.Duration > 0 ? " · " + r.Duration + " min" : ""),
            r.TypeIcon, r.Date > now ? TimelineTone.Primary : TimelineTone.Neutral, r)).ToList();
    }

    private void LoadList()
    {
        List<ActivityRow> rows = null;
        if (!Notify.Try(() => rows = ActivityService.List(SelectedType, SelectedUserId), "Loading the activities"))
        {
            return;
        }

        ListRows = rows;
        CountText = rows.Count == 1 ? "1 activity" : rows.Count + " activities";
    }

    private async Task LogAsync(DateTime? date, ActivityType type)
    {
        if (await AppDialogs.LogActivityAsync(type: type, date: date))
        {
            Refresh();
        }
    }

    /// <summary>Opens the record an activity relates to: its deal, else its contact, else its company.</summary>
    public async Task OpenRelatedAsync(ActivityRow row)
    {
        if (row is null)
        {
            return;
        }

        if (row.DealId is int dealId)
        {
            if (await Navigator.OpenDealAsync(dealId))
            {
                Refresh();
            }
        }
        else if (row.ContactId is int contactId)
        {
            Navigator.OpenContact(contactId);
        }
        else if (row.CompanyId is int companyId)
        {
            Navigator.OpenCompany(companyId);
        }
        else
        {
            await AppDialogs.MessageAsync("Activity", row.TypeName + " · " + Fmt.DateAndTime(row.Date) + "\n\n" + row.Subject
                + (string.IsNullOrWhiteSpace(row.Body) ? "" : "\n\n" + row.Body));
        }
    }

    private async Task DeleteAsync(ActivityRow row)
    {
        if (row is not null && await AppDialogs.ConfirmAsync("Delete activity", "Delete \"" + row.Subject + "\"? This cannot be undone.", "Delete")
            && Notify.Try(() => ActivityService.Delete(row.Id), "Deleting the activity"))
        {
            Notify.Success(row.TypeName + " deleted.");
            Refresh();
        }
    }
}
