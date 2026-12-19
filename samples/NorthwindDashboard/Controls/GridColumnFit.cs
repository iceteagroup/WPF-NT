// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NorthwindDashboard.Controls;

/// <summary>
/// Works around a WPF NT DataGrid issue: when a grid is first measured narrower than its columns (a view laid out
/// before the window has its size, a card reflowed by a profile), its columns are shrunk to their MinWidth and stay
/// there when the grid grows, and star columns do not take the room that frees up (the viewport width change that
/// should redistribute it is not raised). Re-assigning the widths once the grid has its width lets the grid compute
/// them again. Set by the DataGrid style of the theme.
/// </summary>
public static class GridColumnFit
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(GridColumnFit), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty FittedWidthProperty = DependencyProperty.RegisterAttached(
        "FittedWidth", typeof(double), typeof(GridColumnFit), new PropertyMetadata(-1.0));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DataGrid grid && (bool)e.NewValue)
        {
            grid.LayoutUpdated += (s, args) => Check(grid);
        }
    }

    // After a layout pass: when the columns are narrower than they should be and the grid has not been refitted at
    // this width yet, re-assign the widths (once per width, so a grid that cannot do better does not loop).
    private static void Check(DataGrid grid)
    {
        double width = grid.ActualWidth;
        if (width <= 0 || !grid.IsVisible)
        {
            return;
        }

        // Attempts at this width (a few: the grid may shrink its columns again in a later pass).
        double fitted = (double)grid.GetValue(FittedWidthProperty);
        int attempts = Math.Abs(Math.Floor(fitted) - Math.Floor(width)) < 0.5 ? (int)Math.Round((fitted - Math.Floor(fitted)) * 10) : 0;
        if (attempts >= 5)
        {
            return;
        }

        bool shrunk = grid.Columns.Any(c => c.Visibility == Visibility.Visible && c.Width.IsAbsolute && c.ActualWidth + 0.5 < c.Width.Value);
        double used = grid.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth);
        bool room = grid.Columns.Any(c => c.Visibility == Visibility.Visible && c.Width.IsStar) && used + 24 < width - 16;
        if (!shrunk && !room)
        {
            return;
        }

        grid.SetValue(FittedWidthProperty, Math.Floor(width) + ((attempts + 1) / 10.0));
        grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Refit(grid));
    }

    /// <summary>Re-assigns the column widths so the grid distributes them again.</summary>
    public static void Refit(DataGrid grid)
    {
        foreach (DataGridColumn column in grid.Columns)
        {
            DataGridLength width = column.Width;
            if (width.IsAbsolute || width.IsStar)
            {
                column.Width = new DataGridLength(width.Value, width.UnitType);
            }
        }
    }
}
