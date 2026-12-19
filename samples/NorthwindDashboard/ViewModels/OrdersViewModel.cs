// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A filter chip with a count (a ChipGroup Segment: Text, Value, Count).</summary>
public sealed class FilterChip : ObservableObject
{
    private int _count;
    private bool _isSelected;
    private string _label;

    /// <summary>Raised when <see cref="IsSelected"/> changes.</summary>
    public event EventHandler SelectedChanged;

    /// <summary>Whether the chip is selected (multi-select chip groups, selectable chip labels).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                SelectedChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>A free caption ("51 in stock") for chips that are not "Text (Count)".</summary>
    public string Label { get => _label; set => Set(ref _label, value); }

    /// <summary>The tone of a chip label.</summary>
    public ChipTone Tone { get; init; }

    public string Text { get; init; }
    public object Value { get; init; }
    public string ToolTip { get; init; }

    public int Count
    {
        get => _count;
        set
        {
            if (Set(ref _count, value))
            {
                OnPropertyChanged(nameof(Caption));
            }
        }
    }

    /// <summary>"Open (21)": the ChipGroup's ShowCounts look.</summary>
    public string Caption => Text + " (" + Count + ")";
}

/// <summary>Status filters with counts, search, the advanced rule builder and drill-down from other views.</summary>
public sealed class OrdersViewModel : DashboardViewModel
{
    private string _search = "";
    private FilterChip _selectedStatus;
    private object _target;
    private List<OrderRow> _rows = new();
    private string _summary, _gridTitle = "Orders", _advancedText = "Advanced filter";
    private bool _showQuery, _hasTarget;

    public OrdersViewModel()
    {
        Statuses = new[]
        {
            new FilterChip { Text = "All", Value = "All" },
            new FilterChip { Text = "Open", Value = "Open" },
            new FilterChip { Text = "Overdue", Value = "Overdue" },
            new FilterChip { Text = "Shipped", Value = "Shipped" },
            new FilterChip { Text = "Shipped late", Value = "ShippedLate" }
        };
        _selectedStatus = Statuses[0];
        ToggleQueryCommand = new RelayCommand(() => ShowQuery = !ShowQuery);
        HideQueryCommand = new RelayCommand(() => ShowQuery = false);
        ClearTargetCommand = new RelayCommand(() =>
        {
            _target = null;
            Apply();
        });
        ClearFiltersCommand = new RelayCommand(() =>
        {
            _target = null;
            _search = "";
            OnPropertyChanged(nameof(Search));
            _selectedStatus = Statuses[0];
            OnPropertyChanged(nameof(SelectedStatus));
            Apply();
        });
        ShipCommand = new RelayCommand(p =>
        {
            if (p is not OrderRow row)
            {
                return;
            }

            if (row.ShippedDate is DateTime shipped)
            {
                DashboardServices.Alert("Order " + row.Number + " already shipped on " + DashboardStyle.Date(shipped) + ".", ChipTone.Primary);
            }
            else
            {
                Dashboard.SetStage(row.Order, FulfillmentStage.Shipped);
                DashboardServices.Alert("Order " + row.Number + " marked as shipped via " + row.Shipper + ".", ChipTone.Success);
            }
        });
        OpenCustomerCommand = new RelayCommand(p =>
        {
            if (p is OrderRow row)
            {
                Dashboard.Navigate(DashboardArea.Customers, row.Order.Customer);
            }
        });
        OpenSalesRepCommand = new RelayCommand(p =>
        {
            if (p is OrderRow row)
            {
                Dashboard.Navigate(DashboardArea.Team, row.Order.Employee);
            }
        });
    }

    public override string Title => "Orders";

    /// <summary>The status chips (ChipGroup items with counts).</summary>
    public IReadOnlyList<FilterChip> Statuses { get; }

    public FilterChip SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (value is not null && Set(ref _selectedStatus, value))
            {
                Apply();
            }
        }
    }

    /// <summary>The search text (order number, customer, country, city, rep, shipper or product; every word must match).</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? ""))
            {
                Apply();
            }
        }
    }

    public List<OrderRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string GridTitle { get => _gridTitle; private set => Set(ref _gridTitle, value); }
    public string AdvancedText { get => _advancedText; private set => Set(ref _advancedText, value); }
    public bool HasTarget { get => _hasTarget; private set => Set(ref _hasTarget, value); }
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>Whether the advanced filter (QueryBuilder) card is shown.</summary>
    public bool ShowQuery { get => _showQuery; set => Set(ref _showQuery, value); }

    public ICommand ToggleQueryCommand { get; }
    public ICommand HideQueryCommand { get; }
    public ICommand ClearTargetCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand ShipCommand { get; }
    public ICommand OpenCustomerCommand { get; }
    public ICommand OpenSalesRepCommand { get; }

    public override void ShowTarget(object target)
    {
        _target = target is DateTime or Customer or Product or Employee ? target : null;
        _selectedStatus = Statuses[0];
        OnPropertyChanged(nameof(SelectedStatus));
        Apply();
    }

    public override void Refresh() => Apply();

    /// <summary>The advanced filter's rule tree (the QueryBuilder's Root).</summary>
    public QueryGroup Query { get; set; }

    /// <summary>The QueryBuilder fields: customer, country, rep, shipper, status, amounts, lines, order date.</summary>
    public void CreateQueryFields(FilterFieldCollection fields)
    {
        var db = Dashboard.Database;
        fields.Add(new FilterField("Customer", "Customer"));
        fields.Add(new FilterField("Country", "Country", FilterFieldType.Choice, db.Customers.Select(c => c.Country).Distinct().OrderBy(c => c).ToArray()));
        fields.Add(new FilterField("SalesRep", "Sales rep", FilterFieldType.Choice, db.Employees.Select(e => e.FullName).ToArray()));
        fields.Add(new FilterField("Shipper", "Shipper", FilterFieldType.Choice, db.Shippers.Select(s => s.Company).ToArray()));
        fields.Add(new FilterField("Status", "Status", FilterFieldType.Choice, Enum.GetValues<OrderStatus>().Select(DashboardStyle.StatusText).ToArray()));
        fields.Add(new FilterField("Amount", "Amount ($)", FilterFieldType.Number));
        fields.Add(new FilterField("Freight", "Freight ($)", FilterFieldType.Number));
        fields.Add(new FilterField("Lines", "Order lines", FilterFieldType.Number));
        fields.Add(new FilterField("OrderDate", "Order date", FilterFieldType.Date));
    }

    /// <summary>Re-filters after the advanced filter's rules changed.</summary>
    public void ApplyQuery() => Apply();

    // Evaluates the rule tree; incomplete rules are ignored rather than excluding every order.
    private static bool Evaluate(QueryGroup group, OrderRow row)
    {
        if (group is null)
        {
            return true;
        }

        var results = group.Rules.Select(rule => Evaluate(rule, row)).Where(r => r.HasValue).Select(r => r.Value)
            .Concat(group.Groups.Where(g => CountRules(g) > 0).Select(g => Evaluate(g, row)))
            .ToArray();
        if (results.Length == 0)
        {
            return true;
        }

        return group.Logic == QueryLogic.And ? results.All(r => r) : results.Any(r => r);
    }

    private static bool? Evaluate(QueryRule rule, OrderRow row)
    {
        object value = rule.Field switch
        {
            "Customer" => row.Customer,
            "Country" => row.Country,
            "SalesRep" => row.SalesRep,
            "Shipper" => row.Shipper,
            "Status" => row.StatusText,
            "Amount" => row.Amount,
            "Freight" => row.Freight,
            "Lines" => (decimal)row.Items,
            "OrderDate" => row.OrderDate,
            _ => null
        };
        if (rule.Operator == QueryOperator.IsNull)
        {
            return value == null || value as string == "";
        }

        if (rule.Operator == QueryOperator.IsNotNull)
        {
            return !(value == null || value as string == "");
        }

        if (string.IsNullOrWhiteSpace(rule.Value))
        {
            return null;
        }

        int? order = value switch
        {
            decimal number when decimal.TryParse(rule.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var limit) => number.CompareTo(limit),
            DateTime date when DateTime.TryParseExact(rule.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) => date.Date.CompareTo(day),
            string text => string.Compare(text, rule.Value, StringComparison.CurrentCultureIgnoreCase),
            _ => null
        };
        string textValue = Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
        return rule.Operator switch
        {
            QueryOperator.Equal => order == 0,
            QueryOperator.NotEqual => order != 0,
            QueryOperator.GreaterThan => order > 0,
            QueryOperator.GreaterThanOrEqual => order >= 0,
            QueryOperator.LessThan => order < 0,
            QueryOperator.LessThanOrEqual => order <= 0,
            QueryOperator.Contains => textValue.Contains(rule.Value, StringComparison.CurrentCultureIgnoreCase),
            QueryOperator.StartsWith => textValue.StartsWith(rule.Value, StringComparison.CurrentCultureIgnoreCase),
            _ => null
        };
    }

    private static int CountRules(QueryGroup group) => group is null ? 0 : group.Rules.Count + group.Groups.Sum(CountRules);

    private void Apply()
    {
        if (Dashboard is null)
        {
            return;
        }

        var period = Dashboard.Period;
        string search = Search.Trim();
        var rows = Dashboard.Database.Orders
            .Where(o => _target is DateTime day ? o.OrderDate.Date == day.Date : period.Contains(o.OrderDate))
            .Where(MatchesTarget)
            .Where(o => MatchesSearch(o, search))
            .Select(o => new OrderRow(o, Dashboard))
            .Where(r => Evaluate(Query, r))
            .ToList();

        // Counts reflect every filter except the status chips themselves.
        Statuses[0].Count = rows.Count;
        foreach (var chip in Statuses.Skip(1))
        {
            chip.Count = rows.Count(r => r.Status.ToString() == (string)chip.Value);
        }

        string selected = SelectedStatus?.Value as string;
        Rows = rows
            .Where(r => selected is null or "All" || r.Status.ToString() == selected)
            .OrderByDescending(r => r.OrderDate)
            .ThenByDescending(r => r.Id)
            .ToList();
        OnPropertyChanged(nameof(IsEmpty));
        Summary = "Showing " + DashboardStyle.Count(Rows.Count) + (Rows.Count == 1 ? " order" : " orders") + " · " +
            DashboardStyle.Money(Rows.Sum(r => r.Amount)) + " net · " +
            (_target is DateTime ? "all periods" : period.Name.ToLowerInvariant() + " (" + period.RangeText + ")");
        GridTitle = _target switch
        {
            DateTime day => "Orders placed on " + DashboardStyle.Date(day),
            Customer customer => "Orders from " + customer.Company,
            Product product => "Orders containing " + product.Name,
            Employee employee => "Orders booked by " + employee.FullName,
            _ => "Orders"
        };
        HasTarget = _target is not null;
        int rules = CountRules(Query);
        AdvancedText = rules == 0 ? "Advanced filter" : "Advanced filter (" + rules + ")";
    }

    private bool MatchesTarget(Order order) => _target switch
    {
        Customer customer => order.Customer == customer,
        Product product => order.Lines.Any(l => l.Product == product),
        Employee employee => order.Employee == employee,
        _ => true
    };

    private static bool MatchesSearch(Order order, string search)
    {
        if (search.Length == 0)
        {
            return true;
        }

        var comparison = StringComparison.CurrentCultureIgnoreCase;
        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            order.Id.ToString(CultureInfo.InvariantCulture).Contains(word.TrimStart('#'), StringComparison.Ordinal) ||
            order.Customer.Company.Contains(word, comparison) ||
            order.Customer.Country.Contains(word, comparison) ||
            order.Customer.City.Contains(word, comparison) ||
            order.Employee.FullName.Contains(word, comparison) ||
            order.Shipper.Company.Contains(word, comparison) ||
            order.Lines.Any(l => l.Product.Name.Contains(word, comparison)));
    }
}
