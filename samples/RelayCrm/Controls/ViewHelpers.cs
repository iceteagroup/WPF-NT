// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace RelayCrm.Controls;

/// <summary>View-side helpers of the lists: the quick filter chips and the column chooser (the Wisej GridHelper).</summary>
public static class ViewHelpers
{
    /// <summary>
    /// Fills a chip group with the quick filters of a view model and keeps the chips' counts in step with
    /// <paramref name="counts"/> (a chip's count is not a dependency property, so it is not bound).
    /// </summary>
    public static void BindQuickFilters(SegmentedButton group, IReadOnlyList<string> captions, ObservableCollection<int> counts)
    {
        group.Items.Clear();
        for (int i = 0; i < captions.Count; i++)
        {
            group.Items.Add(new Segment { Text = captions[i], Count = i < counts.Count ? counts[i] : 0 });
        }

        void Sync(object sender, NotifyCollectionChangedEventArgs e)
        {
            for (int i = 0; i < counts.Count && i < group.Items.Count; i++)
            {
                group.Items[i].Count = counts[i];
            }
        }

        counts.CollectionChanged += Sync;
        group.Unloaded += (s, e) => counts.CollectionChanged -= Sync;
        BindingOperations.GetBindingExpression(group, SegmentedButton.SelectedIndexProperty)?.UpdateTarget();
    }

    /// <summary>The "Columns" drop-down: one checked item per column; clicking an item shows or hides the column.</summary>
    public static void ShowColumnMenu(FrameworkElement button, DataGrid grid, DataGridColumn fixedColumn)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (DataGridColumn column in grid.Columns)
        {
            if (column == fixedColumn || column.Header is not string header || header.Length == 0)
            {
                continue;
            }

            DataGridColumn col = column;
            var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = col.Visibility == Visibility.Visible };
            item.Click += (s, e) => col.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }
}
