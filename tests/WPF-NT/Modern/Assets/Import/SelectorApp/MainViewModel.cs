// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace SelectorApp;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private string _name = "Ada";

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<string> Contacts { get; } = new() { "Ada", "Grace", "Alan" };

    public string? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    public string Name
    {
        get => _name;
        set { _name = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name))); }
    }

    public double Volume { get; set; } = 60;

    public bool Active { get; set; } = true;

    public double Quantity { get; set; } = 3;

    public int Count { get; set; } = 2;

    public string Status { get; set; } = "Ready";
}
