// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;

namespace WpfNt.Apps.MvvmDemo;

/// <summary>Base of the view models: property change notification.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>An <see cref="ICommand"/> over delegates.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _execute(parameter);
}

public enum Priority
{
    Low,
    Normal,
    High,
}

/// <summary>A task, with validation (IDataErrorInfo).</summary>
public sealed class TaskItem : ObservableObject, IDataErrorInfo
{
    private string _title;
    private bool _isDone;
    private Priority _priority;
    private int _estimate;

    public TaskItem(string title, Priority priority, int estimate, bool isDone = false)
    {
        _title = title;
        _priority = priority;
        _estimate = estimate;
        _isDone = isDone;
    }

    public string Title { get => _title; set => Set(ref _title, value); }

    public bool IsDone { get => _isDone; set => Set(ref _isDone, value); }

    public Priority Priority { get => _priority; set => Set(ref _priority, value); }

    /// <summary>Estimate in hours.</summary>
    public int Estimate { get => _estimate; set => Set(ref _estimate, value); }

    public string Error => string.Empty;

    public string this[string columnName] => columnName switch
    {
        nameof(Title) when string.IsNullOrWhiteSpace(Title) => "A task needs a title.",
        nameof(Estimate) when Estimate is < 0 or > 40 => "Estimates are between 0 and 40 hours.",
        _ => string.Empty,
    };
}

/// <summary>The window's view model: a task list with filtering, commands and summaries.</summary>
public sealed class MainViewModel : ObservableObject
{
    private string _newTitle = string.Empty;
    private string _filter = string.Empty;
    private bool _hideDone;
    private TaskItem? _selected;

    public MainViewModel()
    {
        Tasks = new ObservableCollection<TaskItem>
        {
            new("Port the composition engine", Priority.High, 40, isDone: true),
            new("Render text with SDM", Priority.High, 24, isDone: true),
            new("SDL3 windows and input", Priority.Normal, 16, isDone: true),
            new("Managed LineServices", Priority.High, 40),
            new("IME and clipboard", Priority.Normal, 12),
            new("macOS backend", Priority.Normal, 30),
            new("Write the docs", Priority.Low, 8),
        };
        Tasks.CollectionChanged += OnTasksChanged;
        foreach (TaskItem task in Tasks)
        {
            task.PropertyChanged += OnTaskChanged;
        }

        View = CollectionViewSource.GetDefaultView(Tasks);
        View.Filter = item => item is TaskItem t
            && (!HideDone || !t.IsDone)
            && (Filter.Length == 0 || t.Title.Contains(Filter, StringComparison.OrdinalIgnoreCase));
        View.SortDescriptions.Add(new SortDescription(nameof(TaskItem.Priority), ListSortDirection.Descending));

        AddCommand = new RelayCommand(_ => Add(), _ => !string.IsNullOrWhiteSpace(NewTitle));
        RemoveCommand = new RelayCommand(p => Tasks.Remove((TaskItem)p!), p => p is TaskItem);
        CompleteAllCommand = new RelayCommand(_ =>
        {
            foreach (TaskItem t in Tasks)
            {
                t.IsDone = true;
            }
        }, _ => Remaining > 0);
        Selected = Tasks[3];
    }

    public ObservableCollection<TaskItem> Tasks { get; }

    /// <summary>The filtered, sorted view the list binds to.</summary>
    public ICollectionView View { get; }

    public Array Priorities { get; } = Enum.GetValues(typeof(Priority));

    public ICommand AddCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand CompleteAllCommand { get; }

    public string NewTitle { get => _newTitle; set => Set(ref _newTitle, value); }

    public string Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value ?? string.Empty))
            {
                View.Refresh();
            }
        }
    }

    public bool HideDone
    {
        get => _hideDone;
        set
        {
            if (Set(ref _hideDone, value))
            {
                View.Refresh();
            }
        }
    }

    public TaskItem? Selected { get => _selected; set => Set(ref _selected, value); }

    public int Done => Tasks.Count(t => t.IsDone);

    public int Remaining => Tasks.Count - Done;

    public int RemainingHours => Tasks.Where(t => !t.IsDone).Sum(t => t.Estimate);

    public double Progress => Tasks.Count == 0 ? 0 : 100.0 * Done / Tasks.Count;

    private void Add()
    {
        var task = new TaskItem(NewTitle.Trim(), Priority.Normal, 4);
        Tasks.Add(task);
        Selected = task;
        NewTitle = string.Empty;
    }

    private void OnTasksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (TaskItem t in e.NewItems?.OfType<TaskItem>() ?? [])
        {
            t.PropertyChanged += OnTaskChanged;
        }

        foreach (TaskItem t in e.OldItems?.OfType<TaskItem>() ?? [])
        {
            t.PropertyChanged -= OnTaskChanged;
        }

        RaiseSummaries();
    }

    private void OnTaskChanged(object? sender, PropertyChangedEventArgs e)
    {
        RaiseSummaries();
        if (e.PropertyName is nameof(TaskItem.IsDone) or nameof(TaskItem.Priority))
        {
            View.Refresh();
        }
    }

    private void RaiseSummaries()
    {
        OnPropertyChanged(nameof(Done));
        OnPropertyChanged(nameof(Remaining));
        OnPropertyChanged(nameof(RemainingHours));
        OnPropertyChanged(nameof(Progress));
    }
}
