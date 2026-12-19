// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>
/// The shell: the period selector, the page header, the navigation and the search palette (Ctrl+K) over pages,
/// periods, customers, products, people and order numbers (the Wisej MainPage).
/// </summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly List<PaletteCommand> _pageCommands = new();
    private readonly List<PaletteCommand> _periodCommands = new();
    private readonly List<PaletteCommand> _recordCommands = new();
    private readonly Dictionary<int, PaletteCommand> _orderCommands = new();
    private DashboardArea _currentArea;
    private string _title = "Overview";
    private string _subtitle;
    private bool _usesPeriod = true;
    private int _periodIndex;
    private string _query = "";
    private bool _isSearchOpen;

    public ShellViewModel(DashboardContext dashboard)
    {
        Dashboard = dashboard;
        _periodIndex = (int)dashboard.Period.Kind;
        dashboard.PeriodChanged += (s, e) =>
        {
            Set(ref _periodIndex, (int)dashboard.Period.Kind, nameof(PeriodIndex));
            UpdateSubtitle();
        };

        SourceCaption = "Orders " + DashboardStyle.Date(dashboard.Database.FirstOrderDate) + Environment.NewLine + "to " + DashboardStyle.Date(dashboard.AsOf);
        Periods = Enum.GetValues<PeriodKind>().Select(k => k switch
        {
            PeriodKind.Last30Days => "30D",
            PeriodKind.Last90Days => "90D",
            PeriodKind.YearToDate => "YTD",
            PeriodKind.Last12Months => "12M",
            _ => "All"
        }).ToArray();

        NavigateCommand = new RelayCommand(p => NavigationRequested?.Invoke(this, new NavigationRequestEventArgs((DashboardArea)p, null)));
        SearchCommand = new RelayCommand(() => SearchRequested?.Invoke(this, ""));
        UserCommand = new RelayCommand(() =>
            NavigationRequested?.Invoke(this, new NavigationRequestEventArgs(DashboardArea.Team, dashboard.Database.Employees.First(e => e.ReportsTo == null))));
        BuildCommands();
        UpdateSubtitle();
    }

    /// <summary>The session context.</summary>
    public DashboardContext Dashboard { get; }

    /// <summary>Raised when the user asks for another area (navigation, search results, the avatar).</summary>
    public event EventHandler<NavigationRequestEventArgs> NavigationRequested;

    /// <summary>Raised when a search result is an order.</summary>
    public event EventHandler<Order> OrderRequested;

    /// <summary>The captions of the period selector (30D, 90D, YTD, 12M, All).</summary>
    public IReadOnlyList<string> Periods { get; }

    /// <summary>The selected period (the index of <see cref="PeriodKind"/>).</summary>
    public int PeriodIndex
    {
        get => _periodIndex;
        set
        {
            if (value >= 0 && Set(ref _periodIndex, value))
            {
                Dashboard.SetPeriod((PeriodKind)value);
            }
        }
    }

    /// <summary>The area shown.</summary>
    public DashboardArea CurrentArea
    {
        get => _currentArea;
        private set => Set(ref _currentArea, value);
    }

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    public string Subtitle
    {
        get => _subtitle;
        private set => Set(ref _subtitle, value);
    }

    /// <summary>Whether the period selector applies to the current view.</summary>
    public bool UsesPeriod
    {
        get => _usesPeriod;
        private set => Set(ref _usesPeriod, value);
    }

    /// <summary>"Orders Jul 4, 1996 / to May 6, 1998" under the sidebar.</summary>
    public string SourceCaption { get; }

    public string UserName => "Andrew Fuller";

    public string UserTitle => "VP, Sales";

    public ICommand NavigateCommand { get; }

    public ICommand SearchCommand { get; }

    public ICommand UserCommand { get; }

    /// <summary>Records the view shown (the header follows it).</summary>
    public void SetCurrent(DashboardArea area, DashboardView view)
    {
        CurrentArea = area;
        Title = view.Title;
        UsesPeriod = view.UsesPeriod;
        UpdateSubtitle();
    }

    /// <summary>Raised when the search palette should open (the search button), with a query.</summary>
    public event EventHandler<string> SearchRequested;

    /// <summary>Opens the search palette with a query (command line).</summary>
    public void OpenSearch(string query) => SearchRequested?.Invoke(this, query ?? "");

    private void UpdateSubtitle()
    {
        var period = Dashboard.Period;
        Subtitle = UsesPeriod
            ? period.Name + " · " + period.RangeText + " · " + period.ComparisonText
            : "Snapshot as of " + DashboardStyle.Date(Dashboard.AsOf) + ", the last recorded order date";
    }

    /// <summary>The palette results of a query (the CommandPalette's server-side filter): pages and periods when empty.</summary>
    public IEnumerable<PaletteCommand> Results(string query)
    {
        query = (query ?? "").Trim();
        return query.Length == 0 ? _pageCommands.Concat(_periodCommands).ToArray() : Search(query).ToArray();
    }

    /// <summary>Runs a palette command: a page, a period, a record or an order.</summary>
    public void Execute(PaletteCommand command)
    {
        switch (command.Tag)
        {
            case DashboardArea area:
                NavigationRequested?.Invoke(this, new NavigationRequestEventArgs(area, null));
                break;
            case PeriodKind kind:
                PeriodIndex = (int)kind;
                break;
            case Customer customer:
                NavigationRequested?.Invoke(this, new NavigationRequestEventArgs(DashboardArea.Customers, customer));
                break;
            case Product product:
                NavigationRequested?.Invoke(this, new NavigationRequestEventArgs(DashboardArea.Products, product));
                break;
            case Employee employee:
                NavigationRequested?.Invoke(this, new NavigationRequestEventArgs(DashboardArea.Team, employee));
                break;
            case Order order:
                OrderRequested?.Invoke(this, order);
                break;
        }
    }

    private void BuildCommands()
    {
        var db = Dashboard.Database;
        foreach (var area in Enum.GetValues<DashboardArea>())
        {
            _pageCommands.Add(new PaletteCommand { Text = "Go to " + area, Description = AreaDescription(area), Category = "Pages", Icon = DashboardStyle.IconSvg(DashboardStyle.AreaIcon(area)), Tag = area });
        }

        foreach (var kind in Enum.GetValues<PeriodKind>())
        {
            var period = DashboardPeriod.Create(kind, db.AsOfDate, db.FirstOrderDate);
            _periodCommands.Add(new PaletteCommand { Text = "Show " + period.Name.ToLowerInvariant(), Description = period.RangeText, Category = "Reporting period", Icon = DashboardStyle.IconSvg("calendar"), Keywords = "period range date filter", Tag = kind });
        }

        _recordCommands.AddRange(db.Customers.Select(c => new PaletteCommand { Text = c.Company, Description = c.Contact + " · " + c.Place, Category = "Customers", Icon = DashboardStyle.IconSvg("customers"), Keywords = c.Id + " " + c.ContactTitle, Tag = c }));
        _recordCommands.AddRange(db.Products.Select(p => new PaletteCommand { Text = p.Name, Description = p.Category.Name + " · " + p.Supplier.Company + " · " + DashboardStyle.MoneyCents(p.UnitPrice), Category = "Products", Icon = DashboardStyle.IconSvg("products"), Keywords = p.QuantityPerUnit, Tag = p }));
        _recordCommands.AddRange(db.Employees.Select(e => new PaletteCommand { Text = e.FullName, Description = e.Title + " · " + e.City, Category = "Team", Icon = DashboardStyle.IconSvg("team"), Tag = e }));
    }

    // Every word must match; numbers also find orders by number.
    private IEnumerable<PaletteCommand> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(PaletteCommand command) => words.All(word =>
            (command.Text + " " + command.Description + " " + command.Keywords).Contains(word, StringComparison.CurrentCultureIgnoreCase));

        foreach (var command in _pageCommands.Where(Matches).Concat(_periodCommands.Where(Matches)))
        {
            yield return command;
        }

        foreach (var group in _recordCommands.Where(Matches).GroupBy(c => c.Category))
        {
            foreach (var command in group.Take(6))
            {
                yield return command;
            }
        }

        string number = query.TrimStart('#');
        if (number.Length >= 2 && number.All(char.IsDigit))
        {
            foreach (var order in Dashboard.Database.Orders.Where(o => o.Id.ToString(CultureInfo.InvariantCulture).StartsWith(number, StringComparison.Ordinal)).Take(6))
            {
                if (!_orderCommands.TryGetValue(order.Id, out var command))
                {
                    command = new PaletteCommand { Text = "Order " + order.Number, Description = order.Customer.Company + " · " + DashboardStyle.Date(order.OrderDate) + " · " + DashboardStyle.MoneyCents(order.Subtotal), Category = "Orders", Icon = DashboardStyle.IconSvg("orders"), Tag = order };
                    _orderCommands.Add(order.Id, command);
                }

                yield return command;
            }
        }
    }

    private static string AreaDescription(DashboardArea area) => area switch
    {
        DashboardArea.Sales => "Revenue by category, country and product",
        DashboardArea.Orders => "Search and filter every order",
        DashboardArea.Fulfillment => "Open orders, delivery calendar and lead times",
        DashboardArea.Products => "Catalog, stock levels and reorder suggestions",
        DashboardArea.Customers => "Customer map and account history",
        DashboardArea.Team => "Organization chart and sales performance",
        _ => "Headline metrics and recent activity"
    };
}
