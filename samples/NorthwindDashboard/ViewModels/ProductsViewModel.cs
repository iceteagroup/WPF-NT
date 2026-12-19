// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A reorder suggestion (ActionCardList record: Title, Description, Meta, Badge, BadgeTone; one "Order N" action).</summary>
public sealed class Suggestion
{
    public Suggestion(ProductRow row, DashboardContext context)
    {
        Product = row.Product;
        Quantity = context.SuggestedOrderQuantity(Product);
        Title = Product.Name;
        Description = Product.UnitsInStock + " in stock · reorder at " + Product.ReorderLevel + (row.UnitsOnOrder > 0 ? " · " + row.UnitsOnOrder + " on order" : "");
        Meta = Product.Supplier.Company + " · " + Product.Supplier.Phone;
        Badge = row.StatusText;
        BadgeTone = row.StockStatus switch { StockStatus.OutOfStock => ActionCardTone.Danger, StockStatus.Reorder => ActionCardTone.Warning, _ => ActionCardTone.Primary };
    }

    public Product Product { get; }
    public int Quantity { get; }
    public string Title { get; }
    public string Description { get; }
    public string Meta { get; }
    public string Badge { get; }
    public ActionCardTone BadgeTone { get; }
    public string ActionText => "Order " + Quantity;
}

/// <summary>Inventory health, stock status filters, the catalog with stock coverage and reorder suggestions.</summary>
public sealed class ProductsViewModel : DashboardViewModel
{
    private List<ProductRow> _all = new();
    private List<ProductRow> _rows = new();
    private List<Suggestion> _suggestions = new();
    private string _catalogTitle = "Product catalog", _reorderTitle = "Reorder suggestions", _inventorySummary, _attentionSummary;
    private bool _updating;
    private object _focus;

    public ProductsViewModel()
    {
        StatusChips = new[]
        {
            new FilterChip { Text = "In stock", Value = StockStatus.InStock, Tone = ChipTone.Success },
            new FilterChip { Text = "incoming", Value = StockStatus.Incoming, Tone = ChipTone.Primary },
            new FilterChip { Text = "to reorder", Value = StockStatus.Reorder, Tone = ChipTone.Warning },
            new FilterChip { Text = "out of stock", Value = StockStatus.OutOfStock, Tone = ChipTone.Danger },
            new FilterChip { Text = "discontinued", Value = StockStatus.Discontinued, Tone = ChipTone.Neutral }
        };
        foreach (var chip in StatusChips)
        {
            chip.SelectedChanged += (s, e) => Apply();
        }

        ReorderCommand = new RelayCommand(p =>
        {
            Product product = p switch { ProductRow r => r.Product, Suggestion s => s.Product, Product x => x, _ => null };
            if (product is not null)
            {
                PlacePurchaseOrder(product);
            }
        });
        ShowOrdersCommand = new RelayCommand(p =>
        {
            Product product = p switch { ProductRow r => r.Product, Suggestion s => s.Product, _ => null };
            if (product is not null)
            {
                Dashboard.Navigate(DashboardArea.Orders, product);
            }
        });
    }

    public override string Title => "Products";

    /// <summary>The stock status chips of the inventory card (ChipLabel, selectable).</summary>
    public IReadOnlyList<FilterChip> StatusChips { get; }

    /// <summary>The category filter (ChipGroup, multi-select, with counts).</summary>
    public List<FilterChip> Categories { get; } = new();

    public List<ProductRow> Rows { get => _rows; private set => Set(ref _rows, value); }
    public List<Suggestion> Suggestions { get => _suggestions; private set => Set(ref _suggestions, value); }
    public string CatalogTitle { get => _catalogTitle; private set => Set(ref _catalogTitle, value); }
    public string ReorderTitle { get => _reorderTitle; private set => Set(ref _reorderTitle, value); }
    public string InventorySummary { get => _inventorySummary; private set => Set(ref _inventorySummary, value); }
    public string AttentionSummary { get => _attentionSummary; private set => Set(ref _attentionSummary, value); }

    /// <summary>The product to select after a navigation (the view scrolls to it).</summary>
    public object Focus { get => _focus; private set => Set(ref _focus, value); }

    /// <summary>The inventory meter: products by stock position.</summary>
    public IReadOnlyList<MeterSegment> Segments { get; private set; } = Array.Empty<MeterSegment>();
    public int ProductCount { get; private set; }
    public string InventoryText { get; private set; }

    /// <summary>The attention KPI.</summary>
    public string AttentionValue { get; private set; }
    public string AttentionCaption { get; private set; }
    public KpiTone AttentionTone { get; private set; }
    public string AttentionIcon { get; } = DashboardStyle.IconSvg("alert", "#4F46E5");

    public ICommand ReorderCommand { get; }
    public ICommand ShowOrdersCommand { get; }

    public override void ShowTarget(object target)
    {
        if (Dashboard is null)
        {
            return;
        }

        _updating = true;
        foreach (var chip in StatusChips)
        {
            chip.IsSelected = false;
        }

        foreach (var chip in Categories)
        {
            chip.IsSelected = target is Category category && (int)chip.Value == category.Id;
        }

        _updating = false;
        Apply();
        Focus = target as Product;
    }

    public override void Refresh()
    {
        if (Categories.Count == 0)
        {
            foreach (var category in Dashboard.Database.Categories)
            {
                var chip = new FilterChip { Text = category.Name, Value = category.Id, ToolTip = category.Description };
                chip.SelectedChanged += (s, e) => Apply();
                Categories.Add(chip);
            }
        }

        _all = SalesAnalytics.ProductSales(Dashboard).Select(s => new ProductRow(s, Dashboard)).ToList();
        UpdateInventory();
        Suggestions = _all
            .Where(r => r.StockStatus is StockStatus.OutOfStock or StockStatus.Reorder or StockStatus.Incoming)
            .OrderBy(r => r.StockStatus == StockStatus.OutOfStock ? 0 : r.StockStatus == StockStatus.Reorder ? 1 : 2)
            .ThenBy(r => r.StockCoverage)
            .Select(r => new Suggestion(r, Dashboard))
            .ToList();
        ReorderTitle = "Reorder suggestions · " + Suggestions.Count;
        Apply();
    }

    private void UpdateInventory()
    {
        int Count(StockStatus status) => _all.Count(r => r.StockStatus == status);
        int inStock = Count(StockStatus.InStock), incoming = Count(StockStatus.Incoming), reorder = Count(StockStatus.Reorder);
        int outOfStock = Count(StockStatus.OutOfStock), discontinued = Count(StockStatus.Discontinued);
        StatusChips[0].Label = inStock + " in stock";
        StatusChips[1].Label = incoming + " incoming";
        StatusChips[2].Label = reorder + " to reorder";
        StatusChips[3].Label = outOfStock + " out of stock";
        StatusChips[4].Label = discontinued + " discontinued";
        InventorySummary = "Label \"Products by stock position\" · " + _all.Count + " products · " +
            DashboardStyle.Money(_all.Where(r => !r.Product.Discontinued).Sum(r => r.UnitPrice * r.UnitsInStock)) + " stock at list price · segments " +
            inStock + " success, " + incoming + " primary, " + reorder + " warning, " + outOfStock + " danger, " + discontinued + " neutral";
        Segments = new[]
        {
            new MeterSegment("In stock", inStock, MeterTone.Success),
            new MeterSegment("Restock incoming", incoming, MeterTone.Primary),
            new MeterSegment("Reorder", reorder, MeterTone.Warning),
            new MeterSegment("Out of stock", outOfStock, MeterTone.Danger),
            new MeterSegment("Discontinued", discontinued, MeterTone.Neutral)
        };
        ProductCount = _all.Count;
        InventoryText = _all.Count + " products · " + DashboardStyle.Money(_all.Where(r => !r.Product.Discontinued).Sum(r => r.UnitPrice * r.UnitsInStock)) + " stock at list price";
        int attention = reorder + outOfStock;
        AttentionValue = attention == 1 ? "1 product" : attention + " products";
        AttentionCaption = reorder + " to reorder · " + outOfStock + " out of stock" + Environment.NewLine + incoming + " covered by open purchase orders";
        AttentionTone = outOfStock > 0 ? KpiTone.Danger : attention > 0 ? KpiTone.Warning : KpiTone.Success;
        OnPropertyChanged(nameof(AttentionValue));
        OnPropertyChanged(nameof(AttentionCaption));
        OnPropertyChanged(nameof(AttentionTone));
        AttentionSummary = "NEEDS ATTENTION: " + (attention == 1 ? "1 product" : attention + " products") + " · " + reorder + " to reorder · " + outOfStock +
            " out of stock · " + incoming + " covered by open purchase orders · tone " + (outOfStock > 0 ? "Danger" : attention > 0 ? "Warning" : "Success");
    }

    private void Apply()
    {
        if (_updating || Dashboard is null)
        {
            return;
        }

        var statuses = StatusChips.Where(c => c.IsSelected).Select(c => (StockStatus)c.Value).ToHashSet();
        var categories = Categories.Where(c => c.IsSelected).Select(c => (int)c.Value).ToHashSet();
        var byStatus = _all.Where(r => statuses.Count == 0 || statuses.Contains(r.StockStatus)).ToList();
        foreach (var item in Categories)
        {
            item.Count = byStatus.Count(r => r.Product.CategoryId == (int)item.Value);
        }

        Rows = byStatus.Where(r => categories.Count == 0 || categories.Contains(r.Product.CategoryId)).ToList();
        CatalogTitle = "Product catalog · " + (Rows.Count == _all.Count ? _all.Count + " products" : Rows.Count + " of " + _all.Count + " products") +
            " · sales " + Dashboard.Period.Name.ToLowerInvariant();
    }

    private void PlacePurchaseOrder(Product product)
    {
        if (product.Discontinued)
        {
            DashboardServices.Alert(product.Name + " is discontinued and can no longer be ordered.", ChipTone.Warning);
            return;
        }

        int units = Dashboard.SuggestedOrderQuantity(product);
        Dashboard.PlacePurchaseOrder(product, units);
        DashboardServices.Alert("Purchase order for " + units + " × " + product.Name + " sent to " + product.Supplier.Company + ".", ChipTone.Success);
    }
}
