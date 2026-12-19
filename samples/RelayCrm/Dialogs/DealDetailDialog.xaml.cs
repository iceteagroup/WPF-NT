// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.ViewModels;

namespace RelayCrm.Dialogs;

/// <summary>
/// The deal's window: binds to <see cref="DealDetailViewModel"/>. The stepper's steps follow the view model's (a step is
/// not a dependency object); double-clicks on a contact or a task go to its commands.
/// </summary>
public partial class DealDetailDialog : DialogWindow
{
    private DealDetailViewModel _model;

    public DealDetailDialog()
    {
        InitializeComponent();
        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= Model_PropertyChanged;
            }

            _model = e.NewValue as DealDetailViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += Model_PropertyChanged;
                FillSteps();
            }
        };
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(DealDetailViewModel.Steps))
        {
            FillSteps();
        }
    }

    private void FillSteps()
    {
        stepper.Steps.Clear();
        foreach (StepModel step in _model.Steps)
        {
            stepper.Steps.Add(new System.Windows.Controls.Step { Text = step.Text, Description = step.Description, State = step.State });
        }

        if (stepper.Steps.Count > 0)
        {
            stepper.ActiveIndex = Math.Min(_model.ActiveStep, stepper.Steps.Count - 1);
        }
    }

    private void contacts_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (contacts.SelectedItem is not null)
        {
            _model.OpenContactCommand.Execute(contacts.SelectedItem);
        }
    }

    private void tasks_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (tasks.SelectedItem is not null)
        {
            _model.OpenTaskCommand.Execute(tasks.SelectedItem);
        }
    }
}
