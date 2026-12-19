// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A node of the organization chart (OrgNode: Id, ParentId, Text, SubText, Tone, Tag).</summary>
public sealed record OrgNodeModel(string Id, string ParentId, string Text, string SubText, MeterTone Tone, Employee Employee);

/// <summary>An axis of the radar chart: the person and the team average, scaled to the team's best (= 100).</summary>
public sealed record RadarAxis(string Axis, double Person, double Team);

/// <summary>The organization chart, a profile with a radar against the team average, top customers and the leaderboard.</summary>
public sealed class TeamViewModel : DashboardViewModel
{
    private Dictionary<Employee, EmployeeSales> _performance = new();
    private Employee _selected;
    private List<EmployeeRow> _rows = new();
    private string _profileTitle = "Profile", _leaderboardTitle = "Leaderboard", _name, _subLabel, _revenue, _orders, _average, _onTime, _territories, _customersLabel, _orgSummary, _radarSummary, _customersSummary;
    private bool _showChange = true;

    public TeamViewModel()
    {
        SelectCommand = new RelayCommand(p =>
        {
            Employee employee = p switch { EmployeeRow r => r.Employee, Employee e => e, _ => null };
            if (employee is not null)
            {
                Select(employee);
            }
        });
        ShowOrdersCommand = new RelayCommand(() =>
        {
            if (_selected is not null)
            {
                Dashboard.Navigate(DashboardArea.Orders, _selected);
            }
        });
    }

    public override string Title => "Team";

    public List<OrgNodeModel> Nodes { get; } = new();
    public IReadOnlyList<RadarAxis> Radar { get; private set; }
    public List<EmployeeRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public Employee Selected { get => _selected; private set => Set(ref _selected, value); }
    public bool ShowChange { get => _showChange; private set => Set(ref _showChange, value); }
    public string ProfileTitle { get => _profileTitle; private set => Set(ref _profileTitle, value); }
    public string LeaderboardTitle { get => _leaderboardTitle; private set => Set(ref _leaderboardTitle, value); }
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string NameLabel => _selected is null ? null : _selected.TitleOfCourtesy + " " + _selected.FullName;
    public string SubLabel { get => _subLabel; private set => Set(ref _subLabel, value); }
    public string RevenueValue { get => _revenue; private set => Set(ref _revenue, value); }
    public string OrdersValue { get => _orders; private set => Set(ref _orders, value); }
    public string AverageValue { get => _average; private set => Set(ref _average, value); }
    public string OnTimeValue { get => _onTime; private set => Set(ref _onTime, value); }
    public string Territories { get => _territories; private set => Set(ref _territories, value); }
    public string CustomersLabel { get => _customersLabel; private set => Set(ref _customersLabel, value); }
    public string OrgSummary { get => _orgSummary; private set => Set(ref _orgSummary, value); }
    public string RadarSummary { get => _radarSummary; private set => Set(ref _radarSummary, value); }
    public string CustomersSummary { get => _customersSummary; private set => Set(ref _customersSummary, value); }

    /// <summary>The selected person's top customers in the period (the AvatarGroup items).</summary>
    public IReadOnlyList<AvatarItem> TopCustomers { get; private set; } = Array.Empty<AvatarItem>();

    /// <summary>The selected person's first name (the radar's series name).</summary>
    public string FirstName => _selected?.FirstName;

    public ICommand SelectCommand { get; }
    public ICommand ShowOrdersCommand { get; }

    public override void ShowTarget(object target)
    {
        if (target is Employee employee && _performance.ContainsKey(employee))
        {
            Select(employee);
        }
    }

    public override void Refresh()
    {
        var period = Dashboard.Period;
        _performance = SalesAnalytics.EmployeeSales(Dashboard).ToDictionary(p => p.Employee);
        UpdateOrganization();
        Rows = _performance.Values.OrderByDescending(p => p.Revenue).Select(p => new EmployeeRow(p)).ToList();
        ShowChange = period.HasComparison;
        LeaderboardTitle = "Leaderboard · " + period.Name.ToLowerInvariant();
        Select(_selected ?? Rows[0].Employee);
    }

    private void UpdateOrganization()
    {
        double average = _performance.Values.Average(p => (double)p.Revenue);
        Nodes.Clear();
        foreach (var employee in Dashboard.Database.Employees)
        {
            Nodes.Add(new OrgNodeModel(employee.Id.ToString(CultureInfo.InvariantCulture), employee.ReportsTo?.ToString(CultureInfo.InvariantCulture) ?? "",
                employee.FullName, employee.Title, (double)_performance[employee].Revenue >= average ? MeterTone.Success : MeterTone.Warning, employee));
        }

        var root = Nodes.First(n => n.ParentId.Length == 0);
        OrgSummary = Nodes.Count + " nodes · root " + root.Text + " (" + Nodes.Count(n => n.ParentId == root.Id) + " reports) · avatars green above the team average, amber below · " +
            Nodes.Count(n => n.Tone == MeterTone.Success) + " above";
    }

    private void Select(Employee employee)
    {
        Selected = employee;
        var period = Dashboard.Period;
        var person = _performance[employee];
        ProfileTitle = employee.FullName;
        Name = employee.FullName;
        OnPropertyChanged(nameof(NameLabel));
        SubLabel = employee.Title + " · " + employee.City + ", " + employee.Country;
        RevenueValue = DashboardStyle.CompactMoney(person.Revenue);
        OrdersValue = DashboardStyle.Count(person.Orders);
        AverageValue = DashboardStyle.Money(person.AverageOrder);
        OnTimeValue = person.Orders == 0 ? "—" : DashboardStyle.Percent(person.OnTimeRate);
        Territories = "Territories: " + string.Join(", ", employee.Territories.Select(t => t.Name)) + " · " +
            string.Join(", ", employee.Territories.Select(t => t.Region.Name).Distinct()) + " region";
        UpdateRadar(employee);
        OnPropertyChanged(nameof(FirstName));
        OnPropertyChanged(nameof(Radar));

        var top = employee.Orders
            .Where(o => period.Contains(o.OrderDate))
            .GroupBy(o => o.Customer)
            .Select(g => (Customer: g.Key, Revenue: g.Sum(o => o.Subtotal)))
            .OrderByDescending(x => x.Revenue)
            .ToArray();
        TopCustomers = top.Take(12).Select(t => new AvatarItem { Text = t.Customer.Company, Label = t.Customer.Company + " · " + DashboardStyle.Money(t.Revenue), Tag = t.Customer }).ToArray();
        OnPropertyChanged(nameof(TopCustomers));
        CustomersLabel = top.Length == 0 ? "NO CUSTOMERS IN THIS PERIOD" : "TOP CUSTOMERS · " + top.Length + " IN THIS PERIOD";
        CustomersSummary = "MaxVisible 6 of " + Math.Min(12, top.Length) + " · " + string.Join(", ", top.Take(3).Select(t => t.Customer.Company));
    }

    // Scales every measure to the team's best value (= 100) so the radar axes are comparable.
    private void UpdateRadar(Employee employee)
    {
        var team = _performance.Values.ToArray();
        var measures = new (string Axis, Func<EmployeeSales, double> Value)[]
        {
            ("Revenue", p => (double)p.Revenue),
            ("Orders", p => p.Orders),
            ("Avg. order", p => (double)p.AverageOrder),
            ("Customers", p => p.Customers),
            ("On time", p => p.OnTimeRate)
        };
        Radar = measures.Select(m =>
        {
            double best = team.Max(m.Value);
            double Scale(double value) => best <= 0 ? 0 : Math.Round(value / best * 100, 1);
            return new RadarAxis(m.Axis, Scale(m.Value(_performance[employee])), Scale(team.Average(m.Value)));
        }).ToArray();
        RadarSummary = "Radar \"" + employee.FirstName + "\" vs dashed \"Team average\" · " + string.Join(", ", Radar.Select(r => r.Axis + " " + r.Person.ToString("0", CultureInfo.CurrentCulture)));
    }
}
