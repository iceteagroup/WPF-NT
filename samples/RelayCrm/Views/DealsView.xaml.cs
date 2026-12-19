// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Services;
using RelayCrm.ViewModels;

namespace RelayCrm.Views;

/// <summary>
/// The deals view: binds to <see cref="DealsViewModel"/>. The board's columns follow the view model's stages (a board
/// column is not a dependency object), and its card events go to the view model: a drop on Lost is cancelled and asked
/// about first (the dialog is not modal in a nested loop), any other drop is saved.
/// </summary>
public partial class DealsView : UserControl
{
    private DealsViewModel _model;

    public DealsView()
    {
        InitializeComponent();
        Tones.AddDealStageTones(colStage.ToneMap);
        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.PropertyChanged -= Model_PropertyChanged;
            }

            _model = e.NewValue as DealsViewModel;
            if (_model is not null)
            {
                _model.PropertyChanged += Model_PropertyChanged;
                FillColumns();
            }
        };
        SizeChanged += (s, e) => FitColumns();
    }

    private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DealsViewModel.Columns))
        {
            FillColumns();
        }
    }

    // One board column per stage; the value is the stage id as text (DealRow.Status). The captions carry the totals.
    private void FillColumns()
    {
        IReadOnlyList<BoardStage> stages = _model.Columns;
        if (board.Columns.Count != stages.Count)
        {
            board.Columns.Clear();
            foreach (BoardStage stage in stages)
            {
                board.Columns.Add(new KanbanColumn { Text = stage.Text, Value = stage.Value, Tone = stage.Tone });
            }
        }
        else
        {
            for (int i = 0; i < stages.Count; i++)
            {
                board.Columns[i].Text = stages[i].Text;
            }
        }

        FitColumns();
    }

    // Lanes at least 220 wide: as many whole lanes as fit fill the width, the board scrolls for the others.
    private void FitColumns()
    {
        const int minimum = 220, gap = 16;
        double width = board.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        int lanes = Math.Max(1, board.Columns.Count);
        int visible = Math.Max(1, Math.Min(lanes, (int)((width + gap) / (minimum + gap))));
        board.ColumnWidth = Math.Max(minimum, (int)((width - ((visible - 1) * gap)) / visible) - 1);
    }

    private void board_CardMoving(object sender, KanbanCardMoveEventArgs e)
    {
        if (e.Item is not DealRow row || _model.StageOf(e.Column?.Value) is not { } stage || e.Column == e.OldColumn || !stage.IsLost)
        {
            return;
        }

        // Dropping on Lost asks why first; the move is made once the reason is given.
        e.Cancel = true;
        _ = _model.MoveDealAsync(row, stage, null);
    }

    private void board_CardMoved(object sender, KanbanCardMoveEventArgs e)
    {
        if (e.Item is DealRow row)
        {
            _ = _model.CardMovedAsync(row, e.Column.Value);
        }
    }

    private void board_CardClick(object sender, KanbanCardEventArgs e) => _model.Selected = e.Item as DealRow;

    private void board_CardDoubleClick(object sender, KanbanCardEventArgs e) => _model.OpenCommand.Execute(e.Item);

    private void grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (grid.SelectedItem is not null && e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow)
        {
            _model.OpenCommand.Execute(grid.SelectedItem);
        }
    }

    private void grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && grid.SelectedItem is not null)
        {
            e.Handled = true;
            _model.OpenCommand.Execute(grid.SelectedItem);
        }
    }

    private void amount_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private void emptyState_ActionClick(object sender, EventArgs e) => _model.ClearFiltersCommand.Execute(null);
}
