// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class ActionCardListTests : ModernTest
{
    public sealed class Milestone
    {
        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string Meta { get; set; } = string.Empty;

        public string Badge { get; set; }

        public string BadgeTone { get; set; }
    }

    private static List<Milestone> Records(int count) => Enumerable.Range(1, count)
        .Select(i => new Milestone { Title = "Milestone " + i, Description = "Step " + i, Meta = "Roadmap", Badge = i % 3 == 0 ? "Late" : null, BadgeTone = i % 3 == 0 ? "Danger" : null })
        .ToList();

    [Test]
    public void Defaults()
    {
        var list = new ActionCardList();
        Equal(108, list.ItemHeight);
        Equal(8, list.ItemSpacing);
        Equal(32, list.WindowSize);
        Equal(0, list.ItemCount);
        Equal(0, list.MaterializedCount);
        Throws<ArgumentOutOfRangeException>(() => list.WindowSize = 0);
        Throws<ArgumentException>(() => list.ItemHeight = 10);
        Throws<ArgumentException>(() => list.DataSource = 42);
        Equal<object>(null, list.DataSource);
    }

    [Test]
    public void MaterializesAWindowAndFollowsScrolling()
    {
        var list = new ActionCardList { WindowSize = 8 };
        int created = 0;
        list.CardCreated += (s, e) => created++;
        list.DataSource = Records(50);
        var window = Host(list, 520, 400);
        Equal(50, list.ItemCount);
        Equal(8, list.MaterializedCount);
        Equal("Milestone 1", list.GetCard(0).Title);
        Equal(ActionCardTone.Danger, list.GetCard(2).BadgeTone);

        var clicked = new List<int>();
        list.ItemClick += (s, e) => clicked.Add(e.Index);
        ActionCard first = list.GetCard(0);
        Point p = PointIn(first, new Point(40, 20));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("0", string.Join(",", clicked));

        list.ScrollOffset = 30 * (108 + 8);
        DoEvents();
        Equal<ActionCard>(null, list.GetCard(0));
        True(list.GetCard(30) is not null);
        Equal(8, list.MaterializedCount);
        Near(0, PointIn(list.GetCard(30), new Point(0, 0)).Y - PointIn(list, new Point(0, 0)).Y);
        True(created > 8);

        // The wheel scrolls; the window follows.
        p = CenterOf(list);
        window.Wheel(p.X, p.Y, 10);
        DoEvents();
        True(list.ScrollOffset < 30 * 116);
    }

    [Test]
    public void ThousandsOfCards()
    {
        var records = new ObservableCollection<Milestone>(Records(5000));
        var list = new ActionCardList { DataSource = records };
        var window = Host(list, 520, 600);
        Equal(5000, list.ItemCount);
        True(list.MaterializedCount <= 32);
        var watch = Stopwatch.StartNew();
        Point p = CenterOf(list);
        for (int i = 0; i < 40; i++)
        {
            window.Wheel(p.X, p.Y, -25);
        }

        DoEvents();
        True(list.ScrollOffset > 10000);
        int top = (int)(list.ScrollOffset / 116);
        True(list.GetCard(top) is not null, "visible card " + top);
        True(list.MaterializedCount <= 32);

        list.ScrollOffset = 1e9; // clamped to the end
        DoEvents();
        True(list.GetCard(4999) is not null);
        Equal("Milestone 5000", list.GetCard(4999).Title);

        // Live updates: removing a record rebuilds the window.
        records.RemoveAt(4999);
        DoEvents();
        Equal(4999, list.ItemCount);
        True(watch.ElapsedMilliseconds < Budget(20000), watch.ElapsedMilliseconds.ToString());
    }

    [Test]
    public void CardsFitANarrowListAndStayInside()
    {
        var list = new ActionCardList { ItemHeight = 120 };
        list.CardCreated += (s, e) => e.Card.Actions.Add(new CardAction { Name = "order", Text = "Order 24", Primary = true });
        list.DataSource = Records(6).Select(r => new Milestone { Title = r.Title, Description = r.Description, Meta = r.Meta, Badge = "Low stock", BadgeTone = "Warning" }).ToList();
        var host = new Grid { Height = 300, Width = 400, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        host.Children.Add(list);
        var window = Host(new StackPanel { Children = { host, new Border { Height = 60, Background = System.Windows.Media.Brushes.White } } }, 440, 420);
        Wait(300); // the harness: the first window of a process may present its first frame after DoEvents settled
        ActionCard card = list.GetCard(0);
        True(card.ActualWidth <= list.ActualWidth, $"card {card.ActualWidth} list {list.ActualWidth}");
        Rect action = card.GetActionBounds(0);
        True(action.Right <= card.ActualWidth - 10, $"action {action} card {card.ActualWidth}");

        // Nothing is drawn below the list (its cards are clipped to its bounds).
        Point below = PointIn(list, new Point(100, list.ActualHeight + 6));
        Snapshot(window, "Workflow", "ActionCardList.narrow");
        Equal(System.Windows.Media.Colors.White, PixelAt(window, (int)below.X, (int)below.Y));
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "ActionCardList", 620, 380, () =>
        {
            var list = new ActionCardList { ItemHeight = 92 };
            list.CardCreated += (s, e) =>
            {
                e.Card.Icon = "icon-list";
                e.Card.IconTone = e.Index % 2 == 0 ? ActionCardTone.Primary : ActionCardTone.Warning;
                e.Card.Actions.Add(new CardAction { Text = "View", Name = "view" });
            };
            list.DataSource = Records(30);
            return list;
        });
    }
}
