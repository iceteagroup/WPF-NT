// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace TreeTable;

/// <summary>Tells of changes.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Changed(name);
        return true;
    }

    protected void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A project, a phase of it or a task.</summary>
public sealed class WorkItem : Observable
{
    private string _name, _owner;
    private DateTime _start;
    private decimal _cost;
    private int _progress;
    private bool _approved, _isOpen;

    public string Name { get => _name; set => Set(ref _name, value); }

    public string Owner { get => _owner; set => Set(ref _owner, value); }

    public DateTime Start { get => _start; set => Set(ref _start, value); }

    public decimal Cost { get => _cost; set => Set(ref _cost, value); }

    public int Progress { get => _progress; set => Set(ref _progress, value); }

    public bool Approved { get => _approved; set => Set(ref _approved, value); }

    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value); }

    public ObservableCollection<WorkItem> Items { get; } = [];
}

/// <summary>What the window shows.</summary>
public sealed class Plan : Observable
{
    private static readonly string[] s_places = ["Harbour office", "City library", "North school", "Airport hall", "Old mill", "River bridge"];
    private static readonly string[] s_phases = ["Planning", "Design", "Construction", "Handover"];
    private static readonly string[] s_tasks = ["Survey", "Permits", "Drawings", "Foundations", "Steel", "Roof", "Wiring", "Plumbing", "Paint", "Inspection"];
    private static readonly string[] s_people = ["Amira Haddad", "Jonas Berg", "Mei Tanaka", "Lucia Romano", "Tom Baker", "Nadia Petrova", "Samuel Osei"];

    private string _search = string.Empty;
    private WorkItem _current;
    private int _count;

    public Plan()
    {
        for (int i = 0; i < 200; i++)
        {
            WorkItem project = Item($"{s_places[i % s_places.Length]} {i / s_places.Length + 1}", i);
            foreach (string name in s_phases)
            {
                WorkItem phase = Item(name, i);
                for (int k = 0, tasks = 4 + (_count * 7 % 5); k < tasks; k++)
                {
                    phase.Items.Add(Item(s_tasks[(_count * 3 + k) % s_tasks.Length], i));
                }

                phase.Cost = phase.Items.Sum(t => t.Cost);
                project.Items.Add(phase);
            }

            project.Cost = project.Items.Sum(p => p.Cost);
            project.IsOpen = project.Items[0].IsOpen = i == 0;
            Projects.Add(project);
        }
    }

    public ObservableCollection<WorkItem> Projects { get; } = [];

    public WorkItem Current { get => _current; set => Set(ref _current, value); }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                Changed(nameof(Filter));
            }
        }
    }

    /// <summary>The items that show, with those above them; null for all.</summary>
    public Func<object, bool> Filter => _search.Length == 0 ? null
        : item => item is WorkItem work && (work.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase) || work.Owner.Contains(_search, StringComparison.CurrentCultureIgnoreCase));

    private WorkItem Item(string name, int project)
    {
        int seed = _count++;
        return new WorkItem
        {
            Name = name,
            Owner = s_people[seed % s_people.Length],
            Start = new DateTime(2027, 1, 4).AddDays(project * 3 + seed % 40),
            Cost = 800 + seed * 7919 % 9200,
            Progress = seed * 31 % 101,
            Approved = seed % 3 != 0,
        };
    }
}
