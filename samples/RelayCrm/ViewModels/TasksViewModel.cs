// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows.Data;
using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>A task of the list: the row of the service and its check box (completes or reopens it).</summary>
public sealed class TaskItem : ObservableObject
{
    private readonly TasksViewModel _owner;

    public TaskItem(TaskRow row, TasksViewModel owner)
    {
        Row = row;
        _owner = owner;
    }

    public TaskRow Row { get; }

    public string Title => Row.Title;

    public string PriorityText => Row.PriorityText;

    public string PriorityTone => Row.PriorityTone.ToString();

    public string DueText => Row.DueText;

    public string DueTone => Row.DueTone.ToString();

    public string AssigneeName => Row.AssigneeName;

    public string RelatedText => Row.RelatedText;

    /// <summary>"Overdue (3)": the group header.</summary>
    public string GroupText => Row.GroupText;

    public bool IsDone
    {
        get => Row.Done;
        set
        {
            if (value != Row.Done)
            {
                _owner.ToggleDone(this);
            }
        }
    }

    public void Changed() => OnAllPropertiesChanged();
}

/// <summary>
/// Tasks grouped by Overdue, Today, This week, Later and Done (the Wisej TasksView); "My tasks" by default. The check
/// box of a task completes or reopens it.
/// </summary>
public sealed class TasksViewModel : PageViewModel
{
    private readonly ObservableCollection<TaskItem> _items = new();
    private List<TaskRow> _rows = new();
    private bool _mineOnly = true;
    private TaskItem _selected;
    private string _countText = "0 open";

    public TasksViewModel()
    {
        Tasks = new ListCollectionView(_items);
        Tasks.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TaskItem.GroupText)));
        NewCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditTaskAsync(null))
            {
                Refresh();
            }
        });
        MineCommand = new RelayCommand(() => MineOnly = true);
        EveryoneCommand = new RelayCommand(() => MineOnly = false);
        EditCommand = new AsyncCommand(async p =>
        {
            if ((p as TaskItem ?? Selected) is { } item && await AppDialogs.EditTaskAsync(item.Row.Id))
            {
                Refresh();
            }
        }, _ => Selected is not null);
        ToggleCommand = new RelayCommand(p =>
        {
            if ((p as TaskItem ?? Selected) is { } item)
            {
                ToggleDone(item);
            }
        }, _ => Selected is not null);
        OpenRelatedCommand = new AsyncCommand(p => OpenRelatedAsync((p as TaskItem ?? Selected)?.Row), _ => !string.IsNullOrEmpty(Selected?.RelatedText));
        DeleteCommand = new AsyncCommand(p => DeleteAsync(p as TaskItem ?? Selected), _ => Selected is not null);
    }

    public override Page Page => Page.Tasks;

    /// <summary>The tasks, grouped by <see cref="TaskItem.GroupText"/> (sorted by group and due date by the service).</summary>
    public ListCollectionView Tasks { get; }

    /// <summary>Only the signed in user's tasks ("My tasks"), or everyone's.</summary>
    public bool MineOnly
    {
        get => _mineOnly;
        set
        {
            if (Set(ref _mineOnly, value))
            {
                Refresh();
            }
        }
    }

    public TaskItem Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(ToggleText));
            }
        }
    }

    /// <summary>"Mark done" or "Reopen" for the selected task.</summary>
    public string ToggleText => _selected?.IsDone == true ? "Reopen" : "Mark done";

    /// <summary>"12 open · 3 overdue".</summary>
    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    public bool IsEmpty => _items.Count == 0;

    public ICommand NewCommand { get; }

    public ICommand MineCommand { get; }

    public ICommand EveryoneCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand ToggleCommand { get; }

    public ICommand OpenRelatedCommand { get; }

    public ICommand DeleteCommand { get; }

    public override void Refresh()
    {
        List<TaskRow> loaded = null;
        if (Notify.Try(() => loaded = TaskService.List(_mineOnly), "Loading the tasks"))
        {
            _rows = loaded;
            ShowRows();
        }
    }

    private void ShowRows()
    {
        int? selectedId = _selected?.Row.Id;
        _items.Clear();
        foreach (TaskRow row in _rows)
        {
            _items.Add(new TaskItem(row, this));
        }

        Selected = selectedId is null ? null : _items.FirstOrDefault(i => i.Row.Id == selectedId);
        int open = _rows.Count(r => !r.Done);
        int overdue = _rows.Count(r => r.Group == TaskGroup.Overdue);
        CountText = open + " open" + (overdue > 0 ? " · " + overdue + " overdue" : "");
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Completes or reopens a task and moves it to its new group without reloading the list.</summary>
    public void ToggleDone(TaskItem item)
    {
        TaskRow row = item.Row;
        bool done = !row.Done;
        if (!Notify.Try(() => TaskService.SetDone(row.Id, done), done ? "Completing the task" : "Reopening the task"))
        {
            item.Changed();
            return;
        }

        row.Done = done;
        TaskService.Update(row);
        _rows.Remove(row);
        if (done)
        {
            // Done tasks: the most recently completed first, as many as the service lists.
            int firstDone = _rows.FindIndex(r => r.Group == TaskGroup.Done);
            _rows.Insert(firstDone < 0 ? _rows.Count : firstDone, row);
            foreach (TaskRow extra in _rows.Where(r => r.Group == TaskGroup.Done).Skip(TaskService.DoneLimit).ToList())
            {
                _rows.Remove(extra);
            }
        }
        else
        {
            _rows.Add(row);
            _rows = TaskService.Sort(_rows);
        }

        ShowRows();
        Navigator.RefreshBadges();
        Notify.Success(done ? "Task completed: " + row.Title : "Task reopened: " + row.Title);
    }

    private async Task OpenRelatedAsync(TaskRow row)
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
            Notify.Info("This task is not related to a record.");
        }
    }

    private async Task DeleteAsync(TaskItem item)
    {
        if (item is null || !await AppDialogs.ConfirmAsync("Delete task", "Delete \"" + item.Title + "\"? This cannot be undone.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => TaskService.Delete(item.Row.Id), "Deleting the task"))
        {
            Notify.Success("Task deleted.");
            Navigator.RefreshBadges();
            Refresh();
        }
    }
}
