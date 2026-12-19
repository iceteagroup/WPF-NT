// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A step of the order's Stepper (the Wisej StepItem: Text, Description, State).</summary>
public sealed record StepModel(string Text, string Description, string State);

/// <summary>The order details dialog: status, fulfillment steps, parties, lines and totals; ships the order.</summary>
public sealed class OrderDialogViewModel : ObservableObject
{
    private readonly DashboardContext _context;
    private string _statusText, _stepsSummary;
    private ChipTone _statusTone;
    private bool _canShip;
    private IReadOnlyList<StepModel> _steps;

    public OrderDialogViewModel(DashboardContext context, Order order)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        Order = order ?? throw new ArgumentNullException(nameof(order));
        Title = "Order " + order.Number;
        Subtitle = "Placed " + DashboardStyle.Date(order.OrderDate) + " · " + order.Lines.Count + " lines · " + order.Units + " units · via " + order.Shipper.Company;
        Customer = order.Customer.Company;
        CustomerDetail = order.Customer.Contact + " · " + order.Customer.ContactTitle;
        ShipTo = "Ship to " + order.ShipName + ", " + order.ShipAddress + Environment.NewLine +
            order.ShipPostalCode + " " + order.ShipCity + (string.IsNullOrEmpty(order.ShipRegion) ? "" : ", " + order.ShipRegion) + ", " + order.ShipCountry;
        SalesRep = order.Employee.FullName;
        SalesRepTitle = order.Employee.Title;
        Lines = order.Lines.Select(l => new LineRow(l)).ToList();
        Totals = "Subtotal " + DashboardStyle.MoneyCents(order.Subtotal) + " · Freight " + DashboardStyle.MoneyCents(order.Freight) +
            " · Total " + DashboardStyle.MoneyCents(order.Subtotal + order.Freight);
        ShipCommand = new RelayCommand(() =>
        {
            _context.SetStage(Order, FulfillmentStage.Shipped);
            UpdateStatus();
            DashboardServices.Alert("Order " + Order.Number + " shipped via " + Order.Shipper.Company + ".", ChipTone.Success);
        });
        UpdateStatus();
    }

    public Order Order { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string Customer { get; }
    public string CustomerDetail { get; }
    public string ShipTo { get; }
    public string SalesRep { get; }
    public string SalesRepTitle { get; }
    public IReadOnlyList<LineRow> Lines { get; }
    public string Totals { get; }
    public ICommand ShipCommand { get; }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public ChipTone StatusTone { get => _statusTone; private set => Set(ref _statusTone, value); }
    public bool CanShip { get => _canShip; private set => Set(ref _canShip, value); }
    public IReadOnlyList<StepModel> Steps { get => _steps; private set => Set(ref _steps, value); }
    public string StepsSummary { get => _stepsSummary; private set => Set(ref _stepsSummary, value); }

    /// <summary>Closes the dialog and shows the customer (the customer avatar's click).</summary>
    public void ShowCustomer() => _context.Navigate(DashboardArea.Customers, Order.Customer);

    /// <summary>Closes the dialog and shows the sales rep (the sales rep avatar's click).</summary>
    public void ShowSalesRep() => _context.Navigate(DashboardArea.Team, Order.Employee);

    private void UpdateStatus()
    {
        var status = _context.StatusOf(Order);
        var stage = _context.StageOf(Order);
        var shipped = _context.ShippedDate(Order);
        StatusText = DashboardStyle.StatusText(status);
        StatusTone = DashboardStyle.StatusTone(status);

        string picked = shipped != null || stage == FulfillmentStage.Packed ? "Completed" : "Active";
        string pickedText = shipped != null ? "Done" : stage == FulfillmentStage.Packed ? "Packed" : stage == FulfillmentStage.Picking ? "Picking" : "Waiting";
        string shippedState, shippedText, dueState;
        if (shipped is DateTime date)
        {
            int late = (date - Order.RequiredDate).Days;
            shippedState = late > 0 ? "Error" : "Completed";
            shippedText = DashboardStyle.Date(date) + (late > 0 ? " · " + late + (late == 1 ? " day late" : " days late") : "");
            dueState = late > 0 ? "Error" : "Completed";
        }
        else
        {
            shippedState = stage == FulfillmentStage.Packed ? "Active" : "Pending";
            shippedText = "Not shipped";
            dueState = status == OrderStatus.Overdue ? "Error" : "Pending";
        }

        Steps = new[]
        {
            new StepModel("Ordered", DashboardStyle.Date(Order.OrderDate), "Completed"),
            new StepModel("Picked and packed", pickedText, picked),
            new StepModel("Shipped", shippedText, shippedState),
            new StepModel("Delivery due", DashboardStyle.Date(Order.RequiredDate), dueState)
        };
        StepsSummary = string.Join("  →  ", Steps.Select(s => s.Text + " (" + s.State + ": " + s.Description + ")"));
        CanShip = shipped == null;
    }
}
