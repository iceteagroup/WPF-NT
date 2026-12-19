// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>A KPI tile (the Wisej <c>KpiPanel</c> of the dashboard): value, caption, trend and sparkline.</summary>
public sealed record KpiModel(string Title, string Value, string Caption, decimal? Trend, double[] Sparkline);

/// <summary>A point of a dashboard or report chart: its category, its values and the record it stands for (the drill-down).</summary>
public sealed record ChartRow(string Category, double Value, double Previous, object Tag)
{
    public ChartRow(string category, double value, object tag) : this(category, value, 0, tag)
    {
    }
}

/// <summary>A card of an <c>ActionCardList</c> (the dashboard's tasks, a contact's deals).</summary>
public sealed record CardItem(int Id, string Title, string Description, string Meta, string Icon, string IconTone, string Badge, string BadgeTone);

/// <summary>
/// Home page (the Wisej DashboardView): KPIs, charts and lists of the selected period; every widget drills down to the
/// list it summarizes.
/// </summary>
public sealed class DashboardViewModel : PageViewModel
{
    private DashboardData _data;
    private int _periodIndex;
    private string _greeting = "Overview";
    private string _periodText;
    private KpiModel _pipeline, _won, _winRate, _average;
    private IReadOnlyList<ChartRow> _stages = [], _revenue = [], _owners = [];
    private IReadOnlyList<CardItem> _tasks = [];
    private IReadOnlyList<TimelineEntry> _activity = [];
    private IReadOnlyList<DashboardClosingDeal> _closing = [];
    private IReadOnlyList<DashboardAccount> _accounts = [];
    private string _tasksTitle = "My tasks today", _wonTitle = "Won revenue", _accountsTitle = "Top accounts";

    public DashboardViewModel()
    {
        KpiCommand = new RelayCommand(p => OpenKpi(p as string));
        ViewAllTasksCommand = new RelayCommand(() => Navigator.ShowPage(Page.Tasks));
        ViewAllActivityCommand = new RelayCommand(() => Navigator.ShowPage(Page.Activities));
        RefreshCommand = new RelayCommand(Refresh);
        OpenTaskCommand = new AsyncCommand(p => OpenTaskAsync(p as CardItem));
        OpenActivityCommand = new AsyncCommand(p => OpenActivityAsync(p as DashboardActivity));
        OpenClosingDealCommand = new AsyncCommand(async p =>
        {
            if (p is DashboardClosingDeal row && await Navigator.OpenDealAsync(row.Id))
            {
                Refresh();
            }
        });
        OpenAccountCommand = new RelayCommand(p =>
        {
            if (p is DashboardAccount row)
            {
                Navigator.OpenCompany(row.CompanyId);
            }
        });
    }

    public override Page Page => Page.Dashboard;

    /// <summary>The selected period: This month, Quarter, Year (the segmented button).</summary>
    public int PeriodIndex
    {
        get => _periodIndex;
        set
        {
            if (value >= 0 && Set(ref _periodIndex, value) && _data is not null)
            {
                Refresh();
            }
        }
    }

    /// <summary>The data shown (null before the first load).</summary>
    public DashboardData Data => _data;

    public string Greeting { get => _greeting; private set => Set(ref _greeting, value); }

    public string PeriodText { get => _periodText; private set => Set(ref _periodText, value); }

    public KpiModel PipelineKpi { get => _pipeline; private set => Set(ref _pipeline, value); }

    public KpiModel WonKpi { get => _won; private set => Set(ref _won, value); }

    public KpiModel WinRateKpi { get => _winRate; private set => Set(ref _winRate, value); }

    public KpiModel AverageKpi { get => _average; private set => Set(ref _average, value); }

    /// <summary>Pipeline by stage (open deals): "Discovery (9)" and the open value.</summary>
    public IReadOnlyList<ChartRow> Stages { get => _stages; private set => Set(ref _stages, value); }

    /// <summary>Won revenue per week or month, with the previous period.</summary>
    public IReadOnlyList<ChartRow> Revenue { get => _revenue; private set => Set(ref _revenue, value); }

    /// <summary>Open deals by owner.</summary>
    public IReadOnlyList<ChartRow> Owners { get => _owners; private set => Set(ref _owners, value); }

    public string WonTitle { get => _wonTitle; private set => Set(ref _wonTitle, value); }

    public string CurrentSeriesName => _data?.CurrentSeriesName ?? "This period";

    public string PreviousSeriesName => _data?.PreviousSeriesName ?? "Previous period";

    public IReadOnlyList<CardItem> Tasks { get => _tasks; private set => Set(ref _tasks, value); }

    public string TasksTitle { get => _tasksTitle; private set => Set(ref _tasksTitle, value); }

    public IReadOnlyList<TimelineEntry> Activity { get => _activity; private set => Set(ref _activity, value); }

    public IReadOnlyList<DashboardClosingDeal> ClosingSoon { get => _closing; private set => Set(ref _closing, value); }

    public IReadOnlyList<DashboardAccount> TopAccounts { get => _accounts; private set => Set(ref _accounts, value); }

    public string AccountsTitle { get => _accountsTitle; private set => Set(ref _accountsTitle, value); }

    /// <summary>Raised after a reload (the view fills the chart axes).</summary>
    public event EventHandler Refreshed;

    /// <summary>A KPI tile was clicked (parameter: pipeline, won, winrate, average).</summary>
    public ICommand KpiCommand { get; }

    public ICommand ViewAllTasksCommand { get; }

    public ICommand ViewAllActivityCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand OpenTaskCommand { get; }

    public ICommand OpenActivityCommand { get; }

    public ICommand OpenClosingDealCommand { get; }

    public ICommand OpenAccountCommand { get; }

    /// <summary>Deals of the current user only, for Sales.</summary>
    private static int? ScopeOwner => CurrentUser.SeesAll ? null : CurrentUser.Id;

    /// <summary>Reloads every widget for the selected period.</summary>
    public override void Refresh()
    {
        DashboardData loaded = null;
        var period = (DashboardPeriod)Math.Max(0, _periodIndex);
        if (!Notify.Try(() => loaded = DashboardService.Load(period), "Loading the dashboard"))
        {
            return;
        }

        _data = loaded;
        Greeting = CurrentUser.IsSignedIn ? Greet() + ", " + CurrentUser.Name.Split(' ')[0] : "Overview";
        PeriodText = loaded.PeriodName + (CurrentUser.SeesAll ? " · all deals" : " · my deals");

        PipelineKpi = Kpi("Open pipeline", loaded.OpenPipeline, false);
        WonKpi = Kpi("Won revenue", loaded.WonRevenue, true);
        WinRateKpi = Kpi("Win rate", loaded.WinRate, false);
        AverageKpi = Kpi("Average deal size", loaded.AverageDeal, false);

        Stages = loaded.PipelineByStage.Select(s => new ChartRow(s.Name + " (" + s.Count + ")", (double)s.Value, s)).ToList();
        WonTitle = loaded.Period == DashboardPeriod.Month ? "Won revenue per week" : "Won revenue per month";
        Revenue = loaded.WonByBucket.Select(b => new ChartRow(b.Label, (double)b.Value, (double)b.PreviousValue, b)).ToList();
        Owners = loaded.DealsByOwner.Select(o => new ChartRow(o.Name, (double)o.Value, o)).ToList();
        OnPropertyChanged(nameof(CurrentSeriesName));
        OnPropertyChanged(nameof(PreviousSeriesName));

        Tasks = loaded.MyTasks.Select(t => new CardItem(t.Id, t.Title, t.Description, t.Meta, Glyphs.Svg(t.Icon), t.IconTone.ToString(), t.Badge, t.BadgeTone.ToString())).ToList();
        TasksTitle = loaded.MyTasks.Count == 0 ? "My tasks today" : "My tasks today (" + loaded.MyTasks.Count + ")";
        Activity = loaded.RecentActivity.Select(a => TimelineEntry.Create(a.Date, a.Subject,
            a.Type + (string.IsNullOrEmpty(a.Description) ? "" : " · " + a.Description), ActivityLogService.Icon(a.Type),
            a.Type == ActivityType.Meeting ? TimelineTone.Primary : TimelineTone.Neutral, a)).ToList();
        ClosingSoon = loaded.ClosingSoon;
        AccountsTitle = "Top accounts · " + loaded.PeriodName;
        TopAccounts = loaded.TopAccounts;
        OnPropertyChanged(nameof(Data));
        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    private static KpiModel Kpi(string title, DashboardKpi kpi, bool showTrend) =>
        new(title, kpi.Value, kpi.Caption, showTrend ? kpi.Trend : null, kpi.Sparkline ?? []);

    private static string Greet()
    {
        int hour = DateTime.Now.Hour;
        return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
    }

    #region Drill-downs

    private void OpenKpi(string kpi)
    {
        if (_data is null)
        {
            return;
        }

        switch (kpi)
        {
            case "pipeline":
                Navigator.OpenDeals(new DealFilter { OpenOnly = true, OwnerId = ScopeOwner, Caption = "Open pipeline" });
                break;
            case "won":
            case "average":
                Navigator.OpenDeals(new DealFilter
                {
                    WonOnly = true,
                    OwnerId = ScopeOwner,
                    CloseFrom = _data.Start,
                    CloseTo = _data.End.AddDays(-1),
                    Caption = "Won in " + _data.PeriodName,
                });
                break;
            case "winrate":
                Navigator.OpenDeals(new DealFilter
                {
                    OwnerId = ScopeOwner,
                    CloseFrom = _data.Start,
                    CloseTo = _data.End.AddDays(-1),
                    Caption = "Deals closing in " + _data.PeriodName,
                });
                break;
        }
    }

    /// <summary>A chart point was clicked: the deals it stands for (series 1 of the revenue chart is the previous period).</summary>
    public void DrillDown(object tag, int seriesIndex)
    {
        switch (tag)
        {
            case ChartRow row:
                DrillDown(row.Tag, seriesIndex);
                break;

            case DashboardStage stage:
                Navigator.OpenDeals(new DealFilter { StageId = stage.StageId, OpenOnly = true, OwnerId = ScopeOwner, Caption = "Open deals in " + stage.Name });
                break;

            case DashboardRevenueBucket bucket:
                bool previous = seriesIndex == 1;
                DateTime from = previous ? bucket.PreviousFrom : bucket.From;
                DateTime to = previous ? bucket.PreviousTo : bucket.To;
                if (from < to)
                {
                    Navigator.OpenDeals(new DealFilter
                    {
                        WonOnly = true,
                        OwnerId = ScopeOwner,
                        CloseFrom = from,
                        CloseTo = to.AddDays(-1),
                        Caption = previous ? bucket.PreviousCaption : bucket.Caption,
                    });
                }

                break;

            case DashboardOwner owner:
                Navigator.OpenDeals(new DealFilter { OwnerId = owner.OwnerId, OpenOnly = true, Caption = "Open deals of " + owner.Name });
                break;
        }
    }

    private async Task OpenTaskAsync(CardItem task)
    {
        if (task is not null && await AppDialogs.EditTaskAsync(task.Id))
        {
            Refresh();
            Navigator.RefreshBadges();
        }
    }

    private async Task OpenActivityAsync(DashboardActivity entry)
    {
        if (entry is null)
        {
            return;
        }

        if (entry.DealId is int dealId)
        {
            if (await Navigator.OpenDealAsync(dealId))
            {
                Refresh();
            }
        }
        else if (entry.ContactId is int contactId)
        {
            Navigator.OpenContact(contactId);
        }
        else if (entry.CompanyId is int companyId)
        {
            Navigator.OpenCompany(companyId);
        }
    }

    #endregion
}
