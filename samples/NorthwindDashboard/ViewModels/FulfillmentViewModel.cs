// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Views;

namespace NorthwindDashboard.ViewModels;

/// <summary>A shipper's on-time card: the RadialGauge value and its stats.</summary>
public sealed class ShipperCard : ObservableObject
{
    private string _name = "Shipper", _stats = "Orders", _gauge;
    private double _value;

    /// <summary>The on-time rate in percent (the gauge's value).</summary>
    public double Value { get => _value; set => Set(ref _value, value); }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Stats { get => _stats; set => Set(ref _stats, value); }

    /// <summary>The gauge (Value = on-time %, thresholds 0 danger, 90 warning, 95 success), for the placeholder.</summary>
    public string Gauge { get => _gauge; set => Set(ref _gauge, value); }
}

/// <summary>A card of the fulfillment board (KanbanBoard record: Stage and Position are written when a card moves).</summary>
public sealed class FulfillmentCard
{
    private readonly DashboardContext _context;

    public FulfillmentCard(Order order, DashboardContext context)
    {
        Order = order;
        _context = context;
        Stage = context.StageOf(order).ToString();
    }

    public Order Order { get; }
    public string Stage { get; set; }
    public int Position { get; set; }
    public string Title => Order.Number + " · " + Order.Customer.Company;
    public string SalesRep => Order.Employee.FullName;
    public string Meta => DashboardStyle.MoneyCents(Order.Subtotal) + " · " + Order.Lines.Count + " lines · " + Order.Shipper.Company;
    public double Progress => FulfillmentViewModel.StageProgress(Enum.Parse<FulfillmentStage>(Stage));

    public string TagText
    {
        get
        {
            if (_context.ShippedDate(Order) is DateTime shipped)
            {
                return "Shipped " + shipped.ToString("MMM d", CultureInfo.CurrentCulture);
            }

            int days = (Order.RequiredDate - _context.AsOf).Days;
            return days < 0 ? "Overdue" : days == 0 ? "Due today" : days <= 7 ? "Due in " + days + (days == 1 ? " day" : " days") : "Due " + Order.RequiredDate.ToString("MMM d", CultureInfo.CurrentCulture);
        }
    }

    public MeterTone TagTone
    {
        get
        {
            if (_context.ShippedDate(Order) != null)
            {
                return MeterTone.Success;
            }

            int days = (Order.RequiredDate - _context.AsOf).Days;
            return days < 0 ? MeterTone.Danger : days <= 7 ? MeterTone.Warning : MeterTone.Neutral;
        }
    }
}

/// <summary>Shipper on-time rates and lead time; open orders as a board, a delivery calendar or a lead-time timeline.</summary>
public sealed class FulfillmentViewModel : DashboardViewModel
{
    private string _workTitle = "Open orders", _workSummary, _leadTime, _boardSummary, _calendarSummary, _timelineSummary;
    private int _selectedView;

    public FulfillmentViewModel()
    {
        Shippers = new[] { new ShipperCard(), new ShipperCard(), new ShipperCard() };
        LeadTimeKpi = new KpiModel { Title = "DAYS TO SHIP", Icon = DashboardStyle.IconSvg("fulfillment", "#4F46E5") };
    }

    public override string Title => "Fulfillment";

    public override bool UsesPeriod => false;

    /// <summary>The board moves orders itself; a change made elsewhere (the dialog, the Orders grid) still refreshes.</summary>
    public override bool RefreshOnOrdersChanged => !Moving;

    /// <summary>While the board moves a card (it updates itself, the rest is refreshed by <see cref="CardMoved"/>).</summary>
    public bool Moving { get; private set; }

    /// <summary>A card moved to another step: records it (moving to Shipped records the ship date) and refreshes the rest.</summary>
    public void CardMoved(FulfillmentCard card, FulfillmentStage stage)
    {
        Moving = true;
        try
        {
            Dashboard.SetStage(card.Order, stage);
        }
        finally
        {
            Moving = false;
        }

        UpdateShippers();
        UpdateSchedule();
        UpdateSummary();
        if (stage == FulfillmentStage.Shipped)
        {
            DashboardServices.Alert("Order " + card.Order.Number + " shipped via " + card.Order.Shipper.Company + ".", ChipTone.Success);
        }
    }

    public IReadOnlyList<ShipperCard> Shippers { get; }
    public KpiModel LeadTimeKpi { get; }

    /// <summary>The board's records (KanbanBoard.DataSource; columns New, Picking, Packed, Shipped).</summary>
    public List<FulfillmentCard> Cards { get; } = new();

    /// <summary>"Board", "Calendar", "Timeline" (the SegmentedButton).</summary>
    public IReadOnlyList<string> Views { get; } = new[] { "Board", "Calendar", "Timeline" };

    public int SelectedView
    {
        get => _selectedView;
        set
        {
            if (Set(ref _selectedView, value))
            {
                OnPropertyChanged(nameof(SelectedViewName));
                UpdateSummary();
            }
        }
    }

    public string SelectedViewName => Views[Math.Max(0, _selectedView)];
    public string WorkTitle { get => _workTitle; private set => Set(ref _workTitle, value); }
    public string WorkSummary { get => _workSummary; private set => Set(ref _workSummary, value); }
    public string BoardSummary { get => _boardSummary; private set => Set(ref _boardSummary, value); }
    public string CalendarSummary { get => _calendarSummary; private set => Set(ref _calendarSummary, value); }
    public string TimelineSummary { get => _timelineSummary; private set => Set(ref _timelineSummary, value); }

    public override void Refresh()
    {
        UpdateShippers();
        UpdateBoard();
        UpdateSchedule();
        UpdateSummary();
    }

    internal static double StageProgress(FulfillmentStage stage) => stage switch
    {
        FulfillmentStage.New => 10,
        FulfillmentStage.Picking => 45,
        FulfillmentStage.Packed => 80,
        _ => 100
    };

    private DashboardPeriod LastYear => DashboardPeriod.Create(PeriodKind.Last12Months, Dashboard.AsOf, Dashboard.Database.FirstOrderDate);

    private void UpdateShippers()
    {
        var year = LastYear;
        var performance = SalesAnalytics.ShipperPerformance(Dashboard, year);
        for (int i = 0; i < Shippers.Count && i < performance.Count; i++)
        {
            var shipper = performance[i];
            Shippers[i].Name = shipper.Shipper.Company;
            Shippers[i].Stats =
                DashboardStyle.Count(shipper.Orders) + " orders · " + shipper.Late + " late" + Environment.NewLine +
                shipper.AverageDays.ToString("0.0", CultureInfo.CurrentCulture) + " days to ship" + Environment.NewLine +
                DashboardStyle.Money(shipper.Freight) + " freight" + Environment.NewLine +
                shipper.OpenOrders + " open now";
            double rate = Math.Round(shipper.OnTimeRate, 1);
            Shippers[i].Value = rate;
            Shippers[i].Gauge = DashboardStyle.Percent(rate) + " on time · " + (rate >= 95 ? "success" : rate >= 90 ? "warning" : "danger");
        }

        // Average days from order to shipment per month, skipping months without shipments.
        var shipped = Dashboard.Database.Orders
            .Where(o => year.Contains(o.OrderDate))
            .Select(o => (Order: o, Shipped: Dashboard.ShippedDate(o)))
            .Where(x => x.Shipped != null)
            .ToArray();
        LeadTimeKpi.SparklineValues = year.Buckets
            .Select(b => shipped.Where(x => year.BucketOf(x.Order.OrderDate) == b.Index).Select(x => (x.Shipped.Value - x.Order.OrderDate).TotalDays).ToArray())
            .Where(days => days.Length > 0)
            .Select(days => Math.Round(days.Average(), 1))
            .ToArray();
        double average = shipped.Length == 0 ? 0 : shipped.Average(x => (x.Shipped.Value - x.Order.OrderDate).TotalDays);
        LeadTimeKpi.Value = average.ToString("0.0", CultureInfo.CurrentCulture) + " days";
        LeadTimeKpi.Caption = "Order to shipment, monthly · last 12 months";
    }

    private void UpdateBoard()
    {
        var db = Dashboard.Database;
        var recent = db.Orders.Where(o => o.ShippedDate != null).OrderByDescending(o => o.ShippedDate).ThenByDescending(o => o.Id).Take(6);
        Cards.Clear();
        Cards.AddRange(db.Orders.Where(o => o.ShippedDate == null).Concat(recent).Select(o => new FulfillmentCard(o, Dashboard)));
        foreach (var lane in Cards.GroupBy(c => c.Stage))
        {
            var ordered = lane.Key == nameof(FulfillmentStage.Shipped)
                ? lane.OrderByDescending(c => Dashboard.ShippedDate(c.Order)).ThenByDescending(c => c.Order.Id)
                : lane.OrderBy(c => c.Order.RequiredDate).ThenBy(c => c.Order.Id);
            int position = 0;
            foreach (var card in ordered)
            {
                card.Position = position++;
            }
        }

        BoardSummary = "Columns " + string.Join(" · ", Enum.GetValues<FulfillmentStage>().Select(s => s + " " + Cards.Count(c => c.Stage == s.ToString()))) +
            " · first: " + Cards.Where(c => c.Stage == "New").OrderBy(c => c.Position).Select(c => c.Title + " — " + c.Meta + " — " + c.TagText).FirstOrDefault();
    }

    /// <summary>The calendar's resources (the shippers) and appointments (due dates of open orders, recent shipments).</summary>
    public List<SchedulerResource> Resources { get; } = new();

    public List<SchedulerAppointment> Appointments { get; } = new();

    /// <summary>The lead-time timeline: one parent task per shipper, a child per open order.</summary>
    public List<GanttTask> Tasks { get; } = new();

    /// <summary>The earliest order date of the open orders (the timeline scrolls there).</summary>
    public DateTime? TimelineStart { get; private set; }

    private MeterTone DueTone(Order order)
    {
        int days = (order.RequiredDate - Dashboard.AsOf).Days;
        return days < 0 ? MeterTone.Danger : days <= 7 ? MeterTone.Warning : MeterTone.Primary;
    }

    private void UpdateSchedule()
    {
        var db = Dashboard.Database;
        var open = Dashboard.OpenOrders().ToArray();
        var since = Dashboard.AsOf.AddDays(-35);
        Resources.Clear();
        Resources.AddRange(db.Shippers.Select(s => new SchedulerResource { Id = s.Id.ToString(CultureInfo.InvariantCulture), Text = s.Company }));
        Appointments.Clear();
        foreach (var order in open)
        {
            Appointments.Add(new SchedulerAppointment
            {
                Id = "due-" + order.Id,
                Text = "Due · " + order.Number + " " + order.Customer.Company,
                Start = order.RequiredDate,
                End = order.RequiredDate.AddDays(1),
                AllDay = true,
                Tone = DueTone(order),
                ResourceId = order.ShipVia.ToString(CultureInfo.InvariantCulture),
                Tag = order
            });
        }

        foreach (var order in db.Orders)
        {
            if (Dashboard.ShippedDate(order) is not DateTime shipped || shipped < since)
            {
                continue;
            }

            Appointments.Add(new SchedulerAppointment
            {
                Id = "shipped-" + order.Id,
                Text = "Shipped · " + order.Number + " " + order.Customer.Company,
                Start = shipped,
                End = shipped.AddDays(1),
                AllDay = true,
                Tone = shipped > order.RequiredDate ? MeterTone.Warning : MeterTone.Success,
                ResourceId = order.ShipVia.ToString(CultureInfo.InvariantCulture),
                Tag = order
            });
        }

        Tasks.Clear();
        foreach (var group in open.GroupBy(o => o.Shipper).OrderBy(g => g.Key.Id))
        {
            string parent = "shipper-" + group.Key.Id;
            Tasks.Add(new GanttTask
            {
                Id = parent,
                Text = group.Key.Company + " (" + group.Count() + ")",
                Start = group.Min(o => o.OrderDate),
                End = group.Max(o => o.RequiredDate),
                Progress = Math.Round(group.Average(o => StageProgress(Dashboard.StageOf(o)))),
                Tone = MeterTone.Neutral
            });
            foreach (var order in group.OrderBy(o => o.RequiredDate))
            {
                Tasks.Add(new GanttTask
                {
                    Id = "order-" + order.Id,
                    ParentId = parent,
                    Text = order.Number + " " + order.Customer.Company,
                    Start = order.OrderDate,
                    End = order.RequiredDate,
                    Progress = StageProgress(Dashboard.StageOf(order)),
                    Tone = DueTone(order),
                    Tag = order
                });
            }
        }

        TimelineStart = open.Length > 0 ? open.Min(o => o.OrderDate) : null;
        int shippedRecently = Dashboard.Database.Orders.Count(o => Dashboard.ShippedDate(o) is DateTime d && d >= since);
        CalendarSummary = "Month of " + Dashboard.AsOf.ToString("MMMM yyyy", CultureInfo.CurrentCulture) + " · resources " +
            string.Join(", ", Dashboard.Database.Shippers.Select(s => s.Company)) + " · " + open.Length + " due dates + " + shippedRecently + " shipments (last 5 weeks)";
        TimelineSummary = "Gantt grouped by shipper · " + string.Join(", ", open.GroupBy(o => o.Shipper).OrderBy(g => g.Key.Id).Select(g => g.Key.Company + " (" + g.Count() + ")")) +
            " · bars from order date to required date, progress by step";
    }

    private void UpdateSummary()
    {
        if (Dashboard is null)
        {
            return;
        }

        var open = Dashboard.OpenOrders().ToArray();
        int dueSoon = open.Count(o => o.RequiredDate <= Dashboard.AsOf.AddDays(7));
        WorkTitle = "Open orders · " + open.Length + (dueSoon > 0 ? " · " + dueSoon + " due within 7 days" : "");
        WorkSummary = SelectedView switch
        {
            1 => "Due dates of open orders and shipments of the last five weeks",
            2 => "Each open order from its order date to its required date, grouped by shipper",
            _ => "Drag a card to another step · moving it to Shipped records " + DashboardStyle.Date(Dashboard.AsOf) + " as the ship date"
        };
    }
}
