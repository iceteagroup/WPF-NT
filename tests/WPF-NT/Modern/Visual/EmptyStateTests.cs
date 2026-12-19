// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class EmptyStateTests : VisualTest
{
    [Test]
    public void TextsAndActions()
    {
        var empty = new EmptyState { ActionText = "Configure rules", Width = 420, Height = 220 };
        var window = Host(new StackPanel { Children = { empty } }, 440, 240);
        Equal("Nothing here yet", empty.ResolvedTitle);
        empty.Kind = EmptyStateKind.NoResults;
        Equal("No results found", empty.ResolvedTitle);
        empty.Title = "";
        Equal("", empty.ResolvedTitle);
        Equal<string>(null, empty.Description);
        Equal(Visibility.Visible, empty.ActionButton.Visibility);
        Equal(Visibility.Collapsed, empty.SecondaryActionButton.Visibility);

        int actions = 0, secondary = 0;
        empty.ActionClick += (_, _) => actions++;
        empty.SecondaryActionClick += (_, _) => secondary++;
        DoEvents();
        Point p = CenterOf(empty.ActionButton);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, actions);
        empty.SecondaryActionText = "Learn more";
        DoEvents();
        p = CenterOf(empty.SecondaryActionButton);
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, secondary);
        Throws<ArgumentException>(() => empty.TargetControl = new Button());
    }

    [Test]
    public void TargetControlFollowsItems()
    {
        var list = new ListBox { Height = 100 };
        var empty = new EmptyState { Height = 100 };
        Host(new Grid { Children = { list, empty } }, 300, 120);
        empty.TargetControl = list;
        Equal(Visibility.Visible, empty.Visibility);
        list.Items.Add("One");
        Equal(Visibility.Collapsed, empty.Visibility);
        list.Items.Clear();
        Equal(Visibility.Visible, empty.Visibility);
    }

    [Test]
    public void Snapshot()
    {
        Snap("EmptyState", 900, 540, () =>
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(240) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(110) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            void Add(EmptyState e, int row, int column)
            {
                e.Margin = new Thickness(0, 0, 16, 12);
                Grid.SetRow(e, row);
                Grid.SetColumn(e, column);
                grid.Children.Add(e);
            }

            Add(new EmptyState { Bordered = true, Title = "Nothing here yet", Description = "Your projects will appear here when they are ready." }, 0, 0);
            Add(new EmptyState { Kind = EmptyStateKind.NoResults, ActionText = "Clear filters", SecondaryActionText = "Search help" }, 0, 1);
            Add(new EmptyState { Kind = EmptyStateKind.Error, Compact = true, Bordered = true, ActionText = "Retry" }, 1, 0);
            Add(new EmptyState { Kind = EmptyStateKind.Offline, Compact = true }, 1, 1);
            Add(new EmptyState { Bordered = true, IsEnabled = false, Title = "Disabled" }, 2, 0);
            return grid;
        });
    }
}
