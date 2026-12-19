// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>
/// The activities view: binds to <see cref="ActivitiesViewModel"/>. The scheduler's appointments follow the view model's
/// calendar rows (an appointment is not a dependency object), and its events go to the view model.
/// </summary>
public partial class ActivitiesView : UserControl
{
    private ActivitiesViewModel _model;

    public ActivitiesView()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= Model_PropertyChanged;
            }

            _model = e.NewValue as ActivitiesViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += Model_PropertyChanged;
                _model.SetRange(scheduler.RangeStart, scheduler.RangeEnd);
                FillAppointments();
            }
        };
        SizeChanged += (s, e) => dayColumn.Width = new GridLength(e.NewSize.Width < 800 ? 220 : 380);
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActivitiesViewModel.CalendarRows))
        {
            FillAppointments();
        }
    }

    // Planned activities stand out (primary), meetings in green.
    private void FillAppointments()
    {
        DateTime now = DateTime.Now;
        scheduler.Appointments.Clear();
        foreach (ActivityRow row in _model.CalendarRows)
        {
            scheduler.Appointments.Add(new SchedulerAppointment
            {
                Id = row.Id.ToString(CultureInfo.InvariantCulture),
                Start = row.Date,
                End = row.End,
                Text = row.TypeName + ": " + row.Subject,
                Tone = row.Date > now ? MeterTone.Primary : row.Type == ActivityType.Meeting ? MeterTone.Success : MeterTone.Neutral,
                Tag = row,
            });
        }
    }

    private void scheduler_RangeChanged(object sender, EventArgs e) => _model?.SetRange(scheduler.RangeStart, scheduler.RangeEnd);

    private void scheduler_AppointmentClick(object sender, SchedulerAppointmentEventArgs e)
    {
        _model.Selected = e.Appointment?.Tag as ActivityRow;
        _model.SelectedDay = e.OccurrenceStart.Date;
    }

    private void scheduler_AppointmentDoubleClick(object sender, SchedulerAppointmentEventArgs e) => _model.OpenCommand.Execute(e.Appointment?.Tag);

    private void scheduler_SlotDoubleClick(object sender, SchedulerSlotEventArgs e) => _ = _model.LogAtAsync(e.Start);

    private void dayTimeline_ItemClick(object sender, TimelineItemEventArgs e)
    {
        if ((e.DataItem as TimelineEntry)?.Tag is ActivityRow row)
        {
            _model.Selected = row;
            _model.OpenCommand.Execute(row);
        }
    }

    private void grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (grid.SelectedItem is not null && e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow)
        {
            _model.OpenCommand.Execute(grid.SelectedItem);
        }
    }

    private void grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (grid.SelectedItem is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _model.OpenCommand.Execute(grid.SelectedItem);
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            _model.DeleteCommand.Execute(grid.SelectedItem);
        }
    }
}
