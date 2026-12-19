// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// The page of one contact (the Wisej ContactDetailView): the header with avatar, name, title at company, stage and owner,
/// the actions, and the Overview, Activity, Deals and Tasks tabs.
/// </summary>
public sealed class ContactDetailViewModel : PageViewModel
{
    private int _contactId;
    private ContactDetail _contact;
    private int _tabIndex;
    private string _name = "Name", _titleAt, _company, _stage, _owner;
    private ChipTone _stageTone;
    private IReadOnlyList<TimelineEntry> _activities = [];
    private IReadOnlyList<CardItem> _deals = [];
    private IReadOnlyList<ContactTaskItem> _tasks = [];
    private string _activityTab = "Activity", _dealsTab = "Deals", _tasksTab = "Tasks";
    private bool _found = true;

    public ContactDetailViewModel()
    {
        BackCommand = new RelayCommand(Navigator.Back);
        OpenCompanyCommand = new RelayCommand(() =>
        {
            if (_contact?.CompanyId is int id)
            {
                Navigator.OpenCompany(id);
            }
        });
        LogActivityCommand = new AsyncCommand(async () =>
        {
            if (_contact is not null && await AppDialogs.LogActivityAsync(_contactId, _contact.CompanyId))
            {
                ReloadHeader();
                LoadActivities();
                TabIndex = 1;
            }
        }, () => Found);
        EditCommand = new AsyncCommand(async () =>
        {
            if (_contact is not null && await AppDialogs.EditContactAsync(_contactId))
            {
                ReloadHeader();
            }
        }, () => Found);
        NewDealCommand = new AsyncCommand(async () =>
        {
            if (_contact is not null && await AppDialogs.EditDealAsync(null, _contact.CompanyId, _contactId))
            {
                LoadDeals();
                TabIndex = 2;
            }
        }, () => Found);
        AddTaskCommand = new AsyncCommand(async () =>
        {
            if (_contact is not null && await AppDialogs.EditTaskAsync(null, _contactId))
            {
                LoadTasks();
                Navigator.RefreshBadges();
                TabIndex = 3;
            }
        }, () => Found);
        DeleteCommand = new AsyncCommand(DeleteAsync, () => Found);
        OpenDealCommand = new AsyncCommand(async p =>
        {
            if (p is CardItem deal && await Navigator.OpenDealAsync(deal.Id))
            {
                LoadDeals();
            }
        });
        OpenTaskCommand = new AsyncCommand(async p =>
        {
            if (p is ContactTaskItem task && await AppDialogs.EditTaskAsync(task.Id))
            {
                LoadTasks();
                Navigator.RefreshBadges();
            }
        });
    }

    public override Page Page => Page.Contacts;

    public override bool IsDetail => true;

    public int ContactId => _contactId;

    /// <summary>The contact as loaded (null when not found).</summary>
    public ContactDetail Contact => _contact;

    public bool Found { get => _found; private set => Set(ref _found, value); }

    public int TabIndex { get => _tabIndex; set => Set(ref _tabIndex, value); }

    public string Name { get => _name; private set => Set(ref _name, value); }

    /// <summary>"Marketing Lead at" (before the company link).</summary>
    public string TitleAt { get => _titleAt; private set => Set(ref _titleAt, value); }

    public string CompanyName { get => _company; private set => Set(ref _company, value); }

    public string Stage { get => _stage; private set => Set(ref _stage, value); }

    public ChipTone StageTone { get => _stageTone; private set => Set(ref _stageTone, value); }

    public string Owner { get => _owner; private set => Set(ref _owner, value); }

    // The Overview tab.
    public string Email => _contact?.Email ?? "";

    public string Phone => _contact?.Phone ?? "";

    public string JobTitle => _contact?.Title ?? "";

    public string LeadSource => _contact?.LeadSource ?? "";

    public string OwnerName => _contact?.OwnerName ?? "Unassigned";

    public string LastContacted => _contact?.LastContacted is DateTime last ? Fmt.DateAndTime(last) + " (" + Fmt.Relative(last) + ")" : "Never";

    public string Created => _contact is null ? "" : Fmt.Date(_contact.CreatedAt);

    public string TagsText => Text.Tags(_contact?.Tags) is { Length: > 0 } tags ? string.Join(", ", tags) : "No tags";

    public IReadOnlyList<TimelineEntry> Activities { get => _activities; private set => Set(ref _activities, value); }

    public IReadOnlyList<CardItem> Deals { get => _deals; private set => Set(ref _deals, value); }

    public IReadOnlyList<ContactTaskItem> Tasks { get => _tasks; private set => Set(ref _tasks, value); }

    public string ActivityTab { get => _activityTab; private set => Set(ref _activityTab, value); }

    public string DealsTab { get => _dealsTab; private set => Set(ref _dealsTab, value); }

    public string TasksTab { get => _tasksTab; private set => Set(ref _tasksTab, value); }

    public ICommand BackCommand { get; }

    public ICommand OpenCompanyCommand { get; }

    public ICommand LogActivityCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand NewDealCommand { get; }

    public ICommand AddTaskCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand OpenDealCommand { get; }

    public ICommand OpenTaskCommand { get; }

    /// <summary>Loads the contact and all its tabs.</summary>
    public void Load(int contactId)
    {
        _contactId = contactId;
        ReloadHeader();
        LoadActivities();
        LoadDeals();
        LoadTasks();
    }

    public override void Refresh() => Load(_contactId);

    private void ReloadHeader()
    {
        ContactDetail detail = null;
        if (!Notify.Try(() => detail = ContactService.Detail(_contactId), "Loading the contact"))
        {
            return;
        }

        _contact = detail;
        Found = detail is not null;
        if (detail is null)
        {
            Name = "Contact not found";
            TitleAt = "";
            CompanyName = null;
            return;
        }

        string name = string.IsNullOrEmpty(detail.FullName) ? "(No name)" : detail.FullName;
        Name = name;
        bool hasTitle = !string.IsNullOrEmpty(detail.Title);
        bool hasCompany = detail.CompanyId is not null && !string.IsNullOrEmpty(detail.CompanyName);
        TitleAt = hasTitle ? (hasCompany ? detail.Title + " at" : detail.Title) : (hasCompany ? "Works at" : "No title or company");
        CompanyName = hasCompany ? detail.CompanyName : null;
        Stage = detail.Stage.ToString();
        StageTone = Tones.StageTone(detail.Stage).ToChip();
        Owner = "Owner: " + (detail.OwnerName ?? "Unassigned");
        OnAllPropertiesChanged();
    }

    private void LoadActivities()
    {
        List<ContactActivityItem> activities = null;
        if (!Notify.Try(() => activities = ContactService.Activities(_contactId), "Loading the activities"))
        {
            return;
        }

        DateTime now = DateTime.Now;
        Activities = activities.Select(a => TimelineEntry.Create(a.Date, string.IsNullOrEmpty(a.Subject) ? a.Type.ToString() : a.Subject,
            a.Type + (a.Duration > 0 ? " · " + a.Duration + " min" : "") + " · " + (a.UserName ?? "") + (string.IsNullOrEmpty(a.Body) ? "" : " · " + a.Body),
            ActivityLogService.Icon(a.Type), a.Date > now ? TimelineTone.Primary : TimelineTone.Neutral, a.Id)).ToList();
        ActivityTab = activities.Count == 0 ? "Activity" : "Activity (" + activities.Count + ")";
    }

    private void LoadDeals()
    {
        List<ContactDealItem> deals = null;
        if (!Notify.Try(() => deals = ContactService.Deals(_contactId), "Loading the deals"))
        {
            return;
        }

        Deals = deals.Select(d => new CardItem(d.Id, d.Title, d.Description, d.Meta, Glyphs.Svg(d.Icon), d.IconTone.ToString(), d.StageName, d.StageTone.ToString())).ToList();
        DealsTab = deals.Count == 0 ? "Deals" : "Deals (" + deals.Count + ")";
    }

    private void LoadTasks()
    {
        List<ContactTaskItem> tasks = null;
        if (!Notify.Try(() => tasks = ContactService.Tasks(_contactId), "Loading the tasks"))
        {
            return;
        }

        Tasks = tasks;
        int open = tasks.Count(t => t.Status != "Done");
        TasksTab = open == 0 ? "Tasks" : "Tasks (" + open + ")";
    }

    private async Task DeleteAsync()
    {
        if (_contact is null || !await AppDialogs.ConfirmAsync("Delete contact",
            "Delete " + _contact.FullName + "? Their activities, tasks and deals are kept without the contact.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => ContactService.Delete(_contactId), "Deleting the contact"))
        {
            Notify.Success(_contact.FullName + " deleted.");
            Navigator.Back();
        }
    }
}
