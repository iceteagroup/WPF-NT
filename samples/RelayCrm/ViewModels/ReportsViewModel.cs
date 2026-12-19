// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// Reports (the Wisej ReportsView): sales forecast, win/loss analysis, activity per user and lead source conversion.
/// Each report shows a chart and a table with the same numbers, loads when it is first selected, and exports its table.
/// </summary>
public sealed class ReportsViewModel : PageViewModel
{
    private static readonly string[] s_names = ["Sales forecast", "Win/loss analysis", "Activity per user", "Lead source conversion"];
    private readonly bool[] _loaded = new bool[4];
    private readonly string[] _summaries = new string[4];
    private int _tabIndex;
    private string _summary = "Reports";
    private IReadOnlyList<ForecastRow> _forecast = [];
    private IReadOnlyList<WinLossRow> _winLoss = [];
    private IReadOnlyList<LostReasonRow> _reasons = [];
    private IReadOnlyList<UserActivityRow> _activity = [];
    private IReadOnlyList<LeadSourceRow> _sources = [];
    private IReadOnlyList<ChartRow> _forecastChart = [], _winLossChart = [], _reasonsChart = [], _sourcesChart = [];
    private string _forecastText, _winLossText, _activityText, _sourcesText;

    public ReportsViewModel()
    {
        RefreshCommand = new RelayCommand(Refresh);
        ExportCommand = new AsyncCommand(ExportAsync);
    }

    public override Page Page => Page.Reports;

    /// <summary>The report shown (its tab).</summary>
    public int TabIndex
    {
        get => _tabIndex;
        set
        {
            if (Set(ref _tabIndex, value))
            {
                ShowReport(value);
            }
        }
    }

    /// <summary>"Sales forecast:  36 open deals · $2.3M".</summary>
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public IReadOnlyList<ForecastRow> Forecast { get => _forecast; private set => Set(ref _forecast, value); }

    /// <summary>Pipeline (Value) and weighted pipeline (Previous) per month.</summary>
    public IReadOnlyList<ChartRow> ForecastChart { get => _forecastChart; private set => Set(ref _forecastChart, value); }

    public string ForecastText { get => _forecastText; private set => Set(ref _forecastText, value); }

    public IReadOnlyList<WinLossRow> WinLoss { get => _winLoss; private set => Set(ref _winLoss, value); }

    /// <summary>Won (Value) and lost (Previous) deals per month.</summary>
    public IReadOnlyList<ChartRow> WinLossChart { get => _winLossChart; private set => Set(ref _winLossChart, value); }

    public IReadOnlyList<LostReasonRow> Reasons { get => _reasons; private set => Set(ref _reasons, value); }

    public IReadOnlyList<ChartRow> ReasonsChart { get => _reasonsChart; private set => Set(ref _reasonsChart, value); }

    public string WinLossText { get => _winLossText; private set => Set(ref _winLossText, value); }

    public IReadOnlyList<UserActivityRow> Activity { get => _activity; private set => Set(ref _activity, value); }

    public string ActivityText { get => _activityText; private set => Set(ref _activityText, value); }

    public IReadOnlyList<LeadSourceRow> Sources { get => _sources; private set => Set(ref _sources, value); }

    /// <summary>Contacts (Value) and customers (Previous) per lead source.</summary>
    public IReadOnlyList<ChartRow> SourcesChart { get => _sourcesChart; private set => Set(ref _sourcesChart, value); }

    public string SourcesText { get => _sourcesText; private set => Set(ref _sourcesText, value); }

    public ICommand RefreshCommand { get; }

    public ICommand ExportCommand { get; }

    /// <summary>Reloads the report shown; the others reload when they are selected.</summary>
    public override void Refresh()
    {
        Array.Clear(_loaded);
        ShowReport(_tabIndex);
    }

    private string ScopeText => CurrentUser.SeesAll ? "" : " Showing your records.";

    private static string Plural(int count, string noun, string plural = null) => count.ToString("N0", Fmt.Culture) + " " + (count == 1 ? noun : plural ?? noun + "s");

    private void ShowReport(int index)
    {
        index = Math.Clamp(index, 0, 3);
        if (!_loaded[index])
        {
            _loaded[index] = index switch
            {
                0 => Notify.Try(LoadForecast, "Loading the sales forecast"),
                1 => Notify.Try(LoadWinLoss, "Loading the win/loss analysis"),
                2 => Notify.Try(LoadActivity, "Loading the activity report"),
                _ => Notify.Try(LoadLeadSources, "Loading the lead source report"),
            };
        }

        Summary = s_names[index] + (_summaries[index] is null ? "" : ":  " + _summaries[index]);
    }

    private void LoadForecast()
    {
        List<ForecastRow> rows = ReportService.SalesForecast();
        Forecast = rows;
        ForecastChart = rows.Select(r => new ChartRow(r.MonthStart.ToString("MMM", Fmt.Culture), (double)r.Pipeline, (double)r.Weighted, r)).ToList();
        _summaries[0] = Plural(rows.Sum(r => r.Deals), "open deal") + " · " + Fmt.MoneyShort(rows.Sum(r => r.Pipeline));
        ForecastText = "Open deals by expected close month for the next " + ReportService.ForecastMonths + " months; weighted = amount × probability. "
            + "Weighted total " + Fmt.Money(rows.Sum(r => r.Weighted)) + " of " + Fmt.Money(rows.Sum(r => r.Pipeline)) + "." + ScopeText
            + " Click a column to see its deals.";
    }

    private void LoadWinLoss()
    {
        List<WinLossRow> rows = ReportService.WinLoss(out List<LostReasonRow> reasons);
        WinLoss = rows;
        Reasons = reasons;
        WinLossChart = rows.Select(r => new ChartRow(r.MonthStart.ToString("MMM yy", Fmt.Culture), r.Won, r.Lost, r)).ToList();
        ReasonsChart = reasons.Select(r => new ChartRow(r.Reason, r.Deals, r)).ToList();
        int won = rows.Sum(r => r.Won), lost = rows.Sum(r => r.Lost);
        _summaries[1] = Plural(won + lost, "closed deal") + " · " + ReportService.WinLossMonths + " months";
        WinLossText = "Deals won and lost per month over the last " + ReportService.WinLossMonths + " months: " + won + " won, " + lost + " lost"
            + (won + lost > 0 ? " (win rate " + Fmt.Percent(won * 100d / (won + lost)) + ")." : ".") + ScopeText + " Click a column to see its deals.";
    }

    private void LoadActivity()
    {
        List<UserActivityRow> rows = ReportService.ActivityPerUser();
        Activity = rows;
        _summaries[2] = Plural(rows.Sum(r => r.Total), "activity", "activities") + " · " + Plural(rows.Count, "user");
        ActivityText = "Calls, emails, meetings and notes logged by each user in the last " + ReportService.ActivityDays + " days: "
            + rows.Sum(r => r.Total) + " activities." + ScopeText;
    }

    private void LoadLeadSources()
    {
        List<LeadSourceRow> rows = ReportService.LeadSourceConversion();
        Sources = rows;
        SourcesChart = rows.Select(r => new ChartRow(r.Source, r.Contacts, r.Customers, r)).ToList();
        int total = rows.Sum(r => r.Contacts), converted = rows.Sum(r => r.Customers);
        _summaries[3] = Plural(total, "contact") + " · " + Plural(rows.Count, "source");
        SourcesText = "Contacts per lead source and how many became customers: " + converted + " of " + total
            + (total > 0 ? " (" + Fmt.Percent(converted * 100d / total) + ")." : ".") + ScopeText;
    }

    /// <summary>A column of the forecast or the win/loss chart was clicked: its deals (series 0 of win/loss: won).</summary>
    public void DrillDown(object tag, int seriesIndex)
    {
        if (tag is ChartRow row)
        {
            tag = row.Tag;
        }

        int? scope = CurrentUser.SeesAll ? null : CurrentUser.Id;
        if (tag is ForecastRow forecast)
        {
            // The current month also holds the overdue deals: the list from the past.
            bool first = forecast.MonthStart == new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            Navigator.OpenDeals(new DealFilter
            {
                OpenOnly = true,
                OwnerId = scope,
                CloseFrom = first ? null : forecast.MonthStart,
                CloseTo = forecast.MonthStart.AddMonths(1).AddDays(-1),
                Caption = "Open deals closing " + (first ? "by the end of " : "in ") + forecast.MonthStart.ToString("MMMM yyyy", Fmt.Culture),
            });
        }
        else if (tag is WinLossRow winLoss)
        {
            bool won = seriesIndex == 0;
            Navigator.OpenDeals(new DealFilter
            {
                WonOnly = won,
                OwnerId = scope,
                CloseFrom = winLoss.MonthStart,
                CloseTo = winLoss.MonthStart.AddMonths(1).AddDays(-1),
                Caption = (won ? "Won in " : "Deals closing in ") + winLoss.MonthStart.ToString("MMMM yyyy", Fmt.Culture),
            });
        }
    }

    private Task ExportAsync() => _tabIndex switch
    {
        1 => CsvExport.SaveAsync(_winLoss.ToList(), "win-loss-analysis.csv",
            new CsvColumn<WinLossRow>("Month", r => r.Month), new CsvColumn<WinLossRow>("Won", r => r.Won), new CsvColumn<WinLossRow>("Lost", r => r.Lost),
            new CsvColumn<WinLossRow>("Won value", r => r.WonValue), new CsvColumn<WinLossRow>("Lost value", r => r.LostValue),
            new CsvColumn<WinLossRow>("Win rate", r => r.WinRate)),
        2 => CsvExport.SaveAsync(_activity.ToList(), "activity-per-user.csv",
            new CsvColumn<UserActivityRow>("User", r => r.User), new CsvColumn<UserActivityRow>("Calls", r => r.Calls), new CsvColumn<UserActivityRow>("Emails", r => r.Emails),
            new CsvColumn<UserActivityRow>("Meetings", r => r.Meetings), new CsvColumn<UserActivityRow>("Notes", r => r.Notes), new CsvColumn<UserActivityRow>("Total", r => r.Total)),
        3 => CsvExport.SaveAsync(_sources.ToList(), "lead-source-conversion.csv",
            new CsvColumn<LeadSourceRow>("Lead source", r => r.Source), new CsvColumn<LeadSourceRow>("Contacts", r => r.Contacts),
            new CsvColumn<LeadSourceRow>("Customers", r => r.Customers), new CsvColumn<LeadSourceRow>("Conversion", r => r.Conversion)),
        _ => CsvExport.SaveAsync(_forecast.ToList(), "sales-forecast.csv",
            new CsvColumn<ForecastRow>("Month", r => r.Month), new CsvColumn<ForecastRow>("Open deals", r => r.Deals),
            new CsvColumn<ForecastRow>("Total pipeline", r => r.Pipeline), new CsvColumn<ForecastRow>("Weighted pipeline", r => r.Weighted)),
    };
}
