// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Ported from the Wisej Northwind Dashboard (Views/GridRows.cs): the row models of the grids. ChipTone becomes the
// sample's Tone; the property names are the DataPropertyName / SubtitlePropertyName / ValuesPropertyName / ...
// members the modern grid columns bind to.

using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A product with its sales and stock position (Overview top products, Products catalog).</summary>
public sealed class ProductRow
{
    public ProductRow(ProductSales sales, DashboardContext context)
    {
        Sales = sales;
        Product = sales.Product;
        StockStatus = context.StockStatusOf(Product);
        StatusText = DashboardStyle.StockText(StockStatus);
        StatusTone = DashboardStyle.StockTone(StockStatus);
        UnitsOnOrder = context.UnitsOnOrder(Product);
        StockCoverage = Product.Discontinued ? 0 : Math.Round((double)Product.UnitsInStock / Math.Max(Product.ReorderLevel, 1), 2);
        StockText = Product.Discontinued
            ? "Discontinued"
            : Product.UnitsInStock + " units" + (Product.ReorderLevel > 0 ? " · min " + Product.ReorderLevel : "");
        ChangeText = DashboardStyle.Change(sales.Change);
        ChangeTone = DashboardStyle.ChangeTone(sales.Change);
    }

    public Product Product { get; }
    public ProductSales Sales { get; }
    public string Name => Product.Name;
    public string CategoryName => Product.Category.Name;
    public string DetailText => Product.Category.Name + " · " + Product.Supplier.Company;
    public double[] UnitsTrend => Sales.UnitsTrend;
    public string UnitsTrendText => DashboardStyle.Series(UnitsTrend);
    public int Units => Sales.Units;
    public decimal Revenue => Sales.Revenue;
    public string RevenueText => DashboardStyle.Money(Revenue);
    public double Share => Math.Round(Sales.Share, 2);
    public string ShareText => DashboardStyle.Percent(Sales.Share);
    public string ChangeText { get; }
    public ChipTone ChangeTone { get; }
    public decimal UnitPrice => Product.UnitPrice;
    public string PriceText => DashboardStyle.MoneyCents(UnitPrice);
    public int UnitsInStock => Product.UnitsInStock;
    public int UnitsOnOrder { get; }
    public double StockCoverage { get; }
    public string StockText { get; }
    public StockStatus StockStatus { get; }
    public string StatusText { get; }
    public ChipTone StatusTone { get; }
}

/// <summary>An order with its session status (Orders grid).</summary>
public sealed class OrderRow
{
    public OrderRow(Order order, DashboardContext context)
    {
        Order = order;
        ShippedDate = context.ShippedDate(order);
        Status = context.StatusOf(order);
        StatusText = DashboardStyle.StatusText(Status);
        StatusTone = DashboardStyle.StatusTone(Status);
        DeliveryText = ShippedDate is DateTime shipped
            ? "Shipped " + DashboardStyle.Date(shipped)
            : Status == OrderStatus.Overdue
                ? "Overdue since " + DashboardStyle.Date(order.RequiredDate)
                : "Due " + DashboardStyle.Date(order.RequiredDate);
    }

    public Order Order { get; }
    public int Id => Order.Id;
    public string Number => Order.Number;
    public DateTime OrderDate => Order.OrderDate;
    public string DateText => DashboardStyle.Date(Order.OrderDate);
    public string Customer => Order.Customer.Company;
    public string CustomerPlace => Order.Customer.City + ", " + Order.Customer.Country;
    public string Country => Order.Customer.Country;
    public string SalesRep => Order.Employee.FullName;
    public string SalesRepTitle => Order.Employee.Title;
    public string Shipper => Order.Shipper.Company;
    public int Items => Order.Lines.Count;
    public int Units => Order.Units;
    public decimal Amount => Order.Subtotal;
    public string AmountText => DashboardStyle.MoneyCents(Amount);
    public decimal Freight => Order.Freight;
    public DateTime RequiredDate => Order.RequiredDate;
    public DateTime? ShippedDate { get; }
    public OrderStatus Status { get; }
    public string StatusText { get; }
    public ChipTone StatusTone { get; }
    public string DeliveryText { get; }
}

/// <summary>A customer with its sales in the period (Customers grid).</summary>
public sealed class CustomerRow
{
    public CustomerRow(CustomerSales sales)
    {
        Sales = sales;
        var last = sales.Customer.Orders.LastOrDefault();
        LastOrder = last?.OrderDate;
        LastOrderText = last == null ? "No orders" : DashboardStyle.Date(last.OrderDate);
        ChangeText = DashboardStyle.Change(sales.Change);
        ChangeTone = DashboardStyle.ChangeTone(sales.Change);
    }

    public CustomerSales Sales { get; }
    public Customer Customer => Sales.Customer;
    public string Company => Customer.Company;
    public string ContactText => Customer.Contact + " · " + Customer.ContactTitle;
    public string Place => Customer.City + ", " + Customer.Country;
    public string Country => Customer.Country;
    public int Orders => Sales.Orders;
    public decimal Revenue => Sales.Revenue;
    public string RevenueText => DashboardStyle.Money(Revenue);
    public double[] Trend => Sales.Trend;
    public DateTime? LastOrder { get; }
    public string LastOrderText { get; }
    public string ChangeText { get; }
    public ChipTone ChangeTone { get; }
}

/// <summary>A sales person with their sales in the period (Team leaderboard).</summary>
public sealed class EmployeeRow
{
    public EmployeeRow(EmployeeSales sales)
    {
        Sales = sales;
        ChangeText = DashboardStyle.Change(sales.Change);
        ChangeTone = DashboardStyle.ChangeTone(sales.Change);
    }

    public EmployeeSales Sales { get; }
    public Employee Employee => Sales.Employee;
    public string Name => Employee.FullName;
    public string TitleText => Employee.Title + " · " + Employee.City;
    public decimal Revenue => Sales.Revenue;
    public string RevenueText => DashboardStyle.Money(Revenue);
    public int Orders => Sales.Orders;
    public decimal AverageOrder => Sales.AverageOrder;
    public string AverageText => DashboardStyle.Money(AverageOrder);
    public double Share => Math.Round(Sales.Share, 2);
    public string ShareText => DashboardStyle.Percent(Sales.Share);
    public double[] Trend => Sales.Trend;
    public string ChangeText { get; }
    public ChipTone ChangeTone { get; }
}

/// <summary>A category with its sales in the period (Sales category table).</summary>
public sealed class CategoryRow
{
    public CategoryRow(CategorySales sales)
    {
        Sales = sales;
        ChangeText = DashboardStyle.Change(sales.Change);
        ChangeTone = DashboardStyle.ChangeTone(sales.Change);
    }

    public CategorySales Sales { get; }
    public string Name => Sales.Category.Name;
    public string ShareText => DashboardStyle.Percent(Sales.Share) + " of revenue";
    public decimal Revenue => Sales.Revenue;
    public string RevenueText => DashboardStyle.Money(Revenue);
    public double[] Trend => Sales.Trend;
    public string ChangeText { get; }
    public ChipTone ChangeTone { get; }
}

/// <summary>A bucket of the revenue trend (Sales "Revenue by period").</summary>
public sealed class TrendRow
{
    public TrendRow(TrendPoint point, bool hasComparison)
    {
        Point = point;
        PreviousRevenue = hasComparison ? (decimal)point.PreviousRevenue : null;
        decimal? change = hasComparison && point.PreviousRevenue > 0
            ? Math.Round((decimal)((point.Revenue - point.PreviousRevenue) / point.PreviousRevenue * 100), 1)
            : null;
        ChangeText = DashboardStyle.Change(change);
        ChangeTone = DashboardStyle.ChangeTone(change);
        PeriodText = point.Bucket.Start == point.Bucket.End
            ? DashboardStyle.Date(point.Bucket.Start)
            : DashboardStyle.Date(point.Bucket.Start) + " – " + DashboardStyle.Date(point.Bucket.End);
    }

    public TrendPoint Point { get; }
    public string Label => Point.Label;
    public string PeriodText { get; }
    public int Orders => Point.Orders;
    public decimal Revenue => (decimal)Point.Revenue;
    public string RevenueText => DashboardStyle.Money(Revenue);
    public decimal AverageOrder => (decimal)Point.AverageOrder;
    public string AverageText => DashboardStyle.Money(AverageOrder);
    public decimal? PreviousRevenue { get; }
    public string PreviousText => PreviousRevenue is decimal p ? DashboardStyle.Money(p) : "—";
    public string ChangeText { get; }
    public ChipTone ChangeTone { get; }
}

/// <summary>An order line (order dialog).</summary>
public sealed class LineRow
{
    public LineRow(OrderLine line)
    {
        Product = line.Product.Name;
        Category = line.Product.Category.Name + " · " + line.Product.QuantityPerUnit;
        Quantity = line.Quantity;
        UnitPrice = line.UnitPrice;
        Discount = line.Discount;
        Total = line.Total;
    }

    public string Product { get; }
    public string Category { get; }
    public int Quantity { get; }
    public decimal UnitPrice { get; }
    public string UnitPriceText => DashboardStyle.MoneyCents(UnitPrice);
    public decimal Discount { get; }
    public string DiscountText => Discount.ToString("0%", System.Globalization.CultureInfo.CurrentCulture);
    public decimal Total { get; }
    public string TotalText => DashboardStyle.MoneyCents(Total);
}
