// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>A step of the deal's stage path (the Wisej Stepper's steps).</summary>
public sealed record StepModel(string Text, string Description, StepState State);

/// <summary>
/// A deal (the Wisej DealDetailDialog): header, stage path, details, related contacts, activities and tasks, and its
/// actions. The company and contact links close the dialog and open that page.
/// </summary>
public sealed class DealDetailViewModel : DialogViewModel
{
    private int _dealId;
    private DealDetail _detail;
    private int _tabIndex;
    private IReadOnlyList<StepModel> _steps = [];
    private int _activeStep;

    public DealDetailViewModel()
    {
        Title = "Deal";
        EditCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditDealAsync(_dealId))
            {
                MarkChanged();
            }
        }, () => Found);
        DeleteCommand = new AsyncCommand(DeleteAsync, () => Found);
        LogActivityCommand = new AsyncCommand(async () =>
        {
            if (_detail is not null && await AppDialogs.LogActivityAsync(_detail.Deal.ContactId, _detail.Deal.CompanyId, _dealId))
            {
                MarkChanged();
                TabIndex = 0;
            }
        }, () => Found);
        AddTaskCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditTaskAsync(null, null, null, _dealId))
            {
                Navigator.RefreshBadges();
                MarkChanged();
                TabIndex = 1;
            }
        }, () => Found);
        OpenTaskCommand = new AsyncCommand(async p =>
        {
            if (p is DealTaskItem task && await AppDialogs.EditTaskAsync(task.Id))
            {
                Navigator.RefreshBadges();
                MarkChanged();
            }
        });
        OpenCompanyCommand = new RelayCommand(() =>
        {
            if (_detail?.Deal.CompanyId is int id)
            {
                AfterClose = () => Navigator.OpenCompany(id);
                Close(false);
            }
        }, () => _detail?.Deal.CompanyId is not null);
        OpenContactCommand = new RelayCommand(p =>
        {
            int? id = p is DealContactItem contact ? contact.Id : _detail?.Deal.ContactId;
            if (id is int contactId)
            {
                AfterClose = () => Navigator.OpenContact(contactId);
                Close(false);
            }
        }, p => p is DealContactItem || _detail?.Deal.ContactId is not null);
        CloseCommand = new RelayCommand(() => Close(Changed));
    }

    /// <summary>True when anything was changed while the dialog was open.</summary>
    public bool Changed { get; private set; }

    /// <summary>The navigation to run once the dialog is closed (a company or contact page).</summary>
    public Action AfterClose { get; private set; }

    public bool Found => _detail is not null;

    public DealRow Deal => _detail?.Deal;

    public int TabIndex { get => _tabIndex; set => Set(ref _tabIndex, value); }

    public string DealTitle => _detail?.Deal.Title ?? "This deal no longer exists.";

    public string CompanyText => string.IsNullOrEmpty(Deal?.CompanyName) ? "No company" : Deal.CompanyName;

    public string StageName => Deal?.StageName;

    public ChipTone StageTone => Deal is null ? ChipTone.Neutral : Tones.DealStageTone(Deal.IsWon, Deal.IsLost).ToChip();

    public string OwnerText => "Owner: " + Deal?.OwnerName;

    public string AmountText => Deal?.AmountText ?? "";

    /// <summary>"Oct 15, 2026  (Overdue)" while open; the tone colors it.</summary>
    public string CloseText
    {
        get
        {
            DealRow deal = Deal;
            if (deal is null)
            {
                return "-";
            }

            return deal.IsOpen && deal.CloseTone != "Neutral" && deal.CloseTag?.Contains('·') == true
                ? deal.CloseText + "  (" + deal.CloseTag[(deal.CloseTag.IndexOf('·') + 1)..].Trim() + ")"
                : deal.CloseText;
        }
    }

    public string CloseTone => Deal?.IsOpen == true ? Deal.CloseTone : "Neutral";

    public string ProbabilityText => Deal is null ? "" : Deal.Probability + "%";

    public string ContactText => string.IsNullOrEmpty(Deal?.ContactName) ? "None" : Deal.ContactName;

    public string CreatedText => _detail is null ? "-" : Fmt.Date(_detail.CreatedAt);

    public bool IsClosed => Deal is { IsOpen: false } && _detail.ClosedDate is not null;

    public string ClosedText => IsClosed ? Fmt.Date(_detail.ClosedDate.Value) : "";

    public bool IsLost => Deal?.IsLost == true;

    public string LostReason => string.IsNullOrEmpty(_detail?.LostReason) ? "Not given" : _detail.LostReason;

    /// <summary>The open stages in order and the closing step (won or lost).</summary>
    public IReadOnlyList<StepModel> Steps { get => _steps; private set => Set(ref _steps, value); }

    public int ActiveStep { get => _activeStep; private set => Set(ref _activeStep, value); }

    public IReadOnlyList<DealContactItem> Contacts => _detail?.Contacts ?? [];

    public int PrimaryContactId => Deal?.ContactId ?? 0;

    public IReadOnlyList<TimelineEntry> Activities { get; private set; } = [];

    public IReadOnlyList<DealTaskItem> Tasks => _detail?.Tasks ?? [];

    public string ActivityTab => _detail is null || _detail.Activities.Count == 0 ? "Activity" : "Activity (" + _detail.Activities.Count + ")";

    public string TasksTab => _detail?.Tasks.Count(t => !t.Done) is int open && open > 0 ? "Tasks (" + open + ")" : "Tasks";

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand LogActivityCommand { get; }

    public ICommand AddTaskCommand { get; }

    public ICommand OpenTaskCommand { get; }

    public ICommand OpenCompanyCommand { get; }

    public ICommand OpenContactCommand { get; }

    public ICommand CloseCommand { get; }

    public void Load(int dealId)
    {
        _dealId = dealId;
        Reload();
    }

    private void Reload()
    {
        DealDetail loaded = null;
        if (!Notify.Try(() => loaded = DealService.Detail(_dealId), "Loading the deal"))
        {
            return;
        }

        _detail = loaded;
        Title = loaded is null ? "Deal not found" : "Deal - " + loaded.Deal.Title;
        if (loaded is not null)
        {
            ShowStages(loaded);
            DateTime now = DateTime.Now;
            Activities = loaded.Activities.Select(a => TimelineEntry.Create(a.Date, string.IsNullOrEmpty(a.Subject) ? a.Type.ToString() : a.Subject,
                a.Type + " · " + (a.UserName ?? "") + (string.IsNullOrEmpty(a.Body) ? "" : " · " + a.Body),
                ActivityLogService.Icon(a.Type), a.Date > now ? TimelineTone.Primary : TimelineTone.Neutral, a.Id)).ToList();
        }

        OnAllPropertiesChanged();
    }

    private void ShowStages(DealDetail detail)
    {
        DealRow deal = detail.Deal;
        List<StageItem> open = detail.Stages.Where(s => !s.IsWon && !s.IsLost).OrderBy(s => s.Order).ToList();
        StageItem won = detail.Stages.FirstOrDefault(s => s.IsWon), lost = detail.Stages.FirstOrDefault(s => s.IsLost);
        int current = open.FindIndex(s => s.Id == deal.StageId);
        var steps = new List<StepModel>();
        for (int i = 0; i < open.Count; i++)
        {
            StepState state = deal.IsWon || (!deal.IsLost && i < current) ? StepState.Completed : !deal.IsLost && i == current ? StepState.Active : StepState.Pending;
            steps.Add(new StepModel(open[i].Name, open[i].Probability + "%", state));
        }

        if (deal.IsLost)
        {
            steps.Add(new StepModel(lost?.Name ?? "Lost", detail.ClosedDate is null ? "" : Fmt.Date(detail.ClosedDate.Value), StepState.Error));
        }
        else
        {
            steps.Add(new StepModel(won?.Name ?? "Won", deal.IsWon && detail.ClosedDate is not null ? Fmt.Date(detail.ClosedDate.Value) : "",
                deal.IsWon ? StepState.Completed : StepState.Pending));
        }

        Steps = steps;
        ActiveStep = deal.IsLost || deal.IsWon ? open.Count : Math.Max(0, current);
    }

    private void MarkChanged()
    {
        Changed = true;
        Reload();
    }

    private async Task DeleteAsync()
    {
        if (_detail is null || !await AppDialogs.ConfirmAsync("Delete deal", "Delete \"" + _detail.Deal.Title + "\"? Its activities and tasks are kept.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => DealService.Delete(_dealId), "Deleting the deal"))
        {
            Notify.Success("Deal deleted.");
            Changed = true;
            Close(true);
        }
    }
}
