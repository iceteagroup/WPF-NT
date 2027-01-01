// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Lookups;

public sealed record Person(int Id, string Name, string City, string Phone);

public sealed record Department(string Name, params Department[] Parts);

/// <summary>What the form is about.</summary>
public sealed class Project : INotifyPropertyChanged
{
    private static readonly string[] s_first = ["Amira", "Jonas", "Mei", "Lucia", "Tom", "Nadia", "Samuel", "Chloé", "Ravi", "Ingrid"];
    private static readonly string[] s_last = ["Haddad", "Berg", "Tanaka", "Romano", "Baker", "Petrova", "Osei", "Martin", "Kapoor", "Dahl", "Silva"];
    private static readonly string[] s_cities = ["Berlin", "Lyon", "Osaka", "Rome", "Oslo", "Accra", "Pune"];

    private object _managerId = 7;
    private Department _department;

    public Project()
    {
        // As many as in a large company: the list stays fast.
        for (int i = 0; i < 20_000; i++)
        {
            People.Add(new Person(i + 1, $"{s_first[i % s_first.Length]} {s_last[i % s_last.Length]}{(i < 110 ? "" : " " + (i / 110 + 1))}", s_cities[i % s_cities.Length], (4000 + i).ToString()));
        }

        Team.Add(People[2]);
        Team.Add(People[7]);
        Team.Add(People[12]);
        _department = Departments[0].Parts[1];
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public List<Person> People { get; } = [];

    public ObservableCollection<Person> Team { get; } = [];

    public Department[] Departments { get; } =
    [
        new("Construction", new Department("Bridges"), new Department("Buildings", new Department("Schools"), new Department("Offices"))),
        new("Administration", new Department("Accounting"), new Department("People")),
    ];

    public ObservableCollection<string> Labels { get; } = ["urgent", "public", "renovation"];

    public object ManagerId { get => _managerId; set => Set(ref _managerId, value); }

    public Department Department { get => _department; set => Set(ref _department, value); }

    /// <summary>A server that needs a moment. A search that is no longer wanted is cancelled.</summary>
    public Func<string, CancellationToken, Task<IEnumerable>> FindCustomers { get; } = async (text, cancel) =>
    {
        if (text.Length < 2)
        {
            return Array.Empty<string>();
        }

        await Task.Delay(400, cancel);
        return Enumerable.Range(1, 5000).Select(i => $"{s_cities[i % s_cities.Length]} {s_last[i % s_last.Length]} Ltd. {i}").Where(c => c.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(100).ToList();
    };

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
