// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// The page of one company (the Wisej CompanyDetailView): the header with avatar, industry and place, website, owner and
/// tags, the actions, four KPI tiles, and the Overview, Contacts, Deals, Activity and Tasks tabs.
/// </summary>
public sealed class CompanyDetailViewModel : PageViewModel
{
    private int _companyId;
    private CompanyDetail _company;
    private int _tabIndex;
    private bool _found = true;
    private string _name = "Name";
    private IReadOnlyList<CompanyContactRow> _contacts = [];
    private IReadOnlyList<CompanyDealRow> _deals = [];
    private IReadOnlyList<TimelineEntry> _activities = [];
    private IReadOnlyList<CompanyTaskRow> _tasks = [];
    private string _contactsTab = "Contacts", _dealsTab = "Deals", _activityTab = "Activity", _tasksTab = "Tasks", _activityCount = "";
    private KpiModel _pipeline, _won, _people, _last;
    private KpiTone _lastTone;

    public CompanyDetailViewModel()
    {
        BackCommand = new RelayCommand(Navigator.Back);
        OpenWebsiteCommand = new RelayCommand(() =>
        {
            string url = _company?.Website;
            if (!string.IsNullOrWhiteSpace(url))
            {
                AppDialogs.Service?.OpenUrl(url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url);
            }
        }, () => !string.IsNullOrWhiteSpace(_company?.Website));
        LogActivityCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.LogActivityAsync(companyId: _companyId))
            {
                Refresh();
                TabIndex = 3;
            }
        }, () => Found);
        NewContactCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditContactAsync(null, _companyId))
            {
                Refresh();
                TabIndex = 1;
            }
        }, () => Found);
        NewDealCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditDealAsync(null, _companyId))
            {
                Refresh();
                TabIndex = 2;
            }
        }, () => Found);
        AddTaskCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditTaskAsync(null, null, _companyId))
            {
                Refresh();
                Navigator.RefreshBadges();
                TabIndex = 4;
            }
        }, () => Found);
        EditCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditCompanyAsync(_companyId))
            {
                Refresh();
            }
        }, () => Found);
        DeleteCommand = new AsyncCommand(DeleteAsync, () => Found);
        OpenContactCommand = new RelayCommand(p =>
        {
            if (p is CompanyContactRow row)
            {
                Navigator.OpenContact(row.Id);
            }
        });
        OpenDealCommand = new AsyncCommand(async p =>
        {
            if (p is CompanyDealRow row && await Navigator.OpenDealAsync(row.Id))
            {
                Refresh();
            }
        });
        OpenTaskCommand = new AsyncCommand(async p =>
        {
            if (p is CompanyTaskRow row && await AppDialogs.EditTaskAsync(row.Id))
            {
                Refresh();
                Navigator.RefreshBadges();
            }
        });
    }

    public override Page Page => Page.Companies;

    public override bool IsDetail => true;

    public int CompanyId => _companyId;

    public CompanyDetail Company => _company;

    public bool Found { get => _found; private set => Set(ref _found, value); }

    public int TabIndex { get => _tabIndex; set => Set(ref _tabIndex, value); }

    public string Name { get => _name; private set => Set(ref _name, value); }

    /// <summary>"Finance · Berlin, Germany".</summary>
    public string Subtitle
    {
        get
        {
            if (_company is null)
            {
                return "";
            }

            string place = string.Join(", ", new[] { _company.City, _company.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return string.Join(" · ", new[] { _company.Industry, place }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }
    }

    public string WebsiteText => string.IsNullOrWhiteSpace(_company?.Website) ? "No website" : DisplayUrl(_company.Website);

    public string OwnerText => "Owner: " + (string.IsNullOrEmpty(_company?.OwnerName) ? "none" : _company.OwnerName);

    public string TagsText => string.Join(", ", Text.Tags(_company?.Tags));

    public KpiModel PipelineKpi { get => _pipeline; private set => Set(ref _pipeline, value); }

    public KpiModel WonKpi { get => _won; private set => Set(ref _won, value); }

    public KpiModel ContactsKpi { get => _people; private set => Set(ref _people, value); }

    public KpiModel LastActivityKpi { get => _last; private set => Set(ref _last, value); }

    public KpiTone LastActivityTone { get => _lastTone; private set => Set(ref _lastTone, value); }

    // The Overview tab.
    public string Industry => _company?.Industry;

    public string Size => _company?.Size;

    public string Revenue => _company?.AnnualRevenue > 0 ? Fmt.Money(_company.AnnualRevenue) : "";

    public string Website => _company?.Website;

    public string Phone => _company?.Phone;

    public string OwnerName => _company?.OwnerName;

    public string Address => _company?.Address;

    public string City => _company?.City;

    public string Country => _company?.Country;

    public string Created => _company is null ? "" : Fmt.Date(_company.CreatedAt);

    public string Updated => _company is null ? "" : Fmt.Relative(_company.UpdatedAt) + " (" + Fmt.Date(_company.UpdatedAt) + ")";

    public IReadOnlyList<CompanyContactRow> Contacts { get => _contacts; private set => Set(ref _contacts, value); }

    public IReadOnlyList<CompanyDealRow> Deals { get => _deals; private set => Set(ref _deals, value); }

    public IReadOnlyList<TimelineEntry> Activities { get => _activities; private set => Set(ref _activities, value); }

    public IReadOnlyList<CompanyTaskRow> Tasks { get => _tasks; private set => Set(ref _tasks, value); }

    public string ContactsTab { get => _contactsTab; private set => Set(ref _contactsTab, value); }

    public string DealsTab { get => _dealsTab; private set => Set(ref _dealsTab, value); }

    public string ActivityTab { get => _activityTab; private set => Set(ref _activityTab, value); }

    public string TasksTab { get => _tasksTab; private set => Set(ref _tasksTab, value); }

    /// <summary>"12 activities, 2 planned".</summary>
    public string ActivityCount { get => _activityCount; private set => Set(ref _activityCount, value); }

    public ICommand BackCommand { get; }

    public ICommand OpenWebsiteCommand { get; }

    public ICommand LogActivityCommand { get; }

    public ICommand NewContactCommand { get; }

    public ICommand NewDealCommand { get; }

    public ICommand AddTaskCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand OpenContactCommand { get; }

    public ICommand OpenDealCommand { get; }

    public ICommand OpenTaskCommand { get; }

    public void Load(int companyId)
    {
        _companyId = companyId;
        List<CompanyContactRow> contacts = null;
        List<CompanyDealRow> deals = null;
        List<CompanyActivityRow> activities = null;
        List<CompanyTaskRow> tasks = null;
        bool loaded = Notify.Try(() =>
        {
            _company = CompanyService.Detail(companyId);
            if (_company is null)
            {
                return;
            }

            contacts = CompanyService.Contacts(companyId);
            deals = CompanyService.Deals(companyId);
            activities = CompanyService.Activities(companyId);
            tasks = CompanyService.Tasks(companyId);
        }, "Loading the company");
        if (!loaded)
        {
            return;
        }

        Found = _company is not null;
        if (_company is null)
        {
            Notify.Warning("The company no longer exists.");
            Name = "Company not found";
            OnAllPropertiesChanged();
            return;
        }

        CompanyDetail c = _company;
        Name = c.Name;
        PipelineKpi = new KpiModel("Open pipeline", Fmt.MoneyShort(c.OpenPipeline), c.OpenDeals == 1 ? "1 open deal" : c.OpenDeals + " open deals", null, null);
        WonKpi = new KpiModel("Won this year", Fmt.MoneyShort(c.WonThisYear),
            (c.WonThisYearCount == 1 ? "1 deal won" : c.WonThisYearCount + " deals won") + " in " + DateTime.Today.Year, null, c.WonTrend);
        ContactsKpi = new KpiModel("Contacts", c.ContactCount.ToString(Fmt.Culture), c.ContactCount == 1 ? "person at this company" : "people at this company", null, null);
        LastActivityKpi = new KpiModel("Last activity", c.LastActivity is null ? "Never" : Capitalize(Fmt.Relative(c.LastActivity)),
            c.LastActivity is DateTime last ? Fmt.DateAndTime(last) : "No activity logged", null, null);
        LastActivityTone = c.LastActivity is null || c.LastActivity < DateTime.Today.AddDays(-60) ? KpiTone.Warning : KpiTone.Neutral;

        Contacts = contacts;
        Deals = deals;
        Tasks = tasks;
        ContactsTab = "Contacts (" + contacts.Count + ")";
        DealsTab = "Deals (" + deals.Count + ")";
        ActivityTab = "Activity (" + activities.Count + ")";
        TasksTab = "Tasks (" + tasks.Count(t => t.Status != "Done") + ")";

        DateTime now = DateTime.Now;
        Activities = activities.Select(a => TimelineEntry.Create(a.Date, string.IsNullOrEmpty(a.Subject) ? a.Type.ToString() : a.Subject,
            a.Type + (string.IsNullOrEmpty(a.ContactName) ? "" : " · " + a.ContactName) + " · " + (a.UserName ?? "") + (string.IsNullOrEmpty(a.Body) ? "" : " · " + a.Body),
            ActivityLogService.Icon(a.Type), a.Date > now ? TimelineTone.Primary : TimelineTone.Neutral, a.Id)).ToList();
        int past = activities.Count(a => a.Date <= now);
        int planned = activities.Count - past;
        ActivityCount = activities.Count == 0 ? "No activities yet" : past + (past == 1 ? " activity" : " activities") + (planned > 0 ? ", " + planned + " planned" : "");
        OnAllPropertiesChanged();
    }

    public override void Refresh() => Load(_companyId);

    private static string DisplayUrl(string url)
    {
        string text = url.Trim();
        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            text = text[(scheme + 3)..];
        }

        return text.TrimEnd('/');
    }

    private static string Capitalize(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private async Task DeleteAsync()
    {
        if (_company is null || !await AppDialogs.ConfirmAsync("Delete company",
            "Delete " + _company.Name + "? Its contacts, deals, activities and tasks are kept but no longer linked to a company.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => CompanyService.Delete(_companyId), "Deleting the company"))
        {
            Notify.Success(_company.Name + " deleted.");
            Navigator.RefreshBadges();
            Navigator.Back();
        }
    }
}
