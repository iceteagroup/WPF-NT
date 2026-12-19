// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A KPI tile (the KpiPanel's Title, Value, Trend, Caption, SparklineValues, ProgressValue, Tone, Icon).</summary>
public sealed class KpiModel : ObservableObject
{
    private string _value, _caption, _trendText;
    private decimal? _trend;
    private double[] _sparkline;
    private double? _progress;
    private KpiTone _tone = KpiTone.Primary;

    public string Title { get; init; }
    public string Icon { get; init; }

    public string Value { get => _value; set { Set(ref _value, value); OnPropertyChanged(nameof(Summary)); } }
    public decimal? Trend { get => _trend; set { Set(ref _trend, value); TrendText = value is decimal t ? (t >= 0 ? "▲ " : "▼ ") + Math.Abs(t).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + (IsPoints ? " pts" : "%") : null; } }
    public string TrendText { get => _trendText; private set { Set(ref _trendText, value); OnPropertyChanged(nameof(Summary)); } }
    public string Caption { get => _caption; set { Set(ref _caption, value); OnPropertyChanged(nameof(Summary)); } }
    public double[] SparklineValues { get => _sparkline; set { Set(ref _sparkline, value); OnPropertyChanged(nameof(Summary)); } }
    public double? ProgressValue { get => _progress; set { Set(ref _progress, value); OnPropertyChanged(nameof(Summary)); } }
    public KpiTone Tone { get => _tone; set => Set(ref _tone, value); }

    /// <summary>Whether the trend is in percentage points (the on-time rate) rather than percent.</summary>
    public bool IsPoints { get; init; }

    /// <summary>The click (the Wisej KpiPanel.Click handler).</summary>
    public ICommand Command { get; init; }

    /// <summary>A one-line summary for the placeholder.</summary>
    public string Summary =>
        Title + ": " + Value + (TrendText is null ? "" : "  " + TrendText) + " · " + Caption +
        (ProgressValue is double p ? " · gauge " + p.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) : " · sparkline " + DashboardStyle.Series(SparklineValues));
}

/// <summary>An item of a Timeline (the Wisej TimelineItem: Time, Title, Description, Tone, Tag).</summary>
public sealed record TimelineEntry(DateTime Time, string Title, string Description, TimelineTone Tone, object Tag)
{
    /// <summary>The Timeline item of the entry.</summary>
    public TimelineItem ToItem() => new(Time, Title) { Description = Description, Tone = Tone, Tag = Tag };
}

/// <summary>Headline metrics, revenue trend, category mix, top products, recent orders and order activity.</summary>
public sealed class OverviewViewModel : DashboardViewModel
{
    private const int OrdersPerPage = 15;
    private string _revenueNote, _revenueSummary, _categorySummary, _openOrdersValue, _openOrdersCaption, _stagesText, _dueText, _activitySummary, _heatmapSummary;
    private bool _showChange = true;
    private List<ProductRow> _products = new();
    private int _loadedOrders;
    private bool _heatmapLoaded;

    public OverviewViewModel()
    {
        RevenueKpi = new KpiModel { Title = "REVENUE", Icon = DashboardStyle.IconSvg("revenue", "#4F46E5"), Command = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Sales)) };
        OrdersKpi = new KpiModel { Title = "ORDERS", Icon = DashboardStyle.IconSvg("cart", "#4F46E5"), Command = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Orders)) };
        AverageKpi = new KpiModel { Title = "AVERAGE ORDER", Icon = DashboardStyle.IconSvg("tag", "#4F46E5"), Command = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Sales)) };
        OnTimeKpi = new KpiModel { Title = "SHIPPED ON TIME", Icon = DashboardStyle.IconSvg("clock", "#4F46E5"), IsPoints = true, Command = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Fulfillment)) };
        OpenProductCommand = new RelayCommand(p =>
        {
            if (p is ProductRow row)
            {
                Dashboard?.Navigate(DashboardArea.Products, row.Product);
            }
        });
        ShowProductsCommand = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Products));
        ShowFulfillmentCommand = new RelayCommand(() => Dashboard?.Navigate(DashboardArea.Fulfillment));
        LoadMoreCommand = new RelayCommand(AppendOrders);
    }

    public override string Title => "Overview";

    public KpiModel RevenueKpi { get; }
    public KpiModel OrdersKpi { get; }
    public KpiModel AverageKpi { get; }
    public KpiModel OnTimeKpi { get; }

    /// <summary>The revenue chart's data (ChartView.DataSource: Label, Revenue, PreviousRevenue).</summary>
    public IReadOnlyList<TrendPoint> RevenueTrend { get; private set; }

    /// <summary>The revenue by category chart's data (CategorySales: Name, Revenue).</summary>
    public IReadOnlyList<CategorySales> Categories { get; private set; }

    /// <summary>The activity feed (session activity, then recent orders, 15 at a time).</summary>
    public List<TimelineEntry> Activity { get; } = new();

    /// <summary>Orders per day over the last 12 months (HeatmapCalendar.DataSource).</summary>
    public IReadOnlyList<DailyValue> DailyOrders { get; private set; }

    public string RevenueNote { get => _revenueNote; private set => Set(ref _revenueNote, value); }
    public string RevenueSummary { get => _revenueSummary; private set => Set(ref _revenueSummary, value); }
    public string CategorySummary { get => _categorySummary; private set => Set(ref _categorySummary, value); }
    public string ActivitySummary { get => _activitySummary; private set => Set(ref _activitySummary, value); }
    public string HeatmapSummary { get => _heatmapSummary; private set => Set(ref _heatmapSummary, value); }
    public List<ProductRow> Products { get => _products; private set => Set(ref _products, value); }
    public bool ShowChange { get => _showChange; private set => Set(ref _showChange, value); }
    public string OpenOrdersValue { get => _openOrdersValue; private set => Set(ref _openOrdersValue, value); }
    public string OpenOrdersCaption { get => _openOrdersCaption; private set => Set(ref _openOrdersCaption, value); }
    public string StagesText { get => _stagesText; private set => Set(ref _stagesText, value); }
    public string DueText { get => _dueText; private set => Set(ref _dueText, value); }

    /// <summary>Open orders by warehouse step (the steps meter's segments) and due within 7 days (the due meter).</summary>
    public int StageNew { get; private set; }
    public int StagePicking { get; private set; }
    public int StagePacked { get; private set; }
    public int OpenCount { get; private set; }
    public int DueSoon { get; private set; }

    /// <summary>Whether the activity feed has older orders to load.</summary>
    public bool HasMoreActivity { get; private set; }

    public ICommand OpenProductCommand { get; }
    public ICommand ShowProductsCommand { get; }
    public ICommand ShowFulfillmentCommand { get; }
    public ICommand LoadMoreCommand { get; }

    public override void Refresh()
    {
        var period = Dashboard.Period;
        var summary = SalesAnalytics.Summarize(Dashboard);
        UpdateKpis(summary, period);
        UpdateRevenue(period);
        UpdateCategories();
        UpdateProducts();
        UpdateActivity();
        UpdateOpenOrders();
        if (!_heatmapLoaded)
        {
            var end = Dashboard.AsOf;
            DailyOrders = SalesAnalytics.DailyOrders(Dashboard, end.AddDays(-364), end);
            HeatmapSummary = "Range " + DashboardStyle.Date(end.AddDays(-364)) + " – " + DashboardStyle.Date(end) + " · " +
                DailyOrders.Count(d => d.Value > 0) + " days with orders · max " + DailyOrders.Max(d => d.Value) + "/day";
            _heatmapLoaded = true;
        }
    }

    private void UpdateKpis(PeriodSummary summary, DashboardPeriod period)
    {
        RevenueKpi.Value = DashboardStyle.CompactMoney(summary.Revenue);
        RevenueKpi.Trend = summary.RevenueChange;
        RevenueKpi.Caption = period.ComparisonText;
        RevenueKpi.SparklineValues = summary.RevenueTrend;

        OrdersKpi.Value = DashboardStyle.Count(summary.Orders);
        OrdersKpi.Trend = summary.OrdersChange;
        OrdersKpi.Caption = DashboardStyle.Count(summary.Customers) + " customers · " + DashboardStyle.Count(summary.Units) + " units";
        OrdersKpi.SparklineValues = summary.OrdersTrend;

        AverageKpi.Value = DashboardStyle.Money(summary.AverageOrder);
        AverageKpi.Trend = summary.AverageOrderChange;
        AverageKpi.Caption = period.ComparisonText;
        AverageKpi.SparklineValues = summary.AverageOrderTrend;

        double rate = summary.OnTimeRate;
        OnTimeKpi.Value = summary.Shipped == 0 ? "—" : DashboardStyle.Percent(rate);
        OnTimeKpi.ProgressValue = rate;
        OnTimeKpi.Trend = summary.OnTimeChange;
        OnTimeKpi.Tone = rate >= 95 ? KpiTone.Success : rate >= 90 ? KpiTone.Warning : KpiTone.Danger;
        OnTimeKpi.Caption = summary.Shipped == 0
            ? "No shipments yet"
            : summary.ShippedLate + " late of " + DashboardStyle.Count(summary.Shipped) + " shipped · " + summary.AverageDaysToShip.ToString("0.0") + " days avg.";
    }

    private void UpdateRevenue(DashboardPeriod period)
    {
        RevenueTrend = SalesAnalytics.RevenueTrend(Dashboard);
        bool compare = period.HasComparison;
        double max = SalesAnalytics.NiceMaximum(RevenueTrend.Max(t => Math.Max(t.Revenue, compare ? t.PreviousRevenue : 0)));
        RevenueNote = "Net merchandise value per " + DashboardStyle.BucketUnit(period)
            + (compare ? " · dashed line: " + period.ComparisonText.Substring(4) : "")
            + (period.HasPartialBuckets && period.BucketSize == BucketSize.Month ? " · * partial month" : "");
        RevenueSummary = "Spline area \"This period\"" + (compare ? " + dashed \"Comparison period\" (legend top)" : " (no legend)") +
            " · " + RevenueTrend.Count + " " + DashboardStyle.BucketUnit(period) + "s · " + RevenueTrend.First().Label + " … " + RevenueTrend.Last().Label +
            " · Y max " + max.ToString("#,0", System.Globalization.CultureInfo.CurrentCulture);
    }

    private void UpdateCategories()
    {
        Categories = SalesAnalytics.CategorySales(Dashboard).OrderByDescending(c => c.Revenue).ToArray();
        CategorySummary = "Horizontal bars, indigo · " + string.Join(", ", Categories.Take(3).Select(c => c.Name + " " + DashboardStyle.CompactMoney(c.Revenue))) + " …";
    }

    private void UpdateProducts()
    {
        Products = SalesAnalytics.ProductSales(Dashboard).Take(8).Select(s => new ProductRow(s, Dashboard)).ToList();
        ShowChange = Dashboard.Period.HasComparison;
    }

    private void UpdateActivity()
    {
        Activity.Clear();
        foreach (var entry in Dashboard.Activity)
        {
            Activity.Add(new TimelineEntry(entry.Time, entry.Title, entry.Description, TimelineTone.Success, entry.Target));
        }

        _loadedOrders = 0;
        AppendOrders();
    }

    private void AppendOrders()
    {
        var orders = Dashboard.Database.Orders;
        foreach (var order in orders.Reverse().Skip(_loadedOrders).Take(OrdersPerPage))
        {
            var status = Dashboard.StatusOf(order);
            Activity.Add(new TimelineEntry(order.OrderDate, order.Customer.Company,
                "Order " + order.Number + " · " + DashboardStyle.MoneyCents(order.Subtotal) + " · " + order.Employee.FullName + " · " + DashboardStyle.StatusText(status),
                status switch { OrderStatus.Shipped => TimelineTone.Success, OrderStatus.ShippedLate => TimelineTone.Warning, OrderStatus.Overdue => TimelineTone.Danger, _ => TimelineTone.Primary },
                order));
        }

        _loadedOrders = Math.Min(orders.Count, _loadedOrders + OrdersPerPage);
        HasMoreActivity = _loadedOrders < orders.Count;
        var first = Activity.FirstOrDefault();
        ActivitySummary = Activity.Count + " items, grouped by day" + (first is null ? "" : " · first: " + first.Title + " — " + first.Description) +
            (_loadedOrders < orders.Count ? " · HasMoreItems" : "");
    }

    private void UpdateOpenOrders()
    {
        var open = Dashboard.OpenOrders().ToArray();
        int overdue = open.Count(o => o.RequiredDate < Dashboard.AsOf);
        OpenOrdersValue = open.Length == 1 ? "1 order" : DashboardStyle.Count(open.Length) + " orders";
        OpenOrdersCaption = DashboardStyle.Money(open.Sum(o => o.Subtotal)) + " awaiting shipment" + (overdue > 0 ? " · " + overdue + " overdue" : "");
        int created = open.Count(o => Dashboard.StageOf(o) == FulfillmentStage.New);
        int picking = open.Count(o => Dashboard.StageOf(o) == FulfillmentStage.Picking);
        int packed = open.Count(o => Dashboard.StageOf(o) == FulfillmentStage.Packed);
        StageNew = created;
        StagePicking = picking;
        StagePacked = packed;
        OpenCount = open.Length;
        StagesText = "Segments New " + created + " (neutral) · Picking " + picking + " (primary) · Packed " + packed + " (success) · max " + open.Length;
        int due = open.Count(o => o.RequiredDate <= Dashboard.AsOf.AddDays(7));
        DueSoon = due;
        DueText = "Due within 7 days: " + due + " of " + open.Length + " · thresholds 0 success, 1 warning";
    }
}
