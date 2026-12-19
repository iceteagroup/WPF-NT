// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>Countries shaded by revenue quintile, clustered customer markers, account details and the customer list.</summary>
public sealed class CustomersViewModel : DashboardViewModel
{
    private Dictionary<Customer, CustomerSales> _sales = new();
    private Customer _selected;
    private string _country;
    private List<CustomerRow> _rows = new();
    private string _gridTitle = "Customers", _detailTitle = "Customer", _place, _revenue, _orders, _lastOrder, _trendLabel, _recentLabel, _mapSummary, _trendSummary, _recentSummary;
    private double[] _trend = Array.Empty<double>();
    private bool _hasSelection, _hasCountry, _showChange = true;

    public CustomersViewModel()
    {
        SelectCommand = new RelayCommand(p =>
        {
            if (p is CustomerRow row)
            {
                Select(row.Customer);
            }
        });
        ClearCountryCommand = new RelayCommand(() =>
        {
            _country = null;
            ApplyFilter();
        });
        FitCommand = new RelayCommand(() => { });
        ShowOrdersCommand = new RelayCommand(() =>
        {
            if (_selected is not null)
            {
                Dashboard.Navigate(DashboardArea.Orders, _selected);
            }
        });
    }

    public override string Title => "Customers";

    /// <summary>The markers (customers sharing a city are spread on a small circle).</summary>
    public List<MapMarker> Markers { get; } = new();

    /// <summary>Raised when the selected customer's marker should come into view (a grid row, a navigation).</summary>
    public event EventHandler<MapMarker> PanRequested;

    /// <summary>Raised when the markers of a country should fit the map (a navigation from the Sales view).</summary>
    public event EventHandler<string> FitCountryRequested;

    /// <summary>The selected customer's revenue per bucket (the sparkline).</summary>
    public double[] Trend { get => _trend; private set => Set(ref _trend, value); }

    /// <summary>The country outlines with a revenue quintile "value" and a "name" tooltip (MapView.Regions GeoJSON).</summary>
    public string Regions { get; private set; }

    public List<CustomerRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public Customer Selected { get => _selected; private set => Set(ref _selected, value); }
    public bool HasSelection { get => _hasSelection; private set => Set(ref _hasSelection, value); }
    public bool HasCountry { get => _hasCountry; private set => Set(ref _hasCountry, value); }
    public bool ShowChange { get => _showChange; private set => Set(ref _showChange, value); }
    public string GridTitle { get => _gridTitle; private set => Set(ref _gridTitle, value); }
    public string DetailTitle { get => _detailTitle; private set => Set(ref _detailTitle, value); }
    public string Company => _selected?.Company;
    public string Contact => _selected is null ? null : _selected.Contact + " · " + _selected.ContactTitle;
    public string Place { get => _place; private set => Set(ref _place, value); }
    public string RevenueValue { get => _revenue; private set => Set(ref _revenue, value); }
    public string OrdersValue { get => _orders; private set => Set(ref _orders, value); }
    public string LastOrderValue { get => _lastOrder; private set => Set(ref _lastOrder, value); }
    public string TrendLabel { get => _trendLabel; private set => Set(ref _trendLabel, value); }
    public string TrendSummary { get => _trendSummary; private set => Set(ref _trendSummary, value); }
    public string RecentLabel { get => _recentLabel; private set => Set(ref _recentLabel, value); }
    public string RecentSummary { get => _recentSummary; private set => Set(ref _recentSummary, value); }
    public string MapSummary { get => _mapSummary; private set => Set(ref _mapSummary, value); }

    /// <summary>The selected customer's last eight orders (Timeline items).</summary>
    public List<TimelineEntry> RecentOrders { get; } = new();

    /// <summary>Raised when <see cref="RecentOrders"/> was refilled.</summary>
    public event EventHandler RecentChanged;

    public ICommand SelectCommand { get; }
    public ICommand ClearCountryCommand { get; }
    public ICommand FitCommand { get; }
    public ICommand ShowOrdersCommand { get; }

    public override void ShowTarget(object target)
    {
        if (Dashboard is null)
        {
            return;
        }

        switch (target)
        {
            case Customer customer:
                _country = null;
                ApplyFilter();
                Select(customer);
                if (Markers.FirstOrDefault(m => m.Tag == customer) is MapMarker marker)
                {
                    PanRequested?.Invoke(this, marker);
                }

                break;
            case string name:
                _country = name;
                ApplyFilter();
                FitCountryRequested?.Invoke(this, name);
                break;
        }
    }

    public override void Refresh()
    {
        _sales = SalesAnalytics.CustomerSales(Dashboard).ToDictionary(s => s.Customer);
        UpdateMap();
        ApplyFilter();
        if (_selected is not null)
        {
            ShowDetails(_selected);
        }
    }

    /// <summary>Shows a customer's details (a marker or a grid row).</summary>
    public void Select(Customer customer)
    {
        Selected = customer;
        ShowDetails(customer);
    }

    private void UpdateMap()
    {
        Regions = BuildRegions(out int shaded);
        if (Markers.Count == 0)
        {
            foreach (var city in Dashboard.Database.Customers.GroupBy(c => c.City + "|" + c.Country))
            {
                var group = city.ToArray();
                for (int i = 0; i < group.Length; i++)
                {
                    if (!GeoLocations.TryGetLocation(group[i], out var point))
                    {
                        continue;
                    }

                    if (group.Length > 1)
                    {
                        double angle = 2 * Math.PI * i / group.Length;
                        point = new GeoPoint(point.Latitude + (0.018 * Math.Sin(angle)), point.Longitude + (0.025 * Math.Cos(angle)));
                    }

                    Markers.Add(new MapMarker { Location = point, Text = group[i].Company, Tag = group[i] });
                }
            }
        }

        foreach (MapMarker marker in Markers)
        {
            var customer = (Customer)marker.Tag;
            var sales = _sales[customer];
            marker.Badge = sales.Orders > 0 ? DashboardStyle.CompactMoney(sales.Revenue) : "";
            marker.Tone = sales.Orders > 0 ? ChipTone.Primary : ChipTone.Neutral;
            marker.Pulse = customer.Orders.Any(o => Dashboard.ShippedDate(o) == null);
        }

        MapSummary = Markers.Count + " markers (clustered; " + Markers.Count(m => m.Pulse) + " pulsing with open orders) · " + shaded +
            " countries shaded by revenue quintile (legend \"Revenue quintile\") · OpenStreetMap tiles · zoom buttons";
    }

    private string BuildRegions(out int shaded)
    {
        var countries = SalesAnalytics.CountrySales(Dashboard).ToDictionary(c => c.Country);
        var ranked = countries.Values.Where(c => c.Revenue > 0).OrderByDescending(c => c.Revenue).ToList();
        var outlines = JsonNode.Parse(Dashboard.Database.CountryOutlines);
        shaded = 0;
        foreach (var feature in outlines["features"].AsArray())
        {
            string name = (string)feature["id"];
            var properties = feature["properties"].AsObject();
            if (countries.TryGetValue(name, out var sales) && sales.Revenue > 0)
            {
                properties["value"] = 5 - (ranked.IndexOf(sales) * 5 / ranked.Count);
                properties["name"] = name + " · " + DashboardStyle.Money(sales.Revenue) + " · " + sales.Customers + " customers · " + sales.Orders + " orders";
                shaded++;
            }
            else
            {
                properties["name"] = name + " · no orders in this period";
            }
        }

        return outlines.ToJsonString();
    }

    private void ApplyFilter()
    {
        Rows = _sales.Values
            .Where(s => _country == null || s.Customer.Country == _country)
            .OrderByDescending(s => s.Revenue)
            .ThenBy(s => s.Customer.Company)
            .Select(s => new CustomerRow(s))
            .ToList();
        GridTitle = (_country == null ? "Customers" : "Customers in " + _country) + " · " + Rows.Count + " · sales " + Dashboard.Period.Name.ToLowerInvariant();
        HasCountry = _country != null;
        ShowChange = Dashboard.Period.HasComparison;
    }

    private void ShowDetails(Customer customer)
    {
        var period = Dashboard.Period;
        var sales = _sales[customer];
        HasSelection = true;
        DetailTitle = customer.Company;
        OnPropertyChanged(nameof(Company));
        OnPropertyChanged(nameof(Contact));
        Place = customer.Address + ", " + customer.Place + Environment.NewLine + customer.Phone;
        RevenueValue = DashboardStyle.Money(sales.Revenue);
        OrdersValue = DashboardStyle.Count(sales.Orders);
        var last = customer.Orders.LastOrDefault();
        LastOrderValue = last == null ? "—" : DashboardStyle.Date(last.OrderDate);
        string unit = DashboardStyle.BucketUnit(period).ToUpperInvariant();
        TrendLabel = "REVENUE PER " + unit + " · " + period.Name.ToUpperInvariant();
        Trend = sales.Trend;
        RecentOrders.Clear();
        foreach (var order in customer.Orders.Reverse().Take(8))
        {
            var status = Dashboard.StatusOf(order);
            RecentOrders.Add(new TimelineEntry(order.OrderDate, "Order " + order.Number + " · " + DashboardStyle.MoneyCents(order.Subtotal),
                order.Lines.Count + " lines · " + order.Employee.FullName + " · " + DashboardStyle.StatusText(status),
                status switch { OrderStatus.Shipped => TimelineTone.Success, OrderStatus.ShippedLate => TimelineTone.Warning, OrderStatus.Overdue => TimelineTone.Danger, _ => TimelineTone.Primary },
                order));
        }

        RecentLabel = customer.Orders.Count == 0 ? "NO ORDERS YET" : "RECENT ORDERS · " + customer.Orders.Count + " IN TOTAL";
        RecentChanged?.Invoke(this, EventArgs.Empty);
        RecentSummary = RecentOrders.Count + " items · " + string.Join(" · ", RecentOrders.Take(2).Select(r => DashboardStyle.Date(r.Time) + " " + r.Title));
    }
}
