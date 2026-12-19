// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Input;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A point of the revenue bridge (a waterfall ChartPoint: Category, Value, IsTotal, Tag).</summary>
public sealed record BridgeStep(string Category, double Value, bool IsTotal, object Tag);

/// <summary>A treemap tile of the product mix: size is revenue, the sign of Change chooses grew / declined.</summary>
public sealed class MixItem
{
    public MixItem(ProductSales sales, bool compare)
    {
        Product = sales.Product;
        Revenue = (double)sales.Revenue;
        if (compare)
        {
            Change = sales.PreviousRevenue == 0 ? 1 : (double)(sales.Revenue - sales.PreviousRevenue);
        }
    }

    public Product Product { get; }
    public string Name => Product.Name;
    public double Revenue { get; }
    public double? Change { get; }
}

/// <summary>Category revenue over time with its table, the revenue bridge, top countries, the product mix and revenue per bucket.</summary>
public sealed class SalesViewModel : DashboardViewModel
{
    private readonly HashSet<string> _hiddenCategories = new();
    private string _trendNote, _trendSummary, _bridgeNote, _bridgeSummary, _countriesSummary, _mixNote, _mixSummary;
    private List<CategoryRow> _categoryRows = new();
    private List<TrendRow> _periodRows = new();
    private bool _hasComparison;

    public SalesViewModel()
    {
        OpenCategoryCommand = new RelayCommand(p =>
        {
            if (p is CategoryRow row)
            {
                Dashboard?.Navigate(DashboardArea.Products, row.Sales.Category);
            }
        });
    }

    public override string Title => "Sales";

    public ICommand OpenCategoryCommand { get; }

    /// <summary>One stacked-column series per category (in identifier order: fixed palette slots), one point per bucket.</summary>
    public IReadOnlyList<CategorySales> CategoryTrend { get; private set; }

    /// <summary>The waterfall from the comparison period to this period, by category.</summary>
    public List<BridgeStep> Bridge { get; } = new();

    /// <summary>The ten largest markets (bar chart; a bar navigates to the country's customers).</summary>
    public IReadOnlyList<CountrySales> Countries { get; private set; }

    /// <summary>The top 20 products sized by revenue (treemap).</summary>
    public IReadOnlyList<MixItem> Mix { get; private set; }

    public string TrendNote { get => _trendNote; private set => Set(ref _trendNote, value); }
    public string TrendSummary { get => _trendSummary; private set => Set(ref _trendSummary, value); }
    public string BridgeNote { get => _bridgeNote; private set => Set(ref _bridgeNote, value); }
    public string BridgeSummary { get => _bridgeSummary; private set => Set(ref _bridgeSummary, value); }
    public string CountriesSummary { get => _countriesSummary; private set => Set(ref _countriesSummary, value); }
    public string MixNote { get => _mixNote; private set => Set(ref _mixNote, value); }
    public string MixSummary { get => _mixSummary; private set => Set(ref _mixSummary, value); }
    public List<CategoryRow> CategoryRows { get => _categoryRows; private set => Set(ref _categoryRows, value); }
    public List<TrendRow> PeriodRows { get => _periodRows; private set => Set(ref _periodRows, value); }
    public bool HasComparison { get => _hasComparison; private set => Set(ref _hasComparison, value); }

    public override void Refresh()
    {
        var period = Dashboard.Period;
        var categories = SalesAnalytics.CategorySales(Dashboard);
        HasComparison = period.HasComparison;
        UpdateCategoryTrend(period, categories);
        CategoryRows = categories.OrderByDescending(c => c.Revenue).Select(c => new CategoryRow(c)).ToList();
        UpdateBridge(period, categories);
        UpdateCountries();
        UpdateMix(period);
        PeriodRows = SalesAnalytics.RevenueTrend(Dashboard).Reverse().Select(p => new TrendRow(p, period.HasComparison)).ToList();
    }

    /// <summary>Whether a category is hidden in the stacked chart.</summary>
    public bool IsHidden(string name) => _hiddenCategories.Contains(name);

    /// <summary>The bridge's axis maximum (the peak running total).</summary>
    public double BridgeMaximum { get; private set; }

    /// <summary>Hides or shows a category of the stacked chart (the legend click) and rescales the axis.</summary>
    public void ToggleCategory(string name)
    {
        if (!_hiddenCategories.Remove(name))
        {
            _hiddenCategories.Add(name);
        }
    }

    private void UpdateCategoryTrend(DashboardPeriod period, IReadOnlyList<CategorySales> categories)
    {
        CategoryTrend = categories;
        var visible = categories.Where(c => !_hiddenCategories.Contains(c.Name)).ToArray();
        double max = Enumerable.Range(0, period.Buckets.Count).Select(i => visible.Sum(c => c.Trend[i])).DefaultIfEmpty(0).Max();
        TrendNote = "Stacked net revenue per " + DashboardStyle.BucketUnit(period) + " · select a legend entry to hide a category" +
            (period.HasPartialBuckets && period.BucketSize == BucketSize.Month ? " · * partial month" : "");
        TrendSummary = "Stacked columns, " + categories.Count + " series (category palette, legend top) × " + period.Buckets.Count + " " +
            DashboardStyle.BucketUnit(period) + "s · Y max " + SalesAnalytics.NiceMaximum(max).ToString("#,0", CultureInfo.CurrentCulture);
    }

    private void UpdateBridge(DashboardPeriod period, IReadOnlyList<CategorySales> categories)
    {
        Bridge.Clear();
        if (!period.HasComparison)
        {
            BridgeNote = period.Name + " has no complete comparison period in the recorded history";
            BridgeSummary = "Waterfall · no points";
            return;
        }

        decimal previous = categories.Sum(c => c.PreviousRevenue);
        decimal current = categories.Sum(c => c.Revenue);
        Bridge.Add(new BridgeStep("Comparison period", (double)previous, true, null));
        decimal running = previous, peak = Math.Max(previous, current);
        foreach (var category in categories.OrderByDescending(c => c.Revenue - c.PreviousRevenue))
        {
            Bridge.Add(new BridgeStep(category.Name, (double)(category.Revenue - category.PreviousRevenue), false, category));
            running += category.Revenue - category.PreviousRevenue;
            peak = Math.Max(peak, running);
        }

        BridgeMaximum = SalesAnalytics.NiceMaximum((double)peak);

        Bridge.Add(new BridgeStep("This period", (double)current, true, null));
        BridgeNote = "From " + DashboardStyle.Money(previous) + " (" + period.ComparisonText.Substring(4) + ") to " +
            DashboardStyle.Money(current) + " (" + period.RangeText + ") · " + DashboardStyle.Change(period.Change(current, previous));
        BridgeSummary = "Waterfall, " + Bridge.Count + " points: totals in neutral gray, increases green, decreases red · " +
            string.Join(", ", Bridge.Skip(1).Take(3).Select(b => b.Category + " " + (b.Value >= 0 ? "+" : "") + b.Value.ToString("#,0", CultureInfo.CurrentCulture))) + " …";
    }

    private void UpdateCountries()
    {
        Countries = SalesAnalytics.CountrySales(Dashboard).Where(c => c.Revenue > 0).Take(10).ToArray();
        CountriesSummary = "Horizontal bars, indigo · " + string.Join(", ", Countries.Take(4).Select(c => c.Country + " " + DashboardStyle.CompactMoney(c.Revenue))) + " …";
    }

    private void UpdateMix(DashboardPeriod period)
    {
        bool compare = period.HasComparison;
        Mix = SalesAnalytics.ProductSales(Dashboard).Where(p => p.Revenue > 0).Take(20).Select(p => new MixItem(p, compare)).ToArray();
        MixNote = compare
            ? "Top 20 products sized by revenue · indigo grew and gray declined against the comparison period"
            : "Top 20 products sized by revenue";
        MixSummary = "Treemap, " + Mix.Count + " tiles · " + string.Join(", ", Mix.Take(3).Select(m => m.Name)) + " …";
    }
}
