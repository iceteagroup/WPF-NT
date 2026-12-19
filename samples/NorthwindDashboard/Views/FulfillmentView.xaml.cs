// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>Shipper on-time rates and lead time; open orders as a board, a delivery calendar or a lead-time timeline.</summary>
public partial class FulfillmentView : DashboardView
{
    public FulfillmentView()
    {
        ViewModel = new FulfillmentViewModel();
        InitializeComponent();
        foreach ((string text, string icon) in new[] { ("Board", "board"), ("Calendar", "calendar"), ("Timeline", "timeline") })
        {
            viewSwitcher.Items.Add(new Segment { Text = text, Value = icon, Icon = DashboardStyle.IconSvg(icon) });
        }

        viewSwitcher.SelectedIndex = 0;
    }

    private FulfillmentViewModel Model => (FulfillmentViewModel)ViewModel;

    protected override void OnRefreshed()
    {
        kanbanBoard.DataSource = new ObservableCollection<FulfillmentCard>(Model.Cards);
        FillSchedule();
    }

    private void FillSchedule()
    {
        scheduler.Resources.Clear();
        foreach (SchedulerResource resource in Model.Resources)
        {
            scheduler.Resources.Add(resource);
        }

        scheduler.Appointments.Clear();
        foreach (SchedulerAppointment appointment in Model.Appointments)
        {
            scheduler.Appointments.Add(appointment);
        }

        scheduler.Date = Dashboard.AsOf;
        gantt.Tasks.Clear();
        foreach (GanttTask task in Model.Tasks)
        {
            gantt.Tasks.Add(task);
        }

        if (Model.TimelineStart is DateTime start)
        {
            gantt.ScrollTo(start);
        }
    }

    // The gauges' tones: danger below 90 %, warning below 95 %, success from 95 %.
    private void Gauge_Loaded(object sender, RoutedEventArgs e)
    {
        var gauge = (RadialGauge)sender;
        if (gauge.Thresholds.Count == 0)
        {
            gauge.Thresholds.Add(new MeterThreshold(0, MeterTone.Danger));
            gauge.Thresholds.Add(new MeterThreshold(90, MeterTone.Warning));
            gauge.Thresholds.Add(new MeterThreshold(95, MeterTone.Success));
        }
    }

    private void kanbanBoard_CardMoving(object sender, KanbanCardMoveEventArgs e)
    {
        if (e.OldColumn != e.Column && e.OldColumn.Value == nameof(FulfillmentStage.Shipped))
        {
            e.Cancel = true;
            DashboardServices.Alert("Order " + ((FulfillmentCard)e.Item).Order.Number + " has already shipped and cannot move back.", ChipTone.Warning);
        }
    }

    private void kanbanBoard_CardMoved(object sender, KanbanCardMoveEventArgs e)
    {
        if (e.OldColumn == e.Column)
        {
            return;
        }

        var card = (FulfillmentCard)e.Item;
        Model.CardMoved(card, Enum.Parse<FulfillmentStage>(e.Column.Value));
        kanbanBoard.RefreshCard(card);
        FillSchedule();
    }

    private void kanbanBoard_WipLimitExceeded(object sender, KanbanCardMoveEventArgs e) =>
        DashboardServices.Alert(e.Column.Text + " already holds " + e.Column.WipLimit + " orders. Pack or ship one first.", ChipTone.Warning);

    private void kanbanBoard_CardDoubleClick(object sender, KanbanCardEventArgs e) => Model.OpenOrderCommand.Execute(((FulfillmentCard)e.Item).Order);

    private void scheduler_AppointmentClick(object sender, SchedulerAppointmentEventArgs e)
    {
        if (e.Appointment.Tag is Order order)
        {
            Model.OpenOrderCommand.Execute(order);
        }
    }

    private void gantt_TaskDoubleClick(object sender, GanttTaskEventArgs e)
    {
        if (e.Task.Tag is Order order)
        {
            Model.OpenOrderCommand.Execute(order);
        }
    }
}
