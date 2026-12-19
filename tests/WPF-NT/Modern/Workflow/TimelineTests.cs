// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

public sealed class TimelineTests : ModernTest
{
    internal static ActivityTimeline Create()
    {
        var timeline = new ActivityTimeline { Grouping = TimelineGrouping.ByDay };
        var day = new DateTime(2026, 3, 9, 9, 15, 0);
        timeline.Items.Add(new TimelineItem(day, "Order placed") { Description = "Customer submitted order #4512", Tone = TimelineTone.Primary });
        timeline.Items.Add(new TimelineItem(day.AddHours(2), "Payment captured") { Description = "Visa ending 4242", Tone = TimelineTone.Success });
        timeline.Items.Add(new TimelineItem(day.AddDays(1), "Shipment delayed") { Description = "Carrier reported weather delays", Tone = TimelineTone.Warning });
        timeline.Items.Add(new TimelineItem(day.AddDays(1).AddHours(3), "Address check failed") { Tone = TimelineTone.Danger });
        return timeline;
    }

    public sealed class Activity : INotifyPropertyChanged
    {
        private string _title = string.Empty;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public DateTime? Time { get; set; }

        public string Tone { get; set; }
    }

    [Test]
    public void Defaults()
    {
        var timeline = new ActivityTimeline();
        Equal(TimelineTimePosition.Left, timeline.TimePosition);
        Equal("HH:mm", timeline.TimeFormat);
        Equal(true, timeline.ShowConnector);
        Equal(TimelineGrouping.None, timeline.Grouping);
        Equal(100, timeline.MaxItems);
        Equal(true, timeline.HasMoreItems);
        Equal<string>(null, timeline.LoadMoreText);
        Throws<ArgumentOutOfRangeException>(() => timeline.MaxItems = 0);
        Throws<FormatException>(() => timeline.TimeFormat = "%");
    }

    [Test]
    public void ItemClickLoadMoreAndBinding()
    {
        ActivityTimeline timeline = Create();
        var window = Host(timeline, 460, 420);
        var clicked = new List<string>();
        int loads = 0;
        timeline.ItemClick += (s, e) => clicked.Add(e.Item.Title);
        timeline.LoadMore += (s, e) => loads++;

        Point p = PointIn(timeline, StepperTests.Center(timeline.GetItemBounds(1)));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("Payment captured", string.Join(",", clicked));

        Rect more = timeline.GetLoadMoreBounds();
        True(!more.IsEmpty);
        p = PointIn(timeline, StepperTests.Center(more));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(1, loads);

        timeline.HasMoreItems = false;
        DoEvents();
        True(timeline.GetLoadMoreBounds().IsEmpty);

        // Keyboard: Tab focuses the first item (the focused button is gone), Down the second, Enter activates it.
        timeline.Focus();
        window.Key(0x09);
        window.Key(0x28);
        window.Key(0x0D);
        DoEvents();
        Equal("Payment captured,Payment captured", string.Join(",", clicked));

        // Data binding: items follow the list and its records.
        var list = new ObservableCollection<Activity> { new() { Title = "First", Time = DateTime.Today } };
        timeline.DataSource = list;
        Equal(1, timeline.Items.Count);
        list.Add(new Activity { Title = "Second", Tone = "Danger" });
        Equal(2, timeline.Items.Count);
        Equal(TimelineTone.Danger, timeline.Items[1].Tone);
        list[0].Title = "Renamed";
        Equal("Renamed", timeline.Items[0].Title);
        Throws<InvalidOperationException>(() => timeline.Items.Clear());
        DoEvents();
    }

    [Test]
    public void HostsContentElements()
    {
        ActivityTimeline timeline = Create();
        var button = new Button { Content = "Track", Width = 90, Height = 26 };
        timeline.Items[1].Content = button;
        Host(timeline, 460, 420);
        // The logical parent is the timeline; the visual parent is its internal layer clipped to the viewport.
        Equal<object>(timeline, button.Parent);
        True(button.IsDescendantOf(timeline));
        Rect item = timeline.GetItemBounds(1);
        Point origin = button.TranslatePoint(new Point(0, 0), timeline);
        True(origin.Y > item.Top && origin.X > 80, $"{origin} {item}");
        timeline.Items[1].Content = null;
        Equal<object>(null, VisualTreeHelper(button));
        Equal<object>(null, button.Parent);
        DoEvents(); // WPF NT: closing a window with a pending measure fails fast.
    }

    private static object VisualTreeHelper(UIElement element) => System.Windows.Media.VisualTreeHelper.GetParent(element);

    [Test]
    public void ScrollsLongFeeds()
    {
        var timeline = new ActivityTimeline { HasMoreItems = false };
        for (int i = 0; i < 60; i++)
        {
            timeline.Items.Add(new TimelineItem(new DateTime(2026, 1, 1).AddMinutes(i * 7), "Event " + i) { Description = "Detail " + i });
        }

        var window = Host(timeline, 400, 300);
        True(timeline.ScrollBarVisible);
        Point p = CenterOf(timeline);
        window.Wheel(p.X, p.Y, -3);
        DoEvents();
        True(timeline.ScrollValue > 0);
        Rect first = timeline.GetItemBounds(0);
        True(first.Top < 0, first.ToString());
    }

    [Test]
    public void Snapshot()
    {
        SnapshotThemes("Workflow", "Timeline", 460, 440, () =>
        {
            ActivityTimeline timeline = Create();
            timeline.Items[0].Content = new Button { Content = "Open order", Width = 100, Height = 26, HorizontalAlignment = HorizontalAlignment.Left };
            return timeline;
        });
    }
}
